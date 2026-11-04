using FluentValidation;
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
    bool IsSettled,
    DateOnly? SettledDate,
    PaymentMethod? PaymentMethod,
    string? PaymentReference,
    string? Notes,
    IReadOnlyList<ReceiptDto> Receipts,
    DateTimeOffset CreatedAt,
    ulong RowVersion);

/// <param name="IsSettled">true = the money has been paid; false = a pledged / planned payment.</param>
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
