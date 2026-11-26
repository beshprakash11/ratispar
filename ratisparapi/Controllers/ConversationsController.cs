using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Web;

namespace ratisparapi.Controllers;

[Route(RoutePrefix + "/conversations")]
public sealed class ConversationsController(IConversationService conversations, IMessageService messages) : ApiControllerBase
{
    /// <summary>Inbox, most recent activity first. Use archived=true for the archive.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<ConversationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ConversationListQuery query, CancellationToken ct) =>
        OkResponse(await conversations.ListAsync(UserId, query, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ConversationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => OkResponse(await conversations.GetAsync(UserId, id, ct));

    [HttpPatch("{id:guid}/mute")]
    [ProducesResponseType(typeof(ApiResponse<ConversationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mute(Guid id, MuteConversationDto request, CancellationToken ct) =>
        OkResponse(await conversations.SetMutedAsync(UserId, id, request, ct));

    [HttpPatch("{id:guid}/archive")]
    [ProducesResponseType(typeof(ApiResponse<ConversationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Archive(Guid id, ArchiveConversationDto request, CancellationToken ct) =>
        OkResponse(await conversations.SetArchivedAsync(UserId, id, request, ct));

    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(ApiResponse<UnreadCountDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) => OkResponse(await conversations.GetUnreadCountAsync(UserId, ct));

    /// <summary>Mark every message in the conversation as read.</summary>
    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        await messages.MarkConversationReadAsync(UserId, id, ct);
        return NoContent();
    }

    /// <summary>
    /// Message history, newest first (cursor pagination). Pass updatedSince (UTC) to fetch everything created or changed since then,
    /// oldest change first, for offline synchronisation.
    /// </summary>
    [HttpGet("{id:guid}/messages")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<MessageResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Messages(Guid id, [FromQuery] MessageHistoryQuery query, CancellationToken ct) =>
        OkResponse(await messages.GetHistoryAsync(UserId, id, query, ct));

    /// <summary>Send a message (same rules as the SignalR SendMessage method). Retrying with the same clientMessageId is safe.</summary>
    [HttpPost("{id:guid}/messages"), EnableRateLimiting(RateLimitPolicies.Messages)]
    [ProducesResponseType(typeof(ApiResponse<MessageResponseDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Send(Guid id, SendMessageDto request, CancellationToken ct)
    {
        var message = await messages.SendAsync(UserId, id, request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(message, "Message sent."));
    }

    [HttpGet("{id:guid}/messages/search")]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<MessageResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(Guid id, [FromQuery] MessageSearchQuery query, CancellationToken ct) =>
        OkResponse(await messages.SearchAsync(UserId, id, query, ct));
}

[Route(RoutePrefix + "/messages")]
public sealed class MessagesController(IMessageService messages) : ApiControllerBase
{
    /// <summary>Edit your own text message within the edit window.</summary>
    [HttpPatch("{id:guid}"), EnableRateLimiting(RateLimitPolicies.Messages)]
    [ProducesResponseType(typeof(ApiResponse<MessageResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Edit(Guid id, EditMessageDto request, CancellationToken ct) =>
        OkResponse(await messages.EditAsync(UserId, id, request.Content, ct), "Message edited.");

    /// <summary>Delete for yourself (default) or, for your own recent messages, for everyone (forEveryone=true).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool forEveryone, CancellationToken ct)
    {
        await messages.DeleteAsync(UserId, id, forEveryone, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/delivered")]
    public async Task<IActionResult> Delivered(Guid id, CancellationToken ct)
    {
        await messages.MarkDeliveredAsync(UserId, id, ct);
        return NoContent();
    }

    /// <summary>Marks this message and all earlier messages in the conversation as read.</summary>
    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct)
    {
        await messages.MarkReadAsync(UserId, id, ct);
        return NoContent();
    }

    /// <summary>Add or replace your reaction on a message.</summary>
    [HttpPost("{id:guid}/reactions"), EnableRateLimiting(RateLimitPolicies.Messages)]
    public async Task<IActionResult> React(Guid id, ReactionRequestDto request, CancellationToken ct)
    {
        await messages.AddReactionAsync(UserId, id, request.Emoji, ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}/reactions")]
    public async Task<IActionResult> RemoveReaction(Guid id, CancellationToken ct)
    {
        await messages.RemoveReactionAsync(UserId, id, ct);
        return NoContent();
    }
}
