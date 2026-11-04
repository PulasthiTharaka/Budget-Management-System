using FluentValidation;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Events;

/// <param name="Id">Optional client-generated id (idempotent create for offline clients).</param>
/// <param name="OrganizerDisplayName">How the creator appears in the member list; defaults to the account name.</param>
public sealed record CreateEventRequest(
    string Title,
    string? Description,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal? Budget,
    string Currency = "LKR",
    string? OrganizerDisplayName = null,
    string? OrganizerPhone = null,
    Guid? Id = null);

public sealed record UpdateEventRequest(
    string Title,
    string? Description,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal? Budget,
    string Currency,
    ulong? RowVersion = null);

public sealed record ChangeEventStatusRequest(EventStatus Status);

public sealed record EventDto(
    Guid Id,
    string Title,
    string? Description,
    DateOnly StartDate,
    DateOnly? EndDate,
    EventStatus Status,
    decimal? Budget,
    string Currency,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    ulong RowVersion,
    MemberRole? MyRole,
    Guid? MyMemberId)
{
    public bool IsOrganizer => MyRole == MemberRole.Organizer;
}

public sealed record EventSummaryDto(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly? EndDate,
    EventStatus Status,
    decimal? Budget,
    string Currency,
    int MemberCount,
    decimal TotalSpent,
    decimal TotalCollected,
    MemberRole MyRole);

public sealed record CategoryTotalDto(Guid CategoryId, string Name, string Icon, string Color, decimal Amount, int Count, decimal Percentage);

public sealed record EventDashboardDto(
    EventDto Event,
    decimal TotalSpent,
    decimal TotalCollected,
    decimal? RemainingBudget,
    decimal? BudgetUsedPercent,
    decimal AverageSharePerMember,
    int ActiveMemberCount,
    int ExpenseCount,
    IReadOnlyList<CategoryTotalDto> Categories,
    IReadOnlyList<BalanceDto> Balances,
    IReadOnlyList<TransferDto> SuggestedTransfers,
    IReadOnlyList<ExpenseListItemDto> RecentExpenses);

public sealed class CreateEventValidator : AbstractValidator<CreateEventRequest>
{
    public CreateEventValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate.HasValue)
            .WithMessage("End date cannot be before the start date.");
        RuleFor(x => x.Budget).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true);
        RuleFor(x => x.Currency).NotEmpty().Length(3).Matches("^[A-Za-z]{3}$");
        RuleFor(x => x.OrganizerDisplayName).MaximumLength(100);
        RuleFor(x => x.OrganizerPhone).MaximumLength(30);
    }
}

public sealed class UpdateEventValidator : AbstractValidator<UpdateEventRequest>
{
    public UpdateEventValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate.HasValue)
            .WithMessage("End date cannot be before the start date.");
        RuleFor(x => x.Budget).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true);
        RuleFor(x => x.Currency).NotEmpty().Length(3).Matches("^[A-Za-z]{3}$");
    }
}
