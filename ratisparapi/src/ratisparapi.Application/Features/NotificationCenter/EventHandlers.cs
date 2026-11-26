using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Events;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.NotificationCenter;

public sealed class MatchCreatedHandler(IAppDbContext db, INotificationService notifications) : IOutboxEventHandler<MatchCreatedEvent>
{
    public async Task HandleAsync(MatchCreatedEvent e, CancellationToken ct)
    {
        var match = await db.Matches.AsNoTracking().Where(m => m.Id == e.MatchId).Select(m => new { m.Status }).FirstOrDefaultAsync(ct);
        if (match is null || match.Status != MatchStatus.Active) return;

        var names = await db.Users.AsNoTracking().Where(u => u.Id == e.User1Id || u.Id == e.User2Id)
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        foreach (var (me, other) in new[] { (e.User1Id, e.User2Id), (e.User2Id, e.User1Id) })
        {
            await notifications.NotifyAsync(new NotificationRequest(
                me, NotificationType.NewMatch, "It's a match!",
                $"You and {names.GetValueOrDefault(other, "someone")} liked each other.",
                new Dictionary<string, string>
                {
                    ["matchId"] = e.MatchId.ToString(), ["conversationId"] = e.ConversationId.ToString(), ["userId"] = other.ToString()
                },
                ActorUserId: other, DeduplicationKey: $"match:{e.MatchId:N}", Email: true), ct);
        }
    }
}

public sealed class LikeReceivedHandler(IAppDbContext db, INotificationService notifications, IEntitlementService entitlements)
    : IOutboxEventHandler<LikeReceivedEvent>
{
    public async Task HandleAsync(LikeReceivedEvent e, CancellationToken ct)
    {
        // Skip if the like has since been withdrawn or turned into a match.
        var stillPending = await db.Likes.AnyAsync(l => l.SenderId == e.SenderId && l.ReceiverId == e.ReceiverId && l.Type != LikeType.Pass, ct);
        if (!stillPending) return;

        string title, message;
        if (e.IsSuperLike)
        {
            var name = await db.Users.AsNoTracking().Where(u => u.Id == e.SenderId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
            (title, message) = ("New Super Like", $"{name ?? "Someone"} super liked you!");
        }
        else
        {
            var canSee = (await entitlements.GetAsync(e.ReceiverId, ct)).Has(FeatureKeys.SeeWhoLikesYou);
            var name = canSee ? await db.Users.AsNoTracking().Where(u => u.Id == e.SenderId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) : null;
            (title, message) = ("New like", name is null ? "Someone liked your profile." : $"{name} liked your profile.");
        }

        await notifications.NotifyAsync(new NotificationRequest(
            e.ReceiverId, e.IsSuperLike ? NotificationType.SuperLike : NotificationType.NewLike, title, message,
            new Dictionary<string, string> { ["likeType"] = e.IsSuperLike ? "super" : "like" },
            ActorUserId: e.SenderId,
            DeduplicationKey: $"like:{e.SenderId:N}:{e.ReceiverId:N}:{(e.IsSuperLike ? "s" : "l")}"), ct);
    }
}

/// <summary>Push-only notification for offline recipients. Message text is included only if the recipient enabled previews.</summary>
public sealed class MessageCreatedHandler(IAppDbContext db, INotificationService notifications) : IOutboxEventHandler<MessageCreatedEvent>
{
    public async Task HandleAsync(MessageCreatedEvent e, CancellationToken ct)
    {
        var message = await db.Messages.AsNoTracking().Where(m => m.Id == e.MessageId)
            .Select(m => new { m.Type, m.Content, m.DeletedForEveryoneAt, Status = m.Conversation.Status }).FirstOrDefaultAsync(ct);
        if (message is null || message.DeletedForEveryoneAt is not null || message.Status != ConversationStatus.Active) return;

        var alreadyRead = await db.MessageReceipts.AnyAsync(r => r.MessageId == e.MessageId && r.UserId == e.RecipientId && r.ReadAt != null, ct);
        if (alreadyRead) return;

        var sender = await db.Users.AsNoTracking().Where(u => u.Id == e.SenderId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) ?? "New message";
        var preview = await db.NotificationPreferences.AsNoTracking().Where(p => p.UserId == e.RecipientId)
            .Select(p => p.PushMessagePreview).FirstOrDefaultAsync(ct);

        var body = message.Type switch
        {
            MessageType.Text or MessageType.Emoji when preview && message.Content is not null =>
                message.Content.Length > 120 ? message.Content[..120] + "…" : message.Content,
            MessageType.Image or MessageType.MultipleImages => "Sent a photo",
            MessageType.Video => "Sent a video",
            MessageType.Audio => "Sent an audio file",
            MessageType.VoiceNote => "Sent a voice message",
            MessageType.Gif => "Sent a GIF",
            _ => "Sent you a message"
        };

        await notifications.NotifyAsync(new NotificationRequest(
            e.RecipientId, NotificationType.NewMessage, sender, body,
            new Dictionary<string, string> { ["conversationId"] = e.ConversationId.ToString(), ["messageId"] = e.MessageId.ToString() },
            ActorUserId: e.SenderId, ConversationId: e.ConversationId, Persist: false), ct);
    }
}
