using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>Original model fixed: free-text Interest replaced by an InterestId FK; UserId added.</summary>
public class UsersInterests : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public Guid InterestId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
    public Interests Interest { get; set; } = null!;
}
