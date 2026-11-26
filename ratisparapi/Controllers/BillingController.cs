using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Billing;

namespace ratisparapi.Controllers;

/// <summary>
/// Plans and purchases. iOS/Android apps must use in-app purchases (then call verify-purchase); Stripe Checkout is for the web app.
/// Safety features (blocking, reporting, messaging matches) never require a subscription.
/// </summary>
[Route(RoutePrefix + "/subscriptions")]
public sealed class SubscriptionsController(ISubscriptionService subscriptions) : ApiControllerBase
{
    [HttpGet("plans"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SubscriptionPlanDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Plans(CancellationToken ct) => OkResponse(await subscriptions.GetPlansAsync(ct));

    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<MySubscriptionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken ct) => OkResponse(await subscriptions.GetMineAsync(UserId, ct));

    /// <summary>Create a Stripe Checkout session (web). Redirect the browser to checkoutUrl; activation arrives via webhook.</summary>
    [HttpPost("checkout")]
    [ProducesResponseType(typeof(ApiResponse<CheckoutResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Checkout(CheckoutRequestDto request, CancellationToken ct) => OkResponse(await subscriptions.CheckoutAsync(UserId, request, ct));

    /// <summary>Cancel at period end (Stripe). App Store/Play subscriptions must be cancelled in the store; the API explains how.</summary>
    [HttpPost("cancel")]
    [ProducesResponseType(typeof(ApiResponse<SubscriptionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(CancellationToken ct) => OkResponse(await subscriptions.CancelAsync(UserId, ct), "Subscription will end at the end of the current period.");

    /// <summary>Verify an App Store (transactionId) or Google Play (purchaseToken) purchase with the store and activate it.</summary>
    [HttpPost("verify-purchase")]
    [ProducesResponseType(typeof(ApiResponse<MySubscriptionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Verify(VerifyPurchaseDto request, CancellationToken ct) => OkResponse(await subscriptions.VerifyPurchaseAsync(UserId, request, ct));

    /// <summary>Restore purchases: same verification as verify-purchase; purchases already linked to another account are refused.</summary>
    [HttpPost("restore")]
    [ProducesResponseType(typeof(ApiResponse<MySubscriptionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Restore(VerifyPurchaseDto request, CancellationToken ct) =>
        OkResponse(await subscriptions.VerifyPurchaseAsync(UserId, request, ct), "Purchases restored.");
}

[Route(RoutePrefix + "/payments")]
public sealed class PaymentsController(ISubscriptionService subscriptions) : ApiControllerBase
{
    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<PaymentDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine([FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct) =>
        OkResponse(await subscriptions.GetPaymentsAsync(UserId, cursor, limit, ct));
}

[Route(RoutePrefix + "/boosts")]
public sealed class BoostsController(ISubscriptionService subscriptions) : ApiControllerBase
{
    /// <summary>Boost your profile for 30 minutes (uses the monthly boost allowance of your plan).</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<BoostDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Activate(CancellationToken ct) => OkResponse(await subscriptions.ActivateBoostAsync(UserId, ct), "Boost activated.");

    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<BoostDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Active(CancellationToken ct) => OkResponse(await subscriptions.GetActiveBoostAsync(UserId, ct));
}

/// <summary>Payment provider webhooks. Signatures are verified; events are processed idempotently. Not rate limited.</summary>
[Route(RoutePrefix + "/webhooks/payments"), AllowAnonymous, DisableRateLimiting]

public sealed class PaymentWebhooksController(IPaymentWebhookService webhooks) : ApiControllerBase
{
    private const long MaxPayload = 512 * 1024;

    /// <summary>Stripe events (configure the endpoint secret as PaymentProviders:Stripe:WebhookSecret).</summary>
    [HttpPost("stripe"), RequestSizeLimit(MaxPayload)]
    public async Task<IActionResult> Stripe(CancellationToken ct)
    {
        var outcome = await webhooks.HandleStripeAsync(await ReadBodyAsync(ct), Request.Headers["Stripe-Signature"], ct);
        return Ok(new { received = true, outcome = outcome.ToString() });
    }

    /// <summary>App Store Server Notifications V2.</summary>
    [HttpPost("apple"), RequestSizeLimit(MaxPayload)]
    public async Task<IActionResult> Apple(CancellationToken ct)
    {
        var outcome = await webhooks.HandleAppleAsync(await ReadBodyAsync(ct), ct);
        return Ok(new { received = true, outcome = outcome.ToString() });
    }

    /// <summary>Google Play Real-time Developer Notifications (Pub/Sub push with OIDC authentication).</summary>
    [HttpPost("google"), RequestSizeLimit(MaxPayload)]
    public async Task<IActionResult> Google(CancellationToken ct)
    {
        var outcome = await webhooks.HandleGoogleAsync(await ReadBodyAsync(ct), Request.Headers.Authorization, ct);
        return Ok(new { received = true, outcome = outcome.ToString() });
    }

    private async Task<string> ReadBodyAsync(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct);
    }
}
