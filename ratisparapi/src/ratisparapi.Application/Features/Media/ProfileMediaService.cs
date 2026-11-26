using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Media;

public interface IProfileMediaService
{
    Task<IReadOnlyList<ProfileMediaDto>> ListAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<ProfileMediaDto>> AttachAsync(Guid userId, AttachProfileMediaDto dto, CancellationToken ct);
    Task<IReadOnlyList<ProfileMediaDto>> ReorderAsync(Guid userId, ReorderProfileMediaDto dto, CancellationToken ct);
    Task<IReadOnlyList<ProfileMediaDto>> SetPrimaryAsync(Guid userId, Guid mediaId, CancellationToken ct);
    Task RemoveAsync(Guid userId, Guid mediaId, CancellationToken ct);
}

public sealed class ProfileMediaService(
    IAppDbContext db,
    IProfileReader reader,
    IProfileCompletionService completion,
    IMediaService media,
    TimeProvider clock,
    IOptions<MediaUploadOptions> options) : IProfileMediaService
{
    public async Task<IReadOnlyList<ProfileMediaDto>> ListAsync(Guid userId, CancellationToken ct) =>
        (await reader.GetOwnProfileAsync(userId, ct)).Media;

    public async Task<IReadOnlyList<ProfileMediaDto>> AttachAsync(Guid userId, AttachProfileMediaDto dto, CancellationToken ct)
    {
        var file = await db.MediaFiles.AsNoTracking().Where(m => m.Id == dto.MediaId && m.OwnerId == userId)
            .Select(m => new { m.Id, m.Purpose, m.Status }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Media not found.");
        if (!FileSignatures.IsProfile(file.Purpose))
            throw new RequestValidationException("mediaId", "Only media uploaded for your profile can be added to it.");
        if (file.Status is MediaStatus.Rejected or MediaStatus.Failed or MediaStatus.Deleted)
            throw new BusinessRuleException("This media was rejected or failed processing.", ErrorCodes.MediaInvalid);
        if (await db.ProfileMedia.AnyAsync(p => p.MediaFileId == dto.MediaId, ct))
            return await ListAsync(userId, ct);

        var o = options.Value;
        var count = await db.ProfileMedia.CountAsync(p => p.UserId == userId && p.Purpose == file.Purpose, ct);
        var max = file.Purpose switch
        {
            MediaPurpose.ProfilePhoto => o.MaxProfilePhotos,
            MediaPurpose.ProfileVideo => o.MaxProfileVideos,
            _ => o.MaxProfileVoiceIntros
        };
        if (count >= max) throw new BusinessRuleException($"You can have at most {max} item(s) of this type on your profile.", ErrorCodes.LimitReached);

        var makePrimary = file.Purpose == MediaPurpose.ProfilePhoto
                          && (dto.SetPrimary || !await db.ProfileMedia.AnyAsync(p => p.UserId == userId && p.IsPrimary, ct));
        if (makePrimary) await ClearPrimaryAsync(userId, ct);
        db.ProfileMedia.Add(new ProfileMedia
        {
            UserId = userId, MediaFileId = file.Id, Purpose = file.Purpose, SortOrder = count, IsPrimary = makePrimary,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
        await completion.RecalculateAsync(userId, ct);
        return await ListAsync(userId, ct);
    }

    public async Task<IReadOnlyList<ProfileMediaDto>> ReorderAsync(Guid userId, ReorderProfileMediaDto dto, CancellationToken ct)
    {
        var items = await db.ProfileMedia.Where(p => p.UserId == userId).ToListAsync(ct);
        if (dto.MediaIds.Any(id => items.All(i => i.MediaFileId != id)))
            throw new RequestValidationException("mediaIds", "Every id must be media on your profile.");
        for (var i = 0; i < dto.MediaIds.Count; i++)
            items.First(x => x.MediaFileId == dto.MediaIds[i]).SortOrder = i;
        var next = dto.MediaIds.Count;
        foreach (var rest in items.Where(x => !dto.MediaIds.Contains(x.MediaFileId)).OrderBy(x => x.SortOrder))
            rest.SortOrder = next++;
        await db.SaveChangesAsync(ct);
        return await ListAsync(userId, ct);
    }

    public async Task<IReadOnlyList<ProfileMediaDto>> SetPrimaryAsync(Guid userId, Guid mediaId, CancellationToken ct)
    {
        var item = await db.ProfileMedia.FirstOrDefaultAsync(p => p.UserId == userId && p.MediaFileId == mediaId, ct)
                   ?? throw new NotFoundException("Media not found on your profile.");
        if (item.Purpose != MediaPurpose.ProfilePhoto)
            throw new RequestValidationException("mediaId", "Only a photo can be the primary profile picture.");
        if (!item.IsPrimary)
        {
            await ClearPrimaryAsync(userId, ct);
            item.IsPrimary = true;
            await db.SaveChangesAsync(ct);
        }
        return await ListAsync(userId, ct);
    }

    public async Task RemoveAsync(Guid userId, Guid mediaId, CancellationToken ct)
    {
        var item = await db.ProfileMedia.FirstOrDefaultAsync(p => p.UserId == userId && p.MediaFileId == mediaId, ct)
                   ?? throw new NotFoundException("Media not found on your profile.");
        var wasPrimary = item.IsPrimary;
        db.ProfileMedia.Remove(item);
        await db.SaveChangesAsync(ct);
        await media.DeleteAsync(userId, mediaId, ct);

        if (wasPrimary)
        {
            var next = await db.ProfileMedia.Where(p => p.UserId == userId && p.Purpose == MediaPurpose.ProfilePhoto)
                .OrderBy(p => p.SortOrder).FirstOrDefaultAsync(ct);
            if (next is not null)
            {
                next.IsPrimary = true;
                await db.SaveChangesAsync(ct);
            }
        }
        await completion.RecalculateAsync(userId, ct);
    }

    /// <summary>Clears the current primary first so the filtered unique index (one primary per user) is never violated.</summary>
    private Task ClearPrimaryAsync(Guid userId, CancellationToken ct) =>
        db.ProfileMedia.Where(p => p.UserId == userId && p.IsPrimary).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsPrimary, false), ct);
}

public interface IMediaModerationService
{
    Task ApproveAsync(Guid moderatorId, Guid mediaId, string? notes, CancellationToken ct);
    Task RejectAsync(Guid moderatorId, Guid mediaId, string reason, CancellationToken ct);
}

/// <summary>Manual review queue for media awaiting moderation (used when no automated provider is configured).</summary>
public sealed class MediaModerationService(
    IAppDbContext db,
    IRealtimeNotifier realtime,
    INotificationService notifications,
    IAuditLogger audit,
    TimeProvider clock) : IMediaModerationService
{
    public async Task ApproveAsync(Guid moderatorId, Guid mediaId, string? notes, CancellationToken ct)
    {
        var m = await db.MediaFiles.FirstOrDefaultAsync(x => x.Id == mediaId, ct) ?? throw new NotFoundException("Media not found.");
        if (m.Status is not (MediaStatus.PendingModeration or MediaStatus.Rejected))
            throw new ConflictException($"Media in status {m.Status} cannot be approved.");
        var now = clock.GetUtcNow().UtcDateTime;
        m.Status = MediaStatus.Ready;
        m.ReadyAt ??= now;
        m.RejectionReason = null;
        db.MediaModerationResults.Add(new MediaModerationResults
        {
            MediaFileId = mediaId, Provider = "manual", Decision = ModerationDecision.Approved, ReviewedById = moderatorId, Notes = notes, CreatedAt = now
        });
        db.ModerationActions.Add(new ModerationActions
        {
            TargetUserId = m.OwnerId, ModeratorId = moderatorId, ActionType = ModerationActionType.MediaApproved, MediaFileId = mediaId,
            Reason = notes ?? "Approved", CreatedAt = now
        });
        audit.Add(moderatorId, "moderation.media_approved", "MediaFiles", mediaId.ToString());
        await db.SaveChangesAsync(ct);
        await realtime.SendToUserAsync(m.OwnerId, RealtimeEvents.MediaProcessingCompleted, new MediaProcessedEventDto(mediaId, MediaStatus.Ready, null), ct);
    }

    public async Task RejectAsync(Guid moderatorId, Guid mediaId, string reason, CancellationToken ct)
    {
        var m = await db.MediaFiles.FirstOrDefaultAsync(x => x.Id == mediaId, ct) ?? throw new NotFoundException("Media not found.");
        if (m.Status is MediaStatus.Deleted) throw new ConflictException("Media was deleted.");
        var now = clock.GetUtcNow().UtcDateTime;
        m.Status = MediaStatus.Rejected;
        m.RejectionReason = reason;
        await db.ProfileMedia.Where(p => p.MediaFileId == mediaId).ExecuteDeleteAsync(ct);
        db.MediaModerationResults.Add(new MediaModerationResults
        {
            MediaFileId = mediaId, Provider = "manual", Decision = ModerationDecision.Rejected, ReviewedById = moderatorId, Notes = reason, CreatedAt = now
        });
        db.ModerationActions.Add(new ModerationActions
        {
            TargetUserId = m.OwnerId, ModeratorId = moderatorId, ActionType = ModerationActionType.MediaRejected, MediaFileId = mediaId,
            Reason = reason, CreatedAt = now
        });
        audit.Add(moderatorId, "moderation.media_rejected", "MediaFiles", mediaId.ToString(), new { reason });
        await db.SaveChangesAsync(ct);

        await realtime.SendToUserAsync(m.OwnerId, RealtimeEvents.MediaProcessingFailed, new MediaProcessedEventDto(mediaId, MediaStatus.Rejected, reason), ct);
        await notifications.NotifyAsync(new NotificationRequest(m.OwnerId, NotificationType.MediaRejected, "Media removed",
            $"One of your uploads was not approved: {reason}", new Dictionary<string, string> { ["mediaId"] = mediaId.ToString() },
            DeduplicationKey: $"media-rejected:{mediaId:N}"), ct);
    }
}
