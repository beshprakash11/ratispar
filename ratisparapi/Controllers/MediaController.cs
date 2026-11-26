using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Core.Exceptions;
using ratisparapi.Web;

namespace ratisparapi.Controllers;

/// <summary>
/// Photo, video and audio uploads for profiles and chats.
/// Flow: POST /media/uploads → PUT .../content (single request) or PUT .../chunks/{n} (chunked) → POST .../complete →
/// wait for MediaProcessingCompleted (SignalR) or poll /media/{id}/status → attach to a profile or send in a message.
/// </summary>
[Route(RoutePrefix + "/media")]
public sealed class MediaController(IMediaUploadService uploads, IMediaService media, IStorageService storage) : ApiControllerBase
{
    /// <summary>Single-request uploads may be up to this size; IIS requestLimits in web.config must allow it.</summary>
    public const long MaxSingleUploadRequestBytes = 115 * 1024 * 1024;
    public const long MaxChunkRequestBytes = 9 * 1024 * 1024;

    /// <summary>Start an upload. Declared type and size are checked against the limits for the purpose; the server picks single or chunked mode.</summary>
    [HttpPost("uploads"), EnableRateLimiting(RateLimitPolicies.Uploads)]
    [ProducesResponseType(typeof(ApiResponse<MediaUploadResponseDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> CreateUpload(MediaUploadRequestDto request, CancellationToken ct)
    {
        var result = await uploads.CreateAsync(UserId, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(result, "Upload created."));
    }

    /// <summary>Upload the whole file as the raw request body (Content-Type: application/octet-stream or the file's type).</summary>
    [HttpPut("uploads/{id:guid}/content")]
    [RequestSizeLimit(MaxSingleUploadRequestBytes)]
    [ProducesResponseType(typeof(ApiResponse<MediaUploadResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadContent(Guid id, CancellationToken ct) =>
        OkResponse(await uploads.UploadContentAsync(UserId, id, Request.Body, ct));

    /// <summary>Upload one chunk (0-based). Every chunk except the last must be exactly chunkSizeBytes. Re-sending a chunk is safe.</summary>
    [HttpPut("uploads/{id:guid}/chunks/{chunkNumber:int}")]
    [RequestSizeLimit(MaxChunkRequestBytes)]
    [ProducesResponseType(typeof(ApiResponse<MediaUploadResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadChunk(Guid id, int chunkNumber, CancellationToken ct) =>
        OkResponse(await uploads.UploadChunkAsync(UserId, id, chunkNumber, Request.Body, ct));

    /// <summary>Finish the upload. Verifies size and file signature, then queues processing. Calling it again is safe.</summary>
    [HttpPost("uploads/{id:guid}/complete")]
    [ProducesResponseType(typeof(ApiResponse<MediaUploadResponseDto>), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct)
    {
        var result = await uploads.CompleteAsync(UserId, id, ct);
        return Accepted(ApiResponse.Ok(result, "Upload received and queued for processing."));
    }

    [HttpDelete("uploads/{id:guid}")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        await uploads.CancelAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<MediaResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => OkResponse(await media.GetAsync(UserId, id, ct));

    /// <summary>Processing status (owner only).</summary>
    [HttpGet("{id:guid}/status")]
    [ProducesResponseType(typeof(ApiResponse<MediaStatusDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Status(Guid id, CancellationToken ct) => OkResponse(await media.GetStatusAsync(UserId, id, ct));

    /// <summary>
    /// Short-lived signed URLs usable without an Authorization header (image/video players). The viewer's access is still re-checked
    /// on every request, so revoking a match or blocking takes effect immediately.
    /// </summary>
    [HttpGet("{id:guid}/access-url")]
    [ProducesResponseType(typeof(ApiResponse<MediaAccessUrlDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AccessUrl(Guid id, CancellationToken ct) => OkResponse(await media.GetAccessUrlAsync(UserId, id, ct));

    /// <summary>Stream the file. Supports HTTP range requests (seeking in video/audio). Authenticate with a bearer token or ?token=.</summary>
    [HttpGet("{id:guid}/stream"), AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    public Task<IActionResult> Stream(Guid id, [FromQuery] string? token, CancellationToken ct) => ServeAsync(id, token, MediaVariantRequest.Main, ct);

    /// <summary>Thumbnail (images) or poster frame (videos).</summary>
    [HttpGet("{id:guid}/thumbnail"), AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public Task<IActionResult> Thumbnail(Guid id, [FromQuery] string? token, CancellationToken ct) => ServeAsync(id, token, MediaVariantRequest.Thumbnail, ct);

    /// <summary>Delete your media. Removes it from your profile; bytes are purged after the retention period.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await media.DeleteAsync(UserId, id, ct);
        return NoContent();
    }

    private async Task<IActionResult> ServeAsync(Guid id, string? token, MediaVariantRequest variant, CancellationToken ct)
    {
        Guid viewer;
        if (!string.IsNullOrEmpty(token))
            viewer = media.ValidateAccessToken(token, id, variant) ?? throw new UnauthorizedException("The media link is invalid or has expired.");
        else
            viewer = CurrentUser.UserId ?? throw new UnauthorizedException();

        var target = await media.ResolveStreamAsync(viewer, id, variant, ct);
        Response.Headers.CacheControl = "private, max-age=300";
        Response.Headers.XContentTypeOptions = "nosniff";
        if (target.RedirectUrl is not null) return Redirect(target.RedirectUrl);
        var etag = new EntityTagHeaderValue(target.ETag);
        if (target.LocalPath is not null)
            return PhysicalFile(target.LocalPath, target.ContentType, null, etag, enableRangeProcessing: true);

        var stream = await storage.OpenReadAsync(target.StorageKey, ct) ?? throw new NotFoundException("Media not found.");
        return File(stream, target.ContentType, null, etag, enableRangeProcessing: stream.CanSeek);
    }
}

/// <summary>Photos, intro video and voice intro shown on the signed-in user's profile.</summary>
[Route(RoutePrefix + "/users/me/media")]
public sealed class ProfileMediaController(IProfileMediaService profileMedia) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ProfileMediaDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) => OkResponse(await profileMedia.ListAsync(UserId, ct));

    /// <summary>Add uploaded profile media (processing, awaiting review or ready). The first photo becomes primary automatically.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ProfileMediaDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Attach(AttachProfileMediaDto request, CancellationToken ct) =>
        OkResponse(await profileMedia.AttachAsync(UserId, request, ct), "Added to profile.");

    [HttpPut("order")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ProfileMediaDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reorder(ReorderProfileMediaDto request, CancellationToken ct) =>
        OkResponse(await profileMedia.ReorderAsync(UserId, request, ct));

    [HttpPatch("{id:guid}/primary")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ProfileMediaDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetPrimary(Guid id, CancellationToken ct) => OkResponse(await profileMedia.SetPrimaryAsync(UserId, id, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        await profileMedia.RemoveAsync(UserId, id, ct);
        return NoContent();
    }
}
