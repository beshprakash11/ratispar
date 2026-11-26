namespace ratisparapi.Core.Enums;

public enum SubscriptionStatus { Pending = 0, Active = 1, Cancelled = 2, Expired = 3, GracePeriod = 4, Refunded = 5 }

public enum PaymentProvider { Stripe = 0, AppleAppStore = 1, GooglePlay = 2, Manual = 3 }

public enum PaymentStatus { Pending = 0, Succeeded = 1, Failed = 2, Refunded = 3 }

public enum WebhookProcessingStatus { Received = 0, Processed = 1, Failed = 2, Ignored = 3 }

public enum OutboxStatus { Pending = 0, Processing = 1, Processed = 2, Failed = 3 }
