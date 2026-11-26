using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class AccountDeletionRequests : BaseEntity
{
    public Guid UserId { get; set; }
    public DeletionRequestStatus Status { get; set; } = DeletionRequestStatus.Pending;
    public string? Reason { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime ScheduledFor { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public Users User { get; set; } = null!;
}
