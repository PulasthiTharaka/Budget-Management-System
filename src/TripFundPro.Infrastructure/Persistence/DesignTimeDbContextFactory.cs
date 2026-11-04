using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.Infrastructure.Persistence;

/// <summary>
/// Lets <c>dotnet ef migrations add</c> build the context without starting a host.
/// Set TRIPFUND_DESIGN_CONNECTION to target a specific server; the default is LocalDB.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("TRIPFUND_DESIGN_CONNECTION")
                         ?? "Server=(localdb)\\MSSQLLocalDB;Database=TripFundPro;Trusted_Connection=True;TrustServerCertificate=True";

        // Identity reads its schema version from IdentityOptions in the application service provider.
        // Mirror the hosts' setting (Version3 = passkeys) so migrations match runtime.
        var appServices = new ServiceCollection()
            .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentityConfiguration.SchemaVersion)
            .BuildServiceProvider();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseApplicationServiceProvider(appServices)
            .Options;
        return new AppDbContext(options);
    }
}
