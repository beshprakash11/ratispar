namespace ratisparapi.Application.Common;

/// <summary>
/// Database functions used in LINQ queries on the SQLite development/test provider, where SQL Server's geography
/// type and DATEDIFF are not available. They are mapped to SQLite user-defined functions registered on every
/// connection (see Infrastructure SqliteFunctions). Calling them outside a query throws.
/// </summary>
public static class AppDbFunctions
{
    public const string GeoDistanceMetersName = "geo_distance_m";
    public const string HoursBetweenName = "hours_between";

    /// <summary>Great-circle (haversine) distance in metres.</summary>
    public static double GeoDistanceMeters(double lat1, double lon1, double lat2, double lon2) =>
        throw new InvalidOperationException($"{nameof(GeoDistanceMeters)} can only be used in database queries.");

    /// <summary>Whole hours from <paramref name="from"/> to <paramref name="to"/> (like SQL Server DATEDIFF(hour, ...)).</summary>
    public static double HoursBetween(DateTime from, DateTime to) =>
        throw new InvalidOperationException($"{nameof(HoursBetween)} can only be used in database queries.");
}
