using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class SubscriptionPlans : BaseEntity, IHasTimestamps
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Higher rank wins when a user holds overlapping grants.</summary>
    public int Rank { get; set; }
    public decimal PriceAmount { get; set; }
    public string Currency { get; set; } = "EUR";
    public int BillingPeriodMonths { get; set; } = 1;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public string? AppleProductId { get; set; }
    public string? GoogleProductId { get; set; }
    public string? StripePriceId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ICollection<PlanFeatures> Features { get; set; } = new List<PlanFeatures>();
}

public class PlanFeatures : BaseEntity
{
    public Guid PlanId { get; set; }
    public string FeatureKey { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    /// <summary>Null means unlimited.</summary>
    public int? Limit { get; set; }

    public SubscriptionPlans Plan { get; set; } = null!;
}

public class UserSubscriptions : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public Guid PlanId { get; set; }
    public SubscriptionStatus Status { get; set; }
    public PaymentProvider Provider { get; set; }
    public string? ExternalSubscriptionId { get; set; }
    public string? OriginalTransactionId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime CurrentPeriodStart { get; set; }
    public DateTime CurrentPeriodEnd { get; set; }
    public bool AutoRenew { get; set; }
    public bool CancelAtPeriodEnd { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Users User { get; set; } = null!;
    public SubscriptionPlans Plan { get; set; } = null!;
}

/// <summary>No card data is ever stored; only provider references.</summary>
public class Payments : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid? SubscriptionId { get; set; }
    public PaymentProvider Provider { get; set; }
    public string ExternalPaymentId { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EUR";
    public PaymentStatus Status { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? RefundedAt { get; set; }

    public Users User { get; set; } = null!;
    public UserSubscriptions? Subscription { get; set; }
}

public class PaymentWebhookEvents : BaseEntity
{
    public PaymentProvider Provider { get; set; }
    public string ExternalEventId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public WebhookProcessingStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? Error { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
}
