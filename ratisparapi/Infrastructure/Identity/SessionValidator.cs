using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using ratisparapi.Application.Abstractions;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Infrastructure.Identity;

/// <summary>
/// Checks on every authenticated request that the access token's session has not been revoked.
/// Results are cached for 30 seconds; revocations on this server invalidate the cache immediately.
/// </summary>
public sealed class SessionValidator(IServiceScopeFactory scopeFactory, IMemoryCache cache, TimeProvider clock) : ISessionValidator
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    public async Task<bool> IsSessionActiveAsync(Guid sessionId, CancellationToken ct = default)
    {
        var key = CacheKey(sessionId);
        if (cache.TryGetValue(key, out bool active)) return active;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        active = await db.UserSessions.AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.RevokedAt == null && s.ExpiresAt > now, ct);
        cache.Set(key, active, CacheDuration);
        return active;
    }

    public void Invalidate(Guid sessionId) => cache.Remove(CacheKey(sessionId));

    private static string CacheKey(Guid id) => $"session-active:{id:N}";
}
