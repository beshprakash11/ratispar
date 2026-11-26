using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserSettings : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public bool ShowAge { get; set; } = true;
    public bool ShowDistance { get; set; } = true;
    public bool ShowOnlineStatus { get; set; } = true;
    public bool ShowLastActive { get; set; } = true;
    public bool SendReadReceipts { get; set; } = true;
    public DistanceUnit DistanceUnit { get; set; } = DistanceUnit.Kilometers;
    public string Language { get; set; } = "en";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
}
