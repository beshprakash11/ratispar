using System.Linq.Expressions;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ratisparapi.Application.Abstractions;

namespace ratisparapi.Infrastructure.Jobs;

public sealed class HangfireOptions
{
    public const string Section = "BackgroundJobs:Hangfire";
    public bool Enabled { get; set; } = true;
    /// <summary>Tune to the server: CPU-heavy media work runs in its own worker (FFmpeg:MaxConcurrentJobs), so 2-4 is usually enough.</summary>
    public int WorkerCount { get; set; } = 4;
    /// <summary>Dashboard at /admin/hangfire, reachable only from the server itself (e.g. over RDP). Off by default.</summary>
    public bool DashboardEnabled { get; set; }
}

public sealed class HangfireJobScheduler(IBackgroundJobClient client) : IJobScheduler
{
    public string Enqueue<T>(Expression<Func<T, Task>> job) where T : notnull => client.Enqueue(job);
}

/// <summary>Fallback when Hangfire is disabled: runs the job once in the background (not persistent, no retries). Logged as such.</summary>
public sealed class InProcessJobScheduler(IServiceScopeFactory scopes, ILogger<InProcessJobScheduler> logger) : IJobScheduler
{
    public string Enqueue<T>(Expression<Func<T, Task>> job) where T : notnull
    {
        var id = Guid.NewGuid().ToString("N");
        var compiled = job.Compile();
        _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await compiled(scope.ServiceProvider.GetRequiredService<T>());
            }
            catch (Exception ex) { logger.LogError(ex, "In-process job {JobId} failed (enable Hangfire for persistent retries)", id); }
        });
        return id;
    }
}
