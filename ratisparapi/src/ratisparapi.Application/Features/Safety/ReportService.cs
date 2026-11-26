using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Safety;

public sealed record ReportRequestDto(Guid ReportedUserId, ReportReason Reason, string? Description, Guid? MessageId, Guid? MediaId,
    List<Guid>? EvidenceMediaIds, bool BlockUser);

/// <summary>What the reporter sees about their own report. Reported users are never told who reported them.</summary>
public sealed record MyReportDto(Guid Id, Guid ReportedUserId, ReportReason Reason, ReportStatus Status, DateTime CreatedAt, DateTime? ResolvedAt);

public sealed class ReportRequestValidator : AbstractValidator<ReportRequestDto>
{
    public ReportRequestValidator()
    {
        RuleFor(x => x.ReportedUserId).NotEmpty();
        RuleFor(x => x.Reason).IsInEnum();
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.Description).NotEmpty().When(x => x.Reason == ReportReason.Other).WithMessage("Please describe the problem.");
        RuleFor(x => x.EvidenceMediaIds).Must(e => e is null || (e.Count <= 10 && e.Distinct().Count() == e.Count))
            .WithMessage("Attach at most 10 distinct evidence files.");
    }
}

public interface IReportService
{
    Task<MyReportDto> CreateAsync(Guid reporterId, ReportRequestDto dto, CancellationToken ct);
    Task<CursorPage<MyReportDto>> ListMineAsync(Guid reporterId, string? cursor, int? limit, CancellationToken ct);
}

/// <summary>
/// Reports are available on every plan. Evidence (reported message text and attachments, uploaded screenshots) is snapshotted at
/// report time so it survives edits, deletion and unmatching, and is retained for the configured period.
/// </summary>
public sealed class ReportService(
    IAppDbContext db,
    IBlockService blocks,
    IModerationService moderation,
    IAuditLogger audit,
    TimeProvider clock,
    IOptions<ModerationOptions> moderationOptions,
    IOptions<VerificationOptions> verificationOptions) : IReportService
{
    public async Task<MyReportDto> CreateAsync(Guid reporterId, ReportRequestDto dto, CancellationToken ct)
    {
        if (reporterId == dto.ReportedUserId) throw new BusinessRuleException("You cannot report yourself.", ErrorCodes.SelfAction);
        if (!await db.Users.AnyAsync(u => u.Id == dto.ReportedUserId, ct)) throw new NotFoundException("User not found.");

        var now = clock.GetUtcNow().UtcDateTime;
        var retainUntil = now.AddDays(moderationOptions.Value.ReportEvidenceRetentionDays);
        var report = new Reports
        {
            ReporterId = reporterId, ReportedUserId = dto.ReportedUserId, Reason = dto.Reason, Description = dto.Description?.Trim(),
            MessageId = dto.MessageId, MediaFileId = dto.MediaId, Status = ReportStatus.Open, CreatedAt = now
        };

        if (dto.MessageId is { } messageId)
        {
            // The reporter must have been a participant; the conversation may already be closed (e.g. after blocking).
            var message = await db.Messages.AsNoTracking().Where(m => m.Id == messageId)
                .Select(m => new
                {
                    m.SenderId, m.Content, m.ConversationId,
                    IsParticipant = m.Conversation.Participants.Any(p => p.UserId == reporterId),
                    Media = m.Attachments.Select(a => a.MediaFileId).ToList()
                }).FirstOrDefaultAsync(ct);
            if (message is null || !message.IsParticipant || message.SenderId != dto.ReportedUserId)
                throw new RequestValidationException("messageId", "The message was not found in your conversations with this member.");
            report.Evidence.Add(new ReportEvidence { MessageId = messageId, SnapshotText = message.Content, CreatedAt = now, RetainUntil = retainUntil });
            foreach (var mediaId in message.Media)
                report.Evidence.Add(new ReportEvidence { MessageId = messageId, MediaFileId = mediaId, CreatedAt = now, RetainUntil = retainUntil });
        }

        if (dto.MediaId is { } reportedMedia &&
            !await db.MediaFiles.IgnoreQueryFilters().AnyAsync(m => m.Id == reportedMedia && m.OwnerId == dto.ReportedUserId, ct))
            throw new RequestValidationException("mediaId", "The media does not belong to the reported member.");

        foreach (var evidenceId in dto.EvidenceMediaIds ?? [])
        {
            var ok = await db.MediaFiles.AnyAsync(m => m.Id == evidenceId && m.OwnerId == reporterId && m.Purpose == MediaPurpose.ReportEvidence
                                                       && (m.Status == MediaStatus.Ready || m.Status == MediaStatus.PendingModeration), ct);
            if (!ok) throw new RequestValidationException("evidenceMediaIds", "Evidence files must be report-evidence uploads you made.");
            report.Evidence.Add(new ReportEvidence { MediaFileId = evidenceId, CreatedAt = now, RetainUntil = retainUntil });
        }

        db.Reports.Add(report);
        audit.Add(reporterId, "safety.report_created", "Reports", report.Id.ToString(), new { dto.Reason, dto.ReportedUserId });
        await db.SaveChangesAsync(ct);

        if (dto.BlockUser) await blocks.BlockAsync(reporterId, dto.ReportedUserId, ct);

        // Underage reports: once enough distinct members report, restrict the account pending age verification.
        if (dto.Reason == ReportReason.Underage)
        {
            var distinct = await db.Reports.Where(r => r.ReportedUserId == dto.ReportedUserId && r.Reason == ReportReason.Underage
                                                       && r.Status != ReportStatus.Dismissed)
                .Select(r => r.ReporterId).Distinct().CountAsync(ct);
            if (distinct >= verificationOptions.Value.UnderageReportsBeforeAutoRestriction)
                await moderation.RestrictPendingAgeVerificationAsync(dto.ReportedUserId, report.Id, ct);
        }

        return new MyReportDto(report.Id, report.ReportedUserId, report.Reason, report.Status, report.CreatedAt, null);
    }

    public async Task<CursorPage<MyReportDto>> ListMineAsync(Guid reporterId, string? cursorText, int? limit, CancellationToken ct)
    {
        var size = PageSize.Clamp(limit);
        var cursor = TimeCursor.Decode(cursorText);
        var q = db.Reports.AsNoTracking().Where(r => r.ReporterId == reporterId);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(r => r.CreatedAt < ts || (r.CreatedAt == ts && !ties.Contains(r.Id)));
        }
        var rows = await q.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(r => new MyReportDto(r.Id, r.ReportedUserId, r.Reason, r.Status, r.CreatedAt, r.ResolvedAt))
            .Take(size + 1).ToListAsync(ct);
        var hasMore = rows.Count > size;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<MyReportDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }
}
