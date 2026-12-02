using ratisparapi.Core.Enums;

namespace ratisparapi.Core.Models.Domain;

public class DataExportRequests : BaseEntity
{
    public Guid UserId { get; set; }
    public DataExportStatus Status { get; set; } = DataExportStatus.Pending;
    public DateTime RequestedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? StorageKey { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string? Error { get; set; }

    public Users User { get; set; } = null!;
}
