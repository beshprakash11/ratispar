using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class Interests : BaseEntity, IHasTimestamps
{
    public string Name { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string? Emoji { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
