using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Options;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Models.Domain;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Infrastructure.MediaProcessing;

/// <summary>
/// Processes one uploaded file: malware scan → probe/validate → transcode/resize (metadata stripped) → variants → moderation routing →
/// move to permanent storage → update the database → notify the owner. Every step uses server-generated paths only.
/// </summary>
public sealed class MediaProcessor(
    AppDbContext db,
    IStorageService storage,
    IUploadTempStore temp,
    IMalwareScanner scanner,
    FfmpegRunner ffmpeg,
    IRealtimeNotifier realtime,
    INotificationService notifications,
    IAuditLogger audit,
    TimeProvider clock,
    IOptions<MediaUploadOptions> uploadOptions,
    IOptions<ModerationOptions> moderationOptions,
    IOptions<FfmpegOptions> ffmpegOptions,
    ILogger<MediaProcessor> logger)
{
    private readonly MediaUploadOptions _u = uploadOptions.Value;
    private readonly ModerationOptions _m = moderationOptions.Value;

    private sealed record Produced(string LocalPath, string ContentType, string Extension, int? Width, int? Height, int? DurationMs, string? Waveform,
        List<(MediaVariantType Type, string Path, int Width, int Height)> Variants);

    public async Task ProcessAsync(Guid mediaId, CancellationToken ct)
    {
        var media = await db.MediaFiles.FirstOrDefaultAsync(m => m.Id == mediaId, ct);
        if (media is null || media.Status != MediaStatus.Processing) return;
        var session = await db.MediaUploadSessions.FirstOrDefaultAsync(s => s.MediaFileId == mediaId, ct);
        if (session is null)
        {
            await FailAsync(media, "Upload data is missing.", permanent: true, ct);
            return;
        }

        var input = temp.GetPath(session.TempStorageKey);
        var scratch = new List<string>();
        try
        {
            if (!File.Exists(input)) throw new MediaProcessingException("Upload data is missing.");

            // 1. Malware scan
            var scan = await scanner.ScanAsync(input, ct);
            if (scan.Scanned && !scan.Clean)
            {
                var quarantineKey = temp.Quarantine(session.TempStorageKey);
                media.Status = MediaStatus.Rejected;
                media.RejectionReason = "The file was flagged as unsafe.";
                await audit.WriteAsync(null, "media.malware_detected", "MediaFiles", media.Id.ToString(),
                    new { scan.Signature, quarantineKey, media.OwnerId }, ct);
                await db.SaveChangesAsync(ct);
                await NotifyAsync(media, ct);
                return;
            }
            if (!scan.Scanned)
            {
                if (_m.RequireMalwareScan) throw new MediaProcessingException("Malware scanning is required but unavailable.") { Permanent = false };
                logger.LogDebug("Media {MediaId} not malware-scanned: {Reason}", media.Id, scan.Error);
            }

            // 2-4. Validate, convert and create variants
            var limit = _u.Limits[media.Purpose];
            var produced = media.Kind switch
            {
                MediaKind.Image => ProcessImage(input, scratch),
                MediaKind.Video => await ProcessVideoAsync(input, limit, scratch, ct),
                _ => await ProcessAudioAsync(input, limit, media.Purpose, scratch, ct)
            };

            // 5. Upload to permanent storage under server-generated keys
            var now = clock.GetUtcNow().UtcDateTime;
            var datePath = now.ToString("yyyy/MM", CultureInfo.InvariantCulture);
            var key = $"{FileSignatures.FolderForPurpose(media.Purpose)}/{datePath}/{media.Id:N}{produced.Extension}";
            await storage.SaveFileAsync(key, produced.LocalPath, produced.ContentType, ct);

            var variants = new List<MediaVariants>();
            foreach (var v in produced.Variants)
            {
                var vKey = $"Thumbnails/{datePath}/{media.Id:N}_{v.Type.ToString().ToLowerInvariant()}.jpg";
                await storage.SaveFileAsync(vKey, v.Path, "image/jpeg", ct);
                variants.Add(new MediaVariants
                {
                    MediaFileId = media.Id, VariantType = v.Type, StorageKey = vKey, ContentType = "image/jpeg",
                    SizeBytes = new FileInfo(v.Path).Length, Width = v.Width, Height = v.Height, CreatedAt = now
                });
            }

            // 6. Moderation routing (explicit manual review when required; no automated provider is assumed)
            var requiresReview = FileSignatures.IsProfile(media.Purpose) ? _m.ProfileMediaRequiresReview
                : FileSignatures.IsChat(media.Purpose) ? _m.ChatMediaRequiresReview
                : media.Purpose is MediaPurpose.VerificationSelfie or MediaPurpose.VerificationDocument && _m.VerificationRequiresReview;

            await db.MediaVariants.Where(v => v.MediaFileId == media.Id).ExecuteDeleteAsync(ct); // idempotent on retry
            db.MediaVariants.AddRange(variants);
            media.StorageKey = key;
            media.ContentType = produced.ContentType;
            media.SizeBytes = new FileInfo(produced.LocalPath).Length;
            media.Width = produced.Width;
            media.Height = produced.Height;
            media.DurationMs = produced.DurationMs;
            media.WaveformJson = produced.Waveform;
            media.ProcessingError = null;
            if (requiresReview)
            {
                media.Status = MediaStatus.PendingModeration;
                db.MediaModerationResults.Add(new MediaModerationResults
                {
                    MediaFileId = media.Id, Provider = "manual", Decision = ModerationDecision.Pending, CreatedAt = now,
                    Notes = "Queued for manual review"
                });
            }
            else
            {
                media.Status = MediaStatus.Ready;
                media.ReadyAt = now;
            }
            session.Status = MediaStatus.Uploaded;
            await db.SaveChangesAsync(ct);

            temp.Delete(session.TempStorageKey);
            await NotifyAsync(media, ct);
        }
        catch (MediaProcessingException ex)
        {
            logger.LogWarning("Media {MediaId} processing failed: {Message} ({Detail})", media.Id, ex.Message, Truncate(ex.Detail));
            await FailAsync(media, ex.Message, ex.Permanent, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Media {MediaId} processing crashed", media.Id);
            await FailAsync(media, "Processing failed. Please upload the file again.", permanent: false, ct);
        }
        finally
        {
            foreach (var f in scratch)
                try { if (File.Exists(f)) File.Delete(f); } catch { /* best effort */ }
        }
    }

    private Produced ProcessImage(string input, List<string> scratch)
    {
        string Scratch() { var p = temp.NewScratchPath(".jpg"); scratch.Add(p); return p; }
        var main = Scratch();
        var thumb = Scratch();
        var medium = Scratch();
        var outputs = ImageProcessor.Render(input,
            [(_u.MaxImageDimension, main, 85), (320, thumb, 80), (800, medium, 82)], _u.MaxImageMegapixels);
        return new Produced(main, "image/jpeg", ".jpg", outputs[0].Width, outputs[0].Height, null, null,
            [(MediaVariantType.Thumbnail, thumb, outputs[1].Width, outputs[1].Height), (MediaVariantType.Medium, medium, outputs[2].Width, outputs[2].Height)]);
    }

    private async Task<Produced> ProcessVideoAsync(string input, MediaPurposeLimit limit, List<string> scratch, CancellationToken ct)
    {
        var probe = await ffmpeg.ProbeAsync(input, ct);
        if (!probe.HasVideo) throw new MediaProcessingException("The file does not contain a video stream.");
        if (probe.DurationSeconds <= 0) throw new MediaProcessingException("The video duration could not be determined.");
        if (probe.DurationSeconds > limit.MaxDurationSeconds + 0.5)
            throw new MediaProcessingException($"Videos can be at most {limit.MaxDurationSeconds} seconds long.");
        if ((probe.Width ?? 0) > _u.MaxVideoInputDimension || (probe.Height ?? 0) > _u.MaxVideoInputDimension)
            throw new MediaProcessingException($"Video resolution is limited to {_u.MaxVideoInputDimension}px.");

        var output = temp.NewScratchPath(".mp4"); scratch.Add(output);
        var max = _u.VideoOutputMaxDimension;
        // H.264/AAC MP4 with faststart for progressive playback; metadata stripped; scaled so the longest edge ≤ max (even dimensions).
        await ffmpeg.RunFfmpegAsync(
        [
            "-i", input,
            "-map", "0:v:0", "-map", "0:a:0?",
            "-vf", $"scale='if(gt(iw,ih),min({max},iw),-2)':'if(gt(iw,ih),-2,min({max},ih))',format=yuv420p",
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-profile:v", "high",
            "-c:a", "aac", "-b:a", "128k", "-ac", "2",
            "-movflags", "+faststart", "-map_metadata", "-1", "-map_chapters", "-1",
            "-t", limit.MaxDurationSeconds.ToString(CultureInfo.InvariantCulture),
            output
        ], ct);

        var outProbe = await ffmpeg.ProbeAsync(output, ct);
        var poster = temp.NewScratchPath(".jpg"); scratch.Add(poster);
        var seek = outProbe.DurationSeconds > 2 ? "1" : "0";
        await ffmpeg.RunFfmpegAsync(["-ss", seek, "-i", output, "-frames:v", "1", "-q:v", "3", poster], ct);
        var thumb = temp.NewScratchPath(".jpg"); scratch.Add(thumb);
        var thumbs = ImageProcessor.Render(poster, [(320, thumb, 80)], _u.MaxImageMegapixels);
        var (pw, ph) = ImageProcessor.ReadSize(poster);

        return new Produced(output, "video/mp4", ".mp4", outProbe.Width, outProbe.Height, (int)Math.Round(outProbe.DurationSeconds * 1000), null,
            [(MediaVariantType.Poster, poster, pw, ph), (MediaVariantType.Thumbnail, thumb, thumbs[0].Width, thumbs[0].Height)]);
    }

    private async Task<Produced> ProcessAudioAsync(string input, MediaPurposeLimit limit, MediaPurpose purpose, List<string> scratch, CancellationToken ct)
    {
        var probe = await ffmpeg.ProbeAsync(input, ct);
        if (!probe.HasAudio) throw new MediaProcessingException("The file does not contain an audio stream.");
        if (probe.DurationSeconds <= 0) throw new MediaProcessingException("The audio duration could not be determined.");
        if (probe.DurationSeconds > limit.MaxDurationSeconds + 0.5)
            throw new MediaProcessingException($"Audio can be at most {limit.MaxDurationSeconds / 60.0:0.#} minutes long.");

        var voice = purpose is MediaPurpose.VoiceNote or MediaPurpose.ProfileVoiceIntro;
        var output = temp.NewScratchPath(".m4a"); scratch.Add(output);
        await ffmpeg.RunFfmpegAsync(
        [
            "-i", input, "-vn", "-map", "0:a:0",
            "-c:a", "aac", "-b:a", voice ? "64k" : "128k", "-ac", voice ? "1" : "2",
            "-movflags", "+faststart", "-map_metadata", "-1",
            "-t", limit.MaxDurationSeconds.ToString(CultureInfo.InvariantCulture),
            output
        ], ct);

        var outProbe = await ffmpeg.ProbeAsync(output, ct);
        var waveform = await BuildWaveformAsync(output, outProbe.DurationSeconds, ct);
        return new Produced(output, "audio/mp4", ".m4a", null, null, (int)Math.Round(outProbe.DurationSeconds * 1000), waveform, []);
    }

    /// <summary>64 normalised peak values (0-100) from 8 kHz mono PCM, for drawing voice-note waveforms.</summary>
    private async Task<string> BuildWaveformAsync(string audio, double duration, CancellationToken ct)
    {
        const int buckets = 64;
        var pcm = await ffmpeg.RunFfmpegToBytesAsync(["-i", audio, "-ac", "1", "-ar", "8000", "-f", "s16le", "-"], ct);
        var samples = pcm.Length / 2;
        var peaks = new int[buckets];
        if (samples > 0)
        {
            var perBucket = Math.Max(1, samples / buckets);
            var max = 1;
            var raw = new int[buckets];
            for (var b = 0; b < buckets; b++)
            {
                var start = b * perBucket;
                var end = b == buckets - 1 ? samples : Math.Min(samples, start + perBucket);
                var peak = 0;
                for (var i = start; i < end; i++)
                {
                    var v = Math.Abs((int)BitConverter.ToInt16(pcm, i * 2));
                    if (v > peak) peak = v;
                }
                raw[b] = peak;
                if (peak > max) max = peak;
            }
            for (var b = 0; b < buckets; b++) peaks[b] = (int)Math.Round(100.0 * raw[b] / max);
        }
        return JsonSerializer.Serialize(peaks);
    }

    private async Task FailAsync(MediaFiles media, string reason, bool permanent, CancellationToken ct)
    {
        media.ProcessingAttempts++;
        media.ProcessingError = Truncate(reason);
        var exhausted = media.ProcessingAttempts >= ffmpegOptions.Value.MaxProcessingAttempts;
        if (permanent || exhausted)
        {
            media.Status = permanent ? MediaStatus.Rejected : MediaStatus.Failed;
            media.RejectionReason = permanent ? reason : null;
            var session = await db.MediaUploadSessions.FirstOrDefaultAsync(s => s.MediaFileId == media.Id, ct);
            if (session is not null)
            {
                temp.Delete(session.TempStorageKey);
                session.Status = media.Status;
            }
        }
        else
        {
            media.Status = MediaStatus.Uploaded; // picked up again by the worker after a back-off
        }
        await db.SaveChangesAsync(CancellationToken.None);
        if (media.Status is MediaStatus.Rejected or MediaStatus.Failed) await NotifyAsync(media, CancellationToken.None);
    }

    private async Task NotifyAsync(MediaFiles media, CancellationToken ct)
    {
        try
        {
            var ok = media.Status is MediaStatus.Ready or MediaStatus.PendingModeration;
            await realtime.SendToUserAsync(media.OwnerId,
                ok ? RealtimeEvents.MediaProcessingCompleted : RealtimeEvents.MediaProcessingFailed,
                new MediaProcessedEventDto(media.Id, media.Status, ok ? null : media.RejectionReason ?? "Processing failed."), ct);
            if (media.Status == MediaStatus.Rejected)
                await notifications.NotifyAsync(new NotificationRequest(media.OwnerId, NotificationType.MediaRejected, "Upload not accepted",
                    media.RejectionReason ?? "Your file could not be processed.",
                    new Dictionary<string, string> { ["mediaId"] = media.Id.ToString() }, DeduplicationKey: $"media-rejected:{media.Id:N}", Push: false), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Media completion notification failed");
        }
    }

    private static string? Truncate(string? s) => s is null ? null : s.Length > 1000 ? s[..1000] : s;
}
