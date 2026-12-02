using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Entitlements;

/// <summary>Limit null means unlimited.</summary>
public sealed record FeatureGrant(bool Enabled, int? Limit);

public sealed record EffectiveEntitlements(string PlanCode, string PlanName, DateTime? PlanExpiresAt, IReadOnlyDictionary<string, FeatureGrant> Features)
{
    public FeatureGrant Get(string key) => Features.TryGetValue(key, out var g) ? g : new FeatureGrant(false, 0);
    public bool Has(string key) => Get(key).Enabled;
}

public sealed record FeatureUsageDto(string FeatureKey, bool Enabled, int? Limit, int UsedToday, int? RemainingToday);
public sealed record EntitlementsDto(string PlanCode, string PlanName, DateTime? PlanExpiresAt, IReadOnlyList<FeatureUsageDto> Features);

public sealed record ConsumeResult(bool Allowed, int Used, int? Limit);

public interface IEntitlementService
{
    Task<EffectiveEntitlements> GetAsync(Guid userId, CancellationToken ct = default);
    Task EnsureAsync(Guid userId, string featureKey, CancellationToken ct = default);
    /// <summary>Atomically consumes one unit of a daily-limited feature. Safe under concurrent requests.</summary>
    Task<ConsumeResult> TryConsumeDailyAsync(Guid userId, string featureKey, CancellationToken ct = default);
    Task<EntitlementsDto> GetDtoAsync(Guid userId, CancellationToken ct = default);
    void Invalidate(Guid userId);
}

