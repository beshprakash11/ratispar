using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Matching;
using ratisparapi.Core.Enums;
using ratisparapi.Web;

namespace ratisparapi.Controllers;

[Route(RoutePrefix + "/likes")]
public sealed class LikesController(ILikeService likes) : ApiControllerBase
{
    /// <summary>Like a member. Returns isMatch=true with the new match/conversation when the like is mutual.</summary>
    [HttpPost("{userId:guid}"), EnableRateLimiting(RateLimitPolicies.Likes)]
    [ProducesResponseType(typeof(ApiResponse<LikeResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Like(Guid userId, CancellationToken ct) => OkResponse(await likes.LikeAsync(UserId, userId, LikeType.Like, ct));

    /// <summary>Pass on a member. Passed profiles can reappear after the rediscovery period.</summary>
    [HttpPost("{userId:guid}/pass"), EnableRateLimiting(RateLimitPolicies.Likes)]
    [ProducesResponseType(typeof(ApiResponse<LikeResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Pass(Guid userId, CancellationToken ct) => OkResponse(await likes.PassAsync(UserId, userId, ct));

    /// <summary>Super like a member (uses the daily super-like allowance).</summary>
    [HttpPost("{userId:guid}/super"), EnableRateLimiting(RateLimitPolicies.Likes)]
    [ProducesResponseType(typeof(ApiResponse<LikeResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SuperLike(Guid userId, CancellationToken ct) => OkResponse(await likes.LikeAsync(UserId, userId, LikeType.SuperLike, ct));

    /// <summary>Withdraw a like that has not turned into a match.</summary>
    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> Unlike(Guid userId, CancellationToken ct)
    {
        await likes.UnlikeAsync(UserId, userId, ct);
        return NoContent();
    }

    /// <summary>Undo the most recent like or pass (requires the rewind entitlement; matches cannot be rewound).</summary>
    [HttpPost("rewind")]
    [ProducesResponseType(typeof(ApiResponse<RewindResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Rewind(CancellationToken ct) => OkResponse(await likes.RewindAsync(UserId, ct));

    [HttpGet("sent")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<LikeListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Sent([FromQuery] LikeListQuery query, CancellationToken ct) => OkResponse(await likes.GetSentAsync(UserId, query, ct));

    /// <summary>Pending likes received. Super likes are always shown; regular likes need the "see who likes you" entitlement.</summary>
    [HttpGet("received")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<LikeListItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Received([FromQuery] LikeListQuery query, CancellationToken ct) => OkResponse(await likes.GetReceivedAsync(UserId, query, ct));

    [HttpGet("count")]
    [ProducesResponseType(typeof(ApiResponse<LikeCountsDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Count(CancellationToken ct) => OkResponse(await likes.GetCountsAsync(UserId, ct));
}

[Route(RoutePrefix + "/matches")]
public sealed class MatchesController(IMatchService matches) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<MatchResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] MatchListQuery query, CancellationToken ct) => OkResponse(await matches.ListAsync(UserId, query, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<MatchResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => OkResponse(await matches.GetAsync(UserId, id, ct));

    /// <summary>Unmatch. The conversation is closed for both users and the pair will not be matched again.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Unmatch(Guid id, CancellationToken ct)
    {
        await matches.UnmatchAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpGet("count")]
    [ProducesResponseType(typeof(ApiResponse<MatchCountDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Count(CancellationToken ct) => OkResponse(await matches.CountAsync(UserId, ct));
}
