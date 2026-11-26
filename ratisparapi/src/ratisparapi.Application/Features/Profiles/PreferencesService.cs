using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Profiles;

public interface ICatalogService
{
    Task<IReadOnlyList<InterestDto>> GetInterestsAsync(CancellationToken ct);
    Task<IReadOnlyList<LanguageDto>> GetLanguagesAsync(CancellationToken ct);
    Task<IReadOnlyList<ProfilePromptDto>> GetPromptsAsync(CancellationToken ct);
    void InvalidateAll();
}

/// <summary>Reference lists change rarely; cached for 10 minutes and invalidated on admin edits.</summary>
public sealed class CatalogService(IAppDbContext db, IMemoryCache cache) : ICatalogService
{
    private const string InterestsKey = "catalog:interests", LanguagesKey = "catalog:languages", PromptsKey = "catalog:prompts";
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    public async Task<IReadOnlyList<InterestDto>> GetInterestsAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync(InterestsKey, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = Ttl;
            return await db.Interests.AsNoTracking().Where(i => i.IsActive).OrderBy(i => i.SortOrder).ThenBy(i => i.Name)
                .Select(i => new InterestDto(i.Id, i.Name, i.Category, i.Emoji)).ToListAsync(ct);
        }))!;

    public async Task<IReadOnlyList<LanguageDto>> GetLanguagesAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync(LanguagesKey, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = Ttl;
            return await db.Languages.AsNoTracking().Where(l => l.IsActive).OrderBy(l => l.Name)
                .Select(l => new LanguageDto(l.Id, l.Code, l.Name)).ToListAsync(ct);
        }))!;

    public async Task<IReadOnlyList<ProfilePromptDto>> GetPromptsAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync(PromptsKey, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = Ttl;
            return await db.ProfilePrompts.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.SortOrder)
                .Select(p => new ProfilePromptDto(p.Id, p.Text, p.Category)).ToListAsync(ct);
        }))!;

    public void InvalidateAll()
    {
        cache.Remove(InterestsKey);
        cache.Remove(LanguagesKey);
        cache.Remove(PromptsKey);
    }
}

public interface IPreferencesService
{
    Task<UserPreferencesDto> GetAsync(Guid userId, CancellationToken ct);
    Task<UserPreferencesDto> UpdateAsync(Guid userId, UserPreferencesDto dto, CancellationToken ct);
    Task<IReadOnlyList<InterestDto>> GetInterestsAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<InterestDto>> SetInterestsAsync(Guid userId, SetInterestsDto dto, CancellationToken ct);
    Task RemoveInterestAsync(Guid userId, Guid interestId, CancellationToken ct);
    Task<IReadOnlyList<LanguageDto>> SetLanguagesAsync(Guid userId, SetLanguagesDto dto, CancellationToken ct);
    Task<IReadOnlyList<PromptAnswerDto>> SetPromptAnswersAsync(Guid userId, SetPromptAnswersDto dto, CancellationToken ct);
}

