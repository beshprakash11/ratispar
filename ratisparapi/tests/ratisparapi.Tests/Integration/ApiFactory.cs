using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ratisparapi.Core.Models.Domain;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Tests.Integration;

/// <summary>
/// Hosts the real API in memory (WebApplicationFactory) against a throwaway SQLite database file in the temp folder,
/// so integration tests need no database server. Production runs on SQL Server; SQL Server-only behaviour
/// (geography distance, sp_getapplock, migrations, Hangfire) is not exercised here.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databaseFile = Path.Combine(Path.GetTempPath(), $"ratispar-test-{Guid.NewGuid():N}.db");
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "ratispar-test-storage-" + Guid.NewGuid().ToString("N"));

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private string ConnectionString => $"Data Source={_databaseFile};Default Timeout=30";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting (host configuration) is visible to Program while services are registered; values read there,
        // such as the database provider and connection string, would not see ConfigureAppConfiguration overrides.
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Jwt:SigningKey"] = "integration-test-signing-key-0123456789-abcdefghijklmnop",
            ["Authentication:RequireConfirmedEmail"] = "false",
            ["Authentication:RequireStaffMfa"] = "false",
            ["Database:Provider"] = "Sqlite",
            ["Database:ApplyMigrationsOnStartup"] = "false",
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
        };
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
    }

    public const string StripeWebhookSecret = "whsec_integration";

    /// <summary>Starts the host; Program's DatabaseInitializer creates the SQLite schema and seeds roles and reference data.</summary>
    public Task InitializeAsync()
    {
        _ = Services;
        return Task.CompletedTask;
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools(); // release file handles before deleting
        foreach (var f in new[] { _databaseFile, _databaseFile + "-wal", _databaseFile + "-shm" })
            try { File.Delete(f); } catch { }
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
