using FluentValidation;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Media;

public sealed record MediaUploadRequestDto(MediaPurpose Purpose, string ContentType, long SizeBytes, string? FileName, bool? Chunked);

public enum UploadMode { Single = 0, Chunked = 1 }

public sealed record MediaUploadResponseDto(
    Guid UploadId,
    MediaPurpose Purpose,
    UploadMode Mode,
    MediaStatus Status,
    long DeclaredSizeBytes,
    long ReceivedBytes,
    int? ChunkSizeBytes,
    int? TotalChunks,
    IReadOnlyList<int> ReceivedChunks,
    DateTime ExpiresAt,
    Guid? MediaId,
    string UploadUrl);

/// <summary>URLs are API routes; access is authorised per request. RejectionReason is only shown to the owner.</summary>
public sealed record MediaResponseDto(
    Guid Id,
    MediaKind Kind,
    MediaPurpose Purpose,
    MediaStatus Status,
    string ContentType,
    long SizeBytes,
    int? Width,
    int? Height,
    int? DurationMs,
    string? WaveformJson,
    string? Url,
    string? ThumbnailUrl,
    string? RejectionReason,
    DateTime CreatedAt,
    DateTime? ReadyAt);

public sealed record MediaStatusDto(Guid Id, MediaStatus Status, string? Error, DateTime UpdatedAt);
public sealed record MediaAccessUrlDto(string Url, string? ThumbnailUrl, DateTime ExpiresAt);

public sealed record AttachProfileMediaDto(Guid MediaId, bool SetPrimary);
public sealed record ReorderProfileMediaDto(IReadOnlyList<Guid> MediaIds);

public sealed record MediaProcessedEventDto(Guid MediaId, MediaStatus Status, string? Reason);

public sealed class MediaUploadRequestValidator : AbstractValidator<MediaUploadRequestDto>
{
    public MediaUploadRequestValidator()
    {
        RuleFor(x => x.Purpose).IsInEnum();
        RuleFor(x => x.ContentType).NotEmpty().MaximumLength(100);
        RuleFor(x => x.SizeBytes).GreaterThan(0);
        RuleFor(x => x.FileName).MaximumLength(255);
    }
}

public sealed class ReorderProfileMediaValidator : AbstractValidator<ReorderProfileMediaDto>
{
    public ReorderProfileMediaValidator() =>
        RuleFor(x => x.MediaIds).NotEmpty().Must(i => i.Count <= 30 && i.Distinct().Count() == i.Count).WithMessage("Media ids must be distinct.");
}
