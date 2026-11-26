using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Application.Features.Matching;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Safety;

public sealed record ModerationActionDto(Guid Id, ModerationActionType ActionType, string Reason, DateTime CreatedAt, DateTime? ExpiresAt,
    AppealStatus? AppealStatus);
public sealed record SubmitAppealDto(Guid ModerationActionId, string Message);
public sealed record AppealDto(Guid Id, Guid ModerationActionId, AppealStatus Status, string Message, string? ResponseNotes, DateTime CreatedAt, DateTime? ReviewedAt);

public sealed class SubmitAppealValidator : AbstractValidator<SubmitAppealDto>
{
    public SubmitAppealValidator()
    {
        RuleFor(x => x.ModerationActionId).NotEmpty();
        RuleFor(x => x.Message).NotEmpty().MaximumLength(2000);
    }
}

public interface IModerationService
{
    Task WarnAsync(Guid moderatorId, Guid userId, string reason, Guid? reportId, CancellationToken ct);
    Task SuspendAsync(Guid moderatorId, Guid userId, DateTime? until, string reason, Guid? reportId, CancellationToken ct);
    Task BanAsync(Guid moderatorId, Guid userId, string reason, Guid? reportId, CancellationToken ct);
    Task UnbanAsync(Guid moderatorId, Guid userId, string reason, CancellationToken ct);
    Task RemoveMessageAsync(Guid moderatorId, Guid messageId, string reason, Guid? reportId, CancellationToken ct);
    /// <summary>System action: hides the profile and locks dating features until age verification is approved.</summary>
    Task RestrictPendingAgeVerificationAsync(Guid userId, Guid? reportId, CancellationToken ct);
    Task<IReadOnlyList<ModerationActionDto>> GetMyActionsAsync(Guid userId, CancellationToken ct);
    Task<AppealDto> SubmitAppealAsync(Guid userId, SubmitAppealDto dto, CancellationToken ct);
    Task<AppealDto> ReviewAppealAsync(Guid moderatorId, Guid appealId, bool grant, string? notes, CancellationToken ct);
}

