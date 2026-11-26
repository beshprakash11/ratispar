using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class UserLoginHistory : BaseEntity
{
    public Guid? UserId { get; set; }
    public LoginProvider Provider { get; set; }
    public bool Succeeded { get; set; }
    public string? FailureReason { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; }

    public Users? User { get; set; }
}
