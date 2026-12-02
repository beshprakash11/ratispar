using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Original model fixed: ConversationId/SenderId added; ReadStatus flag replaced by per-recipient MessageReceipts.
/// (SenderId, ClientMessageId) is unique so client retries never create duplicates.
/// </summary>
public class Messages : BaseEntity
{
    public Guid ConversationId { get; set; }
    public Guid SenderId { get; set; }
    public Guid ClientMessageId { get; set; }
    public MessageType Type { get; set; }
    public string? Content { get; set; }
    public Guid? ReplyToMessageId { get; set; }
    public DateTime SentAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? EditedAt { get; set; }
    public DateTime? DeletedForEveryoneAt { get; set; }

    public Conversations Conversation { get; set; } = null!;
    public Users Sender { get; set; } = null!;
    public Messages? ReplyToMessage { get; set; }
    public ICollection<MessageAttachments> Attachments { get; set; } = new List<MessageAttachments>();
    public ICollection<MessageReceipts> Receipts { get; set; } = new List<MessageReceipts>();
    public ICollection<MessageReactions> Reactions { get; set; } = new List<MessageReactions>();
}

public class MessageAttachments : BaseEntity
{
    public Guid MessageId { get; set; }
    public Guid MediaFileId { get; set; }
    public int SortOrder { get; set; }

    public Messages Message { get; set; } = null!;
    public MediaFiles MediaFile { get; set; } = null!;
}

public class MessageReceipts : BaseEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime? ReadAt { get; set; }

    public Messages Message { get; set; } = null!;
}

/// <summary>One reaction per user per message; adding a new emoji replaces the previous one.</summary>
public class MessageReactions : BaseEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public string Emoji { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public Messages Message { get; set; } = null!;
}

/// <summary>Per-user state, currently "deleted for me".</summary>
public class MessageUserStates : BaseEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public DateTime DeletedAt { get; set; }

    public Messages Message { get; set; } = null!;
}
