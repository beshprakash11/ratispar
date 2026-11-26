using System.Text.Json;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Models.Domain;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Infrastructure.Auditing;

public sealed class AuditLogger(AppDbContext db, ICurrentUser currentUser, TimeProvider clock) : IAuditLogger
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Add(Guid? actorUserId, string action, string? entityType = null, string? entityId = null, object? details = null) =>
        db.AuditLogs.Add(Create(actorUserId, action, entityType, entityId, details));

    public async Task WriteAsync(Guid? actorUserId, string action, string? entityType = null, string? entityId = null, object? details = null, CancellationToken ct = default)
    {
        db.AuditLogs.Add(Create(actorUserId, action, entityType, entityId, details));
        await db.SaveChangesAsync(ct);
    }

    private AuditLogs Create(Guid? actor, string action, string? entityType, string? entityId, object? details)
    {
        var json = details is null ? null : JsonSerializer.Serialize(details, Json);
        if (json is { Length: > 4000 }) json = json[..4000];
        return new AuditLogs
        {
            ActorUserId = actor,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailsJson = json,
            IpAddress = currentUser.Request.IpAddress is { Length: > 45 } ip ? ip[..45] : currentUser.Request.IpAddress,
            CorrelationId = currentUser.Request.CorrelationId is { Length: > 64 } c ? c[..64] : currentUser.Request.CorrelationId,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };
    }
}
