using System.Globalization;

namespace TripFundPro.Application.Features.Budgets;

/// <summary>Plain-English sentences about the spending pace, shared by the reports and the web UI.</summary>
public static class BudgetNarrative
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    public static string Pace(BurnRateDto b, string currency)
    {
        string M(decimal v) => $"{currency} {v.ToString("#,##0.00", Num)}";

        if (b.Spent == 0) return "No spending recorded yet.";

        var pace = $"{M(b.DailyAverage)} a day over {b.ElapsedDays} {(b.ElapsedDays == 1 ? "day" : "days")}";
        bool finished = b.DaysLeftInEvent == 0;

        if (b.Budget is not { } budget)
        {
            return finished || b.ProjectedTotal is not { } p
                ? $"Spent {M(b.Spent)} at {pace}. No budget is set."
                : $"Spending {pace}; at this pace the total reaches about {M(p)} by the end. No budget is set.";
        }

        var remaining = b.Remaining ?? budget - b.Spent;
        if (remaining < 0) return $"Over budget by {M(-remaining)} ({pace}).";
        if (finished) return $"Finished {M(remaining)} under budget, at {pace}.";

        if (b.ProjectedTotal is { } projected)
        {
            if (b.OnTrack)
                return $"On track: at {pace}, spending should end around {M(projected)}, {M(budget - projected)} under budget.";

            var early = b.DaysLeftInEvent is { } left && b.DaysOfRunway is { } runway ? left - (int)decimal.Floor(runway) : 0;
            var when = b.RunsOutOn is { } d ? $" on {d.ToString("dd MMM", Num)}" : "";
            var before = early > 0 ? $", {early} {(early == 1 ? "day" : "days")} before the end" : "";
            return $"At {pace} the budget runs out{when}{before}; projected total {M(projected)} ({M(projected - budget)} over).";
        }

        return b.DaysOfRunway is { } days && b.RunsOutOn is { } on
            ? $"At {pace} the remaining {M(remaining)} lasts about {days.ToString("0.#", Num)} more days (until {on.ToString("dd MMM", Num)})."
            : $"{M(remaining)} of the budget left, at {pace}.";
    }
}
