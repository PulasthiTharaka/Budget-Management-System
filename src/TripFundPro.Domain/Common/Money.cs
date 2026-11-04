namespace TripFundPro.Domain.Common;

/// <summary>
/// Money helpers. All amounts are stored as <c>decimal(18,2)</c>; arithmetic that must split exactly
/// (splits, settlements) is done in integer minor units (cents) to avoid rounding drift.
/// </summary>
public static class Money
{
    public const int Decimals = 2;
    private const decimal MinorFactor = 100m;

    public static long ToMinor(decimal amount) => (long)decimal.Round(amount * MinorFactor, 0, MidpointRounding.AwayFromZero);

    public static decimal FromMinor(long minor) => minor / MinorFactor;

    public static decimal Round(decimal amount) => decimal.Round(amount, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>True when the amount has no more than two decimal places.</summary>
    public static bool HasValidScale(decimal amount) => decimal.Round(amount, Decimals) == amount;
}
