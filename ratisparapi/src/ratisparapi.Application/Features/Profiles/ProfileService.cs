using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Profiles;

public interface IProfileCompletionService
{
    Task<int> RecalculateAsync(Guid userId, CancellationToken ct = default);
}

public sealed class ProfileCompletionService(IAppDbContext db, IOptions<DatingOptions> options) : IProfileCompletionService
{
    public async Task<int> RecalculateAsync(Guid userId, CancellationToken ct = default)
    {
        var f = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new
        {
            Photos = u.ProfileMedia.Count(m => m.Purpose == MediaPurpose.ProfilePhoto),
            HasBio = u.Bio != null && u.Bio != "",
            Interests = u.Interests.Count,
            Prompts = u.PromptAnswers.Count,
            HasOccupation = u.Occupation != null && u.Occupation != "",
            HasEducation = u.Education != null && u.Education != "",
            HasHeight = u.HeightCm != null,
            HasGoal = u.RelationshipGoal != RelationshipGoal.Unspecified,
            Languages = u.Languages.Count,
            HasLifestyle = u.Smoking != LifestyleFrequency.Unspecified || u.Drinking != LifestyleFrequency.Unspecified || u.Exercise != LifestyleFrequency.Unspecified
        }).FirstOrDefaultAsync(ct);
        if (f is null) return 0;

        var checks = new Dictionary<string, bool>
        {
            ["photo"] = f.Photos >= 1, ["threePhotos"] = f.Photos >= 3, ["bio"] = f.HasBio, ["interests"] = f.Interests >= 3,
            ["prompt"] = f.Prompts >= 1, ["occupation"] = f.HasOccupation, ["education"] = f.HasEducation, ["height"] = f.HasHeight,
            ["relationshipGoal"] = f.HasGoal, ["languages"] = f.Languages >= 1, ["lifestyle"] = f.HasLifestyle
        };
        var weights = options.Value.ProfileCompletionWeights;
        var total = weights.Where(w => checks.ContainsKey(w.Key)).Sum(w => Math.Max(0, w.Value));
        var earned = weights.Where(w => checks.TryGetValue(w.Key, out var ok) && ok).Sum(w => Math.Max(0, w.Value));
        var percent = total == 0 ? 0 : (int)Math.Round(100.0 * earned / total);

        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ProfileCompletionPercent, percent), ct);
        return percent;
    }
}

public interface IProfileService
{
    Task<UserProfileDto> GetMeAsync(Guid userId, CancellationToken ct);
    Task<UserProfileDto> UpdateMeAsync(Guid userId, UpdateProfileDto dto, CancellationToken ct);
    Task<PublicProfileDto> GetPublicAsync(Guid viewerId, Guid targetId, CancellationToken ct);
    Task<UserSettingsDto> GetSettingsAsync(Guid userId, CancellationToken ct);
    Task<UserSettingsDto> UpdateSettingsAsync(Guid userId, UserSettingsDto dto, CancellationToken ct);
    Task<LocationDto> UpdateLocationAsync(Guid userId, UpdateLocationDto dto, CancellationToken ct);
    Task<IReadOnlyList<ConsentStatusDto>> GetConsentsAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<ConsentStatusDto>> UpdateConsentsAsync(Guid userId, UpdateConsentsDto dto, RequestContext ctx, CancellationToken ct);
    Task<IReadOnlyList<SessionDto>> GetSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken ct);
    Task DeactivateAsync(Guid userId, CancellationToken ct);
    Task ReactivateAsync(Guid userId, CancellationToken ct);
    Task<AccountDeletionDto> RequestDeletionAsync(Guid userId, Guid? currentSessionId, DeleteAccountDto dto, CancellationToken ct);
}

