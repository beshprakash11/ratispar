namespace ratisparapi.Application.Abstractions;

/// <summary>Server-to-client SignalR event names (see docs/SIGNALR.md).</summary>
public static class RealtimeEvents
{
    public const string ReceiveMessage = "ReceiveMessage";
    public const string MessageSent = "MessageSent";
    public const string MessageDelivered = "MessageDelivered";
    public const string MessageRead = "MessageRead";
    public const string MessageEdited = "MessageEdited";
    public const string MessageDeleted = "MessageDeleted";
    public const string UserTyping = "UserTyping";
    public const string UserStoppedTyping = "UserStoppedTyping";
    public const string UserOnline = "UserOnline";
    public const string UserOffline = "UserOffline";
    public const string ReactionAdded = "ReactionAdded";
    public const string ReactionRemoved = "ReactionRemoved";
    public const string NewMatch = "NewMatch";
    public const string ReceiveNotification = "ReceiveNotification";
    public const string ConversationClosed = "ConversationClosed";
    public const string ConversationUpdated = "ConversationUpdated";
    public const string UnreadCountUpdated = "UnreadCountUpdated";
    public const string MediaProcessingCompleted = "MediaProcessingCompleted";
    public const string MediaProcessingFailed = "MediaProcessingFailed";
    public const string IncomingCall = "IncomingCall";
    public const string CallAccepted = "CallAccepted";
    public const string CallDeclined = "CallDeclined";
    public const string CallCancelled = "CallCancelled";
    public const string CallEnded = "CallEnded";
    public const string CallSignal = "CallSignal";
}

/// <summary>Pushes events to every connection of a user (all devices). Delivery is best-effort; clients resync over REST.</summary>
public interface IRealtimeNotifier
{
    Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default);
    Task SendToUsersAsync(IEnumerable<Guid> userIds, string eventName, object payload, CancellationToken ct = default);
}

/// <summary>Tracks SignalR connections per user. In-memory for a single server, Redis when configured.</summary>
public interface IPresenceTracker
{
    /// <summary>Returns true when this is the user's first live connection.</summary>
    Task<bool> ConnectedAsync(Guid userId, string connectionId);
    /// <summary>Returns true when the user has no live connections left.</summary>
    Task<bool> DisconnectedAsync(Guid userId, string connectionId);
    Task<bool> IsOnlineAsync(Guid userId);
    Task<IReadOnlySet<Guid>> GetOnlineAsync(IEnumerable<Guid> userIds);
    Task SetViewingAsync(Guid userId, string connectionId, Guid? conversationId);
    /// <summary>True when any of the user's connections currently has the conversation open.</summary>
    Task<bool> IsViewingAsync(Guid userId, Guid conversationId);
    /// <summary>Refreshes expiry of connections owned by this server (called periodically).</summary>
    Task HeartbeatAsync();
}

public sealed record PushMessage(string Title, string Body, IReadOnlyDictionary<string, string> Data, string? CollapseKey);
public sealed record PushResult(bool Success, bool TokenInvalid, string? ProviderMessageId, string? Error);

public interface IPushNotificationSender
{
    bool IsConfigured { get; }
    Task<PushResult> SendAsync(string deviceToken, PushMessage message, CancellationToken ct = default);
}

/// <summary>Adds integration events to the current unit of work; they are dispatched after commit by the outbox processor.</summary>
public interface IOutbox
{
    void Enqueue<TEvent>(TEvent @event) where TEvent : class;
}

public interface IOutboxEventHandler<in TEvent> where TEvent : class
{
    Task HandleAsync(TEvent @event, CancellationToken ct);
}
