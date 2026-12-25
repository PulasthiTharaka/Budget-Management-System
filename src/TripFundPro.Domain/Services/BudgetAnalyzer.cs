using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Services;

/// <summary>One day of a spending trend.</summary>
public sealed record DailySpend(DateOnly Date, decimal Amount, decimal Cumulative);

/// <summary>Spending pace of an event.</summary>
/// <param name="ElapsedDays">Days from the start of the event (or the first expense, if earlier) up to today or the end date, inclusive.</param>
/// <param name="DailyAverage">Spent ÷ elapsed days, rounded to cents.</param>
/// <param name="Remaining">Budget left; negative when over budget. Null when there is no budget.</param>
/// <param name="DaysOfRunway">How many more days the remaining budget lasts at the current pace. Null with no budget or no spending.</param>
/// <param name="RunsOutOn">The date the budget runs out at the current pace.</param>
/// <param name="DaysLeftInEvent">Days from tomorrow to the end date, inclusive. Null when there is no end date.</param>
/// <param name="ProjectedTotal">Spent plus the daily average for each remaining day. Null when there is no end date.</param>
public sealed record BurnRate(
    int ElapsedDays,
    decimal Spent,
    decimal DailyAverage,
    decimal? Budget,
    decimal? Remaining,
    decimal? DaysOfRunway,
    DateOnly? RunsOutOn,
    int? DaysLeftInEvent,
    decimal? ProjectedTotal)
{
    /// <summary>True when the projected spend stays within the budget (or there is nothing to compare).</summary>
    public bool OnTrack => Budget is not { } b || (ProjectedTotal ?? Spent) <= b;
}

/// <summary>Budget caps, traffic-light classification and burn-rate maths. All in the event's base currency.</summary>
public static class BudgetAnalyzer
{
    /// <summary>At or above this percentage a budget turns amber.</summary>
    public const decimal WarningPercent = 75m;

    /// <summary>Above this percentage a budget turns red.</summary>
    public const decimal CriticalPercent = 95m;

    /// <summary>Share of the cap used, as a percentage rounded to one decimal. A zero cap counts as 0 % or 100 %.</summary>
    public static decimal PercentUsed(decimal spent, decimal cap)
    {
        if (cap <= 0) return spent > 0 ? 100m : 0m;
        return decimal.Round(spent / cap * 100m, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>Green under 75 %, amber from 75 % to 95 %, red above 95 % (or any spending against a zero cap).</summary>
    public static BudgetHealth Classify(decimal spent, decimal cap)
    {
        if (cap <= 0) return spent > 0 ? BudgetHealth.Critical : BudgetHealth.Healthy;
        var pct = spent / cap * 100m;
        return pct > CriticalPercent ? BudgetHealth.Critical
             : pct >= WarningPercent ? BudgetHealth.Warning
             : BudgetHealth.Healthy;
    }

    /// <summary>
    /// Works out the daily spending pace and how long the budget will last at that pace.
    /// </summary>
    /// <param name="spending">Base-currency amounts with their expense dates.</param>
    public static BurnRate CalculateBurnRate(
        decimal? budget,
        IEnumerable<(DateOnly Date, decimal Amount)> spending,
        DateOnly startDate,
        DateOnly? endDate,
        DateOnly today)
    {
        var rows = spending.ToList();
        decimal spent = rows.Sum(r => r.Amount);

        // Count from the earlier of the start date and the first expense (people often pay deposits early), up to
        // today, but never past the end date of a finished event.
        var first = rows.Count > 0 ? new[] { startDate, rows.Min(r => r.Date) }.Min() : startDate;
        var last = endDate is { } end && end < today ? end : today;
        int elapsed = last < first ? 0 : last.DayNumber - first.DayNumber + 1;

        decimal daily = elapsed > 0 ? Money.Round(spent / elapsed) : 0m;
        decimal? remaining = budget is { } b ? b - spent : null;

        decimal? runway = null;
        DateOnly? runsOut = null;
        if (remaining is { } rem && daily > 0)
        {
            runway = rem <= 0 ? 0m : decimal.Round(rem / daily, 1, MidpointRounding.ToZero);
            runsOut = today.AddDays((int)decimal.Floor(runway.Value));
        }

        int? daysLeft = endDate is { } e ? Math.Max(0, e.DayNumber - Max(today, first.AddDays(-1)).DayNumber) : null;
        decimal? projected = daysLeft is { } d ? Money.Round(spent + daily * d) : null;

        return new BurnRate(elapsed, spent, daily, budget, remaining, runway, runsOut, daysLeft, projected);
    }

    /// <summary>
    /// Spending per day from <paramref name="from"/> to <paramref name="to"/> inclusive, with zero-spend days filled in
    /// and a running total, ready for a trend chart. Spending outside the range is ignored.
    /// </summary>
    public static IReadOnlyList<DailySpend> DailySeries(IEnumerable<(DateOnly Date, decimal Amount)> spending, DateOnly from, DateOnly to)
    {
        if (to < from) return [];
        var byDay = spending.Where(s => s.Date >= from && s.Date <= to)
            .GroupBy(s => s.Date).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var series = new List<DailySpend>(to.DayNumber - from.DayNumber + 1);
        decimal running = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var amount = byDay.GetValueOrDefault(day);
            running += amount;
            series.Add(new DailySpend(day, amount, running));
        }
        return series;
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
