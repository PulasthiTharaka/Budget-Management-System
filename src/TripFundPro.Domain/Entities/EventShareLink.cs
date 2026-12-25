using TripFundPro.Domain.Common;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// A revocable, read-only public link to an event's balances and expenses, for participants without an account.
/// </summary>
/// <remarks>
/// Only the SHA-256 hash of the token is stored (see <see cref="Services.ShareTokens"/>), so a database leak does not
/// reveal working links. The plain token is shown to the organizer once, when the link is created.
/// </remarks>
public class EventShareLink : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    /// <summary>Lower-case hex SHA-256 of the token.</summary>
    public required string TokenHash { get; set; }

    /// <summary>Organizer's note, for example "Family WhatsApp group".</summary>
    public string? Label { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastAccessedAt { get; set; }
    public int AccessCount { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);

    public void Revoke(DateTimeOffset now)
    {
        if (RevokedAt is not null) throw new DomainException("This link has already been revoked.");
        RevokedAt = now;
    }

    public void RecordAccess(DateTimeOffset now)
    {
        LastAccessedAt = now;
        AccessCount++;
    }
}
