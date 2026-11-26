using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Push;

/// <summary>
/// Firebase Cloud Messaging HTTP v1 sender. Authenticates with a service account (OAuth2 JWT bearer grant, RS256) — no Firebase SDK.
/// Unregistered/invalid tokens are reported so the device token can be removed.
/// </summary>
public sealed class FcmPushSender : IPushNotificationSender
{
    private readonly HttpClient _http;
    private readonly ILogger<FcmPushSender> _logger;
    private readonly ServiceAccount? _account;
    private readonly string? _projectId;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTime _accessTokenExpires;

    public FcmPushSender(HttpClient http, IOptions<FirebaseOptions> options, ILogger<FcmPushSender> logger)
    {
        _http = http;
        _logger = logger;
        var o = options.Value;
        if (!o.Enabled) return;
        var json = !string.IsNullOrWhiteSpace(o.ServiceAccountJson) ? o.ServiceAccountJson
            : !string.IsNullOrWhiteSpace(o.ServiceAccountJsonPath) && File.Exists(o.ServiceAccountJsonPath) ? File.ReadAllText(o.ServiceAccountJsonPath)
            : null;
        if (json is null)
        {
            logger.LogError("Firebase is enabled but no service account was found; push notifications are disabled");
            return;
        }
        _account = JsonSerializer.Deserialize<ServiceAccount>(json);
        _projectId = string.IsNullOrWhiteSpace(o.ProjectId) ? _account?.ProjectId : o.ProjectId;
        if (_account?.PrivateKey is null || _account.ClientEmail is null || _projectId is null)
        {
            logger.LogError("Firebase service account is incomplete; push notifications are disabled");
            _account = null;
        }
    }

    public bool IsConfigured => _account is not null;

    public async Task<PushResult> SendAsync(string deviceToken, PushMessage message, CancellationToken ct = default)
    {
        if (_account is null) return new PushResult(false, false, null, "Push notifications are not configured.");
        var token = await GetAccessTokenAsync(ct);

        var data = message.Data.ToDictionary(k => k.Key, k => k.Value);
        var payload = new
        {
            message = new
            {
                token = deviceToken,
                notification = new { title = message.Title, body = message.Body },
                data,
                android = new { priority = "HIGH", collapse_key = message.CollapseKey, notification = new { sound = "default" } },
                apns = new
                {
                    headers = message.CollapseKey is null ? null : new Dictionary<string, string> { ["apns-collapse-id"] = Trim(message.CollapseKey, 64) },
                    payload = new { aps = new { sound = "default" } }
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{_projectId}/messages:send")
        {
            Content = JsonContent.Create(payload, options: new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(body);
            return new PushResult(true, false, doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null, null);
        }

        var invalid = response.StatusCode == HttpStatusCode.NotFound
                      || body.Contains("UNREGISTERED", StringComparison.Ordinal)
                      || (response.StatusCode == HttpStatusCode.BadRequest && body.Contains("registration token", StringComparison.OrdinalIgnoreCase));
        return new PushResult(false, invalid, null, $"FCM {(int)response.StatusCode}: {Trim(body, 500)}");
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpires) return _accessToken;
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpires) return _accessToken;
            using var rsa = RSA.Create();
            rsa.ImportFromPem(_account!.PrivateKey);
            var now = DateTime.UtcNow;
            var assertion = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = _account.ClientEmail,
                Audience = _account.TokenUri ?? "https://oauth2.googleapis.com/token",
                IssuedAt = now,
                NotBefore = now,
                Expires = now.AddMinutes(55),
                Subject = new ClaimsIdentity([new Claim("scope", "https://www.googleapis.com/auth/firebase.messaging")]),
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa.ExportParameters(true)), SecurityAlgorithms.RsaSha256)
            });
            using var response = await _http.PostAsync(_account.TokenUri ?? "https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion
            }), ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            _accessToken = doc.RootElement.GetProperty("access_token").GetString();
            var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            _accessTokenExpires = DateTime.UtcNow.AddSeconds(expiresIn - 300);
            return _accessToken!;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to obtain an FCM access token");
            throw;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed class ServiceAccount
    {
        [JsonPropertyName("project_id")] public string? ProjectId { get; set; }
        [JsonPropertyName("private_key")] public string? PrivateKey { get; set; }
        [JsonPropertyName("client_email")] public string? ClientEmail { get; set; }
        [JsonPropertyName("token_uri")] public string? TokenUri { get; set; }
    }
}
