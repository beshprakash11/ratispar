using System.ComponentModel.DataAnnotations;

namespace ratisparapi.Application.Options;

public sealed class FirebaseOptions
{
    public const string Section = "Firebase";
    public bool Enabled { get; set; }
    public string? ProjectId { get; set; }
    /// <summary>Path to the service-account JSON file (keep it outside the web root and out of source control)…</summary>
    public string? ServiceAccountJsonPath { get; set; }
    /// <summary>…or the JSON itself, e.g. from the environment variable Firebase__ServiceAccountJson.</summary>
    public string? ServiceAccountJson { get; set; }
}

public sealed class SmsOptions
{
    public const string Section = "Sms";
    /// <summary>"Twilio" or empty (phone verification disabled).</summary>
    public string? Provider { get; set; }
    public string? AccountSid { get; set; }
    public string? AuthToken { get; set; }
    public string? FromNumber { get; set; }
}

public sealed class WebRtcOptions
{
    public const string Section = "WebRTC";
    public bool Enabled { get; set; } = true;
    [Range(15, 120)] public int RingTimeoutSeconds { get; set; } = 45;
    [Range(1, 600)] public int MaxCallDurationMinutes { get; set; } = 180;
    [Range(256, 65536)] public int MaxSignalPayloadBytes { get; set; } = 16384;
    public string[] StunUrls { get; set; } = ["stun:stun.l.google.com:19302"];
    /// <summary>TURN server URLs (e.g. coturn: "turn:turn.example.com:3478", "turns:turn.example.com:5349"). Needed for users behind strict NATs.</summary>
    public string[] TurnUrls { get; set; } = [];
    /// <summary>coturn "use-auth-secret" shared secret: short-lived credentials are derived per user (TURN REST API). Never sent to clients.</summary>
    public string? TurnSharedSecret { get; set; }
    [Range(60, 86400)] public int TurnCredentialTtlSeconds { get; set; } = 3600;
}

public sealed class VerificationOptions
{
    public const string Section = "Verification";
    [Range(1, 3650)] public int IdentityVerificationValidDays { get; set; } = 730;
    /// <summary>Days after a decision before verification evidence files are deleted.</summary>
    [Range(0, 365)] public int EvidenceRetentionDaysAfterDecision { get; set; } = 30;
    [Range(1, 50)] public int UnderageReportsBeforeAutoRestriction { get; set; } = 3;
}
