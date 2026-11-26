using System.IO.Compression;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Application.Features.Matching;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Privacy;

public sealed record DataExportDto(Guid Id, DataExportStatus Status, DateTime RequestedAt, DateTime? CompletedAt, DateTime? ExpiresAt, string? DownloadUrl);
public sealed record AcceptTermsDto(string TermsVersion, string PrivacyVersion);
public sealed record ExportDownload(string StorageKey, string FileName);

public sealed class AcceptTermsValidator : AbstractValidator<AcceptTermsDto>
{
    public AcceptTermsValidator()
    {
        RuleFor(x => x.TermsVersion).NotEmpty().MaximumLength(20);
        RuleFor(x => x.PrivacyVersion).NotEmpty().MaximumLength(20);
    }
}

public interface IDataExportService
{
    Task<DataExportDto> RequestAsync(Guid userId, CancellationToken ct);
    Task<DataExportDto> GetAsync(Guid userId, Guid exportId, CancellationToken ct);
    Task<ExportDownload> GetDownloadAsync(Guid userId, Guid exportId, CancellationToken ct);
    /// <summary>Background job: builds the ZIP (JSON data + the user's own media files).</summary>
    Task GenerateAsync(Guid exportId, CancellationToken ct);
    Task<int> ExpireAsync(CancellationToken ct);
}

