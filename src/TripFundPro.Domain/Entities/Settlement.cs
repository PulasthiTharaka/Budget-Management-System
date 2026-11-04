using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// A payment between two members that clears debt. Suggested transfers are computed on the fly by
/// <see cref="Services.SettlementOptimizer"/>; a Settlement row is created when someone records (or pledges) a payment.
/// Only rows with <see cref="IsSettled"/> = true affect balances.
/// </summary>
public class Settlement : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public Guid FromMemberId { get; set; }
    public EventMember? FromMember { get; set; }

    public Guid ToMemberId { get; set; }
    public EventMember? ToMember { get; set; }

    public decimal Amount { get; set; }
    public bool IsSettled { get; set; }
    public DateOnly? SettledDate { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public string? PaymentReference { get; set; }
    public string? Notes { get; set; }

    public ICollection<ReceiptAttachment> Receipts { get; set; } = [];

    public void MarkSettled(DateOnly date, PaymentMethod? method, string? reference)
    {
        if (IsSettled) throw new DomainException("Settlement is already marked as paid.");
        IsSettled = true;
        SettledDate = date;
        PaymentMethod = method ?? PaymentMethod;
        PaymentReference = reference ?? PaymentReference;
    }
}
