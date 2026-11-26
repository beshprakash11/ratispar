using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Models.Domain;
using ratisparapi.Infrastructure.Persistence;
using ratisparapi.Infrastructure.Persistence.Seed;

namespace ratisparapi.Tests.Integration;

/// <summary>
/// Integration tests need a real SQL Server (same provider as production; no Docker/Testcontainers).
/// Set RATISPAR_TEST_SQL to a connection string for a SQL Server where the test user may create databases, e.g.
/// "Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True". A throwaway database is created and dropped per run.
/// Never point this at production. Without the variable these tests are skipped.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ApiFactory.BaseConnectionString))
            Skip = "Set RATISPAR_TEST_SQL to run SQL Server integration tests.";
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly string? BaseConnectionString = Environment.GetEnvironmentVariable("RATISPAR_TEST_SQL");
    private readonly string _database = $"ratispar_test_{Guid.NewGuid():N}";
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "ratispar-test-storage-" + Guid.NewGuid().ToString("N"));

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private string ConnectionString
    {
        get
        {
            var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(BaseConnectionString) { InitialCatalog = _database };
            return b.ConnectionString;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Jwt:SigningKey"] = "integration-test-signing-key-0123456789-abcdefghijklmnop",
            ["Authentication:RequireConfirmedEmail"] = "false",
            ["Authentication:RequireStaffMfa"] = "false",
            ["Database:ApplyMigrationsOnStartup"] = "false",
            ["Database:EnableRetryOnFailure"] = "false",
            ["BackgroundJobs:Hangfire:Enabled"] = "false",
            ["RateLimiting:Enabled"] = "false",
            ["FileStorage:RootPath"] = _storage,
            ["FileStorage:MinFreeDiskBytes"] = "0",
            ["Moderation:ProfileMediaRequiresReview"] = "false",
            ["DatingPreferences:LocationUpdateMinIntervalSeconds"] = "0",
            ["FFmpeg:FfmpegPath"] = "ffmpeg",
            ["FFmpeg:FfprobePath"] = "ffprobe",
            ["PaymentProviders:Stripe:Enabled"] = "true",
            ["PaymentProviders:Stripe:SecretKey"] = "sk_test_unused",
            ["PaymentProviders:Stripe:WebhookSecret"] = StripeWebhookSecret
        }));
    }

    public const string StripeWebhookSecret = "whsec_integration";

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(BaseConnectionString)) return;
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync(); // schema from the current model (migrations are validated separately)
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Roles>>();
        foreach (var r in RoleNames.All)
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new Roles(r));
        await ReferenceDataSeeder.SeedAsync(db, CancellationToken.None);
    }

    public new async Task DisposeAsync()
    {
        if (!string.IsNullOrWhiteSpace(BaseConnectionString))
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
        }
        await base.DisposeAsync();
        try { Directory.Delete(_storage, true); } catch { }
    }

    // ------------------------------------------------------------------ helpers

    public sealed record TestUser(Guid Id, string Email, string AccessToken, string RefreshToken, HttpClient Client);

    /// <summary>Registers an adult user, confirms the email, grants location/sensitive consents and sets a location.</summary>
    public async Task<TestUser> CreateUserAsync(string name, string gender = "Woman", double lat = 52.52, double lon = 13.405)
    {
        var client = CreateClient();
        var email = $"{name}_{Guid.NewGuid():N}@example.com";
        var register = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email, userName = $"{name}_{Random.Shared.Next(100000, 999999)}", password = "Str0ng!Pass", firstName = name, dateOfBirth = "1995-05-05",
            gender, acceptedTermsVersion = "1.0", acceptedPrivacyVersion = "1.0", consentToSensitiveDataProcessing = true, consentToMarketing = false
        }, Json);
        register.EnsureSuccessStatusCode();
        var auth = (await register.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data").GetProperty("auth");
        var token = auth.GetProperty("accessToken").GetString()!;
        var refresh = auth.GetProperty("refreshToken").GetString()!;
        var id = auth.GetProperty("user").GetProperty("id").GetGuid();

        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await client.PutAsJsonAsync("/api/v1/users/me/consents", new { locationProcessing = true }, Json)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync("/api/v1/users/me/location", new { latitude = lat, longitude = lon, city = "Berlin", country = "Germany", countryCode = "DE" }, Json))
            .EnsureSuccessStatusCode();
        return new TestUser(id, email, token, refresh, client);
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
