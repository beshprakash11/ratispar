using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Chat;

/// <summary>Compact identity card used in match lists, inboxes and real-time events.</summary>
public sealed record UserSummaryDto(Guid Id, string DisplayName, int? Age, string? PhotoUrl, string? ThumbnailUrl, bool IsVerified, bool? IsOnline,
    bool IsAvailable);

public sealed record MessageAttachmentDto(Guid MediaId, MediaKind Kind, string ContentType, string Url, string? ThumbnailUrl,
    int? Width, int? Height, int? DurationMs, long SizeBytes, string? WaveformJson);

public sealed record ReactionSummaryDto(string Emoji, int Count, bool ReactedByMe);

public sealed record ReplyPreviewDto(Guid MessageId, Guid SenderId, MessageType Type, string? Content, bool IsDeleted);

public enum MessageDeliveryStatus { Sent = 0, Delivered = 1, Read = 2 }

public sealed record MessageResponseDto(
    Guid Id,
    Guid ClientMessageId,
    Guid ConversationId,
    Guid SenderId,
    MessageType Type,
    string? Content,
    ReplyPreviewDto? ReplyTo,
    IReadOnlyList<MessageAttachmentDto> Attachments,
    IReadOnlyList<ReactionSummaryDto> Reactions,
    DateTime SentAt,
    DateTime UpdatedAt,
    DateTime? EditedAt,
    bool IsDeleted,
    // Status/DeliveredAt/ReadAt are only populated for messages sent by the caller.
    MessageDeliveryStatus? Status,
    DateTime? DeliveredAt,
    DateTime? ReadAt);

public sealed record MessageReceiptDto(Guid MessageId, Guid ConversationId, Guid UserId, DateTime? DeliveredAt, DateTime? ReadAt);

public sealed record MessagePreviewDto(Guid Id, Guid SenderId, MessageType Type, string? Content, DateTime SentAt, bool IsDeleted);

public sealed record ConversationDto(
    Guid Id,
    Guid MatchId,
    ConversationStatus Status,
    UserSummaryDto OtherUser,
    MessagePreviewDto? LastMessage,
    int UnreadCount,
    bool IsMuted,
    DateTime? MutedUntil,
    bool IsArchived,
    DateTime CreatedAt,
    DateTime? LastMessageAt);

public sealed record SendMessageDto(Guid ClientMessageId, MessageType Type, string? Content, Guid? ReplyToMessageId, List<Guid>? AttachmentMediaIds);
public sealed record EditMessageDto(string Content);
public sealed record ReactionRequestDto(string Emoji);
public sealed record MuteConversationDto(bool Muted, DateTime? Until);
public sealed record ArchiveConversationDto(bool Archived);

public sealed record MessageHistoryQuery(string? Cursor, int? Limit, DateTime? UpdatedSince);
public sealed record MessageSearchQuery(string Q, string? Cursor, int? Limit);
public sealed record ConversationListQuery(bool? Archived, string? Cursor, int? Limit);

public sealed record UnreadCountDto(int Conversations, int Messages);

// Real-time payloads
public sealed record TypingEventDto(Guid ConversationId, Guid UserId);
public sealed record MessageDeletedEventDto(Guid MessageId, Guid ConversationId, bool ForEveryone);
public sealed record MessageReadEventDto(Guid ConversationId, Guid ReaderId, Guid UpToMessageId, DateTime ReadAt);
public sealed record MessageDeliveredEventDto(Guid ConversationId, Guid RecipientId, IReadOnlyList<Guid> MessageIds, DateTime DeliveredAt);
public sealed record ReactionEventDto(Guid MessageId, Guid ConversationId, Guid UserId, string Emoji);
public sealed record ConversationClosedEventDto(Guid ConversationId, string Reason);
public sealed record PresenceEventDto(Guid UserId, DateTime? LastSeenAt);
