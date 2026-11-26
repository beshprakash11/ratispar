using System.Collections.Concurrent;
using ratisparapi.Application.Abstractions;

namespace ratisparapi.Infrastructure.Realtime;

/// <summary>Presence for a single application instance. Connections disappear with the process, so no expiry is needed.</summary>
public sealed class InMemoryPresenceTracker : IPresenceTracker
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, Guid?>> _users = new();

    public Task<bool> ConnectedAsync(Guid userId, string connectionId)
    {
        var connections = _users.GetOrAdd(userId, _ => new ConcurrentDictionary<string, Guid?>());
        bool first;
        lock (connections)
        {
            first = connections.IsEmpty;
            connections[connectionId] = null;
        }
        return Task.FromResult(first);
    }

    public Task<bool> DisconnectedAsync(Guid userId, string connectionId)
    {
        if (!_users.TryGetValue(userId, out var connections)) return Task.FromResult(true);
        bool last;
        lock (connections)
        {
            connections.TryRemove(connectionId, out _);
            last = connections.IsEmpty;
            if (last) _users.TryRemove(new KeyValuePair<Guid, ConcurrentDictionary<string, Guid?>>(userId, connections));
        }
        return Task.FromResult(last);
    }

    public Task<bool> IsOnlineAsync(Guid userId) => Task.FromResult(_users.TryGetValue(userId, out var c) && !c.IsEmpty);

    public Task<IReadOnlySet<Guid>> GetOnlineAsync(IEnumerable<Guid> userIds) =>
        Task.FromResult<IReadOnlySet<Guid>>(userIds.Where(id => _users.TryGetValue(id, out var c) && !c.IsEmpty).ToHashSet());

    public Task SetViewingAsync(Guid userId, string connectionId, Guid? conversationId)
    {
        if (_users.TryGetValue(userId, out var connections) && connections.ContainsKey(connectionId))
            connections[connectionId] = conversationId;
        return Task.CompletedTask;
    }

    public Task<bool> IsViewingAsync(Guid userId, Guid conversationId) =>
        Task.FromResult(_users.TryGetValue(userId, out var c) && c.Values.Any(v => v == conversationId));

    public Task HeartbeatAsync() => Task.CompletedTask;
}
