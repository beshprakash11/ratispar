using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;
using ratisparapi.Core.Models.Domain;
using ratisparapi.Infrastructure.Auditing;
using ratisparapi.Infrastructure.Email;
using Hangfire;
using Hangfire.SqlServer;
using ratisparapi.Infrastructure.Billing;
using ratisparapi.Infrastructure.Identity;
using ratisparapi.Infrastructure.Jobs;
using ratisparapi.Infrastructure.MediaProcessing;
using ratisparapi.Infrastructure.Messaging;
using ratisparapi.Infrastructure.Persistence;
using ratisparapi.Infrastructure.Push;
using ratisparapi.Infrastructure.Realtime;
using ratisparapi.Infrastructure.Sms;
using ratisparapi.Infrastructure.Storage;
using StackExchange.Redis;

namespace ratisparapi.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment env)
    {
        services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.Section));
        services.AddOptions<BootstrapOptions>().Bind(configuration.GetSection(BootstrapOptions.Section));
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.Section));

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured. Set it via the ConnectionStrings__DefaultConnection environment variable.");
        var dbOptions = configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();

        if (dbOptions.IsSqlite && env.IsProduction())
            throw new InvalidOperationException("Database:Provider=Sqlite is for development and tests only. Use SqlServer in production.");
        var hangfireEnabled = configuration.GetValue("BackgroundJobs:Hangfire:Enabled", true);
        if (dbOptions.IsSqlite && hangfireEnabled)
            throw new InvalidOperationException("Database:Provider=Sqlite cannot be combined with Hangfire (it needs SQL Server). Set BackgroundJobs:Hangfire:Enabled=false.");
        if (!dbOptions.IsSqlite && !string.Equals(dbOptions.Provider, DatabaseProviders.SqlServer, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Unknown Database:Provider '{dbOptions.Provider}'. Use '{DatabaseProviders.SqlServer}' or '{DatabaseProviders.Sqlite}'.");

        services.AddDbContext<AppDbContext>(o =>
        {
            if (dbOptions.IsSqlite)
            {
                // Development and automated tests only. Schema comes from EnsureCreated (migrations are SQL Server only).
                o.UseSqlite(connectionString, sql => sql.CommandTimeout(dbOptions.CommandTimeoutSeconds));
                o.AddInterceptors(new SqliteFunctions());
            }
            else
            {
                o.UseSqlServer(connectionString, sql =>
                {
                    sql.UseNetTopologySuite();
                    sql.CommandTimeout(dbOptions.CommandTimeoutSeconds);
                    sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                    if (dbOptions.EnableRetryOnFailure) sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
                });
            }
            if (env.IsDevelopment()) o.EnableDetailedErrors();
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        var auth = configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
        services.AddIdentityCore<Users>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._";
                o.Password.RequiredLength = auth.PasswordMinLength;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = true;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = auth.LockoutMaxFailedAttempts;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(auth.LockoutMinutes);
                o.SignIn.RequireConfirmedEmail = false; // enforced by AuthService so the API can return a precise error code
            })
            .AddRoles<Roles>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(24));

        services.AddMemoryCache();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<ISessionValidator, SessionValidator>();
        services.AddSingleton<IExternalIdentityValidator, ExternalIdentityValidator>();
        services.AddScoped<IAuditLogger, AuditLogger>();

        services.AddSingleton<IEmailSender>(sp =>
        {
            var email = sp.GetRequiredService<IOptions<EmailOptions>>().Value;
            if (email.Enabled) return ActivatorUtilities.CreateInstance<SmtpEmailSender>(sp);
            if (env.IsDevelopment() && !string.IsNullOrWhiteSpace(email.DevelopmentPickupDirectory))
                return ActivatorUtilities.CreateInstance<PickupDirectoryEmailSender>(sp);
            return new UnconfiguredEmailSender();
        });

        // Real-time presence: Redis when configured (multi-server), otherwise in-process.
        services.AddOptions<RedisOptions>().Bind(configuration.GetSection(RedisOptions.Section));
        var redis = configuration.GetSection(RedisOptions.Section).Get<RedisOptions>() ?? new RedisOptions();
        if (redis.Enabled)
        {
            if (string.IsNullOrWhiteSpace(redis.ConnectionString))
                throw new InvalidOperationException("Redis:Enabled is true but Redis:ConnectionString is empty.");
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis.ConnectionString));
            services.AddSingleton<IPresenceTracker, RedisPresenceTracker>();
            services.AddHostedService<PresenceHeartbeatService>();
        }
        else
        {
            services.AddSingleton<IPresenceTracker, InMemoryPresenceTracker>();
        }

        // External providers: each reports "not configured" instead of pretending to succeed when credentials are missing.
        static HttpClient ProviderClient() => new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(30) };
        services.AddSingleton<IPushNotificationSender>(sp => configuration.GetValue("Firebase:Enabled", false)
            ? ActivatorUtilities.CreateInstance<FcmPushSender>(sp, ProviderClient())
            : new UnconfiguredPushSender());
        services.AddSingleton<ISmsSender>(sp => ActivatorUtilities.CreateInstance<TwilioSmsSender>(sp, ProviderClient()));
        services.AddHostedService<CallMaintenanceService>();

        // Payments (each provider reports not-configured until its credentials are supplied).
        services.AddSingleton<IStripeClient>(sp => ActivatorUtilities.CreateInstance<StripeClient>(sp, ProviderClient()));
        services.AddSingleton<IAppStoreClient>(sp => ActivatorUtilities.CreateInstance<AppStoreClient>(sp, ProviderClient()));
        services.AddSingleton<IGooglePlayClient>(sp => ActivatorUtilities.CreateInstance<GooglePlayClient>(sp, ProviderClient()));

        // Background jobs: Hangfire with SQL Server storage (persistent, retried, safe across restarts and app-pool recycles).
        services.AddOptions<HangfireOptions>().Bind(configuration.GetSection(HangfireOptions.Section));
        var hangfire = configuration.GetSection(HangfireOptions.Section).Get<HangfireOptions>() ?? new HangfireOptions();
        services.AddScoped<RecurringJobs>();
        if (hangfire.Enabled)
        {
            services.AddHangfire(cfg => cfg
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UseSqlServerStorage(() => new Microsoft.Data.SqlClient.SqlConnection(connectionString), new SqlServerStorageOptions
                {
                    PrepareSchemaIfNecessary = true,
                    SchemaName = "HangFire",
                    QueuePollInterval = TimeSpan.FromSeconds(5)
                }));
            services.AddHangfireServer(o => o.WorkerCount = Math.Max(1, hangfire.WorkerCount));
            services.AddScoped<IJobScheduler, HangfireJobScheduler>();
        }
        else
        {
            services.AddSingleton<IJobScheduler, InProcessJobScheduler>();
            services.AddHostedService<MediaMaintenanceService>(); // keep media housekeeping running without Hangfire
        }

        // Media storage and processing
        services.AddSingleton<StoragePaths>();
        services.AddSingleton<IUploadTempStore, LocalUploadTempStore>();
        var storageProvider = configuration.GetValue<string>("FileStorage:Provider") ?? "Local";
        switch (storageProvider.ToLowerInvariant())
        {
            case "local": services.AddSingleton<IStorageService, LocalFileStorageService>(); break;
            case "s3": services.AddSingleton<IStorageService, S3StorageService>(); break;
            case "azureblob": services.AddSingleton<IStorageService, AzureBlobStorageService>(); break;
            default: throw new InvalidOperationException($"Unknown FileStorage:Provider '{storageProvider}'. Use Local, S3 or AzureBlob.");
        }
        services.AddSingleton<IMalwareScanner, ClamAvScanner>();
        services.AddSingleton<FfmpegRunner>();
        services.AddScoped<MediaProcessor>();
        services.AddScoped<MediaCleanupService>();
        services.AddSingleton<MediaProcessingWorker>();
        services.AddSingleton<IMediaProcessingSignal>(sp => sp.GetRequiredService<MediaProcessingWorker>());
        services.AddHostedService(sp => sp.GetRequiredService<MediaProcessingWorker>());

        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.Section));
        services.AddHostedService<OutboxProcessor>();

        return services;
    }
}