public sealed class ProfileService(
    IAppDbContext db,
    UserManager<Users> userManager,
    IProfileReader reader,
    IProfileCompletionService completion,
    IEntitlementService entitlements,
    IAuthService auth,
    IAuditLogger audit,
    IEmailSender email,
    TimeProvider clock,
    IOptions<DatingOptions> datingOptions,
    IOptions<PrivacyOptions> privacyOptions,
    IOptions<AuthOptions> authOptions) : IProfileService
{
    private static readonly GeometryFactory Geography = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<UserProfileDto> GetMeAsync(Guid userId, CancellationToken ct) => reader.GetOwnProfileAsync(userId, ct);

    public async Task<UserProfileDto> UpdateMeAsync(Guid userId, UpdateProfileDto dto, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new UnauthorizedException();

        if (dto.IsIncognito == true && !user.IsIncognito)
            await entitlements.EnsureAsync(userId, FeatureKeys.Incognito, ct);

        if (dto.DisplayName is not null) user.DisplayName = dto.DisplayName.Trim();
        if (dto.FirstName is not null) user.FirstName = dto.FirstName.Trim();
        if (dto.LastName is not null) user.LastName = string.IsNullOrWhiteSpace(dto.LastName) ? null : dto.LastName.Trim();
        if (dto.Gender is not null) user.Gender = dto.Gender.Value;
        if (dto.Bio is not null) user.Bio = string.IsNullOrWhiteSpace(dto.Bio) ? null : dto.Bio.Trim();
        if (dto.Occupation is not null) user.Occupation = string.IsNullOrWhiteSpace(dto.Occupation) ? null : dto.Occupation.Trim();
        if (dto.Education is not null) user.Education = string.IsNullOrWhiteSpace(dto.Education) ? null : dto.Education.Trim();
        if (dto.HeightCm is not null) user.HeightCm = dto.HeightCm;
        if (dto.RelationshipGoal is not null) user.RelationshipGoal = dto.RelationshipGoal.Value;
        if (dto.Smoking is not null) user.Smoking = dto.Smoking.Value;
        if (dto.Drinking is not null) user.Drinking = dto.Drinking.Value;
        if (dto.Exercise is not null) user.Exercise = dto.Exercise.Value;
        if (dto.Pets is not null) user.Pets = dto.Pets.Value;
        if (dto.FamilyPlans is not null) user.FamilyPlans = dto.FamilyPlans.Value;
        if (dto.ProfileVisibility is not null) user.ProfileVisibility = dto.ProfileVisibility.Value;
        if (dto.IsIncognito is not null) user.IsIncognito = dto.IsIncognito.Value;

        await db.SaveChangesAsync(ct);
        await completion.RecalculateAsync(userId, ct);
        return await reader.GetOwnProfileAsync(userId, ct);
    }

    public async Task<PublicProfileDto> GetPublicAsync(Guid viewerId, Guid targetId, CancellationToken ct)
    {
        if (viewerId != targetId)
        {
            var target = await db.Users.AsNoTracking().Where(u => u.Id == targetId)
                .Select(u => new { u.AccountStatus, u.ProfileVisibility, u.IsIncognito }).FirstOrDefaultAsync(ct);
            if (target is null || target.AccountStatus != AccountStatus.Active)
                throw new NotFoundException("This profile is not available.", ErrorCodes.ProfileUnavailable);

            if (await db.Blocks.AnyAsync(b => (b.BlockerId == viewerId && b.BlockedUserId == targetId) || (b.BlockerId == targetId && b.BlockedUserId == viewerId), ct))
                throw new NotFoundException("This profile is not available.", ErrorCodes.ProfileUnavailable);

            var (u1, u2) = viewerId.CompareTo(targetId) < 0 ? (viewerId, targetId) : (targetId, viewerId);
            var matched = await db.Matches.AnyAsync(m => m.User1Id == u1 && m.User2Id == u2 && m.Status == MatchStatus.Active, ct);
            var likedViewer = await db.Likes.AnyAsync(l => l.SenderId == targetId && l.ReceiverId == viewerId && l.Type != LikeType.Pass, ct);
            var discoverable = target.ProfileVisibility == ProfileVisibility.Visible && !target.IsIncognito;
            if (!matched && !likedViewer && !discoverable)
                throw new NotFoundException("This profile is not available.", ErrorCodes.ProfileUnavailable);

            var viewerIncognito = await db.Users.AsNoTracking().Where(u => u.Id == viewerId).Select(u => u.IsIncognito).FirstAsync(ct);
            if (!viewerIncognito)
            {
                db.ProfileViews.Add(new ProfileViews { ViewerId = viewerId, ViewedUserId = targetId, ViewedAt = Now });
                await db.SaveChangesAsync(ct);
            }
        }

        var profiles = await reader.GetPublicProfilesAsync(viewerId, [targetId], ct);
        return profiles.TryGetValue(targetId, out var p) ? p : throw new NotFoundException("This profile is not available.", ErrorCodes.ProfileUnavailable);
    }

    public async Task<UserSettingsDto> GetSettingsAsync(Guid userId, CancellationToken ct)
    {
        var s = await GetOrCreateSettingsAsync(userId, ct);
        return ToDto(s);
    }

    public async Task<UserSettingsDto> UpdateSettingsAsync(Guid userId, UserSettingsDto dto, CancellationToken ct)
    {
        var s = await GetOrCreateSettingsAsync(userId, ct);
        if (!dto.SendReadReceipts && s.SendReadReceipts)
            await entitlements.EnsureAsync(userId, FeatureKeys.ReadReceiptsControl, ct);

        s.ShowAge = dto.ShowAge;
        s.ShowDistance = dto.ShowDistance;
        s.ShowOnlineStatus = dto.ShowOnlineStatus;
        s.ShowLastActive = dto.ShowLastActive;
        s.SendReadReceipts = dto.SendReadReceipts;
        s.DistanceUnit = dto.DistanceUnit;
        s.Language = dto.Language;
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task<LocationDto> UpdateLocationAsync(Guid userId, UpdateLocationDto dto, CancellationToken ct)
    {
        if (!await db.HasConsentAsync(userId, ConsentType.LocationProcessing, ct))
            throw new BusinessRuleException("Allow location processing in your privacy settings to use location-based discovery.", ErrorCodes.ConsentRequired);

        var o = datingOptions.Value;
        var now = Now;
        var location = await db.UserLocations.FirstOrDefaultAsync(l => l.UserId == userId, ct);
        if (location is not null && (now - location.UpdatedAt).TotalSeconds < o.LocationUpdateMinIntervalSeconds)
            throw new LimitReachedException("Location was updated moments ago. Try again shortly.");

        var publicCoordinate = CoarsePublicCoordinate(dto.Latitude, dto.Longitude, o.PublicLocationGridDegrees);
        var precise = Geography.CreatePoint(new Coordinate(dto.Longitude, dto.Latitude));
        var publicPoint = Geography.CreatePoint(publicCoordinate);
        if (location is null)
        {
            location = new UserLocations { UserId = userId };
            db.UserLocations.Add(location);
        }
        location.Point = precise;
        location.PublicPoint = publicPoint;
        location.Latitude = dto.Latitude;
        location.Longitude = dto.Longitude;
        location.PublicLatitude = publicCoordinate.Y;
        location.PublicLongitude = publicCoordinate.X;
        location.City = Clean(dto.City, 100);
        location.Country = Clean(dto.Country, 100);
        location.CountryCode = dto.CountryCode?.ToUpperInvariant();
        location.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new LocationDto(location.City, location.Country, location.CountryCode, location.UpdatedAt);
    }

    /// <summary>
    /// Snaps to a grid cell and adds a random offset of up to half a cell, chosen once per update. The offset is stored,
    /// so repeated distance queries always see the same public point and cannot average the noise away.
    /// </summary>
    internal static Coordinate CoarsePublicCoordinate(double lat, double lon, double grid)
    {
        double Snap(double v) => Math.Round(v / grid) * grid;
        double Jitter() => (Random.Shared.NextDouble() - 0.5) * grid;
        var pLat = Math.Clamp(Snap(lat) + Jitter(), -90, 90);
        var pLon = Snap(lon) + Jitter();
        if (pLon > 180) pLon -= 360;
        if (pLon < -180) pLon += 360;
        return new Coordinate(Math.Round(pLon, 5), Math.Round(pLat, 5));
    }

    public async Task<IReadOnlyList<ConsentStatusDto>> GetConsentsAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.UserConsents.AsNoTracking().Where(c => c.UserId == userId)
            .OrderByDescending(c => c.RecordedAt)
            .Select(c => new { c.ConsentType, c.Granted, c.Version, c.RecordedAt, c.WithdrawnAt })
            .ToListAsync(ct);
        return Enum.GetValues<ConsentType>()
            .Select(t => rows.FirstOrDefault(r => r.ConsentType == t))
            .Where(r => r is not null)
            .Select(r => new ConsentStatusDto(r!.ConsentType, r.Granted && r.WithdrawnAt is null, r.Version, r.RecordedAt))
            .ToList();
    }

    public async Task<IReadOnlyList<ConsentStatusDto>> UpdateConsentsAsync(Guid userId, UpdateConsentsDto dto, RequestContext ctx, CancellationToken ct)
    {
        var now = Now;
        var version = authOptions.Value.CurrentPrivacyVersion;
        void Record(ConsentType type, bool granted) => db.UserConsents.Add(new UserConsents
        {
            UserId = userId, ConsentType = type, Version = version, Granted = granted, RecordedAt = now,
            IpAddress = Clean(ctx.IpAddress, 45), UserAgent = Clean(ctx.UserAgent, 512)
        });

        if (dto.SensitiveDataProcessing is { } sensitive)
        {
            Record(ConsentType.SensitiveDataProcessing, sensitive);
            if (!sensitive)
            {
                // Withdrawal: stop processing gender/orientation preferences immediately.
                await db.PreferredGenders.Where(g => g.UserPreferences.UserId == userId).ExecuteDeleteAsync(ct);
            }
        }
        if (dto.LocationProcessing is { } loc)
        {
            Record(ConsentType.LocationProcessing, loc);
            if (!loc) await db.UserLocations.Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);
        }
        if (dto.MarketingCommunications is { } marketing)
            Record(ConsentType.MarketingCommunications, marketing);

        audit.Add(userId, "privacy.consents_updated", details: dto);
        await db.SaveChangesAsync(ct);
        return await GetConsentsAsync(userId, ct);
    }

    public async Task<IReadOnlyList<SessionDto>> GetSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken ct)
    {
        var now = Now;
        return await db.UserSessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new SessionDto(s.Id, s.DeviceName, s.Platform, s.IpAddress, s.CreatedAt, s.LastSeenAt,
                currentSessionId != null && s.Id == currentSessionId, s.IsMfaAuthenticated))
            .ToListAsync(ct);
    }

    public async Task DeactivateAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new UnauthorizedException();
        if (user.AccountStatus != AccountStatus.Active)
            throw new BusinessRuleException("Only active accounts can be deactivated.", ErrorCodes.AccountNotActive);
        user.AccountStatus = AccountStatus.Deactivated;
        user.DeactivatedAt = Now;
        audit.Add(userId, "user.deactivated");
        await db.SaveChangesAsync(ct);
    }

    public async Task ReactivateAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new UnauthorizedException();
        switch (user.AccountStatus)
        {
            case AccountStatus.Active:
                return;
            case AccountStatus.Deactivated:
                break;
            case AccountStatus.PendingDeletion:
                var pending = await db.AccountDeletionRequests
                    .Where(r => r.UserId == userId && r.Status == DeletionRequestStatus.Pending).ToListAsync(ct);
                foreach (var r in pending) { r.Status = DeletionRequestStatus.Cancelled; r.CancelledAt = Now; }
                break;
            default:
                throw new ForbiddenException("This account cannot be reactivated by the user.", ErrorCodes.AccountNotActive);
        }
        user.AccountStatus = AccountStatus.Active;
        user.DeactivatedAt = null;
        user.LastActiveAt = Now;
        audit.Add(userId, "user.reactivated");
        await db.SaveChangesAsync(ct);
    }

    public async Task<AccountDeletionDto> RequestDeletionAsync(Guid userId, Guid? currentSessionId, DeleteAccountDto dto, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        if (await userManager.HasPasswordAsync(user))
        {
            if (string.IsNullOrEmpty(dto.Password) || !await userManager.CheckPasswordAsync(user, dto.Password))
                throw new RequestValidationException("password", "Enter your current password to delete your account.");
        }
        if (user.AccountStatus is AccountStatus.Banned or AccountStatus.Deleted)
            throw new ForbiddenException("This account cannot be deleted through this endpoint.", ErrorCodes.AccountNotActive);

        var now = Now;
        var scheduled = now.AddDays(privacyOptions.Value.AccountDeletionGraceDays);
        var existing = await db.AccountDeletionRequests.FirstOrDefaultAsync(r => r.UserId == userId && r.Status == DeletionRequestStatus.Pending, ct);
        if (existing is null)
        {
            db.AccountDeletionRequests.Add(new AccountDeletionRequests
            {
                UserId = userId, RequestedAt = now, ScheduledFor = scheduled, Reason = Clean(dto.Reason, 500)
            });
        }
        else scheduled = existing.ScheduledFor;

        var tracked = await db.Users.FirstAsync(u => u.Id == userId, ct);
        tracked.AccountStatus = AccountStatus.PendingDeletion;
        audit.Add(userId, "user.deletion_requested", details: new { scheduled });
        await db.SaveChangesAsync(ct);

        // Keep the current session so the user can cancel; sign out everywhere else.
        await auth.RevokeAllSessionsAsync(userId, "account_deletion_requested", currentSessionId, ct);

        if (email.IsConfigured && user.Email is not null)
        {
            try
            {
                await email.SendAsync(user.Email, "Your account is scheduled for deletion",
                    $"<p>Your account will be permanently deleted on {scheduled:yyyy-MM-dd}. Sign in and reactivate before then to cancel.</p>",
                    $"Your account will be permanently deleted on {scheduled:yyyy-MM-dd}. Sign in and reactivate before then to cancel.", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* deletion request stands even if the email fails */ }
        }

        return new AccountDeletionDto(scheduled,
            $"Your account is hidden and will be permanently deleted on {scheduled:yyyy-MM-dd}. Sign in and reactivate before then to cancel.");
    }

    private async Task<UserSettings> GetOrCreateSettingsAsync(Guid userId, CancellationToken ct)
    {
        var s = await db.UserSettings.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (s is not null) return s;
        s = new UserSettings { UserId = userId };
        db.UserSettings.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    private static UserSettingsDto ToDto(UserSettings s) =>
        new(s.ShowAge, s.ShowDistance, s.ShowOnlineStatus, s.ShowLastActive, s.SendReadReceipts, s.DistanceUnit, s.Language);

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length <= max ? s : s[..max];
    }
}
