using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserDevices : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    /// <summary>Client-generated installation identifier.</summary>
    public string DeviceIdentifier { get; set; } = string.Empty;
    public DevicePlatform Platform { get; set; }
    public string? PushToken { get; set; }
    public string? DeviceName { get; set; }
    public string? AppVersion { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? PushTokenInvalidatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
}
