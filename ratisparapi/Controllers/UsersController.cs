using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Application.Features.Profiles;

namespace ratisparapi.Controllers;

[Route(RoutePrefix + "/users")]
public sealed class UsersController(IProfileService profiles, IPreferencesService preferences, IAuthService auth, IEntitlementService entitlements)
    : ApiControllerBase
{
    /// <summary>The signed-in user's full profile, including private account fields.</summary>
    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<UserProfileDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMe(CancellationToken ct) => OkResponse(await profiles.GetMeAsync(UserId, ct));

    /// <summary>Partial profile update. Only fields present in UpdateProfileDto are writable; null leaves a field unchanged.</summary>
    [HttpPatch("me")]
    [ProducesResponseType(typeof(ApiResponse<UserProfileDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateMe(UpdateProfileDto request, CancellationToken ct) =>
        OkResponse(await profiles.UpdateMeAsync(UserId, request, ct), "Profile updated.");

    /// <summary>Another member's public profile. Returns 404 when blocked, hidden, inactive or not discoverable.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<PublicProfileDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) => OkResponse(await profiles.GetPublicAsync(UserId, id, ct));

    /// <summary>Schedule account deletion after the configured grace period. Requires the current password for password accounts.</summary>
    [HttpDelete("me")]
    [ProducesResponseType(typeof(ApiResponse<AccountDeletionDto>), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> DeleteMe([FromBody] DeleteAccountDto request, CancellationToken ct)
    {
        var result = await profiles.RequestDeletionAsync(UserId, CurrentUser.SessionId, request, ct);
        return Accepted(ApiResponse.Ok(result, result.Message));
    }

    /// <summary>Hide the profile and pause all dating activity.</summary>
    [HttpPost("me/deactivate")]
    public async Task<IActionResult> Deactivate(CancellationToken ct)
    {
        await profiles.DeactivateAsync(UserId, ct);
        return OkMessage("Account deactivated.");
    }

    /// <summary>Reactivate a deactivated account or cancel a pending deletion.</summary>
    [HttpPost("me/reactivate")]
    public async Task<IActionResult> Reactivate(CancellationToken ct)
    {
        await profiles.ReactivateAsync(UserId, ct);
        return OkMessage("Account reactivated.");
    }

    /// <summary>Update the current location. Requires location-processing consent. Precise coordinates are never shown to others.</summary>
    [HttpPut("me/location")]
    [ProducesResponseType(typeof(ApiResponse<LocationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateLocation(UpdateLocationDto request, CancellationToken ct) =>
        OkResponse(await profiles.UpdateLocationAsync(UserId, request, ct), "Location updated.");

    [HttpGet("me/settings")]
    [ProducesResponseType(typeof(ApiResponse<UserSettingsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSettings(CancellationToken ct) => OkResponse(await profiles.GetSettingsAsync(UserId, ct));

    [HttpPut("me/settings")]
    [ProducesResponseType(typeof(ApiResponse<UserSettingsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateSettings(UserSettingsDto request, CancellationToken ct) =>
        OkResponse(await profiles.UpdateSettingsAsync(UserId, request, ct), "Settings updated.");

    /// <summary>Active sessions (devices) for this account.</summary>
    [HttpGet("me/sessions")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<SessionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSessions(CancellationToken ct) =>
        OkResponse(await profiles.GetSessionsAsync(UserId, CurrentUser.SessionId, ct));

    /// <summary>Sign out a specific device.</summary>
    [HttpDelete("me/sessions/{id:guid}")]
    public async Task<IActionResult> RevokeSession(Guid id, CancellationToken ct)
    {
        await auth.RevokeSessionAsync(UserId, id, "revoked_by_user", ct);
        return OkMessage("Session revoked.");
    }

    /// <summary>Current consent state (terms, privacy, sensitive-data processing, location, marketing).</summary>
    [HttpGet("me/consents")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ConsentStatusDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConsents(CancellationToken ct) => OkResponse(await profiles.GetConsentsAsync(UserId, ct));

    /// <summary>Grant or withdraw optional consents. Withdrawing deletes the dependent data immediately.</summary>
    [HttpPut("me/consents")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ConsentStatusDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateConsents(UpdateConsentsDto request, CancellationToken ct) =>
        OkResponse(await profiles.UpdateConsentsAsync(UserId, request, CurrentUser.Request, ct), "Consents updated.");

    /// <summary>Current plan, enabled features and today's usage.</summary>
    [HttpGet("me/entitlements")]
    [ProducesResponseType(typeof(ApiResponse<EntitlementsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEntitlements(CancellationToken ct) => OkResponse(await entitlements.GetDtoAsync(UserId, ct));

    [HttpGet("me/interests")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<InterestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetInterests(CancellationToken ct) => OkResponse(await preferences.GetInterestsAsync(UserId, ct));

    /// <summary>Replace the full interest list.</summary>
    [HttpPut("me/interests")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<InterestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetInterests(SetInterestsDto request, CancellationToken ct) =>
        OkResponse(await preferences.SetInterestsAsync(UserId, request, ct), "Interests updated.");

    [HttpDelete("me/interests/{id:guid}")]
    public async Task<IActionResult> RemoveInterest(Guid id, CancellationToken ct)
    {
        await preferences.RemoveInterestAsync(UserId, id, ct);
        return NoContent();
    }

    /// <summary>Replace the full language list.</summary>
    [HttpPut("me/languages")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<LanguageDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetLanguages(SetLanguagesDto request, CancellationToken ct) =>
        OkResponse(await preferences.SetLanguagesAsync(UserId, request, ct), "Languages updated.");

    /// <summary>Replace the full set of prompt answers (order is preserved).</summary>
    [HttpPut("me/prompts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PromptAnswerDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetPrompts(SetPromptAnswersDto request, CancellationToken ct) =>
        OkResponse(await preferences.SetPromptAnswersAsync(UserId, request, ct), "Prompts updated.");
}
