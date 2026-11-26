using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserVerifications : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public VerificationType Type { get; set; }
    public VerificationStatus Status { get; set; } = VerificationStatus.Pending;
    /// <summary>Evidence stored in the restricted Verification storage area, never public profile media.</summary>
    public Guid? EvidenceMediaFileId { get; set; }
    public string? Provider { get; set; }
    public string? ProviderReference { get; set; }
    public string? UserNotes { get; set; }
    public Guid? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime SubmittedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? EvidencePurgedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
    public MediaFiles? EvidenceMediaFile { get; set; }
}
