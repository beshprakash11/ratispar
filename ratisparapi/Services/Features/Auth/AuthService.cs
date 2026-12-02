using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using System.Buffers.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Auth;

public interface IAuthService
{
    Task<RegisterResponseDto> RegisterAsync(RegisterRequestDto request, RequestContext ctx, CancellationToken ct);
    Task<AuthResponseDto> LoginAsync(LoginRequestDto request, RequestContext ctx, CancellationToken ct);
    Task<AuthResponseDto> RefreshAsync(RefreshTokenRequestDto request, RequestContext ctx, CancellationToken ct);
    Task LogoutAsync(Guid userId, Guid? sessionId, string? refreshToken, CancellationToken ct);
    Task LogoutAllAsync(Guid userId, CancellationToken ct);
    Task VerifyEmailAsync(VerifyEmailRequestDto request, CancellationToken ct);
    Task ResendVerificationAsync(string email, CancellationToken ct);
    Task ForgotPasswordAsync(string email, CancellationToken ct);
    Task ResetPasswordAsync(ResetPasswordRequestDto request, CancellationToken ct);
    Task ChangePasswordAsync(Guid userId, Guid? currentSessionId, ChangePasswordRequestDto request, CancellationToken ct);
    Task<AuthResponseDto> ExternalLoginAsync(string provider, ExternalLoginRequestDto request, RequestContext ctx, CancellationToken ct);
    Task<MfaSetupResponseDto> GetMfaSetupAsync(Guid userId, CancellationToken ct);
    Task<MfaEnableResponseDto> EnableMfaAsync(Guid userId, string code, CancellationToken ct);
    Task RevokeSessionAsync(Guid userId, Guid sessionId, string reason, CancellationToken ct);
    Task RevokeAllSessionsAsync(Guid userId, string reason, Guid? exceptSessionId, CancellationToken ct);
}

