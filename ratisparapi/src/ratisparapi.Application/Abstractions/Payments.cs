namespace ratisparapi.Application.Abstractions;

public sealed record ProviderSubscriptionState(
    string ExternalSubscriptionId,
    string? OriginalTransactionId,
    string ProductId,
    bool IsActive,
    bool InGracePeriod,
    bool AutoRenew,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    bool Revoked,
    string? AccountToken,
    decimal? Amount,
    string? Currency,
    string? LatestTransactionId);

public sealed record CheckoutSession(string SessionId, string Url);

public interface IStripeClient
{
    bool IsConfigured { get; }
    Task<CheckoutSession> CreateCheckoutSessionAsync(Guid userId, string email, string priceId, CancellationToken ct);
    Task CancelAtPeriodEndAsync(string subscriptionId, CancellationToken ct);
    /// <summary>Verifies the Stripe-Signature header (HMAC-SHA256, timestamp tolerance).</summary>
    bool VerifySignature(string payload, string? signatureHeader);
}

public interface IAppStoreClient
{
    bool IsConfigured { get; }
    bool CanVerifyNotifications { get; }
    Task<ProviderSubscriptionState> GetTransactionAsync(string transactionId, CancellationToken ct);
    /// <summary>Verifies a JWS signed by Apple (x5c chain to Apple Root CA - G3) and returns its JSON payload.</summary>
    string VerifyAndDecodeJws(string jws);
    ProviderSubscriptionState ParseTransaction(string transactionJson);
}

public interface IGooglePlayClient
{
    bool IsConfigured { get; }
    Task<ProviderSubscriptionState> GetSubscriptionAsync(string purchaseToken, CancellationToken ct);
    Task AcknowledgeAsync(string productId, string purchaseToken, CancellationToken ct);
    /// <summary>Validates the OIDC bearer token Google Pub/Sub attaches to push requests.</summary>
    Task<bool> VerifyPubSubTokenAsync(string? authorizationHeader, CancellationToken ct);
}
