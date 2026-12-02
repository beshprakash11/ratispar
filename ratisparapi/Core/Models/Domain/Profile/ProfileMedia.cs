using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

/// <summary>Links a ready MediaFile to a profile. Replaces the original Photos model.</summary>
public class ProfileMedia : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid MediaFileId { get; set; }
    public MediaPurpose Purpose { get; set; }
    public int SortOrder { get; set; }
    public bool IsPrimary { get; set; }
    public DateTime CreatedAt { get; set; }

    public Users User { get; set; } = null!;
    public MediaFiles MediaFile { get; set; } = null!;
}
