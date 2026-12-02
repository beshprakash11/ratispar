using ratisparapi.Application.Abstractions;

namespace ratisparapi.Infrastructure.Push;

/// <summary>Registered when Firebase is not configured. Push is reported as unavailable; nothing is pretended to be sent.</summary>
public sealed class UnconfiguredPushSender : IPushNotificationSender
{
    public bool IsConfigured => false;
    public Task<PushResult> SendAsync(string deviceToken, PushMessage message, CancellationToken ct = default) =>
        Task.FromResult(new PushResult(false, false, null, "Push notifications are not configured."));
}
