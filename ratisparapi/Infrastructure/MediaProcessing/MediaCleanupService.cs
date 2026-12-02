using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Options;
using ratisparapi.Core.Enums;
using ratisparapi.Infrastructure.Persistence;
using ratisparapi.Infrastructure.Storage;

namespace ratisparapi.Infrastructure.MediaProcessing;

/// <summary>Idempotent housekeeping for uploads and media files. Scheduled as recurring background jobs.</summary>
public sealed class MediaCleanupService(
    AppDbContext db,
    IStorageService storage,
    IUploadTempStore temp,
    StoragePaths paths,
    TimeProvider clock,
    IOptions<MediaUploadOptions> options,
    ILogger<MediaCleanupService> logger)
{
    private static readonly MediaStatus[] OpenSession = [MediaStatus.PendingUpload, MediaStatus.Uploading, MediaStatus.Uploaded];

    /// <summary>Abandoned or expired upload sessions: temp bytes removed, session closed.</summary>
    public async Task<int> CleanupExpiredUploadsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var sessions = await db.MediaUploadSessions
            .Where(s => s.MediaFileId == null && s.ExpiresAt < now && OpenSession.Contains(s.Status)).Take(500).ToListAsync(ct);
        foreach (var s in sessions)
        {
            temp.Delete(s.TempStorageKey);
            s.Status = MediaStatus.Deleted;
        }
        await db.SaveChangesAsync(ct);
        return sessions.Count;
    }

    /// <summary>Temporary files older than 24 hours that no open session references.</summary>
    public async Task<int> CleanupTemporaryFilesAsync(CancellationToken ct)
    {
        var cutoff = DateTime.UtcNow.AddHours(-24);
        var active = (await db.MediaUploadSessions.AsNoTracking()
                .Where(s => s.Status == MediaStatus.PendingUpload || s.Status == MediaStatus.Uploading || s.Status == MediaStatus.Uploaded)
                .Select(s => s.TempStorageKey).ToListAsync(ct))
            .Select(k => Path.GetFullPath(temp.GetPath(k))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(paths.TemporaryRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff && !active.Contains(Path.GetFullPath(file)))
                {
                    File.Delete(file);
                    deleted++;
                }
            }
            catch (IOException ex) { logger.LogDebug(ex, "Could not delete temp file"); }
        }
        return deleted;
    }

    /// <summary>Chat files uploaded but never sent within the configured window are deleted.</summary>
    public async Task<int> CleanupUnattachedChatMediaAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddHours(-options.Value.UnattachedChatMediaHours);
        var chatPurposes = new[] { MediaPurpose.ChatImage, MediaPurpose.ChatVideo, MediaPurpose.ChatAudio, MediaPurpose.VoiceNote };
        return await db.MediaFiles
            .Where(m => chatPurposes.Contains(m.Purpose) && m.CreatedAt < cutoff && m.Status != MediaStatus.Deleted
                        && !db.MessageAttachments.Any(a => a.MediaFileId == m.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MediaStatus.Deleted).SetProperty(m => m.DeletedAt, now), ct);
    }

    /// <summary>
    /// Securely removes bytes of deleted, rejected or failed media after the retention period, unless the file is held as report
    /// evidence. Database rows are kept (with a purged marker) for auditing.
    /// </summary>
    public async Task<int> PurgeDeletedMediaAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-options.Value.DeletedMediaRetentionDays);
        var candidates = await db.MediaFiles.IgnoreQueryFilters()
            .Where(m => ((m.Status == MediaStatus.Deleted && m.DeletedAt < cutoff)
                         || ((m.Status == MediaStatus.Rejected || m.Status == MediaStatus.Failed) && m.UpdatedAt < cutoff))
                        && !m.StorageKey.StartsWith("purged/")
                        && !db.Reports.Any(r => r.MediaFileId == m.Id && r.Status != ReportStatus.Dismissed && r.Status != ReportStatus.ActionTaken)
                        && !db.ReportEvidence.Any(e => e.MediaFileId == m.Id && e.RetainUntil > now))
            .Include(m => m.Variants)
            .Take(200).ToListAsync(ct);

        foreach (var m in candidates)
        {
            try
            {
                if (!m.StorageKey.StartsWith("temp/")) await storage.DeleteAsync(m.StorageKey, ct);
                foreach (var v in m.Variants) await storage.DeleteAsync(v.StorageKey, ct);
                db.MediaVariants.RemoveRange(m.Variants);
                m.StorageKey = $"purged/{m.Id:N}";
                m.Status = m.Status == MediaStatus.Deleted ? MediaStatus.Deleted : m.Status;
                m.DeletedAt ??= now;
                m.WaveformJson = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Failed to purge media {MediaId}", m.Id);
            }
        }
        await db.SaveChangesAsync(ct);
        return candidates.Count;
    }

    /// <summary>Logs storage usage and warns when free space is low.</summary>
    public Task<long> CheckStorageAsync(long minFreeBytes)
    {
        var free = temp.AvailableFreeSpace;
        if (free < minFreeBytes) logger.LogError("Storage volume low on space: {FreeGb:0.0} GB free", free / 1024d / 1024 / 1024);
        else logger.LogInformation("Storage volume free space: {FreeGb:0.0} GB", free / 1024d / 1024 / 1024);
        return Task.FromResult(free);
    }
}
