using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.UnitTests;

public class SettlementWorkflowTests
{
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static Settlement New() => new() { FromMemberId = Guid.CreateVersion7(), ToMemberId = Guid.CreateVersion7(), Amount = 500m };

    [Fact]
    public void Paid_then_confirmed_counts_toward_balances()
    {
        var s = New();
        s.MarkPaid(Today.AddDays(-1), PaymentMethod.BankTransfer, "TRX-9");
        Assert.Equal(SettlementStatus.Paid, s.Status);
        Assert.False(s.IsSettled);

        s.Confirm(Today, "user-1", Now);
        Assert.Equal(SettlementStatus.Confirmed, s.Status);
        Assert.True(s.IsSettled);
        Assert.Equal(Today.AddDays(-1), s.SettledDate); // keeps the date the payer gave
        Assert.Equal("user-1", s.ConfirmedBy);
        Assert.Equal(Now, s.ConfirmedAt);
    }

    [Fact]
    public void Cash_handed_over_can_be_confirmed_directly()
    {
        var s = New();
        s.Confirm(Today, "organizer", Now);
        Assert.True(s.IsSettled);
        Assert.Equal(Today, s.SettledDate);
    }

    [Fact]
    public void Dispute_then_pay_again_then_confirm()
    {
        var s = New();
        s.MarkPaid(Today, null, null);
        s.Dispute("Nothing arrived in my account");
        Assert.Equal(SettlementStatus.Disputed, s.Status);
        Assert.Equal("Nothing arrived in my account", s.DisputeReason);

        s.MarkPaid(Today, PaymentMethod.MobileWallet, "EZ-1");
        Assert.Equal(SettlementStatus.Paid, s.Status);
        Assert.Null(s.DisputeReason);

        s.Confirm(Today, "user-2", Now);
        Assert.True(s.IsSettled);
    }

    [Fact]
    public void Illegal_transitions_are_rejected()
    {
        var pending = New();
        Assert.Throws<DomainException>(() => pending.Dispute("no"));          // nothing was paid yet
        Assert.Throws<DomainException>(() => pending.RevokeConfirmation());

        var paid = New();
        paid.MarkPaid(Today, null, null);
        Assert.Throws<DomainException>(() => paid.MarkPaid(Today, null, null));
        Assert.Throws<DomainException>(() => paid.Dispute("  "));            // a reason is required

        var confirmed = New();
        confirmed.Confirm(Today, "u", Now);
        Assert.Throws<DomainException>(() => confirmed.Confirm(Today, "u", Now));
        Assert.Throws<DomainException>(() => confirmed.MarkPaid(Today, null, null));
    }

    [Fact]
    public void Organizer_can_revoke_a_confirmation()
    {
        var s = New();
        s.Confirm(Today, "u", Now);
        s.RevokeConfirmation();

        Assert.Equal(SettlementStatus.Paid, s.Status);
        Assert.False(s.IsSettled);
        Assert.Null(s.ConfirmedAt);
        Assert.Null(s.ConfirmedBy);
    }
}
