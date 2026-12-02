using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// One row per (Sender, Receiver). Original model fixed: SenderId/ReceiverId added; MatchStatus flag removed
/// (Matches is the source of truth); like/pass/super-like distinguished by <see cref="Type"/>.
/// </summary>
public class Likes : BaseEntity, IHasTimestamps
{
    public Guid SenderId { get; set; }
    public Guid ReceiverId { get; set; }
    public LikeType Type { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users Sender { get; set; } = null!;
    public Users Receiver { get; set; } = null!;
}
