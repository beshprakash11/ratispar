using System.Data;
using Microsoft.EntityFrameworkCore;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Abstractions;

/// <summary>
/// Application-facing unit of work. Services query DbSets directly (with projections / AsNoTracking)
/// instead of going through generic repositories, which would only re-wrap EF Core.
/// </summary>
public interface IAppDbContext
{
    DbSet<Users> Users { get; }
    DbSet<Roles> Roles { get; }
    DbSet<Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>> UserRoles { get; }
    DbSet<UserSessions> UserSessions { get; }
    DbSet<RefreshTokens> RefreshTokens { get; }
    DbSet<UserDevices> UserDevices { get; }
    DbSet<UserSettings> UserSettings { get; }
    DbSet<UserVerifications> UserVerifications { get; }
    DbSet<UserConsents> UserConsents { get; }
    DbSet<UserLoginHistory> UserLoginHistory { get; }
    DbSet<AccountDeletionRequests> AccountDeletionRequests { get; }
    DbSet<DataExportRequests> DataExportRequests { get; }

    DbSet<UserPreferences> UserPreferences { get; }
    DbSet<PreferredGenders> PreferredGenders { get; }
    DbSet<UserLocations> UserLocations { get; }
    DbSet<Interests> Interests { get; }
    DbSet<UsersInterests> UsersInterests { get; }
    DbSet<Languages> Languages { get; }
    DbSet<UserLanguages> UserLanguages { get; }
    DbSet<ProfilePrompts> ProfilePrompts { get; }
    DbSet<UserPromptAnswers> UserPromptAnswers { get; }
    DbSet<ProfileMedia> ProfileMedia { get; }
    DbSet<ProfileViews> ProfileViews { get; }
    DbSet<Favorites> Favorites { get; }

    DbSet<Likes> Likes { get; }
    DbSet<Matches> Matches { get; }
    DbSet<Blocks> Blocks { get; }
    DbSet<UserBoosts> UserBoosts { get; }
    DbSet<MatchFeedback> MatchFeedback { get; }
    DbSet<UserDailyUsage> UserDailyUsage { get; }
    DbSet<UserEntitlements> UserEntitlements { get; }

    DbSet<Conversations> Conversations { get; }
    DbSet<ConversationParticipants> ConversationParticipants { get; }
    DbSet<Messages> Messages { get; }
    DbSet<MessageAttachments> MessageAttachments { get; }
    DbSet<MessageReceipts> MessageReceipts { get; }
    DbSet<MessageReactions> MessageReactions { get; }
    DbSet<MessageUserStates> MessageUserStates { get; }
    DbSet<CallSessions> CallSessions { get; }

    DbSet<MediaFiles> MediaFiles { get; }
    DbSet<MediaUploadSessions> MediaUploadSessions { get; }
    DbSet<MediaVariants> MediaVariants { get; }
    DbSet<MediaModerationResults> MediaModerationResults { get; }

    DbSet<Notifications> Notifications { get; }
    DbSet<NotificationPreferences> NotificationPreferences { get; }
    DbSet<NotificationDeliveries> NotificationDeliveries { get; }

    DbSet<Reports> Reports { get; }
    DbSet<ReportEvidence> ReportEvidence { get; }
    DbSet<ModerationActions> ModerationActions { get; }
    DbSet<ModerationAppeals> ModerationAppeals { get; }
    DbSet<UserBans> UserBans { get; }
    DbSet<AuditLogs> AuditLogs { get; }

    DbSet<SubscriptionPlans> SubscriptionPlans { get; }
    DbSet<PlanFeatures> PlanFeatures { get; }
    DbSet<UserSubscriptions> UserSubscriptions { get; }
    DbSet<Payments> Payments { get; }
    DbSet<PaymentWebhookEvents> PaymentWebhookEvents { get; }

    DbSet<SystemSettings> SystemSettings { get; }
    DbSet<FeatureFlags> FeatureFlags { get; }
    DbSet<OutboxMessages> OutboxMessages { get; }
    DbSet<IdempotencyRecords> IdempotencyRecords { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// True on the SQLite development/test provider. Queries that need SQL Server features (geography distance,
    /// DATEDIFF) use <see cref="Common.AppDbFunctions"/> instead when this is set.
    /// </summary>
    bool IsSqlite { get; }

    /// <summary>
    /// Runs <paramref name="operation"/> in a database transaction inside the provider's execution strategy
    /// (so transient-fault retries replay the whole unit). The change tracker is cleared before each attempt.
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes an exclusive, transaction-scoped application lock (SQL Server sp_getapplock; on SQLite the transaction
    /// already holds the database write lock, so nothing more is needed). Must be called inside
    /// <see cref="ExecuteInTransactionAsync{T}"/>. Used to serialise operations on the same user pair (e.g. reciprocal likes).
    /// </summary>
    Task AcquireTransactionLockAsync(string resource, CancellationToken cancellationToken = default);

    /// <summary>True when the exception is a unique-constraint/index violation.</summary>
    bool IsUniqueViolation(Exception exception);
}
