using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class SettlementTests
{
    private static EventMember Member(string name) => new() { DisplayName = name };

    [Fact]
    public void Advances_held_by_treasurer_and_pool_expenses_balance_to_zero()
    {
        // Kasun (treasurer), Nimal and Amali each pay a 1,000 advance to Kasun.
        // Kasun pays the 2,400 villa out of the pool; Nimal pays 600 fuel for Nimal + Amali only.
        var kasun = Member("Kasun");
        var nimal = Member("Nimal");
        var amali = Member("Amali");
        Advance Adv(EventMember m) => new() { MemberId = m.Id, ReceivedByMemberId = kasun.Id, Amount = 1000m };

        var villa = new Expense { Title = "Villa", PayerMemberId = kasun.Id, TotalAmount = 2400m };
        villa.ApplySplits(SplitType.Equal, [new(kasun.Id), new(nimal.Id), new(amali.Id)]);
        var fuel = new Expense { Title = "Fuel", PayerMemberId = nimal.Id, TotalAmount = 600m };
        fuel.ApplySplits(SplitType.Equal, [new(nimal.Id), new(amali.Id)]);

        var balances = BalanceCalculator.Calculate(
            [kasun, nimal, amali], [Adv(kasun), Adv(nimal), Adv(amali)], [villa, fuel], []);

        var net = balances.ToDictionary(b => b.DisplayName, b => b.Net);
        Assert.Equal(-400m, net["Kasun"]);   // holds 3,000, spent 2,400, own share 800 → returns 600 − 200 own
        Assert.Equal(500m, net["Nimal"]);    // 1,000 + 600 − 800 − 300
        Assert.Equal(-100m, net["Amali"]);   // 1,000 − 800 − 300
        Assert.Equal(0m, balances.Sum(b => b.Net));

        var transfers = SettlementOptimizer.Optimize(balances.Select(b => (b.MemberId, b.Net)));
        Assert.Equal(2, transfers.Count);
        Assert.Contains(transfers, t => t.FromMemberId == kasun.Id && t.ToMemberId == nimal.Id && t.Amount == 400m);
        Assert.Contains(transfers, t => t.FromMemberId == amali.Id && t.ToMemberId == nimal.Id && t.Amount == 100m);
    }

    [Fact]
    public void Recorded_settlements_clear_balances()
    {
        var a = Member("A");
        var b = Member("B");
        var dinner = new Expense { Title = "Dinner", PayerMemberId = a.Id, TotalAmount = 1000m };
        dinner.ApplySplits(SplitType.Equal, [new(a.Id), new(b.Id)]);
        var paid = new Settlement { FromMemberId = b.Id, ToMemberId = a.Id, Amount = 500m, IsSettled = true };
        var pledged = new Settlement { FromMemberId = b.Id, ToMemberId = a.Id, Amount = 999m, IsSettled = false };

        var balances = BalanceCalculator.Calculate([a, b], [], [dinner], [paid, pledged]);

        Assert.All(balances, x => Assert.Equal(0m, x.Net));
        Assert.Empty(SettlementOptimizer.Optimize(balances.Select(x => (x.MemberId, x.Net))));
    }

    [Fact]
    public void Exact_match_pass_avoids_extra_transfers()
    {
        // Pure greedy (largest-first) would need 4 transfers here; exact matching gives 3.
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.CreateVersion7()).ToArray();
        (Guid, decimal)[] nets = [(ids[0], 50m), (ids[1], 40m), (ids[2], 10m), (ids[3], -50m), (ids[4], -30m), (ids[5], -20m)];

        var transfers = SettlementOptimizer.Optimize(nets);

        Assert.Contains(transfers, t => t.FromMemberId == ids[3] && t.ToMemberId == ids[0] && t.Amount == 50m);
        Assert.True(transfers.Count <= 4);
        AssertSettlesEveryone(nets, transfers);
    }

    [Fact]
    public void Greedy_never_exceeds_n_minus_one_transfers()
    {
        var rng = new Random(42);
        for (int run = 0; run < 200; run++)
        {
            int n = rng.Next(2, 15);
            var nets = new List<(Guid, decimal)>();
            decimal sum = 0;
            for (int i = 0; i < n - 1; i++)
            {
                decimal v = rng.Next(-500_00, 500_00) / 100m;
                nets.Add((Guid.CreateVersion7(), v));
                sum += v;
            }
            nets.Add((Guid.CreateVersion7(), -sum));

            var transfers = SettlementOptimizer.Optimize(nets);

            Assert.True(transfers.Count <= n - 1);
            Assert.All(transfers, t => Assert.True(t.Amount > 0));
            AssertSettlesEveryone(nets, transfers);
        }
    }

    private static void AssertSettlesEveryone(IEnumerable<(Guid Id, decimal Net)> nets, IReadOnlyList<Transfer> transfers)
    {
        foreach (var (id, net) in nets)
        {
            decimal paid = transfers.Where(t => t.FromMemberId == id).Sum(t => t.Amount);
            decimal received = transfers.Where(t => t.ToMemberId == id).Sum(t => t.Amount);
            Assert.Equal(net, received - paid);
        }
    }
}
