using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ratisparapi.Infrastructure.Persistence;

/// <summary>
/// Used only by `dotnet ef` to create migrations without starting the web host.
/// The connection string is read from RATISPAR_MIGRATIONS_CONNECTION when present; `migrations add` never connects.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("RATISPAR_MIGRATIONS_CONNECTION")
                 ?? "Server=localhost;Database=ratispar_design;Trusted_Connection=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(cs, sql => sql.UseNetTopologySuite().MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;
        return new AppDbContext(options, TimeProvider.System);
    }
}
