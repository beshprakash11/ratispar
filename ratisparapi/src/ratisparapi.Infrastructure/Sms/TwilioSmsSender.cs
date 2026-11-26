using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Sms;

/// <summary>Sends SMS through Twilio's REST API (no SDK). Reports not-configured when credentials are missing.</summary>
public sealed class TwilioSmsSender(HttpClient http, IOptions<SmsOptions> options) : ISmsSender
{
    private readonly SmsOptions _o = options.Value;

    public bool IsConfigured => string.Equals(_o.Provider, "Twilio", StringComparison.OrdinalIgnoreCase)
                                && !string.IsNullOrWhiteSpace(_o.AccountSid) && !string.IsNullOrWhiteSpace(_o.AuthToken) && !string.IsNullOrWhiteSpace(_o.FromNumber);

    public async Task SendAsync(string toE164, string text, CancellationToken ct = default)
    {
        if (!IsConfigured) throw new InvalidOperationException("SMS is not configured.");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.twilio.com/2010-04-01/Accounts/{_o.AccountSid}/Messages.json")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["To"] = toE164, ["From"] = _o.FromNumber!, ["Body"] = text })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_o.AccountSid}:{_o.AuthToken}")));
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Twilio returned {(int)response.StatusCode}.");
    }
}
