using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Discovery;

namespace ratisparapi.Controllers;

/// <summary>
/// Profile discovery. All endpoints exclude yourself, blocked users (both directions), inactive/hidden accounts, existing matches
/// and profiles you already liked (passed profiles return after the rediscovery period). Distances are approximate.
/// </summary>
[Route(RoutePrefix + "/discovery")]
public sealed class DiscoveryController(IDiscoveryService discovery) : ApiControllerBase
{
    /// <summary>Default feed (same ordering as /recommended).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<DiscoveryResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] DiscoveryRequestDto request, CancellationToken ct) =>
        OkResponse(await discovery.DiscoverAsync(UserId, DiscoveryMode.Recommended, request, ct));

    /// <summary>Ordered by the configurable ranking score.</summary>
    [HttpGet("recommended")]
    [ProducesResponseType(typeof(ApiResponse<DiscoveryResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Recommended([FromQuery] DiscoveryRequestDto request, CancellationToken ct) =>
        OkResponse(await discovery.DiscoverAsync(UserId, DiscoveryMode.Recommended, request, ct));

    /// <summary>Ordered by approximate distance.</summary>
    [HttpGet("nearby")]
    [ProducesResponseType(typeof(ApiResponse<DiscoveryResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Nearby([FromQuery] DiscoveryRequestDto request, CancellationToken ct) =>
        OkResponse(await discovery.DiscoverAsync(UserId, DiscoveryMode.Nearby, request, ct));

    /// <summary>Members active within the last RecentlyActiveDays, most recent first.</summary>
    [HttpGet("recently-active")]
    [ProducesResponseType(typeof(ApiResponse<DiscoveryResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RecentlyActive([FromQuery] DiscoveryRequestDto request, CancellationToken ct) =>
        OkResponse(await discovery.DiscoverAsync(UserId, DiscoveryMode.RecentlyActive, request, ct));
}
