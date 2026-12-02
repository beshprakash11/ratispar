using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>Metadata only; bytes live in the configured storage provider under <see cref="StorageKey"/>.</summary>
public class MediaFiles : BaseEntity, IHasTimestamps, ISoftDeletable
{
    public Guid OwnerId { get; set; }
    public MediaKind Kind { get; set; }
    public MediaPurpose Purpose { get; set; }
    public MediaStatus Status { get; set; } = MediaStatus.PendingUpload;
    /// <summary>Server-generated relative key. Never derived from client input; never returned to clients.</summary>
    public string StorageKey { get; set; } = string.Empty;
    public string? OriginalFileName { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string? ChecksumSha256 { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? DurationMs { get; set; }
    public string? WaveformJson { get; set; }
    public string? RejectionReason { get; set; }
    public int ProcessingAttempts { get; set; }
    public string? ProcessingError { get; set; }
    public DateTime? ReadyAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Users Owner { get; set; } = null!;
    public ICollection<MediaVariants> Variants { get; set; } = new List<MediaVariants>();
}

public class MediaUploadSessions : BaseEntity
{
    public Guid UserId { get; set; }
    public MediaPurpose Purpose { get; set; }
    public MediaStatus Status { get; set; } = MediaStatus.PendingUpload;
    public string DeclaredContentType { get; set; } = string.Empty;
    public long DeclaredSizeBytes { get; set; }
    public string? DeclaredFileName { get; set; }
    public string TempStorageKey { get; set; } = string.Empty;
    public long ReceivedBytes { get; set; }
    public int? TotalChunks { get; set; }
    public int? ChunkSizeBytes { get; set; }
    /// <summary>Comma-separated chunk numbers received (chunked uploads only).</summary>
    public string? ReceivedChunks { get; set; }
    public Guid? MediaFileId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public MediaFiles? MediaFile { get; set; }
}

public class MediaVariants : BaseEntity
{
    public Guid MediaFileId { get; set; }
    public MediaVariantType VariantType { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? DurationMs { get; set; }
    public DateTime CreatedAt { get; set; }

    public MediaFiles MediaFile { get; set; } = null!;
}

public class MediaModerationResults : BaseEntity
{
    public Guid MediaFileId { get; set; }
    /// <summary>"manual" when reviewed by staff; otherwise the configured provider name.</summary>
    public string Provider { get; set; } = string.Empty;
    public ModerationDecision Decision { get; set; }
    public string? LabelsJson { get; set; }
    public double? Score { get; set; }
    public Guid? ReviewedById { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }

    public MediaFiles MediaFile { get; set; } = null!;
}
