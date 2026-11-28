using Microsoft.Data.Sqlite;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Tests.Unit;

/// <summary>The user-defined functions that replace SQL Server geography/DATEDIFF on the SQLite dev/test provider.</summary>
public sealed class SqliteFunctionsTests
{
    private static object? Scalar(string sql)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        SqliteFunctions.Register(connection);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    [Fact]
    public void Geo_distance_matches_known_city_pair()
    {
        // Berlin -> Hamburg is about 255 km great-circle.
        var meters = Convert.ToDouble(Scalar("SELECT geo_distance_m(52.5200, 13.4050, 53.5511, 9.9937)"));
        Assert.InRange(meters, 250_000, 260_000);
    }

    [Fact]
    public void Geo_distance_is_null_for_missing_coordinates() =>
        Assert.Equal(DBNull.Value, Scalar("SELECT geo_distance_m(NULL, 13.4, 53.5, 9.9)"));

    [Fact]
    public void Hours_between_parses_ef_core_datetime_text()
    {
        var hours = Convert.ToDouble(Scalar("SELECT hours_between('2026-11-27 08:00:00', '2026-11-27 11:59:59.9990000')"));
        Assert.Equal(3, hours);
    }
}
