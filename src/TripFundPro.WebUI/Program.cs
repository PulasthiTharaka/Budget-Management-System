using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripFundPro.Application;
using TripFundPro.Application.Abstractions;
using TripFundPro.Infrastructure;
using TripFundPro.Infrastructure.Identity;
using TripFundPro.Infrastructure.Persistence;
using TripFundPro.WebUI.Components;
using TripFundPro.WebUI.Components.Account;
using TripFundPro.WebUI.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Blazor (Interactive Server) ───────────────────────────────────────────────────────────────────
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// ── Application layers ────────────────────────────────────────────────────────────────────────────
// The web UI calls the Application services in-process (no HTTP hop); the REST API host serves mobile clients.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<BlazorCurrentUser>();
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<BlazorCurrentUser>());
builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, UserCircuitHandler>());
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

// ── Identity (cookie auth) ────────────────────────────────────────────────────────────────────────
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();
builder.Services.AddAuthorization();

builder.Services.AddTripFundIdentityCore().AddSignInManager();
builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

// ── Rate limiting ─────────────────────────────────────────────────────────────────────────────────
// The public share page (/s/{token}) is anonymous. It renders statically, so every lookup is an HTTP request and
// this per-IP limit (the same "public" policy as the API) makes guessing tokens pointless.
var publicPerMinute = builder.Configuration.GetValue("RateLimits:PublicPerMinute", 60);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("public", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = publicPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    await app.Services.InitializeDatabaseAsync();

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();
app.UseRateLimiter();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();

// Receipt viewer + report downloads.
app.MapFileEndpoints();

app.Run();
