using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Canonical ordering: User1Id is always the smaller Guid by Guid.CompareTo, enforced by a unique index.
/// Policy: an unmatched or blocked pair is never rematched automatically.
/// </summary>
public class Matches : BaseEntity
{
    public Guid User1Id { get; set; }
    public Guid User2Id { get; set; }
    public MatchStatus Status { get; set; } = MatchStatus.Active;
    public DateTime MatchedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public Guid? EndedById { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Users User1 { get; set; } = null!;
    public Users User2 { get; set; } = null!;
    public Conversations? Conversation { get; set; }

    public Guid OtherUserId(Guid me) => me == User1Id ? User2Id : User1Id;
    public bool Involves(Guid userId) => User1Id == userId || User2Id == userId;
}
