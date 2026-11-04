using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TripFundPro.Infrastructure.Identity;
using TripFundPro.Infrastructure.Persistence;

namespace TripFundPro.Api.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "TripFundPro";
    public string Audience { get; set; } = "TripFundPro.Clients";

    /// <summary>HMAC-SHA256 signing key, at least 32 bytes. Keep it in user-secrets / Key Vault, never in source control.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 30;
    public int RefreshTokenDays { get; set; } = 30;

    public SymmetricSecurityKey GetKey()
    {
        var bytes = Encoding.UTF8.GetBytes(SigningKey);
        if (bytes.Length < 32) throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes long.");
        return new SymmetricSecurityKey(bytes);
    }
}

public sealed record UserInfo(string Id, string Email, string? DisplayName, IReadOnlyList<string> Roles);

public sealed record TokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    UserInfo User)
{
    public string TokenType => "Bearer";
}

/// <summary>Issues short-lived JWT access tokens and rotating, hashed refresh tokens.</summary>
internal sealed class TokenService(
    IOptions<JwtOptions> options,
    UserManager<ApplicationUser> users,
    AppDbContext db,
    TimeProvider clock)
{
    private readonly JwtOptions _opt = options.Value;

    public async Task<TokenResponse> IssueAsync(ApplicationUser user, string? deviceName, Guid? familyId = null, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var roles = await users.GetRolesAsync(user);

        var claims = new List<Claim>
        {
            new(JwtClaims.Subject, user.Id),
            new(JwtClaims.Email, user.Email ?? ""),
            new(JwtClaims.Name, user.DisplayName ?? user.Email ?? ""),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        claims.AddRange(roles.Select(r => new Claim(JwtClaims.Role, r)));

        var accessExpires = now.AddMinutes(_opt.AccessTokenMinutes);
        var accessToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _opt.Issuer,
            Audience = _opt.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = accessExpires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_opt.GetKey(), SecurityAlgorithms.HmacSha256),
        });

        var refreshRaw = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        var refresh = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Hash(refreshRaw),
            FamilyId = familyId ?? Guid.CreateVersion7(),
            CreatedAt = now,
            ExpiresAt = now.AddDays(_opt.RefreshTokenDays),
            DeviceName = deviceName,
        };
        db.RefreshTokens.Add(refresh);
        await db.SaveChangesAsync(ct);

        return new TokenResponse(accessToken, accessExpires, refreshRaw, refresh.ExpiresAt,
            new UserInfo(user.Id, user.Email ?? "", user.DisplayName, roles.ToList()));
    }

    /// <summary>Rotates a refresh token. Returns null when the token is unknown, expired or revoked.</summary>
    public async Task<TokenResponse?> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var hash = Hash(refreshToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null) return null;

        if (stored.RevokedAt is not null)
        {
            // A rotated token was reused → likely stolen. Kill the whole family.
            await db.RefreshTokens
                .Where(t => t.FamilyId == stored.FamilyId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            return null;
        }
        if (stored.ExpiresAt <= now) return null;

        var user = await users.FindByIdAsync(stored.UserId);
        if (user is null || await users.IsLockedOutAsync(user)) return null;

        var issued = await IssueAsync(user, stored.DeviceName, stored.FamilyId, ct);
        stored.RevokedAt = now;
        stored.ReplacedByHash = Hash(issued.RefreshToken);
        await db.SaveChangesAsync(ct);
        return issued;
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken ct = default)
    {
        var hash = Hash(refreshToken);
        var now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
