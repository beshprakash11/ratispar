using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Profiles;

namespace ratisparapi.Controllers;

/// <summary>Reference data used to build profiles.</summary>
[Route(RoutePrefix)]
public sealed class CatalogController(ICatalogService catalog) : ApiControllerBase
{
    [HttpGet("interests")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<InterestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Interests(CancellationToken ct) => OkResponse(await catalog.GetInterestsAsync(ct));

    [HttpGet("languages")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<LanguageDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Languages(CancellationToken ct) => OkResponse(await catalog.GetLanguagesAsync(ct));

    [HttpGet("profile-prompts")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<ProfilePromptDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Prompts(CancellationToken ct) => OkResponse(await catalog.GetPromptsAsync(ct));
}

[Route(RoutePrefix + "/preferences")]
public sealed class PreferencesController(IPreferencesService preferences) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<UserPreferencesDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) => OkResponse(await preferences.GetAsync(UserId, ct));

    /// <summary>Replace discovery preferences. Gender filters need sensitive-data consent; global/advanced filters need entitlements.</summary>
    [HttpPut]
    [ProducesResponseType(typeof(ApiResponse<UserPreferencesDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(UserPreferencesDto request, CancellationToken ct) =>
        OkResponse(await preferences.UpdateAsync(UserId, request, ct), "Preferences updated.");
}
