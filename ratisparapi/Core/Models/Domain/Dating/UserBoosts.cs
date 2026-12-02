using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserBoosts : BaseEntity
{
    public Guid UserId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public EntitlementSource Source { get; set; }
    public DateTime CreatedAt { get; set; }

    public Users User { get; set; } = null!;
}

public class MatchFeedback : BaseEntity
{
    public Guid MatchId { get; set; }
    public Guid UserId { get; set; }
    public int Rating { get; set; }
    public bool? MetInPerson { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }

    public Matches Match { get; set; } = null!;
}
