using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Billing;

/// <summary>
/// App Store Server API client (transaction lookup, authenticated with an ES256 App Store Connect key) and verifier for Apple-signed JWS
/// (x5c certificate chain validated against the configured Apple Root CA - G3 plus Apple's marker OIDs).
/// </summary>
public sealed class AppStoreClient : IAppStoreClient
{
    private const string LeafOid = "1.2.840.113635.100.6.11.1";
    private const string IntermediateOid = "1.2.840.113635.100.6.2.1";
    private readonly HttpClient _http;
    private readonly AppleAppStoreOptions _o;
    private readonly string? _privateKey;
    private readonly X509Certificate2? _root;

    public AppStoreClient(HttpClient http, IOptions<PaymentProvidersOptions> options)
    {
        _http = http;
        _o = options.Value.Apple;
        _privateKey = !string.IsNullOrWhiteSpace(_o.PrivateKey) ? _o.PrivateKey
            : !string.IsNullOrWhiteSpace(_o.PrivateKeyPath) && File.Exists(_o.PrivateKeyPath) ? File.ReadAllText(_o.PrivateKeyPath) : null;
        if (!string.IsNullOrWhiteSpace(_o.RootCertificatePath) && File.Exists(_o.RootCertificatePath))
            _root = X509CertificateLoader.LoadCertificateFromFile(_o.RootCertificatePath);
    }

    public bool IsConfigured => _o.Enabled && _privateKey is not null && !string.IsNullOrWhiteSpace(_o.IssuerId)
                                && !string.IsNullOrWhiteSpace(_o.KeyId) && !string.IsNullOrWhiteSpace(_o.BundleId);

    public bool CanVerifyNotifications => _o.Enabled && _root is not null;

    public async Task<ProviderSubscriptionState> GetTransactionAsync(string transactionId, CancellationToken ct)
    {
        var host = string.Equals(_o.Environment, "Sandbox", StringComparison.OrdinalIgnoreCase)
            ? "https://api.storekit-sandbox.itunes.apple.com" : "https://api.storekit.itunes.apple.com";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{host}/inApps/v1/transactions/{Uri.EscapeDataString(transactionId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateApiToken());
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new Core.Exceptions.NotFoundException("The App Store transaction was not found.");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var signed = doc.RootElement.GetProperty("signedTransactionInfo").GetString()!;
        // Fetched directly from Apple over TLS; the signature is additionally verified when the root certificate is configured.
        var json = _root is not null ? VerifyAndDecodeJws(signed) : DecodeWithoutVerification(signed);
        return ParseTransaction(json);
    }

    public string VerifyAndDecodeJws(string jws)
    {
        if (_root is null) throw new InvalidOperationException("Apple root certificate is not configured.");
        var parts = jws.Split('.');
        if (parts.Length != 3) throw new SecurityTokenException("Malformed JWS.");
        using var header = JsonDocument.Parse(Base64UrlEncoder.Decode(parts[0]));
        if (!header.RootElement.TryGetProperty("alg", out var alg) || alg.GetString() != "ES256")
            throw new SecurityTokenException("Unexpected JWS algorithm.");
        if (!header.RootElement.TryGetProperty("x5c", out var x5c) || x5c.ValueKind != JsonValueKind.Array || x5c.GetArrayLength() < 3)
            throw new SecurityTokenException("Missing x5c chain.");

        var certs = x5c.EnumerateArray().Select(c => X509CertificateLoader.LoadCertificate(Convert.FromBase64String(c.GetString()!))).ToList();
        var leaf = certs[0];
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(_root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        foreach (var c in certs.Skip(1)) chain.ChainPolicy.ExtraStore.Add(c);
        if (!chain.Build(leaf)) throw new SecurityTokenException("Apple certificate chain is not trusted.");
        if (leaf.Extensions[LeafOid] is null || certs[1].Extensions[IntermediateOid] is null)
            throw new SecurityTokenException("Certificates are not Apple App Store certificates.");

        using var ecdsa = leaf.GetECDsaPublicKey() ?? throw new SecurityTokenException("Leaf certificate has no EC key.");
        var signature = Base64UrlEncoder.DecodeBytes(parts[2]);
        var data = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
        if (!ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new SecurityTokenException("Invalid JWS signature.");
        return Base64UrlEncoder.Decode(parts[1]);
    }

    public ProviderSubscriptionState ParseTransaction(string transactionJson)
    {
        using var doc = JsonDocument.Parse(transactionJson);
        var t = doc.RootElement;
        if (t.TryGetProperty("bundleId", out var b) && !string.Equals(b.GetString(), _o.BundleId, StringComparison.Ordinal))
            throw new SecurityTokenException("The transaction belongs to a different app.");

        DateTime Ms(string name) => t.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? DateTimeOffset.FromUnixTimeMilliseconds(v.GetInt64()).UtcDateTime : DateTime.MinValue;
        var expires = Ms("expiresDate");
        var revoked = t.TryGetProperty("revocationDate", out var r) && r.ValueKind == JsonValueKind.Number;
        decimal? price = t.TryGetProperty("price", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() / 1000m : null;
        var original = t.GetProperty("originalTransactionId").GetString()!;
        return new ProviderSubscriptionState(
            ExternalSubscriptionId: original,
            OriginalTransactionId: original,
            ProductId: t.GetProperty("productId").GetString()!,
            IsActive: !revoked && expires > DateTime.UtcNow,
            InGracePeriod: false,
            AutoRenew: true,
            PeriodStart: Ms("purchaseDate"),
            PeriodEnd: expires,
            Revoked: revoked,
            AccountToken: t.TryGetProperty("appAccountToken", out var acct) ? acct.GetString() : null,
            Amount: price,
            Currency: t.TryGetProperty("currency", out var c) ? c.GetString() : null,
            LatestTransactionId: t.TryGetProperty("transactionId", out var tx) ? tx.GetString() : null);
    }

    private string CreateApiToken()
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(_privateKey);
        var key = new ECDsaSecurityKey(ECDsa.Create(ecdsa.ExportParameters(true))) { KeyId = _o.KeyId };
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _o.IssuerId,
            Audience = "appstoreconnect-v1",
            IssuedAt = now,
            Expires = now.AddMinutes(20),
            Claims = new Dictionary<string, object> { ["bid"] = _o.BundleId! },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256)
        });
    }

    private static string DecodeWithoutVerification(string jws) => Base64UrlEncoder.Decode(jws.Split('.')[1]);
}
