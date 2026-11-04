using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Common;

/// <summary>Result of an access check: the event plus the caller's membership (null for system admins).</summary>
public sealed record EventAccessContext(Event Event, EventMember? Membership, bool IsAdmin)
{
    public bool IsOrganizer => IsAdmin || Membership?.Role == MemberRole.Organizer;
    public Guid? MemberId => Membership?.Id;
}

/// <summary>
/// Event-level authorisation. Roles are per event: a user can organise one trip and be a participant in another.
/// Non-members get a 404 (not 403) so event ids cannot be probed.
/// </summary>
public sealed class EventAccess(ICurrentUser currentUser)
{
    public async Task<EventAccessContext> RequireMemberAsync(IAppDbContext db, Guid eventId, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenException("Authentication required.");

        var evt = await db.Events.FirstOrDefaultAsync(e => e.Id == eventId, ct)
                  ?? throw new NotFoundException("Event", eventId);

        var membership = await db.EventMembers
            .FirstOrDefaultAsync(m => m.EventId == eventId && m.UserId == userId && m.IsActive, ct);

        if (membership is null && !currentUser.IsAdmin)
            throw new NotFoundException("Event", eventId);

        return new EventAccessContext(evt, membership, currentUser.IsAdmin);
    }

    public async Task<EventAccessContext> RequireOrganizerAsync(IAppDbContext db, Guid eventId, CancellationToken ct)
    {
        var ctx = await RequireMemberAsync(db, eventId, ct);
        if (!ctx.IsOrganizer) throw new ForbiddenException("Only event organizers can perform this action.");
        return ctx;
    }
}
