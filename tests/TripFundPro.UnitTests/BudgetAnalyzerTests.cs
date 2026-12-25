using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class BudgetAnalyzerTests
{
    [Theory]
    [InlineData(0, 1000, BudgetHealth.Healthy)]
    [InlineData(749.99, 1000, BudgetHealth.Healthy)]
    [InlineData(750, 1000, BudgetHealth.Warning)]   // amber from 75 %
    [InlineData(950, 1000, BudgetHealth.Warning)]   // still amber at exactly 95 %
    [InlineData(950.01, 1000, BudgetHealth.Critical)]
    [InlineData(1200, 1000, BudgetHealth.Critical)]
    [InlineData(0, 0, BudgetHealth.Healthy)]
    [InlineData(1, 0, BudgetHealth.Critical)]
    public void Classify_uses_traffic_light_thresholds(double spent, double cap, BudgetHealth expected)
    {
        Assert.Equal(expected, BudgetAnalyzer.Classify((decimal)spent, (decimal)cap));
    }

    [Fact]
    public void Percent_used_is_rounded_to_one_decimal()
    {
        Assert.Equal(33.3m, BudgetAnalyzer.PercentUsed(1000m, 3000m));
        Assert.Equal(120m, BudgetAnalyzer.PercentUsed(1200m, 1000m));
        Assert.Equal(100m, BudgetAnalyzer.PercentUsed(5m, 0m));
    }

    [Fact]
    public void Burn_rate_projects_runway_mid_trip()
    {
        // 5-day trip, 100,000 budget. By day 3 (inclusive) 45,000 is spent → 15,000/day.
        var start = new DateOnly(2026, 12, 10);
        var spending = new[] { (start, 20000m), (start.AddDays(1), 10000m), (start.AddDays(2), 15000m) };

        var rate = BudgetAnalyzer.CalculateBurnRate(100000m, spending, start, start.AddDays(4), today: start.AddDays(2));

        Assert.Equal(3, rate.ElapsedDays);
        Assert.Equal(15000m, rate.DailyAverage);
        Assert.Equal(55000m, rate.Remaining);
        Assert.Equal(3.6m, rate.DaysOfRunway);                // 55,000 ÷ 15,000 = 3.66… → 3.6 (never rounded up)
        Assert.Equal(start.AddDays(5), rate.RunsOutOn);        // today + 3 whole days
        Assert.Equal(2, rate.DaysLeftInEvent);
        Assert.Equal(75000m, rate.ProjectedTotal);
        Assert.True(rate.OnTrack);
    }

    [Fact]
    public void Over_budget_has_zero_runway_and_is_off_track()
    {
        var start = new DateOnly(2026, 12, 1);
        var rate = BudgetAnalyzer.CalculateBurnRate(1000m, [(start, 1500m)], start, null, start);

        Assert.Equal(-500m, rate.Remaining);
        Assert.Equal(0m, rate.DaysOfRunway);
        Assert.False(rate.OnTrack);
        Assert.Null(rate.ProjectedTotal);
    }

    [Fact]
    public void Early_deposits_count_and_finished_events_stop_at_the_end_date()
    {
        var start = new DateOnly(2026, 12, 10);
        var end = start.AddDays(2);
        // A deposit paid 7 days before the trip; we are looking at it long after it ended.
        var rate = BudgetAnalyzer.CalculateBurnRate(null, [(start.AddDays(-7), 5000m), (start, 5000m)], start, end, end.AddDays(30));

        Assert.Equal(10, rate.ElapsedDays);                    // Dec 3 → Dec 12 inclusive
        Assert.Equal(1000m, rate.DailyAverage);
        Assert.Equal(0, rate.DaysLeftInEvent);
        Assert.Null(rate.DaysOfRunway);                        // no budget
        Assert.True(rate.OnTrack);
    }

    [Fact]
    public void Before_the_trip_starts_nothing_has_elapsed()
    {
        var start = new DateOnly(2026, 12, 20);
        var rate = BudgetAnalyzer.CalculateBurnRate(50000m, [], start, start.AddDays(4), new DateOnly(2026, 12, 13));

        Assert.Equal(0, rate.ElapsedDays);
        Assert.Equal(0m, rate.DailyAverage);
        Assert.Null(rate.DaysOfRunway);
        Assert.Equal(5, rate.DaysLeftInEvent);
    }

    [Fact]
    public void Category_budget_rejects_negative_or_fractional_cents()
    {
        var b = new EventCategoryBudget();
        b.SetAmount(40000m);
        Assert.Equal(40000m, b.Amount);
        Assert.Throws<DomainException>(() => b.SetAmount(-1m));
        Assert.Throws<DomainException>(() => b.SetAmount(1.001m));
    }
}
