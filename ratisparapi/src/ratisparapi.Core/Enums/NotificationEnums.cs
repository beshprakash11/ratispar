namespace ratisparapi.Core.Enums;

public enum NotificationType
{
    NewLike = 0, SuperLike = 1, NewMatch = 2, NewMessage = 3, MissedCall = 4, IncomingCall = 5,
    ProfileVerification = 6, MediaProcessed = 7, MediaRejected = 8, SubscriptionActivated = 9,
    SubscriptionExpired = 10, SecurityAlert = 11, SystemAnnouncement = 12, ModerationNotice = 13
}

public enum NotificationChannel { InApp = 0, Realtime = 1, Push = 2, Email = 3 }

public enum DeliveryStatus { Pending = 0, Sent = 1, Failed = 2, Skipped = 3 }
