using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Safety;

namespace ratisparapi.Controllers;

/// <summary>Blocking is free on every plan and takes effect immediately everywhere.</summary>
[Route(RoutePrefix + "/blocks")]
public sealed class BlocksController(IBlockService blocks) : ApiControllerBase
{
    [HttpPost("{userId:guid}")]
    public async Task<IActionResult> Block(Guid userId, CancellationToken ct)
    {
        await blocks.BlockAsync(UserId, userId, ct);
        return OkMessage("User blocked.");
    }

    /// <summary>Unblock. A previous match or conversation is not restored.</summary>
    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> Unblock(Guid userId, CancellationToken ct)
    {
        await blocks.UnblockAsync(UserId, userId, ct);
        return NoContent();
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<BlockedUserDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct) =>
        OkResponse(await blocks.ListAsync(UserId, cursor, limit, ct));
}
