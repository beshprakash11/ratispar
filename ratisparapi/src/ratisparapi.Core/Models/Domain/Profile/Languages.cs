using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class Languages : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public class UserLanguages : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid LanguageId { get; set; }

    public Users User { get; set; } = null!;
    public Languages Language { get; set; } = null!;
}
