using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Media;

/// <summary>
/// Upload lifecycle: create session → stream bytes (single request or numbered chunks) into local temporary storage →
/// complete (size + signature + checksum checks) → background processing. Large files are never buffered in memory.
/// </summary>
public interface IMediaUploadService
{
    Task<MediaUploadResponseDto> CreateAsync(Guid userId, MediaUploadRequestDto request, CancellationToken ct);
    Task<MediaUploadResponseDto> UploadContentAsync(Guid userId, Guid uploadId, Stream body, CancellationToken ct);
    Task<MediaUploadResponseDto> UploadChunkAsync(Guid userId, Guid uploadId, int chunkNumber, Stream body, CancellationToken ct);
    Task<MediaUploadResponseDto> CompleteAsync(Guid userId, Guid uploadId, CancellationToken ct);
    Task CancelAsync(Guid userId, Guid uploadId, CancellationToken ct);
}

public sealed class MediaUploadService(
    IAppDbContext db,
    IUploadTempStore temp,
    IMediaProcessingSignal processing,
    IAccountGuard guard,
    TimeProvider clock,
    IOptions<MediaUploadOptions> uploadOptions,
    IOptions<FileStorageOptions> storageOptions,
    ILogger<MediaUploadService> logger) : IMediaUploadService
{
    private readonly MediaUploadOptions _o = uploadOptions.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static readonly MediaStatus[] OpenStatuses = [MediaStatus.PendingUpload, MediaStatus.Uploading];

    public async Task<MediaUploadResponseDto> CreateAsync(Guid userId, MediaUploadRequestDto r, CancellationToken ct)
    {
        await EnsureAccountMayUploadAsync(userId, r.Purpose, ct);
        if (!_o.Limits.TryGetValue(r.Purpose, out var limit))
            throw new UnsupportedMediaException("Uploads for this purpose are not supported.");

        var contentType = r.ContentType.Split(';')[0].Trim().ToLowerInvariant();
        if (!limit.AllowedContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            throw new UnsupportedMediaException($"'{contentType}' is not allowed for {r.Purpose}. Allowed: {string.Join(", ", limit.AllowedContentTypes)}.");
        if (r.SizeBytes > limit.MaxBytes)
            throw new PayloadTooLargeException($"The file exceeds the {limit.MaxBytes / (1024 * 1024)} MB limit for {r.Purpose}.");

        var now = Now;
        var pending = await db.MediaUploadSessions.CountAsync(s => s.UserId == userId && OpenStatuses.Contains(s.Status) && s.ExpiresAt > now, ct);
        if (pending >= _o.MaxPendingUploadsPerUser)
            throw new LimitReachedException("Too many uploads in progress. Finish or cancel some first.");

        var used = await db.MediaFiles.Where(m => m.OwnerId == userId).SumAsync(m => (long?)m.SizeBytes, ct) ?? 0;
        var reserved = await db.MediaUploadSessions.Where(s => s.UserId == userId && OpenStatuses.Contains(s.Status) && s.ExpiresAt > now)
            .SumAsync(s => (long?)s.DeclaredSizeBytes, ct) ?? 0;
        if (used + reserved + r.SizeBytes > storageOptions.Value.PerUserQuotaBytes)
            throw new BusinessRuleException("Your storage quota is full. Delete some media and try again.", ErrorCodes.QuotaExceeded);

        if (temp.AvailableFreeSpace < storageOptions.Value.MinFreeDiskBytes + r.SizeBytes)
        {
            logger.LogError("Upload refused: storage volume below the free-space threshold");
            throw new ServiceUnavailableException("Uploads are temporarily unavailable. Please try again later.");
        }

        var chunked = r.Chunked == true || r.SizeBytes > _o.MaxSingleRequestBytes;
        var session = new MediaUploadSessions
        {
            UserId = userId, Purpose = r.Purpose, Status = MediaStatus.PendingUpload, DeclaredContentType = contentType,
            DeclaredSizeBytes = r.SizeBytes, DeclaredFileName = SanitizeFileName(r.FileName),
            CreatedAt = now, ExpiresAt = now.AddMinutes(_o.UploadSessionExpiryMinutes)
        };
        session.TempStorageKey = $"uploads/{session.Id:N}.part";
        if (chunked)
        {
            session.ChunkSizeBytes = _o.ChunkSizeBytes;
            session.TotalChunks = (int)((r.SizeBytes + _o.ChunkSizeBytes - 1) / _o.ChunkSizeBytes);
        }
        db.MediaUploadSessions.Add(session);
        await db.SaveChangesAsync(ct);
        return ToDto(session);
    }

    public async Task<MediaUploadResponseDto> UploadContentAsync(Guid userId, Guid uploadId, Stream body, CancellationToken ct)
    {
        var session = await LoadOpenAsync(userId, uploadId, ct);
        if (session.TotalChunks is not null)
            throw new BusinessRuleException("This upload uses chunked mode. Send chunks to /chunks/{n}.", ErrorCodes.ValidationFailed);

        session.Status = MediaStatus.Uploading;
        await db.SaveChangesAsync(ct);
        long written;
        try
        {
            written = await temp.WriteAsync(session.TempStorageKey, 0, body, session.DeclaredSizeBytes, ct);
        }
        catch (PayloadTooLargeException)
        {
            temp.Delete(session.TempStorageKey);
            session.Status = MediaStatus.PendingUpload;
            session.ReceivedBytes = 0;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        session.ReceivedBytes = written;
        session.Status = written == session.DeclaredSizeBytes ? MediaStatus.Uploaded : MediaStatus.Uploading;
        await db.SaveChangesAsync(ct);
        return ToDto(session);
    }

    public async Task<MediaUploadResponseDto> UploadChunkAsync(Guid userId, Guid uploadId, int chunkNumber, Stream body, CancellationToken ct)
    {
        var session = await LoadOpenAsync(userId, uploadId, ct);
        if (session.TotalChunks is not { } total || session.ChunkSizeBytes is not { } size)
            throw new BusinessRuleException("This upload uses single-request mode. PUT the file to /content.", ErrorCodes.ValidationFailed);
        if (chunkNumber < 0 || chunkNumber >= total)
            throw new RequestValidationException("chunkNumber", $"Chunk numbers run from 0 to {total - 1}.");

        var offset = (long)chunkNumber * size;
        var expected = Math.Min(size, session.DeclaredSizeBytes - offset);
        var written = await temp.WriteAsync(session.TempStorageKey, offset, body, offset + expected, ct);
        if (written != expected)
            throw new RequestValidationException("chunk", $"Chunk {chunkNumber} must be exactly {expected} bytes (received {written}).");

        // Re-read inside a concurrency-checked update so parallel chunk requests don't lose each other's bookkeeping.
        for (var attempt = 0; ; attempt++)
        {
            var received = ParseChunks(session.ReceivedChunks);
            received.Add(chunkNumber);
            session.ReceivedChunks = string.Join(',', received.Order());
            session.ReceivedBytes = received.Sum(n => Math.Min(size, session.DeclaredSizeBytes - (long)n * size));
            session.Status = received.Count == total ? MediaStatus.Uploaded : MediaStatus.Uploading;
            try
            {
                await db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 5)
            {
                var entry = ((DbContext)db).Entry(session);
                await entry.ReloadAsync(ct);
            }
        }
        return ToDto(session);
    }

    public async Task<MediaUploadResponseDto> CompleteAsync(Guid userId, Guid uploadId, CancellationToken ct)
    {
        var session = await db.MediaUploadSessions.FirstOrDefaultAsync(s => s.Id == uploadId && s.UserId == userId, ct)
                      ?? throw new NotFoundException("Upload not found.");
        if (session.MediaFileId is not null) return ToDto(session); // idempotent: already completed
        if (session.ExpiresAt <= Now || session.Status is MediaStatus.Deleted or MediaStatus.Failed)
            throw new BusinessRuleException("This upload has expired. Start a new one.", ErrorCodes.UploadExpired);

        var length = temp.GetLength(session.TempStorageKey);
        if (session.Status != MediaStatus.Uploaded || length != session.DeclaredSizeBytes)
            throw new BusinessRuleException($"The upload is incomplete ({length} of {session.DeclaredSizeBytes} bytes received).", ErrorCodes.MediaInvalid);

        var path = temp.GetPath(session.TempStorageKey);
        var detected = await FileSignatures.DetectAsync(path, ct);
        var expectedKind = FileSignatures.KindForPurpose(session.Purpose);
        // MP4 containers holding only audio are allowed for audio purposes; ffprobe confirms the streams during processing.
        var kindOk = detected is not null && (detected.Kind == expectedKind || (expectedKind == MediaKind.Audio && detected.Format == "mp4"));
        if (!kindOk)
        {
            temp.Delete(session.TempStorageKey);
            session.Status = MediaStatus.Rejected;
            await db.SaveChangesAsync(ct);
            throw new UnsupportedMediaException("The file content does not match an allowed format for this upload.", ErrorCodes.MediaInvalid);
        }

        string checksum;
        await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            checksum = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();

        var now = Now;
        var media = new MediaFiles
        {
            OwnerId = userId, Kind = expectedKind, Purpose = session.Purpose, Status = MediaStatus.Uploaded,
            StorageKey = "temp/" + session.TempStorageKey, // replaced with the permanent key after processing
            OriginalFileName = session.DeclaredFileName, ContentType = detected!.CanonicalContentType, SizeBytes = length,
            ChecksumSha256 = checksum, CreatedAt = now
        };
        db.MediaFiles.Add(media);
        session.MediaFileId = media.Id;
        session.CompletedAt = now;
        await db.SaveChangesAsync(ct);

        processing.Signal();
        return ToDto(session) with { Status = MediaStatus.Processing };
    }

    public async Task CancelAsync(Guid userId, Guid uploadId, CancellationToken ct)
    {
        var session = await db.MediaUploadSessions.FirstOrDefaultAsync(s => s.Id == uploadId && s.UserId == userId, ct)
                      ?? throw new NotFoundException("Upload not found.");
        if (session.MediaFileId is not null)
            throw new ConflictException("This upload has already been completed. Delete the media instead.");
        temp.Delete(session.TempStorageKey);
        session.Status = MediaStatus.Deleted;
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureAccountMayUploadAsync(Guid userId, MediaPurpose purpose, CancellationToken ct)
    {
        if (FileSignatures.IsRestricted(purpose))
        {
            // Verification/report uploads remain possible for restricted (but not banned/deleted) accounts.
            var status = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (AccountStatus?)u.AccountStatus).FirstOrDefaultAsync(ct);
            if (status is null or AccountStatus.Banned or AccountStatus.Deleted) throw new ForbiddenException();
            return;
        }
        await guard.RequireActiveAsync(userId, ct);
        if (FileSignatures.IsChat(purpose))
        {
            var enabled = await db.FeatureFlags.AsNoTracking().Where(f => f.Key == "chat.media.enabled").Select(f => (bool?)f.IsEnabled).FirstOrDefaultAsync(ct);
            if (enabled == false) throw new ForbiddenException("Media messages are temporarily disabled.", ErrorCodes.FeatureDisabled);
        }
    }

    private async Task<MediaUploadSessions> LoadOpenAsync(Guid userId, Guid uploadId, CancellationToken ct)
    {
        var session = await db.MediaUploadSessions.FirstOrDefaultAsync(s => s.Id == uploadId && s.UserId == userId, ct)
                      ?? throw new NotFoundException("Upload not found.");
        if (session.MediaFileId is not null) throw new ConflictException("This upload has already been completed.");
        if (session.ExpiresAt <= Now || session.Status is MediaStatus.Deleted or MediaStatus.Rejected or MediaStatus.Failed)
            throw new BusinessRuleException("This upload has expired. Start a new one.", ErrorCodes.UploadExpired);
        return session;
    }

    private static HashSet<int> ParseChunks(string? s) =>
        string.IsNullOrEmpty(s) ? [] : s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();

    private static string? SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var file = Path.GetFileName(name.Replace('\\', '/'));
        var clean = new string(file.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
        return clean.Length == 0 ? null : clean.Length > 255 ? clean[..255] : clean;
    }

    private static MediaUploadResponseDto ToDto(MediaUploadSessions s) => new(
        s.Id, s.Purpose, s.TotalChunks is null ? UploadMode.Single : UploadMode.Chunked, s.Status, s.DeclaredSizeBytes, s.ReceivedBytes,
        s.ChunkSizeBytes, s.TotalChunks, ParseChunks(s.ReceivedChunks).Order().ToList(), s.ExpiresAt, s.MediaFileId,
        s.TotalChunks is null ? $"/api/v1/media/uploads/{s.Id}/content" : $"/api/v1/media/uploads/{s.Id}/chunks/{{chunkNumber}}");
}
