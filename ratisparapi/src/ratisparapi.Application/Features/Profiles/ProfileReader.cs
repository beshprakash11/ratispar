using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Features.Profiles;

/// <summary>
/// Builds profile DTOs for a batch of users with a fixed number of queries (no N+1).
/// Visibility/authorisation decisions are made by callers; this class only shapes data and applies the target's privacy settings.
/// </summary>
public interface IProfileReader
{
    Task<IReadOnlyDictionary<Guid, PublicProfileDto>> GetPublicProfilesAsync(Guid viewerId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
    Task<UserProfileDto> GetOwnProfileAsync(Guid userId, CancellationToken ct = default);
}

public sealed class ProfileReader(IAppDbContext db, TimeProvider clock) : IProfileReader
{
    public static string MediaUrl(Guid mediaId) => $"/api/v1/media/{mediaId}/stream";
    public static string ThumbnailUrl(Guid mediaId) => $"/api/v1/media/{mediaId}/thumbnail";

    private sealed record ProfileCore(
        Guid Id, string DisplayName, DateOnly DateOfBirth, Gender Gender, string? Bio, string? Occupation, string? Education, int? HeightCm,
        RelationshipGoal RelationshipGoal, LifestyleFrequency Smoking, LifestyleFrequency Drinking, LifestyleFrequency Exercise,
        PetPreference Pets, FamilyPlans FamilyPlans, DateTime LastActiveAt, bool EmailConfirmed, bool IsPhotoVerified, bool IsIdentityVerified,
        bool IsAgeVerified, bool ShowAge, bool ShowDistance, bool ShowLastActive, string? City, string? Country, double? PublicLat, double? PublicLon);

    public async Task<IReadOnlyDictionary<Guid, PublicProfileDto>> GetPublicProfilesAsync(Guid viewerId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return new Dictionary<Guid, PublicProfileDto>();
        var ids = userIds.Distinct().ToList();

        var viewerPoint = await db.UserLocations.AsNoTracking().Where(l => l.UserId == viewerId)
            .Select(l => new { Lat = l.Latitude, Lon = l.Longitude }).FirstOrDefaultAsync(ct);

        var cores = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new ProfileCore(u.Id, u.DisplayName, u.DateOfBirth, u.Gender, u.Bio, u.Occupation, u.Education, u.HeightCm,
                u.RelationshipGoal, u.Smoking, u.Drinking, u.Exercise, u.Pets, u.FamilyPlans, u.LastActiveAt, u.EmailConfirmed,
                u.IsPhotoVerified, u.IsIdentityVerified, u.IsAgeVerified,
                u.Settings == null || u.Settings.ShowAge,
                u.Settings == null || u.Settings.ShowDistance,
                u.Settings == null || u.Settings.ShowLastActive,
                u.Location != null ? u.Location.City : null,
                u.Location != null ? u.Location.Country : null,
                u.Location != null ? (double?)u.Location.PublicLatitude : null,
                u.Location != null ? (double?)u.Location.PublicLongitude : null))
            .ToListAsync(ct);

        var (interests, languages, prompts, media) = await LoadCollectionsAsync(ids, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var now = clock.GetUtcNow().UtcDateTime;

        return cores.ToDictionary(c => c.Id, c =>
        {
            int? distance = null;
            if (c.ShowDistance && viewerPoint is not null && c.PublicLat is not null && c.PublicLon is not null && c.Id != viewerId)
                distance = GeoMath.DisplayKm(GeoMath.HaversineKm(viewerPoint.Lat, viewerPoint.Lon, c.PublicLat.Value, c.PublicLon.Value));

            return new PublicProfileDto(
                c.Id, c.DisplayName,
                c.ShowAge ? Age(c.DateOfBirth, today) : null,
                c.Gender, c.Bio, c.Occupation, c.Education, c.HeightCm, c.RelationshipGoal,
                c.Smoking, c.Drinking, c.Exercise, c.Pets, c.FamilyPlans,
                c.City, c.Country, distance,
                c.ShowLastActive ? Bucket(c.LastActiveAt, now) : null,
                new VerificationBadgesDto(c.EmailConfirmed, c.IsPhotoVerified, c.IsIdentityVerified, c.IsAgeVerified),
                interests.GetValueOrDefault(c.Id, []),
                languages.GetValueOrDefault(c.Id, []),
                prompts.GetValueOrDefault(c.Id, []),
                media.GetValueOrDefault(c.Id, []));
        });
    }

