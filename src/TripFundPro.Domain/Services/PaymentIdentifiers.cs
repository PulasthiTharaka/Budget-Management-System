using System.Numerics;
using System.Text.RegularExpressions;

namespace TripFundPro.Domain.Services;

/// <summary>Format checks for payout identifiers. They catch typos; they do not prove an account exists.</summary>
public static partial class PaymentIdentifiers
{
    /// <summary>Removes spaces and upper-cases an IBAN.</summary>
    public static string NormalizeIban(string iban) => new string(iban.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary>
    /// ISO 13616 check: 15–34 characters, a country code and two check digits, and the mod-97 checksum must equal 1.
    /// </summary>
    public static bool IsValidIban(string iban)
    {
        var value = NormalizeIban(iban);
        if (!IbanShape().IsMatch(value)) return false;

        // Move the first four characters to the end, turn letters into 10..35, then take the number mod 97.
        var rearranged = value[4..] + value[..4];
        var digits = string.Concat(rearranged.Select(c => char.IsLetter(c) ? (c - 'A' + 10).ToString() : c.ToString()));
        return BigInteger.Parse(digits) % 97 == 1;
    }

    /// <summary>A UPI virtual payment address: <c>handle@provider</c>.</summary>
    public static bool IsValidUpiId(string upiId) => UpiShape().IsMatch(upiId.Trim());

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex IbanShape();

    [GeneratedRegex("^[a-zA-Z0-9._-]{2,256}@[a-zA-Z][a-zA-Z0-9]{1,63}$")]
    private static partial Regex UpiShape();
}
