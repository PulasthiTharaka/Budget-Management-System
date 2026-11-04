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
    int ReceiptCount);

public sealed record ExpenseSplitDto(Guid MemberId, string MemberName, decimal ShareAmount, decimal? Percentage, decimal? Units, string? Notes);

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
    ulong RowVersion);

/// <summary>One participant in a split. Fill <c>Amount</c> (Exact), <c>Percentage</c> or <c>Units</c> (Shares) as the split type needs.</summary>
public sealed record SplitRequest(Guid MemberId, decimal? Amount = null, decimal? Percentage = null, decimal? Units = null, string? Notes = null);

/// <param name="Splits">Participants. For an Equal split, an empty list means "all active members".</param>
/// <param name="Id">Optional client-generated id (idempotent create).</param>
/// <param name="RowVersion">For updates: the version the client edited.</param>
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
    ulong? RowVersion = null);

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
        e.PayerMemberId, payerName, e.TotalAmount, e.ExpenseDate, e.SplitType, e.Splits.Count, e.Receipts.Count(r => !r.IsDeleted));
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
        RuleFor(x => x.Splits).NotEmpty().When(x => x.SplitType != SplitType.Equal)
            .WithMessage("Choose the participants for this split.");
        RuleForEach(x => x.Splits).ChildRules(s =>
        {
            s.RuleFor(x => x.MemberId).NotEmpty();
            s.RuleFor(x => x.Notes).MaximumLength(200);
        });
    }
}
