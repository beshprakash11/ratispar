using System.Text.Json;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Common;

public sealed class Outbox(IAppDbContext db, TimeProvider clock) : IOutbox
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Enqueue<TEvent>(TEvent @event) where TEvent : class
    {
        var now = clock.GetUtcNow().UtcDateTime;
        db.OutboxMessages.Add(new OutboxMessages
        {
            Type = typeof(TEvent).FullName!,
            PayloadJson = JsonSerializer.Serialize(@event, Json),
            OccurredAt = now,
            NextAttemptAt = now
        });
    }
}
