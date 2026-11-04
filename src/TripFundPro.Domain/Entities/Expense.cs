using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.Domain.Entities;

/// <summary>An out-of-pocket payment made by one member on behalf of some (or all) of the group.</summary>
public class Expense : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public Guid PayerMemberId { get; set; }
    public EventMember? PayerMember { get; set; }

    public Guid CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }

    public required string Title { get; set; }
    public decimal TotalAmount { get; set; }
    public DateOnly ExpenseDate { get; set; }
    public string? Notes { get; set; }
    public SplitType SplitType { get; set; } = SplitType.Equal;

    public ICollection<ExpenseSplit> Splits { get; set; } = [];
    public ICollection<ReceiptAttachment> Receipts { get; set; } = [];

    /// <summary>
    /// Recalculates the split rows. Amounts are allocated in cents with the largest-remainder method, so the
    /// shares always add up to <see cref="TotalAmount"/> exactly.
    /// </summary>
    public void ApplySplits(SplitType splitType, IReadOnlyList<SplitInput> inputs)
    {
        var results = SplitCalculator.Calculate(TotalAmount, splitType, inputs);

        SplitType = splitType;
        Splits.Clear();
        foreach (var r in results)
        {
            Splits.Add(new ExpenseSplit
            {
                ExpenseId = Id,
                MemberId = r.MemberId,
                ShareAmount = r.ShareAmount,
                Percentage = r.Percentage,
                Units = r.Units,
                Notes = r.Notes,
            });
        }
    }
}
