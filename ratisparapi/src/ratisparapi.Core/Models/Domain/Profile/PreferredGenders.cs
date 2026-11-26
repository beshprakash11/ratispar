using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class PreferredGenders : BaseEntity
{
    public Guid UserPreferencesId { get; set; }
    public Gender Gender { get; set; }

    public UserPreferences UserPreferences { get; set; } = null!;
}
