using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Events;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Application.Features.Entitlements;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Matching;

public sealed record LikeResultDto(Guid TargetUserId, LikeType Type, bool IsMatch, Guid? MatchId, Guid? ConversationId, int? RemainingToday);
public sealed record RewindResultDto(Guid TargetUserId, LikeType RewoundType);
public sealed record LikeListItemDto(Guid UserId, LikeType Type, DateTime CreatedAt, PublicProfileDto? Profile);
public sealed record LikeCountsDto(int Received, int ReceivedSuperLikes, int Sent, bool CanSeeWhoLikesYou);
public sealed record LikeListQuery(string? Cursor, int? Limit);

public sealed record MatchResponseDto(Guid Id, Guid ConversationId, DateTime MatchedAt, UserSummaryDto OtherUser);

public interface ILikeService
{
    /// <summary>Like or super like. Mutual likes create a match and conversation atomically.</summary>
    Task<LikeResultDto> LikeAsync(Guid userId, Guid targetId, LikeType type, CancellationToken ct);
    Task<LikeResultDto> PassAsync(Guid userId, Guid targetId, CancellationToken ct);
    Task UnlikeAsync(Guid userId, Guid targetId, CancellationToken ct);
    Task<RewindResultDto> RewindAsync(Guid userId, CancellationToken ct);
    Task<CursorPage<LikeListItemDto>> GetSentAsync(Guid userId, LikeListQuery query, CancellationToken ct);
    Task<CursorPage<LikeListItemDto>> GetReceivedAsync(Guid userId, LikeListQuery query, CancellationToken ct);
    Task<LikeCountsDto> GetCountsAsync(Guid userId, CancellationToken ct);
}

