using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Billing;

/// <summary>Google Play Developer API (subscriptionsv2) client and Pub/Sub push token verifier. No Google SDK.</summary>
public sealed class GooglePlayClient : IGooglePlayClient
{
    private static readonly ConfigurationManager<OpenIdConnectConfiguration> GoogleOidc = new(
        "https://accounts.google.com/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever());

    private readonly HttpClient _http;
    private readonly GooglePlayOptions _o;
    private readonly ServiceAccount? _account;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTime _tokenExpires;

    public GooglePlayClient(HttpClient http, IOptions<PaymentProvidersOptions> options)
    {
        _http = http;
        _o = options.Value.Google;
        var json = !string.IsNullOrWhiteSpace(_o.ServiceAccountJson) ? _o.ServiceAccountJson
            : !string.IsNullOrWhiteSpace(_o.ServiceAccountJsonPath) && File.Exists(_o.ServiceAccountJsonPath) ? File.ReadAllText(_o.ServiceAccountJsonPath) : null;
        if (json is not null) _account = JsonSerializer.Deserialize<ServiceAccount>(json);
    }

    public bool IsConfigured => _o.Enabled && !string.IsNullOrWhiteSpace(_o.PackageName) && _account?.PrivateKey is not null && _account.ClientEmail is not null;

    public async Task<ProviderSubscriptionState> GetSubscriptionAsync(string purchaseToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://androidpublisher.googleapis.com/androidpublisher/v3/applications/{_o.PackageName}/purchases/subscriptionsv2/tokens/{Uri.EscapeDataString(purchaseToken)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(ct));
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
            throw new Core.Exceptions.NotFoundException("The Google Play purchase was not found.");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var r = doc.RootElement;

        var state = r.GetProperty("subscriptionState").GetString();
        var line = r.GetProperty("lineItems")[0];
        var expiry = line.TryGetProperty("expiryTime", out var e) ? DateTime.Parse(e.GetString()!, null, System.Globalization.DateTimeStyles.AdjustToUniversal) : DateTime.UtcNow;
        var start = r.TryGetProperty("startTime", out var s) ? DateTime.Parse(s.GetString()!, null, System.Globalization.DateTimeStyles.AdjustToUniversal) : DateTime.UtcNow;
        var autoRenew = line.TryGetProperty("autoRenewingPlan", out var arp) && arp.TryGetProperty("autoRenewEnabled", out var are) && are.GetBoolean();
        var linked = r.TryGetProperty("linkedPurchaseToken", out var lp) ? lp.GetString() : null;
        string? account = r.TryGetProperty("externalAccountIdentifiers", out var ext) && ext.TryGetProperty("obfuscatedExternalAccountId", out var ob) ? ob.GetString() : null;
        return new ProviderSubscriptionState(
            ExternalSubscriptionId: purchaseToken,
            OriginalTransactionId: linked ?? purchaseToken,
            ProductId: line.GetProperty("productId").GetString()!,
            IsActive: state is "SUBSCRIPTION_STATE_ACTIVE" or "SUBSCRIPTION_STATE_IN_GRACE_PERIOD" or "SUBSCRIPTION_STATE_CANCELED" && expiry > DateTime.UtcNow,
            InGracePeriod: state == "SUBSCRIPTION_STATE_IN_GRACE_PERIOD",
            AutoRenew: autoRenew && state != "SUBSCRIPTION_STATE_CANCELED",
            PeriodStart: start,
            PeriodEnd: expiry,
            Revoked: false, // refunds/voids arrive through the Voided Purchases API (not used here)
            AccountToken: account,
            Amount: null,
            Currency: null,
            LatestTransactionId: r.TryGetProperty("latestOrderId", out var lo) ? lo.GetString() : null);
    }

    public async Task AcknowledgeAsync(string productId, string purchaseToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://androidpublisher.googleapis.com/androidpublisher/v3/applications/{_o.PackageName}/purchases/subscriptions/{Uri.EscapeDataString(productId)}/tokens/{Uri.EscapeDataString(purchaseToken)}:acknowledge")
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(ct));
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != System.Net.HttpStatusCode.BadRequest) // 400 = already acknowledged
            response.EnsureSuccessStatusCode();
    }

    public async Task<bool> VerifyPubSubTokenAsync(string? authorizationHeader, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_o.PubSubAudience) || authorizationHeader is null || !authorizationHeader.StartsWith("Bearer ", StringComparison.Ordinal))
            return false;
        var config = await GoogleOidc.GetConfigurationAsync(ct);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(authorizationHeader["Bearer ".Length..], new TokenValidationParameters
        {
            ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
            ValidAudience = _o.PubSubAudience,
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true
        });
        if (!result.IsValid) return false;
        var email = result.Claims.TryGetValue("email", out var em) ? em?.ToString() : null;
        var verified = result.Claims.TryGetValue("email_verified", out var ev) && string.Equals(ev?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        return verified && (string.IsNullOrWhiteSpace(_o.PubSubServiceAccountEmail) || string.Equals(email, _o.PubSubServiceAccountEmail, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTime.UtcNow < _tokenExpires) return _token;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTime.UtcNow < _tokenExpires) return _token;
            using var rsa = RSA.Create();
            rsa.ImportFromPem(_account!.PrivateKey);
            var now = DateTime.UtcNow;
            var tokenUri = _account.TokenUri ?? "https://oauth2.googleapis.com/token";
            var assertion = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = _account.ClientEmail, Audience = tokenUri, IssuedAt = now, NotBefore = now, Expires = now.AddMinutes(55),
                Subject = new ClaimsIdentity([new Claim("scope", "https://www.googleapis.com/auth/androidpublisher")]),
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa.ExportParameters(true)), SecurityAlgorithms.RsaSha256)
            });
            using var response = await _http.PostAsync(tokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = assertion
            }), ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            _token = doc.RootElement.GetProperty("access_token").GetString();
            _tokenExpires = DateTime.UtcNow.AddSeconds((doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600) - 300);
            return _token!;
        }
        finally { _lock.Release(); }
    }

    private sealed class ServiceAccount
    {
        [JsonPropertyName("private_key")] public string? PrivateKey { get; set; }
        [JsonPropertyName("client_email")] public string? ClientEmail { get; set; }
        [JsonPropertyName("token_uri")] public string? TokenUri { get; set; }
    }
}
