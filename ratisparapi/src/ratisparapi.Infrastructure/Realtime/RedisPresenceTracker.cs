using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using StackExchange.Redis;

namespace ratisparapi.Infrastructure.Realtime;

/// <summary>
/// Presence shared across application instances. Each user has a hash of connectionId → "expiresAtUnix|conversationId".
/// Entries owned by a crashed server expire because only live servers refresh them (see <see cref="HeartbeatAsync"/>).
/// </summary>
public sealed class RedisPresenceTracker(IConnectionMultiplexer redis, IOptions<RedisOptions> options, TimeProvider clock) : IPresenceTracker
{
    private static readonly TimeSpan EntryTtl = TimeSpan.FromSeconds(90);
    private readonly string _prefix = options.Value.InstanceName + "presence:";
    private readonly ConcurrentDictionary<string, (Guid UserId, Guid? Conversation)> _local = new();
    private IDatabase Db => redis.GetDatabase();

    public async Task<bool> ConnectedAsync(Guid userId, string connectionId)
    {
        _local[connectionId] = (userId, null);
        var wasOnline = await IsOnlineAsync(userId);
        await WriteAsync(userId, connectionId, null);
        return !wasOnline;
    }

    public async Task<bool> DisconnectedAsync(Guid userId, string connectionId)
    {
        _local.TryRemove(connectionId, out _);
        await Db.HashDeleteAsync(Key(userId), connectionId);
        return !await IsOnlineAsync(userId);
    }

    public async Task<bool> IsOnlineAsync(Guid userId) => (await LiveEntriesAsync(userId)).Count > 0;

    public async Task<IReadOnlySet<Guid>> GetOnlineAsync(IEnumerable<Guid> userIds)
    {
        var result = new HashSet<Guid>();
        foreach (var id in userIds.Distinct())
            if (await IsOnlineAsync(id)) result.Add(id);
        return result;
    }

    public async Task SetViewingAsync(Guid userId, string connectionId, Guid? conversationId)
    {
        if (!_local.ContainsKey(connectionId)) return;
        _local[connectionId] = (userId, conversationId);
        await WriteAsync(userId, connectionId, conversationId);
    }

    public async Task<bool> IsViewingAsync(Guid userId, Guid conversationId) =>
        (await LiveEntriesAsync(userId)).Any(e => e == conversationId);

    public async Task HeartbeatAsync()
    {
        foreach (var (connectionId, (userId, conversation)) in _local)
            await WriteAsync(userId, connectionId, conversation);
    }

    private async Task WriteAsync(Guid userId, string connectionId, Guid? conversationId)
    {
        var expires = clock.GetUtcNow().Add(EntryTtl).ToUnixTimeSeconds();
        await Db.HashSetAsync(Key(userId), connectionId, $"{expires}|{conversationId?.ToString("N") ?? ""}");
        await Db.KeyExpireAsync(Key(userId), EntryTtl * 2);
    }

    /// <summary>Returns the viewed conversation (or null) for every non-expired connection, pruning expired ones.</summary>
    private async Task<List<Guid?>> LiveEntriesAsync(Guid userId)
    {
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var entries = await Db.HashGetAllAsync(Key(userId));
        var live = new List<Guid?>();
        foreach (var e in entries)
        {
            var parts = e.Value.ToString().Split('|');
            if (parts.Length == 2 && long.TryParse(parts[0], out var exp) && exp > now)
                live.Add(Guid.TryParseExact(parts[1], "N", out var c) ? c : null);
            else
                await Db.HashDeleteAsync(Key(userId), e.Name);
        }
        return live;
    }

    private string Key(Guid userId) => _prefix + userId.ToString("N");
}

/// <summary>Refreshes presence entries owned by this instance.</summary>
public sealed class PresenceHeartbeatService(IPresenceTracker presence, Microsoft.Extensions.Logging.ILogger<PresenceHeartbeatService> logger)
    : Microsoft.Extensions.Hosting.BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await presence.HeartbeatAsync(); }
            catch (Exception ex) { Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger, ex, "Presence heartbeat failed"); }
        }
    }
}
