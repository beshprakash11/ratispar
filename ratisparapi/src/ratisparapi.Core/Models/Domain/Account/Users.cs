using Microsoft.AspNetCore.Identity;
using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Identity user + dating profile. Changes from the original model:
/// - Password removed (ASP.NET Core Identity stores a salted hash in PasswordHash).
/// - DeathOfBirth renamed to DateOfBirth (DateOnly); age is calculated, never stored.
/// - Location string replaced by <see cref="UserLocations"/>; ProfilePictureUrl replaced by primary <see cref="ProfileMedia"/>.
/// </summary>
public class Users : IdentityUser<Guid>, IHasTimestamps, ISoftDeletable
{
    public Users() { Id = SequentialGuid.NewId(); SecurityStamp = Guid.NewGuid().ToString(); }

    public string DisplayName { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string? LastName { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public Gender Gender { get; set; }
    public string? Bio { get; set; }
    public string? Occupation { get; set; }
    public string? Education { get; set; }
    public int? HeightCm { get; set; }
    public RelationshipGoal RelationshipGoal { get; set; }
    public LifestyleFrequency Smoking { get; set; }
    public LifestyleFrequency Drinking { get; set; }
    public LifestyleFrequency Exercise { get; set; }
    public PetPreference Pets { get; set; }
    public FamilyPlans FamilyPlans { get; set; }

    public AccountStatus AccountStatus { get; set; } = AccountStatus.Active;
    public ProfileVisibility ProfileVisibility { get; set; } = ProfileVisibility.Visible;
    public bool IsIncognito { get; set; }
    public bool IsPhotoVerified { get; set; }
    public bool IsIdentityVerified { get; set; }
    public bool IsAgeVerified { get; set; }
    /// <summary>Set by moderation (e.g. repeated underage reports). Dating features stay locked until age verification is approved.</summary>
    public bool AgeVerificationRequired { get; set; }
    public int ProfileCompletionPercent { get; set; }

    public DateTime LastActiveAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeactivatedAt { get; set; }
    public DateTime? SuspendedUntil { get; set; }
    public DateTime? DeletedAt { get; set; }

    public UserPreferences? Preferences { get; set; }
    public UserSettings? Settings { get; set; }
    public UserLocations? Location { get; set; }
    public NotificationPreferences? NotificationPreferences { get; set; }
    public ICollection<UsersInterests> Interests { get; set; } = new List<UsersInterests>();
    public ICollection<UserLanguages> Languages { get; set; } = new List<UserLanguages>();
    public ICollection<UserPromptAnswers> PromptAnswers { get; set; } = new List<UserPromptAnswers>();
    public ICollection<ProfileMedia> ProfileMedia { get; set; } = new List<ProfileMedia>();

    public int GetAge(DateOnly today)
    {
        var age = today.Year - DateOfBirth.Year;
        if (DateOfBirth > today.AddYears(-age)) age--;
        return age;
    }
}

public class Roles : IdentityRole<Guid>
{
    public Roles() { Id = SequentialGuid.NewId(); }
    public Roles(string name) : this() { Name = name; NormalizedName = name.ToUpperInvariant(); }
    public string? Description { get; set; }
}
