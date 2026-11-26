using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Features.Chat;

public sealed record ConversationAccessInfo(Guid ConversationId, Guid MatchId, Guid OtherUserId, bool CanSend);

/// <summary>
/// Single source of truth for "may this user use this conversation?". Checked on every protected REST and SignalR operation
/// (SignalR group membership is never relied on for authorisation).
/// </summary>
public interface IConversationAccess
{
    /// <summary>Throws 404 unless the user is a participant of an active conversation with an active match and no block in either
    /// direction. When <paramref name="requireSendable"/> is set, both accounts must also be active.</summary>
    Task<ConversationAccessInfo> EnsureAsync(Guid userId, Guid conversationId, bool requireSendable, CancellationToken ct = default);

    /// <summary>Cached variant (30 s) for high-frequency, low-risk events such as typing indicators.</summary>
    Task<ConversationAccessInfo?> TryGetSendableCachedAsync(Guid userId, Guid conversationId, CancellationToken ct = default);

    void Invalidate(Guid conversationId);
}

public sealed class ConversationAccess(IAppDbContext db, IMemoryCache cache) : IConversationAccess
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public async Task<ConversationAccessInfo> EnsureAsync(Guid userId, Guid conversationId, bool requireSendable, CancellationToken ct = default)
    {
        var info = await db.Conversations.AsNoTracking()
            .Where(c => c.Id == conversationId && c.Participants.Any(p => p.UserId == userId))
            .Select(c => new
            {
                c.Id, c.MatchId, c.Status, MatchStatus = c.Match.Status,
                Other = c.Participants.Where(p => p.UserId != userId).Select(p => new { p.UserId, p.User.AccountStatus }).FirstOrDefault(),
                MyStatus = c.Participants.Where(p => p.UserId == userId).Select(p => p.User.AccountStatus).FirstOrDefault()
            })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Conversation not found.");

        if (info.Other is null) throw new NotFoundException("Conversation not found.");

        var blocked = await db.Blocks.AnyAsync(b =>
            (b.BlockerId == userId && b.BlockedUserId == info.Other.UserId) || (b.BlockerId == info.Other.UserId && b.BlockedUserId == userId), ct);

        // Unmatched, blocked or closed conversations are revoked entirely (not even readable through member endpoints).
        if (blocked || info.Status != ConversationStatus.Active || info.MatchStatus != MatchStatus.Active)
            throw new NotFoundException("Conversation not found.");

        var canSend = info.MyStatus == AccountStatus.Active && info.Other.AccountStatus == AccountStatus.Active;
        if (requireSendable && !canSend)
        {
            if (info.MyStatus != AccountStatus.Active)
                throw new ForbiddenException("Your account is not active.", ErrorCodes.AccountNotActive);
            throw new ForbiddenException("This member is currently unavailable.", ErrorCodes.ConversationClosed);
        }
        return new ConversationAccessInfo(info.Id, info.MatchId, info.Other.UserId, canSend);
    }

    public async Task<ConversationAccessInfo?> TryGetSendableCachedAsync(Guid userId, Guid conversationId, CancellationToken ct = default)
    {
        var key = Key(conversationId, userId);
        if (cache.TryGetValue(key, out ConversationAccessInfo? cached)) return cached;
        ConversationAccessInfo? info;
        try { info = await EnsureAsync(userId, conversationId, requireSendable: true, ct); }
        catch (AppException) { info = null; }
        cache.Set(key, info, CacheTtl);
        TrackKey(conversationId, key);
        return info;
    }

    public void Invalidate(Guid conversationId)
    {
        if (cache.TryGetValue(IndexKey(conversationId), out HashSet<string>? keys) && keys is not null)
            lock (keys) foreach (var k in keys) cache.Remove(k);
        cache.Remove(IndexKey(conversationId));
    }

    private void TrackKey(Guid conversationId, string key)
    {
        var keys = cache.GetOrCreate(IndexKey(conversationId), e => { e.SlidingExpiration = TimeSpan.FromMinutes(5); return new HashSet<string>(); })!;
        lock (keys) keys.Add(key);
    }

    private static string Key(Guid conversationId, Guid userId) => $"conv-access:{conversationId:N}:{userId:N}";
    private static string IndexKey(Guid conversationId) => $"conv-access-index:{conversationId:N}";
}
