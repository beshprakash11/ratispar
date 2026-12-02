using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Data.Sqlite;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider clock)
    : IdentityDbContext<Users, Roles, Guid>(options), IAppDbContext
{
    public DbSet<UserSessions> UserSessions => Set<UserSessions>();
    public DbSet<RefreshTokens> RefreshTokens => Set<RefreshTokens>();
    public DbSet<UserDevices> UserDevices => Set<UserDevices>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<UserVerifications> UserVerifications => Set<UserVerifications>();
    public DbSet<UserConsents> UserConsents => Set<UserConsents>();
    public DbSet<UserLoginHistory> UserLoginHistory => Set<UserLoginHistory>();
    public DbSet<AccountDeletionRequests> AccountDeletionRequests => Set<AccountDeletionRequests>();
    public DbSet<DataExportRequests> DataExportRequests => Set<DataExportRequests>();

    public DbSet<UserPreferences> UserPreferences => Set<UserPreferences>();
    public DbSet<PreferredGenders> PreferredGenders => Set<PreferredGenders>();
    public DbSet<UserLocations> UserLocations => Set<UserLocations>();
    public DbSet<Interests> Interests => Set<Interests>();
    public DbSet<UsersInterests> UsersInterests => Set<UsersInterests>();
    public DbSet<Languages> Languages => Set<Languages>();
    public DbSet<UserLanguages> UserLanguages => Set<UserLanguages>();
    public DbSet<ProfilePrompts> ProfilePrompts => Set<ProfilePrompts>();
    public DbSet<UserPromptAnswers> UserPromptAnswers => Set<UserPromptAnswers>();
    public DbSet<ProfileMedia> ProfileMedia => Set<ProfileMedia>();
    public DbSet<ProfileViews> ProfileViews => Set<ProfileViews>();
    public DbSet<Favorites> Favorites => Set<Favorites>();

    public DbSet<Likes> Likes => Set<Likes>();
    public DbSet<Matches> Matches => Set<Matches>();
    public DbSet<Blocks> Blocks => Set<Blocks>();
    public DbSet<UserBoosts> UserBoosts => Set<UserBoosts>();
    public DbSet<MatchFeedback> MatchFeedback => Set<MatchFeedback>();
    public DbSet<UserDailyUsage> UserDailyUsage => Set<UserDailyUsage>();
    public DbSet<UserEntitlements> UserEntitlements => Set<UserEntitlements>();

    public DbSet<Conversations> Conversations => Set<Conversations>();
    public DbSet<ConversationParticipants> ConversationParticipants => Set<ConversationParticipants>();
    public DbSet<Messages> Messages => Set<Messages>();
    public DbSet<MessageAttachments> MessageAttachments => Set<MessageAttachments>();
    public DbSet<MessageReceipts> MessageReceipts => Set<MessageReceipts>();
    public DbSet<MessageReactions> MessageReactions => Set<MessageReactions>();
    public DbSet<MessageUserStates> MessageUserStates => Set<MessageUserStates>();
    public DbSet<CallSessions> CallSessions => Set<CallSessions>();

    public DbSet<MediaFiles> MediaFiles => Set<MediaFiles>();
    public DbSet<MediaUploadSessions> MediaUploadSessions => Set<MediaUploadSessions>();
    public DbSet<MediaVariants> MediaVariants => Set<MediaVariants>();
    public DbSet<MediaModerationResults> MediaModerationResults => Set<MediaModerationResults>();

    public DbSet<Notifications> Notifications => Set<Notifications>();
    public DbSet<NotificationPreferences> NotificationPreferences => Set<NotificationPreferences>();
    public DbSet<NotificationDeliveries> NotificationDeliveries => Set<NotificationDeliveries>();

    public DbSet<Reports> Reports => Set<Reports>();
    public DbSet<ReportEvidence> ReportEvidence => Set<ReportEvidence>();
    public DbSet<ModerationActions> ModerationActions => Set<ModerationActions>();
    public DbSet<ModerationAppeals> ModerationAppeals => Set<ModerationAppeals>();
    public DbSet<UserBans> UserBans => Set<UserBans>();
    public DbSet<AuditLogs> AuditLogs => Set<AuditLogs>();

    public DbSet<SubscriptionPlans> SubscriptionPlans => Set<SubscriptionPlans>();
    public DbSet<PlanFeatures> PlanFeatures => Set<PlanFeatures>();
    public DbSet<UserSubscriptions> UserSubscriptions => Set<UserSubscriptions>();
    public DbSet<Payments> Payments => Set<Payments>();
    public DbSet<PaymentWebhookEvents> PaymentWebhookEvents => Set<PaymentWebhookEvents>();

    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();
    public DbSet<FeatureFlags> FeatureFlags => Set<FeatureFlags>();
    public DbSet<OutboxMessages> OutboxMessages => Set<OutboxMessages>();
    public DbSet<IdempotencyRecords> IdempotencyRecords => Set<IdempotencyRecords>();

    private bool? _isSqlite;
    public bool IsSqlite => _isSqlite ??= Database.IsSqlite();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Every DateTime is persisted and materialised as UTC.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>().HavePrecision(3);
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>().HavePrecision(3);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Identity tables keep the conventional AspNet* names; just tighten them.
        builder.Entity<Users>().ToTable("Users");
        builder.Entity<Roles>().ToTable("Roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        if (IsSqlite)
        {
            // SQLite (development/tests): no geography type. Distances use the plain coordinate columns and the
            // geo_distance_m / hours_between functions registered by SqliteFunctions.
            builder.Entity<UserLocations>().Ignore(x => x.Point).Ignore(x => x.PublicPoint);
            builder.HasDbFunction(typeof(AppDbFunctions).GetMethod(nameof(AppDbFunctions.GeoDistanceMeters))!).HasName(AppDbFunctions.GeoDistanceMetersName);
            builder.HasDbFunction(typeof(AppDbFunctions).GetMethod(nameof(AppDbFunctions.HoursBetween))!).HasName(AppDbFunctions.HoursBetweenName);
        }

        foreach (var entity in builder.Model.GetEntityTypes())
        {
            var rowVersion = entity.FindProperty("RowVersion");
            if (rowVersion is not null && rowVersion.ClrType == typeof(byte[]))
            {
                rowVersion.IsConcurrencyToken = true;
                if (IsSqlite)
                {
                    // SQLite has no rowversion type: the token is generated by the application in SaveChanges.
                    rowVersion.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
                }
                else
                {
                    rowVersion.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAddOrUpdate;
                    rowVersion.SetColumnType("rowversion");
                }
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareForSave();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PrepareForSave();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void PrepareForSave()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var entry in ChangeTracker.Entries<IHasTimestamps>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }

        if (!IsSqlite) return;
        // Emulate rowversion on SQLite: a fresh random token on every insert/update. EF compares the original value
        // in the UPDATE's WHERE clause, so concurrent updates still fail with DbUpdateConcurrencyException.
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var token = entry.Metadata.FindProperty("RowVersion");
            if (token is null || token.ClrType != typeof(byte[])) continue;
            entry.Property(token.Name).CurrentValue = Guid.NewGuid().ToByteArray();
        }
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is not null)
            return await operation(cancellationToken); // already inside a unit of work

        var strategy = Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            ChangeTracker.Clear();
            await using var tx = await Database.BeginTransactionAsync(isolationLevel, ct);
            var result = await operation(ct);
            await tx.CommitAsync(ct);
            return result;
        }, cancellationToken);
    }

    public async Task AcquireTransactionLockAsync(string resource, CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("Application locks must be taken inside a transaction.");
        // SQLite transactions start with BEGIN IMMEDIATE (Microsoft.Data.Sqlite default), so the transaction already
        // holds the single database write lock and concurrent writers are serialised.
        if (IsSqlite) return;
        var result = new Microsoft.Data.SqlClient.SqlParameter("@result", System.Data.SqlDbType.Int) { Direction = System.Data.ParameterDirection.Output };
        await Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000",
            [result, new Microsoft.Data.SqlClient.SqlParameter("@resource", resource)], cancellationToken);
        if (result.Value is int code && code < 0)
            throw new TimeoutException($"Could not acquire application lock '{resource}' (code {code}).");
    }

    public bool IsUniqueViolation(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
                return true;
            // SQLITE_CONSTRAINT_UNIQUE (2067) / SQLITE_CONSTRAINT_PRIMARYKEY (1555)
            if (e is SqliteException lite && lite.SqliteErrorCode == 19 && lite.SqliteExtendedErrorCode is 2067 or 1555)
                return true;
        }
        return false;
    }

    public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v : v.Value.ToUniversalTime()) : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
