using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Admin;

public interface IAdminSystemService
{
    Task<DashboardDto> GetDashboardAsync(CancellationToken ct);
    Task<CursorPage<AdminSubscriptionDto>> ListSubscriptionsAsync(AdminListQuery query, CancellationToken ct);
    Task<CursorPage<AdminPaymentDto>> ListPaymentsAsync(AdminListQuery query, CancellationToken ct);
    Task<IReadOnlyList<Billing.SubscriptionPlanDto>> ListPlansAsync(CancellationToken ct);
    Task<Guid> UpsertPlanAsync(Guid adminId, Guid? planId, UpsertPlanDto dto, CancellationToken ct);
    Task<IReadOnlyList<AdminInterestDto>> ListInterestsAsync(CancellationToken ct);
    Task<AdminInterestDto> UpsertInterestAsync(Guid adminId, Guid? id, UpsertInterestDto dto, CancellationToken ct);
    Task<IReadOnlyList<AdminPromptDto>> ListPromptsAsync(CancellationToken ct);
    Task<AdminPromptDto> UpsertPromptAsync(Guid adminId, Guid? id, UpsertPromptDto dto, CancellationToken ct);
    Task<AdminSettingsDto> GetSettingsAsync(CancellationToken ct);
    Task<AdminSettingsDto> UpdateSettingsAsync(Guid adminId, UpdateSettingsDto dto, CancellationToken ct);
    Task<string> QueueAnnouncementAsync(Guid adminId, AnnouncementDto dto, CancellationToken ct);
    /// <summary>Background job: delivers an announcement to all active members in batches.</summary>
    Task SendAnnouncementAsync(Guid adminId, string title, string message, bool sendEmail, bool sendPush, string announcementKey, CancellationToken ct);
    Task<CursorPage<AuditLogDto>> ListAuditLogsAsync(AuditLogQuery query, CancellationToken ct);
}

