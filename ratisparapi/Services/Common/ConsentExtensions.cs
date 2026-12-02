using Microsoft.EntityFrameworkCore;
using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Common;

public static class ConsentExtensions
{
    /// <summary>True when the user's most recent record for this consent type grants it.</summary>
    public static async Task<bool> HasConsentAsync(this IAppDbContext db, Guid userId, ConsentType type, CancellationToken ct = default)
    {
        var latest = await db.UserConsents.AsNoTracking().Where(c => c.UserId == userId && c.ConsentType == type)
            .OrderByDescending(c => c.RecordedAt).Select(c => new { c.Granted, c.WithdrawnAt }).FirstOrDefaultAsync(ct);
        return latest is { Granted: true, WithdrawnAt: null };
    }
}
