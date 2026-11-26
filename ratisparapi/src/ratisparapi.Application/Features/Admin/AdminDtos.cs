using FluentValidation;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Admin;

public sealed record DashboardDto(
    int TotalUsers, int ActiveUsers24h, int ActiveUsers7d, int NewRegistrations24h, int NewRegistrations7d, int NewRegistrations30d,
    int ActiveMatches, int MessagesLast24h, IReadOnlyDictionary<string, int> ActiveSubscriptionsByPlan, long StorageUsedBytes,
    IReadOnlyDictionary<string, int> MediaByStatus, int OpenReports, int PendingVerifications, int PendingMediaReviews, int PendingAppeals,
    int FailedOutboxMessages);

public sealed record AdminUserQuery(string? Q, AccountStatus? Status, string? Cursor, int? Limit);
public sealed record AdminUserListItemDto(Guid Id, string UserName, string Email, string DisplayName, AccountStatus AccountStatus, bool EmailConfirmed,
    DateTime CreatedAt, DateTime LastActiveAt, int OpenReports);
public sealed record AdminUserDetailDto(Guid Id, string UserName, string Email, bool EmailConfirmed, string? PhoneNumber, string DisplayName,
    DateOnly DateOfBirth, Gender Gender, AccountStatus AccountStatus, DateTime? SuspendedUntil, bool AgeVerificationRequired,
    bool IsPhotoVerified, bool IsIdentityVerified, bool IsAgeVerified, IReadOnlyList<string> Roles, bool MfaEnabled, DateTime CreatedAt, DateTime LastActiveAt,
    int ActiveMatches, int ReportsAgainst, int ReportsFiled, string? CurrentPlan, IReadOnlyList<AdminModerationEntryDto> ModerationHistory);
public sealed record AdminModerationEntryDto(Guid Id, ModerationActionType Type, string Reason, Guid ModeratorId, DateTime CreatedAt, DateTime? ExpiresAt);

public sealed record SuspendUserDto(DateTime? Until, string Reason);
public sealed record ReasonDto(string Reason);
public sealed record SetRolesDto(List<string> Roles);
public sealed record GrantEntitlementDto(string FeatureKey, int? Limit, DateTime? EndsAt, string? Notes);

public enum ReportAction { None = 0, Warn = 1, Suspend = 2, Ban = 3, RemoveMessage = 4 }
public sealed record ReportQuery(ReportStatus? Status, ReportReason? Reason, string? Cursor, int? Limit);
public sealed record AdminReportListItemDto(Guid Id, Guid ReporterId, Guid ReportedUserId, string ReportedDisplayName, ReportReason Reason,
    ReportStatus Status, DateTime CreatedAt, Guid? AssignedModeratorId, int PriorReportsAgainstUser);
public sealed record ReportEvidenceDto(Guid Id, Guid? MessageId, string? SnapshotText, Guid? MediaId, string? MediaUrl, DateTime RetainUntil);
public sealed record AdminReportDetailDto(Guid Id, Guid ReporterId, Guid ReportedUserId, ReportReason Reason, string? Description, ReportStatus Status,
    DateTime CreatedAt, DateTime? ResolvedAt, string? ResolutionNotes, Guid? AssignedModeratorId, IReadOnlyList<ReportEvidenceDto> Evidence);
public sealed record UpdateReportDto(ReportStatus? Status, string? ResolutionNotes, bool AssignToMe, ReportAction Action, DateTime? SuspendUntil);

public sealed record PendingMediaDto(Guid Id, Guid OwnerId, MediaPurpose Purpose, MediaKind Kind, DateTime CreatedAt, string? Url, string? ThumbnailUrl);
public sealed record ApproveMediaDto(string? Notes);

public enum VerificationDecision { UnderReview = 0, Approve = 1, Reject = 2 }
public sealed record AdminVerificationDto(Guid Id, Guid UserId, string DisplayName, VerificationType Type, VerificationStatus Status,
    DateTime SubmittedAt, string? UserNotes, string? EvidenceUrl, DateTime? ReviewedAt);
public sealed record UpdateVerificationDto(VerificationDecision Decision, string? Reason);

public sealed record AdminAppealDto(Guid Id, Guid UserId, Guid ModerationActionId, ModerationActionType ActionType, string ActionReason, string Message,
    AppealStatus Status, DateTime CreatedAt);
public sealed record ReviewAppealDto(bool Grant, string? Notes);

public sealed record AdminSubscriptionDto(Guid Id, Guid UserId, string PlanCode, SubscriptionStatus Status, PaymentProvider Provider,
    DateTime StartedAt, DateTime CurrentPeriodEnd, bool AutoRenew);
