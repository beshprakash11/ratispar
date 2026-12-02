using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Core.Enums;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Infrastructure.Messaging;

public sealed class OutboxOptions
{
    public const string Section = "BackgroundJobs:Outbox";
    public int PollIntervalMilliseconds { get; set; } = 1000;
    public int BatchSize { get; set; } = 50;
    public int MaxAttempts { get; set; } = 10;
    public int LockSeconds { get; set; } = 60;
}

/// <summary>
/// Delivers events written to OutboxMessages in the same transaction as the business change. Each message is claimed with a
/// conditional update (safe with several instances), handled once, and retried with exponential backoff on failure.
/// Handlers must be idempotent (notifications use deduplication keys).
/// </summary>
public sealed class OutboxProcessor(IServiceScopeFactory scopes, IOptions<OutboxOptions> options, TimeProvider clock, ILogger<OutboxProcessor> logger)
    : BackgroundService
{
    private static readonly ConcurrentDictionary<string, Type?> TypeCache = new();
    private readonly OutboxOptions _o = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try { processed = await ProcessBatchAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Outbox batch failed");
            }
            if (processed == 0)
            {
                try { await Task.Delay(_o.PollIntervalMilliseconds, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    public async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;

        var candidates = await db.OutboxMessages.AsNoTracking()
            .Where(m => (m.Status == OutboxStatus.Pending || m.Status == OutboxStatus.Processing) && m.NextAttemptAt <= now
                        && (m.LockedUntil == null || m.LockedUntil < now))
            .OrderBy(m => m.OccurredAt).Select(m => m.Id).Take(_o.BatchSize).ToListAsync(ct);

        var handled = 0;
        foreach (var id in candidates)
        {
            var lockUntil = now.AddSeconds(_o.LockSeconds);
            var claimed = await db.OutboxMessages
                .Where(m => m.Id == id && (m.LockedUntil == null || m.LockedUntil < now) && m.Status != OutboxStatus.Processed && m.Status != OutboxStatus.Failed)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, OutboxStatus.Processing).SetProperty(m => m.LockedUntil, lockUntil), ct);
            if (claimed == 0) continue;

            var message = await db.OutboxMessages.AsNoTracking().FirstAsync(m => m.Id == id, ct);
            try
            {
                await DispatchAsync(message.Type, message.PayloadJson, ct);
                await db.OutboxMessages.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Status, OutboxStatus.Processed)
                    .SetProperty(m => m.ProcessedAt, clock.GetUtcNow().UtcDateTime)
                    .SetProperty(m => m.LockedUntil, (DateTime?)null)
                    .SetProperty(m => m.Error, (string?)null), ct);
                handled++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var attempts = message.Attempts + 1;
                var failed = attempts >= _o.MaxAttempts;
                var delay = TimeSpan.FromSeconds(Math.Min(3600, Math.Pow(2, attempts) * 5));
                var error = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                await db.OutboxMessages.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Attempts, attempts)
                    .SetProperty(m => m.Status, failed ? OutboxStatus.Failed : OutboxStatus.Pending)
                    .SetProperty(m => m.NextAttemptAt, clock.GetUtcNow().UtcDateTime.Add(delay))
                    .SetProperty(m => m.LockedUntil, (DateTime?)null)
                    .SetProperty(m => m.Error, error), CancellationToken.None);
                logger.Log(failed ? LogLevel.Error : LogLevel.Warning, ex, "Outbox message {Id} ({Type}) failed (attempt {Attempt})", id, message.Type, attempts);
            }
        }
        return handled;
    }

    private async Task DispatchAsync(string typeName, string payload, CancellationToken ct)
    {
        var eventType = TypeCache.GetOrAdd(typeName, n => typeof(IOutbox).Assembly.GetType(n));
        if (eventType is null)
        {
            logger.LogWarning("Unknown outbox event type {Type}; skipping", typeName);
            return;
        }
        var @event = JsonSerializer.Deserialize(payload, eventType, ratisparapi.Application.Common.Outbox.Json)
                     ?? throw new InvalidOperationException("Outbox payload deserialised to null.");

        await using var scope = scopes.CreateAsyncScope();
        var handlerType = typeof(IOutboxEventHandler<>).MakeGenericType(eventType);
        var handlers = scope.ServiceProvider.GetServices(handlerType).ToList();
        var method = handlerType.GetMethod(nameof(IOutboxEventHandler<object>.HandleAsync))!;
        foreach (var handler in handlers)
            await (Task)method.Invoke(handler, [@event, ct])!;
    }
}
