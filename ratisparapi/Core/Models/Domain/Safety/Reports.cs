using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>Original model fixed: reporter/reported user FKs added, Reason/Status are enums, ResolvedAt nullable.</summary>
public class Reports : BaseEntity
{
    public Guid ReporterId { get; set; }
    public Guid ReportedUserId { get; set; }
    public ReportReason Reason { get; set; }
    public string? Description { get; set; }
    public Guid? MessageId { get; set; }
    public Guid? MediaFileId { get; set; }
    public ReportStatus Status { get; set; } = ReportStatus.Open;
    public Guid? AssignedModeratorId { get; set; }
    public Guid? ResolvedById { get; set; }
    public string? ResolutionNotes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Users Reporter { get; set; } = null!;
    public Users ReportedUser { get; set; } = null!;
    public ICollection<ReportEvidence> Evidence { get; set; } = new List<ReportEvidence>();
}

public class ReportEvidence : BaseEntity
{
    public Guid ReportId { get; set; }
    public Guid? MediaFileId { get; set; }
    public Guid? MessageId { get; set; }
    /// <summary>Snapshot of reported message text so evidence survives edits/deletion.</summary>
    public string? SnapshotText { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime RetainUntil { get; set; }

    public Reports Report { get; set; } = null!;
}

public class ModerationActions : BaseEntity
{
    public Guid? TargetUserId { get; set; }
    public Guid ModeratorId { get; set; }
    public ModerationActionType ActionType { get; set; }
    public Guid? ReportId { get; set; }
    public Guid? MediaFileId { get; set; }
    public Guid? VerificationId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public class ModerationAppeals : BaseEntity
{
    public Guid ModerationActionId { get; set; }
    public Guid UserId { get; set; }
    public string Message { get; set; } = string.Empty;
    public AppealStatus Status { get; set; } = AppealStatus.Pending;
    public Guid? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ResponseNotes { get; set; }
    public DateTime CreatedAt { get; set; }

    public ModerationActions ModerationAction { get; set; } = null!;
}

public class UserBans : BaseEntity
{
    public Guid UserId { get; set; }
    public BanType BanType { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid BannedById { get; set; }
    public Guid? ModerationActionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LiftedAt { get; set; }
    public Guid? LiftedById { get; set; }

    public Users User { get; set; } = null!;
}

/// <summary>Covers both general audit events and administrator activity (no separate AdminActivityLogs table).</summary>
public class AuditLogs : BaseEntity
{
    public Guid? ActorUserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? DetailsJson { get; set; }
    public string? IpAddress { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime CreatedAt { get; set; }
}
