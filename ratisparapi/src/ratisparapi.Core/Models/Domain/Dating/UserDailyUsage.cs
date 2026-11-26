using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserDailyUsage : BaseEntity
{
    public Guid UserId { get; set; }
    public DateOnly UsageDate { get; set; }
    public string FeatureKey { get; set; } = string.Empty;
    public int Count { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>Per-user grants on top of plan features (promotions, admin grants, one-off purchases).</summary>
public class UserEntitlements : BaseEntity
{
    public Guid UserId { get; set; }
    public string FeatureKey { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    /// <summary>Null means unlimited.</summary>
    public int? Limit { get; set; }
    public EntitlementSource Source { get; set; }
    public Guid? SourceReferenceId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public Guid? GrantedById { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }

    public Users User { get; set; } = null!;
}
