using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using ratisparapi.Application;
using Microsoft.AspNetCore.SignalR;
using ratisparapi.Application.Abstractions;
using ratisparapi.Hubs;
using ratisparapi.Infrastructure.Realtime;
using ratisparapi.Infrastructure.Jobs;
using Hangfire;
using ratisparapi.Infrastructure;
using ratisparapi.Infrastructure.Persistence;
using ratisparapi.Infrastructure.Persistence.Seed;
using ratisparapi.Web;
using Serilog;

namespace ratisparapi
{
    public class Program
    {
        public static async Task<int> Main(string[] args)
        {
            Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();
            try
            {
                var app = BuildApp(args);

                // `dotnet ratisparapi.dll --migrate` applies migrations + seed data and exits (deployment step).
                var migrateOnly = args.Contains("--migrate");
                var dbOptions = app.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
                await DatabaseInitializer.InitializeAsync(app.Services, applyMigrations: migrateOnly || dbOptions.ApplyMigrationsOnStartup);
                if (migrateOnly)
                {
                    Log.Information("Database migration completed");
                    return 0;
                }

                var hangfire = app.Configuration.GetSection(HangfireOptions.Section).Get<HangfireOptions>() ?? new HangfireOptions();
                if (hangfire.Enabled) RecurringJobs.Register(app.Services.GetRequiredService<IRecurringJobManager>());

                await app.RunAsync();
                return 0;
            }
            catch (Exception ex) when (ex is not HostAbortedException)
            {
                Log.Fatal(ex, "Application terminated unexpectedly");
                return 1;
            }
            finally
            {
                await Log.CloseAndFlushAsync();
            }
        }

        public static WebApplication BuildApp(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Host.UseSerilog((ctx, services, cfg) => cfg
                .ReadFrom.Configuration(ctx.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext());

            var maxBody = builder.Configuration.GetValue<long?>("Limits:MaxRequestBodyBytes") ?? 2 * 1024 * 1024;
            builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = maxBody);
            builder.Services.Configure<IISServerOptions>(o => o.MaxRequestBodySize = maxBody);

            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
            builder.Services.AddApplication(builder.Configuration);
            builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
            builder.Services.AddApiControllers();
            builder.Services.AddApiAuthentication(builder.Configuration);
            builder.Services.AddApiRateLimiting(builder.Configuration);

            var cors = builder.Configuration.GetSection(CorsSettings.Section).Get<CorsSettings>() ?? new CorsSettings();
            builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
            {
                if (cors.AllowedOrigins.Length > 0)
                    p.WithOrigins(cors.AllowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
                     .WithExposedHeaders(CorrelationIdMiddleware.Header, "Retry-After");
            }));

            // SignalR: JSON protocol with string enums; Redis backplane when configured for multi-server deployments.
            builder.Services.AddSingleton<IUserIdProvider, SubClaimUserIdProvider>();
            builder.Services.AddSingleton<IRealtimeNotifier, SignalRRealtimeNotifier>();
            var signalR = builder.Services.AddSignalR(o =>
                {
                    o.EnableDetailedErrors = builder.Environment.IsDevelopment();
                    o.MaximumReceiveMessageSize = 64 * 1024;
                    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
                    o.ClientTimeoutInterval = TimeSpan.FromSeconds(40);
                    o.AddFilter<ChatHubFilter>();
                })
                .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
            var redis = builder.Configuration.GetSection(RedisOptions.Section).Get<RedisOptions>() ?? new RedisOptions();
            if (redis.Enabled && !string.IsNullOrWhiteSpace(redis.ConnectionString))
                signalR.AddStackExchangeRedis(redis.ConnectionString, o =>
                    o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal(redis.InstanceName + "signalr"));

            builder.Services.AddHealthChecks()
                .AddCheck<DatabaseHealthCheck>("database", tags: [HealthEndpoints.ReadyTag])
                .AddCheck<ratisparapi.Infrastructure.MediaProcessing.StorageHealthCheck>("storage", tags: [HealthEndpoints.ReadyTag])
                .AddCheck<ratisparapi.Infrastructure.MediaProcessing.FfmpegHealthCheck>("ffmpeg", tags: [HealthEndpoints.ReadyTag]);

            builder.Services.AddOpenApi("v1", o => o.AddDocumentTransformer<BearerSecuritySchemeTransformer>());
            builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = true; });

            var app = builder.Build();

            app.UseExceptionHandler();
            app.UseStatusCodePages();
            app.UseMiddleware<CorrelationIdMiddleware>();
            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseDefaultFiles();
            app.UseStaticFiles();
            app.UseSerilogRequestLogging(o =>
            {
                o.GetLevel = (ctx, _, ex) => ex is not null || ctx.Response.StatusCode >= 500
                    ? Serilog.Events.LogEventLevel.Error
                    : ctx.Request.Path.StartsWithSegments("/api/v1/health") ? Serilog.Events.LogEventLevel.Verbose : Serilog.Events.LogEventLevel.Information;
                o.EnrichDiagnosticContext = (diag, http) =>
                {
                    var userId = http.User.FindFirst(ClaimTypesEx.UserId)?.Value;
                    if (userId is not null) diag.Set("UserId", userId);
                };
            });

            if (!app.Environment.IsDevelopment()) app.UseHsts();
            app.UseHttpsRedirection();

            var swaggerEnabled = app.Environment.IsDevelopment() || app.Configuration.GetValue("Swagger:Enabled", false);
            if (swaggerEnabled)
            {
                app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
                app.UseSwaggerUI(o =>
                {
                    o.SwaggerEndpoint("/openapi/v1.json", "Ratispar API v1");
                    o.RoutePrefix = "swagger";
                });
            }

            app.UseCors();
            app.UseAuthentication();
            app.UseRateLimiter();
            app.UseAuthorization();
            app.UseMiddleware<ActivityTrackingMiddleware>();

            app.MapControllers();
            // The Flutter SPA entry point must be public so unauthenticated
            // visitors can reach the welcome/sign-in screen. API endpoints
            // remain protected by the global fallback authorization policy.
            app.MapFallbackToFile("index.html").AllowAnonymous();
            var hangfireOptions = app.Configuration.GetSection(HangfireOptions.Section).Get<HangfireOptions>() ?? new HangfireOptions();
            if (hangfireOptions.Enabled && hangfireOptions.DashboardEnabled)
                app.MapHangfireDashboard("/admin/hangfire", new DashboardOptions
                {
                    // Reachable only from the server itself (e.g. over RDP); never exposed publicly.
                    Authorization = [new Hangfire.Dashboard.LocalRequestsOnlyAuthorizationFilter()],
                    DisplayStorageConnectionString = false
                }).AllowAnonymous();

            // CloseOnAuthenticationExpiration disconnects sockets when the access token expires; clients reconnect with a fresh token.
            app.MapHub<ChatHub>(ChatHub.Route, o => o.CloseOnAuthenticationExpiration = true);

            app.MapHealthChecks("/api/v1/health/live", new HealthCheckOptions
            {
                Predicate = _ => false,
                ResponseWriter = HealthEndpoints.WriteMinimalResponse
            }).AllowAnonymous().DisableRateLimiting();
            app.MapHealthChecks("/api/v1/health/ready", new HealthCheckOptions
            {
                Predicate = c => c.Tags.Contains(HealthEndpoints.ReadyTag),
                ResponseWriter = HealthEndpoints.WriteMinimalResponse
            }).AllowAnonymous().DisableRateLimiting();

            return app;
        }
    }
}