public sealed class EntitlementService(IAppDbContext db, IMemoryCache cache, TimeProvider clock) : IEntitlementService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);
    private static readonly SubscriptionStatus[] LiveStatuses = [SubscriptionStatus.Active, SubscriptionStatus.Cancelled, SubscriptionStatus.GracePeriod];

    public async Task<EffectiveEntitlements> GetAsync(Guid userId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(userId), out EffectiveEntitlements? cached) && cached is not null) return cached;

        var now = clock.GetUtcNow().UtcDateTime;
        var subscription = await db.UserSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && LiveStatuses.Contains(s.Status) && s.CurrentPeriodEnd > now && s.Plan.IsActive)
            .OrderByDescending(s => s.Plan.Rank)
            .Select(s => new { s.PlanId, s.Plan.Code, s.Plan.Name, s.CurrentPeriodEnd })
            .FirstOrDefaultAsync(ct);

        var plan = subscription is not null
            ? new { Id = subscription.PlanId, subscription.Code, subscription.Name, Expires = (DateTime?)subscription.CurrentPeriodEnd }
            : await db.SubscriptionPlans.AsNoTracking().Where(p => p.IsDefault && p.IsActive).OrderBy(p => p.Rank)
                .Select(p => new { p.Id, p.Code, p.Name, Expires = (DateTime?)null }).FirstOrDefaultAsync(ct);

        var features = new Dictionary<string, FeatureGrant>(StringComparer.Ordinal);
        if (plan is not null)
        {
            var planFeatures = await db.PlanFeatures.AsNoTracking().Where(f => f.PlanId == plan.Id)
                .Select(f => new { f.FeatureKey, f.IsEnabled, f.Limit }).ToListAsync(ct);
            foreach (var f in planFeatures) features[f.FeatureKey] = new FeatureGrant(f.IsEnabled, f.Limit);
        }

        var grants = await db.UserEntitlements.AsNoTracking()
            .Where(e => e.UserId == userId && e.StartsAt <= now && (e.EndsAt == null || e.EndsAt > now))
            .Select(e => new { e.FeatureKey, e.IsEnabled, e.Limit }).ToListAsync(ct);
        foreach (var g in grants)
        {
            var current = features.GetValueOrDefault(g.FeatureKey, new FeatureGrant(false, 0));
            if (!g.IsEnabled) continue;
            var limit = !current.Enabled ? g.Limit
                : current.Limit is null || g.Limit is null ? null
                : Math.Max(current.Limit.Value, g.Limit.Value);
            features[g.FeatureKey] = new FeatureGrant(true, limit);
        }

        var result = new EffectiveEntitlements(plan?.Code ?? "none", plan?.Name ?? "None", plan?.Expires, features);
        cache.Set(Key(userId), result, CacheDuration);
        return result;
    }

    public async Task EnsureAsync(Guid userId, string featureKey, CancellationToken ct = default)
    {
        if (!(await GetAsync(userId, ct)).Has(featureKey))
            throw new ForbiddenException("Your current plan does not include this feature.", ErrorCodes.EntitlementRequired);
    }

    public async Task<ConsumeResult> TryConsumeDailyAsync(Guid userId, string featureKey, CancellationToken ct = default)
    {
        var grant = (await GetAsync(userId, ct)).Get(featureKey);
        if (!grant.Enabled) return new ConsumeResult(false, 0, 0);

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (grant.Limit is null)
        {
            await IncrementUnlimitedAsync(userId, featureKey, today, ct);
            return new ConsumeResult(true, 0, null);
        }

        var limit = grant.Limit.Value;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var updated = await db.UserDailyUsage
                .Where(u => u.UserId == userId && u.UsageDate == today && u.FeatureKey == featureKey && u.Count < limit)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Count, u => u.Count + 1), ct);
            if (updated == 1)
            {
                var used = await db.UserDailyUsage.AsNoTracking()
                    .Where(u => u.UserId == userId && u.UsageDate == today && u.FeatureKey == featureKey).Select(u => u.Count).FirstAsync(ct);
                return new ConsumeResult(true, used, limit);
            }

            var exists = await db.UserDailyUsage.AnyAsync(u => u.UserId == userId && u.UsageDate == today && u.FeatureKey == featureKey, ct);
            if (exists) return new ConsumeResult(false, limit, limit);
            if (limit <= 0) return new ConsumeResult(false, 0, limit);

            if (await TryInsertAsync(userId, featureKey, today, ct)) return new ConsumeResult(true, 1, limit);
            // Another request inserted the row concurrently; retry the conditional update.
        }
        return new ConsumeResult(false, limit, limit);
    }

    private async Task IncrementUnlimitedAsync(Guid userId, string featureKey, DateOnly today, CancellationToken ct)
    {
        var updated = await db.UserDailyUsage
            .Where(u => u.UserId == userId && u.UsageDate == today && u.FeatureKey == featureKey)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Count, u => u.Count + 1), ct);
        if (updated == 0 && !await TryInsertAsync(userId, featureKey, today, ct))
            await db.UserDailyUsage.Where(u => u.UserId == userId && u.UsageDate == today && u.FeatureKey == featureKey)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Count, u => u.Count + 1), ct);
    }

    private async Task<bool> TryInsertAsync(Guid userId, string featureKey, DateOnly today, CancellationToken ct)
    {
        var row = new UserDailyUsage { UserId = userId, UsageDate = today, FeatureKey = featureKey, Count = 1 };
        db.UserDailyUsage.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.UserDailyUsage.Entry(row).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<EntitlementsDto> GetDtoAsync(Guid userId, CancellationToken ct = default)
    {
        var e = await GetAsync(userId, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var usage = await db.UserDailyUsage.AsNoTracking().Where(u => u.UserId == userId && u.UsageDate == today)
            .ToDictionaryAsync(u => u.FeatureKey, u => u.Count, ct);
        var items = FeatureKeys.All.Select(k =>
        {
            var g = e.Get(k);
            var used = usage.GetValueOrDefault(k);
            return new FeatureUsageDto(k, g.Enabled, g.Limit, used, g.Limit is null ? null : Math.Max(0, g.Limit.Value - used));
        }).ToList();
        return new EntitlementsDto(e.PlanCode, e.PlanName, e.PlanExpiresAt, items);
    }

    public void Invalidate(Guid userId) => cache.Remove(Key(userId));
    private static string Key(Guid userId) => $"entitlements:{userId:N}";
}
