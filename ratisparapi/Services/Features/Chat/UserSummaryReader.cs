using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Chat;

public interface IUserSummaryReader
{
    Task<IReadOnlyDictionary<Guid, UserSummaryDto>> GetAsync(IReadOnlyCollection<Guid> userIds, bool includePresence, CancellationToken ct = default);
}

public sealed class UserSummaryReader(IAppDbContext db, IPresenceTracker presence, TimeProvider clock) : IUserSummaryReader
{
    public async Task<IReadOnlyDictionary<Guid, UserSummaryDto>> GetAsync(IReadOnlyCollection<Guid> userIds, bool includePresence, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return new Dictionary<Guid, UserSummaryDto>();
        var ids = userIds.Distinct().ToList();
        var rows = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new
        {
            u.Id, u.DisplayName, u.DateOfBirth, u.AccountStatus, u.IsPhotoVerified, u.IsIdentityVerified,
            ShowAge = u.Settings == null || u.Settings.ShowAge,
            ShowOnline = u.Settings == null || u.Settings.ShowOnlineStatus,
            PhotoId = u.ProfileMedia
                .Where(m => m.Purpose == MediaPurpose.ProfilePhoto && m.MediaFile.Status == MediaStatus.Ready)
                .OrderByDescending(m => m.IsPrimary).ThenBy(m => m.SortOrder)
                .Select(m => (Guid?)m.MediaFileId).FirstOrDefault()
        }).ToListAsync(ct);

        IReadOnlySet<Guid> online = includePresence
            ? await presence.GetOnlineAsync(rows.Where(r => r.ShowOnline).Select(r => r.Id))
            : new HashSet<Guid>();
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        return rows.ToDictionary(r => r.Id, r =>
        {
            var available = r.AccountStatus == AccountStatus.Active;
            return new UserSummaryDto(
                r.Id,
                available ? r.DisplayName : "Unavailable member",
                available && r.ShowAge ? ProfileReader.Age(r.DateOfBirth, today) : null,
                available && r.PhotoId is { } p ? ProfileReader.MediaUrl(p) : null,
                available && r.PhotoId is { } t ? ProfileReader.ThumbnailUrl(t) : null,
                available && (r.IsPhotoVerified || r.IsIdentityVerified),
                includePresence && available && r.ShowOnline ? online.Contains(r.Id) : null,
                available);
        });
    }
}
