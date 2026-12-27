using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Events;

public interface IEventService
{
    Task<IReadOnlyList<EventSummaryDto>> GetMyEventsAsync(CancellationToken ct = default);
    Task<EventDto> GetAsync(Guid eventId, CancellationToken ct = default);
    Task<EventDashboardDto> GetDashboardAsync(Guid eventId, CancellationToken ct = default);
    Task<EventDto> CreateAsync(CreateEventRequest request, CancellationToken ct = default);
    Task<EventDto> UpdateAsync(Guid eventId, UpdateEventRequest request, CancellationToken ct = default);
    Task<EventDto> ChangeStatusAsync(Guid eventId, ChangeEventStatusRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid eventId, CancellationToken ct = default);
}

internal sealed class EventService(
    IAppDbContextFactory dbFactory,
    ICurrentUser currentUser,
    EventAccess access,
    IValidator<CreateEventRequest> createValidator,
    IValidator<UpdateEventRequest> updateValidator) : IEventService
{
    public async Task<IReadOnlyList<EventSummaryDto>> GetMyEventsAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenException("Authentication required.");
        await using var db = await dbFactory.CreateAsync(ct);

        return await db.EventMembers.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive && !m.Event!.IsDeleted)
            .OrderByDescending(m => m.Event!.StartDate)
            .Select(m => new EventSummaryDto(
                m.EventId,
                m.Event!.Title,
                m.Event.StartDate,
                m.Event.EndDate,
                m.Event.Status,
                m.Event.Budget,
                m.Event.Currency,
                m.Event.Members.Count(x => x.IsActive && !x.IsDeleted),
                m.Event.Expenses.Where(e => !e.IsDeleted).Sum(e => (decimal?)e.TotalAmount) ?? 0,
                m.Event.Advances.Where(a => !a.IsDeleted)
                    .Sum(a => (decimal?)(a.Type == AdvanceType.Refund ? -a.Amount : a.Amount)) ?? 0,
                m.Role))
            .ToListAsync(ct);
    }

    public async Task<EventDto> GetAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        return ctx.Event.ToDto(ctx);
    }

    public async Task<EventDashboardDto> GetDashboardAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);

        var spent = ledger.TotalSpent;
        var budget = ctx.Event.Budget;
        var activeMembers = ledger.Members.Count(m => m.IsActive && !m.IsDeleted);

        var recent = ledger.Expenses
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.CreatedAt)
            .Take(8)
            .Select(e => e.ToListItem(ledger.NameOf(e.PayerMemberId)))
            .ToList();

        return new EventDashboardDto(
            ctx.Event.ToDto(ctx),
            spent,
            ledger.TotalCollected,
            budget is null ? null : budget - spent,
            budget is > 0 ? Math.Round(spent / budget.Value * 100, 1) : null,
            activeMembers == 0 ? 0 : Math.Round(spent / activeMembers, 2),
            activeMembers,
            ledger.Expenses.Count,
            CategoryBreakdown(ledger),
            ledger.BalanceDtos(),
            ledger.TransferDtos(),
            recent);
    }

    internal static IReadOnlyList<CategoryTotalDto> CategoryBreakdown(EventLedger ledger)
    {
        var total = ledger.TotalSpent;
        return ledger.Expenses
            // By id: untracked expenses each carry their own copy of the category.
            .GroupBy(e => e.CategoryId, (_, expenses) => (Category: expenses.First().Category!, Expenses: expenses.ToList()))
            .Select(g => new CategoryTotalDto(
                g.Category.Id, g.Category.Name, g.Category.Icon, g.Category.Color,
                g.Expenses.Sum(e => e.TotalAmount), g.Expenses.Count,
                total == 0 ? 0 : Math.Round(g.Expenses.Sum(e => e.TotalAmount) / total * 100, 1)))
            .OrderByDescending(c => c.Amount)
            .ToList();
    }

    public async Task<EventDto> CreateAsync(CreateEventRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);
        var userId = currentUser.UserId ?? throw new ForbiddenException("Authentication required.");
        await using var db = await dbFactory.CreateAsync(ct);

        // Idempotent replay: the offline client may resend the same create after a timeout.
        if (request.Id is { } clientId)
        {
            var existing = await db.Events.IgnoreQueryFilters().FirstOrDefaultAsync(e => e.Id == clientId, ct);
            if (existing is not null)
            {
                if (existing.CreatedBy != userId) throw new ConflictException("An event with this id already exists.");
                return await GetAsync(clientId, ct);
            }
        }

        var evt = new Event
        {
            Id = request.Id ?? Guid.CreateVersion7(),
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Budget = request.Budget,
            Currency = request.Currency.ToUpperInvariant(),
        };

        // The creator is automatically the first organizer.
        var organizer = new EventMember
        {
            EventId = evt.Id,
            UserId = userId,
            DisplayName = string.IsNullOrWhiteSpace(request.OrganizerDisplayName)
                ? currentUser.Name ?? currentUser.Email ?? "Organizer"
                : request.OrganizerDisplayName.Trim(),
            Email = currentUser.Email,
            Phone = request.OrganizerPhone,
            Role = MemberRole.Organizer,
        };
        evt.Members.Add(organizer);

        db.Events.Add(evt);
        await db.SaveChangesAsync(ct);

        return evt.ToDto(new EventAccessContext(evt, organizer, currentUser.IsAdmin));
    }

    public async Task<EventDto> UpdateAsync(Guid eventId, UpdateEventRequest request, CancellationToken ct = default)
    {
        await updateValidator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        var evt = ctx.Event;
        Concurrency.EnsureVersion(evt, request.RowVersion);
        if (evt.IsLocked) throw new Domain.Common.DomainException("Closed or cancelled events cannot be edited.");

        var currency = request.Currency.ToUpperInvariant();
        // Every stored amount (and every locked exchange rate) is in the base currency, so it is fixed once money moves.
        if (currency != evt.Currency &&
            (await db.Expenses.AnyAsync(e => e.EventId == eventId, ct) ||
             await db.Advances.AnyAsync(a => a.EventId == eventId, ct) ||
             await db.Settlements.AnyAsync(s => s.EventId == eventId, ct) ||
             await db.CategoryBudgets.AnyAsync(b => b.EventId == eventId, ct)))
            throw new Domain.Common.DomainException("The event currency cannot be changed after money has been recorded.");

        evt.Title = request.Title.Trim();
        evt.Description = request.Description?.Trim();
        evt.StartDate = request.StartDate;
        evt.EndDate = request.EndDate;
        evt.Budget = request.Budget;
        evt.Currency = currency;

        await db.SaveChangesAsync(ct);
        return evt.ToDto(ctx);
    }

    public async Task<EventDto> ChangeStatusAsync(Guid eventId, ChangeEventStatusRequest request, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        ctx.Event.ChangeStatus(request.Status);
        await db.SaveChangesAsync(ct);
        return ctx.Event.ToDto(ctx);
    }

    public async Task DeleteAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        db.Events.Remove(ctx.Event); // converted to a soft delete by the audit interceptor
        await db.SaveChangesAsync(ct);
    }
}

internal static class EventMappings
{
    public static EventDto ToDto(this Event e, EventAccessContext ctx) => new(
        e.Id, e.Title, e.Description, e.StartDate, e.EndDate, e.Status, e.Budget, e.Currency,
        e.CreatedAt, e.CreatedBy, e.RowVersion,
        ctx.IsAdmin && ctx.Membership is null ? MemberRole.Organizer : ctx.Membership?.Role,
        ctx.MemberId);
}
