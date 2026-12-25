namespace TripFundPro.Domain.Entities;

/// <summary>
/// One line of an itemized bill (for example "Seafood platter", 4,500, shared by Amali and Nimal). Owned by
/// <see cref="Expense"/> like <see cref="ExpenseSplit"/>: rows are replaced on every edit and travel inside the expense
/// payload during sync.
/// </summary>
public class ExpenseItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ExpenseId { get; set; }
    public Expense? Expense { get; set; }

    public required string Name { get; set; }

    /// <summary>Line amount in the expense's own currency (before tax, tip or discount).</summary>
    public decimal Amount { get; set; }

    /// <summary>Members sharing this line equally. Stored as a JSON array.</summary>
    public List<Guid> MemberIds { get; set; } = [];

    public int SortOrder { get; set; }
}
