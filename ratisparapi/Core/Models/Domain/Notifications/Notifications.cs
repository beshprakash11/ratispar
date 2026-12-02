using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>Original model fixed: UserId added, Type is an enum, Title/Data added, ReadAt tracked alongside ReadStatus.</summary>
public class Notifications : BaseEntity, ISoftDeletable
{
    public Guid UserId { get; set; }
    public NotificationType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? DataJson { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? DeduplicationKey { get; set; }
    public bool ReadStatus { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public Users User { get; set; } = null!;
    public ICollection<NotificationDeliveries> Deliveries { get; set; } = new List<NotificationDeliveries>();
}

public class NotificationPreferences : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public bool PushNewLike { get; set; } = true;
    public bool PushSuperLike { get; set; } = true;
    public bool PushNewMatch { get; set; } = true;
    public bool PushNewMessage { get; set; } = true;
    public bool PushCalls { get; set; } = true;
    /// <summary>Off by default: push notifications never contain message text unless the user opts in.</summary>
    public bool PushMessagePreview { get; set; }
    public bool EmailNewMatch { get; set; }
    public bool EmailNewMessage { get; set; }
    public bool EmailAnnouncements { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
}

public class NotificationDeliveries : BaseEntity
{
    public Guid NotificationId { get; set; }
    public NotificationChannel Channel { get; set; }
    public Guid? DeviceId { get; set; }
    public DeliveryStatus Status { get; set; } = DeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? ProviderMessageId { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }

    public Notifications Notification { get; set; } = null!;
}