/// <summary>GDPR Art. 15/20 data export. One request per 24 hours; the archive is stored in the restricted Exports area and expires.</summary>
public sealed class DataExportService(
    IAppDbContext db,
    IStorageService storage,
    IUploadTempStore temp,
    IJobScheduler jobs,
    INotificationService notifications,
    IAuditLogger audit,
    TimeProvider clock,
    IOptions<PrivacyOptions> privacy,
    ILogger<DataExportService> logger) : IDataExportService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<DataExportDto> RequestAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var recent = await db.DataExportRequests.AsNoTracking()
            .Where(r => r.UserId == userId && r.RequestedAt > now.AddHours(-24) && r.Status != DataExportStatus.Failed)
            .OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync(ct);
        if (recent is not null) return ToDto(recent);

        var request = new DataExportRequests { UserId = userId, RequestedAt = now };
        db.DataExportRequests.Add(request);
        audit.Add(userId, "privacy.export_requested", "DataExportRequests", request.Id.ToString());
        await db.SaveChangesAsync(ct);
        jobs.Enqueue<IDataExportService>(s => s.GenerateAsync(request.Id, CancellationToken.None));
        return ToDto(request);
    }

    public async Task<DataExportDto> GetAsync(Guid userId, Guid exportId, CancellationToken ct) =>
        ToDto(await db.DataExportRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == exportId && r.UserId == userId, ct)
              ?? throw new NotFoundException("Export not found."));

    public async Task<ExportDownload> GetDownloadAsync(Guid userId, Guid exportId, CancellationToken ct)
    {
        var r = await db.DataExportRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == exportId && x.UserId == userId, ct)
                ?? throw new NotFoundException("Export not found.");
        if (r.Status != DataExportStatus.Ready || r.StorageKey is null || r.ExpiresAt <= clock.GetUtcNow().UtcDateTime)
            throw new BusinessRuleException("This export is not available.", ErrorCodes.NotFound);
        await audit.WriteAsync(userId, "privacy.export_downloaded", "DataExportRequests", exportId.ToString(), ct: ct);
        return new ExportDownload(r.StorageKey, $"ratispar-data-{r.RequestedAt:yyyyMMdd}.zip");
    }

    public async Task GenerateAsync(Guid exportId, CancellationToken ct)
    {
        var request = await db.DataExportRequests.FirstOrDefaultAsync(r => r.Id == exportId, ct);
        if (request is null || request.Status is DataExportStatus.Ready or DataExportStatus.Expired) return; // idempotent
        request.Status = DataExportStatus.Processing;
        await db.SaveChangesAsync(ct);

        var zipPath = temp.NewScratchPath(".zip");
        try
        {
            var userId = request.UserId;
            await using (var file = File.Create(zipPath))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                async Task Add(string name, object data) { await using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open(); await JsonSerializer.SerializeAsync(s, data, Json, ct); }

                await Add("account.json", await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new
                {
                    u.Id, u.UserName, u.Email, u.EmailConfirmed, u.PhoneNumber, u.PhoneNumberConfirmed, u.DisplayName, u.FirstName, u.LastName,
                    u.DateOfBirth, u.Gender, u.Bio, u.Occupation, u.Education, u.HeightCm, u.RelationshipGoal, u.Smoking, u.Drinking, u.Exercise,
                    u.Pets, u.FamilyPlans, u.AccountStatus, u.ProfileVisibility, u.IsIncognito, u.IsPhotoVerified, u.IsIdentityVerified, u.IsAgeVerified,
                    u.CreatedAt, u.LastActiveAt
                }).FirstAsync(ct));
                await Add("preferences.json", await db.UserPreferences.AsNoTracking().Where(p => p.UserId == userId)
                    .Select(p => new { p.MinAge, p.MaxAge, p.MaxDistanceKm, p.GlobalDiscovery, p.VerifiedOnly, p.RelationshipGoalFilter,
                        Genders = p.PreferredGenders.Select(g => g.Gender).ToList() }).FirstOrDefaultAsync(ct) ?? new object());
                await Add("settings.json", await db.UserSettings.AsNoTracking().Where(s => s.UserId == userId).FirstOrDefaultAsync(ct) ?? new object());
                await Add("location.json", await db.UserLocations.AsNoTracking().Where(l => l.UserId == userId)
                    .Select(l => new { Latitude = l.Point.Y, Longitude = l.Point.X, l.City, l.Country, l.CountryCode, l.UpdatedAt }).FirstOrDefaultAsync(ct) ?? new object());
                await Add("interests.json", await db.UsersInterests.AsNoTracking().Where(i => i.UserId == userId).Select(i => i.Interest.Name).ToListAsync(ct));
                await Add("languages.json", await db.UserLanguages.AsNoTracking().Where(i => i.UserId == userId).Select(i => i.Language.Name).ToListAsync(ct));
                await Add("prompts.json", await db.UserPromptAnswers.AsNoTracking().Where(p => p.UserId == userId)
                    .Select(p => new { Prompt = p.Prompt.Text, p.Answer }).ToListAsync(ct));
                await Add("consents.json", await db.UserConsents.AsNoTracking().Where(c => c.UserId == userId)
                    .Select(c => new { c.ConsentType, c.Version, c.Granted, c.RecordedAt, c.WithdrawnAt }).ToListAsync(ct));
                await Add("likes_sent.json", await db.Likes.AsNoTracking().Where(l => l.SenderId == userId)
                    .Select(l => new { l.ReceiverId, l.Type, l.CreatedAt }).ToListAsync(ct));
                await Add("matches.json", await db.Matches.AsNoTracking().Where(m => m.User1Id == userId || m.User2Id == userId)
                    .Select(m => new { m.Id, OtherUserId = m.User1Id == userId ? m.User2Id : m.User1Id, m.Status, m.MatchedAt, m.EndedAt }).ToListAsync(ct));
                await Add("blocks.json", await db.Blocks.AsNoTracking().Where(b => b.BlockerId == userId).Select(b => new { b.BlockedUserId, b.CreatedAt }).ToListAsync(ct));
                await Add("messages.json", await db.Messages.AsNoTracking()
                    .Where(m => m.Conversation.Participants.Any(p => p.UserId == userId) && m.DeletedForEveryoneAt == null)
                    .OrderBy(m => m.SentAt)
                    .Select(m => new { m.ConversationId, Sent = m.SenderId == userId, m.Type, m.Content, m.SentAt, m.EditedAt,
                        Attachments = m.Attachments.Select(a => a.MediaFileId).ToList() })
                    .ToListAsync(ct));
                await Add("notifications.json", await db.Notifications.AsNoTracking().Where(n => n.UserId == userId)
                    .Select(n => new { n.Type, n.Title, n.Message, n.CreatedAt, n.ReadAt }).ToListAsync(ct));
                await Add("sessions.json", await db.UserSessions.AsNoTracking().Where(s => s.UserId == userId)
                    .Select(s => new { s.DeviceName, s.Platform, s.IpAddress, s.CreatedAt, s.LastSeenAt, s.RevokedAt }).ToListAsync(ct));
                await Add("login_history.json", await db.UserLoginHistory.AsNoTracking().Where(l => l.UserId == userId)
                    .Select(l => new { l.Provider, l.Succeeded, l.FailureReason, l.IpAddress, l.CreatedAt }).ToListAsync(ct));
                await Add("subscriptions.json", await db.UserSubscriptions.AsNoTracking().Where(s => s.UserId == userId)
                    .Select(s => new { Plan = s.Plan.Name, s.Status, s.Provider, s.StartedAt, s.CurrentPeriodEnd, s.CancelledAt }).ToListAsync(ct));
                await Add("payments.json", await db.Payments.AsNoTracking().Where(p => p.UserId == userId)
                    .Select(p => new { p.Provider, p.Amount, p.Currency, p.Status, p.CreatedAt }).ToListAsync(ct));
                await Add("reports_filed.json", await db.Reports.AsNoTracking().Where(r => r.ReporterId == userId)
                    .Select(r => new { r.ReportedUserId, r.Reason, r.Description, r.Status, r.CreatedAt }).ToListAsync(ct));
                await Add("verifications.json", await db.UserVerifications.AsNoTracking().Where(v => v.UserId == userId)
                    .Select(v => new { v.Type, v.Status, v.SubmittedAt, v.ReviewedAt, v.ExpiresAt }).ToListAsync(ct));
                await Add("moderation.json", await db.ModerationActions.AsNoTracking().Where(a => a.TargetUserId == userId)
                    .Select(a => new { a.ActionType, a.Reason, a.CreatedAt, a.ExpiresAt }).ToListAsync(ct));

                var media = await db.MediaFiles.AsNoTracking().Where(m => m.OwnerId == userId && !m.StorageKey.StartsWith("purged/") && !m.StorageKey.StartsWith("temp/"))
                    .Select(m => new { m.Id, m.Purpose, m.Kind, m.ContentType, m.StorageKey, m.CreatedAt, m.Status }).ToListAsync(ct);
                await Add("media.json", media.Select(m => new { m.Id, m.Purpose, m.Kind, m.ContentType, m.CreatedAt, m.Status }));
                foreach (var m in media)
                {
                    await using var src = await storage.OpenReadAsync(m.StorageKey, ct);
                    if (src is null) continue;
                    await using var dst = zip.CreateEntry($"media/{m.Id:N}{Path.GetExtension(m.StorageKey)}", CompressionLevel.NoCompression).Open();
                    await src.CopyToAsync(dst, ct);
                }
            }

            var key = $"Exports/{request.UserId:N}/{request.Id:N}.zip";
            await storage.SaveFileAsync(key, zipPath, "application/zip", ct);
            var now = clock.GetUtcNow().UtcDateTime;
            request.Status = DataExportStatus.Ready;
            request.StorageKey = key;
            request.CompletedAt = now;
            request.ExpiresAt = now.AddDays(privacy.Value.DataExportLinkValidDays);
            await db.SaveChangesAsync(ct);
            await notifications.NotifyAsync(new NotificationRequest(request.UserId, NotificationType.SecurityAlert, "Your data export is ready",
                $"Your data export is ready to download until {request.ExpiresAt:yyyy-MM-dd}.",
                new Dictionary<string, string> { ["exportId"] = request.Id.ToString() }, DeduplicationKey: $"export:{request.Id:N}", Email: true), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Data export {ExportId} failed", exportId);
            request.Status = DataExportStatus.Failed;
            request.Error = "Export generation failed.";
            await db.SaveChangesAsync(CancellationToken.None);
            throw; // Hangfire retries
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
        }
    }

    public async Task<int> ExpireAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.DataExportRequests.Where(r => r.Status == DataExportStatus.Ready && r.ExpiresAt < now).Take(200).ToListAsync(ct);
        foreach (var r in due)
        {
            if (r.StorageKey is not null) await storage.DeleteAsync(r.StorageKey, ct);
            r.Status = DataExportStatus.Expired;
            r.StorageKey = null;
        }
        await db.SaveChangesAsync(ct);
        return due.Count;
    }

    private static DataExportDto ToDto(DataExportRequests r) => new(r.Id, r.Status, r.RequestedAt, r.CompletedAt, r.ExpiresAt,
        r.Status == DataExportStatus.Ready ? $"/api/v1/users/me/export/{r.Id}/download" : null);
}

