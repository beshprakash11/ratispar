using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Billing;

/// <summary>Minimal Stripe REST client (Checkout Sessions, cancellation, webhook signatures). Card data never touches this server.</summary>
public sealed class StripeClient(HttpClient http, IOptions<PaymentProvidersOptions> options, TimeProvider clock) : IStripeClient
{
    private readonly StripeOptions _o = options.Value.Stripe;

    public bool IsConfigured => _o.Enabled && !string.IsNullOrWhiteSpace(_o.SecretKey) && !string.IsNullOrWhiteSpace(_o.WebhookSecret);

    public async Task<CheckoutSession> CreateCheckoutSessionAsync(Guid userId, string email, string priceId, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["mode"] = "subscription",
            ["line_items[0][price]"] = priceId,
            ["line_items[0][quantity]"] = "1",
            ["success_url"] = _o.SuccessUrl,
            ["cancel_url"] = _o.CancelUrl,
            ["client_reference_id"] = userId.ToString(),
            ["customer_email"] = email,
            ["metadata[userId]"] = userId.ToString(),
            ["subscription_data[metadata][userId]"] = userId.ToString()
        };
        using var doc = await PostAsync("checkout/sessions", form, ct);
        return new CheckoutSession(doc.RootElement.GetProperty("id").GetString()!, doc.RootElement.GetProperty("url").GetString()!);
    }

    public async Task CancelAtPeriodEndAsync(string subscriptionId, CancellationToken ct)
    {
        using var _ = await PostAsync($"subscriptions/{Uri.EscapeDataString(subscriptionId)}",
            new Dictionary<string, string> { ["cancel_at_period_end"] = "true" }, ct);
    }

    public bool VerifySignature(string payload, string? signatureHeader)
    {
        if (string.IsNullOrEmpty(signatureHeader) || string.IsNullOrEmpty(_o.WebhookSecret)) return false;
        string? timestamp = null;
        var signatures = new List<string>();
        foreach (var part in signatureHeader.Split(','))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            if (kv[0] == "t") timestamp = kv[1];
            else if (kv[0] == "v1") signatures.Add(kv[1]);
        }
        if (timestamp is null || !long.TryParse(timestamp, out var t)) return false;
        if (Math.Abs(clock.GetUtcNow().ToUnixTimeSeconds() - t) > _o.WebhookToleranceSeconds) return false;

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_o.WebhookSecret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        foreach (var sig in signatures)
        {
            try
            {
                if (CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(sig))) return true;
            }
            catch (FormatException) { }
        }
        return false;
    }

    private async Task<JsonDocument> PostAsync(string path, Dictionary<string, string> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.stripe.com/v1/" + path) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _o.SecretKey);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Stripe returned {(int)response.StatusCode}.");
        return JsonDocument.Parse(body);
    }
}
