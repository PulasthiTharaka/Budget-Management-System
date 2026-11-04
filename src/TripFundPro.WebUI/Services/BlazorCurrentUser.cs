using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using TripFundPro.Application.Abstractions;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.WebUI.Services;

/// <summary>
/// <see cref="ICurrentUser"/> for Blazor Server. During static/prerendered requests the user comes from HttpContext;
/// inside an interactive circuit (where HttpContext is not reliable) it comes from the circuit's authentication state,
/// pushed in by <see cref="UserCircuitHandler"/>.
/// </summary>
internal sealed class BlazorCurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal? _circuitUser;

    internal void SetUser(ClaimsPrincipal user) => _circuitUser = user;

    private ClaimsPrincipal? User => _circuitUser ?? http.HttpContext?.User;

    public string? UserId => User?.FindFirstValue(ClaimTypes.NameIdentifier);
    public string? Email => User?.FindFirstValue(ClaimTypes.Email) ?? User?.Identity?.Name;
    public string? Name => User?.FindFirstValue(IdentityConfiguration.DisplayNameClaim) ?? Email;
    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;
    public bool IsAdmin => User?.IsInRole(SystemRoles.Admin) == true;
}

/// <summary>Keeps <see cref="BlazorCurrentUser"/> in sync with the circuit's authentication state.</summary>
internal sealed class UserCircuitHandler(AuthenticationStateProvider authProvider, BlazorCurrentUser currentUser)
    : CircuitHandler, IDisposable
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        authProvider.AuthenticationStateChanged += OnAuthenticationChanged;
        return base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next) =>
        async context =>
        {
            currentUser.SetUser((await authProvider.GetAuthenticationStateAsync()).User);
            await next(context);
        };

    private void OnAuthenticationChanged(Task<AuthenticationState> task) =>
        _ = UpdateAsync(task);

    private async Task UpdateAsync(Task<AuthenticationState> task) => currentUser.SetUser((await task).User);

    public void Dispose() => authProvider.AuthenticationStateChanged -= OnAuthenticationChanged;
}
