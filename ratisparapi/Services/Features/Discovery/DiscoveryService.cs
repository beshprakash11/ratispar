using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Features.Discovery;

public enum DiscoveryMode { Recommended = 0, Nearby = 1, RecentlyActive = 2 }

/// <summary>
/// Optional overrides of the saved preferences for this request. Age, distance and gender overrides are free;
/// VerifiedOnly, RelationshipGoal, InterestIds and RecentlyActiveDays need the advanced-filters entitlement; Global needs global discovery.
/// </summary>
public sealed record DiscoveryRequestDto(
    string? Cursor,
    int? Limit,
    int? MinAge,
    int? MaxAge,
    int? MaxDistanceKm,
    List<Gender>? Genders,
    bool? Global,
    bool? VerifiedOnly,
    RelationshipGoal? RelationshipGoal,
    List<Guid>? InterestIds,
    int? RecentlyActiveDays);

/// <summary>
/// RankingScore (0–100) orders results using configurable weights (shared interests, proximity, relationship goal, activity,
/// profile completeness). It is a sorting heuristic, not a scientific measure of compatibility.
/// </summary>
public sealed record DiscoveryProfileDto(PublicProfileDto Profile, double RankingScore, int SharedInterestCount, bool IsBoosted);

public sealed record DiscoveryResponseDto(IReadOnlyList<DiscoveryProfileDto> Items, string? NextCursor, bool HasMore);

public sealed class DiscoveryRequestValidator : AbstractValidator<DiscoveryRequestDto>
{
    public DiscoveryRequestValidator(IOptions<DatingOptions> options, IOptions<AuthOptions> auth)
    {
        var minAge = auth.Value.MinimumAge;
        RuleFor(x => x.Cursor).MaximumLength(2048);
        RuleFor(x => x.Limit).InclusiveBetween(1, 50).When(x => x.Limit.HasValue);
        RuleFor(x => x.MinAge).InclusiveBetween(minAge, 120).When(x => x.MinAge.HasValue);
        RuleFor(x => x.MaxAge).InclusiveBetween(minAge, 120).When(x => x.MaxAge.HasValue);
        RuleFor(x => x).Must(x => x.MinAge is null || x.MaxAge is null || x.MinAge <= x.MaxAge)
            .WithName("maxAge").WithMessage("maxAge must be greater than or equal to minAge.");
        RuleFor(x => x.MaxDistanceKm).InclusiveBetween(1, options.Value.MaxDistanceKm).When(x => x.MaxDistanceKm.HasValue);
        RuleForEach(x => x.Genders).IsInEnum();
        RuleFor(x => x.Genders).Must(g => g is null || g.Count <= 5);
        RuleFor(x => x.RelationshipGoal).IsInEnum().When(x => x.RelationshipGoal.HasValue);
        RuleFor(x => x.InterestIds).Must(i => i is null || i.Count <= 20).WithMessage("At most 20 interests can be used as a filter.");
        RuleFor(x => x.RecentlyActiveDays).InclusiveBetween(1, 90).When(x => x.RecentlyActiveDays.HasValue);
    }
}

public interface IDiscoveryService
{
    Task<DiscoveryResponseDto> DiscoverAsync(Guid userId, DiscoveryMode mode, DiscoveryRequestDto request, CancellationToken ct);
}

