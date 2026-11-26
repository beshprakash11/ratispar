using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Features.Safety;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Admin;

/// <summary>
/// Staff tooling for users, reports, media, verifications and appeals. Private conversations are never exposed: moderators only see
/// message snapshots attached to reports. Every access to personal data or evidence is written to the audit log.
/// </summary>
public interface IAdminModerationService
{
    Task<CursorPage<AdminUserListItemDto>> SearchUsersAsync(Guid staffId, AdminUserQuery query, CancellationToken ct);
    Task<AdminUserDetailDto> GetUserAsync(Guid staffId, Guid userId, CancellationToken ct);
    Task SetRolesAsync(Guid superAdminId, Guid userId, SetRolesDto dto, CancellationToken ct);
    Task GrantEntitlementAsync(Guid adminId, Guid userId, GrantEntitlementDto dto, CancellationToken ct);
    Task<CursorPage<AdminReportListItemDto>> ListReportsAsync(ReportQuery query, CancellationToken ct);
    Task<AdminReportDetailDto> GetReportAsync(Guid staffId, Guid reportId, CancellationToken ct);
    Task<AdminReportDetailDto> UpdateReportAsync(Guid staffId, bool isAdmin, Guid reportId, UpdateReportDto dto, CancellationToken ct);
    Task<CursorPage<PendingMediaDto>> ListPendingMediaAsync(Guid staffId, string? cursor, int? limit, CancellationToken ct);
    Task<CursorPage<AdminVerificationDto>> ListVerificationsAsync(Guid staffId, VerificationStatus? status, string? cursor, int? limit, CancellationToken ct);
    Task<AdminVerificationDto> UpdateVerificationAsync(Guid staffId, Guid verificationId, UpdateVerificationDto dto, CancellationToken ct);
    Task<CursorPage<AdminAppealDto>> ListAppealsAsync(AppealStatus? status, string? cursor, int? limit, CancellationToken ct);
}

