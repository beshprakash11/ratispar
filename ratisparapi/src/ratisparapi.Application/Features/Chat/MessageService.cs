using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Events;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Chat;

/// <summary>
/// All message operations. Used by both the REST controllers and ChatHub so the rules are identical on every transport.
/// Messages are persisted before any real-time event is broadcast.
/// </summary>
public interface IMessageService
{
    Task<MessageResponseDto> SendAsync(Guid userId, Guid conversationId, SendMessageDto dto, CancellationToken ct);
    Task<MessageResponseDto> EditAsync(Guid userId, Guid messageId, string content, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid messageId, bool forEveryone, CancellationToken ct);
    Task MarkDeliveredAsync(Guid userId, Guid messageId, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid messageId, CancellationToken ct);
    Task MarkConversationReadAsync(Guid userId, Guid conversationId, CancellationToken ct);
    Task AddReactionAsync(Guid userId, Guid messageId, string emoji, CancellationToken ct);
    Task RemoveReactionAsync(Guid userId, Guid messageId, CancellationToken ct);
    Task<CursorPage<MessageResponseDto>> GetHistoryAsync(Guid userId, Guid conversationId, MessageHistoryQuery query, CancellationToken ct);
    Task<CursorPage<MessageResponseDto>> SearchAsync(Guid userId, Guid conversationId, MessageSearchQuery query, CancellationToken ct);
    Task NotifyTypingAsync(Guid userId, Guid conversationId, bool isTyping, CancellationToken ct);
}

