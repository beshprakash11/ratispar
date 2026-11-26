using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Hubs;

/// <summary>
/// Runs around every hub invocation: re-checks that the session is still active (revoked/banned users are disconnected),
/// applies per-user rate limits, and converts application errors into HubException payloads
/// <c>{"code": "...", "message": "...", "status": 403}</c>. Unexpected errors never leak details.
/// </summary>
public sealed class ChatHubFilter(ISessionValidator sessions, IMemoryCache cache, IOptions<ChatOptions> options, ILogger<ChatHubFilter> logger) : IHubFilter
{
    private static readonly HashSet<string> MessageMethods = ["SendMessage", "EditMessage", "AddReaction"];
    private static readonly HashSet<string> TypingMethods = ["StartTyping", "StopTyping"];

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var sid = context.Context.User?.FindFirst(ClaimTypesEx.SessionId)?.Value;
        if (!Guid.TryParse(sid, out var sessionId) || !await sessions.IsSessionActiveAsync(sessionId, context.Context.ConnectionAborted))
        {
            context.Context.Abort();
            throw Error("SESSION_REVOKED", "Your session has ended. Please sign in again.", 401);
        }

        var method = context.HubMethodName;
        var userId = context.Context.UserIdentifier ?? "anonymous";
        var o = options.Value;
        if (MessageMethods.Contains(method) && !TryAcquire($"msg:{userId}", o.HubMessagesPerMinute))
            throw Error("RATE_LIMITED", "You are sending messages too quickly.", 429);
        if (TypingMethods.Contains(method) && !TryAcquire($"typing:{userId}", o.HubTypingEventsPerMinute))
            return null; // silently drop excess typing events

        try
        {
            return await next(context);
        }
        catch (RequestValidationException v)
        {
            throw new HubException(JsonSerializer.Serialize(new { code = v.Code, message = v.Message, status = 400, errors = v.Errors }));
        }
        catch (AppException app)
        {
            throw Error(app.Code, app.Message, app.StatusCode);
        }
        catch (HubException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Hub method {Method} failed", method);
            throw Error("INTERNAL_ERROR", "An unexpected error occurred.", 500);
        }
    }

    private bool TryAcquire(string key, int perMinute)
    {
        // Limiters live in the memory cache with sliding expiry so idle users do not accumulate state.
        var limiter = cache.GetOrCreate("hub-limit:" + key, e =>
        {
            e.SlidingExpiration = TimeSpan.FromMinutes(5);
            e.RegisterPostEvictionCallback((_, value, _, _) => (value as IDisposable)?.Dispose());
            return new SlidingWindowRateLimiter(new SlidingWindowRateLimiterOptions
            {
                PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0, AutoReplenishment = true
            });
        })!;
        using var lease = limiter.AttemptAcquire();
        return lease.IsAcquired;
    }

    private static HubException Error(string code, string message, int status) =>
        new(JsonSerializer.Serialize(new { code, message, status }));
}

/// <summary>SignalR user id = the validated JWT "sub" claim.</summary>
public sealed class SubClaimUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User?.FindFirst(ClaimTypesEx.UserId)?.Value;
}

public sealed class SignalRRealtimeNotifier(IHubContext<ChatHub> hub) : IRealtimeNotifier
{
    public Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default) =>
        hub.Clients.User(userId.ToString()).SendAsync(eventName, payload, ct);

    public Task SendToUsersAsync(IEnumerable<Guid> userIds, string eventName, object payload, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().Select(i => i.ToString()).ToList();
        return ids.Count == 0 ? Task.CompletedTask : hub.Clients.Users(ids).SendAsync(eventName, payload, ct);
    }
}
