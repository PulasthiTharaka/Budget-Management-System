using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.UnitTests;

public class PaymentAndSharingTests
{
    [Theory]
    [InlineData("GB82 WEST 1234 5698 7654 32")]
    [InlineData("DE89370400440532013000")]
    [InlineData("fr14 2004 1010 0505 0001 3m02 606")]
    public void Valid_ibans_pass_the_checksum(string iban) => Assert.True(PaymentIdentifiers.IsValidIban(iban));

    [Theory]
    [InlineData("GB82WEST12345698765431")]   // one digit off
    [InlineData("GB82")]
    [InlineData("1234567890123456")]
    public void Invalid_ibans_fail(string iban) => Assert.False(PaymentIdentifiers.IsValidIban(iban));

    [Theory]
    [InlineData("amali.f@okhdfcbank", true)]
    [InlineData("98765-43210@ybl", true)]
    [InlineData("amali", false)]
    [InlineData("@upi", false)]
    [InlineData("a@1bank", false)]
    public void Upi_ids_must_look_like_handle_at_provider(string upi, bool valid) =>
        Assert.Equal(valid, PaymentIdentifiers.IsValidUpiId(upi));

    [Fact]
    public void Payment_detail_normalizes_identifiers()
    {
        var iban = new PaymentDetail { Label = "Euro account", AccountIdentifier = "" };
        iban.SetAccount(PaymentDetailType.Iban, " gb82 west 1234 5698 7654 32 ");
        Assert.Equal("GB82WEST12345698765432", iban.AccountIdentifier);

        var upi = new PaymentDetail { Label = "UPI", AccountIdentifier = "" };
        upi.SetAccount(PaymentDetailType.Upi, "Amali.F@OKHDFCBANK");
        Assert.Equal("amali.f@okhdfcbank", upi.AccountIdentifier);

        var bank = new PaymentDetail { Label = "Savings", AccountIdentifier = "" };
        bank.SetAccount(PaymentDetailType.BankAccount, " 0012 3456 7890 ");
        Assert.Equal("0012 3456 7890", bank.AccountIdentifier);

        Assert.Throws<DomainException>(() => iban.SetAccount(PaymentDetailType.Iban, "GB00WEST12345698765432"));
        Assert.Throws<DomainException>(() => bank.SetAccount(PaymentDetailType.BankAccount, "  "));
    }

    [Fact]
    public void Share_tokens_are_random_url_safe_and_stored_only_as_hashes()
    {
        var (token, hash) = ShareTokens.Create();
        var (other, _) = ShareTokens.Create();

        Assert.True(ShareTokens.LooksValid(token));
        Assert.NotEqual(token, other);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, ShareTokens.Hash(token));
        Assert.DoesNotContain(token, hash);
        Assert.False(ShareTokens.LooksValid("short"));
        Assert.False(ShareTokens.LooksValid(new string('a', 42) + "/"));
    }

    [Fact]
    public void Share_links_expire_and_can_be_revoked_once()
    {
        var now = new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
        var link = new EventShareLink { TokenHash = ShareTokens.Create().Hash, ExpiresAt = now.AddDays(7) };

        Assert.True(link.IsActive(now));
        Assert.False(link.IsActive(now.AddDays(8)));

        link.RecordAccess(now);
        Assert.Equal(1, link.AccessCount);
        Assert.Equal(now, link.LastAccessedAt);

        link.Revoke(now);
        Assert.False(link.IsActive(now));
        Assert.Throws<DomainException>(() => link.Revoke(now));
    }
}
