using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// A payment between two members that clears debt. Suggested transfers are computed on the fly by
/// <see cref="Services.SettlementOptimizer"/>; a Settlement row is created when someone pledges or records a payment.
/// </summary>
/// <remarks>
/// Workflow: <c>Pending → Paid → Confirmed</c>, with <c>Paid → Disputed → Paid</c> when the money did not arrive.
/// Only <see cref="SettlementStatus.Confirmed"/> rows affect balances (<see cref="IsSettled"/>), so a payer cannot clear
/// their own debt until the recipient (or an organizer, for members without an account) confirms receipt.
/// </remarks>
public class Settlement : BaseEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }

    public Guid FromMemberId { get; set; }
    public EventMember? FromMember { get; set; }

    public Guid ToMemberId { get; set; }
    public EventMember? ToMember { get; set; }

    public decimal Amount { get; set; }
    public SettlementStatus Status { get; set; } = SettlementStatus.Pending;

    /// <summary>Date the payer says the money was sent.</summary>
    public DateOnly? SettledDate { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public string? PaymentReference { get; set; }
    public string? Notes { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>User id of whoever confirmed receipt (the recipient or an organizer).</summary>
    public string? ConfirmedBy { get; set; }

    /// <summary>Why the recipient disputed the payment. Cleared when the payer marks it paid again.</summary>
    public string? DisputeReason { get; set; }

    public ICollection<ReceiptAttachment> Receipts { get; set; } = [];

    /// <summary>True when the payment counts toward balances.</summary>
    public bool IsSettled => Status == SettlementStatus.Confirmed;

    /// <summary>The payer records that the money was sent. Allowed from Pending, or again after a dispute.</summary>
    public void MarkPaid(DateOnly date, PaymentMethod? method, string? reference)
    {
        if (Status is not (SettlementStatus.Pending or SettlementStatus.Disputed))
            throw new DomainException(Status == SettlementStatus.Confirmed
                ? "This payment is already confirmed."
                : "This payment is already marked as paid and is waiting for confirmation.");

        Status = SettlementStatus.Paid;
        SettledDate = date;
        PaymentMethod = method ?? PaymentMethod;
        PaymentReference = reference ?? PaymentReference;
        DisputeReason = null;
    }

    /// <summary>
    /// The recipient (or an organizer) confirms the money arrived. A pending or disputed payment can be confirmed
    /// directly, for example when cash was handed over in person.
    /// </summary>
    public void Confirm(DateOnly today, string? confirmedBy, DateTimeOffset now)
    {
        if (Status == SettlementStatus.Confirmed) throw new DomainException("This payment is already confirmed.");

        Status = SettlementStatus.Confirmed;
        SettledDate ??= today;
        ConfirmedAt = now;
        ConfirmedBy = confirmedBy;
        DisputeReason = null;
    }

    /// <summary>The recipient says the money has not arrived.</summary>
    public void Dispute(string reason)
    {
        if (Status != SettlementStatus.Paid)
            throw new DomainException("Only a payment marked as paid and awaiting confirmation can be disputed.");
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("Say why the payment is being disputed.");

        Status = SettlementStatus.Disputed;
        DisputeReason = reason.Trim();
    }

    /// <summary>Organizer correction: takes a confirmed payment back to Paid so it stops counting toward balances.</summary>
    public void RevokeConfirmation()
    {
        if (Status != SettlementStatus.Confirmed) throw new DomainException("Only a confirmed payment can be un-confirmed.");

        Status = SettlementStatus.Paid;
        ConfirmedAt = null;
        ConfirmedBy = null;
    }
}
