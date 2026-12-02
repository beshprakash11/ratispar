using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Billing;

public enum WebhookOutcome { Processed, Duplicate, Ignored }

public interface IPaymentWebhookService
{
    Task<WebhookOutcome> HandleStripeAsync(string payload, string? signatureHeader, CancellationToken ct);
    Task<WebhookOutcome> HandleAppleAsync(string payload, CancellationToken ct);
    Task<WebhookOutcome> HandleGoogleAsync(string payload, string? authorizationHeader, CancellationToken ct);
}

/// <summary>
/// Signature-verified, idempotent webhook processing. Each provider event is stored once (unique provider + event id);
/// a failed event is marked Failed and the 5xx response makes the provider redeliver it, which reprocesses it.
/// </summary>
public sealed class PaymentWebhookService(
    IAppDbContext db,
    ISubscriptionService subscriptions,
    IStripeClient stripe,
    IAppStoreClient appStore,
    IGooglePlayClient googlePlay,
    TimeProvider clock,
    ILogger<PaymentWebhookService> logger) : IPaymentWebhookService
{
    // ------------------------------------------------------------------ Stripe

    public async Task<WebhookOutcome> HandleStripeAsync(string payload, string? signatureHeader, CancellationToken ct)
    {
        if (!stripe.IsConfigured) throw new ServiceUnavailableException("Stripe is not configured.", ErrorCodes.ProviderNotConfigured);
        if (!stripe.VerifySignature(payload, signatureHeader))
            throw new UnauthorizedException("Invalid webhook signature.", ErrorCodes.WebhookSignatureInvalid);

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var eventId = root.GetProperty("id").GetString()!;
        var type = root.GetProperty("type").GetString()!;
        return await ProcessOnceAsync(PaymentProvider.Stripe, eventId, type, payload, async () =>
        {
            var obj = root.GetProperty("data").GetProperty("object");
            switch (type)
            {
                case "customer.subscription.created":
                case "customer.subscription.updated":
                case "customer.subscription.deleted":
                    return await ApplyStripeSubscriptionAsync(obj, type == "customer.subscription.deleted", ct);
                case "invoice.paid":
                case "invoice.payment_failed":
                    return await RecordStripeInvoiceAsync(obj, type == "invoice.paid", ct);
                default:
                    return false;
            }
        }, ct);
    }

    private async Task<bool> ApplyStripeSubscriptionAsync(JsonElement sub, bool deleted, CancellationToken ct)
    {
        var subId = sub.GetProperty("id").GetString()!;
        var userId = MetadataUserId(sub) ?? await db.UserSubscriptions.Where(s => s.Provider == PaymentProvider.Stripe && s.ExternalSubscriptionId == subId)
            .Select(s => (Guid?)s.UserId).FirstOrDefaultAsync(ct);
        if (userId is null)
        {
            logger.LogWarning("Stripe subscription {SubscriptionId} has no userId metadata; ignored", subId);
            return false;
        }

        var item = sub.GetProperty("items").GetProperty("data")[0];
        var status = sub.GetProperty("status").GetString();
        // Newer Stripe API versions put the billing period on the subscription item.
        var start = Unix(sub, "current_period_start") ?? Unix(item, "current_period_start") ?? clock.GetUtcNow().UtcDateTime;
        var end = Unix(sub, "current_period_end") ?? Unix(item, "current_period_end") ?? start;
        var state = new ProviderSubscriptionState(
            subId, subId, item.GetProperty("price").GetProperty("id").GetString()!,
            IsActive: !deleted && status is "active" or "trialing" or "past_due",
            InGracePeriod: !deleted && status == "past_due",
            AutoRenew: !deleted && !(sub.TryGetProperty("cancel_at_period_end", out var c) && c.GetBoolean()),
            PeriodStart: start, PeriodEnd: deleted ? clock.GetUtcNow().UtcDateTime : end,
            Revoked: false, AccountToken: null, Amount: null, Currency: null, LatestTransactionId: null);
        await subscriptions.ApplyProviderStateAsync(userId.Value, PaymentProvider.Stripe, state, ct);
        return true;
    }

    private async Task<bool> RecordStripeInvoiceAsync(JsonElement invoice, bool paid, CancellationToken ct)
    {
        var invoiceId = invoice.GetProperty("id").GetString()!;
        string? subId = invoice.TryGetProperty("subscription", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        if (subId is null && invoice.TryGetProperty("parent", out var parent) && parent.ValueKind == JsonValueKind.Object
            && parent.TryGetProperty("subscription_details", out var details) && details.TryGetProperty("subscription", out var ds))
            subId = ds.GetString();
        if (subId is null) return false;

        var sub = await db.UserSubscriptions.FirstOrDefaultAsync(x => x.Provider == PaymentProvider.Stripe && x.ExternalSubscriptionId == subId, ct);
        if (sub is null) throw new InvalidOperationException("Subscription not yet known; Stripe will retry this event.");

        var amountMinor = invoice.TryGetProperty(paid ? "amount_paid" : "amount_due", out var a) ? a.GetInt64() : 0;
        var currency = (invoice.TryGetProperty("currency", out var cur) ? cur.GetString() : "eur")!.ToUpperInvariant();
        var now = clock.GetUtcNow().UtcDateTime;
        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Provider == PaymentProvider.Stripe && p.ExternalPaymentId == invoiceId, ct);
        if (payment is null)
        {
            payment = new Payments { UserId = sub.UserId, SubscriptionId = sub.Id, Provider = PaymentProvider.Stripe, ExternalPaymentId = invoiceId, CreatedAt = now };
            db.Payments.Add(payment);
        }
        payment.Amount = ZeroDecimal(currency) ? amountMinor : amountMinor / 100m;
        payment.Currency = currency;
        payment.Status = paid ? PaymentStatus.Succeeded : PaymentStatus.Failed;
        payment.CompletedAt = paid ? now : null;
        payment.Description = "Subscription invoice";
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------ Apple App Store Server Notifications V2

    public async Task<WebhookOutcome> HandleAppleAsync(string payload, CancellationToken ct)
    {
        if (!appStore.CanVerifyNotifications)
            throw new ServiceUnavailableException("App Store notifications are not configured.", ErrorCodes.ProviderNotConfigured);
        using var outer = JsonDocument.Parse(payload);
        var signed = outer.RootElement.GetProperty("signedPayload").GetString()!;
        string decoded;
        try { decoded = appStore.VerifyAndDecodeJws(signed); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Rejected App Store notification");
            throw new UnauthorizedException("Invalid notification signature.", ErrorCodes.WebhookSignatureInvalid);
        }

        using var doc = JsonDocument.Parse(decoded);
        var root = doc.RootElement;
        var eventId = root.GetProperty("notificationUUID").GetString()!;
        var type = root.GetProperty("notificationType").GetString()!;
        var subtype = root.TryGetProperty("subtype", out var st) ? st.GetString() : null;
        return await ProcessOnceAsync(PaymentProvider.AppleAppStore, eventId, type + (subtype is null ? "" : "/" + subtype), decoded, async () =>
        {
            if (!root.TryGetProperty("data", out var data) || !data.TryGetProperty("signedTransactionInfo", out var stx)) return false;
            var state = appStore.ParseTransaction(appStore.VerifyAndDecodeJws(stx.GetString()!));
            if (data.TryGetProperty("signedRenewalInfo", out var sri))
            {
                using var renewal = JsonDocument.Parse(appStore.VerifyAndDecodeJws(sri.GetString()!));
                if (renewal.RootElement.TryGetProperty("autoRenewStatus", out var ars)) state = state with { AutoRenew = ars.GetInt32() == 1 };
            }
            if (type == "DID_FAIL_TO_RENEW" && subtype == "GRACE_PERIOD") state = state with { InGracePeriod = true, IsActive = true };

            var userId = await FindUserAsync(PaymentProvider.AppleAppStore, state, ct);
            if (userId is null) return false; // the app links it later through /subscriptions/verify-purchase
            await subscriptions.ApplyProviderStateAsync(userId.Value, PaymentProvider.AppleAppStore, state, ct);
            return true;
        }, ct);
    }

    // ------------------------------------------------------------------ Google Play Real-time Developer Notifications (Pub/Sub push)

    public async Task<WebhookOutcome> HandleGoogleAsync(string payload, string? authorizationHeader, CancellationToken ct)
    {
        if (!googlePlay.IsConfigured) throw new ServiceUnavailableException("Google Play is not configured.", ErrorCodes.ProviderNotConfigured);
        if (!await googlePlay.VerifyPubSubTokenAsync(authorizationHeader, ct))
            throw new UnauthorizedException("Invalid Pub/Sub token.", ErrorCodes.WebhookSignatureInvalid);

        using var outer = JsonDocument.Parse(payload);
        var message = outer.RootElement.GetProperty("message");
        var eventId = message.GetProperty("messageId").GetString()!;
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(message.GetProperty("data").GetString()!));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("subscriptionNotification", out var n))
            return await ProcessOnceAsync(PaymentProvider.GooglePlay, eventId, "other", json, () => Task.FromResult(false), ct);

        var type = n.GetProperty("notificationType").GetInt32().ToString(CultureInfo.InvariantCulture);
        return await ProcessOnceAsync(PaymentProvider.GooglePlay, eventId, "subscription/" + type, json, async () =>
        {
            var token = n.GetProperty("purchaseToken").GetString()!;
            var state = await googlePlay.GetSubscriptionAsync(token, ct); // the Play API is the source of truth
            var userId = await FindUserAsync(PaymentProvider.GooglePlay, state, ct);
            if (userId is null) return false;
            await subscriptions.ApplyProviderStateAsync(userId.Value, PaymentProvider.GooglePlay, state, ct);
            return true;
        }, ct);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<WebhookOutcome> ProcessOnceAsync(PaymentProvider provider, string eventId, string type, string payload,
        Func<Task<bool>> handler, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var record = await db.PaymentWebhookEvents.FirstOrDefaultAsync(e => e.Provider == provider && e.ExternalEventId == eventId, ct);
        if (record is { Status: WebhookProcessingStatus.Processed or WebhookProcessingStatus.Ignored }) return WebhookOutcome.Duplicate;
        if (record is null)
        {
            record = new PaymentWebhookEvents
            {
                Provider = provider, ExternalEventId = eventId, EventType = Truncate(type, 100), PayloadJson = payload,
                Status = WebhookProcessingStatus.Received, ReceivedAt = now
            };
            db.PaymentWebhookEvents.Add(record);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex)) { return WebhookOutcome.Duplicate; }
        }

        record.Attempts++;
        try
        {
            var handled = await handler();
            record.Status = handled ? WebhookProcessingStatus.Processed : WebhookProcessingStatus.Ignored;
            record.ProcessedAt = clock.GetUtcNow().UtcDateTime;
            record.Error = null;
            await db.SaveChangesAsync(ct);
            return handled ? WebhookOutcome.Processed : WebhookOutcome.Ignored;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "{Provider} webhook {EventId} ({Type}) failed", provider, eventId, type);
            ((DbContext)db).ChangeTracker.Clear();
            await db.PaymentWebhookEvents.Where(e => e.Id == record.Id).ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Status, WebhookProcessingStatus.Failed)
                .SetProperty(e => e.Attempts, record.Attempts)
                .SetProperty(e => e.Error, Truncate(ex.Message, 2000)), CancellationToken.None);
            throw new ServiceUnavailableException("The event could not be processed; it will be retried.");
        }
    }

    private async Task<Guid?> FindUserAsync(PaymentProvider provider, ProviderSubscriptionState state, CancellationToken ct)
    {
        var existing = await db.UserSubscriptions.Where(s => s.Provider == provider
                && (s.ExternalSubscriptionId == state.ExternalSubscriptionId
                    || (state.OriginalTransactionId != null && s.OriginalTransactionId == state.OriginalTransactionId)))
            .Select(s => (Guid?)s.UserId).FirstOrDefaultAsync(ct);
        if (existing is not null) return existing;
        if (Guid.TryParse(state.AccountToken, out var token) && await db.Users.AnyAsync(u => u.Id == token, ct)) return token;
        return null;
    }

    private static Guid? MetadataUserId(JsonElement obj) =>
        obj.TryGetProperty("metadata", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("userId", out var u)
        && Guid.TryParse(u.GetString(), out var id) ? id : null;

    private static DateTime? Unix(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(v.GetInt64()).UtcDateTime : null;

    private static bool ZeroDecimal(string currency) => currency is "JPY" or "KRW" or "VND" or "CLP" or "ISK" or "UGX" or "BIF" or "DJF" or "GNF" or "KMF" or "MGA" or "PYG" or "RWF" or "VUV" or "XAF" or "XOF" or "XPF";

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