public sealed class AdminModerationService(
    IAppDbContext db,
    UserManager<Users> userManager,
    IModerationService moderation,
    IVerificationService verifications,
    IMediaService media,
    IEntitlementService entitlements,
    IAuditLogger audit,
    TimeProvider clock) : IAdminModerationService
{
    public async Task<CursorPage<AdminUserListItemDto>> SearchUsersAsync(Guid staffId, AdminUserQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            if (Guid.TryParse(term, out var id)) q = q.Where(u => u.Id == id);
            else
            {
                var upper = term.ToUpperInvariant();
                q = q.Where(u => u.NormalizedEmail!.StartsWith(upper) || u.NormalizedUserName!.StartsWith(upper) || u.DisplayName.StartsWith(term));
            }
        }
        if (query.Status is { } status) q = q.Where(u => u.AccountStatus == status);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(u => u.CreatedAt < ts || (u.CreatedAt == ts && !ties.Contains(u.Id)));
        }
        var rows = await q.OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id)
            .Select(u => new AdminUserListItemDto(u.Id, u.UserName!, u.Email!, u.DisplayName, u.AccountStatus, u.EmailConfirmed, u.CreatedAt, u.LastActiveAt,
                db.Reports.Count(r => r.ReportedUserId == u.Id && (r.Status == ReportStatus.Open || r.Status == ReportStatus.UnderReview))))
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        await audit.WriteAsync(staffId, "admin.user_search", details: new { query.Q, query.Status }, ct: ct);
        return new CursorPage<AdminUserListItemDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<AdminUserDetailDto> GetUserAsync(Guid staffId, Guid userId, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException("User not found.");
        var roles = await userManager.GetRolesAsync(user);
        var now = clock.GetUtcNow().UtcDateTime;
        var activeMatches = await db.Matches.CountAsync(m => (m.User1Id == userId || m.User2Id == userId) && m.Status == MatchStatus.Active, ct);
        var against = await db.Reports.CountAsync(r => r.ReportedUserId == userId, ct);
        var filed = await db.Reports.CountAsync(r => r.ReporterId == userId, ct);
        var plan = await db.UserSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Cancelled || s.Status == SubscriptionStatus.GracePeriod)
                        && s.CurrentPeriodEnd > now)
            .OrderByDescending(s => s.Plan.Rank).Select(s => s.Plan.Code).FirstOrDefaultAsync(ct);
        var history = await db.ModerationActions.AsNoTracking().Where(a => a.TargetUserId == userId).OrderByDescending(a => a.CreatedAt).Take(50)
            .Select(a => new AdminModerationEntryDto(a.Id, a.ActionType, a.Reason, a.ModeratorId, a.CreatedAt, a.ExpiresAt)).ToListAsync(ct);
        await audit.WriteAsync(staffId, "admin.user_viewed", "Users", userId.ToString(), ct: ct);
        return new AdminUserDetailDto(user.Id, user.UserName!, user.Email!, user.EmailConfirmed, user.PhoneNumber, user.DisplayName, user.DateOfBirth,
            user.Gender, user.AccountStatus, user.SuspendedUntil, user.AgeVerificationRequired, user.IsPhotoVerified, user.IsIdentityVerified, user.IsAgeVerified,
            roles.ToList(), user.TwoFactorEnabled, user.CreatedAt, user.LastActiveAt, activeMatches, against, filed, plan, history);
    }

    public async Task SetRolesAsync(Guid superAdminId, Guid userId, SetRolesDto dto, CancellationToken ct)
    {
        var invalid = dto.Roles.Except(RoleNames.All).ToList();
        if (invalid.Count > 0) throw new RequestValidationException("roles", $"Unknown roles: {string.Join(", ", invalid)}");
        if (superAdminId == userId && !dto.Roles.Contains(RoleNames.SuperAdmin))
            throw new BusinessRuleException("You cannot remove your own SuperAdmin role.", ErrorCodes.ValidationFailed);
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new NotFoundException("User not found.");
        var current = await userManager.GetRolesAsync(user);
        var wanted = dto.Roles.Append(RoleNames.User).Distinct().ToList();
        await userManager.RemoveFromRolesAsync(user, current.Except(wanted));
        await userManager.AddToRolesAsync(user, wanted.Except(current));
        await userManager.UpdateSecurityStampAsync(user);
        await audit.WriteAsync(superAdminId, "admin.roles_changed", "Users", userId.ToString(), new { from = current, to = wanted }, ct);
    }

    public async Task GrantEntitlementAsync(Guid adminId, Guid userId, GrantEntitlementDto dto, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct)) throw new NotFoundException("User not found.");
        if (!FeatureKeys.All.Contains(dto.FeatureKey)) throw new RequestValidationException("featureKey", "Unknown feature key.");
        var now = clock.GetUtcNow().UtcDateTime;
        db.UserEntitlements.Add(new UserEntitlements
        {
            UserId = userId, FeatureKey = dto.FeatureKey, IsEnabled = true, Limit = dto.Limit, Source = EntitlementSource.Admin,
            StartsAt = now, EndsAt = dto.EndsAt?.ToUniversalTime(), GrantedById = adminId, Notes = dto.Notes, CreatedAt = now
        });
        audit.Add(adminId, "admin.entitlement_granted", "Users", userId.ToString(), dto);
        await db.SaveChangesAsync(ct);
        entitlements.Invalidate(userId);
    }

    public async Task<CursorPage<AdminReportListItemDto>> ListReportsAsync(ReportQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.Reports.AsNoTracking().AsQueryable();
        q = query.Status is { } s ? q.Where(r => r.Status == s) : q.Where(r => r.Status == ReportStatus.Open || r.Status == ReportStatus.UnderReview);
        if (query.Reason is { } reason) q = q.Where(r => r.Reason == reason);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(r => r.CreatedAt > ts || (r.CreatedAt == ts && !ties.Contains(r.Id)));
        }
        // Oldest first: a moderation queue is worked in order of arrival (underage reports first).
        var rows = await q.OrderByDescending(r => r.Reason == ReportReason.Underage).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(r => new AdminReportListItemDto(r.Id, r.ReporterId, r.ReportedUserId, r.ReportedUser.DisplayName, r.Reason, r.Status, r.CreatedAt,
                r.AssignedModeratorId, db.Reports.Count(x => x.ReportedUserId == r.ReportedUserId && x.Id != r.Id)))
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<AdminReportListItemDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<AdminReportDetailDto> GetReportAsync(Guid staffId, Guid reportId, CancellationToken ct)
    {
        var r = await db.Reports.AsNoTracking().Include(x => x.Evidence).FirstOrDefaultAsync(x => x.Id == reportId, ct)
                ?? throw new NotFoundException("Report not found.");
        var evidence = new List<ReportEvidenceDto>();
        foreach (var e in r.Evidence.OrderBy(e => e.CreatedAt))
        {
            string? url = null;
            if (e.MediaFileId is { } mediaId)
            {
                try { url = (await media.GetAccessUrlAsync(staffId, mediaId, ct)).Url; }
                catch (AppException) { /* purged or unavailable */ }
            }
            evidence.Add(new ReportEvidenceDto(e.Id, e.MessageId, e.SnapshotText, e.MediaFileId, url, e.RetainUntil));
        }
        await audit.WriteAsync(staffId, "admin.report_evidence_viewed", "Reports", reportId.ToString(), ct: ct);
        return new AdminReportDetailDto(r.Id, r.ReporterId, r.ReportedUserId, r.Reason, r.Description, r.Status, r.CreatedAt, r.ResolvedAt,
            r.ResolutionNotes, r.AssignedModeratorId, evidence);
    }

    public async Task<AdminReportDetailDto> UpdateReportAsync(Guid staffId, bool isAdmin, Guid reportId, UpdateReportDto dto, CancellationToken ct)
    {
        var report = await db.Reports.FirstOrDefaultAsync(r => r.Id == reportId, ct) ?? throw new NotFoundException("Report not found.");
        var reason = dto.ResolutionNotes ?? $"Report {report.Reason}";
        switch (dto.Action)
        {
            case ReportAction.Warn: await moderation.WarnAsync(staffId, report.ReportedUserId, reason, reportId, ct); break;
            case ReportAction.Suspend: await moderation.SuspendAsync(staffId, report.ReportedUserId, dto.SuspendUntil, reason, reportId, ct); break;
            case ReportAction.Ban:
                if (!isAdmin) throw new ForbiddenException("Only administrators can ban accounts.");
                await moderation.BanAsync(staffId, report.ReportedUserId, reason, reportId, ct);
                break;
            case ReportAction.RemoveMessage:
                if (report.MessageId is null) throw new RequestValidationException("action", "This report is not about a message.");
                await moderation.RemoveMessageAsync(staffId, report.MessageId.Value, reason, reportId, ct);
                break;
        }

        // Reload: moderation actions above saved their own changes.
        report = await db.Reports.FirstAsync(r => r.Id == reportId, ct);
        if (dto.AssignToMe) report.AssignedModeratorId = staffId;
        var newStatus = dto.Status ?? (dto.Action == ReportAction.None ? (ReportStatus?)null : ReportStatus.ActionTaken);
        if (newStatus is { } status)
        {
            report.Status = status;
            if (status is ReportStatus.ActionTaken or ReportStatus.Dismissed)
            {
                report.ResolvedAt = clock.GetUtcNow().UtcDateTime;
                report.ResolvedById = staffId;
                if (status == ReportStatus.Dismissed)
                    db.ModerationActions.Add(new ModerationActions
                    {
                        TargetUserId = report.ReportedUserId, ModeratorId = staffId, ActionType = ModerationActionType.ReportDismissed, ReportId = reportId,
                        Reason = dto.ResolutionNotes ?? "Dismissed", CreatedAt = clock.GetUtcNow().UtcDateTime
                    });
            }
        }
        if (dto.ResolutionNotes is not null) report.ResolutionNotes = dto.ResolutionNotes;
        audit.Add(staffId, "admin.report_updated", "Reports", reportId.ToString(), new { dto.Status, dto.Action });
        await db.SaveChangesAsync(ct);
        return await GetReportAsync(staffId, reportId, ct);
    }

    public async Task<CursorPage<PendingMediaDto>> ListPendingMediaAsync(Guid staffId, string? cursorText, int? limit, CancellationToken ct)
    {
        var size = PageSize.Clamp(limit);
        var cursor = TimeCursor.Decode(cursorText);
        var q = db.MediaFiles.AsNoTracking().Where(m => m.Status == MediaStatus.PendingModeration);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(m => m.CreatedAt > ts || (m.CreatedAt == ts && !ties.Contains(m.Id)));
        }
        var rows = await q.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.OwnerId, m.Purpose, m.Kind, m.CreatedAt }).Take(size + 1).ToListAsync(ct);
        var hasMore = rows.Count > size;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var items = new List<PendingMediaDto>();
        foreach (var r in rows)
        {
            var access = await media.GetAccessUrlAsync(staffId, r.Id, ct);
            items.Add(new PendingMediaDto(r.Id, r.OwnerId, r.Purpose, r.Kind, r.CreatedAt, access.Url, access.ThumbnailUrl));
        }
        return new CursorPage<PendingMediaDto>(items, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<CursorPage<AdminVerificationDto>> ListVerificationsAsync(Guid staffId, VerificationStatus? status, string? cursorText, int? limit, CancellationToken ct)
    {
        var size = PageSize.Clamp(limit);
        var cursor = TimeCursor.Decode(cursorText);
        var q = db.UserVerifications.AsNoTracking().Where(v => v.Type != VerificationType.Email && v.Type != VerificationType.Phone);
        q = status is { } s ? q.Where(v => v.Status == s) : q.Where(v => v.Status == VerificationStatus.Pending || v.Status == VerificationStatus.UnderReview);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(v => v.SubmittedAt > ts || (v.SubmittedAt == ts && !ties.Contains(v.Id)));
        }
        var rows = await q.OrderBy(v => v.SubmittedAt).ThenBy(v => v.Id)
            .Select(v => new { v.Id, v.UserId, v.User.DisplayName, v.Type, v.Status, v.SubmittedAt, v.UserNotes, v.EvidenceMediaFileId, v.ReviewedAt })
            .Take(size + 1).ToListAsync(ct);
        var hasMore = rows.Count > size;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var items = new List<AdminVerificationDto>();
        foreach (var r in rows)
        {
            string? url = null;
            if (r.EvidenceMediaFileId is { } m)
            {
                try { url = (await media.GetAccessUrlAsync(staffId, m, ct)).Url; } catch (AppException) { }
            }
            items.Add(new AdminVerificationDto(r.Id, r.UserId, r.DisplayName, r.Type, r.Status, r.SubmittedAt, r.UserNotes, url, r.ReviewedAt));
        }
        await audit.WriteAsync(staffId, "admin.verifications_listed", ct: ct);
        return new CursorPage<AdminVerificationDto>(items, TimeCursor.Next(rows, hasMore, r => r.SubmittedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<AdminVerificationDto> UpdateVerificationAsync(Guid staffId, Guid verificationId, UpdateVerificationDto dto, CancellationToken ct)
    {
        switch (dto.Decision)
        {
            case VerificationDecision.UnderReview: await verifications.MarkUnderReviewAsync(staffId, verificationId, ct); break;
            case VerificationDecision.Approve: await verifications.ReviewAsync(staffId, verificationId, true, dto.Reason, ct); break;
            case VerificationDecision.Reject: await verifications.ReviewAsync(staffId, verificationId, false, dto.Reason, ct); break;
        }
        var v = await db.UserVerifications.AsNoTracking().Where(x => x.Id == verificationId)
            .Select(x => new AdminVerificationDto(x.Id, x.UserId, x.User.DisplayName, x.Type, x.Status, x.SubmittedAt, x.UserNotes, null, x.ReviewedAt))
            .FirstAsync(ct);
        return v;
    }

    public async Task<CursorPage<AdminAppealDto>> ListAppealsAsync(AppealStatus? status, string? cursorText, int? limit, CancellationToken ct)
    {
        var size = PageSize.Clamp(limit);
        var cursor = TimeCursor.Decode(cursorText);
        var q = db.ModerationAppeals.AsNoTracking().Where(a => a.Status == (status ?? AppealStatus.Pending));
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(a => a.CreatedAt > ts || (a.CreatedAt == ts && !ties.Contains(a.Id)));
        }
        var rows = await q.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new AdminAppealDto(a.Id, a.UserId, a.ModerationActionId, a.ModerationAction.ActionType, a.ModerationAction.Reason, a.Message, a.Status, a.CreatedAt))
            .Take(size + 1).ToListAsync(ct);
        var hasMore = rows.Count > size;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<AdminAppealDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }
}