public sealed class PreferencesService(
    IAppDbContext db,
    IEntitlementService entitlements,
    IProfileCompletionService completion) : IPreferencesService
{
    public async Task<UserPreferencesDto> GetAsync(Guid userId, CancellationToken ct)
    {
        var p = await LoadAsync(userId, ct);
        return ToDto(p);
    }

    public async Task<UserPreferencesDto> UpdateAsync(Guid userId, UserPreferencesDto dto, CancellationToken ct)
    {
        var p = await LoadAsync(userId, ct);
        var e = await entitlements.GetAsync(userId, ct);

        if (dto.GlobalDiscovery && !p.GlobalDiscovery && !e.Has(FeatureKeys.GlobalDiscovery))
            throw new ForbiddenException("Global discovery is not included in your plan.", ErrorCodes.EntitlementRequired);
        var usesAdvanced = dto.VerifiedOnly || dto.RelationshipGoalFilter is not null || dto.RecentlyActiveOnly;
        var hadAdvanced = p.VerifiedOnly || p.RelationshipGoalFilter is not null || p.RecentlyActiveOnly;
        if (usesAdvanced && !e.Has(FeatureKeys.AdvancedFilters) && !(hadAdvanced && SameAdvanced(p, dto)))
            throw new ForbiddenException("Advanced filters are not included in your plan.", ErrorCodes.EntitlementRequired);

        // Gender preferences can reveal sexual orientation (special-category data): explicit consent required.
        if (dto.PreferredGenders.Count > 0 && !await db.HasConsentAsync(userId, ConsentType.SensitiveDataProcessing, ct))
            throw new BusinessRuleException("Allow processing of your dating preferences in your privacy settings to filter by gender.",
                ErrorCodes.ConsentRequired);

        p.MinAge = dto.MinAge;
        p.MaxAge = dto.MaxAge;
        p.MaxDistanceKm = dto.MaxDistanceKm;
        p.GlobalDiscovery = dto.GlobalDiscovery;
        p.VerifiedOnly = dto.VerifiedOnly;
        p.RelationshipGoalFilter = dto.RelationshipGoalFilter;
        p.RecentlyActiveOnly = dto.RecentlyActiveOnly;

        var wanted = dto.PreferredGenders.ToHashSet();
        foreach (var g in p.PreferredGenders.Where(g => !wanted.Contains(g.Gender)).ToList())
            db.PreferredGenders.Remove(g);
        foreach (var g in wanted.Where(w => p.PreferredGenders.All(x => x.Gender != w)))
            p.PreferredGenders.Add(new PreferredGenders { UserPreferencesId = p.Id, Gender = g });

        await db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    public async Task<IReadOnlyList<InterestDto>> GetInterestsAsync(Guid userId, CancellationToken ct) =>
        await db.UsersInterests.AsNoTracking().Where(i => i.UserId == userId).OrderBy(i => i.Interest.SortOrder)
            .Select(i => new InterestDto(i.InterestId, i.Interest.Name, i.Interest.Category, i.Interest.Emoji)).ToListAsync(ct);

    public async Task<IReadOnlyList<InterestDto>> SetInterestsAsync(Guid userId, SetInterestsDto dto, CancellationToken ct)
    {
        var ids = dto.InterestIds.Distinct().ToList();
        var valid = await db.Interests.Where(i => ids.Contains(i.Id) && i.IsActive).Select(i => i.Id).ToListAsync(ct);
        if (valid.Count != ids.Count)
            throw new RequestValidationException("interestIds", "One or more interests do not exist.");

        var current = await db.UsersInterests.Where(i => i.UserId == userId).ToListAsync(ct);
        db.UsersInterests.RemoveRange(current.Where(c => !ids.Contains(c.InterestId)));
        foreach (var id in ids.Where(id => current.All(c => c.InterestId != id)))
            db.UsersInterests.Add(new UsersInterests { UserId = userId, InterestId = id });
        await db.SaveChangesAsync(ct);
        await completion.RecalculateAsync(userId, ct);
        return await GetInterestsAsync(userId, ct);
    }

    public async Task RemoveInterestAsync(Guid userId, Guid interestId, CancellationToken ct)
    {
        var removed = await db.UsersInterests.Where(i => i.UserId == userId && i.InterestId == interestId).ExecuteDeleteAsync(ct);
        if (removed == 0) throw new NotFoundException("Interest not found on your profile.");
        await completion.RecalculateAsync(userId, ct);
    }

    public async Task<IReadOnlyList<LanguageDto>> SetLanguagesAsync(Guid userId, SetLanguagesDto dto, CancellationToken ct)
    {
        var ids = dto.LanguageIds.Distinct().ToList();
        var valid = await db.Languages.Where(l => ids.Contains(l.Id) && l.IsActive).Select(l => l.Id).ToListAsync(ct);
        if (valid.Count != ids.Count)
            throw new RequestValidationException("languageIds", "One or more languages do not exist.");

        var current = await db.UserLanguages.Where(l => l.UserId == userId).ToListAsync(ct);
        db.UserLanguages.RemoveRange(current.Where(c => !ids.Contains(c.LanguageId)));
        foreach (var id in ids.Where(id => current.All(c => c.LanguageId != id)))
            db.UserLanguages.Add(new UserLanguages { UserId = userId, LanguageId = id });
        await db.SaveChangesAsync(ct);
        await completion.RecalculateAsync(userId, ct);
        return await db.UserLanguages.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.Language.Name)
            .Select(l => new LanguageDto(l.LanguageId, l.Language.Code, l.Language.Name)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PromptAnswerDto>> SetPromptAnswersAsync(Guid userId, SetPromptAnswersDto dto, CancellationToken ct)
    {
        var ids = dto.Answers.Select(a => a.PromptId).ToList();
        var valid = await db.ProfilePrompts.Where(p => ids.Contains(p.Id) && p.IsActive).Select(p => p.Id).ToListAsync(ct);
        if (valid.Count != ids.Count)
            throw new RequestValidationException("answers", "One or more prompts do not exist.");

        var current = await db.UserPromptAnswers.Where(a => a.UserId == userId).ToListAsync(ct);
        db.UserPromptAnswers.RemoveRange(current.Where(c => !ids.Contains(c.PromptId)));
        for (var i = 0; i < dto.Answers.Count; i++)
        {
            var input = dto.Answers[i];
            var existing = current.FirstOrDefault(c => c.PromptId == input.PromptId);
            if (existing is null)
                db.UserPromptAnswers.Add(new UserPromptAnswers { UserId = userId, PromptId = input.PromptId, Answer = input.Answer.Trim(), SortOrder = i });
            else
            {
                existing.Answer = input.Answer.Trim();
                existing.SortOrder = i;
            }
        }
        await db.SaveChangesAsync(ct);
        await completion.RecalculateAsync(userId, ct);
        return await db.UserPromptAnswers.AsNoTracking().Where(a => a.UserId == userId).OrderBy(a => a.SortOrder)
            .Select(a => new PromptAnswerDto(a.PromptId, a.Prompt.Text, a.Answer, a.SortOrder)).ToListAsync(ct);
    }

    private async Task<UserPreferences> LoadAsync(Guid userId, CancellationToken ct)
    {
        var p = await db.UserPreferences.Include(x => x.PreferredGenders).FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (p is not null) return p;
        p = new UserPreferences { UserId = userId };
        db.UserPreferences.Add(p);
        await db.SaveChangesAsync(ct);
        return p;
    }

    /// <summary>Lets a user whose plan lapsed keep (or clear) existing advanced filters without re-validating them.</summary>
    private static bool SameAdvanced(UserPreferences p, UserPreferencesDto dto) =>
        p.VerifiedOnly == dto.VerifiedOnly && p.RelationshipGoalFilter == dto.RelationshipGoalFilter && p.RecentlyActiveOnly == dto.RecentlyActiveOnly;

    private static UserPreferencesDto ToDto(UserPreferences p) => new(p.MinAge, p.MaxAge, p.MaxDistanceKm,
        p.PreferredGenders.Select(g => g.Gender).OrderBy(g => g).ToList(), p.GlobalDiscovery, p.VerifiedOnly, p.RelationshipGoalFilter, p.RecentlyActiveOnly);
}