public sealed class AdminSystemService(
    IAppDbContext db,
    ICatalogService catalog,
    INotificationService notifications,
    IJobScheduler jobs,
    IAuditLogger audit,
    IMemoryCache cache,
    TimeProvider clock) : IAdminSystemService
{
    private static readonly SubscriptionStatus[] Live = [SubscriptionStatus.Active, SubscriptionStatus.Cancelled, SubscriptionStatus.GracePeriod];

    public async Task<DashboardDto> GetDashboardAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var users = db.Users.AsNoTracking().Where(u => u.AccountStatus != AccountStatus.Deleted);
        var byPlan = await db.UserSubscriptions.AsNoTracking().Where(s => Live.Contains(s.Status) && s.CurrentPeriodEnd > now)
            .GroupBy(s => s.Plan.Code).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var mediaByStatus = await db.MediaFiles.IgnoreQueryFilters().AsNoTracking().GroupBy(m => m.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key.ToString(), x => x.Count, ct);
        var storage = await db.MediaFiles.AsNoTracking().SumAsync(m => (long?)m.SizeBytes, ct) ?? 0;
        storage += await db.MediaVariants.AsNoTracking().SumAsync(v => (long?)v.SizeBytes, ct) ?? 0;

        return new DashboardDto(
            await users.CountAsync(ct),
            await users.CountAsync(u => u.LastActiveAt > now.AddDays(-1), ct),
            await users.CountAsync(u => u.LastActiveAt > now.AddDays(-7), ct),
            await users.CountAsync(u => u.CreatedAt > now.AddDays(-1), ct),
            await users.CountAsync(u => u.CreatedAt > now.AddDays(-7), ct),
            await users.CountAsync(u => u.CreatedAt > now.AddDays(-30), ct),
            await db.Matches.CountAsync(m => m.Status == MatchStatus.Active, ct),
            await db.Messages.CountAsync(m => m.SentAt > now.AddDays(-1), ct),
            byPlan, storage, mediaByStatus,
            await db.Reports.CountAsync(r => r.Status == ReportStatus.Open || r.Status == ReportStatus.UnderReview, ct),
            await db.UserVerifications.CountAsync(v => v.Status == VerificationStatus.Pending || v.Status == VerificationStatus.UnderReview, ct),
            await db.MediaFiles.CountAsync(m => m.Status == MediaStatus.PendingModeration, ct),
            await db.ModerationAppeals.CountAsync(a => a.Status == AppealStatus.Pending, ct),
            await db.OutboxMessages.CountAsync(o => o.Status == OutboxStatus.Failed, ct));
    }

    public async Task<CursorPage<AdminSubscriptionDto>> ListSubscriptionsAsync(AdminListQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.UserSubscriptions.AsNoTracking().AsQueryable();
        if (query.UserId is { } uid) q = q.Where(s => s.UserId == uid);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(s => s.CreatedAt < ts || (s.CreatedAt == ts && !ties.Contains(s.Id)));
        }
        var rows = await q.OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id)
            .Select(s => new { Dto = new AdminSubscriptionDto(s.Id, s.UserId, s.Plan.Code, s.Status, s.Provider, s.StartedAt, s.CurrentPeriodEnd, s.AutoRenew), s.CreatedAt })
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<AdminSubscriptionDto>(rows.Select(r => r.Dto).ToList(), TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Dto.Id, cursor), hasMore);
    }

    public async Task<CursorPage<AdminPaymentDto>> ListPaymentsAsync(AdminListQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.Payments.AsNoTracking().AsQueryable();
        if (query.UserId is { } uid) q = q.Where(p => p.UserId == uid);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(p => p.CreatedAt < ts || (p.CreatedAt == ts && !ties.Contains(p.Id)));
        }
        var rows = await q.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new AdminPaymentDto(p.Id, p.UserId, p.Provider, p.ExternalPaymentId, p.Amount, p.Currency, p.Status, p.CreatedAt))
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<AdminPaymentDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<IReadOnlyList<Billing.SubscriptionPlanDto>> ListPlansAsync(CancellationToken ct) =>
        await db.SubscriptionPlans.AsNoTracking().OrderBy(p => p.Rank)
            .Select(p => new Billing.SubscriptionPlanDto(p.Id, p.Code, p.Name, p.Description, p.Rank, p.PriceAmount, p.Currency, p.BillingPeriodMonths,
                p.IsDefault, p.AppleProductId, p.GoogleProductId, p.StripePriceId != null,
                p.Features.OrderBy(f => f.FeatureKey).Select(f => new Billing.PlanFeatureDto(f.FeatureKey, f.IsEnabled, f.Limit)).ToList()))
            .ToListAsync(ct);

    public async Task<Guid> UpsertPlanAsync(Guid adminId, Guid? planId, UpsertPlanDto dto, CancellationToken ct)
    {
        var plan = planId is null ? null : await db.SubscriptionPlans.Include(p => p.Features).FirstOrDefaultAsync(p => p.Id == planId, ct)
                                           ?? throw new NotFoundException("Plan not found.");
        if (await db.SubscriptionPlans.AnyAsync(p => p.Code == dto.Code && p.Id != (planId ?? Guid.Empty), ct))
            throw new ConflictException("A plan with this code already exists.");
        if (dto.IsDefault)
            await db.SubscriptionPlans.Where(p => p.IsDefault && p.Id != (planId ?? Guid.Empty)).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsDefault, false), ct);

        if (plan is null)
        {
            plan = new SubscriptionPlans();
            db.SubscriptionPlans.Add(plan);
        }
        plan.Code = dto.Code;
        plan.Name = dto.Name;
        plan.Description = dto.Description;
        plan.Rank = dto.Rank;
        plan.PriceAmount = dto.PriceAmount;
        plan.Currency = dto.Currency.ToUpperInvariant();
        plan.BillingPeriodMonths = dto.BillingPeriodMonths;
        plan.IsDefault = dto.IsDefault;
        plan.IsActive = dto.IsActive;
        plan.AppleProductId = string.IsNullOrWhiteSpace(dto.AppleProductId) ? null : dto.AppleProductId;
        plan.GoogleProductId = string.IsNullOrWhiteSpace(dto.GoogleProductId) ? null : dto.GoogleProductId;
        plan.StripePriceId = string.IsNullOrWhiteSpace(dto.StripePriceId) ? null : dto.StripePriceId;

        foreach (var f in plan.Features.Where(f => dto.Features.All(d => d.FeatureKey != f.FeatureKey)).ToList()) db.PlanFeatures.Remove(f);
        foreach (var d in dto.Features)
        {
            var f = plan.Features.FirstOrDefault(x => x.FeatureKey == d.FeatureKey);
            if (f is null) plan.Features.Add(f = new PlanFeatures { FeatureKey = d.FeatureKey });
            f.IsEnabled = d.IsEnabled;
            f.Limit = d.Limit;
        }
        audit.Add(adminId, planId is null ? "admin.plan_created" : "admin.plan_updated", "SubscriptionPlans", plan.Id.ToString(), dto);
        await db.SaveChangesAsync(ct);
        return plan.Id; // entitlement caches expire within 60 seconds
    }

    public async Task<IReadOnlyList<AdminInterestDto>> ListInterestsAsync(CancellationToken ct) =>
        await db.Interests.AsNoTracking().OrderBy(i => i.SortOrder).Select(i => new AdminInterestDto(i.Id, i.Name, i.Category, i.Emoji, i.IsActive, i.SortOrder)).ToListAsync(ct);

    public async Task<AdminInterestDto> UpsertInterestAsync(Guid adminId, Guid? id, UpsertInterestDto dto, CancellationToken ct)
    {
        if (await db.Interests.AnyAsync(i => i.Name == dto.Name && i.Id != (id ?? Guid.Empty), ct)) throw new ConflictException("This interest already exists.");
        var item = id is null ? null : await db.Interests.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Interest not found.");
        if (item is null) db.Interests.Add(item = new Interests());
        item.Name = dto.Name.Trim();
        item.Category = dto.Category;
        item.Emoji = dto.Emoji;
        item.IsActive = dto.IsActive; // deactivate rather than delete: existing profiles keep referential integrity
        item.SortOrder = dto.SortOrder;
        audit.Add(adminId, "admin.interest_saved", "Interests", item.Id.ToString(), dto);
        await db.SaveChangesAsync(ct);
        catalog.InvalidateAll();
        return new AdminInterestDto(item.Id, item.Name, item.Category, item.Emoji, item.IsActive, item.SortOrder);
    }

    public async Task<IReadOnlyList<AdminPromptDto>> ListPromptsAsync(CancellationToken ct) =>
        await db.ProfilePrompts.AsNoTracking().OrderBy(p => p.SortOrder).Select(p => new AdminPromptDto(p.Id, p.Text, p.Category, p.IsActive, p.SortOrder)).ToListAsync(ct);

    public async Task<AdminPromptDto> UpsertPromptAsync(Guid adminId, Guid? id, UpsertPromptDto dto, CancellationToken ct)
    {
        if (await db.ProfilePrompts.AnyAsync(p => p.Text == dto.Text && p.Id != (id ?? Guid.Empty), ct)) throw new ConflictException("This prompt already exists.");
        var item = id is null ? null : await db.ProfilePrompts.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Prompt not found.");
        if (item is null) db.ProfilePrompts.Add(item = new ProfilePrompts());
        item.Text = dto.Text.Trim();
        item.Category = dto.Category;
        item.IsActive = dto.IsActive;
        item.SortOrder = dto.SortOrder;
        audit.Add(adminId, "admin.prompt_saved", "ProfilePrompts", item.Id.ToString(), dto);
        await db.SaveChangesAsync(ct);
        catalog.InvalidateAll();
        return new AdminPromptDto(item.Id, item.Text, item.Category, item.IsActive, item.SortOrder);
    }

    public async Task<AdminSettingsDto> GetSettingsAsync(CancellationToken ct) => new(
        await db.SystemSettings.AsNoTracking().OrderBy(s => s.Key).Select(s => new SystemSettingDto(s.Key, s.Value, s.Description)).ToListAsync(ct),
        await db.FeatureFlags.AsNoTracking().OrderBy(f => f.Key).Select(f => new FeatureFlagDto(f.Key, f.IsEnabled, f.Description)).ToListAsync(ct));

    public async Task<AdminSettingsDto> UpdateSettingsAsync(Guid adminId, UpdateSettingsDto dto, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var s in dto.Settings ?? [])
        {
            if (string.IsNullOrWhiteSpace(s.Key) || s.Key.Length > 100 || s.Value.Length > 4000) throw new RequestValidationException("settings", "Invalid setting.");
            var row = await db.SystemSettings.FirstOrDefaultAsync(x => x.Key == s.Key, ct);
            if (row is null) db.SystemSettings.Add(row = new SystemSettings { Key = s.Key });
            row.Value = s.Value;
            row.Description = s.Description ?? row.Description;
            row.UpdatedAt = now;
            row.UpdatedById = adminId;
        }
        foreach (var f in dto.FeatureFlags ?? [])
        {
            if (string.IsNullOrWhiteSpace(f.Key) || f.Key.Length > 100) throw new RequestValidationException("featureFlags", "Invalid flag.");
            var row = await db.FeatureFlags.FirstOrDefaultAsync(x => x.Key == f.Key, ct);
            if (row is null) db.FeatureFlags.Add(row = new FeatureFlags { Key = f.Key });
            row.IsEnabled = f.IsEnabled;
            row.Description = f.Description ?? row.Description;
            row.UpdatedAt = now;
            row.UpdatedById = adminId;
        }
        audit.Add(adminId, "admin.settings_updated", details: dto);
        await db.SaveChangesAsync(ct);
        return await GetSettingsAsync(ct);
    }

    public async Task<string> QueueAnnouncementAsync(Guid adminId, AnnouncementDto dto, CancellationToken ct)
    {
        var key = Guid.NewGuid().ToString("N");
        await audit.WriteAsync(adminId, "admin.announcement_queued", details: new { dto.Title, dto.SendEmail, dto.SendPush, key }, ct: ct);
        return jobs.Enqueue<IAdminSystemService>(s => s.SendAnnouncementAsync(adminId, dto.Title, dto.Message, dto.SendEmail, dto.SendPush, key, CancellationToken.None));
    }

    public async Task SendAnnouncementAsync(Guid adminId, string title, string message, bool sendEmail, bool sendPush, string announcementKey, CancellationToken ct)
    {
        // Idempotent: the dedup key per user means a retried job never notifies anyone twice.
        const int batchSize = 500;
        for (var offset = 0; ; offset += batchSize)
        {
            var batch = await db.Users.AsNoTracking().Where(u => u.AccountStatus == AccountStatus.Active)
                .OrderBy(u => u.CreatedAt).ThenBy(u => u.Id).Skip(offset).Take(batchSize).Select(u => u.Id).ToListAsync(ct);
            foreach (var userId in batch)
                await notifications.NotifyAsync(new NotificationRequest(userId, NotificationType.SystemAnnouncement, title, message,
                    DeduplicationKey: $"announcement:{announcementKey}", Push: sendPush, Email: sendEmail), ct);
            if (batch.Count < batchSize) break;
        }
        await audit.WriteAsync(adminId, "admin.announcement_sent", details: new { announcementKey }, ct: ct);
    }

    public async Task<CursorPage<AuditLogDto>> ListAuditLogsAsync(AuditLogQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = db.AuditLogs.AsNoTracking().AsQueryable();
        if (query.ActorUserId is { } actor) q = q.Where(a => a.ActorUserId == actor);
        if (!string.IsNullOrWhiteSpace(query.Action)) q = q.Where(a => a.Action.StartsWith(query.Action));
        if (!string.IsNullOrWhiteSpace(query.EntityType)) q = q.Where(a => a.EntityType == query.EntityType);
        if (!string.IsNullOrWhiteSpace(query.EntityId)) q = q.Where(a => a.EntityId == query.EntityId);
        if (query.From is { } from) q = q.Where(a => a.CreatedAt >= from.ToUniversalTime());
        if (query.To is { } to) q = q.Where(a => a.CreatedAt <= to.ToUniversalTime());
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(a => a.CreatedAt < ts || (a.CreatedAt == ts && !ties.Contains(a.Id)));
        }
        var rows = await q.OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new AuditLogDto(a.Id, a.ActorUserId, a.Action, a.EntityType, a.EntityId, a.DetailsJson, a.IpAddress, a.CorrelationId, a.CreatedAt))
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<AuditLogDto>(rows, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }
}
