using System.Net;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;
using TripFundPro.IntegrationTests.Infrastructure;

namespace TripFundPro.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class LedgerTests(ApiFixture api)
{
    [IntegrationFact]
    public async Task Equal_split_balances_add_up_to_zero_and_the_plan_settles_them()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 10_000m, "Villa");
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.FriendMember.Id, 2_000.01m, "Fuel", "Fuel");

        var sheet = await trip.Friend.Client.GetJsonAsync<BalanceSheetDto>($"{trip.Url}/balances");

        Assert.Equal(12_000.01m, sheet.TotalSpent);
        Assert.Equal(12_000.01m, sheet.Balances.Sum(b => b.ExpenseShare));
        Assert.Equal(0m, sheet.Balances.Sum(b => b.Net));
        Assert.Equal(sheet.Balances.Where(b => b.Net < 0).Sum(b => -b.Net), sheet.SuggestedTransfers.Sum(t => t.Amount));

        var guest = sheet.Balances.Single(b => b.MemberId == trip.Guest.Id);
        Assert.InRange(guest.ExpenseShare, 4000.00m, 4000.01m); // a third of each bill; any leftover cent goes to one member
        Assert.Equal(-guest.ExpenseShare, guest.Net);
    }

    [IntegrationFact]
    public async Task Dashboard_adds_up_each_category_once()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 600m, "Lunch");
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.FriendMember.Id, 400m, "Dinner");
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.FriendMember.Id, 250m, "Fuel", "Fuel");

        var dashboard = await trip.Friend.Client.GetJsonAsync<EventDashboardDto>($"{trip.Url}/dashboard");

        Assert.Equal([("Food & Drinks", 1000m, 80m), ("Fuel", 250m, 20m)],
            dashboard.Categories.Select(c => (c.Name, c.Amount, c.Percentage)));
    }

    [IntegrationFact]
    public async Task Creates_are_idempotent_and_stale_updates_get_409()
    {
        var trip = await Trip.CreateAsync(api);
        var food = await api.CategoryIdAsync(trip.Organizer, "Food & Drinks");
        var id = Guid.CreateVersion7();
        var request = new SaveExpenseRequest("Lunch", trip.OrganizerMember.Id, food, 900m, new DateOnly(2026, 11, 2), SplitType.Equal, [], Id: id);

        var first = await trip.Organizer.Client.PostJsonAsync<ExpenseDto>($"{trip.Url}/expenses", request);
        var replay = await trip.Organizer.Client.PostJsonAsync<ExpenseDto>($"{trip.Url}/expenses", request);
        Assert.Equal(id, first.Id);
        Assert.Equal(first.RowVersion, replay.RowVersion);

        var updated = await trip.Organizer.Client.PutJsonAsync<ExpenseDto>($"{trip.Url}/expenses/{id}",
            request with { TotalAmount = 1200m, RowVersion = first.RowVersion });
        Assert.Equal(1200m, updated.TotalAmount);
        Assert.NotEqual(first.RowVersion, updated.RowVersion);

        var stale = await trip.Friend.Client.PutRawAsync($"{trip.Url}/expenses/{id}",
            request with { TotalAmount = 1500m, RowVersion = first.RowVersion });
        await stale.ExpectAsync(HttpStatusCode.Conflict);

        var list = await trip.Organizer.Client.GetJsonAsync<Application.Common.PagedResult<ExpenseListItemDto>>($"{trip.Url}/expenses");
        Assert.Single(list.Items);
    }

    [IntegrationFact]
    public async Task Foreign_currency_itemized_bill_converts_and_spreads_tax_without_drift()
    {
        var trip = await Trip.CreateAsync(api);
        var food = await api.CategoryIdAsync(trip.Organizer, "Food & Drinks");

        // USD 33.00 bill: items add to 30.00, the other 3.00 is tax and tip, spread in proportion.
        var expense = await trip.Organizer.Client.PostJsonAsync<ExpenseDto>($"{trip.Url}/expenses", new SaveExpenseRequest(
            "Seafood dinner", trip.OrganizerMember.Id, food, 33.00m, new DateOnly(2026, 11, 2), SplitType.Itemized, [],
            CurrencyCode: "usd", ExchangeRate: 299.87654321m,
            Items:
            [
                new("Lobster", 20.00m, [trip.OrganizerMember.Id, trip.FriendMember.Id]),
                new("Juice", 4.00m, [trip.Guest.Id]),
                new("Rice", 6.00m, [trip.OrganizerMember.Id, trip.FriendMember.Id, trip.Guest.Id]),
            ]));

        Assert.Equal("USD", expense.CurrencyCode);
        Assert.Equal(33.00m, expense.OriginalAmount);
        Assert.Equal(9895.93m, expense.TotalAmount); // 33 × 299.87654321, rounded to cents
        Assert.Equal(3, expense.Items!.Count);
        Assert.Equal(expense.TotalAmount, expense.Splits.Sum(s => s.ShareAmount));
        Assert.Equal(33.00m, expense.Splits.Sum(s => s.OriginalShareAmount));

        var guest = expense.Splits.Single(s => s.MemberId == trip.Guest.Id);
        Assert.Equal(6.60m, guest.OriginalShareAmount); // (4 + 2) × 33/30

        var sheet = await trip.Organizer.Client.GetJsonAsync<BalanceSheetDto>($"{trip.Url}/balances");
        Assert.Equal(9895.93m, sheet.TotalSpent);
        Assert.Equal(0m, sheet.Balances.Sum(b => b.Net));
    }

    [IntegrationFact]
    public async Task Invalid_expenses_are_rejected_with_problem_details()
    {
        var trip = await Trip.CreateAsync(api);
        var food = await api.CategoryIdAsync(trip.Organizer, "Food & Drinks");

        var foreignWithoutRate = await trip.Organizer.Client.PostRawAsync($"{trip.Url}/expenses", new SaveExpenseRequest(
            "Taxi", trip.OrganizerMember.Id, food, 10m, new DateOnly(2026, 11, 2), SplitType.Equal, [], CurrencyCode: "EUR"));
        await foreignWithoutRate.ExpectAsync(HttpStatusCode.UnprocessableEntity);

        var percentagesOff = await trip.Organizer.Client.PostRawAsync($"{trip.Url}/expenses", new SaveExpenseRequest(
            "Boat", trip.OrganizerMember.Id, food, 100m, new DateOnly(2026, 11, 2), SplitType.Percentage,
            [new(trip.OrganizerMember.Id, Percentage: 60), new(trip.FriendMember.Id, Percentage: 30)]));
        Assert.True(percentagesOff.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity,
            $"Expected 400/422, got {percentagesOff.StatusCode}");
        Assert.Equal("application/problem+json", percentagesOff.Content.Headers.ContentType?.MediaType);
    }

    [IntegrationFact]
    public async Task Event_currency_is_locked_once_money_is_recorded()
    {
        var trip = await Trip.CreateAsync(api);
        var evt = trip.Event;
        var change = new UpdateEventRequest(evt.Title, evt.Description, evt.StartDate, evt.EndDate, evt.Budget, "USD", evt.RowVersion);

        var renamedBefore = await trip.Organizer.Client.PutJsonAsync<EventDto>(trip.Url, change);
        Assert.Equal("USD", renamedBefore.Currency);

        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 50m);
        var locked = await trip.Organizer.Client.PutRawAsync(trip.Url,
            change with { Currency = "LKR", RowVersion = renamedBefore.RowVersion });
        await locked.ExpectAsync(HttpStatusCode.UnprocessableEntity);
    }
}
