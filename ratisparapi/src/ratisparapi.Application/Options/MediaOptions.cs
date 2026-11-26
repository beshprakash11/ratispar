using System.ComponentModel.DataAnnotations;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Options;

public sealed class FileStorageOptions
{
    public const string Section = "FileStorage";
    /// <summary>Local (default), S3 or AzureBlob. Temporary upload chunks always stay on local disk.</summary>
    public string Provider { get; set; } = "Local";
    /// <summary>Root folder for local storage and temporary uploads. Relative paths resolve against the app's content root. Must be outside wwwroot.</summary>
    [Required] public string RootPath { get; set; } = "Storage";
    public long PerUserQuotaBytes { get; set; } = 2L * 1024 * 1024 * 1024;
    /// <summary>New uploads are refused (503) when free disk space on the storage volume drops below this.</summary>
    public long MinFreeDiskBytes { get; set; } = 5L * 1024 * 1024 * 1024;
    public S3StorageOptions S3 { get; set; } = new();
    public AzureBlobStorageOptions AzureBlob { get; set; } = new();
}

public sealed class S3StorageOptions
{
    public string? ServiceUrl { get; set; }
    public string? Region { get; set; }
    public string? Bucket { get; set; }
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
    public bool ForcePathStyle { get; set; } = true;
}

public sealed class AzureBlobStorageOptions
{
    public string? ConnectionString { get; set; }
    public string? Container { get; set; }
}

public sealed class MediaPurposeLimit
{
    public long MaxBytes { get; set; }
    /// <summary>0 for images.</summary>
    public int MaxDurationSeconds { get; set; }
    public string[] AllowedContentTypes { get; set; } = [];
}

public sealed class MediaUploadOptions
{
    public const string Section = "MediaUploadLimits";
    [Range(1, 30)] public int MaxProfilePhotos { get; set; } = 9;
    [Range(0, 5)] public int MaxProfileVideos { get; set; } = 1;
    [Range(0, 5)] public int MaxProfileVoiceIntros { get; set; } = 1;
    [Range(256 * 1024, 8 * 1024 * 1024)] public int ChunkSizeBytes { get; set; } = 5 * 1024 * 1024;
    /// <summary>Uploads larger than this must use chunked mode.</summary>
    public long MaxSingleRequestBytes { get; set; } = 110L * 1024 * 1024;
    [Range(5, 1440)] public int UploadSessionExpiryMinutes { get; set; } = 60;
    [Range(1, 1440)] public int AccessUrlExpiryMinutes { get; set; } = 15;
    [Range(1, 50)] public int MaxPendingUploadsPerUser { get; set; } = 10;
    [Range(256, 8192)] public int MaxImageDimension { get; set; } = 1600;
    [Range(1, 200)] public int MaxImageMegapixels { get; set; } = 50;
    [Range(240, 4096)] public int MaxVideoInputDimension { get; set; } = 4096;
    [Range(240, 2160)] public int VideoOutputMaxDimension { get; set; } = 1280;
    /// <summary>Hours after which a ready chat file that was never sent is deleted.</summary>
    [Range(1, 720)] public int UnattachedChatMediaHours { get; set; } = 24;
    /// <summary>Days a deleted file's bytes are kept before secure deletion (unless held as report evidence).</summary>
    [Range(0, 365)] public int DeletedMediaRetentionDays { get; set; } = 7;

    public Dictionary<MediaPurpose, MediaPurposeLimit> Limits { get; set; } = new()
    {
        [MediaPurpose.ProfilePhoto] = new() { MaxBytes = 10 * MB, AllowedContentTypes = ["image/jpeg", "image/png", "image/webp"] },
        [MediaPurpose.ChatImage] = new() { MaxBytes = 15 * MB, AllowedContentTypes = ["image/jpeg", "image/png", "image/webp"] },
        [MediaPurpose.ProfileVideo] = new() { MaxBytes = 100 * MB, MaxDurationSeconds = 60, AllowedContentTypes = ["video/mp4", "video/quicktime", "video/webm"] },
        [MediaPurpose.ChatVideo] = new() { MaxBytes = 100 * MB, MaxDurationSeconds = 120, AllowedContentTypes = ["video/mp4", "video/quicktime", "video/webm"] },
        [MediaPurpose.VoiceNote] = new() { MaxBytes = 10 * MB, MaxDurationSeconds = 300, AllowedContentTypes = AudioTypes },
        [MediaPurpose.ChatAudio] = new() { MaxBytes = 25 * MB, MaxDurationSeconds = 600, AllowedContentTypes = AudioTypes },
        [MediaPurpose.ProfileVoiceIntro] = new() { MaxBytes = 5 * MB, MaxDurationSeconds = 60, AllowedContentTypes = AudioTypes },
        [MediaPurpose.VerificationSelfie] = new() { MaxBytes = 10 * MB, AllowedContentTypes = ["image/jpeg", "image/png", "image/webp"] },
        [MediaPurpose.VerificationDocument] = new() { MaxBytes = 15 * MB, AllowedContentTypes = ["image/jpeg", "image/png", "image/webp"] },
        [MediaPurpose.ReportEvidence] = new() { MaxBytes = 15 * MB, AllowedContentTypes = ["image/jpeg", "image/png", "image/webp"] }
    };

    private const long MB = 1024 * 1024;
    private static readonly string[] AudioTypes =
        ["audio/mpeg", "audio/mp3", "audio/aac", "audio/mp4", "audio/x-m4a", "audio/m4a", "audio/wav", "audio/x-wav", "audio/wave", "audio/ogg", "audio/opus"];
}

public sealed class FfmpegOptions
{
    public const string Section = "FFmpeg";
    /// <summary>Full path on Windows, e.g. C:\ffmpeg\bin\ffmpeg.exe.</summary>
    [Required] public string FfmpegPath { get; set; } = "ffmpeg";
    [Required] public string FfprobePath { get; set; } = "ffprobe";
    [Range(10, 3600)] public int TimeoutSeconds { get; set; } = 600;
    [Range(1, 32)] public int MaxConcurrentJobs { get; set; } = 2;
    [Range(1, 32)] public int ThreadsPerJob { get; set; } = 2;
    [Range(1, 10)] public int MaxProcessingAttempts { get; set; } = 3;
}

public sealed class ModerationOptions
{
    public const string Section = "Moderation";
    /// <summary>
    /// With no automated provider configured, these switch on an explicit manual review queue. Media awaiting review has status
    /// PendingModeration and is only visible to its owner until a moderator approves it.
    /// </summary>
    public bool ProfileMediaRequiresReview { get; set; } = true;
    public bool ChatMediaRequiresReview { get; set; }
    public bool VerificationRequiresReview { get; set; } = true;
    /// <summary>ClamAV daemon (clamd) for malware scanning, e.g. "127.0.0.1:3310". Empty = scanning not configured.</summary>
    public string? ClamAvEndpoint { get; set; }
    /// <summary>When true and no scanner is configured, uploads are rejected instead of accepted unscanned.</summary>
    public bool RequireMalwareScan { get; set; }
    [Range(30, 3650)] public int ReportEvidenceRetentionDays { get; set; } = 365;
}
