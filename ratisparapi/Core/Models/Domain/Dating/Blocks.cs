using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class Blocks : BaseEntity
{
    public Guid BlockerId { get; set; }
    public Guid BlockedUserId { get; set; }
    public DateTime CreatedAt { get; set; }

    public Users Blocker { get; set; } = null!;
    public Users BlockedUser { get; set; } = null!;
}
