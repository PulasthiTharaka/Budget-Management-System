using Microsoft.AspNetCore.Identity;

namespace TripFundPro.Infrastructure.Identity;

/// <summary>Registered account. Event-level roles live on <c>EventMember</c>; only system roles live in Identity.</summary>
public class ApplicationUser : IdentityUser
{
    [PersonalData]
    public string? DisplayName { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>System-wide roles (event Organizer/Participant is per event, see <c>MemberRole</c>).</summary>
public static class SystemRoles
{
    public const string Admin = "Admin";
}

/// <summary>
/// Rotating refresh token for mobile clients. Only a SHA-256 hash is stored, so a database leak does not expose
/// usable tokens. Each refresh revokes the presented token and issues a new one; presenting a revoked token
/// revokes the whole family (token-theft detection).
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string UserId { get; set; }
    public required string TokenHash { get; set; }
    public Guid FamilyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? ReplacedByHash { get; set; }
    public string? DeviceName { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}
