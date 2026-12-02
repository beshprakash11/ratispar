using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Features.Chat;

public interface IConversationService
{
    Task<CursorPage<ConversationDto>> ListAsync(Guid userId, ConversationListQuery query, CancellationToken ct);
    Task<ConversationDto> GetAsync(Guid userId, Guid conversationId, CancellationToken ct);
    Task<ConversationDto> SetMutedAsync(Guid userId, Guid conversationId, MuteConversationDto dto, CancellationToken ct);
    Task<ConversationDto> SetArchivedAsync(Guid userId, Guid conversationId, ArchiveConversationDto dto, CancellationToken ct);
    Task<UnreadCountDto> GetUnreadCountAsync(Guid userId, CancellationToken ct);
}

public sealed class ConversationService(
    IAppDbContext db,
    IConversationAccess access,
    IUserSummaryReader summaries,
    TimeProvider clock) : IConversationService
{
    public async Task<CursorPage<ConversationDto>> ListAsync(Guid userId, ConversationListQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var archived = query.Archived ?? false;

        var q = db.ConversationParticipants.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsArchived == archived
                && p.Conversation.Status == ConversationStatus.Active && p.Conversation.Match.Status == MatchStatus.Active)
            .Select(p => new
            {
                p.ConversationId,
                Activity = p.Conversation.LastMessageAt ?? p.Conversation.CreatedAt,
                Other = p.Conversation.Participants.Where(o => o.UserId != userId).Select(o => o.UserId).FirstOrDefault()
            })
            .Where(x => !db.Blocks.Any(b => (b.BlockerId == userId && b.BlockedUserId == x.Other) || (b.BlockerId == x.Other && b.BlockedUserId == userId)));

        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(x => x.Activity < ts || (x.Activity == ts && !ties.Contains(x.ConversationId)));
        }
        var rows = await q.OrderByDescending(x => x.Activity).ThenBy(x => x.ConversationId).Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);

        var items = await BuildAsync(userId, rows.Select(r => r.ConversationId).ToList(), ct);
        var ordered = rows.Where(r => items.ContainsKey(r.ConversationId)).Select(r => items[r.ConversationId]).ToList();
        return new CursorPage<ConversationDto>(ordered, TimeCursor.Next(rows, hasMore, r => r.Activity, r => r.ConversationId, cursor), hasMore);
    }

    public async Task<ConversationDto> GetAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await access.EnsureAsync(userId, conversationId, requireSendable: false, ct);
        var items = await BuildAsync(userId, [conversationId], ct);
        return items.TryGetValue(conversationId, out var dto) ? dto : throw new NotFoundException("Conversation not found.");
    }

    public async Task<ConversationDto> SetMutedAsync(Guid userId, Guid conversationId, MuteConversationDto dto, CancellationToken ct)
    {
        await access.EnsureAsync(userId, conversationId, requireSendable: false, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (dto.Until is not null && dto.Until <= now) throw new RequestValidationException("until", "The mute end time must be in the future.");
        var p = await db.ConversationParticipants.FirstAsync(x => x.ConversationId == conversationId && x.UserId == userId, ct);
        p.IsMuted = dto.Muted;
        p.MutedUntil = dto.Muted ? dto.Until?.ToUniversalTime() : null;
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDto> SetArchivedAsync(Guid userId, Guid conversationId, ArchiveConversationDto dto, CancellationToken ct)
    {
        await access.EnsureAsync(userId, conversationId, requireSendable: false, ct);
        var p = await db.ConversationParticipants.FirstAsync(x => x.ConversationId == conversationId && x.UserId == userId, ct);
        p.IsArchived = dto.Archived;
        p.ArchivedAt = dto.Archived ? clock.GetUtcNow().UtcDateTime : null;
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<UnreadCountDto> GetUnreadCountAsync(Guid userId, CancellationToken ct)
    {
        var counts = await db.ConversationParticipants.AsNoTracking()
            .Where(p => p.UserId == userId && p.UnreadCount > 0
                && p.Conversation.Status == ConversationStatus.Active && p.Conversation.Match.Status == MatchStatus.Active)
            .Select(p => p.UnreadCount).ToListAsync(ct);
        return new UnreadCountDto(counts.Count, counts.Sum());
    }

    private async Task<Dictionary<Guid, ConversationDto>> BuildAsync(Guid userId, List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<Guid, ConversationDto>();
        var rows = await db.ConversationParticipants.AsNoTracking()
            .Where(p => p.UserId == userId && ids.Contains(p.ConversationId))
            .Select(p => new
            {
                p.ConversationId, p.Conversation.MatchId, p.Conversation.Status, p.Conversation.CreatedAt, p.Conversation.LastMessageAt,
                p.UnreadCount, p.IsMuted, p.MutedUntil, p.IsArchived,
                Other = p.Conversation.Participants.Where(o => o.UserId != userId).Select(o => o.UserId).FirstOrDefault(),
                Last = p.Conversation.Messages
                    .Where(m => !db.MessageUserStates.Any(s => s.MessageId == m.Id && s.UserId == userId))
                    .OrderByDescending(m => m.SentAt)
                    .Select(m => new { m.Id, m.SenderId, m.Type, m.Content, m.SentAt, Deleted = m.DeletedForEveryoneAt != null })
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        var people = await summaries.GetAsync(rows.Select(r => r.Other).ToList(), includePresence: true, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        return rows.Where(r => people.ContainsKey(r.Other)).ToDictionary(r => r.ConversationId, r => new ConversationDto(
            r.ConversationId, r.MatchId, r.Status, people[r.Other],
            r.Last is null ? null : new MessagePreviewDto(r.Last.Id, r.Last.SenderId, r.Last.Type, r.Last.Deleted ? null : r.Last.Content, r.Last.SentAt, r.Last.Deleted),
            r.UnreadCount,
            r.IsMuted && (r.MutedUntil is null || r.MutedUntil > now), r.MutedUntil, r.IsArchived, r.CreatedAt, r.LastMessageAt));
    }
}
