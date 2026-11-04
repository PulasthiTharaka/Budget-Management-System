using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using TripFundPro.Api.Auth;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.Api.Endpoints;

public sealed record RegisterRequest(string Email, string Password, string? DisplayName, string? DeviceName = null);
public sealed record LoginRequest(string Email, string Password, string? DeviceName = null);
public sealed record RefreshRequest(string RefreshToken);

internal static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Auth").RequireRateLimiting("auth");

        g.MapPost("/register", Register).AllowAnonymous()
            .WithSummary("Create an account and sign in")
            .WithDescription("Returns a JWT access token and a refresh token. The password needs 8+ characters with upper, lower and a digit.");

        g.MapPost("/login", Login).AllowAnonymous()
            .WithSummary("Sign in with email and password");

        g.MapPost("/refresh", Refresh).AllowAnonymous()
            .WithSummary("Exchange a refresh token for a new token pair")
            .WithDescription("Refresh tokens rotate: the old one is revoked. Re-using a revoked token revokes every token of that login session.");

        g.MapPost("/logout", Logout).RequireAuthorization()
            .WithSummary("Revoke a refresh token");

        g.MapGet("/me", Me).RequireAuthorization()
            .WithSummary("The signed-in user");
    }

    private static async Task<Results<Ok<TokenResponse>, ValidationProblem>> Register(
        RegisterRequest request, UserManager<ApplicationUser> users, TokenService tokens, CancellationToken ct)
    {
        var user = new ApplicationUser
        {
            UserName = request.Email.Trim(),
            Email = request.Email.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim(),
        };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return TypedResults.ValidationProblem(result.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));

        return TypedResults.Ok(await tokens.IssueAsync(user, request.DeviceName, ct: ct));
    }

    private static async Task<Results<Ok<TokenResponse>, UnauthorizedHttpResult>> Login(
        LoginRequest request, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, TokenService tokens, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null) return TypedResults.Unauthorized();

        // CheckPasswordSignInAsync applies lockout rules without issuing a cookie.
        var check = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!check.Succeeded) return TypedResults.Unauthorized();

        return TypedResults.Ok(await tokens.IssueAsync(user, request.DeviceName, ct: ct));
    }

    private static async Task<Results<Ok<TokenResponse>, UnauthorizedHttpResult>> Refresh(
        RefreshRequest request, TokenService tokens, CancellationToken ct)
    {
        var issued = await tokens.RefreshAsync(request.RefreshToken, ct);
        return issued is null ? TypedResults.Unauthorized() : TypedResults.Ok(issued);
    }

    private static async Task<NoContent> Logout(RefreshRequest request, TokenService tokens, CancellationToken ct)
    {
        await tokens.RevokeAsync(request.RefreshToken, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<UserInfo>, UnauthorizedHttpResult>> Me(ClaimsPrincipal principal, UserManager<ApplicationUser> users)
    {
        var id = principal.FindFirstValue(JwtClaims.Subject);
        var user = id is null ? null : await users.FindByIdAsync(id);
        if (user is null) return TypedResults.Unauthorized();
        return TypedResults.Ok(new UserInfo(user.Id, user.Email ?? "", user.DisplayName, (await users.GetRolesAsync(user)).ToList()));
    }
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty();
        RuleFor(x => x.DisplayName).MaximumLength(100);
    }
}
