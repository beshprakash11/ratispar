using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Profiles;

public sealed record InterestDto(Guid Id, string Name, string? Category, string? Emoji);
public sealed record LanguageDto(Guid Id, string Code, string Name);
public sealed record ProfilePromptDto(Guid Id, string Text, string? Category);
public sealed record PromptAnswerDto(Guid PromptId, string Prompt, string Answer, int SortOrder);

/// <summary>Media URLs are API routes; access is authorised on every request. Physical paths are never exposed.</summary>
public sealed record ProfileMediaDto(Guid MediaId, MediaPurpose Purpose, MediaKind Kind, string Url, string? ThumbnailUrl,
    int? Width, int? Height, int? DurationMs, bool IsPrimary, int SortOrder);

public enum LastActiveBucket { Today = 0, ThisWeek = 1, ThisMonth = 2, LongerAgo = 3 }

public sealed record VerificationBadgesDto(bool Email, bool Photo, bool Identity, bool Age);

/// <summary>Information any authorised member may see. Contains no contact details, exact location or account data.</summary>
public sealed record PublicProfileDto(
    Guid Id,
    string DisplayName,
    int? Age,
    Gender Gender,
    string? Bio,
    string? Occupation,
    string? Education,
    int? HeightCm,
    RelationshipGoal RelationshipGoal,
    LifestyleFrequency Smoking,
    LifestyleFrequency Drinking,
    LifestyleFrequency Exercise,
    PetPreference Pets,
    FamilyPlans FamilyPlans,
    string? City,
    string? Country,
    int? DistanceKm,
    LastActiveBucket? LastActive,
    VerificationBadgesDto Verification,
    IReadOnlyList<InterestDto> Interests,
    IReadOnlyList<LanguageDto> Languages,
    IReadOnlyList<PromptAnswerDto> Prompts,
    IReadOnlyList<ProfileMediaDto> Media);

/// <summary>The owner's own profile, including private account fields.</summary>
public sealed record UserProfileDto(
    Guid Id,
    string UserName,
    string Email,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    string DisplayName,
    string FirstName,
    string? LastName,
    DateOnly DateOfBirth,
    int Age,
    Gender Gender,
    string? Bio,
    string? Occupation,
    string? Education,
    int? HeightCm,
    RelationshipGoal RelationshipGoal,
    LifestyleFrequency Smoking,
    LifestyleFrequency Drinking,
    LifestyleFrequency Exercise,
    PetPreference Pets,
    FamilyPlans FamilyPlans,
    AccountStatus AccountStatus,
    ProfileVisibility ProfileVisibility,
    bool IsIncognito,
    int ProfileCompletionPercent,
    string? City,
    string? Country,
    bool HasLocation,
    VerificationBadgesDto Verification,
    IReadOnlyList<InterestDto> Interests,
    IReadOnlyList<LanguageDto> Languages,
    IReadOnlyList<PromptAnswerDto> Prompts,
    IReadOnlyList<ProfileMediaDto> Media,
    DateTime CreatedAt);

/// <summary>Only the listed properties are writable (explicit allowlist; unknown JSON properties are ignored). Null leaves a field unchanged.</summary>
public sealed record UpdateProfileDto(
    string? DisplayName,
    string? FirstName,
    string? LastName,
    Gender? Gender,
    string? Bio,
    string? Occupation,
    string? Education,
    int? HeightCm,
    RelationshipGoal? RelationshipGoal,
    LifestyleFrequency? Smoking,
    LifestyleFrequency? Drinking,
    LifestyleFrequency? Exercise,
    PetPreference? Pets,
    FamilyPlans? FamilyPlans,
    ProfileVisibility? ProfileVisibility,
    bool? IsIncognito);

public sealed record UserSettingsDto(bool ShowAge, bool ShowDistance, bool ShowOnlineStatus, bool ShowLastActive, bool SendReadReceipts,
    DistanceUnit DistanceUnit, string Language);

public sealed record UpdateLocationDto(double Latitude, double Longitude, string? City, string? Country, string? CountryCode);
public sealed record LocationDto(string? City, string? Country, string? CountryCode, DateTime UpdatedAt);

public sealed record ConsentStatusDto(ConsentType ConsentType, bool Granted, string Version, DateTime RecordedAt);
public sealed record UpdateConsentsDto(bool? SensitiveDataProcessing, bool? LocationProcessing, bool? MarketingCommunications);

public sealed record UserPreferencesDto(int MinAge, int MaxAge, int MaxDistanceKm, IReadOnlyList<Gender> PreferredGenders,
    bool GlobalDiscovery, bool VerifiedOnly, RelationshipGoal? RelationshipGoalFilter, bool RecentlyActiveOnly);

public sealed record SetInterestsDto(IReadOnlyList<Guid> InterestIds);
public sealed record SetLanguagesDto(IReadOnlyList<Guid> LanguageIds);
public sealed record PromptAnswerInputDto(Guid PromptId, string Answer);
public sealed record SetPromptAnswersDto(IReadOnlyList<PromptAnswerInputDto> Answers);

public sealed record SessionDto(Guid Id, string? DeviceName, DevicePlatform? Platform, string? IpAddress, DateTime CreatedAt, DateTime LastSeenAt,
    bool IsCurrent, bool IsMfaAuthenticated);

public sealed record DeleteAccountDto(string? Password, string? Reason);
public sealed record AccountDeletionDto(DateTime ScheduledFor, string Message);
