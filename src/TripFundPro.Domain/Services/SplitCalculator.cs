using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Services;

/// <summary>Input for one participant of a split. Which value is used depends on the <see cref="SplitType"/>.</summary>
public sealed record SplitInput(
    Guid MemberId,
    decimal? Amount = null,
    decimal? Percentage = null,
    decimal? Units = null,
    string? Notes = null);

public sealed record SplitResult(Guid MemberId, decimal ShareAmount, decimal? Percentage, decimal? Units, string? Notes);

/// <summary>
/// Turns an expense total + split definition into exact per-member amounts.
/// </summary>
/// <remarks>
/// Weighted splits (Equal / Percentage / Shares) are allocated in integer cents using the
/// <b>largest remainder method</b>: every member gets the floor of their exact share, then the leftover cents go one
/// by one to the members with the largest fractional remainders (ties broken by input order, so results are stable).
/// Example: 100.00 split equally by 3 → 33.34, 33.33, 33.33 (sums to 100.00, never 99.99).
/// </remarks>
public static class SplitCalculator
{
    public const decimal PercentTolerance = 0.0001m;

    public static IReadOnlyList<SplitResult> Calculate(decimal total, SplitType type, IReadOnlyList<SplitInput> inputs)
    {
        if (total <= 0) throw new DomainException("Expense amount must be greater than zero.");
        if (!Money.HasValidScale(total)) throw new DomainException("Expense amount can have at most two decimal places.");
        if (inputs.Count == 0) throw new DomainException("Select at least one participant to split the expense with.");
        if (inputs.Select(i => i.MemberId).Distinct().Count() != inputs.Count)
            throw new DomainException("A participant appears more than once in the split.");

        return type switch
        {
            SplitType.Equal => Allocate(total, inputs, _ => 1m, keepPct: false, keepUnits: false),
            SplitType.Shares => Shares(total, inputs),
            SplitType.Percentage => Percentage(total, inputs),
            SplitType.Exact => Exact(total, inputs),
            _ => throw new DomainException($"Unsupported split type '{type}'."),
        };
    }

    private static IReadOnlyList<SplitResult> Shares(decimal total, IReadOnlyList<SplitInput> inputs)
    {
        if (inputs.Any(i => i.Units is null or <= 0))
            throw new DomainException("Every participant needs a share weight greater than zero.");
        return Allocate(total, inputs, i => i.Units!.Value, keepPct: false, keepUnits: true);
    }

    private static IReadOnlyList<SplitResult> Percentage(decimal total, IReadOnlyList<SplitInput> inputs)
    {
        if (inputs.Any(i => i.Percentage is null or <= 0 or > 100))
            throw new DomainException("Every percentage must be greater than 0 and at most 100.");
        var sum = inputs.Sum(i => i.Percentage!.Value);
        if (Math.Abs(sum - 100m) > PercentTolerance)
            throw new DomainException($"Percentages must add up to 100 (currently {sum:0.####}).");
        return Allocate(total, inputs, i => i.Percentage!.Value, keepPct: true, keepUnits: false);
    }

    private static IReadOnlyList<SplitResult> Exact(decimal total, IReadOnlyList<SplitInput> inputs)
    {
        if (inputs.Any(i => i.Amount is null or < 0))
            throw new DomainException("Every participant needs an amount of zero or more.");
        if (inputs.Any(i => !Money.HasValidScale(i.Amount!.Value)))
            throw new DomainException("Split amounts can have at most two decimal places.");
        var sum = inputs.Sum(i => i.Amount!.Value);
        if (sum != total)
            throw new DomainException($"Split amounts add up to {sum:N2} but the expense total is {total:N2}.");

        return inputs.Select(i => new SplitResult(i.MemberId, i.Amount!.Value, null, null, i.Notes)).ToList();
    }

    /// <summary>Largest-remainder allocation of <paramref name="total"/> proportionally to each input's weight.</summary>
    private static IReadOnlyList<SplitResult> Allocate(
        decimal total, IReadOnlyList<SplitInput> inputs, Func<SplitInput, decimal> weightOf, bool keepPct, bool keepUnits)
    {
        long totalMinor = Money.ToMinor(total);
        decimal totalWeight = inputs.Sum(weightOf);

        var rows = inputs.Select((input, index) =>
        {
            decimal exact = totalMinor * weightOf(input) / totalWeight;
            long floor = (long)decimal.Floor(exact);
            return (input, index, floor, remainder: exact - floor);
        }).ToList();

        long leftover = totalMinor - rows.Sum(r => r.floor);
        var bonus = rows
            .OrderByDescending(r => r.remainder)
            .ThenBy(r => r.index)
            .Take((int)leftover)
            .Select(r => r.index)
            .ToHashSet();

        return rows.Select(r => new SplitResult(
                r.input.MemberId,
                Money.FromMinor(r.floor + (bonus.Contains(r.index) ? 1 : 0)),
                keepPct ? r.input.Percentage : null,
                keepUnits ? r.input.Units : null,
                r.input.Notes))
            .ToList();
    }
}
