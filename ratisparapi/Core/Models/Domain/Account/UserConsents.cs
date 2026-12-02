using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserConsents : BaseEntity
{
    public Guid UserId { get; set; }
    public ConsentType ConsentType { get; set; }
    public string Version { get; set; } = string.Empty;
    public bool Granted { get; set; }
    public DateTime RecordedAt { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }

    public Users User { get; set; } = null!;
}
