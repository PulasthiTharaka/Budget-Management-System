using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// A participant of an event. Either linked to a registered user (<see cref="UserId"/>) or a guest who only
/// has a display name and contact details. Guests can be linked to an account later.
/// </summary>
public class EventMember : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    /// <summary>ASP.NET Identity user id, null for guests.</summary>
    public string? UserId { get; set; }

    /// <summary>Name shown in reports (the "GuestName" for members without an account).</summary>
    public required string DisplayName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public MemberRole Role { get; set; } = MemberRole.Participant;

    /// <summary>Inactive members keep their history but cannot be added to new expenses.</summary>
    public bool IsActive { get; set; } = true;

    public bool IsOrganizer => Role == MemberRole.Organizer;
}
