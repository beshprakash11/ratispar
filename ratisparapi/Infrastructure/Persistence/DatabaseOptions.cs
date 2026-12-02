namespace ratisparapi.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string Section = "Database";
    /// <summary>
    /// "SqlServer" (default, production) or "Sqlite" (local development and automated tests only: no migrations,
    /// the schema is created with EnsureCreated, Hangfire must be disabled).
    /// </summary>
    public string Provider { get; set; } = DatabaseProviders.SqlServer;
    public bool IsSqlite => string.Equals(Provider, DatabaseProviders.Sqlite, StringComparison.OrdinalIgnoreCase);
    /// <summary>Applies pending migrations at startup. Keep false in production; run migrations as a deliberate deployment step.</summary>
    public bool ApplyMigrationsOnStartup { get; set; }
    public bool SeedReferenceData { get; set; } = true;
    public bool EnableRetryOnFailure { get; set; } = true;
    public int CommandTimeoutSeconds { get; set; } = 30;
}

public static class DatabaseProviders
{
    public const string SqlServer = "SqlServer";
    public const string Sqlite = "Sqlite";
}

public sealed class BootstrapOptions
{
    public const string Section = "Bootstrap";
    /// <summary>When set (via environment variables) and no SuperAdmin exists, this account is created once at startup.</summary>
    public string? SuperAdminEmail { get; set; }
    public string? SuperAdminPassword { get; set; }
    public string SuperAdminUserName { get; set; } = "superadmin";
}
