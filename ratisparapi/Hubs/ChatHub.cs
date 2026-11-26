using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Core.Enums;

namespace ratisparapi.Hubs;

/// <summary>
/// Authenticated real-time endpoint at /hubs/chat. Every method re-validates conversation membership, match status, blocks and
/// account status through the same services as the REST API. See docs/SIGNALR.md for the full contract.
/// </summary>
[Authorize]
public sealed class ChatHub(
    IMessageService messages,
    ICallService calls,
    IConversationAccess access,
    IPresenceTracker presence,
    IAppDbContext db,
    IRealtimeNotifier notifier,
    TimeProvider clock,
    ILogger<ChatHub> logger) : Hub
{
    public const string Route = "/hubs/chat";

    private Guid UserId => Guid.Parse(Context.UserIdentifier!);
    private CancellationToken Ct => Context.ConnectionAborted;

    public override async Task OnConnectedAsync()
    {
        var userId = UserId;
        if (await presence.ConnectedAsync(userId, Context.ConnectionId))
            await BroadcastPresenceAsync(userId, online: true, lastSeen: null);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = UserId;
        if (await presence.DisconnectedAsync(userId, Context.ConnectionId))
        {
            var now = clock.GetUtcNow().UtcDateTime;
            try
            {
                await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastActiveAt, now));
            }
            catch (Exception ex) { logger.LogWarning(ex, "Failed to record last seen"); }
            await BroadcastPresenceAsync(userId, online: false, lastSeen: now);
        }
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Marks the conversation as open on this connection (suppresses message push notifications). Validates membership.</summary>
    public async Task JoinConversation(Guid conversationId)
    {
        await access.EnsureAsync(UserId, conversationId, requireSendable: false, Ct);
        await presence.SetViewingAsync(UserId, Context.ConnectionId, conversationId);
    }

    public Task LeaveConversation(Guid conversationId) => presence.SetViewingAsync(UserId, Context.ConnectionId, null);

    /// <summary>Persists and delivers a message. Returns the stored message (acknowledgement). Safe to retry with the same clientMessageId.</summary>
    public Task<MessageResponseDto> SendMessage(Guid conversationId, SendMessageDto message) =>
        messages.SendAsync(UserId, conversationId, message, Ct);

    public Task<MessageResponseDto> EditMessage(Guid messageId, string content) => messages.EditAsync(UserId, messageId, content, Ct);

    public Task DeleteMessage(Guid messageId, bool forEveryone) => messages.DeleteAsync(UserId, messageId, forEveryone, Ct);

    public Task MarkAsDelivered(Guid messageId) => messages.MarkDeliveredAsync(UserId, messageId, Ct);

    public Task MarkAsRead(Guid messageId) => messages.MarkReadAsync(UserId, messageId, Ct);

    public Task MarkConversationAsRead(Guid conversationId) => messages.MarkConversationReadAsync(UserId, conversationId, Ct);

    public Task StartTyping(Guid conversationId) => messages.NotifyTypingAsync(UserId, conversationId, true, Ct);

    public Task StopTyping(Guid conversationId) => messages.NotifyTypingAsync(UserId, conversationId, false, Ct);

    public Task AddReaction(Guid messageId, string emoji)
    {
        if (string.IsNullOrWhiteSpace(emoji) || emoji.Length > 32 || emoji.Any(char.IsLetterOrDigit))
            throw new HubException("{\"code\":\"VALIDATION_FAILED\",\"message\":\"A reaction must be an emoji.\",\"status\":400}");
        return messages.AddReactionAsync(UserId, messageId, emoji, Ct);
    }

    public Task RemoveReaction(Guid messageId) => messages.RemoveReactionAsync(UserId, messageId, Ct);

    /// <summary>Relays WebRTC signalling to the other call participant. type: offer | answer | ice-candidate | renegotiate | hangup.</summary>
    public Task SendCallSignal(Guid callId, string type, string payload) => calls.RelaySignalAsync(UserId, callId, type, payload, Ct);

    private async Task BroadcastPresenceAsync(Guid userId, bool online, DateTime? lastSeen)
    {
        try
        {
            var settings = await db.UserSettings.AsNoTracking().Where(s => s.UserId == userId)
                .Select(s => new { s.ShowOnlineStatus, s.ShowLastActive }).FirstOrDefaultAsync();
            if (settings is { ShowOnlineStatus: false }) return;

            var partners = await db.Matches.AsNoTracking()
                .Where(m => (m.User1Id == userId || m.User2Id == userId) && m.Status == MatchStatus.Active)
                .Select(m => m.User1Id == userId ? m.User2Id : m.User1Id).ToListAsync();
            if (partners.Count == 0) return;

            var payload = new PresenceEventDto(userId, settings is { ShowLastActive: false } ? null : lastSeen);
            await notifier.SendToUsersAsync(partners, online ? RealtimeEvents.UserOnline : RealtimeEvents.UserOffline, payload);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Presence broadcast failed");
        }
    }
}
