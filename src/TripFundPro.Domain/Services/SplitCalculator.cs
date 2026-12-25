using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Services;

/// <summary>Input for one participant of a split. Which value is used depends on the <see cref="SplitType"/>.</summary>
/// <param name="Amount">Exact split only, in the expense's own currency.</param>
public sealed record SplitInput(
    Guid MemberId,
    decimal? Amount = null,
    decimal? Percentage = null,
    decimal? Units = null,
    string? Notes = null);

/// <summary>One line of an itemized bill, shared equally by <paramref name="MemberIds"/>.</summary>
/// <param name="Amount">Line amount in the expense's own currency.</param>
public sealed record ItemInput(string Name, decimal Amount, IReadOnlyList<Guid> MemberIds);

/// <param name="ShareAmount">The member's share in the event's base currency. These sum to the base total.</param>
/// <param name="OriginalShare">The same share in the expense's own currency. These sum to the original total.</param>
public sealed record SplitResult(
    Guid MemberId,
    decimal ShareAmount,
    decimal? Percentage,
    decimal? Units,
    string? Notes,
    decimal OriginalShare);

/// <summary>
/// Turns an expense total + split definition into exact per-member amounts.
/// </summary>
/// <remarks>
/// <para>
/// Every split is allocated in integer cents with the <b>largest remainder method</b> (<see cref="Money.Allocate"/>), so
/// shares always add up to the total. Example: 100.00 split equally by 3 → 33.34, 33.33, 33.33 (never 99.99).
/// </para>
/// <para>
/// <b>Foreign currency.</b> An expense has an original total (in its own currency) and a base total (converted at a
/// locked rate). Both sets of shares are computed so each one sums exactly:
/// <list type="bullet">
/// <item>Equal, Percentage and Shares: the same weights are applied to each total, so an equal split stays equal in
/// both currencies.</item>
/// <item>Exact and Itemized: shares are first worked out in the original currency (that is what the user typed), then
/// the base total is allocated in proportion to them.</item>
/// </list>
/// </para>
/// </remarks>
public static class SplitCalculator
{
    public const decimal PercentTolerance = 0.0001m;

    /// <summary>Single-currency split: the original and base totals are the same.</summary>
    public static IReadOnlyList<SplitResult> Calculate(
        decimal total, SplitType type, IReadOnlyList<SplitInput> inputs, IReadOnlyList<ItemInput>? items = null) =>
        Calculate(total, total, type, inputs, items);

    /// <param name="originalTotal">Bill total in the expense's own currency.</param>
    /// <param name="baseTotal">The same total converted to the event's base currency.</param>
    /// <param name="inputs">Participants. Ignored for <see cref="SplitType.Itemized"/> except for their notes.</param>
    /// <param name="items">Line items; required for <see cref="SplitType.Itemized"/>, ignored otherwise.</param>
    public static IReadOnlyList<SplitResult> Calculate(
        decimal originalTotal,
        decimal baseTotal,
        SplitType type,
        IReadOnlyList<SplitInput> inputs,
        IReadOnlyList<ItemInput>? items = null)
    {
        EnsureValidTotal(originalTotal);
        EnsureValidTotal(baseTotal);

        if (type == SplitType.Itemized)
            return Itemized(originalTotal, baseTotal, inputs, items ?? []);

        if (inputs.Count == 0) throw new DomainException("Select at least one participant to split the expense with.");
        if (inputs.Select(i => i.MemberId).Distinct().Count() != inputs.Count)
            throw new DomainException("A participant appears more than once in the split.");

        return type switch
        {
            SplitType.Equal => Weighted(originalTotal, baseTotal, inputs, inputs.Select(_ => 1m).ToList(), keepPct: false, keepUnits: false),
            SplitType.Shares => Shares(originalTotal, baseTotal, inputs),
            SplitType.Percentage => Percentage(originalTotal, baseTotal, inputs),
            SplitType.Exact => Exact(originalTotal, baseTotal, inputs),
            _ => throw new DomainException($"Unsupported split type '{type}'."),
        };
    }

    private static void EnsureValidTotal(decimal total)
    {
        if (total <= 0) throw new DomainException("Expense amount must be greater than zero.");
        if (!Money.HasValidScale(total)) throw new DomainException("Expense amount can have at most two decimal places.");
    }

    private static IReadOnlyList<SplitResult> Shares(decimal originalTotal, decimal baseTotal, IReadOnlyList<SplitInput> inputs)
    {
        if (inputs.Any(i => i.Units is null or <= 0))
            throw new DomainException("Every participant needs a share weight greater than zero.");
        return Weighted(originalTotal, baseTotal, inputs, inputs.Select(i => i.Units!.Value).ToList(), keepPct: false, keepUnits: true);
    }

