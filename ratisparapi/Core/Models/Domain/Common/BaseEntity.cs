namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Preserved from the original project (previously in ratisparapi.Core.Models.Dto).
/// Guid primary keys are kept for every entity.
/// </summary>
public abstract class BaseEntity
{
    public Guid Id { get; set; } = SequentialGuid.NewId();
}

/// <summary>Entities whose CreatedAt/UpdatedAt are stamped automatically (UTC) on save.</summary>
public interface IHasTimestamps
{
    DateTime CreatedAt { get; set; }
    DateTime UpdatedAt { get; set; }
}

/// <summary>Soft-deleted rows are hidden by a global query filter.</summary>
public interface ISoftDeletable
{
    DateTime? DeletedAt { get; set; }
}