public interface IAccountDeletionService
{
    /// <summary>Background job: permanently deletes/anonymises accounts whose grace period has ended.</summary>
    Task<int> ProcessDueAsync(CancellationToken ct);
}

/// <summary>
/// Erasure (GDPR Art. 17) after the grace period. Personal data and content are deleted; the user row is kept in anonymised form so
/// records with a legal retention duty (payments, consent proof, moderation decisions and report evidence) stay consistent.
/// </summary>
public sealed class AccountDeletionService(
    IAppDbContext db,
    UserManager<Users> userManager,
    IAuthService auth,
    IMatchService matches,
    IAuditLogger audit,
    TimeProvider clock,
    ILogger<AccountDeletionService> logger) : IAccountDeletionService
{
    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.AccountDeletionRequests.Where(r => r.Status == DeletionRequestStatus.Pending && r.ScheduledFor <= now)
            .Select(r => new { r.Id, r.UserId }).Take(25).ToListAsync(ct);
        foreach (var r in due)
        {
            try
            {
                await DeleteUserAsync(r.UserId, ct);
                await db.AccountDeletionRequests.Where(x => x.Id == r.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DeletionRequestStatus.Completed).SetProperty(x => x.CompletedAt, now), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Account deletion failed for request {RequestId}", r.Id);
            }
        }
        return due.Count;
    }

    private async Task DeleteUserAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await auth.RevokeAllSessionsAsync(userId, "account_deleted", null, ct);

        var partners = await db.Matches.Where(m => (m.User1Id == userId || m.User2Id == userId) && m.Status == MatchStatus.Active)
            .Select(m => m.User1Id == userId ? m.User2Id : m.User1Id).ToListAsync(ct);
        foreach (var p in partners) await matches.EndMatchAsync(userId, p, MatchStatus.Closed, userId, "account_deleted", ct);

        // Content: messages lose their text (report evidence keeps its own snapshots); own media is queued for purge.
        await db.Messages.Where(m => m.SenderId == userId && m.DeletedForEveryoneAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Content, (string?)null).SetProperty(m => m.DeletedForEveryoneAt, now).SetProperty(m => m.UpdatedAt, now), ct);
        await db.MessageAttachments.Where(a => a.Message.SenderId == userId).ExecuteDeleteAsync(ct);
        await db.MessageReactions.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);
        await db.MediaFiles.Where(m => m.OwnerId == userId && m.Status != MediaStatus.Deleted)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MediaStatus.Deleted).SetProperty(m => m.DeletedAt, now), ct);

        // Profile and activity data.
        await db.ProfileMedia.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UsersInterests.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserLanguages.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserPromptAnswers.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserLocations.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.PreferredGenders.Where(x => x.UserPreferences.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserPreferences.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.Likes.Where(x => x.SenderId == userId || x.ReceiverId == userId).ExecuteDeleteAsync(ct);
        await db.Favorites.Where(x => x.UserId == userId || x.FavoriteUserId == userId).ExecuteDeleteAsync(ct);
        await db.ProfileViews.Where(x => x.ViewerId == userId || x.ViewedUserId == userId).ExecuteDeleteAsync(ct);
        await db.Blocks.Where(x => x.BlockerId == userId).ExecuteDeleteAsync(ct);
        await db.Notifications.IgnoreQueryFilters().Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserDevices.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserLoginHistory.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserDailyUsage.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserBoosts.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserVerifications.Where(x => x.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.EvidenceMediaFileId, (Guid?)null).SetProperty(v => v.UserNotes, (string?)null), ct);

        // Anonymise the account row (kept for referential integrity of retained records).
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null) return;
        foreach (var login in await userManager.GetLoginsAsync(user))
            await userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
        var roles = await userManager.GetRolesAsync(user);
        if (roles.Count > 0) await userManager.RemoveFromRolesAsync(user, roles);

        var anon = userId.ToString("N");
        user.UserName = $"deleted_{anon[..20]}";
        user.Email = $"deleted-{anon}@deleted.invalid";
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.TwoFactorEnabled = false;
        user.DisplayName = "Deleted member";
        user.FirstName = "Deleted";
        user.LastName = null;
        user.Bio = user.Occupation = user.Education = null;
        user.HeightCm = null;
        user.DateOfBirth = new DateOnly(1900, 1, 1);
        user.Gender = Gender.Unspecified;
        user.AccountStatus = AccountStatus.Deleted;
        user.ProfileVisibility = ProfileVisibility.Hidden;
        user.IsPhotoVerified = user.IsIdentityVerified = user.IsAgeVerified = false;
        user.DeletedAt = now;
        await userManager.UpdateNormalizedUserNameAsync(user);
        await userManager.UpdateNormalizedEmailAsync(user);
        await userManager.UpdateSecurityStampAsync(user);
        await userManager.UpdateAsync(user);
        await audit.WriteAsync(null, "privacy.account_erased", "Users", userId.ToString(), ct: ct);
    }
}

