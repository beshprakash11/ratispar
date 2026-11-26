using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Chat;

namespace ratisparapi.Controllers;

/// <summary>
/// Live audio/video calls between matches (WebRTC). Call state is managed here; offers, answers and ICE candidates are relayed through
/// the ChatHub method SendCallSignal. Audio/video never passes through the API and calls are not recorded.
/// </summary>
[Route(RoutePrefix + "/calls")]
public sealed class CallsController(ICallService calls) : ApiControllerBase
{
    /// <summary>Start a call in a conversation. Returns the call and ICE server configuration (STUN/TURN with short-lived credentials).</summary>
    [HttpPost("start")]
    [ProducesResponseType(typeof(ApiResponse<StartCallResultDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Start(StartCallDto request, CancellationToken ct)
    {
        var result = await calls.StartAsync(UserId, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(result, "Calling…"));
    }

    [HttpPost("{id:guid}/accept")]
    [ProducesResponseType(typeof(ApiResponse<CallDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(Guid id, CancellationToken ct) => OkResponse(await calls.AcceptAsync(UserId, id, ct));

    [HttpPost("{id:guid}/decline")]
    [ProducesResponseType(typeof(ApiResponse<CallDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Decline(Guid id, CancellationToken ct) => OkResponse(await calls.DeclineAsync(UserId, id, ct));

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<CallDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => OkResponse(await calls.CancelAsync(UserId, id, ct));

    [HttpPost("{id:guid}/end")]
    [ProducesResponseType(typeof(ApiResponse<CallDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> End(Guid id, CancellationToken ct) => OkResponse(await calls.EndAsync(UserId, id, ct));

    [HttpGet("history")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<CallDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> History([FromQuery] CallHistoryQuery query, CancellationToken ct) => OkResponse(await calls.HistoryAsync(UserId, query, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<CallDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => OkResponse(await calls.GetAsync(UserId, id, ct));

    /// <summary>Fresh ICE server configuration (e.g. the callee before answering, or after TURN credentials expire).</summary>
    [HttpPost("{id:guid}/token")]
    [ProducesResponseType(typeof(ApiResponse<CallTokenDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Token(Guid id, CancellationToken ct) => OkResponse(await calls.GetConnectionAsync(UserId, id, ct));
}
