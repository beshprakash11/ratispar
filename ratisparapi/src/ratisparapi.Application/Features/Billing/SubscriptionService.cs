using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Billing;

public sealed record PlanFeatureDto(string FeatureKey, bool IsEnabled, int? Limit);
public sealed record SubscriptionPlanDto(Guid Id, string Code, string Name, string? Description, int Rank, decimal PriceAmount, string Currency,
    int BillingPeriodMonths, bool IsDefault, string? AppleProductId, string? GoogleProductId, bool WebCheckoutAvailable, IReadOnlyList<PlanFeatureDto> Features);
public sealed record SubscriptionDto(Guid Id, string PlanCode, string PlanName, SubscriptionStatus Status, PaymentProvider Provider, DateTime StartedAt,
    DateTime CurrentPeriodEnd, bool AutoRenew, bool CancelAtPeriodEnd, DateTime? CancelledAt);
public sealed record MySubscriptionDto(SubscriptionDto? Subscription, EntitlementsDto Entitlements);
public sealed record CheckoutRequestDto(string PlanCode);
public sealed record CheckoutResponseDto(string CheckoutUrl, string SessionId);
/// <summary>Apple: transactionId (originalTransactionId also accepted). Google: purchaseToken.</summary>
public sealed record VerifyPurchaseDto(PaymentProvider Provider, string? TransactionId, string? PurchaseToken);
public sealed record PaymentDto(Guid Id, PaymentProvider Provider, decimal Amount, string Currency, PaymentStatus Status, string? Description,
    DateTime CreatedAt, DateTime? CompletedAt);
public sealed record BoostDto(Guid Id, DateTime StartsAt, DateTime EndsAt);

public sealed class CheckoutRequestValidator : AbstractValidator<CheckoutRequestDto>
{
    public CheckoutRequestValidator() => RuleFor(x => x.PlanCode).NotEmpty().MaximumLength(50);
}

public sealed class VerifyPurchaseValidator : AbstractValidator<VerifyPurchaseDto>
{
    public VerifyPurchaseValidator()
    {
        RuleFor(x => x.Provider).Must(p => p is PaymentProvider.AppleAppStore or PaymentProvider.GooglePlay)
            .WithMessage("Only App Store and Google Play purchases are verified here; web purchases complete via Stripe Checkout.");
        RuleFor(x => x.TransactionId).NotEmpty().MaximumLength(200).When(x => x.Provider == PaymentProvider.AppleAppStore);
        RuleFor(x => x.PurchaseToken).NotEmpty().MaximumLength(2000).When(x => x.Provider == PaymentProvider.GooglePlay);
    }
}

public interface ISubscriptionService
{
    Task<IReadOnlyList<SubscriptionPlanDto>> GetPlansAsync(CancellationToken ct);
    Task<MySubscriptionDto> GetMineAsync(Guid userId, CancellationToken ct);
    Task<CheckoutResponseDto> CheckoutAsync(Guid userId, CheckoutRequestDto dto, CancellationToken ct);
    Task<SubscriptionDto> CancelAsync(Guid userId, CancellationToken ct);
    Task<MySubscriptionDto> VerifyPurchaseAsync(Guid userId, VerifyPurchaseDto dto, CancellationToken ct);
    Task<CursorPage<PaymentDto>> GetPaymentsAsync(Guid userId, string? cursor, int? limit, CancellationToken ct);
    Task<BoostDto> ActivateBoostAsync(Guid userId, CancellationToken ct);
    Task<BoostDto?> GetActiveBoostAsync(Guid userId, CancellationToken ct);
    /// <summary>Creates or updates the local subscription from a provider's authoritative state (idempotent).</summary>
    Task<UserSubscriptions> ApplyProviderStateAsync(Guid userId, PaymentProvider provider, ProviderSubscriptionState state, CancellationToken ct);
    Task<int> ExpireSubscriptionsAsync(CancellationToken ct);
}

