using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// Applies pending migrations and makes sure the Admin role exists. If <c>Seed:AdminEmail</c> is configured and
    /// that account exists, it is put in the Admin role. Intended for development / single-instance deployments;
    /// in multi-instance production run <c>dotnet ef database update</c> (or a migration bundle) in the pipeline instead.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer));

        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(ct);
        logger.LogInformation("Database migrated.");

        var roles = sp.GetService<RoleManager<IdentityRole>>();
        if (roles is not null && !await roles.RoleExistsAsync(SystemRoles.Admin))
            await roles.CreateAsync(new IdentityRole(SystemRoles.Admin));

        var adminEmail = sp.GetRequiredService<IConfiguration>()["Seed:AdminEmail"];
        var users = sp.GetService<UserManager<ApplicationUser>>();
        if (users is not null && !string.IsNullOrWhiteSpace(adminEmail) &&
            await users.FindByEmailAsync(adminEmail) is { } admin && !await users.IsInRoleAsync(admin, SystemRoles.Admin))
        {
            await users.AddToRoleAsync(admin, SystemRoles.Admin);
            logger.LogInformation("Granted Admin role to {Email}.", adminEmail);
        }
    }
}
