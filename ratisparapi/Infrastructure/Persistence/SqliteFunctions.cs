using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ratisparapi.Application.Common;

namespace ratisparapi.Infrastructure.Persistence;

/// <summary>
/// Registers the user-defined functions that <see cref="AppDbFunctions"/> maps to, on every SQLite connection.
/// Development/test provider only; SQL Server uses geography and DATEDIFF instead.
/// </summary>
public sealed class SqliteFunctions : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Register(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Register(connection);
        return Task.CompletedTask;
    }

    public static void Register(DbConnection connection)
    {
        if (connection is not SqliteConnection sqlite) return;

        sqlite.CreateFunction<double?, double?, double?, double?, double?>(AppDbFunctions.GeoDistanceMetersName,
            (lat1, lon1, lat2, lon2) => lat1 is null || lon1 is null || lat2 is null || lon2 is null
                ? null
                : GeoMath.HaversineKm(lat1.Value, lon1.Value, lat2.Value, lon2.Value) * 1000.0,
            isDeterministic: true);

        sqlite.CreateFunction<string?, string?, double?>(AppDbFunctions.HoursBetweenName,
            (from, to) => TryParse(from, out var a) && TryParse(to, out var b) ? Math.Floor((b - a).TotalHours) : null,
            isDeterministic: true);
    }

    // EF Core stores DateTime in SQLite as TEXT "yyyy-MM-dd HH:mm:ss.FFFFFFF" (UTC in this application).
    private static bool TryParse(string? value, out DateTime result) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out result);
}
