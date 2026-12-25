namespace TripFundPro.Domain.Common;

/// <summary>
/// Money helpers. All amounts are stored as <c>decimal(18,2)</c>; arithmetic that must split exactly
/// (splits, settlements) is done in integer minor units (cents) to avoid rounding drift.
/// </summary>
public static class Money
{
    public const int Decimals = 2;
    private const decimal MinorFactor = 100m;

    /// <summary>Exchange rates are stored as <c>decimal(18,8)</c>.</summary>
    public const int RateDecimals = 8;

    /// <summary>Upper bound for a rate, which catches a rate typed the wrong way round for most currency pairs.</summary>
    public const decimal MaxExchangeRate = 1_000_000m;

    public static long ToMinor(decimal amount) => (long)decimal.Round(amount * MinorFactor, 0, MidpointRounding.AwayFromZero);

    public static decimal FromMinor(long minor) => minor / MinorFactor;

    public static decimal Round(decimal amount) => decimal.Round(amount, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>True when the amount has no more than two decimal places.</summary>
    public static bool HasValidScale(decimal amount) => decimal.Round(amount, Decimals) == amount;

    /// <summary>
    /// Converts an amount in a foreign currency to the event's base currency:
    /// <c>round(amount × rate, 2)</c>, where the rate is "base units per one foreign unit".
    /// </summary>
    public static decimal Convert(decimal amount, decimal exchangeRate) => Round(amount * exchangeRate);

    /// <summary>
    /// Splits <paramref name="totalMinor"/> cents in proportion to <paramref name="weights"/> with the
    /// <b>largest-remainder method</b>: everyone gets the floor of their exact share, then the leftover cents go one by
    /// one to the largest fractional remainders (ties broken by position, so results are stable).
    /// The parts always sum to <paramref name="totalMinor"/> exactly.
    /// </summary>
    /// <exception cref="DomainException">A weight is negative, or all weights are zero.</exception>
    public static long[] Allocate(long totalMinor, IReadOnlyList<decimal> weights)
    {
        if (weights.Any(w => w < 0)) throw new DomainException("Split weights cannot be negative.");
        decimal totalWeight = weights.Sum();
        if (totalWeight <= 0) throw new DomainException("At least one participant needs a share greater than zero.");

        var floors = new long[weights.Count];
        var remainders = new decimal[weights.Count];
        for (int i = 0; i < weights.Count; i++)
        {
            decimal exact = totalMinor * weights[i] / totalWeight;
            floors[i] = (long)decimal.Floor(exact);
            remainders[i] = exact - floors[i];
        }

        long leftover = totalMinor - floors.Sum();
        foreach (int i in Enumerable.Range(0, weights.Count)
                     .OrderByDescending(i => remainders[i]).ThenBy(i => i)
                     .Take((int)leftover))
        {
            floors[i]++;
        }

        return floors;
    }
}

/// <summary>ISO-4217 currency code helpers.</summary>
public static class CurrencyCode
{
    /// <summary>True for three upper-case ASCII letters, such as <c>LKR</c> or <c>USD</c>.</summary>
    public static bool IsValid(string? code) =>
        code is { Length: 3 } && code.All(c => c is >= 'A' and <= 'Z');

    /// <summary>Trims and upper-cases a user-entered code, then checks it.</summary>
    /// <exception cref="DomainException">The code is not three letters.</exception>
    public static string Normalize(string? code)
    {
        var normalized = code?.Trim().ToUpperInvariant();
        return IsValid(normalized)
            ? normalized!
            : throw new DomainException($"'{code}' is not a valid three-letter currency code (for example LKR or USD).");
    }
}