public sealed class DiscoveryService(
    IAppDbContext db,
    IAccountGuard guard,
    IEntitlementService entitlements,
    IProfileReader profiles,
    TimeProvider clock,
    IOptions<DatingOptions> datingOptions,
    IOptions<MatchingAlgorithmOptions> matchingOptions,
    IOptions<AuthOptions> authOptions) : IDiscoveryService
{
    private sealed record Candidate(Guid Id, double Distance, int Shared, DateTime LastActiveAt, bool Boosted, double Score);

    private static readonly GeometryFactory Geography = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    /// <summary>Per-candidate inputs to the score; built by a provider-specific projection, then scored and paged in SQL.</summary>
    private sealed class ScoreInputs
    {
        public Guid Id { get; init; }
        public double Distance { get; init; }
        public int Shared { get; init; }
        public double GoalMatch { get; init; }
        public double Hours { get; init; }
        public double Completion { get; init; }
        public DateTime LastActiveAt { get; init; }
        public bool Boosted { get; init; }
    }

    public async Task<DiscoveryResponseDto> DiscoverAsync(Guid userId, DiscoveryMode mode, DiscoveryRequestDto request, CancellationToken ct)
    {
        var me = await guard.RequireActiveAsync(userId, ct);
        var o = datingOptions.Value;
        var w = matchingOptions.Value;
        var cursor = DiscoveryCursor.Decode(request.Cursor, mode);
        var now = cursor?.AsOf ?? clock.GetUtcNow().UtcDateTime; // a stable snapshot time keeps scores consistent across pages
        var today = DateOnly.FromDateTime(now);
        var limit = Math.Clamp(request.Limit ?? 20, 1, 50);

        var mine = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new
        {
            Lat = u.Location != null ? (double?)u.Location.Latitude : null,
            Lon = u.Location != null ? (double?)u.Location.Longitude : null,
            Prefs = u.Preferences == null ? null : new
            {
                u.Preferences.MinAge, u.Preferences.MaxAge, u.Preferences.MaxDistanceKm, u.Preferences.GlobalDiscovery,
                u.Preferences.VerifiedOnly, u.Preferences.RelationshipGoalFilter, u.Preferences.RecentlyActiveOnly,
                Genders = u.Preferences.PreferredGenders.Select(g => g.Gender).ToList()
            },
            InterestIds = u.Interests.Select(i => i.InterestId).ToList()
        }).FirstAsync(ct);

        if (mine.Lat is not { } myLat || mine.Lon is not { } myLon)
            throw new BusinessRuleException("Share your location to discover people nearby.", ErrorCodes.LocationRequired);
        var ent = await entitlements.GetAsync(userId, ct);
        var advanced = ent.Has(FeatureKeys.AdvancedFilters);

        // ---- effective filters: saved preferences, request overrides, entitlement gates
        var floorAge = Math.Max(18, authOptions.Value.MinimumAge);
        var minAge = Math.Max(floorAge, request.MinAge ?? mine.Prefs?.MinAge ?? floorAge);
        var maxAge = Math.Max(minAge, request.MaxAge ?? mine.Prefs?.MaxAge ?? 99);
        var maxKm = Math.Min(o.MaxDistanceKm, request.MaxDistanceKm ?? mine.Prefs?.MaxDistanceKm ?? o.DefaultMaxDistanceKm);
        var genders = request.Genders ?? mine.Prefs?.Genders ?? [];
        if (request.Genders is { Count: > 0 } && !await db.HasConsentAsync(userId, ConsentType.SensitiveDataProcessing, ct))
            throw new BusinessRuleException("Allow processing of your dating preferences in your privacy settings to filter by gender.", ErrorCodes.ConsentRequired);

        var wantsGlobal = request.Global ?? mine.Prefs?.GlobalDiscovery ?? false;
        if (request.Global == true && !ent.Has(FeatureKeys.GlobalDiscovery))
            throw new ForbiddenException("Global discovery is not included in your plan.", ErrorCodes.EntitlementRequired);
        var global = wantsGlobal && ent.Has(FeatureKeys.GlobalDiscovery)
                     && await db.FeatureFlags.AsNoTracking().Where(f => f.Key == "discovery.global.enabled").Select(f => (bool?)f.IsEnabled).FirstOrDefaultAsync(ct) != false;

        var requestUsesAdvanced = request.VerifiedOnly == true || request.RelationshipGoal is not null || request.InterestIds is { Count: > 0 } || request.RecentlyActiveDays is not null;
        if (requestUsesAdvanced && !advanced)
            throw new ForbiddenException("Advanced filters are not included in your plan.", ErrorCodes.EntitlementRequired);
        var verifiedOnly = advanced && (request.VerifiedOnly ?? mine.Prefs?.VerifiedOnly ?? false);
        var goalFilter = advanced ? request.RelationshipGoal ?? mine.Prefs?.RelationshipGoalFilter : null;
        var interestFilter = advanced ? request.InterestIds ?? new List<Guid>() : new List<Guid>();
        int? activeDays = advanced ? request.RecentlyActiveDays ?? (mine.Prefs?.RecentlyActiveOnly == true ? o.RecentlyActiveDays : null) : null;
        if (mode == DiscoveryMode.RecentlyActive) activeDays ??= o.RecentlyActiveDays;

        var latestDob = today.AddYears(-minAge);
        var earliestDob = today.AddYears(-(maxAge + 1)).AddDays(1);
        var myAge = ProfileReader.Age(me.DateOfBirth, today);
        var myGender = me.Gender;
        var passCutoff = now.AddDays(-o.RediscoveryPassDays);
        var maxMeters = maxKm * 1000.0;
        var normMeters = (global ? w.GlobalDistanceNormalizationKm : maxKm) * 1000.0;
        var myInterestIds = mine.InterestIds;
        var interestDenominator = (double)Math.Max(1, myInterestIds.Count);
        var myGoal = me.RelationshipGoal;
        var activityHours = (double)w.ActivityWindowHours;
        var totalWeight = w.TotalWeight <= 0 ? 1 : w.TotalWeight;
        double wInterests = w.SharedInterestsWeight / totalWeight, wProximity = w.ProximityWeight / totalWeight,
            wGoal = w.RelationshipGoalWeight / totalWeight, wActivity = w.RecentActivityWeight / totalWeight,
            wComplete = w.ProfileCompletenessWeight / totalWeight, boostBonus = w.BoostBonus;

        // ---- candidate filter (all exclusions are enforced in SQL)
        var q = db.Users.AsNoTracking().Where(u =>
            u.Id != userId
            && u.AccountStatus == AccountStatus.Active
            && u.ProfileVisibility == ProfileVisibility.Visible
            && u.EmailConfirmed
            && (!u.AgeVerificationRequired || u.IsAgeVerified)
            && u.DateOfBirth <= latestDob && u.DateOfBirth >= earliestDob
            && u.Location != null
            && (!u.IsIncognito || db.Likes.Any(l => l.SenderId == u.Id && l.ReceiverId == userId && l.Type != LikeType.Pass))
            && !db.Blocks.Any(b => (b.BlockerId == userId && b.BlockedUserId == u.Id) || (b.BlockerId == u.Id && b.BlockedUserId == userId))
            && !db.Matches.Any(m => (m.User1Id == userId && m.User2Id == u.Id) || (m.User1Id == u.Id && m.User2Id == userId))
            && !db.Likes.Any(l => l.SenderId == userId && l.ReceiverId == u.Id && (l.Type != LikeType.Pass || l.UpdatedAt > passCutoff))
            // mutual preferences: the candidate's own age range and gender preferences must include me
            && (u.Preferences == null || (u.Preferences.MinAge <= myAge && u.Preferences.MaxAge >= myAge))
            && (u.Preferences == null || !u.Preferences.PreferredGenders.Any() || u.Preferences.PreferredGenders.Any(g => g.Gender == myGender)));

        if (genders.Count > 0) q = q.Where(u => genders.Contains(u.Gender));
        if (verifiedOnly) q = q.Where(u => u.IsPhotoVerified || u.IsIdentityVerified);
        if (goalFilter is not null) q = q.Where(u => u.RelationshipGoal == goalFilter);
        if (interestFilter.Count > 0) q = q.Where(u => u.Interests.Any(i => interestFilter.Contains(i.InterestId)));
        if (activeDays is not null)
        {
            var activeSince = now.AddDays(-activeDays.Value);
            q = q.Where(u => u.LastActiveAt >= activeSince);
        }

        // ---- scoring inputs (computed in SQL so ordering and pagination happen in the database).
        // SQL Server: geography distance on the coarse public point (spatial index) and DATEDIFF.
        // SQLite (development/tests): haversine and hour difference via user-defined functions on the plain columns.
        IQueryable<ScoreInputs> inputs;
        if (!db.IsSqlite)
        {
            var myPoint = Geography.CreatePoint(new Coordinate(myLon, myLat));
            inputs = q.Select(u => new ScoreInputs
            {
                Id = u.Id,
                Distance = u.Location!.PublicPoint.Distance(myPoint),
                Shared = u.Interests.Count(i => myInterestIds.Contains(i.InterestId)),
                GoalMatch = myGoal != RelationshipGoal.Unspecified && u.RelationshipGoal == myGoal ? 1.0 : 0.0,
                Hours = (double)EF.Functions.DateDiffHour(u.LastActiveAt, now),
                Completion = u.ProfileCompletionPercent / 100.0,
                LastActiveAt = u.LastActiveAt,
                Boosted = db.UserBoosts.Any(b => b.UserId == u.Id && b.StartsAt <= now && b.EndsAt > now)
            });
        }
        else
        {
            inputs = q.Select(u => new ScoreInputs
            {
                Id = u.Id,
                Distance = AppDbFunctions.GeoDistanceMeters(u.Location!.PublicLatitude, u.Location.PublicLongitude, myLat, myLon),
                Shared = u.Interests.Count(i => myInterestIds.Contains(i.InterestId)),
                GoalMatch = myGoal != RelationshipGoal.Unspecified && u.RelationshipGoal == myGoal ? 1.0 : 0.0,
                Hours = AppDbFunctions.HoursBetween(u.LastActiveAt, now),
                Completion = u.ProfileCompletionPercent / 100.0,
                LastActiveAt = u.LastActiveAt,
                Boosted = db.UserBoosts.Any(b => b.UserId == u.Id && b.StartsAt <= now && b.EndsAt > now)
            });
        }
        if (!global) inputs = inputs.Where(x => x.Distance <= maxMeters);

        var scored = inputs
            .Select(x => new
            {
                x.Id, x.Distance, x.Shared, x.LastActiveAt, x.Boosted,
                Score = wInterests * (x.Shared >= interestDenominator ? 1.0 : x.Shared / interestDenominator)
                        + wProximity * (x.Distance >= normMeters ? 0.0 : 1.0 - x.Distance / normMeters)
                        + wGoal * x.GoalMatch
                        + wActivity * (x.Hours >= activityHours ? 0.0 : x.Hours <= 0 ? 1.0 : 1.0 - x.Hours / activityHours)
                        + wComplete * x.Completion
                        + (x.Boosted ? boostBonus : 0.0)
            });

        var tieIds = cursor?.TieIds ?? [];
        List<Candidate> page;
        switch (mode)
        {
            case DiscoveryMode.Nearby:
                if (cursor?.Value is { } d)
                    scored = scored.Where(x => x.Distance > d || (x.Distance == d && !tieIds.Contains(x.Id)));
                page = (await scored.OrderBy(x => x.Distance).ThenBy(x => x.Id).Take(limit + 1).ToListAsync(ct))
                    .Select(x => new Candidate(x.Id, x.Distance, x.Shared, x.LastActiveAt, x.Boosted, x.Score)).ToList();
                break;
            case DiscoveryMode.RecentlyActive:
                if (cursor?.Ticks is { } t)
                {
                    var ts = new DateTime(t, DateTimeKind.Utc);
                    scored = scored.Where(x => x.LastActiveAt < ts || (x.LastActiveAt == ts && !tieIds.Contains(x.Id)));
                }
                page = (await scored.OrderByDescending(x => x.LastActiveAt).ThenBy(x => x.Id).Take(limit + 1).ToListAsync(ct))
                    .Select(x => new Candidate(x.Id, x.Distance, x.Shared, x.LastActiveAt, x.Boosted, x.Score)).ToList();
                break;
            default:
                if (cursor?.Value is { } s)
                    scored = scored.Where(x => x.Score < s || (x.Score == s && !tieIds.Contains(x.Id)));
                page = (await scored.OrderByDescending(x => x.Score).ThenBy(x => x.Id).Take(limit + 1).ToListAsync(ct))
                    .Select(x => new Candidate(x.Id, x.Distance, x.Shared, x.LastActiveAt, x.Boosted, x.Score)).ToList();
                break;
        }

        var hasMore = page.Count > limit;
        if (hasMore) page.RemoveAt(page.Count - 1);
        var details = await profiles.GetPublicProfilesAsync(userId, page.Select(p => p.Id).ToList(), ct);

        // Weights are normalised to sum to 1, so the base score is 0..1 (boost can push it above; capped for display).
        var items = page.Where(p => details.ContainsKey(p.Id))
            .Select(p => new DiscoveryProfileDto(details[p.Id], Math.Round(100 * Math.Min(1.0, p.Score), 1), p.Shared, p.Boosted))
            .ToList();

        string? next = null;
        if (hasMore && page.Count > 0)
        {
            var last = page[^1];
            next = mode switch
            {
                DiscoveryMode.Nearby => new DiscoveryCursor(mode, now, last.Distance, null,
                    page.Where(p => p.Distance == last.Distance).Select(p => p.Id).Concat(last.Distance == cursor?.Value ? tieIds : []).Distinct().ToArray()).Encode(),
                DiscoveryMode.RecentlyActive => new DiscoveryCursor(mode, now, null, last.LastActiveAt.Ticks,
                    page.Where(p => p.LastActiveAt == last.LastActiveAt).Select(p => p.Id).Concat(last.LastActiveAt.Ticks == cursor?.Ticks ? tieIds : []).Distinct().ToArray()).Encode(),
                _ => new DiscoveryCursor(mode, now, last.Score, null,
                    page.Where(p => p.Score == last.Score).Select(p => p.Id).Concat(last.Score == cursor?.Value ? tieIds : []).Distinct().ToArray()).Encode()
            };
        }
        return new DiscoveryResponseDto(items, next, hasMore);
    }
}

/// <summary>
/// Opaque keyset cursor: ordering value of the last item, the snapshot time, and the ids that share that value
/// (so ties are not skipped or repeated without comparing Guids in SQL).
/// </summary>
internal sealed record DiscoveryCursor(DiscoveryMode Mode, DateTime AsOf, double? Value, long? Ticks, Guid[] TieIds)
{
    public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(this));

    public static DiscoveryCursor? Decode(string? cursor, DiscoveryMode expectedMode)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        try
        {
            var c = JsonSerializer.Deserialize<DiscoveryCursor>(Base64Url.DecodeFromChars(cursor));
            if (c is not null && c.Mode == expectedMode && c.TieIds is { Length: <= 100 })
                return c with { AsOf = DateTime.SpecifyKind(c.AsOf, DateTimeKind.Utc) };
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { }
        throw new RequestValidationException("cursor", "The cursor is invalid.");
    }
}
