using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.NotificationCenter;

namespace ratisparapi.Controllers;

[Route(RoutePrefix + "/notifications")]
public sealed class NotificationsController(INotificationInboxService inbox) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CursorPage<NotificationDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] NotificationListQuery query, CancellationToken ct) => OkResponse(await inbox.ListAsync(UserId, query, ct));

    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(ApiResponse<NotificationUnreadCountDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) => OkResponse(await inbox.UnreadCountAsync(UserId, ct));

    [HttpPatch("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        await inbox.MarkReadAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct) => OkResponse(new { updated = await inbox.MarkAllReadAsync(UserId, ct) });

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await inbox.DeleteAsync(UserId, id, ct);
        return NoContent();
    }

    [HttpGet("preferences")]
    [ProducesResponseType(typeof(ApiResponse<NotificationPreferencesDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPreferences(CancellationToken ct) => OkResponse(await inbox.GetPreferencesAsync(UserId, ct));

    /// <summary>Push/email preferences. Message text appears in push notifications only when pushMessagePreview is true.</summary>
    [HttpPut("preferences")]
    [ProducesResponseType(typeof(ApiResponse<NotificationPreferencesDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePreferences(NotificationPreferencesDto request, CancellationToken ct) =>
        OkResponse(await inbox.UpdatePreferencesAsync(UserId, request, ct), "Preferences updated.");
}

/// <summary>Device (installation) registration for push notifications.</summary>
[Route(RoutePrefix + "/devices")]
public sealed class DevicesController(INotificationInboxService inbox) : ApiControllerBase
{
    /// <summary>Register or update this device and its FCM token. Call on every app start and whenever the token changes.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<DeviceDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Register(RegisterDeviceDto request, CancellationToken ct) => OkResponse(await inbox.RegisterDeviceAsync(UserId, request, ct));

    /// <summary>Stop push notifications to this device (e.g. on sign-out).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        await inbox.RemoveDeviceAsync(UserId, id, ct);
        return NoContent();
    }
}
