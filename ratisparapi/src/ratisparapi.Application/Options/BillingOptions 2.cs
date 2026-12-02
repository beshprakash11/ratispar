using System.ComponentModel.DataAnnotations;

namespace ratisparapi.Application.Options;

public sealed class PaymentProvidersOptions
{
    public const string Section = "PaymentProviders";
    public StripeOptions Stripe { get; set; } = new();
    public AppleAppStoreOptions Apple { get; set; } = new();
    public GooglePlayOptions Google { get; set; } = new();
}

public sealed class StripeOptions
{
    public bool Enabled { get; set; }
    public string? SecretKey { get; set; }
    public string? WebhookSecret { get; set; }
    /// <summary>Fixed redirect targets (never taken from the client, preventing open redirects). {CHECKOUT_SESSION_ID} is filled in by Stripe.</summary>
    public string SuccessUrl { get; set; } = "https://app.ratispar.example/billing/success?session_id={CHECKOUT_SESSION_ID}";
    public string CancelUrl { get; set; } = "https://app.ratispar.example/billing/cancelled";
    [Range(0, 3600)] public int WebhookToleranceSeconds { get; set; } = 300;
}

public sealed class AppleAppStoreOptions
{
    public bool Enabled { get; set; }
    public string? BundleId { get; set; }
    public string? IssuerId { get; set; }
    public string? KeyId { get; set; }
    /// <summary>App Store Connect API key (.p8) contents or a file path.</summary>
    public string? PrivateKey { get; set; }
    public string? PrivateKeyPath { get; set; }
    /// <summary>Production or Sandbox.</summary>
    public string Environment { get; set; } = "Production";
    /// <summary>Apple Root CA - G3 certificate (.cer) used to verify signed notifications. Required for App Store Server Notifications.</summary>
    public string? RootCertificatePath { get; set; }
}

public sealed class GooglePlayOptions
{
    public bool Enabled { get; set; }
    public string? PackageName { get; set; }
    public string? ServiceAccountJsonPath { get; set; }
    public string? ServiceAccountJson { get; set; }
    /// <summary>Audience configured on the Pub/Sub push subscription for Real-time Developer Notifications.</summary>
    public string? PubSubAudience { get; set; }
    /// <summary>Service account email that signs Pub/Sub push requests.</summary>
    public string? PubSubServiceAccountEmail { get; set; }
}

public sealed class DataRetentionOptions
{
    public const string Section = "DataRetention";
    [Range(1, 3650)] public int LoginHistoryDays { get; set; } = 180;
    [Range(30, 3650)] public int AuditLogDays { get; set; } = 730;
    [Range(1, 3650)] public int NotificationDays { get; set; } = 180;
    [Range(1, 3650)] public int ClosedConversationMessageDays { get; set; } = 180;
    [Range(1, 365)] public int RevokedSessionDays { get; set; } = 30;
    [Range(1, 365)] public int ProcessedOutboxDays { get; set; } = 7;
    [Range(1, 3650)] public int WebhookEventDays { get; set; } = 90;
    [Range(1, 365)] public int DailyUsageDays { get; set; } = 35;
    [Range(1, 365)] public int ProfileViewDays { get; set; } = 90;
    /// <summary>Payment records are kept (tax/accounting law) and never deleted automatically.</summary>
    [Range(1, 30)] public int PaymentRecordYears { get; set; } = 10;
}