public sealed class ModerationService(
    IAppDbContext db,
    IAuthService auth,
    IMatchService matches,
    INotificationService notifications,
    IAuditLogger audit,
    TimeProvider clock) : IModerationService
{
    private static readonly ModerationActionType[] Appealable =
        [ModerationActionType.Warning, ModerationActionType.Suspension, ModerationActionType.Ban, ModerationActionType.ContentRemoval, ModerationActionType.MediaRejected];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task WarnAsync(Guid moderatorId, Guid userId, string reason, Guid? reportId, CancellationToken ct)
    {
        await EnsureUserAsync(userId, ct);
        AddAction(moderatorId, userId, ModerationActionType.Warning, reason, reportId, null);
        audit.Add(moderatorId, "moderation.warning", "Users", userId.ToString(), new { reason, reportId });
        await db.SaveChangesAsync(ct);
        await NoticeAsync(userId, "Community guidelines warning", $"Your account received a warning: {reason}", ct);
    }

    public async Task SuspendAsync(Guid moderatorId, Guid userId, DateTime? until, string reason, Guid? reportId, CancellationToken ct)
    {
        if (until is not null && until <= Now) throw new RequestValidationException("until", "The suspension end must be in the future.");
        var user = await EnsureUserAsync(userId, ct);
        if (user.AccountStatus == AccountStatus.Banned) throw new ConflictException("The account is banned.");
        user.AccountStatus = AccountStatus.Suspended;
        user.SuspendedUntil = until?.ToUniversalTime();
        AddAction(moderatorId, userId, ModerationActionType.Suspension, reason, reportId, user.SuspendedUntil);
        db.UserBans.Add(new UserBans
        {
            UserId = userId, BanType = BanType.Temporary, Reason = reason, BannedById = moderatorId, CreatedAt = Now, ExpiresAt = user.SuspendedUntil
        });
        audit.Add(moderatorId, "moderation.suspension", "Users", userId.ToString(), new { reason, until, reportId });
        await db.SaveChangesAsync(ct);
        await auth.RevokeAllSessionsAsync(userId, "suspended", null, ct);
        await NoticeAsync(userId, "Account suspended",
            until is null ? $"Your account has been suspended: {reason}" : $"Your account has been suspended until {until:yyyy-MM-dd HH:mm} UTC: {reason}", ct);
    }

    public async Task BanAsync(Guid moderatorId, Guid userId, string reason, Guid? reportId, CancellationToken ct)
    {
        var user = await EnsureUserAsync(userId, ct);
        user.AccountStatus = AccountStatus.Banned;
        user.ProfileVisibility = ProfileVisibility.Hidden;
        user.SuspendedUntil = null;
        var action = AddAction(moderatorId, userId, ModerationActionType.Ban, reason, reportId, null);
        db.UserBans.Add(new UserBans
        {
            UserId = userId, BanType = BanType.Permanent, Reason = reason, BannedById = moderatorId, ModerationActionId = action.Id, CreatedAt = Now
        });
        audit.Add(moderatorId, "moderation.ban", "Users", userId.ToString(), new { reason, reportId });
        await db.SaveChangesAsync(ct);

        await auth.RevokeAllSessionsAsync(userId, "banned", null, ct);
        var partners = await db.Matches.Where(m => (m.User1Id == userId || m.User2Id == userId) && m.Status == MatchStatus.Active)
            .Select(m => m.User1Id == userId ? m.User2Id : m.User1Id).ToListAsync(ct);
        foreach (var partner in partners)
            await matches.EndMatchAsync(userId, partner, MatchStatus.Closed, moderatorId, "account_banned", ct);
        await NoticeAsync(userId, "Account banned", $"Your account has been banned: {reason}", ct);
    }

    public async Task UnbanAsync(Guid moderatorId, Guid userId, string reason, CancellationToken ct)
    {
        var user = await EnsureUserAsync(userId, ct);
        if (user.AccountStatus is not (AccountStatus.Banned or AccountStatus.Suspended))
            throw new ConflictException("The account is not banned or suspended.");
        user.AccountStatus = AccountStatus.Active;
        user.SuspendedUntil = null;
        var now = Now;
        await db.UserBans.Where(b => b.UserId == userId && b.LiftedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.LiftedAt, now).SetProperty(b => b.LiftedById, moderatorId), ct);
        AddAction(moderatorId, userId, ModerationActionType.Unban, reason, null, null);
        audit.Add(moderatorId, "moderation.unban", "Users", userId.ToString(), new { reason });
        await db.SaveChangesAsync(ct);
        await NoticeAsync(userId, "Account restored", "Your account has been restored. Ended matches are not reinstated.", ct);
    }

    public async Task RemoveMessageAsync(Guid moderatorId, Guid messageId, string reason, Guid? reportId, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw new NotFoundException("Message not found.");
        var now = Now;
        message.Content = null;
        message.DeletedForEveryoneAt ??= now;
        message.UpdatedAt = now;
        await db.MessageAttachments.Where(a => a.MessageId == messageId).ExecuteDeleteAsync(ct);
        AddAction(moderatorId, message.SenderId, ModerationActionType.ContentRemoval, reason, reportId, null);
        audit.Add(moderatorId, "moderation.message_removed", "Messages", messageId.ToString(), new { reason, reportId });
        await db.SaveChangesAsync(ct);
    }

    public async Task RestrictPendingAgeVerificationAsync(Guid userId, Guid? reportId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.IsAgeVerified || user.AgeVerificationRequired) return;
        user.AgeVerificationRequired = true;
        user.ProfileVisibility = ProfileVisibility.Hidden;
        audit.Add(null, "safety.age_verification_required", "Users", userId.ToString(), new { reportId });
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(new NotificationRequest(userId, NotificationType.ModerationNotice, "Age verification required",
            "To keep using the app, please verify your age. Your profile is hidden until verification is approved.",
            DeduplicationKey: $"age-required:{userId:N}", Email: true), ct);
    }

    public async Task<IReadOnlyList<ModerationActionDto>> GetMyActionsAsync(Guid userId, CancellationToken ct) =>
        await db.ModerationActions.AsNoTracking()
            .Where(a => a.TargetUserId == userId && Appealable.Contains(a.ActionType))
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new ModerationActionDto(a.Id, a.ActionType, a.Reason, a.CreatedAt, a.ExpiresAt,
                db.ModerationAppeals.Where(x => x.ModerationActionId == a.Id).Select(x => (AppealStatus?)x.Status).FirstOrDefault()))
            .Take(50).ToListAsync(ct);

    public async Task<AppealDto> SubmitAppealAsync(Guid userId, SubmitAppealDto dto, CancellationToken ct)
    {
        var action = await db.ModerationActions.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == dto.ModerationActionId && a.TargetUserId == userId && Appealable.Contains(a.ActionType), ct)
            ?? throw new NotFoundException("Moderation action not found.");
        if (await db.ModerationAppeals.AnyAsync(a => a.ModerationActionId == action.Id, ct))
            throw new ConflictException("This decision has already been appealed.");
        var appeal = new ModerationAppeals { ModerationActionId = action.Id, UserId = userId, Message = dto.Message.Trim(), CreatedAt = Now };
        db.ModerationAppeals.Add(appeal);
        audit.Add(userId, "moderation.appeal_submitted", "ModerationAppeals", appeal.Id.ToString());
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex)) { throw new ConflictException("This decision has already been appealed."); }
        return ToDto(appeal);
    }

    public async Task<AppealDto> ReviewAppealAsync(Guid moderatorId, Guid appealId, bool grant, string? notes, CancellationToken ct)
    {
        var appeal = await db.ModerationAppeals.Include(a => a.ModerationAction).FirstOrDefaultAsync(a => a.Id == appealId, ct)
                     ?? throw new NotFoundException("Appeal not found.");
        if (appeal.Status != AppealStatus.Pending) throw new ConflictException("This appeal has already been reviewed.");
        if (appeal.ModerationAction.ModeratorId == moderatorId)
            throw new ForbiddenException("Appeals must be reviewed by a different moderator than the original decision.");

        appeal.Status = grant ? AppealStatus.Granted : AppealStatus.Denied;
        appeal.ReviewedById = moderatorId;
        appeal.ReviewedAt = Now;
        appeal.ResponseNotes = notes;
        AddAction(moderatorId, appeal.UserId, grant ? ModerationActionType.AppealGranted : ModerationActionType.AppealDenied,
            notes ?? (grant ? "Appeal granted" : "Appeal denied"), appeal.ModerationAction.ReportId, null);
        audit.Add(moderatorId, grant ? "moderation.appeal_granted" : "moderation.appeal_denied", "ModerationAppeals", appealId.ToString());
        await db.SaveChangesAsync(ct);

        if (grant && appeal.ModerationAction.ActionType is ModerationActionType.Ban or ModerationActionType.Suspension)
            await UnbanAsync(moderatorId, appeal.UserId, "Appeal granted", ct);
        await NoticeAsync(appeal.UserId, "Appeal decision", grant ? "Your appeal was granted." : "Your appeal was reviewed and the decision stands.", ct);
        return ToDto(appeal);
    }

    private ModerationActions AddAction(Guid moderatorId, Guid userId, ModerationActionType type, string reason, Guid? reportId, DateTime? expires)
    {
        var action = new ModerationActions
        {
            TargetUserId = userId, ModeratorId = moderatorId, ActionType = type, Reason = reason, ReportId = reportId, CreatedAt = Now, ExpiresAt = expires
        };
        db.ModerationActions.Add(action);
        return action;
    }

    private async Task<Users> EnsureUserAsync(Guid userId, CancellationToken ct) =>
        await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User not found.");

    private Task NoticeAsync(Guid userId, string title, string message, CancellationToken ct) =>
        notifications.NotifyAsync(new NotificationRequest(userId, NotificationType.ModerationNotice, title, message, Push: false, Email: true), ct);

    private static AppealDto ToDto(ModerationAppeals a) => new(a.Id, a.ModerationActionId, a.Status, a.Message, a.ResponseNotes, a.CreatedAt, a.ReviewedAt);
}
