using FluentValidation;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Expenses;

public sealed record ExpenseListItemDto(
    Guid Id,
    string Title,
    Guid CategoryId,
    string CategoryName,
    string CategoryIcon,
    string CategoryColor,
    Guid PayerMemberId,
    string PayerName,
    decimal TotalAmount,
    DateOnly ExpenseDate,
    SplitType SplitType,
    int ParticipantCount,
    int ReceiptCount,
    string CurrencyCode = "",
    decimal OriginalAmount = 0);

/// <param name="ShareAmount">Base currency.</param>
/// <param name="OriginalShareAmount">The expense's own currency.</param>
public sealed record ExpenseSplitDto(Guid MemberId, string MemberName, decimal ShareAmount, decimal? Percentage, decimal? Units, string? Notes,
    decimal OriginalShareAmount = 0);

/// <param name="Amount">In the expense's own currency.</param>
public sealed record ExpenseItemDto(Guid Id, string Name, decimal Amount, IReadOnlyList<Guid> MemberIds);

public sealed record ExpenseDto(
    Guid Id,
    Guid EventId,
    string Title,
    Guid CategoryId,
    string CategoryName,
    string CategoryIcon,
    Guid PayerMemberId,
    string PayerName,
    decimal TotalAmount,
    DateOnly ExpenseDate,
    string? Notes,
    SplitType SplitType,
    IReadOnlyList<ExpenseSplitDto> Splits,
    IReadOnlyList<ReceiptDto> Receipts,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    ulong RowVersion,
    string CurrencyCode = "",
    decimal OriginalAmount = 0,
    decimal ExchangeRate = 1,
    IReadOnlyList<ExpenseItemDto>? Items = null);

/// <summary>One participant in a split. Fill <c>Amount</c> (Exact), <c>Percentage</c> or <c>Units</c> (Shares) as the split type needs.</summary>
public sealed record SplitRequest(Guid MemberId, decimal? Amount = null, decimal? Percentage = null, decimal? Units = null, string? Notes = null);

/// <summary>One line of an itemized bill, shared equally by <paramref name="MemberIds"/>.</summary>
/// <param name="Amount">In the expense's currency.</param>
public sealed record ExpenseItemRequest(string Name, decimal Amount, IReadOnlyList<Guid> MemberIds);

/// <param name="TotalAmount">Amount paid, in <paramref name="CurrencyCode"/> (the event currency when that is omitted).</param>
/// <param name="Splits">
/// Participants. For an Equal split, an empty list means "all active members". For an Itemized split the participants
/// come from <paramref name="Items"/>; splits only carry optional notes.
/// </param>
/// <param name="Id">Optional client-generated id (idempotent create).</param>
/// <param name="RowVersion">For updates: the version the client edited.</param>
/// <param name="CurrencyCode">ISO-4217 code the expense was paid in. Null means the event currency.</param>
/// <param name="ExchangeRate">Event-currency units per one unit of <paramref name="CurrencyCode"/>. Required for a foreign currency.</param>
/// <param name="Items">Line items; required for an Itemized split.</param>
public sealed record SaveExpenseRequest(
    string Title,
    Guid PayerMemberId,
    Guid CategoryId,
    decimal TotalAmount,
    DateOnly ExpenseDate,
    SplitType SplitType,
    IReadOnlyList<SplitRequest> Splits,
    string? Notes = null,
    Guid? Id = null,
    ulong? RowVersion = null,
    string? CurrencyCode = null,
    decimal? ExchangeRate = null,
    IReadOnlyList<ExpenseItemRequest>? Items = null);

public sealed record ExpenseQuery(
    Guid? CategoryId = null,
    Guid? PayerMemberId = null,
    Guid? ParticipantMemberId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 50);

internal static class ExpenseMappings
{
    public static ExpenseListItemDto ToListItem(this Expense e, string payerName) => new(
        e.Id, e.Title, e.CategoryId, e.Category?.Name ?? "", e.Category?.Icon ?? "tag", e.Category?.Color ?? "#6c757d",
        e.PayerMemberId, payerName, e.TotalAmount, e.ExpenseDate, e.SplitType, e.Splits.Count, e.Receipts.Count(r => !r.IsDeleted),
        e.CurrencyCode, e.OriginalAmount);
}

public sealed class SaveExpenseValidator : AbstractValidator<SaveExpenseRequest>
{
    public SaveExpenseValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PayerMemberId).NotEmpty();
        RuleFor(x => x.CategoryId).NotEmpty();
        RuleFor(x => x.TotalAmount).GreaterThan(0).PrecisionScale(18, 2, true);
        RuleFor(x => x.SplitType).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.Splits).NotNull();
        RuleFor(x => x.Splits).NotEmpty().When(x => x.SplitType is not (SplitType.Equal or SplitType.Itemized))
            .WithMessage("Choose the participants for this split.");
        RuleFor(x => x.CurrencyCode).Length(3).Matches("^[A-Za-z]{3}$").When(x => x.CurrencyCode is not null)
            .WithMessage("Use a three-letter currency code, for example USD.");
        RuleFor(x => x.ExchangeRate).GreaterThan(0).PrecisionScale(18, 8, true).When(x => x.ExchangeRate is not null);
        RuleFor(x => x.Items).NotEmpty().When(x => x.SplitType == SplitType.Itemized)
            .WithMessage("Add at least one item to split the bill by item.");
        RuleFor(x => x.Items!.Count).LessThanOrEqualTo(200).When(x => x.Items is not null)
            .WithMessage("A bill can have at most 200 items.");
        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
            i.RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(18, 2, true);
            i.RuleFor(x => x.MemberIds).NotEmpty().WithMessage("Choose who shared each item.");
        });
        RuleForEach(x => x.Splits).ChildRules(s =>
        {
            s.RuleFor(x => x.MemberId).NotEmpty();
            s.RuleFor(x => x.Notes).MaximumLength(200);
        });
    }
}
