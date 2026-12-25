using FluentValidation;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Budgets;

/// <summary>Spending against one category's cap. Categories without a cap show spending only.</summary>
/// <param name="Cap">Null when no cap is set for the category.</param>
/// <param name="PercentUsed">Share of the cap used, rounded to one decimal; null without a cap.</param>
/// <param name="Health">Green under 75 %, amber 75–95 %, red over 95 %; null without a cap.</param>
/// <param name="BudgetId">Id of the cap row, for sync and edits.</param>
public sealed record CategoryBudgetDto(
    Guid CategoryId,
    string Name,
    string Icon,
    string Color,
    decimal Spent,
    int ExpenseCount,
    decimal? Cap,
    decimal? Remaining,
    decimal? PercentUsed,
    BudgetHealth? Health,
    Guid? BudgetId,
    ulong? RowVersion);

/// <param name="TotalBudget">The event's overall budget, if any.</param>
/// <param name="TotalHealth">Traffic light for the overall budget; null without one.</param>
/// <param name="CategoryCapsTotal">Sum of all category caps, to compare with the overall budget.</param>
public sealed record BudgetOverviewDto(
    Guid EventId,
    string Currency,
    decimal? TotalBudget,
    decimal TotalSpent,
    decimal? TotalPercentUsed,
    BudgetHealth? TotalHealth,
    decimal CategoryCapsTotal,
    IReadOnlyList<CategoryBudgetDto> Categories);

/// <param name="Id">Optional client-generated id when the cap is first created (idempotent).</param>
/// <param name="RowVersion">For updates: the version the client edited.</param>
public sealed record SetCategoryBudgetRequest(decimal Amount, Guid? Id = null, ulong? RowVersion = null);

public sealed record BurnRateDto(
    int ElapsedDays,
    decimal Spent,
    decimal DailyAverage,
    decimal? Budget,
    decimal? Remaining,
    decimal? DaysOfRunway,
    DateOnly? RunsOutOn,
    int? DaysLeftInEvent,
    decimal? ProjectedTotal,
    bool OnTrack);

public sealed record DailySpendDto(DateOnly Date, decimal Amount, decimal Cumulative);

/// <param name="Contributed">Money the member put in: everything paid minus pool cash held and settlements received.</param>
/// <param name="Consumed">The member's share of expenses.</param>
/// <param name="Net">Contributed − Consumed. Positive = gets money back.</param>
public sealed record MemberFlowDto(Guid MemberId, string DisplayName, bool IsActive, decimal Contributed, decimal Consumed, decimal Net);

/// <param name="Today">The date the pace was calculated for (server local date).</param>
/// <param name="ForeignCurrencies">Currencies other than the base one that expenses were paid in, with base totals.</param>
public sealed record EventAnalyticsDto(
    Guid EventId,
    string Currency,
    DateOnly Today,
    BurnRateDto BurnRate,
    IReadOnlyList<DailySpendDto> DailySpend,
    BudgetOverviewDto Budgets,
    IReadOnlyList<MemberFlowDto> Members,
    IReadOnlyList<CurrencyTotalDto> ForeignCurrencies);

public sealed record CurrencyTotalDto(string CurrencyCode, decimal OriginalTotal, decimal BaseTotal, int ExpenseCount);

public sealed class SetCategoryBudgetValidator : AbstractValidator<SetCategoryBudgetRequest>
{
    public SetCategoryBudgetValidator()
    {
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true);
    }
}
