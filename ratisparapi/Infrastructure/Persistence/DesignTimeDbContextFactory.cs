using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace ratisparapi.Infrastructure.Persistence;

/// <summary>
/// Used only by `dotnet ef` to create migrations without starting the web host.
/// The connection string is read from RATISPAR_MIGRATIONS_CONNECTION when present,
/// otherwise from the same appsettings files used by the web host.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var cs = Environment.GetEnvironmentVariable("RATISPAR_MIGRATIONS_CONNECTION")
                 ?? configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(cs))
            throw new InvalidOperationException(
                "No database connection string configured. Set RATISPAR_MIGRATIONS_CONNECTION or ConnectionStrings:DefaultConnection.");
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(cs, sql => sql.UseNetTopologySuite().MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;
        return new AppDbContext(options, TimeProvider.System);
    }
}
