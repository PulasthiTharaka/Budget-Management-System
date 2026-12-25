namespace TripFundPro.Domain.Entities;

/// <summary>
/// One participant's share of an expense. Owned by <see cref="Expense"/>: the rows are replaced whenever the expense
/// is edited, and they travel inside the expense payload during sync (so they need no own audit/tombstone columns).
/// </summary>
public class ExpenseSplit
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ExpenseId { get; set; }
    public Expense? Expense { get; set; }

    public Guid MemberId { get; set; }
    public EventMember? Member { get; set; }

    /// <summary>Final calculated amount this member owes for the expense, in the event's base currency.</summary>
    public decimal ShareAmount { get; set; }

    /// <summary>The same share in the expense's own currency. Equals <see cref="ShareAmount"/> for base-currency expenses.</summary>
    public decimal OriginalShareAmount { get; set; }

    /// <summary>Input percentage (Percentage split only).</summary>
    public decimal? Percentage { get; set; }

    /// <summary>Input weight (Shares split only).</summary>
    public decimal? Units { get; set; }

    public string? Notes { get; set; }
}
