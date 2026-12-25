using TripFundPro.Domain.Common;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// A spending cap for one expense category within one event (for example Food: LKR 40,000). Progress against it is
/// classified by <see cref="Services.BudgetAnalyzer"/>.
/// </summary>
public class EventCategoryBudget : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public Guid CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    /// <summary>Cap in the event's base currency. Zero means "no spending expected".</summary>
    public decimal Amount { get; set; }

    public void SetAmount(decimal amount)
    {
        if (amount < 0) throw new DomainException("A category budget cannot be negative.");
        if (!Money.HasValidScale(amount)) throw new DomainException("A category budget can have at most two decimal places.");
        Amount = amount;
    }
}
