using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserSessions : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public DevicePlatform? Platform { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public bool IsMfaAuthenticated { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    /// <summary>Absolute lifetime; refresh rotation cannot extend a session beyond this.</summary>
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }

    public Users User { get; set; } = null!;
    public UserDevices? Device { get; set; }
    public ICollection<RefreshTokens> RefreshTokens { get; set; } = new List<RefreshTokens>();

    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;
}
