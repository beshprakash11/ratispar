using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Features.Media;

public sealed record MediaStreamTarget(string StorageKey, string ContentType, string? LocalPath, string? RedirectUrl, string ETag);

public enum MediaVariantRequest { Main = 0, Thumbnail = 1 }

public interface IMediaService
{
    Task<MediaResponseDto> GetAsync(Guid viewerId, Guid mediaId, CancellationToken ct);
    Task<MediaStatusDto> GetStatusAsync(Guid userId, Guid mediaId, CancellationToken ct);
    Task<MediaAccessUrlDto> GetAccessUrlAsync(Guid viewerId, Guid mediaId, CancellationToken ct);
    /// <summary>Authorises the viewer against the media's current context (profile visibility, conversation access, blocks) and resolves the file.</summary>
    Task<MediaStreamTarget> ResolveStreamAsync(Guid viewerId, Guid mediaId, MediaVariantRequest variant, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid mediaId, CancellationToken ct);
    /// <summary>Validates a signed access token and returns the viewer it was issued to.</summary>
    Guid? ValidateAccessToken(string token, Guid mediaId, MediaVariantRequest variant);
}

public sealed class MediaService(
    IAppDbContext db,
    IStorageService storage,
    IConversationAccess conversations,
    IAuditLogger audit,
    ICurrentUser currentUser,
    TimeProvider clock,
    IOptions<MediaUploadOptions> uploadOptions,
    IOptions<JwtOptions> jwtOptions) : IMediaService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<MediaResponseDto> GetAsync(Guid viewerId, Guid mediaId, CancellationToken ct)
    {
        var m = await LoadAsync(mediaId, ct);
        await AuthorizeAsync(viewerId, m, ct);
        var isOwner = m.OwnerId == viewerId;
        var ready = m.Status == MediaStatus.Ready;
        return new MediaResponseDto(m.Id, m.Kind, m.Purpose, m.Status, m.ContentType, m.SizeBytes, m.Width, m.Height, m.DurationMs, m.WaveformJson,
            ready || isOwner ? ProfileReader.MediaUrl(m.Id) : null,
            (ready || isOwner) && m.HasThumbnail ? ProfileReader.ThumbnailUrl(m.Id) : null,
            isOwner ? m.RejectionReason : null, m.CreatedAt, m.ReadyAt);
    }

    public async Task<MediaStatusDto> GetStatusAsync(Guid userId, Guid mediaId, CancellationToken ct)
    {
        var m = await db.MediaFiles.AsNoTracking().Where(x => x.Id == mediaId && x.OwnerId == userId)
            .Select(x => new { x.Id, x.Status, x.RejectionReason, x.ProcessingError, x.UpdatedAt }).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Media not found.");
        var error = m.Status switch
        {
            MediaStatus.Rejected => m.RejectionReason,
            MediaStatus.Failed => "Processing failed. Please upload the file again.",
            _ => null
        };
        return new MediaStatusDto(m.Id, m.Status, error, m.UpdatedAt);
    }

    public async Task<MediaAccessUrlDto> GetAccessUrlAsync(Guid viewerId, Guid mediaId, CancellationToken ct)
    {
        var m = await LoadAsync(mediaId, ct);
        await AuthorizeAsync(viewerId, m, ct);
        if (m.Status != MediaStatus.Ready && m.OwnerId != viewerId) throw new BusinessRuleException("This media is not ready.", ErrorCodes.MediaNotReady);
        var expires = Now.AddMinutes(uploadOptions.Value.AccessUrlExpiryMinutes);
        var main = $"{ProfileReader.MediaUrl(mediaId)}?token={CreateToken(mediaId, viewerId, MediaVariantRequest.Main, expires)}";
        var thumb = m.HasThumbnail ? $"{ProfileReader.ThumbnailUrl(mediaId)}?token={CreateToken(mediaId, viewerId, MediaVariantRequest.Thumbnail, expires)}" : null;
        return new MediaAccessUrlDto(main, thumb, expires);
    }

    public async Task<MediaStreamTarget> ResolveStreamAsync(Guid viewerId, Guid mediaId, MediaVariantRequest variant, CancellationToken ct)
    {
        var m = await LoadAsync(mediaId, ct);
        await AuthorizeAsync(viewerId, m, ct);
        if (m.Status != MediaStatus.Ready && !(m.OwnerId == viewerId && m.Status is MediaStatus.PendingModeration))
            throw new BusinessRuleException("This media is not available yet.", ErrorCodes.MediaNotReady);

        string key = m.StorageKey, contentType = m.ContentType;
        if (variant == MediaVariantRequest.Thumbnail)
        {
            var v = await db.MediaVariants.AsNoTracking().Where(x => x.MediaFileId == mediaId
                    && (x.VariantType == MediaVariantType.Thumbnail || x.VariantType == MediaVariantType.Poster))
                .OrderBy(x => x.VariantType == MediaVariantType.Thumbnail ? 0 : 1)
                .Select(x => new { x.StorageKey, x.ContentType }).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("This media has no thumbnail.");
            (key, contentType) = (v.StorageKey, v.ContentType);
        }

        if (FileSignatures.IsRestricted(m.Purpose) && m.OwnerId != viewerId)
            await audit.WriteAsync(viewerId, "media.restricted_accessed", "MediaFiles", mediaId.ToString(), new { m.Purpose }, ct);

        var local = storage.TryGetLocalPath(key);
        var redirect = local is null ? await storage.GetPresignedUrlAsync(key, TimeSpan.FromMinutes(5), ct) : null;
        return new MediaStreamTarget(key, contentType, local, redirect, $"\"{mediaId:N}-{(int)variant}-{m.ReadyAt?.Ticks ?? 0}\"");
    }

    public async Task DeleteAsync(Guid userId, Guid mediaId, CancellationToken ct)
    {
        var m = await db.MediaFiles.FirstOrDefaultAsync(x => x.Id == mediaId && x.OwnerId == userId, ct) ?? throw new NotFoundException("Media not found.");
        var now = Now;
        m.Status = MediaStatus.Deleted;
        m.DeletedAt = now;
        await db.ProfileMedia.Where(p => p.MediaFileId == mediaId).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct); // bytes are removed by the cleanup job after the retention period (unless held as evidence)
    }

    // ------------------------------------------------------------------ authorisation

    private sealed record MediaInfo(Guid Id, Guid OwnerId, MediaKind Kind, MediaPurpose Purpose, MediaStatus Status, string StorageKey,
        string ContentType, long SizeBytes, int? Width, int? Height, int? DurationMs, string? WaveformJson, string? RejectionReason,
        DateTime CreatedAt, DateTime? ReadyAt, bool HasThumbnail);

    private async Task<MediaInfo> LoadAsync(Guid mediaId, CancellationToken ct) =>
        await db.MediaFiles.AsNoTracking().Where(m => m.Id == mediaId && m.Status != MediaStatus.Deleted)
            .Select(m => new MediaInfo(m.Id, m.OwnerId, m.Kind, m.Purpose, m.Status, m.StorageKey, m.ContentType, m.SizeBytes, m.Width,
                m.Height, m.DurationMs, m.WaveformJson, m.RejectionReason, m.CreatedAt, m.ReadyAt,
                m.Variants.Any(v => v.VariantType == MediaVariantType.Thumbnail || v.VariantType == MediaVariantType.Poster)))
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Media not found.");

    /// <summary>
    /// Owner: always. Profile media: owner active, no block either way, and the profile is discoverable, matched with the viewer,
    /// or the owner liked the viewer. Chat media: viewer is a participant of an active conversation where it was sent.
    /// Verification/report evidence: owner or staff only (staff access is audited).
    /// </summary>
    private async Task AuthorizeAsync(Guid viewerId, MediaInfo m, CancellationToken ct)
    {
        if (m.OwnerId == viewerId) return;
        if (await IsStaffAsync(viewerId, ct)) return; // moderators review pending, reported and verification media (restricted access is audited)
        var notFound = new NotFoundException("Media not found.");
        if (m.Status != MediaStatus.Ready && !FileSignatures.IsRestricted(m.Purpose)) throw notFound;

        if (FileSignatures.IsRestricted(m.Purpose)) throw notFound;

        var blocked = await db.Blocks.AnyAsync(b => (b.BlockerId == viewerId && b.BlockedUserId == m.OwnerId) || (b.BlockerId == m.OwnerId && b.BlockedUserId == viewerId), ct);
        if (blocked) throw notFound;

        if (FileSignatures.IsProfile(m.Purpose))
        {
            var owner = await db.Users.AsNoTracking().Where(u => u.Id == m.OwnerId)
                .Select(u => new { u.AccountStatus, u.ProfileVisibility, u.IsIncognito }).FirstOrDefaultAsync(ct);
            var linked = await db.ProfileMedia.AnyAsync(p => p.MediaFileId == m.Id, ct);
            if (owner is null || owner.AccountStatus != AccountStatus.Active || !linked) throw notFound;
            if (owner.ProfileVisibility == ProfileVisibility.Visible && !owner.IsIncognito) return;
            var (u1, u2) = viewerId.CompareTo(m.OwnerId) < 0 ? (viewerId, m.OwnerId) : (m.OwnerId, viewerId);
            if (await db.Matches.AnyAsync(x => x.User1Id == u1 && x.User2Id == u2 && x.Status == MatchStatus.Active, ct)) return;
            if (await db.Likes.AnyAsync(l => l.SenderId == m.OwnerId && l.ReceiverId == viewerId && l.Type != LikeType.Pass, ct)) return;
            throw notFound;
        }

        if (FileSignatures.IsChat(m.Purpose))
        {
            var conversationIds = await db.MessageAttachments.AsNoTracking()
                .Where(a => a.MediaFileId == m.Id && a.Message.DeletedForEveryoneAt == null
                            && !db.MessageUserStates.Any(s => s.MessageId == a.MessageId && s.UserId == viewerId))
                .Select(a => a.Message.ConversationId).Distinct().ToListAsync(ct);
            foreach (var conversationId in conversationIds)
            {
                try
                {
                    await conversations.EnsureAsync(viewerId, conversationId, requireSendable: false, ct);
                    return;
                }
                catch (AppException) { /* try the next conversation */ }
            }
        }
        throw notFound;
    }

    private async Task<bool> IsStaffAsync(Guid userId, CancellationToken ct)
    {
        if (currentUser.UserId == userId) return RoleNames.Staff.Any(currentUser.IsInRole);
        var staffRoleIds = db.Roles.Where(r => RoleNames.Staff.Contains(r.Name!)).Select(r => r.Id);
        return await db.UserRoles.AnyAsync(ur => ur.UserId == userId && staffRoleIds.Contains(ur.RoleId), ct);
    }

    // ------------------------------------------------------------------ signed access tokens

    private byte[] SigningKey => SHA256.HashData(Encoding.UTF8.GetBytes("media-url:" + jwtOptions.Value.SigningKey));

    private string CreateToken(Guid mediaId, Guid viewerId, MediaVariantRequest variant, DateTime expires)
    {
        var payload = Encoding.UTF8.GetBytes($"{mediaId:N}.{viewerId:N}.{(int)variant}.{new DateTimeOffset(expires).ToUnixTimeSeconds()}");
        var sig = HMACSHA256.HashData(SigningKey, payload);
        return Base64Url.EncodeToString(payload) + "." + Base64Url.EncodeToString(sig);
    }

    public Guid? ValidateAccessToken(string token, Guid mediaId, MediaVariantRequest variant)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 2) return null;
            var payload = Base64Url.DecodeFromChars(parts[0]);
            var sig = Base64Url.DecodeFromChars(parts[1]);
            if (!CryptographicOperations.FixedTimeEquals(sig, HMACSHA256.HashData(SigningKey, payload))) return null;
            var fields = Encoding.UTF8.GetString(payload).Split('.');
            if (fields.Length != 4 || fields[0] != mediaId.ToString("N") || fields[2] != ((int)variant).ToString()) return null;
            if (DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[3])) < clock.GetUtcNow()) return null;
            return Guid.ParseExact(fields[1], "N");
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            return null;
        }
    }
}