public interface ITermsService
{
    Task AcceptAsync(Guid userId, AcceptTermsDto dto, RequestContext ctx, CancellationToken ct);
}

public sealed class TermsService(IAppDbContext db, IOptions<AuthOptions> auth, TimeProvider clock) : ITermsService
{
    public async Task AcceptAsync(Guid userId, AcceptTermsDto dto, RequestContext ctx, CancellationToken ct)
    {
        var o = auth.Value;
        if (dto.TermsVersion != o.CurrentTermsVersion || dto.PrivacyVersion != o.CurrentPrivacyVersion)
            throw new RequestValidationException("termsVersion", $"Accept the current versions (terms {o.CurrentTermsVersion}, privacy {o.CurrentPrivacyVersion}).");
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var (type, version) in new[] { (ConsentType.TermsOfService, dto.TermsVersion), (ConsentType.PrivacyPolicy, dto.PrivacyVersion) })
            db.UserConsents.Add(new UserConsents
            {
                UserId = userId, ConsentType = type, Version = version, Granted = true, RecordedAt = now,
                IpAddress = ctx.IpAddress is { Length: > 45 } ip ? ip[..45] : ctx.IpAddress,
                UserAgent = ctx.UserAgent is { Length: > 512 } ua ? ua[..512] : ctx.UserAgent
            });
        await db.SaveChangesAsync(ct);
    }
}
