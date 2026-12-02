using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.NotificationCenter;

public sealed record NotificationListQuery(string? Cursor, int? Limit, bool? UnreadOnly);
public sealed record NotificationUnreadCountDto(int Unread);

public sealed record NotificationPreferencesDto(bool PushNewLike, bool PushSuperLike, bool PushNewMatch, bool PushNewMessage, bool PushCalls,
    bool PushMessagePreview, bool EmailNewMatch, bool EmailNewMessage, bool EmailAnnouncements);

public sealed record RegisterDeviceDto(string DeviceIdentifier, DevicePlatform Platform, string? PushToken, string? DeviceName, string? AppVersion);
public sealed record DeviceDto(Guid Id, string DeviceIdentifier, DevicePlatform Platform, string? DeviceName, string? AppVersion, bool HasPushToken, DateTime LastSeenAt);

public sealed class RegisterDeviceValidator : AbstractValidator<RegisterDeviceDto>
{
    public RegisterDeviceValidator()
    {
        RuleFor(x => x.DeviceIdentifier).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Platform).IsInEnum();
        RuleFor(x => x.PushToken).MaximumLength(512);
        RuleFor(x => x.DeviceName).MaximumLength(100);
        RuleFor(x => x.AppVersion).MaximumLength(32);
    }
}

public interface INotificationInboxService
{
    Task<CursorPage<NotificationDto>> ListAsync(Guid userId, NotificationListQuery query, CancellationToken ct);
    Task<NotificationUnreadCountDto> UnreadCountAsync(Guid userId, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct);
    Task<int> MarkAllReadAsync(Guid userId, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid notificationId, CancellationToken ct);
    Task<NotificationPreferencesDto> GetPreferencesAsync(Guid userId, CancellationToken ct);
    Task<NotificationPreferencesDto> UpdatePreferencesAsync(Guid userId, NotificationPreferencesDto dto, CancellationToken ct);
    Task<DeviceDto> RegisterDeviceAsync(Guid userId, RegisterDeviceDto dto, CancellationToken ct);
    Task RemoveDeviceAsync(Guid userId, Guid deviceId, CancellationToken ct);
}

public sealed class NotificationInboxService(IAppDbContext db, IRealtimeNotifier realtime, TimeProvider clock) : INotificationInboxService
{
    public async Task<CursorPage<NotificationDto>> ListAsync(Guid userId, NotificationListQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (query.UnreadOnly == true) q = q.Where(n => !n.ReadStatus);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(n => n.CreatedAt < ts || (n.CreatedAt == ts && !ties.Contains(n.Id)));
        }
        var rows = await q.OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id).Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<NotificationDto>(rows.Select(NotificationService.ToDto).ToList(),
            TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<NotificationUnreadCountDto> UnreadCountAsync(Guid userId, CancellationToken ct) =>
        new(await db.Notifications.CountAsync(n => n.UserId == userId && !n.ReadStatus, ct));

    public async Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var exists = await db.Notifications.AnyAsync(n => n.Id == notificationId && n.UserId == userId, ct);
        if (!exists) throw new NotFoundException("Notification not found.");
        await db.Notifications.Where(n => n.Id == notificationId && n.UserId == userId && !n.ReadStatus)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadStatus, true).SetProperty(n => n.ReadAt, now), ct);
        await PushCountAsync(userId, ct);
    }

    public async Task<int> MarkAllReadAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var updated = await db.Notifications.Where(n => n.UserId == userId && !n.ReadStatus)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadStatus, true).SetProperty(n => n.ReadAt, now), ct);
        await PushCountAsync(userId, ct);
        return updated;
    }

    public async Task DeleteAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var updated = await db.Notifications.Where(n => n.Id == notificationId && n.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.DeletedAt, now), ct);
        if (updated == 0) throw new NotFoundException("Notification not found.");
        await PushCountAsync(userId, ct);
    }

    public async Task<NotificationPreferencesDto> GetPreferencesAsync(Guid userId, CancellationToken ct) => ToDto(await LoadPrefsAsync(userId, ct));

    public async Task<NotificationPreferencesDto> UpdatePreferencesAsync(Guid userId, NotificationPreferencesDto dto, CancellationToken ct)
    {
        var p = await LoadPrefsAsync(userId, ct);
        p.PushNewLike = dto.PushNewLike;
        p.PushSuperLike = dto.PushSuperLike;
        p.PushNewMatch = dto.PushNewMatch;
        p.PushNewMessage = dto.PushNewMessage;
        p.PushCalls = dto.PushCalls;
        p.PushMessagePreview = dto.PushMessagePreview;
        p.EmailNewMatch = dto.EmailNewMatch;
        p.EmailNewMessage = dto.EmailNewMessage;
        p.EmailAnnouncements = dto.EmailAnnouncements;
        await db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    /// <summary>Registers or updates this installation. A push token can belong to one device only; it is moved if seen on another account.</summary>
    public async Task<DeviceDto> RegisterDeviceAsync(Guid userId, RegisterDeviceDto dto, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var token = string.IsNullOrWhiteSpace(dto.PushToken) ? null : dto.PushToken.Trim();
        if (token is not null)
            await db.UserDevices.Where(d => d.PushToken == token && !(d.UserId == userId && d.DeviceIdentifier == dto.DeviceIdentifier))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.PushToken, (string?)null), ct);

        var device = await db.UserDevices.FirstOrDefaultAsync(d => d.UserId == userId && d.DeviceIdentifier == dto.DeviceIdentifier, ct);
        if (device is null)
        {
            device = new UserDevices { UserId = userId, DeviceIdentifier = dto.DeviceIdentifier.Trim() };
            db.UserDevices.Add(device);
        }
        device.Platform = dto.Platform;
        device.PushToken = token;
        device.PushTokenInvalidatedAt = null;
        device.DeviceName = dto.DeviceName;
        device.AppVersion = dto.AppVersion;
        device.IsActive = true;
        device.LastSeenAt = now;
        await db.SaveChangesAsync(ct);
        return new DeviceDto(device.Id, device.DeviceIdentifier, device.Platform, device.DeviceName, device.AppVersion, device.PushToken is not null, device.LastSeenAt);
    }

    public async Task RemoveDeviceAsync(Guid userId, Guid deviceId, CancellationToken ct)
    {
        var updated = await db.UserDevices.Where(d => d.Id == deviceId && d.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PushToken, (string?)null).SetProperty(d => d.IsActive, false), ct);
        if (updated == 0) throw new NotFoundException("Device not found.");
    }

    private async Task<NotificationPreferences> LoadPrefsAsync(Guid userId, CancellationToken ct)
    {
        var p = await db.NotificationPreferences.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (p is not null) return p;
        p = new NotificationPreferences { UserId = userId };
        db.NotificationPreferences.Add(p);
        await db.SaveChangesAsync(ct);
        return p;
    }

    private async Task PushCountAsync(Guid userId, CancellationToken ct)
    {
        try
        {
            var count = await db.Notifications.CountAsync(n => n.UserId == userId && !n.ReadStatus, ct);
            await realtime.SendToUserAsync(userId, RealtimeEvents.UnreadCountUpdated, new { notifications = count }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* best effort; clients can poll the count */ }
    }

    private static NotificationPreferencesDto ToDto(NotificationPreferences p) => new(p.PushNewLike, p.PushSuperLike, p.PushNewMatch,
        p.PushNewMessage, p.PushCalls, p.PushMessagePreview, p.EmailNewMatch, p.EmailNewMessage, p.EmailAnnouncements);
}
