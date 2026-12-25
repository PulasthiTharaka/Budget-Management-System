using System.Net;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;
using TripFundPro.IntegrationTests.Infrastructure;

namespace TripFundPro.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class SettlementTests(ApiFixture api)
{
    [IntegrationFact]
    public async Task Payer_marks_paid_recipient_confirms_and_only_then_balances_move()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 9000m, "Villa");

        // The payer records a sent payment: it waits for the recipient.
        var payment = await trip.Friend.Client.PostJsonAsync<SettlementDto>($"{trip.Url}/settlements",
            new RecordSettlementRequest(trip.FriendMember.Id, trip.OrganizerMember.Id, 3000m, PaymentMethod: PaymentMethod.BankTransfer));
        Assert.Equal(SettlementStatus.Paid, payment.Status);
        Assert.Equal(-3000m, await NetOf(trip, trip.FriendMember.Id));

        // The payer cannot confirm their own payment.
        await (await trip.Friend.Client.PostRawAsync($"{trip.Url}/settlements/{payment.Id}/confirm"))
            .ExpectAsync(HttpStatusCode.Forbidden);

        var confirmed = await trip.Organizer.Client.PostJsonAsync<SettlementDto>($"{trip.Url}/settlements/{payment.Id}/confirm",
            new ConfirmSettlementRequest(payment.RowVersion));
        Assert.Equal(SettlementStatus.Confirmed, confirmed.Status);
        Assert.NotNull(confirmed.ConfirmedAt);
        Assert.Equal(0m, await NetOf(trip, trip.FriendMember.Id));

        // The organizer can take a confirmation back; the money stops counting again.
        var revoked = await trip.Organizer.Client.PostJsonAsync<SettlementDto>(
            $"{trip.Url}/settlements/{payment.Id}/revoke-confirmation", new ConfirmSettlementRequest(confirmed.RowVersion));
        Assert.Equal(SettlementStatus.Paid, revoked.Status);
        Assert.Equal(-3000m, await NetOf(trip, trip.FriendMember.Id));
    }

    [IntegrationFact]
    public async Task Recipient_disputes_and_the_payer_marks_paid_again()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 600m);

        var payment = await trip.Friend.Client.PostJsonAsync<SettlementDto>($"{trip.Url}/settlements",
            new RecordSettlementRequest(trip.FriendMember.Id, trip.OrganizerMember.Id, 200m));

        var disputed = await trip.Organizer.Client.PostJsonAsync<SettlementDto>($"{trip.Url}/settlements/{payment.Id}/dispute",
            new DisputeSettlementRequest("Nothing arrived in my account", payment.RowVersion));
        Assert.Equal(SettlementStatus.Disputed, disputed.Status);
        Assert.Equal("Nothing arrived in my account", disputed.DisputeReason);

        var settleUp = await trip.Friend.Client.GetJsonAsync<SettleUpDto>($"{trip.Url}/settle-up");
        Assert.Contains(settleUp.Disputed, s => s.Id == payment.Id);

        var again = await trip.Friend.Client.PostJsonAsync<SettlementDto>($"{trip.Url}/settlements/{payment.Id}/mark-paid",
            new MarkSettlementPaidRequest(PaymentReference: "TRX-42", RowVersion: disputed.RowVersion));
        Assert.Equal(SettlementStatus.Paid, again.Status);

        var organizerView = await trip.Organizer.Client.GetJsonAsync<SettleUpDto>($"{trip.Url}/settle-up");
        Assert.Contains(organizerView.AwaitingMyConfirmation, s => s.Id == payment.Id);
    }

    [IntegrationFact]
    public async Task Organizer_payment_for_a_member_without_an_account_is_confirmed_at_once()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 300m);

        var cash = await trip.Organizer.Client.PostJsonAsync<SettlementDto>($"{trip.Url}/settlements",
            new RecordSettlementRequest(trip.Guest.Id, trip.OrganizerMember.Id, 100m, PaymentMethod: PaymentMethod.Cash));

        Assert.Equal(SettlementStatus.Confirmed, cash.Status);
        Assert.Equal(0m, await NetOf(trip, trip.Guest.Id));
    }

    [IntegrationFact]
    public async Task Settle_up_cards_carry_the_recipients_payment_details()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.Organizer.Client.PostJsonAsync<PaymentDetailDto>("/api/me/payment-details", new SavePaymentDetailRequest(
            PaymentDetailType.Iban, "Euro account", "GB82 WEST 1234 5698 7654 32", AccountName: "K Perera", IsPreferred: true));
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 900m);

        var settleUp = await trip.Friend.Client.GetJsonAsync<SettleUpDto>($"{trip.Url}/settle-up");

        Assert.Equal(trip.FriendMember.Id, settleUp.MyMemberId);
        Assert.Equal(-300m, settleUp.MyNet);
        var card = Assert.Single(settleUp.Cards, c => c.IPay);
        Assert.Equal(trip.OrganizerMember.Id, card.ToMemberId);
        Assert.Equal(300m, card.Amount);
        var detail = Assert.Single(card.RecipientPaymentDetails);
        Assert.Equal("GB82WEST12345698765432", detail.AccountIdentifier.Replace(" ", ""));
    }

    private static async Task<decimal> NetOf(Trip trip, Guid memberId) =>
        (await trip.Organizer.Client.GetJsonAsync<BalanceSheetDto>($"{trip.Url}/balances")).Balances.Single(b => b.MemberId == memberId).Net;
}