    private static IReadOnlyList<SplitResult> Percentage(decimal originalTotal, decimal baseTotal, IReadOnlyList<SplitInput> inputs)
    {
        if (inputs.Any(i => i.Percentage is null or <= 0 or > 100))
            throw new DomainException("Every percentage must be greater than 0 and at most 100.");
        var sum = inputs.Sum(i => i.Percentage!.Value);
        if (Math.Abs(sum - 100m) > PercentTolerance)
            throw new DomainException($"Percentages must add up to 100 (currently {sum:0.####}).");
        return Weighted(originalTotal, baseTotal, inputs, inputs.Select(i => i.Percentage!.Value).ToList(), keepPct: true, keepUnits: false);
    }

    private static IReadOnlyList<SplitResult> Exact(decimal originalTotal, decimal baseTotal, IReadOnlyList<SplitInput> inputs)
    {
        if (inputs.Any(i => i.Amount is null or < 0))
            throw new DomainException("Every participant needs an amount of zero or more.");
        if (inputs.Any(i => !Money.HasValidScale(i.Amount!.Value)))
            throw new DomainException("Split amounts can have at most two decimal places.");
        var sum = inputs.Sum(i => i.Amount!.Value);
        if (sum != originalTotal)
            throw new DomainException($"Split amounts add up to {sum:N2} but the expense total is {originalTotal:N2}.");

        var original = inputs.Select(i => i.Amount!.Value).ToList();
        var baseShares = originalTotal == baseTotal
            ? original
            : Money.Allocate(Money.ToMinor(baseTotal), original).Select(Money.FromMinor).ToList();

        return inputs.Select((i, idx) => new SplitResult(i.MemberId, baseShares[idx], null, null, i.Notes, original[idx])).ToList();
    }

    private static IReadOnlyList<SplitResult> Itemized(
        decimal originalTotal, decimal baseTotal, IReadOnlyList<SplitInput> inputs, IReadOnlyList<ItemInput> items)
    {
        if (items.Count == 0) throw new DomainException("Add at least one item to split the bill by item.");

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Name)) throw new DomainException("Every item needs a name.");
            if (item.Amount <= 0) throw new DomainException($"Item '{item.Name}' needs an amount greater than zero.");
            if (!Money.HasValidScale(item.Amount)) throw new DomainException($"Item '{item.Name}' can have at most two decimal places.");
            if (item.MemberIds.Count == 0) throw new DomainException($"Choose who shared item '{item.Name}'.");
            if (item.MemberIds.Distinct().Count() != item.MemberIds.Count)
                throw new DomainException($"A participant appears more than once on item '{item.Name}'.");
        }

        // 1. Each item is shared equally by its members, in cents. Members keep the order they first appear in.
        var order = new List<Guid>();
        var subtotals = new Dictionary<Guid, long>();
        foreach (var item in items)
        {
            var parts = Money.Allocate(Money.ToMinor(item.Amount), item.MemberIds.Select(_ => 1m).ToList());
            for (int i = 0; i < item.MemberIds.Count; i++)
            {
                var member = item.MemberIds[i];
                if (subtotals.TryAdd(member, 0)) order.Add(member);
                subtotals[member] += parts[i];
            }
        }

        // 2. The bill total (including tax, tip, service or a discount) is spread in proportion to each member's items.
        var weights = order.Select(m => (decimal)subtotals[m]).ToList();
        var original = Money.Allocate(Money.ToMinor(originalTotal), weights);
        var baseShares = Money.Allocate(Money.ToMinor(baseTotal), weights);
        var notes = inputs.GroupBy(i => i.MemberId).ToDictionary(g => g.Key, g => g.First().Notes);

        return order.Select((m, idx) => new SplitResult(
                m, Money.FromMinor(baseShares[idx]), null, null, notes.GetValueOrDefault(m), Money.FromMinor(original[idx])))
            .ToList();
    }

    /// <summary>Allocates both totals with the same weights (Equal, Percentage, Shares).</summary>
    private static IReadOnlyList<SplitResult> Weighted(
        decimal originalTotal, decimal baseTotal, IReadOnlyList<SplitInput> inputs, IReadOnlyList<decimal> weights,
        bool keepPct, bool keepUnits)
    {
        var baseShares = Money.Allocate(Money.ToMinor(baseTotal), weights);
        var original = originalTotal == baseTotal ? baseShares : Money.Allocate(Money.ToMinor(originalTotal), weights);

        return inputs.Select((input, i) => new SplitResult(
                input.MemberId,
                Money.FromMinor(baseShares[i]),
                keepPct ? input.Percentage : null,
                keepUnits ? input.Units : null,
                input.Notes,
                Money.FromMinor(original[i])))
            .ToList();
    }

    /// <summary>
    /// Subtotal of the items, and the difference to the bill total (tax, tip or service when positive, a discount when
    /// negative). Used by the UI and reports to explain an itemized split.
    /// </summary>
    public static (decimal ItemsSubtotal, decimal Extras) ItemizedBreakdown(decimal originalTotal, IEnumerable<ItemInput> items)
    {
        var subtotal = items.Sum(i => i.Amount);
        return (subtotal, originalTotal - subtotal);
    }
}
