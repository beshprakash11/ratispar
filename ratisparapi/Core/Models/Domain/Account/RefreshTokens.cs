using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>Only a SHA-256 hash of the token is stored. Tokens rotate on every use; reuse of a consumed token revokes the session.</summary>
public class RefreshTokens : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid SessionId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }
    public Guid? ReplacedByTokenId { get; set; }

    public UserSessions Session { get; set; } = null!;
    public Users User { get; set; } = null!;
}