/// <summary>
/// Subscriptions grant plan features through the entitlement service; nothing is hard-coded per plan.
/// Mobile purchases are verified server-side with Apple/Google; web purchases use Stripe Checkout and webhooks.
/// No payment card data ever reaches this server. Safety features never depend on a subscription.
/// </summary>
public sealed class SubscriptionService(
    IAppDbContext db,
    IEntitlementService entitlements,
    IStripeClient stripe,
    IAppStoreClient appStore,
    IGooglePlayClient googlePlay,
    INotificationService notifications,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<SubscriptionService> logger) : ISubscriptionService
{
    private static readonly SubscriptionStatus[] Live = [SubscriptionStatus.Active, SubscriptionStatus.Cancelled, SubscriptionStatus.GracePeriod];
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<SubscriptionPlanDto>> GetPlansAsync(CancellationToken ct) =>
        await db.SubscriptionPlans.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Rank)
            .Select(p => new SubscriptionPlanDto(p.Id, p.Code, p.Name, p.Description, p.Rank, p.PriceAmount, p.Currency, p.BillingPeriodMonths,
                p.IsDefault, p.AppleProductId, p.GoogleProductId, p.StripePriceId != null,
                p.Features.OrderBy(f => f.FeatureKey).Select(f => new PlanFeatureDto(f.FeatureKey, f.IsEnabled, f.Limit)).ToList()))
            .ToListAsync(ct);

    public async Task<MySubscriptionDto> GetMineAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        var sub = await db.UserSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && Live.Contains(s.Status) && s.CurrentPeriodEnd > now)
            .OrderByDescending(s => s.Plan.Rank)
            .Select(s => new SubscriptionDto(s.Id, s.Plan.Code, s.Plan.Name, s.Status, s.Provider, s.StartedAt, s.CurrentPeriodEnd, s.AutoRenew,
                s.CancelAtPeriodEnd, s.CancelledAt))
            .FirstOrDefaultAsync(ct);
        return new MySubscriptionDto(sub, await entitlements.GetDtoAsync(userId, ct));
    }

    public async Task<CheckoutResponseDto> CheckoutAsync(Guid userId, CheckoutRequestDto dto, CancellationToken ct)
    {
        if (!stripe.IsConfigured) throw new ServiceUnavailableException("Web checkout is not available.", ErrorCodes.ProviderNotConfigured);
        var plan = await db.SubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Code == dto.PlanCode && p.IsActive, ct)
                   ?? throw new NotFoundException("Plan not found.");
        if (plan.StripePriceId is null) throw new BusinessRuleException("This plan cannot be purchased on the web.", ErrorCodes.ValidationFailed);
        var email = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstAsync(ct);
        var session = await stripe.CreateCheckoutSessionAsync(userId, email!, plan.StripePriceId, ct);
        await audit.WriteAsync(userId, "billing.checkout_started", "SubscriptionPlans", plan.Id.ToString(), ct: ct);
        return new CheckoutResponseDto(session.Url, session.SessionId);
    }

    public async Task<SubscriptionDto> CancelAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        var sub = await db.UserSubscriptions.Include(s => s.Plan)
            .Where(s => s.UserId == userId && Live.Contains(s.Status) && s.CurrentPeriodEnd > now)
            .OrderByDescending(s => s.Plan.Rank).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("You have no active subscription.");

        switch (sub.Provider)
        {
            case PaymentProvider.Stripe:
                await stripe.CancelAtPeriodEndAsync(sub.ExternalSubscriptionId!, ct);
                break;
            case PaymentProvider.AppleAppStore:
                throw new BusinessRuleException("Manage this subscription in your Apple ID settings (Settings › Subscriptions).", ErrorCodes.ValidationFailed);
            case PaymentProvider.GooglePlay:
                throw new BusinessRuleException("Manage this subscription in the Google Play Store (Payments & subscriptions).", ErrorCodes.ValidationFailed);
        }
        sub.CancelAtPeriodEnd = true;
        sub.AutoRenew = false;
        sub.Status = SubscriptionStatus.Cancelled; // features remain until the period ends
        sub.CancelledAt = now;
        audit.Add(userId, "billing.subscription_cancelled", "UserSubscriptions", sub.Id.ToString());
        await db.SaveChangesAsync(ct);
        entitlements.Invalidate(userId);
        return ToDto(sub);
    }

    public async Task<MySubscriptionDto> VerifyPurchaseAsync(Guid userId, VerifyPurchaseDto dto, CancellationToken ct)
    {
        ProviderSubscriptionState state;
        if (dto.Provider == PaymentProvider.AppleAppStore)
        {
            if (!appStore.IsConfigured) throw new ServiceUnavailableException("App Store verification is not configured.", ErrorCodes.ProviderNotConfigured);
            state = await appStore.GetTransactionAsync(dto.TransactionId!, ct);
        }
        else
        {
            if (!googlePlay.IsConfigured) throw new ServiceUnavailableException("Google Play verification is not configured.", ErrorCodes.ProviderNotConfigured);
            state = await googlePlay.GetSubscriptionAsync(dto.PurchaseToken!, ct);
        }

        // Purchases are bound to the account that made them: appAccountToken / obfuscated account id must match when present.
        if (state.AccountToken is not null && !string.Equals(state.AccountToken, userId.ToString(), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(state.AccountToken, userId.ToString("N"), StringComparison.OrdinalIgnoreCase))
            throw new ForbiddenException("This purchase belongs to a different account.");

        await ApplyProviderStateAsync(userId, dto.Provider, state, ct);
        if (dto.Provider == PaymentProvider.GooglePlay && state.IsActive)
        {
            try { await googlePlay.AcknowledgeAsync(state.ProductId, dto.PurchaseToken!, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Google Play acknowledgement failed; will be retried by the client"); }
        }
        return await GetMineAsync(userId, ct);
    }

    public async Task<UserSubscriptions> ApplyProviderStateAsync(Guid userId, PaymentProvider provider, ProviderSubscriptionState state, CancellationToken ct)
    {
        var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(p =>
                       (provider == PaymentProvider.AppleAppStore && p.AppleProductId == state.ProductId)
                       || (provider == PaymentProvider.GooglePlay && p.GoogleProductId == state.ProductId)
                       || (provider == PaymentProvider.Stripe && p.StripePriceId == state.ProductId), ct)
                   ?? throw new BusinessRuleException($"Unknown product '{state.ProductId}'.", ErrorCodes.ValidationFailed);

        var existing = await db.UserSubscriptions.FirstOrDefaultAsync(s => s.Provider == provider
            && (s.ExternalSubscriptionId == state.ExternalSubscriptionId
                || (state.OriginalTransactionId != null && s.OriginalTransactionId == state.OriginalTransactionId)), ct);
        if (existing is not null && existing.UserId != userId)
            throw new ConflictException("This purchase is already linked to another account.");

        var now = Now;
        var status = state.Revoked ? SubscriptionStatus.Refunded
            : state.InGracePeriod ? SubscriptionStatus.GracePeriod
            : state.IsActive && state.PeriodEnd > now ? (state.AutoRenew ? SubscriptionStatus.Active : SubscriptionStatus.Cancelled)
            : SubscriptionStatus.Expired;

        var wasLive = existing is not null && Live.Contains(existing.Status) && existing.CurrentPeriodEnd > now;
        var sub = existing ?? new UserSubscriptions { UserId = userId, Provider = provider, StartedAt = state.PeriodStart };
        if (existing is null) db.UserSubscriptions.Add(sub);
        sub.PlanId = plan.Id;
        sub.ExternalSubscriptionId = state.ExternalSubscriptionId;
        sub.OriginalTransactionId = state.OriginalTransactionId;
        sub.Status = status;
        sub.CurrentPeriodStart = state.PeriodStart;
        sub.CurrentPeriodEnd = state.PeriodEnd;
        sub.AutoRenew = state.AutoRenew;
        sub.CancelAtPeriodEnd = !state.AutoRenew && status != SubscriptionStatus.Expired;
        if (sub.CancelAtPeriodEnd && sub.CancelledAt is null) sub.CancelledAt = now;

        if (state.LatestTransactionId is not null && provider != PaymentProvider.Stripe
            && !await db.Payments.AnyAsync(p => p.Provider == provider && p.ExternalPaymentId == state.LatestTransactionId, ct))
        {
            db.Payments.Add(new Payments
            {
                UserId = userId, Subscription = sub, Provider = provider, ExternalPaymentId = state.LatestTransactionId,
                Amount = state.Amount ?? plan.PriceAmount, Currency = state.Currency ?? plan.Currency,
                Status = state.Revoked ? PaymentStatus.Refunded : PaymentStatus.Succeeded, Description = $"{plan.Name} subscription",
                CreatedAt = now, CompletedAt = now, RefundedAt = state.Revoked ? now : null
            });
        }
        audit.Add(userId, "billing.subscription_synced", "UserSubscriptions", sub.Id.ToString(), new { provider, status, plan = plan.Code });
        await db.SaveChangesAsync(ct);
        entitlements.Invalidate(userId);

        var isLive = Live.Contains(status) && state.PeriodEnd > now;
        if (isLive && !wasLive)
            await notifications.NotifyAsync(new NotificationRequest(userId, NotificationType.SubscriptionActivated, $"{plan.Name} activated",
                $"Your {plan.Name} subscription is active until {state.PeriodEnd:yyyy-MM-dd}.", DeduplicationKey: $"sub-active:{sub.Id:N}:{state.PeriodEnd:yyyyMMdd}"), ct);
        return sub;
    }

    public async Task<CursorPage<PaymentDto>> GetPaymentsAsync(Guid userId, string? cursorText, int? limit, CancellationToken ct)
    {
        var size = PageSize.Clamp(limit);
        var cursor = TimeCursor.Decode(cursorText);
        var q = db.Payments.AsNoTracking().Where(p => p.UserId == userId);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(p => p.CreatedAt < ts || (p.CreatedAt == ts && !ties.Contains(p.Id)));
        }
        var rows = await q.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new PaymentDto(p.Id, p.Provider, p.Amount, p.Currency, p.Status, p.Description, p.CreatedAt, p.CompletedAt))
            .Take(size + 1).ToListAsync(ct);
        var hasMore = rows.Count > size;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<PaymentDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<BoostDto> ActivateBoostAsync(Guid userId, CancellationToken ct)
    {
        var grant = (await entitlements.GetAsync(userId, ct)).Get(FeatureKeys.MonthlyBoosts);
        if (!grant.Enabled) throw new ForbiddenException("Boosts are not included in your plan.", ErrorCodes.EntitlementRequired);
        var now = Now;
        if (await db.UserBoosts.AnyAsync(b => b.UserId == userId && b.EndsAt > now, ct))
            throw new ConflictException("A boost is already active.");
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var used = await db.UserBoosts.CountAsync(b => b.UserId == userId && b.StartsAt >= monthStart, ct);
        if (grant.Limit is { } limit && used >= limit)
            throw new LimitReachedException("You've used all your boosts for this month.");
        var boost = new UserBoosts { UserId = userId, StartsAt = now, EndsAt = now.AddMinutes(30), Source = EntitlementSource.Subscription, CreatedAt = now };
        db.UserBoosts.Add(boost);
        await db.SaveChangesAsync(ct);
        return new BoostDto(boost.Id, boost.StartsAt, boost.EndsAt);
    }

    public async Task<BoostDto?> GetActiveBoostAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        return await db.UserBoosts.AsNoTracking().Where(b => b.UserId == userId && b.EndsAt > now)
            .Select(b => new BoostDto(b.Id, b.StartsAt, b.EndsAt)).FirstOrDefaultAsync(ct);
    }

    public async Task<int> ExpireSubscriptionsAsync(CancellationToken ct)
    {
        var now = Now;
        var due = await db.UserSubscriptions.Include(s => s.Plan)
            .Where(s => Live.Contains(s.Status) && s.CurrentPeriodEnd <= now).Take(500).ToListAsync(ct);
        foreach (var s in due) s.Status = SubscriptionStatus.Expired;
        await db.SaveChangesAsync(ct);
        foreach (var s in due)
        {
            entitlements.Invalidate(s.UserId);
            await notifications.NotifyAsync(new NotificationRequest(s.UserId, NotificationType.SubscriptionExpired, $"{s.Plan.Name} ended",
                $"Your {s.Plan.Name} subscription has ended. You can renew it at any time.", DeduplicationKey: $"sub-expired:{s.Id:N}:{s.CurrentPeriodEnd:yyyyMMdd}"), ct);
        }
        return due.Count;
    }

    private static SubscriptionDto ToDto(UserSubscriptions s) => new(s.Id, s.Plan.Code, s.Plan.Name, s.Status, s.Provider, s.StartedAt, s.CurrentPeriodEnd,
        s.AutoRenew, s.CancelAtPeriodEnd, s.CancelledAt);
}
