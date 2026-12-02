using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class ProfileViews : BaseEntity
{
    public Guid ViewerId { get; set; }
    public Guid ViewedUserId { get; set; }
    public DateTime ViewedAt { get; set; }
}

public class Favorites : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid FavoriteUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}
