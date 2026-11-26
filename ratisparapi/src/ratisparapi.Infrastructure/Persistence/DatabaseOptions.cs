namespace ratisparapi.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string Section = "Database";
    /// <summary>Applies pending migrations at startup. Keep false in production; run migrations as a deliberate deployment step.</summary>
    public bool ApplyMigrationsOnStartup { get; set; }
    public bool SeedReferenceData { get; set; } = true;
    public bool EnableRetryOnFailure { get; set; } = true;
    public int CommandTimeoutSeconds { get; set; } = 30;
}

public sealed class BootstrapOptions
{
    public const string Section = "Bootstrap";
    /// <summary>When set (via environment variables) and no SuperAdmin exists, this account is created once at startup.</summary>
    public string? SuperAdminEmail { get; set; }
    public string? SuperAdminPassword { get; set; }
    public string SuperAdminUserName { get; set; } = "superadmin";
}
