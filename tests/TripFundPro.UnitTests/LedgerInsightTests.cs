using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class LedgerInsightTests
{
    [Fact]
    public void Daily_series_fills_gaps_and_keeps_a_running_total()
    {
        var d = new DateOnly(2026, 12, 10);
        var series = BudgetAnalyzer.DailySeries([(d, 100m), (d, 50m), (d.AddDays(2), 25m), (d.AddDays(9), 999m)], d, d.AddDays(3));

        Assert.Equal(4, series.Count);
        Assert.Equal([150m, 0m, 25m, 0m], series.Select(s => s.Amount));
        Assert.Equal([150m, 150m, 175m, 175m], series.Select(s => s.Cumulative));
        Assert.Empty(BudgetAnalyzer.DailySeries([], d, d.AddDays(-1)));
    }

    [Fact]
    public void Net_is_contribution_minus_consumption_for_every_member()
    {
        var rng = new Random(3);
        var members = Enumerable.Range(0, 5).Select(i => new EventMember { DisplayName = $"M{i}" }).ToList();
        EventMember Pick() => members[rng.Next(members.Count)];

        var advances = Enumerable.Range(0, 6).Select(_ => new Advance
        {
            MemberId = Pick().Id, ReceivedByMemberId = members[0].Id, Amount = rng.Next(1, 50_000) / 100m,
            Type = rng.Next(4) == 0 ? AdvanceType.Refund : AdvanceType.Contribution,
        }).ToList();

        var expenses = Enumerable.Range(0, 8).Select(i =>
        {
            var e = new Expense { Title = $"E{i}", PayerMemberId = Pick().Id };
            e.SetAmount("LKR", rng.Next(1, 100_000) / 100m);
            e.ApplySplits(SplitType.Equal, members.Take(rng.Next(1, members.Count + 1)).Select(m => new SplitInput(m.Id)).ToList());
            return e;
        }).ToList();

        var settlements = new List<Settlement>
        {
            new() { FromMemberId = members[1].Id, ToMemberId = members[2].Id, Amount = 120m, Status = SettlementStatus.Confirmed },
            new() { FromMemberId = members[3].Id, ToMemberId = members[0].Id, Amount = 75m, Status = SettlementStatus.Paid },
        };

        var balances = BalanceCalculator.Calculate(members, advances, expenses, settlements);

        Assert.All(balances, b => Assert.Equal(b.Net, b.NetContribution - b.ExpenseShare));
        Assert.Equal(0m, balances.Sum(b => b.Net));
        Assert.Equal(expenses.Sum(e => e.TotalAmount), balances.Sum(b => b.ExpenseShare));
    }
}
