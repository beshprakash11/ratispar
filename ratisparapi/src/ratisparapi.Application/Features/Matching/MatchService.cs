using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Features.Matching;

public sealed record MatchListQuery(string? Cursor, int? Limit);
public sealed record MatchCountDto(int ActiveMatches);

public interface IMatchService
{
    Task<CursorPage<MatchResponseDto>> ListAsync(Guid userId, MatchListQuery query, CancellationToken ct);
    Task<MatchResponseDto> GetAsync(Guid userId, Guid matchId, CancellationToken ct);
    Task UnmatchAsync(Guid userId, Guid matchId, CancellationToken ct);
    Task<MatchCountDto> CountAsync(Guid userId, CancellationToken ct);
    /// <summary>Ends an active match and closes its conversation (used by unmatch, block and moderation).</summary>
    Task EndMatchAsync(Guid userA, Guid userB, MatchStatus newStatus, Guid? endedBy, string reason, CancellationToken ct);
}

public sealed class MatchService(
    IAppDbContext db,
    IUserSummaryReader summaries,
    IRealtimeNotifier realtime,
    IConversationAccess access,
    IAuditLogger audit,
    TimeProvider clock) : IMatchService
{
    public async Task<CursorPage<MatchResponseDto>> ListAsync(Guid userId, MatchListQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var cursor = TimeCursor.Decode(query.Cursor);
        var q = ActiveMatches(userId);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(m => m.MatchedAt < ts || (m.MatchedAt == ts && !ties.Contains(m.Id)));
        }
        var rows = await q.OrderByDescending(m => m.MatchedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.MatchedAt, Other = m.User1Id == userId ? m.User2Id : m.User1Id, ConversationId = m.Conversation!.Id })
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);

        var people = await summaries.GetAsync(rows.Select(r => r.Other).ToList(), includePresence: true, ct);
        var items = rows.Where(r => people.ContainsKey(r.Other))
            .Select(r => new MatchResponseDto(r.Id, r.ConversationId, r.MatchedAt, people[r.Other])).ToList();
        return new CursorPage<MatchResponseDto>(items, TimeCursor.Next(rows, hasMore, r => r.MatchedAt, r => r.Id, cursor), hasMore);
    }

    public async Task<MatchResponseDto> GetAsync(Guid userId, Guid matchId, CancellationToken ct)
    {
        var m = await ActiveMatches(userId).Where(x => x.Id == matchId)
            .Select(x => new { x.Id, x.MatchedAt, Other = x.User1Id == userId ? x.User2Id : x.User1Id, ConversationId = x.Conversation!.Id })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Match not found.");
        var people = await summaries.GetAsync([m.Other], includePresence: true, ct);
        return new MatchResponseDto(m.Id, m.ConversationId, m.MatchedAt, people[m.Other]);
    }

    public async Task UnmatchAsync(Guid userId, Guid matchId, CancellationToken ct)
    {
        var m = await db.Matches.AsNoTracking().Where(x => x.Id == matchId && (x.User1Id == userId || x.User2Id == userId) && x.Status == MatchStatus.Active)
            .Select(x => new { x.User1Id, x.User2Id }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Match not found.");
        await EndMatchAsync(m.User1Id, m.User2Id, MatchStatus.Unmatched, userId, "unmatched", ct);
        await audit.WriteAsync(userId, "match.unmatched", "Matches", matchId.ToString(), ct: ct);
    }

    public async Task<MatchCountDto> CountAsync(Guid userId, CancellationToken ct) => new(await ActiveMatches(userId).CountAsync(ct));

    public async Task EndMatchAsync(Guid userA, Guid userB, MatchStatus newStatus, Guid? endedBy, string reason, CancellationToken ct)
    {
        var (u1, u2) = LikeService.CanonicalPair(userA, userB);
        var now = clock.GetUtcNow().UtcDateTime;
        var match = await db.Matches.Include(x => x.Conversation)
            .FirstOrDefaultAsync(x => x.User1Id == u1 && x.User2Id == u2, ct);
        if (match is null) return;

        if (match.Status == MatchStatus.Active || (newStatus == MatchStatus.Blocked && match.Status != MatchStatus.Blocked))
        {
            match.Status = newStatus;
            match.EndedAt ??= now;
            match.EndedById ??= endedBy;
        }
        if (match.Conversation is { Status: ConversationStatus.Active } conversation)
        {
            conversation.Status = ConversationStatus.Closed;
            conversation.ClosedAt = now;
            conversation.ClosedReason = reason;
        }
        // Cancel ringing or live calls between the pair.
        if (match.Conversation is not null)
        {
            var conversationId = match.Conversation.Id;
            await db.CallSessions.Where(c => c.ConversationId == conversationId && (c.Status == CallStatus.Ringing || c.Status == CallStatus.Accepted))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CallStatus.Ended).SetProperty(c => c.EndedAt, now)
                    .SetProperty(c => c.EndReason, reason), ct);
        }
        await db.SaveChangesAsync(ct);

        if (match.Conversation is not null)
        {
            access.Invalidate(match.Conversation.Id);
            // The other party is told only that the conversation is unavailable, never why (blocks stay private).
            var payload = new ConversationClosedEventDto(match.Conversation.Id, "unavailable");
            await realtime.SendToUsersAsync([u1, u2], RealtimeEvents.ConversationClosed, payload, ct);
        }
    }

    private IQueryable<Core.Models.Domain.Matches> ActiveMatches(Guid userId) =>
        db.Matches.AsNoTracking().Where(m => (m.User1Id == userId || m.User2Id == userId) && m.Status == MatchStatus.Active
            && m.User1.AccountStatus == AccountStatus.Active && m.User2.AccountStatus == AccountStatus.Active);
}
