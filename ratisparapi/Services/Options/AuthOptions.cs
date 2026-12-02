using System.ComponentModel.DataAnnotations;

namespace ratisparapi.Application.Options;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    [Required] public string Issuer { get; set; } = string.Empty;
    [Required] public string Audience { get; set; } = string.Empty;
    /// <summary>HMAC-SHA256 key, at least 32 bytes. Supply via environment variable Jwt__SigningKey; never commit it.</summary>
    [Required, MinLength(32)] public string SigningKey { get; set; } = string.Empty;
    [Range(1, 1440)] public int AccessTokenMinutes { get; set; } = 15;
    [Range(1, 365)] public int RefreshTokenDays { get; set; } = 30;
    [Range(1, 730)] public int SessionAbsoluteDays { get; set; } = 90;
    [Range(0, 300)] public int ClockSkewSeconds { get; set; } = 30;
    /// <summary>Window in which reuse of a just-rotated refresh token (e.g. parallel requests) is rejected without revoking the session.</summary>
    [Range(0, 120)] public int RefreshReuseGraceSeconds { get; set; } = 10;
}

public sealed class AuthOptions
{
    public const string Section = "Authentication";
    /// <summary>Platform minimum age. Values below 18 are rejected at startup.</summary>
    [Range(18, 99)] public int MinimumAge { get; set; } = 18;
    public bool RequireConfirmedEmail { get; set; } = true;
    /// <summary>Moderator/Admin/SuperAdmin endpoints require a session authenticated with TOTP.</summary>
    public bool RequireStaffMfa { get; set; } = true;
    [Range(3, 20)] public int LockoutMaxFailedAttempts { get; set; } = 5;
    [Range(1, 1440)] public int LockoutMinutes { get; set; } = 15;
    [Range(8, 128)] public int PasswordMinLength { get; set; } = 8;
    [Required] public string CurrentTermsVersion { get; set; } = "1.0";
    [Required] public string CurrentPrivacyVersion { get; set; } = "1.0";
    public string AuthenticatorIssuer { get; set; } = "Ratispar";
    public ExternalProviderOptions Google { get; set; } = new();
    public ExternalProviderOptions Apple { get; set; } = new();
    public FrontendLinkOptions Links { get; set; } = new();
}

public sealed class ExternalProviderOptions
{
    public bool Enabled { get; set; }
    /// <summary>Accepted audiences (Google OAuth client IDs; Apple bundle/service IDs).</summary>
    public string[] ClientIds { get; set; } = [];
}

public sealed class FrontendLinkOptions
{
    /// <summary>Use {userId} and {token} placeholders.</summary>
    public string EmailConfirmationUrl { get; set; } = "https://app.example.com/verify-email?userId={userId}&token={token}";
    /// <summary>Use {email} and {token} placeholders.</summary>
    public string PasswordResetUrl { get; set; } = "https://app.example.com/reset-password?email={email}&token={token}";
}

public sealed class EmailOptions
{
    public const string Section = "Email";
    public bool Enabled { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@example.com";
    public string FromName { get; set; } = "Ratispar";
    /// <summary>Development only: write emails as .eml files to this folder when SMTP is disabled.</summary>
    public string? DevelopmentPickupDirectory { get; set; }
}
