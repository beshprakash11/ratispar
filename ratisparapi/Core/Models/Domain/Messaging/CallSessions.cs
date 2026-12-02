using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class CallSessions : BaseEntity
{
    public Guid ConversationId { get; set; }
    public Guid CallerId { get; set; }
    public Guid CalleeId { get; set; }
    public CallType Type { get; set; }
    public CallStatus Status { get; set; } = CallStatus.Ringing;
    public DateTime CreatedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public Guid? EndedById { get; set; }
    public string? EndReason { get; set; }
    public int? DurationSeconds { get; set; }
    public DateTime ExpiresAt { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Conversations Conversation { get; set; } = null!;
}
