using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.NotificationCenter;

public sealed record NotificationDto(Guid Id, NotificationType Type, string Title, string Message, IReadOnlyDictionary<string, string>? Data,
    Guid? ActorUserId, bool IsRead, DateTime? ReadAt, DateTime CreatedAt);

public sealed record NotificationRequest(
    Guid UserId,
    NotificationType Type,
    string Title,
    string Message,
    IReadOnlyDictionary<string, string>? Data = null,
    Guid? ActorUserId = null,
    string? DeduplicationKey = null,
    Guid? ConversationId = null,
    bool Persist = true,
    bool Push = true,
    bool Email = false);

public interface INotificationService
{
    /// <summary>
    /// Creates (optionally) an in-app notification, pushes it in real time and to mobile devices, honouring account status,
    /// blocks, preferences, muted conversations and deduplication. Returns the stored notification id, if any.
    /// </summary>
    Task<Guid?> NotifyAsync(NotificationRequest request, CancellationToken ct = default);
}

public sealed class NotificationService(
    IAppDbContext db,
    IRealtimeNotifier realtime,
    IPresenceTracker presence,
    IPushNotificationSender push,
    IEmailSender email,
    TimeProvider clock,
    ILogger<NotificationService> logger) : INotificationService
{
    public async Task<Guid?> NotifyAsync(NotificationRequest r, CancellationToken ct = default)
    {
        var recipient = await db.Users.AsNoTracking().Where(u => u.Id == r.UserId)
            .Select(u => new { u.AccountStatus, u.Email, u.EmailConfirmed }).FirstOrDefaultAsync(ct);
        if (recipient is null || recipient.AccountStatus == AccountStatus.Deleted) return null;
        if (recipient.AccountStatus == AccountStatus.Banned && r.Type != NotificationType.ModerationNotice) return null;
        var isAccountNotice = r.Type is NotificationType.SecurityAlert or NotificationType.ModerationNotice or NotificationType.SubscriptionActivated
            or NotificationType.SubscriptionExpired or NotificationType.ProfileVerification or NotificationType.MediaProcessed or NotificationType.MediaRejected;
        if (recipient.AccountStatus != AccountStatus.Active && !isAccountNotice) return null;

        if (r.ActorUserId is { } actor &&
            await db.Blocks.AnyAsync(b => (b.BlockerId == r.UserId && b.BlockedUserId == actor) || (b.BlockerId == actor && b.BlockedUserId == r.UserId), ct))
            return null; // never notify about interactions involving a blocked user

        var now = clock.GetUtcNow().UtcDateTime;
        Notifications? stored = null;
        if (r.Persist)
        {
            if (r.DeduplicationKey is not null &&
                await db.Notifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == r.UserId && n.DeduplicationKey == r.DeduplicationKey, ct))
                return null;

            stored = new Notifications
            {
                UserId = r.UserId, Type = r.Type, Title = Truncate(r.Title, 150), Message = Truncate(r.Message, 500),
                DataJson = r.Data is null ? null : JsonSerializer.Serialize(r.Data, Outbox.Json),
                ActorUserId = r.ActorUserId, DeduplicationKey = r.DeduplicationKey, CreatedAt = now
            };
            db.Notifications.Add(stored);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                return null; // concurrent duplicate
            }

            await realtime.SendToUserAsync(r.UserId, RealtimeEvents.ReceiveNotification, ToDto(stored), ct);
        }

        if (r.Push) await SendPushAsync(r, stored, now, ct);
        if (r.Email && recipient.EmailConfirmed && recipient.Email is not null && email.IsConfigured && await EmailAllowedAsync(r, ct))
        {
            try { await email.SendAsync(recipient.Email, r.Title, $"<p>{System.Net.WebUtility.HtmlEncode(r.Message)}</p>", r.Message, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Notification email failed"); }
        }
        return stored?.Id;
    }

    private async Task SendPushAsync(NotificationRequest r, Notifications? stored, DateTime now, CancellationToken ct)
    {
        if (!push.IsConfigured) return;

        var prefs = await db.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == r.UserId, ct);
        var allowed = r.Type switch
        {
            NotificationType.NewLike => prefs?.PushNewLike ?? true,
            NotificationType.SuperLike => prefs?.PushSuperLike ?? true,
            NotificationType.NewMatch => prefs?.PushNewMatch ?? true,
            NotificationType.NewMessage => prefs?.PushNewMessage ?? true,
            NotificationType.IncomingCall or NotificationType.MissedCall => prefs?.PushCalls ?? true,
            _ => true
        };
        if (!allowed) return;

        if (r.ConversationId is { } conversationId)
        {
            var participant = await db.ConversationParticipants.AsNoTracking()
                .Where(p => p.ConversationId == conversationId && p.UserId == r.UserId)
                .Select(p => new { p.IsMuted, p.MutedUntil }).FirstOrDefaultAsync(ct);
            if (participant is { IsMuted: true } && (participant.MutedUntil is null || participant.MutedUntil > now)) return;
            if (r.Type == NotificationType.NewMessage && await presence.IsViewingAsync(r.UserId, conversationId)) return;
        }

        var devices = await db.UserDevices.Where(d => d.UserId == r.UserId && d.IsActive && d.PushToken != null).ToListAsync(ct);
        if (devices.Count == 0) return;

        var data = new Dictionary<string, string>(r.Data ?? new Dictionary<string, string>()) { ["type"] = r.Type.ToString() };
        if (stored is not null) data["notificationId"] = stored.Id.ToString();
        var message = new PushMessage(r.Title, r.Message, data, r.ConversationId?.ToString() ?? r.DeduplicationKey);

        foreach (var device in devices)
        {
            PushResult result;
            try { result = await push.SendAsync(device.PushToken!, message, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = new PushResult(false, false, null, ex.Message);
            }

            if (result.TokenInvalid)
            {
                device.PushToken = null;
                device.PushTokenInvalidatedAt = now;
            }
            if (stored is not null)
            {
                db.NotificationDeliveries.Add(new NotificationDeliveries
                {
                    NotificationId = stored.Id, Channel = NotificationChannel.Push, DeviceId = device.Id,
                    Status = result.Success ? DeliveryStatus.Sent : DeliveryStatus.Failed, Attempts = 1, LastAttemptAt = now,
                    SentAt = result.Success ? now : null, ProviderMessageId = result.ProviderMessageId,
                    Error = result.Error is null ? null : Truncate(result.Error, 1000), CreatedAt = now
                });
            }
            if (!result.Success && !result.TokenInvalid)
                logger.LogWarning("Push delivery failed for device {DeviceId}: {Error}", device.Id, result.Error);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> EmailAllowedAsync(NotificationRequest r, CancellationToken ct)
    {
        var prefs = await db.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == r.UserId, ct);
        return r.Type switch
        {
            NotificationType.NewMatch => prefs?.EmailNewMatch ?? false,
            NotificationType.NewMessage => prefs?.EmailNewMessage ?? false,
            NotificationType.SystemAnnouncement => prefs?.EmailAnnouncements ?? false,
            NotificationType.SecurityAlert or NotificationType.ModerationNotice => true,
            _ => false
        };
    }

    public static NotificationDto ToDto(Notifications n) => new(n.Id, n.Type, n.Title, n.Message,
        n.DataJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(n.DataJson, Outbox.Json),
        n.ActorUserId, n.ReadStatus, n.ReadAt, n.CreatedAt);

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
