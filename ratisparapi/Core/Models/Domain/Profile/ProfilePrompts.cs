using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class ProfilePrompts : BaseEntity, IHasTimestamps
{
    public string Text { get; set; } = string.Empty;
    public string? Category { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class UserPromptAnswers : BaseEntity, IHasTimestamps
{
    public Guid UserId { get; set; }
    public Guid PromptId { get; set; }
    public string Answer { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Users User { get; set; } = null!;
    public ProfilePrompts Prompt { get; set; } = null!;
}
