using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class SplitCalculatorTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    [Fact]
    public void Equal_split_distributes_leftover_cents_and_sums_exactly()
    {
        var result = SplitCalculator.Calculate(100m, SplitType.Equal, [new(A), new(B), new(C)]);

        Assert.Equal([33.34m, 33.33m, 33.33m], result.Select(r => r.ShareAmount));
        Assert.Equal(100m, result.Sum(r => r.ShareAmount));
    }

    [Fact]
    public void Selective_equal_split_only_charges_selected_members()
    {
        var result = SplitCalculator.Calculate(5000m, SplitType.Equal, [new(A), new(C)]);

        Assert.Equal(2, result.Count);
        Assert.All(result, r => Assert.Equal(2500m, r.ShareAmount));
    }

    [Fact]
    public void Percentage_split_must_total_100()
    {
        Assert.Throws<DomainException>(() =>
            SplitCalculator.Calculate(1000m, SplitType.Percentage, [new(A, Percentage: 50), new(B, Percentage: 40)]));

        var ok = SplitCalculator.Calculate(1000m, SplitType.Percentage,
            [new(A, Percentage: 33.3333m), new(B, Percentage: 33.3333m), new(C, Percentage: 33.3334m)]);
        Assert.Equal(1000m, ok.Sum(r => r.ShareAmount));
    }

    [Fact]
    public void Shares_split_is_weighted()
    {
        var result = SplitCalculator.Calculate(900m, SplitType.Shares, [new(A, Units: 2), new(B, Units: 1)]);

        Assert.Equal(600m, result.Single(r => r.MemberId == A).ShareAmount);
        Assert.Equal(300m, result.Single(r => r.MemberId == B).ShareAmount);
    }

    [Fact]
    public void Exact_split_must_match_total()
    {
        Assert.Throws<DomainException>(() =>
            SplitCalculator.Calculate(100m, SplitType.Exact, [new(A, Amount: 60), new(B, Amount: 30)]));

        var ok = SplitCalculator.Calculate(100m, SplitType.Exact, [new(A, Amount: 70), new(B, Amount: 30)]);
        Assert.Equal(70m, ok[0].ShareAmount);
    }

    [Fact]
    public void Duplicate_members_are_rejected()
    {
        Assert.Throws<DomainException>(() => SplitCalculator.Calculate(10m, SplitType.Equal, [new(A), new(A)]));
    }
}