public sealed class MessageService(
    IAppDbContext db,
    IConversationAccess access,
    IRealtimeNotifier realtime,
    IOutbox outbox,
    TimeProvider clock,
    IOptions<ChatOptions> chatOptions,
    ILogger<MessageService> logger) : IMessageService
{
    private readonly ChatOptions _o = chatOptions.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ send

    public async Task<MessageResponseDto> SendAsync(Guid userId, Guid conversationId, SendMessageDto dto, CancellationToken ct)
    {
        // Idempotency: a retried send with the same client id returns the original message.
        var existingId = await db.Messages.AsNoTracking().Where(m => m.SenderId == userId && m.ClientMessageId == dto.ClientMessageId)
            .Select(m => new { m.Id, m.ConversationId }).FirstOrDefaultAsync(ct);
        if (existingId is not null)
        {
            if (existingId.ConversationId != conversationId)
                throw new ConflictException("This clientMessageId was already used in another conversation.");
            return (await LoadAsync(userId, [existingId.Id], ct)).Single();
        }

        var info = await access.EnsureAsync(userId, conversationId, requireSendable: true, ct);
        await ValidateContentAsync(userId, dto, ct);

        if (dto.ReplyToMessageId is { } replyId &&
            !await db.Messages.AnyAsync(m => m.Id == replyId && m.ConversationId == conversationId, ct))
            throw new RequestValidationException("replyToMessageId", "The replied-to message does not exist in this conversation.");

        var now = Now;
        var message = new Messages
        {
            ConversationId = conversationId, SenderId = userId, ClientMessageId = dto.ClientMessageId, Type = dto.Type,
            Content = string.IsNullOrWhiteSpace(dto.Content) ? null : dto.Content.Trim(),
            ReplyToMessageId = dto.ReplyToMessageId, SentAt = now, UpdatedAt = now
        };
        try
        {
            await db.ExecuteInTransactionAsync(async token =>
            {
                // Entities are added inside the unit of work: the execution strategy clears the change tracker before each attempt.
                db.Messages.Add(message);
                var order = 0;
                foreach (var mediaId in dto.AttachmentMediaIds ?? [])
                    db.MessageAttachments.Add(new MessageAttachments { MessageId = message.Id, MediaFileId = mediaId, SortOrder = order++ });
                db.MessageReceipts.Add(new MessageReceipts { MessageId = message.Id, UserId = info.OtherUserId });
                outbox.Enqueue(new MessageCreatedEvent(message.Id, conversationId, userId, info.OtherUserId));
                await db.SaveChangesAsync(token);
                await db.Conversations.Where(c => c.Id == conversationId).ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.LastMessageId, message.Id)
                    .SetProperty(c => c.LastMessageAt, now)
                    .SetProperty(c => c.UpdatedAt, now), token);
                await db.ConversationParticipants.Where(p => p.ConversationId == conversationId && p.UserId == info.OtherUserId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.UnreadCount, p => p.UnreadCount + 1)
                        .SetProperty(p => p.IsArchived, false), token);
                return true;
            }, cancellationToken: ct);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            // Concurrent retry with the same client id won the race.
            var winner = await db.Messages.AsNoTracking().Where(m => m.SenderId == userId && m.ClientMessageId == dto.ClientMessageId)
                .Select(m => m.Id).FirstAsync(ct);
            return (await LoadAsync(userId, [winner], ct)).Single();
        }

        var forSender = (await LoadAsync(userId, [message.Id], ct)).Single();
        var forRecipient = (await LoadAsync(info.OtherUserId, [message.Id], ct)).Single();
        await SafeBroadcastAsync(async () =>
        {
            await realtime.SendToUserAsync(info.OtherUserId, RealtimeEvents.ReceiveMessage, forRecipient, ct);
            await realtime.SendToUserAsync(userId, RealtimeEvents.MessageSent, forSender, ct); // syncs the sender's other devices
            await PushUnreadAsync(info.OtherUserId, ct);
        });
        return forSender;
    }

    private async Task ValidateContentAsync(Guid userId, SendMessageDto dto, CancellationToken ct)
    {
        var attachments = dto.AttachmentMediaIds ?? [];
        var hasText = !string.IsNullOrWhiteSpace(dto.Content);

        switch (dto.Type)
        {
            case MessageType.Text:
            case MessageType.Emoji:
                if (!hasText) throw new RequestValidationException("content", "Message text is required.");
                if (attachments.Count > 0) throw new RequestValidationException("attachmentMediaIds", "Text messages cannot have attachments.");
                break;
            case MessageType.Gif:
                if (!hasText || !Uri.TryCreate(dto.Content!.Trim(), UriKind.Absolute, out var gif) || gif.Scheme != Uri.UriSchemeHttps
                    || !_o.AllowedGifHosts.Contains(gif.Host, StringComparer.OrdinalIgnoreCase))
                    throw new RequestValidationException("content", "GIF messages must contain an https URL from an approved GIF provider.");
                break;
            default:
                if (attachments.Count == 0) throw new RequestValidationException("attachmentMediaIds", "This message type requires an attachment.");
                if (dto.Type != MessageType.MultipleImages && attachments.Count > 1)
                    throw new RequestValidationException("attachmentMediaIds", "Use MultipleImages to send more than one attachment.");
                await ValidateAttachmentsAsync(userId, dto.Type, attachments, ct);
                break;
        }
    }

    private async Task ValidateAttachmentsAsync(Guid userId, MessageType type, List<Guid> ids, CancellationToken ct)
    {
        var mediaEnabled = await db.FeatureFlags.AsNoTracking().Where(f => f.Key == "chat.media.enabled").Select(f => (bool?)f.IsEnabled).FirstOrDefaultAsync(ct);
        if (mediaEnabled == false) throw new ForbiddenException("Media messages are temporarily disabled.", ErrorCodes.FeatureDisabled);

        var allowed = type switch
        {
            MessageType.Image or MessageType.MultipleImages => new[] { MediaPurpose.ChatImage },
            MessageType.Video => [MediaPurpose.ChatVideo],
            MessageType.Audio => [MediaPurpose.ChatAudio],
            MessageType.VoiceNote => [MediaPurpose.VoiceNote],
            _ => []
        };
        var media = await db.MediaFiles.AsNoTracking().Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.OwnerId, m.Purpose, m.Status, AlreadySent = db.MessageAttachments.Any(a => a.MediaFileId == m.Id) })
            .ToListAsync(ct);

        foreach (var id in ids)
        {
            var m = media.FirstOrDefault(x => x.Id == id);
            if (m is null || m.OwnerId != userId)
                throw new RequestValidationException("attachmentMediaIds", "Attachments must be media you uploaded.");
            if (!allowed.Contains(m.Purpose))
                throw new RequestValidationException("attachmentMediaIds", $"Attachment {id} was not uploaded for this message type.");
            if (m.Status != MediaStatus.Ready)
                throw new BusinessRuleException("An attachment is still processing or was rejected.", ErrorCodes.MediaNotReady);
            if (m.AlreadySent)
                throw new RequestValidationException("attachmentMediaIds", "Each uploaded file can be sent once.");
        }
    }

    // ------------------------------------------------------------------ edit / delete

    public async Task<MessageResponseDto> EditAsync(Guid userId, Guid messageId, string content, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw new NotFoundException("Message not found.");
        var info = await access.EnsureAsync(userId, message.ConversationId, requireSendable: true, ct);
        if (message.SenderId != userId) throw new ForbiddenException("You can only edit your own messages.");
        if (message.DeletedForEveryoneAt is not null) throw new BusinessRuleException("Deleted messages cannot be edited.", ErrorCodes.ValidationFailed);
        if (message.Type != MessageType.Text) throw new BusinessRuleException("Only text messages can be edited.", ErrorCodes.ValidationFailed);
        if (Now - message.SentAt > TimeSpan.FromMinutes(_o.EditWindowMinutes))
            throw new BusinessRuleException($"Messages can only be edited within {_o.EditWindowMinutes} minutes.", ErrorCodes.ValidationFailed);

        var now = Now;
        message.Content = content.Trim();
        message.EditedAt = now;
        message.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        var mine = (await LoadAsync(userId, [messageId], ct)).Single();
        var theirs = (await LoadAsync(info.OtherUserId, [messageId], ct)).Single();
        await SafeBroadcastAsync(async () =>
        {
            await realtime.SendToUserAsync(info.OtherUserId, RealtimeEvents.MessageEdited, theirs, ct);
            await realtime.SendToUserAsync(userId, RealtimeEvents.MessageEdited, mine, ct);
        });
        return mine;
    }

    public async Task DeleteAsync(Guid userId, Guid messageId, bool forEveryone, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw new NotFoundException("Message not found.");
        var info = await access.EnsureAsync(userId, message.ConversationId, requireSendable: false, ct);
        var now = Now;

        if (!forEveryone)
        {
            if (!await db.MessageUserStates.AnyAsync(s => s.MessageId == messageId && s.UserId == userId, ct))
            {
                db.MessageUserStates.Add(new MessageUserStates { MessageId = messageId, UserId = userId, DeletedAt = now });
                await db.SaveChangesAsync(ct);
            }
            await SafeBroadcastAsync(() => realtime.SendToUserAsync(userId, RealtimeEvents.MessageDeleted,
                new MessageDeletedEventDto(messageId, message.ConversationId, false), ct));
            return;
        }

        if (message.SenderId != userId) throw new ForbiddenException("You can only delete your own messages for everyone.");
        if (message.DeletedForEveryoneAt is not null) return;
        if (now - message.SentAt > TimeSpan.FromMinutes(_o.DeleteForEveryoneWindowMinutes))
            throw new BusinessRuleException($"Messages can only be deleted for everyone within {_o.DeleteForEveryoneWindowMinutes} minutes.",
                ErrorCodes.ValidationFailed);

        // Content is removed from the conversation; any moderation evidence was already snapshotted when a report was filed.
        message.DeletedForEveryoneAt = now;
        message.Content = null;
        message.UpdatedAt = now;
        await db.MessageAttachments.Where(a => a.MessageId == messageId).ExecuteDeleteAsync(ct);
        await db.MessageReactions.Where(r => r.MessageId == messageId).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await db.MessageReceipts.Where(r => r.MessageId == messageId && r.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(r => r.ReadAt, now), ct);
        await RecalculateUnreadAsync(info.OtherUserId, message.ConversationId, ct);

        await SafeBroadcastAsync(async () =>
        {
            var payload = new MessageDeletedEventDto(messageId, message.ConversationId, true);
            await realtime.SendToUsersAsync([userId, info.OtherUserId], RealtimeEvents.MessageDeleted, payload, ct);
            await PushUnreadAsync(info.OtherUserId, ct);
        });
    }

    // ------------------------------------------------------------------ receipts

    public async Task MarkDeliveredAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var m = await db.Messages.AsNoTracking().Where(x => x.Id == messageId)
            .Select(x => new { x.ConversationId, x.SenderId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Message not found.");
        await access.EnsureAsync(userId, m.ConversationId, requireSendable: false, ct);
        if (m.SenderId == userId) return;

        var now = Now;
        var updated = await db.MessageReceipts.Where(r => r.MessageId == messageId && r.UserId == userId && r.DeliveredAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.DeliveredAt, now), ct);
        if (updated > 0)
            await SafeBroadcastAsync(() => realtime.SendToUserAsync(m.SenderId, RealtimeEvents.MessageDelivered,
                new MessageDeliveredEventDto(m.ConversationId, userId, [messageId], now), ct));
    }

    /// <summary>Marks the message and every earlier message from the other participant as read.</summary>
    public async Task MarkReadAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var m = await db.Messages.AsNoTracking().Where(x => x.Id == messageId)
            .Select(x => new { x.ConversationId, x.SentAt }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Message not found.");
        await access.EnsureAsync(userId, m.ConversationId, requireSendable: false, ct);
        await MarkReadUpToAsync(userId, m.ConversationId, m.SentAt, ct);
    }

    public async Task MarkConversationReadAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await access.EnsureAsync(userId, conversationId, requireSendable: false, ct);
        await MarkReadUpToAsync(userId, conversationId, Now, ct);
    }

    private async Task MarkReadUpToAsync(Guid userId, Guid conversationId, DateTime upTo, CancellationToken ct)
    {
        var now = Now;
        var pending = db.MessageReceipts.Where(r => r.UserId == userId && r.ReadAt == null
            && r.Message.ConversationId == conversationId && r.Message.SentAt <= upTo);
        var lastRead = await pending.OrderByDescending(r => r.Message.SentAt)
            .Select(r => new { r.MessageId, r.Message.SenderId }).FirstOrDefaultAsync(ct);
        if (lastRead is null) return;

        await pending.ExecuteUpdateAsync(s => s
            .SetProperty(r => r.ReadAt, now)
            .SetProperty(r => r.DeliveredAt, r => r.DeliveredAt ?? now), ct);
        await db.ConversationParticipants.Where(p => p.ConversationId == conversationId && p.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReadMessageId, lastRead.MessageId).SetProperty(p => p.LastReadAt, now), ct);
        await RecalculateUnreadAsync(userId, conversationId, ct);

        var sendReceipts = await db.UserSettings.AsNoTracking().Where(s => s.UserId == userId).Select(s => (bool?)s.SendReadReceipts).FirstOrDefaultAsync(ct) ?? true;
        await SafeBroadcastAsync(async () =>
        {
            if (sendReceipts)
                await realtime.SendToUserAsync(lastRead.SenderId, RealtimeEvents.MessageRead,
                    new MessageReadEventDto(conversationId, userId, lastRead.MessageId, now), ct);
            await PushUnreadAsync(userId, ct); // keeps the reader's other devices in sync
        });
    }

    private async Task RecalculateUnreadAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var unread = await db.MessageReceipts.CountAsync(r => r.UserId == userId && r.ReadAt == null
            && r.Message.ConversationId == conversationId && r.Message.DeletedForEveryoneAt == null, ct);
        await db.ConversationParticipants.Where(p => p.ConversationId == conversationId && p.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.UnreadCount, unread), ct);
    }

    // ------------------------------------------------------------------ reactions

    public async Task AddReactionAsync(Guid userId, Guid messageId, string emoji, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw new NotFoundException("Message not found.");
        var info = await access.EnsureAsync(userId, message.ConversationId, requireSendable: true, ct);
        if (message.DeletedForEveryoneAt is not null) throw new NotFoundException("Message not found.");

        var now = Now;
        var reaction = await db.MessageReactions.FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == userId, ct);
        if (reaction is null)
            db.MessageReactions.Add(new MessageReactions { MessageId = messageId, UserId = userId, Emoji = emoji, CreatedAt = now });
        else
        {
            reaction.Emoji = emoji;
            reaction.CreatedAt = now;
        }
        message.UpdatedAt = now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex)) { return; }

        await SafeBroadcastAsync(() => realtime.SendToUsersAsync([userId, info.OtherUserId], RealtimeEvents.ReactionAdded,
            new ReactionEventDto(messageId, message.ConversationId, userId, emoji), ct));
    }

    public async Task RemoveReactionAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw new NotFoundException("Message not found.");
        var info = await access.EnsureAsync(userId, message.ConversationId, requireSendable: false, ct);
        var reaction = await db.MessageReactions.FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == userId, ct);
        if (reaction is null) return;
        db.MessageReactions.Remove(reaction);
        message.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        await SafeBroadcastAsync(() => realtime.SendToUsersAsync([userId, info.OtherUserId], RealtimeEvents.ReactionRemoved,
            new ReactionEventDto(messageId, message.ConversationId, userId, reaction.Emoji), ct));
    }

    // ------------------------------------------------------------------ history, sync, search

    /// <summary>
    /// Newest-first history with keyset pagination. With <c>updatedSince</c> it instead returns every message created, edited, deleted or
    /// reacted to after that time (oldest change first) for offline synchronisation after a reconnect.
    /// Messages returned to the recipient are marked delivered.
    /// </summary>
    public async Task<CursorPage<MessageResponseDto>> GetHistoryAsync(Guid userId, Guid conversationId, MessageHistoryQuery query, CancellationToken ct)
    {
        await access.EnsureAsync(userId, conversationId, requireSendable: false, ct);
        var limit = PageSize.Clamp(query.Limit);
        var visible = db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId
            && !db.MessageUserStates.Any(s => s.MessageId == m.Id && s.UserId == userId));

        List<Guid> ids;
        string? next;
        bool hasMore;
        if (query.UpdatedSince is { } since)
        {
            var sinceUtc = since.ToUniversalTime();
            var cursor = TimeCursor.Decode(query.Cursor);
            var q = visible.Where(m => m.UpdatedAt > sinceUtc);
            if (cursor is not null)
            {
                var ts = cursor.Timestamp;
                var ties = cursor.TieIds;
                q = q.Where(m => m.UpdatedAt > ts || (m.UpdatedAt == ts && !ties.Contains(m.Id)));
            }
            var rows = await q.OrderBy(m => m.UpdatedAt).ThenBy(m => m.Id).Select(m => new { m.Id, m.UpdatedAt }).Take(limit + 1).ToListAsync(ct);
            hasMore = rows.Count > limit;
            if (hasMore) rows.RemoveAt(rows.Count - 1);
            ids = rows.Select(r => r.Id).ToList();
            next = TimeCursor.Next(rows, hasMore, r => r.UpdatedAt, r => r.Id, cursor);
        }
        else
        {
            var cursor = TimeCursor.Decode(query.Cursor);
            var q = visible;
            if (cursor is not null)
            {
                var ts = cursor.Timestamp;
                var ties = cursor.TieIds;
                q = q.Where(m => m.SentAt < ts || (m.SentAt == ts && !ties.Contains(m.Id)));
            }
            var rows = await q.OrderByDescending(m => m.SentAt).ThenBy(m => m.Id).Select(m => new { m.Id, m.SentAt }).Take(limit + 1).ToListAsync(ct);
            hasMore = rows.Count > limit;
            if (hasMore) rows.RemoveAt(rows.Count - 1);
            ids = rows.Select(r => r.Id).ToList();
            next = TimeCursor.Next(rows, hasMore, r => r.SentAt, r => r.Id, cursor);
        }

        await AutoMarkDeliveredAsync(userId, conversationId, ids, ct);
        var items = await LoadAsync(userId, ids, ct);
        return new CursorPage<MessageResponseDto>(items, next, hasMore);
    }

    public async Task<CursorPage<MessageResponseDto>> SearchAsync(Guid userId, Guid conversationId, MessageSearchQuery query, CancellationToken ct)
    {
        await access.EnsureAsync(userId, conversationId, requireSendable: false, ct);
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var pattern = "%" + EscapeLike(query.Q.Trim()) + "%";

        var q = db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId && m.DeletedForEveryoneAt == null
            && (m.Type == MessageType.Text || m.Type == MessageType.Emoji)
            && m.Content != null && EF.Functions.Like(m.Content, pattern, "\\")
            && !db.MessageUserStates.Any(s => s.MessageId == m.Id && s.UserId == userId));
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(m => m.SentAt < ts || (m.SentAt == ts && !ties.Contains(m.Id)));
        }
        var rows = await q.OrderByDescending(m => m.SentAt).ThenBy(m => m.Id).Select(m => new { m.Id, m.SentAt }).Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var items = await LoadAsync(userId, rows.Select(r => r.Id).ToList(), ct);
        return new CursorPage<MessageResponseDto>(items, TimeCursor.Next(rows, hasMore, r => r.SentAt, r => r.Id, cursor), hasMore);
    }

    public async Task NotifyTypingAsync(Guid userId, Guid conversationId, bool isTyping, CancellationToken ct)
    {
        var info = await access.TryGetSendableCachedAsync(userId, conversationId, ct);
        if (info is null) throw new NotFoundException("Conversation not found.");
        await realtime.SendToUserAsync(info.OtherUserId, isTyping ? RealtimeEvents.UserTyping : RealtimeEvents.UserStoppedTyping,
            new TypingEventDto(conversationId, userId), ct);
    }

    // ------------------------------------------------------------------ helpers

    private async Task AutoMarkDeliveredAsync(Guid userId, Guid conversationId, List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        var pending = await db.MessageReceipts.AsNoTracking()
            .Where(r => r.UserId == userId && r.DeliveredAt == null && ids.Contains(r.MessageId))
            .Select(r => new { r.MessageId, r.Message.SenderId }).ToListAsync(ct);
        if (pending.Count == 0) return;
        var now = Now;
        var pendingIds = pending.Select(p => p.MessageId).ToList();
        await db.MessageReceipts.Where(r => r.UserId == userId && pendingIds.Contains(r.MessageId) && r.DeliveredAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.DeliveredAt, now), ct);
        foreach (var group in pending.GroupBy(p => p.SenderId))
            await SafeBroadcastAsync(() => realtime.SendToUserAsync(group.Key, RealtimeEvents.MessageDelivered,
                new MessageDeliveredEventDto(conversationId, userId, group.Select(g => g.MessageId).ToList(), now), ct));
    }

    private async Task PushUnreadAsync(Guid userId, CancellationToken ct)
    {
        var counts = await db.ConversationParticipants.AsNoTracking()
            .Where(p => p.UserId == userId && p.UnreadCount > 0 && p.Conversation.Status == ConversationStatus.Active)
            .Select(p => p.UnreadCount).ToListAsync(ct);
        await realtime.SendToUserAsync(userId, RealtimeEvents.UnreadCountUpdated, new UnreadCountDto(counts.Count, counts.Sum()), ct);
    }

    /// <summary>Shapes messages for a specific viewer (receipt visibility, reactions-by-me), preserving the order of <paramref name="ids"/>.</summary>
    private async Task<List<MessageResponseDto>> LoadAsync(Guid viewerId, List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var rows = await db.Messages.AsNoTracking().Where(m => ids.Contains(m.Id)).Select(m => new
        {
            m.Id, m.ClientMessageId, m.ConversationId, m.SenderId, m.Type, m.Content, m.SentAt, m.UpdatedAt, m.EditedAt, m.DeletedForEveryoneAt,
            Reply = m.ReplyToMessage == null ? null : new
            {
                m.ReplyToMessage.Id, m.ReplyToMessage.SenderId, m.ReplyToMessage.Type, m.ReplyToMessage.Content,
                Deleted = m.ReplyToMessage.DeletedForEveryoneAt != null
            },
            Receipt = m.Receipts.Select(r => new { r.UserId, r.DeliveredAt, r.ReadAt }).FirstOrDefault(),
            Attachments = m.Attachments.OrderBy(a => a.SortOrder).Select(a => new
            {
                a.MediaFileId, a.MediaFile.Kind, a.MediaFile.ContentType, a.MediaFile.Width, a.MediaFile.Height,
                a.MediaFile.DurationMs, a.MediaFile.SizeBytes, a.MediaFile.WaveformJson
            }).ToList(),
            Reactions = m.Reactions.Select(r => new { r.UserId, r.Emoji }).ToList()
        }).AsSplitQuery().ToListAsync(ct);

        // Read receipts are hidden from the sender when the recipient turned them off.
        var recipientIds = rows.Where(r => r.SenderId == viewerId && r.Receipt is not null).Select(r => r.Receipt!.UserId).Distinct().ToList();
        var hidesReceipts = recipientIds.Count == 0 ? new HashSet<Guid>()
            : (await db.UserSettings.AsNoTracking().Where(s => recipientIds.Contains(s.UserId) && !s.SendReadReceipts).Select(s => s.UserId).ToListAsync(ct)).ToHashSet();

        var byId = rows.ToDictionary(r => r.Id);
        return ids.Where(byId.ContainsKey).Select(id =>
        {
            var r = byId[id];
            var deleted = r.DeletedForEveryoneAt is not null;
            MessageDeliveryStatus? status = null;
            DateTime? delivered = null, read = null;
            if (r.SenderId == viewerId && r.Receipt is not null)
            {
                delivered = r.Receipt.DeliveredAt;
                read = hidesReceipts.Contains(r.Receipt.UserId) ? null : r.Receipt.ReadAt;
                status = read is not null ? MessageDeliveryStatus.Read : delivered is not null || r.Receipt.ReadAt is not null
                    ? MessageDeliveryStatus.Delivered : MessageDeliveryStatus.Sent;
            }
            return new MessageResponseDto(
                r.Id, r.ClientMessageId, r.ConversationId, r.SenderId, r.Type,
                deleted ? null : r.Content,
                r.Reply is null ? null : new ReplyPreviewDto(r.Reply.Id, r.Reply.SenderId, r.Reply.Type, r.Reply.Deleted ? null : Truncate(r.Reply.Content, 200), r.Reply.Deleted),
                deleted ? [] : r.Attachments.Select(a => new MessageAttachmentDto(a.MediaFileId, a.Kind, a.ContentType,
                    ProfileReader.MediaUrl(a.MediaFileId), a.Kind == MediaKind.Audio ? null : ProfileReader.ThumbnailUrl(a.MediaFileId),
                    a.Width, a.Height, a.DurationMs, a.SizeBytes, a.WaveformJson)).ToList(),
                r.Reactions.GroupBy(x => x.Emoji).Select(g => new ReactionSummaryDto(g.Key, g.Count(), g.Any(x => x.UserId == viewerId))).ToList(),
                r.SentAt, r.UpdatedAt, r.EditedAt, deleted, status, delivered, read);
        }).ToList();
    }

    private async Task SafeBroadcastAsync(Func<Task> broadcast)
    {
        try { await broadcast(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Real-time broadcast failed; clients will resynchronise over REST");
        }
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
    private static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}
