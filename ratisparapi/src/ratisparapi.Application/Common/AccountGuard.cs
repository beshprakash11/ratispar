using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Common;

public sealed record ActiveUserSnapshot(Guid Id, Gender Gender, DateOnly DateOfBirth, RelationshipGoal RelationshipGoal, bool IsIncognito, string DisplayName);

public interface IAccountGuard
{
    /// <summary>Ensures the caller may use dating features (active, verified email). Returns basic profile facts.</summary>
    Task<ActiveUserSnapshot> RequireActiveAsync(Guid userId, CancellationToken ct = default);
    /// <summary>True when either user has blocked the other.</summary>
    Task<bool> IsBlockedEitherWayAsync(Guid a, Guid b, CancellationToken ct = default);
}

public sealed class AccountGuard(IAppDbContext db, Microsoft.Extensions.Options.IOptions<ratisparapi.Application.Options.AuthOptions> auth) : IAccountGuard
{
    public async Task<ActiveUserSnapshot> RequireActiveAsync(Guid userId, CancellationToken ct = default)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId)
            .Select(x => new { x.Id, x.AccountStatus, x.EmailConfirmed, x.AgeVerificationRequired, x.IsAgeVerified, x.Gender, x.DateOfBirth, x.RelationshipGoal, x.IsIncognito, x.DisplayName })
            .FirstOrDefaultAsync(ct) ?? throw new UnauthorizedException();

        switch (u.AccountStatus)
        {
            case AccountStatus.Active: break;
            case AccountStatus.Deactivated:
                throw new ForbiddenException("Your account is deactivated. Reactivate it to continue.", ErrorCodes.AccountNotActive);
            case AccountStatus.PendingDeletion:
                throw new ForbiddenException("Your account is scheduled for deletion. Reactivate it to continue.", ErrorCodes.AccountNotActive);
            case AccountStatus.Suspended:
                throw new ForbiddenException("Your account is suspended.", ErrorCodes.AccountSuspended);
            case AccountStatus.Banned:
                throw new ForbiddenException("Your account has been banned.", ErrorCodes.AccountBanned);
            default:
                throw new UnauthorizedException();
        }
        if (u.AgeVerificationRequired && !u.IsAgeVerified)
            throw new ForbiddenException("Please complete age verification to continue.", ErrorCodes.AgeVerificationRequired);
        if (!u.EmailConfirmed)
            throw new ForbiddenException("Please verify your email address first.", ErrorCodes.EmailNotConfirmed);

        // Updated terms/privacy policy must be re-accepted (POST /users/me/consents/accept-terms) before dating features continue.
        var o = auth.Value;
        var accepted = await db.UserConsents.AsNoTracking()
            .Where(c => c.UserId == userId && c.Granted && c.WithdrawnAt == null
                        && ((c.ConsentType == ConsentType.TermsOfService && c.Version == o.CurrentTermsVersion)
                            || (c.ConsentType == ConsentType.PrivacyPolicy && c.Version == o.CurrentPrivacyVersion)))
            .Select(c => c.ConsentType).Distinct().CountAsync(ct);
        if (accepted < 2)
            throw new ForbiddenException("Please review and accept the updated terms and privacy policy.", ErrorCodes.TermsAcceptanceRequired);

        return new ActiveUserSnapshot(u.Id, u.Gender, u.DateOfBirth, u.RelationshipGoal, u.IsIncognito, u.DisplayName);
    }

    public Task<bool> IsBlockedEitherWayAsync(Guid a, Guid b, CancellationToken ct = default) =>
        db.Blocks.AnyAsync(x => (x.BlockerId == a && x.BlockedUserId == b) || (x.BlockerId == b && x.BlockedUserId == a), ct);
}
