using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Admin;
using ratisparapi.Application.Features.Billing;
using ratisparapi.Application.Features.Media;
using ratisparapi.Application.Features.Safety;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Web;

namespace ratisparapi.Controllers;

/// <summary>
/// Moderation endpoints (Moderator, Admin, SuperAdmin; MFA-authenticated session required in production).
/// No endpoint exposes private conversations; only reported-message snapshots. All access to personal data is audited.
/// </summary>
[Route(RoutePrefix + "/admin")]
[Authorize(Policy = Policies.Staff)]
public sealed class AdminModerationController(
    IAdminModerationService admin,
    IModerationService moderation,
    IMediaModerationService mediaModeration) : ApiControllerBase
{
    [HttpGet("users")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AdminUserListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Users([FromQuery] AdminUserQuery query, CancellationToken ct) => OkResponse(await admin.SearchUsersAsync(UserId, query, ct));

    [HttpGet("users/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AdminUserDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UserDetail(Guid id, CancellationToken ct) => OkResponse(await admin.GetUserAsync(UserId, id, ct));

    [HttpPost("users/{id:guid}/warn")]
    public async Task<IActionResult> Warn(Guid id, ReasonDto request, CancellationToken ct)
    {
        await moderation.WarnAsync(UserId, id, request.Reason, null, ct);
        return OkMessage("Warning issued.");
    }

    /// <summary>Suspend (temporarily with "until", or indefinitely). Signs the user out everywhere.</summary>
    [HttpPost("users/{id:guid}/suspend")]
    public async Task<IActionResult> Suspend(Guid id, SuspendUserDto request, CancellationToken ct)
    {
        await moderation.SuspendAsync(UserId, id, request.Until, request.Reason, null, ct);
        return OkMessage("Account suspended.");
    }

    [HttpPost("users/{id:guid}/ban"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Ban(Guid id, ReasonDto request, CancellationToken ct)
    {
        await moderation.BanAsync(UserId, id, request.Reason, null, ct);
        return OkMessage("Account banned.");
    }

    [HttpPost("users/{id:guid}/unban"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Unban(Guid id, ReasonDto request, CancellationToken ct)
    {
        await moderation.UnbanAsync(UserId, id, request.Reason, ct);
        return OkMessage("Account restored.");
    }

    /// <summary>Replace staff roles (User is always kept). SuperAdmin only.</summary>
    [HttpPost("users/{id:guid}/roles"), Authorize(Policy = Policies.SuperAdmin)]
    public async Task<IActionResult> SetRoles(Guid id, SetRolesDto request, CancellationToken ct)
    {
        await admin.SetRolesAsync(UserId, id, request, ct);
        return OkMessage("Roles updated. The user must sign in again for changes to apply.");
    }

    /// <summary>Grant a promotional or support entitlement (e.g. a month of Gold features).</summary>
    [HttpPost("users/{id:guid}/entitlements"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> GrantEntitlement(Guid id, GrantEntitlementDto request, CancellationToken ct)
    {
        await admin.GrantEntitlementAsync(UserId, id, request, ct);
        return OkMessage("Entitlement granted.");
    }

    /// <summary>Moderation queue (open + under review by default; underage reports first, then oldest).</summary>
    [HttpGet("reports")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AdminReportListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reports([FromQuery] ReportQuery query, CancellationToken ct) => OkResponse(await admin.ListReportsAsync(query, ct));

    [HttpGet("reports/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AdminReportDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Report(Guid id, CancellationToken ct) => OkResponse(await admin.GetReportAsync(UserId, id, ct));

    /// <summary>Update status/notes/assignment and optionally act (warn, suspend, ban (Admin), remove message).</summary>
    [HttpPatch("reports/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AdminReportDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateReport(Guid id, UpdateReportDto request, CancellationToken ct) =>
        OkResponse(await admin.UpdateReportAsync(UserId, CurrentUser.IsInRole(RoleNames.Admin) || CurrentUser.IsInRole(RoleNames.SuperAdmin), id, request, ct));

    [HttpGet("media/pending")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<PendingMediaDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PendingMedia([FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct) =>
        OkResponse(await admin.ListPendingMediaAsync(UserId, cursor, limit, ct));

    [HttpPost("media/{id:guid}/approve")]
    public async Task<IActionResult> ApproveMedia(Guid id, [FromBody] ApproveMediaDto? request, CancellationToken ct)
    {
        await mediaModeration.ApproveAsync(UserId, id, request?.Notes, ct);
        return OkMessage("Media approved.");
    }

    [HttpPost("media/{id:guid}/reject")]
    public async Task<IActionResult> RejectMedia(Guid id, ReasonDto request, CancellationToken ct)
    {
        await mediaModeration.RejectAsync(UserId, id, request.Reason, ct);
        return OkMessage("Media rejected.");
    }

    [HttpGet("verifications")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AdminVerificationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Verifications([FromQuery] VerificationStatus? status, [FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct) =>
        OkResponse(await admin.ListVerificationsAsync(UserId, status, cursor, limit, ct));

    /// <summary>Mark under review, approve or reject (reason required) a verification.</summary>
    [HttpPatch("verifications/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AdminVerificationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateVerification(Guid id, UpdateVerificationDto request, CancellationToken ct) =>
        OkResponse(await admin.UpdateVerificationAsync(UserId, id, request, ct));

    [HttpGet("appeals")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AdminAppealDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Appeals([FromQuery] AppealStatus? status, [FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct) =>
        OkResponse(await admin.ListAppealsAsync(status, cursor, limit, ct));

    [HttpPatch("appeals/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<AppealDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReviewAppeal(Guid id, ReviewAppealDto request, CancellationToken ct) =>
        OkResponse(await moderation.ReviewAppealAsync(UserId, id, request.Grant, request.Notes, ct));
}

/// <summary>Administration endpoints (Admin, SuperAdmin; MFA-authenticated session required in production).</summary>
[Route(RoutePrefix + "/admin")]
[Authorize(Policy = Policies.Admin)]
public sealed class AdminSystemController(IAdminSystemService admin) : ApiControllerBase
{
    [HttpGet("dashboard")]
    [ProducesResponseType(typeof(ApiResponse<DashboardDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Dashboard(CancellationToken ct) => OkResponse(await admin.GetDashboardAsync(ct));

    [HttpGet("subscriptions")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AdminSubscriptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Subscriptions([FromQuery] AdminListQuery query, CancellationToken ct) => OkResponse(await admin.ListSubscriptionsAsync(query, ct));

    [HttpGet("payments")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AdminPaymentDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Payments([FromQuery] AdminListQuery query, CancellationToken ct) => OkResponse(await admin.ListPaymentsAsync(query, ct));

    [HttpGet("plans")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SubscriptionPlanDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Plans(CancellationToken ct) => OkResponse(await admin.ListPlansAsync(ct));

    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan(UpsertPlanDto request, CancellationToken ct) => OkResponse(new { id = await admin.UpsertPlanAsync(UserId, null, request, ct) }, "Plan created.");

    [HttpPut("plans/{id:guid}")]
    public async Task<IActionResult> UpdatePlan(Guid id, UpsertPlanDto request, CancellationToken ct) => OkResponse(new { id = await admin.UpsertPlanAsync(UserId, id, request, ct) }, "Plan updated.");

    [HttpGet("interests")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AdminInterestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Interests(CancellationToken ct) => OkResponse(await admin.ListInterestsAsync(ct));

    [HttpPost("interests")]
    public async Task<IActionResult> CreateInterest(UpsertInterestDto request, CancellationToken ct) => OkResponse(await admin.UpsertInterestAsync(UserId, null, request, ct));

    /// <summary>Update or deactivate (isActive=false) an interest. Interests are never hard-deleted.</summary>
    [HttpPut("interests/{id:guid}")]
    public async Task<IActionResult> UpdateInterest(Guid id, UpsertInterestDto request, CancellationToken ct) => OkResponse(await admin.UpsertInterestAsync(UserId, id, request, ct));

    [HttpGet("profile-prompts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<AdminPromptDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Prompts(CancellationToken ct) => OkResponse(await admin.ListPromptsAsync(ct));

    [HttpPost("profile-prompts")]
    public async Task<IActionResult> CreatePrompt(UpsertPromptDto request, CancellationToken ct) => OkResponse(await admin.UpsertPromptAsync(UserId, null, request, ct));

    [HttpPut("profile-prompts/{id:guid}")]
    public async Task<IActionResult> UpdatePrompt(Guid id, UpsertPromptDto request, CancellationToken ct) => OkResponse(await admin.UpsertPromptAsync(UserId, id, request, ct));

    /// <summary>System settings and feature flags (e.g. calls.enabled, chat.media.enabled, registration.enabled).</summary>
    [HttpGet("settings")]
    [ProducesResponseType(typeof(ApiResponse<AdminSettingsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Settings(CancellationToken ct) => OkResponse(await admin.GetSettingsAsync(ct));

    [HttpPut("settings")]
    [ProducesResponseType(typeof(ApiResponse<AdminSettingsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateSettings(UpdateSettingsDto request, CancellationToken ct) => OkResponse(await admin.UpdateSettingsAsync(UserId, request, ct));

    /// <summary>Send an announcement to every active member (in-app, optional push/email). Delivered by a background job.</summary>
    [HttpPost("announcements")]
    public async Task<IActionResult> Announce(AnnouncementDto request, CancellationToken ct)
    {
        var jobId = await admin.QueueAnnouncementAsync(UserId, request, ct);
        return Accepted(ApiResponse.Ok(new { jobId }, "Announcement queued."));
    }

    [HttpGet("audit-logs")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<AuditLogDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AuditLogs([FromQuery] AuditLogQuery query, CancellationToken ct) => OkResponse(await admin.ListAuditLogsAsync(query, ct));
}
