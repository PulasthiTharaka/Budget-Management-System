using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Entities;

/// <summary>A trip, farewell, get-together or any other activity whose shared money is being tracked.</summary>
public class Event : BaseEntity
{
    public required string Title { get; set; }
    public string? Description { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public EventStatus Status { get; set; } = EventStatus.Planning;
    public decimal? Budget { get; set; }

    /// <summary>
    /// The event's <b>base currency</b> (ISO-4217, e.g. LKR). Expenses may be paid in other currencies, but they are
    /// converted at a locked rate, so balances, budgets, advances and settlements are always in this currency.
    /// </summary>
    public string Currency { get; set; } = "LKR";

    public ICollection<EventMember> Members { get; set; } = [];
    public ICollection<Advance> Advances { get; set; } = [];
    public ICollection<Expense> Expenses { get; set; } = [];
    public ICollection<Settlement> Settlements { get; set; } = [];
    public ICollection<EventCategoryBudget> CategoryBudgets { get; set; } = [];

    /// <summary>Closed/cancelled events are read-only.</summary>
    public bool IsLocked => Status is EventStatus.Closed or EventStatus.Cancelled;

    /// <summary>Advances and expenses may only be changed while the event is Planning or Active.</summary>
    public bool AcceptsSpending => Status is EventStatus.Planning or EventStatus.Active;

    public void EnsureAcceptsSpending()
    {
        if (!AcceptsSpending)
            throw new DomainException($"Event is '{Status}'. Advances and expenses can only be changed while it is Planning or Active.");
    }

    public void EnsureAcceptsSettlements()
    {
        if (IsLocked)
            throw new DomainException($"Event is '{Status}' and is read-only.");
    }

    private static readonly Dictionary<EventStatus, EventStatus[]> AllowedTransitions = new()
    {
        [EventStatus.Planning] = [EventStatus.Active, EventStatus.Cancelled],
        [EventStatus.Active] = [EventStatus.Planning, EventStatus.Settling, EventStatus.Cancelled],
        [EventStatus.Settling] = [EventStatus.Active, EventStatus.Closed],
        [EventStatus.Closed] = [EventStatus.Settling],
        [EventStatus.Cancelled] = [EventStatus.Planning],
    };

    public void ChangeStatus(EventStatus next)
    {
        if (next == Status) return;
        if (!AllowedTransitions[Status].Contains(next))
            throw new DomainException($"Cannot move an event from '{Status}' to '{next}'.");
        Status = next;
    }
}