public sealed record AdminPaymentDto(Guid Id, Guid UserId, PaymentProvider Provider, string ExternalPaymentId, decimal Amount, string Currency,
    PaymentStatus Status, DateTime CreatedAt);
public sealed record AdminListQuery(string? Cursor, int? Limit, Guid? UserId);

public sealed record PlanFeatureInputDto(string FeatureKey, bool IsEnabled, int? Limit);
public sealed record UpsertPlanDto(string Code, string Name, string? Description, int Rank, decimal PriceAmount, string Currency, int BillingPeriodMonths,
    bool IsDefault, bool IsActive, string? AppleProductId, string? GoogleProductId, string? StripePriceId, List<PlanFeatureInputDto> Features);

public sealed record UpsertInterestDto(string Name, string? Category, string? Emoji, bool IsActive, int SortOrder);
public sealed record UpsertPromptDto(string Text, string? Category, bool IsActive, int SortOrder);
public sealed record AdminInterestDto(Guid Id, string Name, string? Category, string? Emoji, bool IsActive, int SortOrder);
public sealed record AdminPromptDto(Guid Id, string Text, string? Category, bool IsActive, int SortOrder);

public sealed record SystemSettingDto(string Key, string Value, string? Description);
public sealed record FeatureFlagDto(string Key, bool IsEnabled, string? Description);
public sealed record AdminSettingsDto(IReadOnlyList<SystemSettingDto> Settings, IReadOnlyList<FeatureFlagDto> FeatureFlags);
public sealed record UpdateSettingsDto(List<SystemSettingDto>? Settings, List<FeatureFlagDto>? FeatureFlags);

public sealed record AnnouncementDto(string Title, string Message, bool SendEmail, bool SendPush);
public sealed record AuditLogQuery(Guid? ActorUserId, string? Action, string? EntityType, string? EntityId, DateTime? From, DateTime? To, string? Cursor, int? Limit);
public sealed record AuditLogDto(Guid Id, Guid? ActorUserId, string Action, string? EntityType, string? EntityId, string? DetailsJson, string? IpAddress,
    string? CorrelationId, DateTime CreatedAt);

public sealed class SuspendUserValidator : AbstractValidator<SuspendUserDto>
{
    public SuspendUserValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000);
}

public sealed class ReasonValidator : AbstractValidator<ReasonDto>
{
    public ReasonValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000);
}

public sealed class UpdateReportValidator : AbstractValidator<UpdateReportDto>
{
    public UpdateReportValidator()
    {
        RuleFor(x => x.ResolutionNotes).MaximumLength(2000);
        RuleFor(x => x.Action).IsInEnum();
        RuleFor(x => x.ResolutionNotes).NotEmpty().When(x => x.Action != ReportAction.None).WithMessage("Explain the action taken.");
    }
}

public sealed class UpsertPlanValidator : AbstractValidator<UpsertPlanDto>
{
    public UpsertPlanValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[a-z0-9_-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.PriceAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Currency).NotEmpty().Length(3);
        RuleFor(x => x.BillingPeriodMonths).InclusiveBetween(1, 36);
        RuleFor(x => x.Features).NotNull().Must(f => f.Select(x => x.FeatureKey).Distinct().Count() == f.Count).WithMessage("Feature keys must be distinct.");
        RuleForEach(x => x.Features).ChildRules(f =>
        {
            f.RuleFor(x => x.FeatureKey).NotEmpty().MaximumLength(50);
            f.RuleFor(x => x.Limit).GreaterThanOrEqualTo(0).When(x => x.Limit.HasValue);
        });
    }
}

public sealed class UpsertInterestValidator : AbstractValidator<UpsertInterestDto>
{
    public UpsertInterestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Category).MaximumLength(50);
        RuleFor(x => x.Emoji).MaximumLength(16);
    }
}

public sealed class UpsertPromptValidator : AbstractValidator<UpsertPromptDto>
{
    public UpsertPromptValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category).MaximumLength(50);
    }
}

public sealed class AnnouncementValidator : AbstractValidator<AnnouncementDto>
{
    public AnnouncementValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Message).NotEmpty().MaximumLength(500);
    }
}

public sealed class GrantEntitlementValidator : AbstractValidator<GrantEntitlementDto>
{
    public GrantEntitlementValidator()
    {
        RuleFor(x => x.FeatureKey).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Limit).GreaterThanOrEqualTo(0).When(x => x.Limit.HasValue);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}
