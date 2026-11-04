using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// Money collected up-front into the group fund (the spec's "FundCollection / Advance").
/// </summary>
/// <remarks>
/// Every advance records <b>who paid</b> (<see cref="MemberId"/>) and <b>who is holding the cash</b>
/// (<see cref="ReceivedByMemberId"/>, normally the organizer/treasurer). Expenses later paid out of that pool are recorded
/// with the treasurer as payer. This keeps the ledger double-entry and the sum of all net balances exactly zero.
/// </remarks>
public class Advance : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public Guid MemberId { get; set; }
    public EventMember? Member { get; set; }

    public Guid ReceivedByMemberId { get; set; }
    public EventMember? ReceivedByMember { get; set; }

    public AdvanceType Type { get; set; } = AdvanceType.Contribution;

    /// <summary>Always positive. Direction comes from <see cref="Type"/>.</summary>
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public DateOnly Date { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }

    public ICollection<ReceiptAttachment> Receipts { get; set; } = [];

    /// <summary>Contribution = +Amount, Refund = −Amount.</summary>
    public decimal SignedAmount => Type == AdvanceType.Refund ? -Amount : Amount;
}
