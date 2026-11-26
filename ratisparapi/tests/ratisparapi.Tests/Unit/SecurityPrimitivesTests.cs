using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;
using ratisparapi.Core.Models.Domain;
using ratisparapi.Infrastructure.Billing;
using ratisparapi.Infrastructure.Identity;

namespace ratisparapi.Tests.Unit;

public sealed class SecurityPrimitivesTests
{
    private static readonly JwtOptions Jwt = new()
    {
        Issuer = "test-issuer", Audience = "test-audience", SigningKey = "unit-test-signing-key-that-is-long-enough-123456", AccessTokenMinutes = 15
    };

    [Fact]
    public void Access_token_contains_subject_session_roles_and_expiry()
    {
        var tokens = new TokenService(Options.Create(Jwt), TimeProvider.System);
        var user = new Users { UserName = "alice" };
        var session = Guid.NewGuid();
        var (token, expires) = tokens.CreateAccessToken(user, ["User", "Moderator"], session, mfaAuthenticated: true);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal(session.ToString(), jwt.Claims.Single(c => c.Type == "sid").Value);
        Assert.Equal(["User", "Moderator"], jwt.Claims.Where(c => c.Type == "role").Select(c => c.Value).ToArray());
        Assert.Equal("mfa", jwt.Claims.Single(c => c.Type == "amr").Value);
        Assert.InRange((expires - DateTime.UtcNow).TotalMinutes, 14, 16);
        Assert.Equal("test-issuer", jwt.Issuer);
        Assert.Contains("test-audience", jwt.Audiences);
    }

    [Fact]
    public void Refresh_tokens_are_random_and_stored_only_as_sha256_hashes()
    {
        var tokens = new TokenService(Options.Create(Jwt), TimeProvider.System);
        var (a, hashA) = tokens.CreateRefreshToken();
        var (b, _) = tokens.CreateRefreshToken();

        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 80);
        Assert.Equal(64, hashA.Length);
        Assert.DoesNotContain(a, hashA);
        Assert.Equal(hashA, tokens.HashToken(a));
    }

    [Fact]
    public void Sequential_guids_are_unique_and_time_ordered_in_sql_server_byte_order()
    {
        var ids = Enumerable.Range(0, 200).Select(_ => { Thread.SpinWait(2000); return SequentialGuid.NewId(); }).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        // SQL Server compares uniqueidentifier bytes 10-15 first; the timestamp must never decrease there.
        var keys = ids.Select(g => Convert.ToHexString(g.ToByteArray()[10..16])).ToList();
        Assert.Equal(keys.OrderBy(k => k, StringComparer.Ordinal), keys);
    }

    [Fact]
    public void Stripe_signature_accepts_valid_and_rejects_tampered_or_stale_payloads()
    {
        const string secret = "whsec_test";
        var stripe = new StripeClient(new HttpClient(), Options.Create(new PaymentProvidersOptions
        {
            Stripe = new StripeOptions { Enabled = true, SecretKey = "sk_test", WebhookSecret = secret, WebhookToleranceSeconds = 300 }
        }), TimeProvider.System);
        var payload = "{\"id\":\"evt_1\"}";
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string Sign(long t, string body) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{body}"))).ToLowerInvariant();

        Assert.True(stripe.VerifySignature(payload, $"t={ts},v1={Sign(ts, payload)}"));
        Assert.False(stripe.VerifySignature(payload + " ", $"t={ts},v1={Sign(ts, payload)}"));
        Assert.False(stripe.VerifySignature(payload, $"t={ts - 3600},v1={Sign(ts - 3600, payload)}"));
        Assert.False(stripe.VerifySignature(payload, null));
    }
}
