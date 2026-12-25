using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class CurrencyTests
{
    private static readonly Guid A = Guid.CreateVersion7(), B = Guid.CreateVersion7(), C = Guid.CreateVersion7();

    private static Expense NewExpense() => new() { Title = "Test" };

    [Fact]
    public void Base_currency_expense_uses_rate_one()
    {
        var e = NewExpense();
        e.SetAmount("LKR", 1500m);

        Assert.Equal("LKR", e.CurrencyCode);
        Assert.Equal(1m, e.ExchangeRate);
        Assert.Equal(1500m, e.OriginalAmount);
        Assert.Equal(1500m, e.TotalAmount);
        Assert.False(e.IsForeignCurrency("LKR"));
    }

    [Fact]
    public void Foreign_expense_converts_and_locks_the_rate()
    {
        var e = NewExpense();
        e.SetAmount("lkr", 45.50m, "usd", 299.87654321m);

        Assert.Equal("USD", e.CurrencyCode);
        Assert.Equal(45.50m, e.OriginalAmount);
        Assert.Equal(299.87654321m, e.ExchangeRate);
        Assert.Equal(13644.38m, e.TotalAmount); // 45.50 × 299.87654321 = 13644.3827… → 13644.38
        Assert.True(e.IsForeignCurrency("LKR"));
    }

    [Theory]
    [InlineData("LKR", 2.0)]          // base currency must be rate 1
    [InlineData("USD", null)]         // foreign needs a rate
    [InlineData("USD", 0.0)]
    [InlineData("USD", -1.0)]
    [InlineData("USD", 2000000.0)]    // beyond the sanity cap
    public void Invalid_rates_are_rejected(string currency, double? rate)
    {
        var e = NewExpense();
        Assert.Throws<DomainException>(() => e.SetAmount("LKR", 10m, currency, rate is { } r ? (decimal)r : null));
    }

    [Fact]
    public void Rate_with_more_than_eight_decimals_is_rejected()
    {
        Assert.Throws<DomainException>(() => NewExpense().SetAmount("LKR", 10m, "USD", 300.123456789m));
    }

    [Fact]
    public void Amount_that_converts_to_zero_is_rejected()
    {
        Assert.Throws<DomainException>(() => NewExpense().SetAmount("USD", 0.01m, "LKR", 0.003m));
    }

    [Theory]
    [InlineData("US")]
    [InlineData("US1")]
    [InlineData("DOLLAR")]
    public void Invalid_currency_codes_are_rejected(string code)
    {
        Assert.Throws<DomainException>(() => NewExpense().SetAmount("LKR", 10m, code, 300m));
    }

    [Fact]
    public void Equal_foreign_split_is_equal_in_both_currencies()
    {
        var e = NewExpense();
        e.SetAmount("LKR", 10m, "USD", 300m); // 3,000 LKR
        e.ApplySplits(SplitType.Equal, [new(A), new(B), new(C)]);

        Assert.All(e.Splits, s => Assert.Equal(1000m, s.ShareAmount));
        Assert.Equal([3.34m, 3.33m, 3.33m], e.Splits.Select(s => s.OriginalShareAmount));
        Assert.Equal(e.TotalAmount, e.Splits.Sum(s => s.ShareAmount));
        Assert.Equal(e.OriginalAmount, e.Splits.Sum(s => s.OriginalShareAmount));
    }

    [Fact]
    public void Exact_foreign_split_is_entered_in_the_original_currency()
    {
        var e = NewExpense();
        e.SetAmount("LKR", 100m, "EUR", 333.33333333m); // 33,333.33 LKR
        e.ApplySplits(SplitType.Exact, [new(A, Amount: 70m), new(B, Amount: 30m)]);

        Assert.Equal([70m, 30m], e.Splits.Select(s => s.OriginalShareAmount));
        Assert.Equal(e.TotalAmount, e.Splits.Sum(s => s.ShareAmount));
        Assert.Equal(23333.33m, e.Splits.First().ShareAmount);
        Assert.Equal(10000.00m, e.Splits.Last().ShareAmount);
    }

    [Fact]
    public void Exact_foreign_split_must_match_the_original_total()
    {
        var e = NewExpense();
        e.SetAmount("LKR", 100m, "EUR", 330m);
        Assert.Throws<DomainException>(() => e.ApplySplits(SplitType.Exact, [new(A, Amount: 33000m)]));
    }

    [Fact]
    public void Random_foreign_splits_never_drift_by_a_cent()
    {
        var rng = new Random(7);
        var types = new[] { SplitType.Equal, SplitType.Shares, SplitType.Percentage, SplitType.Exact };
        for (int run = 0; run < 500; run++)
        {
            int n = rng.Next(1, 9);
            var members = Enumerable.Range(0, n).Select(_ => Guid.CreateVersion7()).ToList();
            decimal original = rng.Next(1, 5_000_00) / 100m;
            decimal rate = rng.Next(1, 500_000_000) / 1_000_000m;
            var e = NewExpense();
            try { e.SetAmount("LKR", original, "USD", rate); }
            catch (DomainException) { continue; } // converts to less than a cent

            var type = types[rng.Next(types.Length)];
            IReadOnlyList<SplitInput> inputs = type switch
            {
                SplitType.Shares => members.Select(m => new SplitInput(m, Units: rng.Next(1, 8) / 2m)).ToList(),
                SplitType.Percentage => PercentInputs(members),
                SplitType.Exact => ExactInputs(members, original, rng),
                _ => members.Select(m => new SplitInput(m)).ToList(),
            };

            e.ApplySplits(type, inputs);

            Assert.Equal(e.TotalAmount, e.Splits.Sum(s => s.ShareAmount));
            Assert.Equal(e.OriginalAmount, e.Splits.Sum(s => s.OriginalShareAmount));
            Assert.All(e.Splits, s => Assert.True(s.ShareAmount >= 0 && Money.HasValidScale(s.ShareAmount)));
        }
    }

    [Fact]
    public void Allocate_spreads_leftover_cents_by_largest_remainder()
    {
        Assert.Equal([34L, 33L, 33L], Money.Allocate(100, [1m, 1m, 1m]));
        Assert.Equal([67L, 33L], Money.Allocate(100, [2m, 1m]));
        Assert.Equal([0L, 100L], Money.Allocate(100, [0m, 1m]));
        Assert.Throws<DomainException>(() => Money.Allocate(100, [0m, 0m]));
        Assert.Throws<DomainException>(() => Money.Allocate(100, [-1m, 2m]));
    }

    private static List<SplitInput> PercentInputs(List<Guid> members)
    {
        // Integer percentages that add up to exactly 100.
        var parts = Money.Allocate(100, members.Select(_ => 1m).ToList());
        return members.Select((m, i) => new SplitInput(m, Percentage: parts[i])).ToList();
    }

    private static List<SplitInput> ExactInputs(List<Guid> members, decimal total, Random rng)
    {
        // Weights from 0 to 9 (zero amounts are allowed); the first member always gets some so the total is positive.
        var parts = Money.Allocate(Money.ToMinor(total), members.Select((_, i) => (decimal)rng.Next(0, 10) + (i == 0 ? 1 : 0)).ToList());
        return members.Select((m, i) => new SplitInput(m, Amount: Money.FromMinor(parts[i]))).ToList();
    }
}
