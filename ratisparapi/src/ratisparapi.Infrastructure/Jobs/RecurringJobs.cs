using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Billing;
using ratisparapi.Application.Features.Privacy;
using ratisparapi.Application.Options;
using ratisparapi.Core.Enums;
using ratisparapi.Infrastructure.MediaProcessing;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Infrastructure.Jobs;

/// <summary>
/// Recurring maintenance jobs. Every job is idempotent and protected against overlapping runs; failures are retried by Hangfire.
/// </summary>
public sealed class RecurringJobs(
    AppDbContext db,
    MediaCleanupService media,
    ISubscriptionService subscriptions,
    IAccountDeletionService deletions,
    IDataExportService exports,
    IPushNotificationSender push,
    IStorageService storage,
    TimeProvider clock,
    IOptions<DataRetentionOptions> retention,
    IOptions<VerificationOptions> verification,
    IOptions<FileStorageOptions> storageOptions,
    ILogger<RecurringJobs> logger)
{
    public static void Register(IRecurringJobManager jobs)
    {
        var utc = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };
        jobs.AddOrUpdate<RecurringJobs>("media-cleanup", j => j.MediaCleanupAsync(CancellationToken.None), "*/15 * * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("subscription-expiry", j => j.SubscriptionExpiryAsync(CancellationToken.None), "*/10 * * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("suspension-lift", j => j.LiftSuspensionsAsync(CancellationToken.None), "*/5 * * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("account-deletion", j => j.AccountDeletionAsync(CancellationToken.None), "0 * * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("data-export-expiry", j => j.DataExportExpiryAsync(CancellationToken.None), "30 * * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("push-retry", j => j.RetryFailedPushAsync(CancellationToken.None), "*/30 * * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("auth-cleanup", j => j.AuthCleanupAsync(CancellationToken.None), "15 3 * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("verification-expiry", j => j.VerificationExpiryAsync(CancellationToken.None), "0 4 * * *", utc);
        jobs.AddOrUpdate<RecurringJobs>("data-retention", j => j.DataRetentionAsync(CancellationToken.None), "45 3 * * *", utc);
    }

    [DisableConcurrentExecution(600), AutomaticRetry(Attempts = 3)]
    public async Task MediaCleanupAsync(CancellationToken ct)
    {
        await media.CleanupExpiredUploadsAsync(ct);
        await media.CleanupTemporaryFilesAsync(ct);
        await media.CleanupUnattachedChatMediaAsync(ct);
        await media.PurgeDeletedMediaAsync(ct);
        await media.CheckStorageAsync(storageOptions.Value.MinFreeDiskBytes);
    }

    [DisableConcurrentExecution(600), AutomaticRetry(Attempts = 5)]
    public Task SubscriptionExpiryAsync(CancellationToken ct) => subscriptions.ExpireSubscriptionsAsync(ct);

    [DisableConcurrentExecution(300), AutomaticRetry(Attempts = 3)]
    public async Task LiftSuspensionsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var lifted = await db.Users.Where(u => u.AccountStatus == AccountStatus.Suspended && u.SuspendedUntil != null && u.SuspendedUntil <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccountStatus, AccountStatus.Active).SetProperty(u => u.SuspendedUntil, (DateTime?)null), ct);
        if (lifted > 0) logger.LogInformation("Lifted {Count} expired suspensions", lifted);
    }

    [DisableConcurrentExecution(3600), AutomaticRetry(Attempts = 5)]
    public Task AccountDeletionAsync(CancellationToken ct) => deletions.ProcessDueAsync(ct);

    [DisableConcurrentExecution(600), AutomaticRetry(Attempts = 3)]
    public Task DataExportExpiryAsync(CancellationToken ct) => exports.ExpireAsync(ct);

    /// <summary>Retries failed push deliveries (up to 3 attempts within 24 hours).</summary>
    [DisableConcurrentExecution(600), AutomaticRetry(Attempts = 0)]
    public async Task RetryFailedPushAsync(CancellationToken ct)
    {
        if (!push.IsConfigured) return;
        var since = clock.GetUtcNow().UtcDateTime.AddHours(-24);
        var failed = await db.NotificationDeliveries.Include(d => d.Notification)
            .Where(d => d.Channel == NotificationChannel.Push && d.Status == DeliveryStatus.Failed && d.Attempts < 3 && d.CreatedAt > since && d.DeviceId != null)
            .Take(200).ToListAsync(ct);
        foreach (var d in failed)
        {
            var device = await db.UserDevices.FirstOrDefaultAsync(x => x.Id == d.DeviceId && x.IsActive && x.PushToken != null, ct);
            d.Attempts++;
            d.LastAttemptAt = clock.GetUtcNow().UtcDateTime;
            if (device is null) { d.Status = DeliveryStatus.Skipped; continue; }
            var result = await push.SendAsync(device.PushToken!, new PushMessage(d.Notification.Title, d.Notification.Message,
                new Dictionary<string, string> { ["type"] = d.Notification.Type.ToString(), ["notificationId"] = d.NotificationId.ToString() }, null), ct);
            d.Status = result.Success ? DeliveryStatus.Sent : DeliveryStatus.Failed;
            d.SentAt = result.Success ? d.LastAttemptAt : null;
            d.Error = result.Error is { Length: > 1000 } e ? e[..1000] : result.Error;
            if (result.TokenInvalid) { device.PushToken = null; device.PushTokenInvalidatedAt = d.LastAttemptAt; }
        }
        await db.SaveChangesAsync(ct);
    }

    [DisableConcurrentExecution(1800), AutomaticRetry(Attempts = 3)]
    public async Task AuthCleanupAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var sessionCutoff = now.AddDays(-retention.Value.RevokedSessionDays);
        await db.RefreshTokens.Where(t => t.ExpiresAt < now.AddDays(-7) || (t.RevokedAt != null && t.RevokedAt < sessionCutoff)).ExecuteDeleteAsync(ct);
        await db.UserSessions.Where(s => (s.RevokedAt != null && s.RevokedAt < sessionCutoff) || s.ExpiresAt < sessionCutoff).ExecuteDeleteAsync(ct);
        await db.IdempotencyRecords.Where(r => r.ExpiresAt < now).ExecuteDeleteAsync(ct);
    }

    /// <summary>Expires identity verifications and deletes verification evidence after the post-decision retention period.</summary>
    [DisableConcurrentExecution(1800), AutomaticRetry(Attempts = 3)]
    public async Task VerificationExpiryAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expired = await db.UserVerifications.Where(v => v.Status == VerificationStatus.Approved && v.ExpiresAt != null && v.ExpiresAt < now)
            .Select(v => new { v.Id, v.UserId, v.Type }).ToListAsync(ct);
        foreach (var v in expired)
        {
            await db.UserVerifications.Where(x => x.Id == v.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, VerificationStatus.Expired), ct);
            if (v.Type == VerificationType.Identity)
                await db.Users.Where(u => u.Id == v.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsIdentityVerified, false), ct);
        }

        var evidenceCutoff = now.AddDays(-verification.Value.EvidenceRetentionDaysAfterDecision);
        var withEvidence = await db.UserVerifications
            .Where(v => v.EvidenceMediaFileId != null && v.EvidencePurgedAt == null && v.ReviewedAt != null && v.ReviewedAt < evidenceCutoff)
            .Take(500).ToListAsync(ct);
        foreach (var v in withEvidence)
        {
            var mediaId = v.EvidenceMediaFileId!.Value;
            await db.MediaFiles.IgnoreQueryFilters().Where(m => m.Id == mediaId)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MediaStatus.Deleted).SetProperty(m => m.DeletedAt, now), ct);
            v.EvidencePurgedAt = now;
            v.EvidenceMediaFileId = null;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Applies the configured retention periods. Payment records and report evidence under retention are never touched.</summary>
    [DisableConcurrentExecution(3600), AutomaticRetry(Attempts = 3)]
    public async Task DataRetentionAsync(CancellationToken ct)
    {
        var o = retention.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        await db.UserLoginHistory.Where(x => x.CreatedAt < now.AddDays(-o.LoginHistoryDays)).ExecuteDeleteAsync(ct);
        await db.AuditLogs.Where(x => x.CreatedAt < now.AddDays(-o.AuditLogDays)).ExecuteDeleteAsync(ct);
        await db.Notifications.IgnoreQueryFilters().Where(x => x.CreatedAt < now.AddDays(-o.NotificationDays)).ExecuteDeleteAsync(ct);
        await db.ProfileViews.Where(x => x.ViewedAt < now.AddDays(-o.ProfileViewDays)).ExecuteDeleteAsync(ct);
        await db.UserDailyUsage.Where(x => x.UsageDate < DateOnly.FromDateTime(now.AddDays(-o.DailyUsageDays))).ExecuteDeleteAsync(ct);
        await db.OutboxMessages.Where(x => x.Status == OutboxStatus.Processed && x.ProcessedAt < now.AddDays(-o.ProcessedOutboxDays)).ExecuteDeleteAsync(ct);
        await db.PaymentWebhookEvents.Where(x => x.ReceivedAt < now.AddDays(-o.WebhookEventDays)
            && (x.Status == WebhookProcessingStatus.Processed || x.Status == WebhookProcessingStatus.Ignored)).ExecuteDeleteAsync(ct);

        // Messages of conversations closed long ago, except any message referenced by a report or held as evidence.
        var cutoff = now.AddDays(-o.ClosedConversationMessageDays);
        var removed = await db.Messages
            .Where(m => m.Conversation.Status == ConversationStatus.Closed && m.Conversation.ClosedAt < cutoff
                        && !db.Reports.Any(r => r.MessageId == m.Id) && !db.ReportEvidence.Any(e => e.MessageId == m.Id && e.RetainUntil > now)
                        && !db.Messages.Any(reply => reply.ReplyToMessageId == m.Id))
            .Take(5000).ExecuteDeleteAsync(ct);
        await db.ReportEvidence.Where(e => e.RetainUntil < now).ExecuteDeleteAsync(ct);
        logger.LogInformation("Data retention run complete ({Messages} expired messages removed)", removed);
    }
}