public sealed class LikeService(
    IAppDbContext db,
    IAccountGuard guard,
    IEntitlementService entitlements,
    IOutbox outbox,
    IRealtimeNotifier realtime,
    IProfileReader profiles,
    IUserSummaryReader summaries,
    TimeProvider clock,
    IOptions<LikesOptions> likesOptions,
    ILogger<LikeService> logger) : ILikeService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static (Guid User1, Guid User2) CanonicalPair(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);

    public Task<LikeResultDto> LikeAsync(Guid userId, Guid targetId, LikeType type, CancellationToken ct) =>
        InteractAsync(userId, targetId, type == LikeType.SuperLike ? LikeType.SuperLike : LikeType.Like, ct);

    public Task<LikeResultDto> PassAsync(Guid userId, Guid targetId, CancellationToken ct) => InteractAsync(userId, targetId, LikeType.Pass, ct);

    private async Task<LikeResultDto> InteractAsync(Guid userId, Guid targetId, LikeType type, CancellationToken ct)
    {
        if (userId == targetId) throw new BusinessRuleException("You cannot interact with your own profile.", ErrorCodes.SelfAction);
        await guard.RequireActiveAsync(userId, ct);
        await EnsureTargetAvailableAsync(userId, targetId, ct);

        var featureKey = type == LikeType.SuperLike ? FeatureKeys.DailySuperLikes : type == LikeType.Like ? FeatureKeys.DailyLikes : null;
        var (u1, u2) = CanonicalPair(userId, targetId);

        var outcome = await db.ExecuteInTransactionAsync(async token =>
        {
            // Serialise all interactions on this pair so simultaneous reciprocal likes always produce exactly one match.
            await db.AcquireTransactionLockAsync($"pair:{u1:N}:{u2:N}", token);

            var existingMatch = await db.Matches.AsNoTracking().Where(m => m.User1Id == u1 && m.User2Id == u2)
                .Select(m => new { m.Id, m.Status }).FirstOrDefaultAsync(token);
            if (existingMatch is not null)
            {
                if (existingMatch.Status == MatchStatus.Active)
                    throw new ConflictException("You are already matched with this member.");
                throw new NotFoundException("This profile is not available.", ErrorCodes.ProfileUnavailable); // unmatched/blocked: no rematch
            }

            var like = await db.Likes.FirstOrDefaultAsync(l => l.SenderId == userId && l.ReceiverId == targetId, token);
            var isUpgrade = like is null || like.Type == LikeType.Pass || (like.Type == LikeType.Like && type == LikeType.SuperLike);
            var isSame = like is not null && like.Type == type;
            if (like is not null && like.Type == LikeType.SuperLike && type == LikeType.Like) isSame = true; // never downgrade a super like
            if (like is not null && type == LikeType.Pass && like.Type != LikeType.Pass)
                throw new ConflictException("You already liked this member. Use DELETE /likes/{userId} to withdraw the like.");

            int? remaining = null;
            if (!isSame && featureKey is not null && isUpgrade)
            {
                var consumed = await entitlements.TryConsumeDailyAsync(userId, featureKey, token);
                if (!consumed.Allowed)
                    throw new LimitReachedException(type == LikeType.SuperLike
                        ? "You have no Super Likes left today."
                        : "You've reached today's like limit.", ErrorCodes.LimitReached);
                remaining = consumed.Limit is null ? null : consumed.Limit - consumed.Used;
            }

            var now = Now;
            if (like is null)
            {
                like = new Core.Models.Domain.Likes { SenderId = userId, ReceiverId = targetId, Type = type, CreatedAt = now };
                db.Likes.Add(like);
            }
            else if (!isSame)
            {
                like.Type = type;
                like.CreatedAt = now; // rediscovery and rewind are based on the latest interaction
            }

            Guid? matchId = null, conversationId = null;
            var reciprocal = type != LikeType.Pass &&
                             await db.Likes.AnyAsync(l => l.SenderId == targetId && l.ReceiverId == userId && l.Type != LikeType.Pass, token);
            if (reciprocal)
            {
                var match = new Matches { User1Id = u1, User2Id = u2, MatchedAt = now, Status = MatchStatus.Active };
                var conversation = new Conversations { MatchId = match.Id, Status = ConversationStatus.Active };
                db.Matches.Add(match);
                db.Conversations.Add(conversation);
                db.ConversationParticipants.Add(new ConversationParticipants { ConversationId = conversation.Id, UserId = u1, JoinedAt = now });
                db.ConversationParticipants.Add(new ConversationParticipants { ConversationId = conversation.Id, UserId = u2, JoinedAt = now });
                outbox.Enqueue(new MatchCreatedEvent(match.Id, conversation.Id, u1, u2));
                matchId = match.Id;
                conversationId = conversation.Id;
            }
            else if (type != LikeType.Pass && !isSame)
            {
                outbox.Enqueue(new LikeReceivedEvent(userId, targetId, type == LikeType.SuperLike));
            }

            await db.SaveChangesAsync(token);
            return new LikeResultDto(targetId, isSame && like.Type == LikeType.SuperLike ? LikeType.SuperLike : type,
                matchId is not null, matchId, conversationId, remaining);
        }, cancellationToken: ct);

        if (outcome.IsMatch) await PublishMatchAsync(outcome.MatchId!.Value, outcome.ConversationId!.Value, userId, targetId, ct);
        return outcome;
    }

    public async Task UnlikeAsync(Guid userId, Guid targetId, CancellationToken ct)
    {
        var (u1, u2) = CanonicalPair(userId, targetId);
        if (await db.Matches.AnyAsync(m => m.User1Id == u1 && m.User2Id == u2 && m.Status == MatchStatus.Active, ct))
            throw new ConflictException("You are matched with this member. Unmatch instead.");
        var removed = await db.Likes.Where(l => l.SenderId == userId && l.ReceiverId == targetId && l.Type != LikeType.Pass).ExecuteDeleteAsync(ct);
        if (removed == 0) throw new NotFoundException("You have not liked this member.");
    }

    public async Task<RewindResultDto> RewindAsync(Guid userId, CancellationToken ct)
    {
        await guard.RequireActiveAsync(userId, ct);
        await entitlements.EnsureAsync(userId, FeatureKeys.Rewind, ct);
        var windowStart = Now.AddMinutes(-likesOptions.Value.RewindWindowMinutes);

        var last = await db.Likes.Where(l => l.SenderId == userId).OrderByDescending(l => l.CreatedAt).FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("There is nothing to rewind.");
        if (last.CreatedAt < windowStart) throw new BusinessRuleException("Your last swipe is too old to rewind.", ErrorCodes.LimitReached);

        var (u1, u2) = CanonicalPair(userId, last.ReceiverId);
        if (await db.Matches.AnyAsync(m => m.User1Id == u1 && m.User2Id == u2, ct))
            throw new ConflictException("That swipe created a match and cannot be rewound.");

        var type = last.Type;
        db.Likes.Remove(last);
        await db.SaveChangesAsync(ct);
        return new RewindResultDto(last.ReceiverId, type);
    }

    public async Task<CursorPage<LikeListItemDto>> GetSentAsync(Guid userId, LikeListQuery query, CancellationToken ct)
    {
        var limit = PageSize.Clamp(query.Limit);
        var q = db.Likes.AsNoTracking().Where(l => l.SenderId == userId && l.Type != LikeType.Pass
            && l.Receiver.AccountStatus == AccountStatus.Active
            && !db.Blocks.Any(b => (b.BlockerId == userId && b.BlockedUserId == l.ReceiverId) || (b.BlockerId == l.ReceiverId && b.BlockedUserId == userId))
            && !db.Matches.Any(m => (m.User1Id == userId && m.User2Id == l.ReceiverId) || (m.User1Id == l.ReceiverId && m.User2Id == userId)));
        return await PageAsync(userId, q, otherIsReceiver: true, query.Cursor, limit, ct);
    }

    public async Task<CursorPage<LikeListItemDto>> GetReceivedAsync(Guid userId, LikeListQuery query, CancellationToken ct)
    {
        await guard.RequireActiveAsync(userId, ct);
        var canSeeAll = (await entitlements.GetAsync(userId, ct)).Has(FeatureKeys.SeeWhoLikesYou);
        var limit = PageSize.Clamp(query.Limit);
        var q = PendingReceived(userId);
        if (!canSeeAll) q = q.Where(l => l.Type == LikeType.SuperLike); // super likes are always visible
        return await PageAsync(userId, q, otherIsReceiver: false, query.Cursor, limit, ct);
    }

    public async Task<LikeCountsDto> GetCountsAsync(Guid userId, CancellationToken ct)
    {
        var received = await PendingReceived(userId).GroupBy(l => l.Type).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var sent = await db.Likes.CountAsync(l => l.SenderId == userId && l.Type != LikeType.Pass
            && !db.Matches.Any(m => (m.User1Id == userId && m.User2Id == l.ReceiverId) || (m.User1Id == l.ReceiverId && m.User2Id == userId)), ct);
        var canSee = (await entitlements.GetAsync(userId, ct)).Has(FeatureKeys.SeeWhoLikesYou);
        return new LikeCountsDto(received.Sum(r => r.Count), received.Where(r => r.Key == LikeType.SuperLike).Sum(r => r.Count), sent, canSee);
    }

    /// <summary>Likes I received that I have not answered (no like/pass back), excluding blocks, matches and inactive senders.</summary>
    private IQueryable<Core.Models.Domain.Likes> PendingReceived(Guid userId) =>
        db.Likes.AsNoTracking().Where(l => l.ReceiverId == userId && l.Type != LikeType.Pass
            && l.Sender.AccountStatus == AccountStatus.Active
            && !db.Likes.Any(back => back.SenderId == userId && back.ReceiverId == l.SenderId)
            && !db.Blocks.Any(b => (b.BlockerId == userId && b.BlockedUserId == l.SenderId) || (b.BlockerId == l.SenderId && b.BlockedUserId == userId))
            && !db.Matches.Any(m => (m.User1Id == userId && m.User2Id == l.SenderId) || (m.User1Id == l.SenderId && m.User2Id == userId)));

    private async Task<CursorPage<LikeListItemDto>> PageAsync(Guid userId, IQueryable<Core.Models.Domain.Likes> q, bool otherIsReceiver,
        string? cursorText, int limit, CancellationToken ct)
    {
        var cursor = TimeCursor.Decode(cursorText);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(l => l.CreatedAt < ts || (l.CreatedAt == ts && !ties.Contains(l.Id)));
        }
        var rows = await q.OrderByDescending(l => l.CreatedAt).ThenBy(l => l.Id)
            .Select(l => new { l.Id, l.Type, l.CreatedAt, Other = otherIsReceiver ? l.ReceiverId : l.SenderId })
            .Take(limit + 1).ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);

        var details = await profiles.GetPublicProfilesAsync(userId, rows.Select(r => r.Other).ToList(), ct);
        var items = rows.Select(r => new LikeListItemDto(r.Other, r.Type, r.CreatedAt, details.GetValueOrDefault(r.Other))).ToList();
        return new CursorPage<LikeListItemDto>(items, TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }

    private async Task EnsureTargetAvailableAsync(Guid userId, Guid targetId, CancellationToken ct)
    {
        var target = await db.Users.AsNoTracking().Where(u => u.Id == targetId)
            .Select(u => new { u.AccountStatus, u.EmailConfirmed, u.DateOfBirth }).FirstOrDefaultAsync(ct);
        var today = DateOnly.FromDateTime(Now);
        if (target is null || target.AccountStatus != AccountStatus.Active || !target.EmailConfirmed || target.DateOfBirth > today.AddYears(-18)
            || await guard.IsBlockedEitherWayAsync(userId, targetId, ct))
            throw new NotFoundException("This profile is not available.", ErrorCodes.ProfileUnavailable);
    }

    private async Task PublishMatchAsync(Guid matchId, Guid conversationId, Guid userId, Guid targetId, CancellationToken ct)
    {
        try
        {
            var people = await summaries.GetAsync([userId, targetId], includePresence: false, ct);
            var now = Now;
            await realtime.SendToUserAsync(userId, RealtimeEvents.NewMatch, new MatchResponseDto(matchId, conversationId, now, people[targetId]), ct);
            await realtime.SendToUserAsync(targetId, RealtimeEvents.NewMatch, new MatchResponseDto(matchId, conversationId, now, people[userId]), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Real-time match notification failed for match {MatchId}", matchId); // clients resync via GET /matches
        }
    }
}