    public async Task<UserProfileDto> GetOwnProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId)
            .Select(x => new
            {
                x.Id, x.UserName, x.Email, x.EmailConfirmed, x.PhoneNumber, x.PhoneNumberConfirmed, x.DisplayName, x.FirstName, x.LastName,
                x.DateOfBirth, x.Gender, x.Bio, x.Occupation, x.Education, x.HeightCm, x.RelationshipGoal, x.Smoking, x.Drinking, x.Exercise,
                x.Pets, x.FamilyPlans, x.AccountStatus, x.ProfileVisibility, x.IsIncognito, x.ProfileCompletionPercent,
                x.IsPhotoVerified, x.IsIdentityVerified, x.IsAgeVerified, x.CreatedAt,
                City = x.Location != null ? x.Location.City : null,
                Country = x.Location != null ? x.Location.Country : null,
                HasLocation = x.Location != null
            })
            .FirstOrDefaultAsync(ct) ?? throw new UnauthorizedException();

        var (interests, languages, prompts, media) = await LoadCollectionsAsync([userId], ct, includeAllOwnMedia: true);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        return new UserProfileDto(u.Id, u.UserName!, u.Email!, u.EmailConfirmed, u.PhoneNumber, u.PhoneNumberConfirmed, u.DisplayName,
            u.FirstName, u.LastName, u.DateOfBirth, Age(u.DateOfBirth, today), u.Gender, u.Bio, u.Occupation, u.Education, u.HeightCm,
            u.RelationshipGoal, u.Smoking, u.Drinking, u.Exercise, u.Pets, u.FamilyPlans, u.AccountStatus, u.ProfileVisibility,
            u.IsIncognito, u.ProfileCompletionPercent, u.City, u.Country, u.HasLocation,
            new VerificationBadgesDto(u.EmailConfirmed, u.IsPhotoVerified, u.IsIdentityVerified, u.IsAgeVerified),
            interests.GetValueOrDefault(userId, []), languages.GetValueOrDefault(userId, []),
            prompts.GetValueOrDefault(userId, []), media.GetValueOrDefault(userId, []), u.CreatedAt);
    }

    private async Task<(Dictionary<Guid, List<InterestDto>>, Dictionary<Guid, List<LanguageDto>>, Dictionary<Guid, List<PromptAnswerDto>>, Dictionary<Guid, List<ProfileMediaDto>>)>
        LoadCollectionsAsync(List<Guid> ids, CancellationToken ct, bool includeAllOwnMedia = false)
    {
        var interests = (await db.UsersInterests.AsNoTracking().Where(i => ids.Contains(i.UserId))
                .OrderBy(i => i.Interest.SortOrder)
                .Select(i => new { i.UserId, Dto = new InterestDto(i.InterestId, i.Interest.Name, i.Interest.Category, i.Interest.Emoji) })
                .ToListAsync(ct))
            .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Dto).ToList());

        var languages = (await db.UserLanguages.AsNoTracking().Where(l => ids.Contains(l.UserId))
                .OrderBy(l => l.Language.Name)
                .Select(l => new { l.UserId, Dto = new LanguageDto(l.LanguageId, l.Language.Code, l.Language.Name) })
                .ToListAsync(ct))
            .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Dto).ToList());

        var prompts = (await db.UserPromptAnswers.AsNoTracking().Where(p => ids.Contains(p.UserId))
                .OrderBy(p => p.SortOrder)
                .Select(p => new { p.UserId, Dto = new PromptAnswerDto(p.PromptId, p.Prompt.Text, p.Answer, p.SortOrder) })
                .ToListAsync(ct))
            .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Dto).ToList());

        var mediaQuery = db.ProfileMedia.AsNoTracking().Where(m => ids.Contains(m.UserId));
        if (!includeAllOwnMedia) mediaQuery = mediaQuery.Where(m => m.MediaFile.Status == MediaStatus.Ready);
        var media = (await mediaQuery
                .OrderByDescending(m => m.IsPrimary).ThenBy(m => m.SortOrder)
                .Select(m => new
                {
                    m.UserId, m.MediaFileId, m.Purpose, m.MediaFile.Kind, m.MediaFile.Width, m.MediaFile.Height,
                    m.MediaFile.DurationMs, m.IsPrimary, m.SortOrder
                })
                .ToListAsync(ct))
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => new ProfileMediaDto(x.MediaFileId, x.Purpose, x.Kind, MediaUrl(x.MediaFileId),
                x.Kind == MediaKind.Audio ? null : ThumbnailUrl(x.MediaFileId), x.Width, x.Height, x.DurationMs, x.IsPrimary, x.SortOrder)).ToList());

        return (interests, languages, prompts, media);
    }

    public static int Age(DateOnly dob, DateOnly today)
    {
        var age = today.Year - dob.Year;
        if (dob > today.AddYears(-age)) age--;
        return age;
    }

    private static LastActiveBucket Bucket(DateTime lastActive, DateTime now) => (now - lastActive).TotalDays switch
    {
        < 1 => LastActiveBucket.Today,
        < 7 => LastActiveBucket.ThisWeek,
        < 30 => LastActiveBucket.ThisMonth,
        _ => LastActiveBucket.LongerAgo
    };
}
