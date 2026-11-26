using NetTopologySuite.Geometries;

namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Current location (one row per user). <see cref="Point"/> is precise and never leaves the server.
/// <see cref="PublicPoint"/> is snapped to a coarse grid with a fixed per-update offset; all distances shown to
/// other users are computed against it so repeated queries cannot triangulate the precise position.
/// </summary>
public class UserLocations : BaseEntity
{
    public Guid UserId { get; set; }
    public Point Point { get; set; } = null!;
    public Point PublicPoint { get; set; } = null!;
    public string? City { get; set; }
    public string? Country { get; set; }
    public string? CountryCode { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ratisparapi.Core.Models.Domain.Users User { get; set; } = null!;
}
