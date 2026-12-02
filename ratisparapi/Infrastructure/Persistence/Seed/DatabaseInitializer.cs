using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Seed;

public static class DatabaseInitializer
{
    /// <summary>Applies migrations (when requested), post-migration SQL and idempotent reference data.</summary>
    public static async Task InitializeAsync(IServiceProvider services, bool applyMigrations, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");
        var dbOptions = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        if (db.IsSqlite)
        {
            // Development/test provider: migrations are SQL Server only, so the schema is created from the model.
            // Delete the .db file after model changes (EnsureCreated does not alter an existing schema).
            if (await db.Database.EnsureCreatedAsync(ct))
                logger.LogWarning("Created SQLite database schema from the model (development/test only)");
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct); // readers do not block the writer
            if (dbOptions.SeedReferenceData)
            {
                await SeedRolesAsync(sp.GetRequiredService<RoleManager<Roles>>());
                await ReferenceDataSeeder.SeedAsync(db, ct);
            }
            await BootstrapSuperAdminAsync(sp, logger);
            return;
        }

        if (applyMigrations)
        {
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            if (pending.Count > 0)
            {
                logger.LogInformation("Applying {Count} migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
                await db.Database.MigrateAsync(ct);
            }
        }

        if (!await db.Database.CanConnectAsync(ct) || (await db.Database.GetAppliedMigrationsAsync(ct)).Any() is false)
        {
            logger.LogWarning("Database is not migrated yet; skipping post-migration SQL and seed data");
            return;
        }

        await ApplyPostMigrationSqlAsync(db, ct);
        if (dbOptions.SeedReferenceData)
        {
            await SeedRolesAsync(sp.GetRequiredService<RoleManager<Roles>>());
            await ReferenceDataSeeder.SeedAsync(db, ct);
        }
        await BootstrapSuperAdminAsync(sp, logger);
    }

    private static async Task ApplyPostMigrationSqlAsync(AppDbContext db, CancellationToken ct)
    {
        var asm = typeof(DatabaseInitializer).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith("PostMigration.sql", StringComparison.Ordinal));
        await using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync(ct);
        foreach (var batch in sql.Split("\nGO", StringSplitOptions.RemoveEmptyEntries))
            if (!string.IsNullOrWhiteSpace(batch))
                await db.Database.ExecuteSqlRawAsync(batch, ct);
    }

    private static async Task SeedRolesAsync(RoleManager<Roles> roleManager)
    {
        var descriptions = new Dictionary<string, string>
        {
            [RoleNames.User] = "Regular member",
            [RoleNames.Moderator] = "Reviews reports, media and verifications",
            [RoleNames.Admin] = "Manages users, content, plans and settings",
            [RoleNames.SuperAdmin] = "Full administrative access including staff management"
        };
        foreach (var role in RoleNames.All)
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new Roles(role) { Description = descriptions[role] });
    }

    private static async Task BootstrapSuperAdminAsync(IServiceProvider sp, ILogger logger)
    {
        var o = sp.GetRequiredService<IOptions<BootstrapOptions>>().Value;
        if (string.IsNullOrWhiteSpace(o.SuperAdminEmail) || string.IsNullOrWhiteSpace(o.SuperAdminPassword)) return;

        var userManager = sp.GetRequiredService<UserManager<Users>>();
        if ((await userManager.GetUsersInRoleAsync(RoleNames.SuperAdmin)).Count > 0) return;

        var now = DateTime.UtcNow;
        var user = new Users
        {
            Email = o.SuperAdminEmail, UserName = o.SuperAdminUserName, EmailConfirmed = true, FirstName = "Admin", DisplayName = "Admin",
            DateOfBirth = new DateOnly(1990, 1, 1), AccountStatus = AccountStatus.Active, ProfileVisibility = ProfileVisibility.Hidden,
            CreatedAt = now, UpdatedAt = now, LastActiveAt = now, LockoutEnabled = true
        };
        var result = await userManager.CreateAsync(user, o.SuperAdminPassword);
        if (!result.Succeeded)
        {
            logger.LogError("SuperAdmin bootstrap failed: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }
        await userManager.AddToRolesAsync(user, [RoleNames.User, RoleNames.SuperAdmin]);
        logger.LogWarning("Bootstrapped SuperAdmin account {Email}. Enrol MFA immediately and remove Bootstrap__SuperAdminPassword from the environment.", o.SuperAdminEmail);
    }
}
