using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Members;

namespace TripFundPro.Api.Endpoints;

internal static class EventEndpoints
{
    public static void MapEventEndpoints(this RouteGroupBuilder api)
    {
        var events = api.MapGroup("/events").WithTags("Events");

        events.MapGet("/", async (IEventService svc, CancellationToken ct) => TypedResults.Ok(await svc.GetMyEventsAsync(ct)))
            .WithSummary("List my events")
            .WithDescription("Events where the caller is an active member, newest first, with spend/collection totals.");

        events.MapGet("/{eventId:guid}", async (Guid eventId, IEventService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAsync(eventId, ct)))
            .WithSummary("Get an event");

        events.MapGet("/{eventId:guid}/dashboard", async (Guid eventId, IEventService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetDashboardAsync(eventId, ct)))
            .WithSummary("Dashboard: totals, category breakdown, balances, suggested settlements, recent expenses");

        events.MapPost("/", async (CreateEventRequest request, IEventService svc, CancellationToken ct) =>
            {
                var created = await svc.CreateAsync(request, ct);
                return TypedResults.Created($"/api/events/{created.Id}", created);
            })
            .WithSummary("Create an event")
            .WithDescription("The caller becomes the first organizer. Supply `id` to make the call idempotent.");

        events.MapPut("/{eventId:guid}", async (Guid eventId, UpdateEventRequest request, IEventService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.UpdateAsync(eventId, request, ct)))
            .WithSummary("Update event details (organizer)");

        events.MapPost("/{eventId:guid}/status", async (Guid eventId, ChangeEventStatusRequest request, IEventService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ChangeStatusAsync(eventId, request, ct)))
            .WithSummary("Change event status (organizer)")
            .WithDescription("Planning → Active → Settling → Closed. Spending is locked from Settling; everything is read-only once Closed.");

        events.MapDelete("/{eventId:guid}", async (Guid eventId, IEventService svc, CancellationToken ct) =>
            {
                await svc.DeleteAsync(eventId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Delete an event (organizer, soft delete)");

        // ── Members ──────────────────────────────────────────────────────────────────────────────
        var members = api.MapGroup("/events/{eventId:guid}/members").WithTags("Members");

        members.MapGet("/", async (Guid eventId, bool? includeInactive, IMemberService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListAsync(eventId, includeInactive ?? true, ct)))
            .WithSummary("List members");

        members.MapPost("/", async (Guid eventId, AddMemberRequest request, IMemberService svc, CancellationToken ct) =>
            {
                var m = await svc.AddAsync(eventId, request, ct);
                return TypedResults.Created($"/api/events/{eventId}/members/{m.Id}", m);
            })
            .WithSummary("Add a member (organizer)")
            .WithDescription("Guests need only a name. If `email` matches a registered account and `linkToAccount` is true, the account gets access.");

        members.MapPut("/{memberId:guid}", async (Guid eventId, Guid memberId, UpdateMemberRequest request, IMemberService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.UpdateAsync(eventId, memberId, request, ct)))
            .WithSummary("Update a member (organizer)");

        members.MapDelete("/{memberId:guid}", async (Guid eventId, Guid memberId, IMemberService svc, CancellationToken ct) =>
                TypedResults.Ok(new { outcome = await svc.RemoveAsync(eventId, memberId, ct) }))
            .WithSummary("Remove a member (organizer)")
            .WithDescription("Members with any transaction history are deactivated instead of removed. Returns `Removed` or `Deactivated`.");
    }
}
