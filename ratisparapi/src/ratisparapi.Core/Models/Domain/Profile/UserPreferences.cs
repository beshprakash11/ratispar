using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Original model fixed: ages/distance were strings; GenderPreference (single string) replaced by
/// the <see cref="PreferredGenders"/> collection to support multiple genders. Linked to its user by UserId.
/// </summary>
public class UserPreferences : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public int MinAge { get; set; } = 18;
    public int MaxAge { get; set; } = 99;
    public int MaxDistanceKm { get; set; } = 50;
    public bool GlobalDiscovery { get; set; }
    public bool VerifiedOnly { get; set; }
    public RelationshipGoal? RelationshipGoalFilter { get; set; }
    public bool RecentlyActiveOnly { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
    public ICollection<PreferredGenders> PreferredGenders { get; set; } = new List<PreferredGenders>();
}
