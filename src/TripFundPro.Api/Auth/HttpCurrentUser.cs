using System.Security.Claims;
using TripFundPro.Application.Abstractions;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.Api.Auth;

/// <summary>Reads the caller from the JWT on the current request.</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    public string? UserId => User?.FindFirstValue(JwtClaims.Subject) ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);
    public string? Email => User?.FindFirstValue(JwtClaims.Email);
    public string? Name => User?.FindFirstValue(JwtClaims.Name) ?? Email;
    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;
    public bool IsAdmin => User?.IsInRole(SystemRoles.Admin) == true;
}

internal static class JwtClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
}
