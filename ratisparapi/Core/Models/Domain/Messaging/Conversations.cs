using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class Conversations : BaseEntity, IHasTimestamps
{
    public Guid MatchId { get; set; }
    public ConversationStatus Status { get; set; } = ConversationStatus.Active;
    public DateTime? ClosedAt { get; set; }
    public string? ClosedReason { get; set; }
    public Guid? LastMessageId { get; set; }
    public DateTime? LastMessageAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Matches Match { get; set; } = null!;
    public ICollection<ConversationParticipants> Participants { get; set; } = new List<ConversationParticipants>();
    public ICollection<Messages> Messages { get; set; } = new List<Messages>();
}

public class ConversationParticipants : BaseEntity
{
    public Guid ConversationId { get; set; }
    public Guid UserId { get; set; }
    public DateTime JoinedAt { get; set; }
    public bool IsMuted { get; set; }
    public DateTime? MutedUntil { get; set; }
    public bool IsArchived { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public Guid? LastReadMessageId { get; set; }
    public DateTime? LastReadAt { get; set; }
    public int UnreadCount { get; set; }

    public Conversations Conversation { get; set; } = null!;
    public Users User { get; set; } = null!;
}