public sealed class AuthService(
    UserManager<Users> userManager,
    IAppDbContext db,
    ITokenService tokens,
    ISessionValidator sessionValidator,
    IEmailSender email,
    IExternalIdentityValidator externalValidator,
    IAuditLogger audit,
    TimeProvider clock,
    IOptions<AuthOptions> authOptions,
    IOptions<JwtOptions> jwtOptions,
    ILogger<AuthService> logger) : IAuthService
{
    private readonly AuthOptions _auth = authOptions.Value;
    private readonly JwtOptions _jwt = jwtOptions.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ registration

    public async Task<RegisterResponseDto> RegisterAsync(RegisterRequestDto request, RequestContext ctx, CancellationToken ct)
    {
        EnsureAdult(request.DateOfBirth);
        await EnsureRegistrationOpenAsync(ct);

        if (await userManager.FindByEmailAsync(request.Email) is not null)
            throw new ConflictException("An account with this email already exists.", ErrorCodes.DuplicateEmail);
        if (await userManager.FindByNameAsync(request.UserName) is not null)
            throw new ConflictException("This username is already taken.", ErrorCodes.DuplicateUserName);

        var user = await db.ExecuteInTransactionAsync(async token =>
        {
            var u = NewUser(request.Email, request.UserName, request.FirstName, request.LastName, request.DateOfBirth, request.Gender);
            var result = await userManager.CreateAsync(u, request.Password);
            ThrowIfFailed(result);
            ThrowIfFailed(await userManager.AddToRoleAsync(u, RoleNames.User));

            ProvisionDefaults(u.Id);
            RecordConsents(u.Id, ctx, request.ConsentToSensitiveDataProcessing, request.ConsentToMarketing);
            audit.Add(u.Id, "user.registered", nameof(Users), u.Id.ToString());
            await db.SaveChangesAsync(token);
            return u;
        }, cancellationToken: ct);

        await SendEmailConfirmationAsync(user, ct);

        if (_auth.RequireConfirmedEmail)
            return new RegisterResponseDto(user.Id, true, null);

        var auth = await IssueSessionAsync(user, request.Device, ctx, mfaAuthenticated: false, LoginProvider.Password, ct);
        return new RegisterResponseDto(user.Id, false, auth);
    }

    // ------------------------------------------------------------------ login

    public async Task<AuthResponseDto> LoginAsync(LoginRequestDto request, RequestContext ctx, CancellationToken ct)
    {
        var login = request.Login.Trim();
        var user = login.Contains('@') ? await userManager.FindByEmailAsync(login) : await userManager.FindByNameAsync(login);

        if (user is null || user.AccountStatus == AccountStatus.Deleted)
        {
            await RecordLoginAsync(null, LoginProvider.Password, false, "unknown_user", ctx, ct);
            throw new UnauthorizedException("Invalid login or password.", ErrorCodes.InvalidCredentials);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            await RecordLoginAsync(user.Id, LoginProvider.Password, false, "locked_out", ctx, ct);
            throw new UnauthorizedException("Too many failed attempts. Try again later.", ErrorCodes.AccountLocked);
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            await RecordLoginAsync(user.Id, LoginProvider.Password, false, "bad_password", ctx, ct);
            throw new UnauthorizedException("Invalid login or password.", ErrorCodes.InvalidCredentials);
        }

        await userManager.ResetAccessFailedCountAsync(user);
        await EnsureCanSignInAsync(user, ctx, LoginProvider.Password, ct);

        var roles = await userManager.GetRolesAsync(user);
        var mfaAuthenticated = false;
        if (user.TwoFactorEnabled)
        {
            if (string.IsNullOrWhiteSpace(request.MfaCode))
                throw new UnauthorizedException("A verification code from your authenticator app is required.", ErrorCodes.MfaRequired);

            var code = request.MfaCode.Replace(" ", string.Empty).Replace("-", string.Empty);
            var valid = await userManager.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)
                        || (await userManager.RedeemTwoFactorRecoveryCodeAsync(user, request.MfaCode)).Succeeded;
            if (!valid)
            {
                await userManager.AccessFailedAsync(user);
                await RecordLoginAsync(user.Id, LoginProvider.Password, false, "bad_mfa", ctx, ct);
                throw new UnauthorizedException("The verification code is invalid.", ErrorCodes.InvalidMfaCode);
            }
            mfaAuthenticated = true;
        }

        if (roles.Any(r => RoleNames.Staff.Contains(r)) && _auth.RequireStaffMfa && !mfaAuthenticated)
            logger.LogWarning("Staff user {UserId} signed in without MFA; staff endpoints stay locked until MFA is enrolled and used", user.Id);

        return await IssueSessionAsync(user, request.Device, ctx, mfaAuthenticated, LoginProvider.Password, ct, roles);
    }

    // ------------------------------------------------------------------ refresh rotation

    public async Task<AuthResponseDto> RefreshAsync(RefreshTokenRequestDto request, RequestContext ctx, CancellationToken ct)
    {
        var hash = tokens.HashToken(request.RefreshToken);
        var token = await db.RefreshTokens.Include(t => t.Session).FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
                    ?? throw new UnauthorizedException("The refresh token is invalid.", ErrorCodes.InvalidToken);

        var now = Now;
        if (token.ConsumedAt is not null || token.RevokedAt is not null)
        {
            var withinGrace = token.ConsumedAt is not null && (now - token.ConsumedAt.Value).TotalSeconds <= _jwt.RefreshReuseGraceSeconds;
            if (!withinGrace)
            {
                // Reuse of a rotated/revoked token: assume theft and kill the whole session.
                await RevokeSessionInternalAsync(token.SessionId, "refresh_token_reuse", ct);
                await audit.WriteAsync(token.UserId, "security.refresh_token_reuse", nameof(UserSessions), token.SessionId.ToString(),
                    new { ctx.IpAddress }, ct);
                logger.LogWarning("Refresh token reuse detected for user {UserId}, session {SessionId} revoked", token.UserId, token.SessionId);
                throw new UnauthorizedException("This session has been revoked. Please sign in again.", ErrorCodes.TokenReused);
            }
            throw new UnauthorizedException("The refresh token has already been used.", ErrorCodes.InvalidToken);
        }

        if (token.ExpiresAt <= now || !token.Session.IsActive(now))
            throw new UnauthorizedException("The refresh token has expired.", ErrorCodes.InvalidToken);

        // Atomic claim: only one concurrent request can consume this token.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == token.Id && t.ConsumedAt == null && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ConsumedAt, now), ct);
        if (claimed == 0)
            throw new UnauthorizedException("The refresh token has already been used.", ErrorCodes.InvalidToken);

        var user = await userManager.FindByIdAsync(token.UserId.ToString())
                   ?? throw new UnauthorizedException("The refresh token is invalid.", ErrorCodes.InvalidToken);
        try
        {
            await EnsureCanSignInAsync(user, ctx, LoginProvider.RefreshToken, ct, recordFailure: false);
        }
        catch
        {
            await RevokeSessionInternalAsync(token.SessionId, "account_restricted", ct);
            throw;
        }

        var session = await db.UserSessions.FirstAsync(s => s.Id == token.SessionId, ct);
        session.LastSeenAt = now;
        session.IpAddress = Truncate(ctx.IpAddress, 45);
        session.UserAgent = Truncate(ctx.UserAgent, 512);

        var (refresh, refreshHash) = tokens.CreateRefreshToken();
        var newToken = new RefreshTokens
        {
            UserId = user.Id,
            SessionId = session.Id,
            TokenHash = refreshHash,
            CreatedAt = now,
            ExpiresAt = Min(now.AddDays(_jwt.RefreshTokenDays), session.ExpiresAt)
        };
        db.RefreshTokens.Add(newToken);
        await db.SaveChangesAsync(ct);
        await db.RefreshTokens.Where(t => t.Id == token.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ReplacedByTokenId, newToken.Id), ct);

        var roles = await userManager.GetRolesAsync(user);
        var (access, accessExp) = tokens.CreateAccessToken(user, roles, session.Id, session.IsMfaAuthenticated);
        return BuildResponse(user, roles, access, accessExp, refresh, newToken.ExpiresAt);
    }

    // ------------------------------------------------------------------ logout / sessions

    public async Task LogoutAsync(Guid userId, Guid? sessionId, string? refreshToken, CancellationToken ct)
    {
        Guid? target = sessionId;
        if (target is null && !string.IsNullOrWhiteSpace(refreshToken))
        {
            var hash = tokens.HashToken(refreshToken);
            target = await db.RefreshTokens.Where(t => t.TokenHash == hash && t.UserId == userId)
                .Select(t => (Guid?)t.SessionId).FirstOrDefaultAsync(ct);
        }
        if (target is not null)
            await RevokeSessionInternalAsync(target.Value, "logout", ct, userId);
    }

    public async Task LogoutAllAsync(Guid userId, CancellationToken ct)
    {
        await RevokeAllSessionsAsync(userId, "logout_all", null, ct);
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is not null) await userManager.UpdateSecurityStampAsync(user);
        await audit.WriteAsync(userId, "auth.logout_all", ct: ct);
    }

    public async Task RevokeSessionAsync(Guid userId, Guid sessionId, string reason, CancellationToken ct)
    {
        var exists = await db.UserSessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        if (!exists) throw new NotFoundException("Session not found.");
        await RevokeSessionInternalAsync(sessionId, reason, ct, userId);
    }

    public async Task RevokeAllSessionsAsync(Guid userId, string reason, Guid? exceptSessionId, CancellationToken ct)
    {
        var now = Now;
        var ids = await db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && (exceptSessionId == null || s.Id != exceptSessionId))
            .Select(s => s.Id).ToListAsync(ct);
        if (ids.Count == 0) return;

        await db.UserSessions.Where(s => ids.Contains(s.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedReason, reason), ct);
        await db.RefreshTokens.Where(t => ids.Contains(t.SessionId) && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedReason, reason), ct);
        foreach (var id in ids) sessionValidator.Invalidate(id);
    }

    private async Task RevokeSessionInternalAsync(Guid sessionId, string reason, CancellationToken ct, Guid? userId = null)
    {
        var now = Now;
        await db.UserSessions.Where(s => s.Id == sessionId && (userId == null || s.UserId == userId) && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedReason, reason), ct);
        await db.RefreshTokens.Where(t => t.SessionId == sessionId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevokedReason, reason), ct);
        sessionValidator.Invalidate(sessionId);
    }

    // ------------------------------------------------------------------ email verification & passwords

    public async Task VerifyEmailAsync(VerifyEmailRequestDto request, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(request.UserId.ToString())
                   ?? throw new BusinessRuleException("The verification link is invalid or has expired.", ErrorCodes.InvalidToken);
        if (user.EmailConfirmed) return;

        var result = await userManager.ConfirmEmailAsync(user, DecodeToken(request.Token));
        if (!result.Succeeded)
            throw new BusinessRuleException("The verification link is invalid or has expired.", ErrorCodes.InvalidToken);

        await UpsertVerificationAsync(user.Id, VerificationType.Email, ct);
        await audit.WriteAsync(user.Id, "user.email_verified", ct: ct);
    }

    public async Task ResendVerificationAsync(string emailAddress, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(emailAddress);
        if (user is null || user.EmailConfirmed) return; // no account enumeration
        await SendEmailConfirmationAsync(user, ct);
    }

    public async Task ForgotPasswordAsync(string emailAddress, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(emailAddress);
        if (user is null || user.AccountStatus is AccountStatus.Deleted or AccountStatus.Banned) return; // no enumeration

        var token = EncodeToken(await userManager.GeneratePasswordResetTokenAsync(user));
        var link = _auth.Links.PasswordResetUrl
            .Replace("{email}", UrlEncoder.Default.Encode(user.Email!))
            .Replace("{token}", token);
        await TrySendAsync(user.Email!, "Reset your password",
            $"<p>Hi {HtmlEncoder.Default.Encode(user.FirstName)},</p><p>Use the link below to reset your password. If you did not request this, ignore this email.</p><p><a href=\"{HtmlEncoder.Default.Encode(link)}\">Reset password</a></p>",
            $"Reset your password: {link}", ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequestDto request, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(request.Email)
                   ?? throw new BusinessRuleException("The reset link is invalid or has expired.", ErrorCodes.InvalidToken);
        var result = await userManager.ResetPasswordAsync(user, DecodeToken(request.Token), request.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "InvalidToken"))
                throw new BusinessRuleException("The reset link is invalid or has expired.", ErrorCodes.InvalidToken);
            ThrowIfFailed(result);
        }
        await userManager.SetLockoutEndDateAsync(user, null);
        await RevokeAllSessionsAsync(user.Id, "password_reset", null, ct);
        await audit.WriteAsync(user.Id, "auth.password_reset", ct: ct);
        await TrySendAsync(user.Email!, "Your password was changed",
            "<p>Your password was just reset and all devices were signed out. If this was not you, contact support immediately.</p>",
            "Your password was just reset and all devices were signed out. If this was not you, contact support immediately.", ct);
    }

    public async Task ChangePasswordAsync(Guid userId, Guid? currentSessionId, ChangePasswordRequestDto request, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        if (!await userManager.HasPasswordAsync(user))
            ThrowIfFailed(await userManager.AddPasswordAsync(user, request.NewPassword));
        else
        {
            var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded && result.Errors.Any(e => e.Code == "PasswordMismatch"))
                throw new RequestValidationException("currentPassword", "The current password is incorrect.");
            ThrowIfFailed(result);
        }
        await RevokeAllSessionsAsync(userId, "password_changed", currentSessionId, ct);
        await audit.WriteAsync(userId, "auth.password_changed", ct: ct);
    }

    // ------------------------------------------------------------------ Google / Apple

    public async Task<AuthResponseDto> ExternalLoginAsync(string provider, ExternalLoginRequestDto request, RequestContext ctx, CancellationToken ct)
    {
        var identity = await externalValidator.ValidateAsync(provider, request.IdToken, request.Nonce, ct);
        var user = await userManager.FindByLoginAsync(identity.Provider, identity.Subject);

        if (user is null && identity.EmailVerified && !string.IsNullOrEmpty(identity.Email))
        {
            // Link to an existing account only when the provider asserts the email is verified.
            user = await userManager.FindByEmailAsync(identity.Email);
            if (user is not null)
            {
                ThrowIfFailed(await userManager.AddLoginAsync(user, new UserLoginInfo(identity.Provider, identity.Subject, identity.Provider)));
                await audit.WriteAsync(user.Id, "auth.external_login_linked", details: new { identity.Provider }, ct: ct);
            }
        }

        if (user is null)
        {
            if (request.DateOfBirth is null)
                throw new BusinessRuleException("Date of birth is required to create an account.", ErrorCodes.DateOfBirthRequired);
            EnsureAdult(request.DateOfBirth.Value);
            await EnsureRegistrationOpenAsync(ct);
            if (request.AcceptedTermsVersion != _auth.CurrentTermsVersion || request.AcceptedPrivacyVersion != _auth.CurrentPrivacyVersion)
                throw new RequestValidationException("acceptedTermsVersion", "You must accept the current terms of service and privacy policy.");
            if (string.IsNullOrEmpty(identity.Email))
                throw new BusinessRuleException("The identity provider did not share an email address.", ErrorCodes.InvalidToken);
            if (await userManager.FindByEmailAsync(identity.Email) is not null)
                throw new ConflictException("An account with this email already exists. Sign in with your password and link the provider.", ErrorCodes.DuplicateEmail);

            var firstName = request.FirstName ?? identity.GivenName ?? "Member";
            user = await db.ExecuteInTransactionAsync(async token =>
            {
                var u = NewUser(identity.Email, await GenerateUserNameAsync(firstName), firstName, identity.FamilyName,
                    request.DateOfBirth.Value, request.Gender ?? Gender.Unspecified);
                u.EmailConfirmed = identity.EmailVerified;
                ThrowIfFailed(await userManager.CreateAsync(u));
                ThrowIfFailed(await userManager.AddToRoleAsync(u, RoleNames.User));
                ThrowIfFailed(await userManager.AddLoginAsync(u, new UserLoginInfo(identity.Provider, identity.Subject, identity.Provider)));
                ProvisionDefaults(u.Id);
                RecordConsents(u.Id, ctx, request.ConsentToSensitiveDataProcessing, marketing: false);
                if (u.EmailConfirmed) AddVerification(u.Id, VerificationType.Email);
                audit.Add(u.Id, "user.registered", nameof(Users), u.Id.ToString(), new { identity.Provider });
                await db.SaveChangesAsync(token);
                return u;
            }, cancellationToken: ct);
            if (!user.EmailConfirmed) await SendEmailConfirmationAsync(user, ct);
        }

        var loginProvider = provider.Equals("apple", StringComparison.OrdinalIgnoreCase) ? LoginProvider.Apple : LoginProvider.Google;
        await EnsureCanSignInAsync(user, ctx, loginProvider, ct);
        if (user.TwoFactorEnabled)
            throw new UnauthorizedException("This account uses two-factor authentication. Sign in with your password and code.", ErrorCodes.MfaRequired);
        return await IssueSessionAsync(user, request.Device, ctx, false, loginProvider, ct);
    }

    // ------------------------------------------------------------------ MFA (TOTP)

    public async Task<MfaSetupResponseDto> GetMfaSetupAsync(Guid userId, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        var key = await userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await userManager.ResetAuthenticatorKeyAsync(user);
            key = await userManager.GetAuthenticatorKeyAsync(user);
        }
        var issuer = Uri.EscapeDataString(_auth.AuthenticatorIssuer);
        var account = Uri.EscapeDataString(user.Email ?? user.UserName!);
        var uri = $"otpauth://totp/{issuer}:{account}?secret={key}&issuer={issuer}&digits=6";
        return new MfaSetupResponseDto(key!, uri);
    }

    public async Task<MfaEnableResponseDto> EnableMfaAsync(Guid userId, string code, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        var valid = await userManager.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code.Replace(" ", ""));
        if (!valid) throw new RequestValidationException("code", "The verification code is invalid.");
        ThrowIfFailed(await userManager.SetTwoFactorEnabledAsync(user, true));
        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? [];
        await audit.WriteAsync(userId, "auth.mfa_enabled", ct: ct);
        return new MfaEnableResponseDto(codes.ToList());
    }

    // ------------------------------------------------------------------ helpers

    private Users NewUser(string emailAddress, string userName, string firstName, string? lastName, DateOnly dob, Gender gender)
    {
        var now = Now;
        return new Users
        {
            Email = emailAddress.Trim(),
            UserName = userName.Trim(),
            FirstName = firstName.Trim(),
            LastName = lastName?.Trim(),
            DisplayName = firstName.Trim(),
            DateOfBirth = dob,
            Gender = gender,
            AccountStatus = AccountStatus.Active,
            LastActiveAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            LockoutEnabled = true
        };
    }

    private void ProvisionDefaults(Guid userId)
    {
        db.UserPreferences.Add(new UserPreferences { UserId = userId, MinAge = _auth.MinimumAge });
        db.UserSettings.Add(new UserSettings { UserId = userId });
        db.NotificationPreferences.Add(new NotificationPreferences { UserId = userId });
    }

    private void RecordConsents(Guid userId, RequestContext ctx, bool sensitive, bool marketing)
    {
        var now = Now;
        void Add(ConsentType type, string version, bool granted) => db.UserConsents.Add(new UserConsents
        {
            UserId = userId, ConsentType = type, Version = version, Granted = granted, RecordedAt = now,
            IpAddress = Truncate(ctx.IpAddress, 45), UserAgent = Truncate(ctx.UserAgent, 512)
        });
        Add(ConsentType.TermsOfService, _auth.CurrentTermsVersion, true);
        Add(ConsentType.PrivacyPolicy, _auth.CurrentPrivacyVersion, true);
        // Dating preferences/orientation can be special-category data (GDPR Art. 9): explicit, separate consent.
        Add(ConsentType.SensitiveDataProcessing, _auth.CurrentPrivacyVersion, sensitive);
        Add(ConsentType.MarketingCommunications, _auth.CurrentPrivacyVersion, marketing);
    }

    private void AddVerification(Guid userId, VerificationType type)
    {
        var now = Now;
        db.UserVerifications.Add(new UserVerifications
        {
            UserId = userId, Type = type, Status = VerificationStatus.Approved, SubmittedAt = now, ReviewedAt = now
        });
    }

    private async Task UpsertVerificationAsync(Guid userId, VerificationType type, CancellationToken ct)
    {
        var existing = await db.UserVerifications.FirstOrDefaultAsync(v => v.UserId == userId && v.Type == type, ct);
        if (existing is null) AddVerification(userId, type);
        else { existing.Status = VerificationStatus.Approved; existing.ReviewedAt = Now; }
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureRegistrationOpenAsync(CancellationToken ct)
    {
        var open = await db.FeatureFlags.AsNoTracking().Where(f => f.Key == "registration.enabled").Select(f => (bool?)f.IsEnabled).FirstOrDefaultAsync(ct);
        if (open == false) throw new ForbiddenException("New registrations are temporarily closed.", ErrorCodes.FeatureDisabled);
    }

    private void EnsureAdult(DateOnly dateOfBirth)
    {
        var today = DateOnly.FromDateTime(Now);
        if (dateOfBirth > today.AddYears(-Math.Max(18, _auth.MinimumAge)))
            throw new BusinessRuleException($"You must be at least {Math.Max(18, _auth.MinimumAge)} years old to use this service.", ErrorCodes.Underage);
    }

    private async Task EnsureCanSignInAsync(Users user, RequestContext ctx, LoginProvider provider, CancellationToken ct, bool recordFailure = true)
    {
        string? failure = null;
        AppException? error = null;
        var now = Now;

        if (user.AccountStatus == AccountStatus.Banned)
            (failure, error) = ("banned", new ForbiddenException("This account has been banned.", ErrorCodes.AccountBanned));
        else if (user.AccountStatus == AccountStatus.Suspended && (user.SuspendedUntil is null || user.SuspendedUntil > now))
            (failure, error) = ("suspended", new ForbiddenException(
                user.SuspendedUntil is null ? "This account is suspended." : $"This account is suspended until {user.SuspendedUntil:u}.",
                ErrorCodes.AccountSuspended));
        else if (user.AccountStatus == AccountStatus.Deleted)
            (failure, error) = ("deleted", new UnauthorizedException("Invalid login or password.", ErrorCodes.InvalidCredentials));
        else if (_auth.RequireConfirmedEmail && !user.EmailConfirmed)
            (failure, error) = ("email_unconfirmed", new ForbiddenException("Please verify your email address before signing in.", ErrorCodes.EmailNotConfirmed));

        if (error is not null)
        {
            if (recordFailure) await RecordLoginAsync(user.Id, provider, false, failure, ctx, ct);
            throw error;
        }

        if (user.AccountStatus == AccountStatus.Suspended && user.SuspendedUntil <= now)
        {
            user.AccountStatus = AccountStatus.Active;
            user.SuspendedUntil = null;
            await userManager.UpdateAsync(user);
        }
    }

    private async Task<AuthResponseDto> IssueSessionAsync(Users user, DeviceInfoDto? device, RequestContext ctx, bool mfaAuthenticated,
        LoginProvider provider, CancellationToken ct, IList<string>? roles = null)
    {
        var now = Now;
        Guid? deviceId = null;
        if (!string.IsNullOrWhiteSpace(device?.DeviceIdentifier))
        {
            var d = await db.UserDevices.FirstOrDefaultAsync(x => x.UserId == user.Id && x.DeviceIdentifier == device.DeviceIdentifier, ct);
            if (d is null)
            {
                d = new UserDevices { UserId = user.Id, DeviceIdentifier = device.DeviceIdentifier!, Platform = device.Platform ?? DevicePlatform.Web };
                db.UserDevices.Add(d);
            }
            d.DeviceName = Truncate(device.DeviceName, 100);
            d.AppVersion = Truncate(device.AppVersion, 32);
            if (device.Platform is not null) d.Platform = device.Platform.Value;
            d.IsActive = true;
            d.LastSeenAt = now;
            deviceId = d.Id;
        }

        var session = new UserSessions
        {
            UserId = user.Id,
            DeviceId = deviceId,
            DeviceName = Truncate(device?.DeviceName, 100),
            Platform = device?.Platform,
            IpAddress = Truncate(ctx.IpAddress, 45),
            UserAgent = Truncate(ctx.UserAgent, 512),
            IsMfaAuthenticated = mfaAuthenticated,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now.AddDays(_jwt.SessionAbsoluteDays)
        };
        db.UserSessions.Add(session);

        var (refresh, refreshHash) = tokens.CreateRefreshToken();
        var refreshEntity = new RefreshTokens
        {
            UserId = user.Id, SessionId = session.Id, TokenHash = refreshHash, CreatedAt = now,
            ExpiresAt = Min(now.AddDays(_jwt.RefreshTokenDays), session.ExpiresAt)
        };
        db.RefreshTokens.Add(refreshEntity);
        db.UserLoginHistory.Add(new UserLoginHistory
        {
            UserId = user.Id, Provider = provider, Succeeded = true, CreatedAt = now,
            IpAddress = Truncate(ctx.IpAddress, 45), UserAgent = Truncate(ctx.UserAgent, 512)
        });

        var tracked = await db.Users.FirstAsync(u => u.Id == user.Id, ct);
        tracked.LastActiveAt = now;
        await db.SaveChangesAsync(ct);

        roles ??= await userManager.GetRolesAsync(user);
        var (access, accessExp) = tokens.CreateAccessToken(user, roles, session.Id, mfaAuthenticated);
        return BuildResponse(user, roles, access, accessExp, refresh, refreshEntity.ExpiresAt);
    }

    private static AuthResponseDto BuildResponse(Users user, IList<string> roles, string access, DateTime accessExp, string refresh, DateTime refreshExp) =>
        new(access, accessExp, refresh, refreshExp, "Bearer",
            new AuthUserDto(user.Id, user.UserName!, user.Email!, user.DisplayName, user.EmailConfirmed, user.AccountStatus,
                roles.ToList(), user.TwoFactorEnabled));

    private async Task RecordLoginAsync(Guid? userId, LoginProvider provider, bool success, string? reason, RequestContext ctx, CancellationToken ct)
    {
        db.UserLoginHistory.Add(new UserLoginHistory
        {
            UserId = userId, Provider = provider, Succeeded = success, FailureReason = reason, CreatedAt = Now,
            IpAddress = Truncate(ctx.IpAddress, 45), UserAgent = Truncate(ctx.UserAgent, 512)
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task SendEmailConfirmationAsync(Users user, CancellationToken ct)
    {
        var token = EncodeToken(await userManager.GenerateEmailConfirmationTokenAsync(user));
        var link = _auth.Links.EmailConfirmationUrl.Replace("{userId}", user.Id.ToString()).Replace("{token}", token);
        await TrySendAsync(user.Email!, "Confirm your email address",
            $"<p>Hi {HtmlEncoder.Default.Encode(user.FirstName)},</p><p>Please confirm your email address:</p><p><a href=\"{HtmlEncoder.Default.Encode(link)}\">Confirm email</a></p>",
            $"Confirm your email address: {link}", ct);
    }

    private async Task TrySendAsync(string to, string subject, string html, string text, CancellationToken ct)
    {
        if (!email.IsConfigured)
        {
            logger.LogWarning("Email delivery is not configured; message '{Subject}' was NOT sent", subject);
            return;
        }
        try { await email.SendAsync(to, subject, html, text, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to send email '{Subject}'", subject);
        }
    }

    private async Task<string> GenerateUserNameAsync(string firstName)
    {
        var stem = new string(firstName.Where(char.IsLetterOrDigit).Take(16).ToArray()).ToLowerInvariant();
        if (stem.Length < 3) stem = "member";
        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{stem}{Random.Shared.Next(1000, 999999)}";
            if (await userManager.FindByNameAsync(candidate) is null) return candidate;
        }
        return $"{stem}{Guid.NewGuid():N}"[..30];
    }

    private static string EncodeToken(string token) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));

    private static string DecodeToken(string token)
    {
        try { return Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)); }
        catch (FormatException) { throw new BusinessRuleException("The link is invalid or has expired.", ErrorCodes.InvalidToken); }
    }

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (result.Succeeded) return;
        var errors = result.Errors
            .GroupBy(e => e.Code switch
            {
                var c when c.Contains("Password") => "password",
                var c when c.Contains("Email") => "email",
                var c when c.Contains("UserName") => "userName",
                _ => "general"
            })
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        if (result.Errors.Any(e => e.Code == "DuplicateEmail"))
            throw new ConflictException("An account with this email already exists.", ErrorCodes.DuplicateEmail);
        if (result.Errors.Any(e => e.Code == "DuplicateUserName"))
            throw new ConflictException("This username is already taken.", ErrorCodes.DuplicateUserName);
        throw new RequestValidationException(errors);
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static string? Truncate(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
