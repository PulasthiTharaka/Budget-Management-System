using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class ItemizedSplitTests
{
    private static readonly Guid A = Guid.CreateVersion7(), B = Guid.CreateVersion7(), C = Guid.CreateVersion7();

    [Fact]
    public void Tax_and_tip_are_spread_in_proportion_to_each_members_items()
    {
        // Items 6,000 (A) + 3,000 (B) + 1,000 (C) = 10,000; bill with 10 % service + tip = 11,000.
        ItemInput[] items =
        [
            new("Crab curry", 6000m, [A]),
            new("Fried rice", 3000m, [B]),
            new("Lime juice", 1000m, [C]),
        ];

        var result = SplitCalculator.Calculate(11000m, SplitType.Itemized, [], items);

        Assert.Equal([6600m, 3300m, 1100m], result.Select(r => r.ShareAmount));
        Assert.Equal(11000m, result.Sum(r => r.ShareAmount));
        Assert.Equal((10000m, 1000m), SplitCalculator.ItemizedBreakdown(11000m, items));
    }

    [Fact]
    public void Shared_items_are_split_equally_between_their_members()
    {
        ItemInput[] items =
        [
            new("Platter", 100m, [A, B, C]), // 33.34 / 33.33 / 33.33
            new("Beer", 20m, [B]),
        ];

        var result = SplitCalculator.Calculate(120m, SplitType.Itemized, [], items);
        var byMember = result.ToDictionary(r => r.MemberId, r => r.ShareAmount);

        Assert.Equal(33.34m, byMember[A]);
        Assert.Equal(53.33m, byMember[B]);
        Assert.Equal(33.33m, byMember[C]);
        Assert.Equal(120m, result.Sum(r => r.ShareAmount));
    }

    [Fact]
    public void A_discount_reduces_shares_proportionally()
    {
        ItemInput[] items = [new("Room A", 3000m, [A]), new("Room B", 1000m, [B])];

        var result = SplitCalculator.Calculate(3600m, SplitType.Itemized, [], items); // 10 % off

        Assert.Equal([2700m, 900m], result.Select(r => r.ShareAmount));
    }

    [Fact]
    public void Expense_stores_items_and_converts_foreign_itemized_bills()
    {
        var e = new Expense { Title = "Dinner in Male" };
        e.SetAmount("LKR", 55m, "USD", 300m); // 16,500 LKR
        e.ApplySplits(SplitType.Itemized, [new(A, Notes: "No dessert")],
        [
            new("Tuna steak", 30m, [A]),
            new("Pasta", 20m, [B]),
        ]);

        Assert.Equal(2, e.Items.Count);
        Assert.Equal([0, 1], e.Items.Select(i => i.SortOrder));
        Assert.Equal([33m, 22m], e.Splits.Select(s => s.OriginalShareAmount));
        Assert.Equal([9900m, 6600m], e.Splits.Select(s => s.ShareAmount));
        Assert.Equal("No dessert", e.Splits.First().Notes);

        // Switching to another split type removes the items.
        e.ApplySplits(SplitType.Equal, [new(A), new(B)]);
        Assert.Empty(e.Items);
    }

    [Fact]
    public void Itemized_shares_always_sum_exactly()
    {
        var rng = new Random(11);
        var members = Enumerable.Range(0, 6).Select(_ => Guid.CreateVersion7()).ToList();
        for (int run = 0; run < 500; run++)
        {
            var items = Enumerable.Range(0, rng.Next(1, 8)).Select(i => new ItemInput(
                    $"Item {i}",
                    rng.Next(1, 20_000_00) / 100m,
                    members.OrderBy(_ => rng.Next()).Take(rng.Next(1, members.Count + 1)).ToList()))
                .ToList();
            decimal subtotal = items.Sum(i => i.Amount);
            decimal total = Money.Round(subtotal * (rng.Next(70, 140) / 100m));
            if (total <= 0) continue;

            var result = SplitCalculator.Calculate(total, SplitType.Itemized, [], items);

            Assert.Equal(total, result.Sum(r => r.ShareAmount));
            Assert.All(result, r => Assert.True(r.ShareAmount >= 0));
        }
    }

    [Fact]
    public void Invalid_items_are_rejected()
    {
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Itemized, [], []));
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Itemized, [], [new("Tea", 10m, [])]));
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Itemized, [], [new("Tea", 0m, [A])]));
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Itemized, [], [new("Tea", 1.234m, [A])]));
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Itemized, [], [new("Tea", 10m, [A, A])]));
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Itemized, [], [new(" ", 10m, [A])]));
    }
}
