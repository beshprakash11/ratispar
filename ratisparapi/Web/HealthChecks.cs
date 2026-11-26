using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Web;

public sealed class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Database unreachable");
}

public static class HealthEndpoints
{
    public const string ReadyTag = "ready";

    /// <summary>Public responses contain only overall and per-check status; no infrastructure details.</summary>
    public static Task WriteMinimalResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        var payload = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString())
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }
}
