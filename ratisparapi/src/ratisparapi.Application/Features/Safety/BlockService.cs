using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Application.Features.Matching;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Safety;

public sealed record BlockedUserDto(Guid UserId, string DisplayName, DateTime BlockedAt);

public interface IBlockService
{
    Task BlockAsync(Guid userId, Guid targetId, CancellationToken ct);
    Task UnblockAsync(Guid userId, Guid targetId, CancellationToken ct);
    Task<CursorPage<BlockedUserDto>> ListAsync(Guid userId, string? cursor, int? limit, CancellationToken ct);
}

/// <summary>
/// Blocking immediately hides both users from each other everywhere (discovery, likes, profiles, notifications), ends any match,
/// closes the conversation, revokes chat/media access and cancels calls. Unblocking never restores the match or conversation.
/// Blocking is available on every plan.
/// </summary>
public sealed class BlockService(IAppDbContext db, IMatchService matches, IAuditLogger audit, TimeProvider clock) : IBlockService
{
    public async Task BlockAsync(Guid userId, Guid targetId, CancellationToken ct)
    {
        if (userId == targetId) throw new BusinessRuleException("You cannot block yourself.", ErrorCodes.SelfAction);
        if (!await db.Users.AnyAsync(u => u.Id == targetId, ct)) throw new NotFoundException("User not found.");

        if (!await db.Blocks.AnyAsync(b => b.BlockerId == userId && b.BlockedUserId == targetId, ct))
        {
            db.Blocks.Add(new Blocks { BlockerId = userId, BlockedUserId = targetId, CreatedAt = clock.GetUtcNow().UtcDateTime });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex)) { /* already blocked concurrently */ }
        }

        await matches.EndMatchAsync(userId, targetId, MatchStatus.Blocked, userId, "blocked", ct);
        // Pending likes in both directions no longer matter; remove them so they cannot resurface after an unblock.
        await db.Likes.Where(l => (l.SenderId == userId && l.ReceiverId == targetId) || (l.SenderId == targetId && l.ReceiverId == userId))
            .ExecuteDeleteAsync(ct);
        await audit.WriteAsync(userId, "safety.blocked", "Users", targetId.ToString(), ct: ct);
    }

    public async Task UnblockAsync(Guid userId, Guid targetId, CancellationToken ct)
    {
        var removed = await db.Blocks.Where(b => b.BlockerId == userId && b.BlockedUserId == targetId).ExecuteDeleteAsync(ct);
        if (removed == 0) throw new NotFoundException("This user is not blocked.");
        await audit.WriteAsync(userId, "safety.unblocked", "Users", targetId.ToString(), ct: ct);
    }

    public async Task<CursorPage<BlockedUserDto>> ListAsync(Guid userId, string? cursorText, int? limit, CancellationToken ct)
    {
        var size = PageSize.Clamp(limit);
        var cursor = TimeCursor.Decode(cursorText);
        var q = db.Blocks.AsNoTracking().Where(b => b.BlockerId == userId);
        if (cursor is not null)
        {
            var ts = cursor.Timestamp;
            var ties = cursor.TieIds;
            q = q.Where(b => b.CreatedAt < ts || (b.CreatedAt == ts && !ties.Contains(b.Id)));
        }
        var rows = await q.OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.BlockedUserId, b.BlockedUser.DisplayName, b.CreatedAt })
            .Take(size + 1).ToListAsync(ct);
        var hasMore = rows.Count > size;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new CursorPage<BlockedUserDto>(rows.Select(r => new BlockedUserDto(r.BlockedUserId, r.DisplayName, r.CreatedAt)).ToList(),
            TimeCursor.Next(rows, hasMore, r => r.CreatedAt, r => r.Id, cursor), hasMore);
    }
}
