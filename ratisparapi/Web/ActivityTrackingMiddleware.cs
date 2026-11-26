using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ratisparapi.Application.Abstractions;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Web;

/// <summary>Records "last active" for authenticated users, at most once every five minutes per user.</summary>
public sealed class ActivityTrackingMiddleware(RequestDelegate next, IMemoryCache cache, TimeProvider clock, ILogger<ActivityTrackingMiddleware> logger)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        await next(context);

        if (context.Response.StatusCode >= 400 || context.User.Identity?.IsAuthenticated != true) return;
        if (!Guid.TryParse(context.User.FindFirst(ClaimTypesEx.UserId)?.Value, out var userId)) return;
        var key = $"last-active:{userId:N}";
        if (cache.TryGetValue(key, out _)) return;
        cache.Set(key, true, Interval);
        try
        {
            var now = clock.GetUtcNow().UtcDateTime;
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastActiveAt, now));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to update last-active timestamp");
        }
    }
}
