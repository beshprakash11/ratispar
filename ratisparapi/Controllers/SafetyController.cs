using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Safety;
using ratisparapi.Web;

namespace ratisparapi.Controllers;

/// <summary>Reporting is free on every plan. The reported member is never told who reported them.</summary>
[Route(RoutePrefix + "/reports")]
public sealed class ReportsController(IReportService reports) : ApiControllerBase
{
    /// <summary>Report a member, optionally a specific message or media, with evidence uploads (purpose ReportEvidence). Set blockUser to block at the same time.</summary>
    [HttpPost, EnableRateLimiting(RateLimitPolicies.Reports)]
    [ProducesResponseType(typeof(ApiResponse<MyReportDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(ReportRequestDto request, CancellationToken ct)
    {
        var report = await reports.CreateAsync(UserId, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(report, "Thank you. Our team will review your report."));
    }

    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<MyReportDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine([FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct) =>
        OkResponse(await reports.ListMineAsync(UserId, cursor, limit, ct));
}

[Route(RoutePrefix + "/verifications")]
public sealed class VerificationsController(IVerificationService verifications) : ApiControllerBase
{
    /// <summary>Submit a selfie/photo, age or identity verification with evidence uploaded under a verification purpose. Reviewed by moderators.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<VerificationDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Submit(VerificationRequestDto request, CancellationToken ct)
    {
        var v = await verifications.SubmitAsync(UserId, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(v, "Verification submitted for review."));
    }

    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<VerificationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken ct) => OkResponse(await verifications.ListMineAsync(UserId, ct));

    /// <summary>Send an SMS code to verify a phone number (requires a configured SMS provider; 503 otherwise).</summary>
    [HttpPost("phone/start"), EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> StartPhone(StartPhoneVerificationDto request, CancellationToken ct)
    {
        await verifications.StartPhoneAsync(UserId, request.PhoneNumber, ct);
        return OkMessage("Verification code sent.");
    }

    [HttpPost("phone/confirm"), EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType(typeof(ApiResponse<VerificationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmPhone(ConfirmPhoneVerificationDto request, CancellationToken ct) =>
        OkResponse(await verifications.ConfirmPhoneAsync(UserId, request, ct), "Phone number verified.");
}

/// <summary>Moderation decisions about the signed-in user and appeals against them.</summary>
[Route(RoutePrefix + "/moderation")]
public sealed class ModerationController(IModerationService moderation) : ApiControllerBase
{
    [HttpGet("actions/me")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ModerationActionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MyActions(CancellationToken ct) => OkResponse(await moderation.GetMyActionsAsync(UserId, ct));

    /// <summary>Appeal a warning, suspension, ban or content removal (one appeal per decision; reviewed by a different moderator).</summary>
    [HttpPost("appeals"), EnableRateLimiting(RateLimitPolicies.Reports)]
    [ProducesResponseType(typeof(ApiResponse<AppealDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Appeal(SubmitAppealDto request, CancellationToken ct)
    {
        var appeal = await moderation.SubmitAppealAsync(UserId, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(appeal, "Appeal submitted."));
    }
}
