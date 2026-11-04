using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TripFundPro.Infrastructure.Persistence;

namespace TripFundPro.Infrastructure.Identity;

/// <summary>Identity settings shared by the API (JWT) and the WebUI (cookies) so both hosts treat accounts the same.</summary>
public static class IdentityConfiguration
{
    /// <summary>Claim carrying <see cref="ApplicationUser.DisplayName"/> in cookie principals.</summary>
    public const string DisplayNameClaim = "display_name";

    /// <summary>Identity schema v3 adds passkey (WebAuthn) support.</summary>
    public static readonly Version SchemaVersion = IdentitySchemaVersions.Version3;

    public static void Configure(IdentityOptions options)
    {
        options.Stores.SchemaVersion = SchemaVersion;
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        // Turn on once an IEmailSender is configured; until then accounts sign in immediately.
        options.SignIn.RequireConfirmedAccount = false;
    }

    /// <summary>Adds Identity core + EF stores + roles. Each host adds its own authentication scheme on top.</summary>
    public static IdentityBuilder AddTripFundIdentityCore(this IServiceCollection services) =>
        services.AddIdentityCore<ApplicationUser>(Configure)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();
}
