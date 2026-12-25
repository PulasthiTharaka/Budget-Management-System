using FluentValidation;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.Application.Features.Settlements;

/// <summary>Per-member ledger position. <c>Net</c> &gt; 0 → gets money back; &lt; 0 → owes.</summary>
public sealed record BalanceDto(
    Guid MemberId,
    string DisplayName,
    bool IsActive,
    decimal AdvancesPaid,
    decimal FundsHeld,
    decimal ExpensesPaid,
    decimal ExpenseShare,
    decimal SettlementsPaid,
    decimal SettlementsReceived,
    decimal TotalPaid,
    decimal TotalOwed,
    decimal Net);

public sealed record TransferDto(Guid FromMemberId, string FromName, Guid ToMemberId, string ToName, decimal Amount);

public sealed record BalanceSheetDto(
    Guid EventId,
    string Currency,
    decimal TotalSpent,
    decimal TotalCollected,
    IReadOnlyList<BalanceDto> Balances,
    IReadOnlyList<TransferDto> SuggestedTransfers);

public sealed record SettlementDto(
    Guid Id,
    Guid EventId,
    Guid FromMemberId,
    string FromName,
    Guid ToMemberId,
    string ToName,
    decimal Amount,
    SettlementStatus Status,
    DateOnly? SettledDate,
    PaymentMethod? PaymentMethod,
    string? PaymentReference,
    string? Notes,
    IReadOnlyList<ReceiptDto> Receipts,
    DateTimeOffset CreatedAt,
    ulong RowVersion,
    DateTimeOffset? ConfirmedAt = null,
    string? DisputeReason = null)
{
    /// <summary>True when the payment is confirmed and counts toward balances.</summary>
    public bool IsSettled => Status == SettlementStatus.Confirmed;
}

/// <param name="IsSettled">
/// true = the money has been sent; false = a pledged / planned payment. A sent payment recorded by the recipient or an
/// organizer is confirmed at once; one recorded by the payer waits for the recipient to confirm it.
/// </param>
/// <param name="Id">Optional client-generated id (idempotent create for offline clients).</param>
public sealed record RecordSettlementRequest(
    Guid FromMemberId,
    Guid ToMemberId,
    decimal Amount,
    bool IsSettled = true,
    DateOnly? SettledDate = null,
    PaymentMethod? PaymentMethod = null,
    string? PaymentReference = null,
    string? Notes = null,
    Guid? Id = null);

public sealed record MarkSettlementPaidRequest(
    DateOnly? SettledDate = null,
    PaymentMethod? PaymentMethod = null,
    string? PaymentReference = null,
    ulong? RowVersion = null);

/// <param name="RowVersion">The version the client last saw (409 when stale).</param>
public sealed record ConfirmSettlementRequest(ulong? RowVersion = null);

/// <param name="Reason">Why the money is thought not to have arrived; shown to the payer.</param>
public sealed record DisputeSettlementRequest(string Reason, ulong? RowVersion = null);

/// <summary>
/// One "who pays whom" card: a suggested transfer, where the recipient wants to be paid, and any payment between the
/// two that is already on its way (recorded but not yet confirmed).
/// </summary>
public sealed record SettleUpCardDto(
    Guid FromMemberId,
    string FromName,
    Guid ToMemberId,
    string ToName,
    decimal Amount,
    bool IPay,
    bool IReceive,
    IReadOnlyList<PaymentDetailDto> RecipientPaymentDetails,
    IReadOnlyList<SettlementDto> InFlight);

/// <param name="MyNet">The caller's net balance (positive = gets money back); null for admins who are not members.</param>
/// <param name="AwaitingMyConfirmation">Payments sent to the caller that they still need to confirm or dispute.</param>
public sealed record SettleUpDto(
    Guid EventId,
    string Currency,
    Guid? MyMemberId,
    decimal? MyNet,
    IReadOnlyList<SettleUpCardDto> Cards,
    IReadOnlyList<SettlementDto> AwaitingMyConfirmation,
    IReadOnlyList<SettlementDto> Disputed);

internal static class SettlementMappings
{
    public static BalanceDto ToDto(this MemberBalance b) => new(
        b.MemberId, b.DisplayName, b.IsActive, b.AdvancesPaid, b.FundsHeld, b.ExpensesPaid, b.ExpenseShare,
        b.SettlementsPaid, b.SettlementsReceived, b.TotalPaid, b.TotalOwed, b.Net);
}

public sealed class RecordSettlementValidator : AbstractValidator<RecordSettlementRequest>
{
    public RecordSettlementValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(18, 2, true);
        RuleFor(x => x.ToMemberId).NotEqual(x => x.FromMemberId).WithMessage("A member cannot pay themselves.");
        RuleFor(x => x.PaymentReference).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public sealed class DisputeSettlementValidator : AbstractValidator<DisputeSettlementRequest>
{
    public DisputeSettlementValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}
