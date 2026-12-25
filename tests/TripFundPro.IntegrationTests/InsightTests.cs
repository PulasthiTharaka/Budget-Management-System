using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using TripFundPro.Application.Features.Activity;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Sharing;
using TripFundPro.Domain.Enums;
using TripFundPro.IntegrationTests.Infrastructure;

namespace TripFundPro.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class InsightTests(ApiFixture api)
{
    // Smallest valid PNG (1×1 transparent pixel).
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    [IntegrationFact]
    public async Task Category_caps_drive_health_and_analytics()
    {
        var trip = await Trip.CreateAsync(api, budget: 10_000m);
        var food = await api.CategoryIdAsync(trip.Organizer, "Food & Drinks");
        var fuel = await api.CategoryIdAsync(trip.Organizer, "Fuel");

        await trip.Organizer.Client.PutJsonAsync<BudgetOverviewDto>($"{trip.Url}/budgets/{food}", new SetCategoryBudgetRequest(1000m));
        await trip.Organizer.Client.PutJsonAsync<BudgetOverviewDto>($"{trip.Url}/budgets/{fuel}", new SetCategoryBudgetRequest(5000m));
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 960m, "Dinner", date: new DateOnly(2026, 11, 1));
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.FriendMember.Id, 1000m, "Fuel", "Fuel", new DateOnly(2026, 11, 2));

        var overview = await trip.Friend.Client.GetJsonAsync<BudgetOverviewDto>($"{trip.Url}/budgets");
        Assert.Equal(BudgetHealth.Critical, overview.Categories.Single(c => c.CategoryId == food).Health); // 96 %
        Assert.Equal(BudgetHealth.Healthy, overview.Categories.Single(c => c.CategoryId == fuel).Health); // 20 %
        Assert.Equal(6000m, overview.CategoryCapsTotal);
        Assert.Equal(19.6m, overview.TotalPercentUsed);

        var analytics = await trip.Friend.Client.GetJsonAsync<EventAnalyticsDto>($"{trip.Url}/analytics");
        Assert.Equal(1960m, analytics.BurnRate.Spent);
        Assert.Equal(1960m, analytics.DailySpend[^1].Cumulative);
        Assert.Equal([960m, 1000m, 0m], analytics.DailySpend.Select(d => d.Amount));
        Assert.Equal(analytics.Members.Sum(m => m.Consumed), 1960m);
        Assert.All(analytics.Members, m => Assert.Equal(m.Net, m.Contributed - m.Consumed));

        // Removing a cap keeps the category's spending but drops its health.
        var removed = await (await trip.Organizer.Client.DeleteAsync($"{trip.Url}/budgets/{food}")).ReadAsync<BudgetOverviewDto>();
        Assert.Null(removed.Categories.Single(c => c.CategoryId == food).Health);
    }

    [IntegrationFact]
    public async Task Activity_feed_tells_what_happened_newest_first()
    {
        var trip = await Trip.CreateAsync(api);
        var expense = await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 1500m, "Snorkeling", "Activities");
        await trip.Organizer.Client.PutJsonAsync<object>($"{trip.Url}/expenses/{expense.Id}", new Application.Features.Expenses.SaveExpenseRequest(
            "Snorkeling", trip.OrganizerMember.Id, expense.CategoryId, 1800m, expense.ExpenseDate, SplitType.Equal, [], RowVersion: expense.RowVersion));

        var page = await trip.Friend.Client.GetJsonAsync<ActivityPageDto>($"{trip.Url}/activity?pageSize=50");

        Assert.Equal("Kasun Perera updated 'Snorkeling' from LKR 1,500.00 to LKR 1,800.00", page.Items[0].Summary);
        Assert.Contains(page.Items, i => i.Summary == "Kasun Perera added 'Snorkeling' (LKR 1,500.00)");
        Assert.Contains(page.Items, i => i.Summary.Contains("added Amali Fernando"));
        Assert.True(page.Items.Zip(page.Items.Skip(1)).All(p => p.First.Id > p.Second.Id));

        var older = await trip.Friend.Client.GetJsonAsync<ActivityPageDto>($"{trip.Url}/activity?pageSize=1&before={page.Items[0].Id}");
        Assert.Equal(page.Items[1].Id, older.Items.Single().Id);
    }

    [IntegrationFact]
    public async Task Payment_details_and_qr_codes_are_visible_to_co_members_only()
    {
        var trip = await Trip.CreateAsync(api);
        var outsider = await api.NewUserAsync("Outsider");

        var badIban = await trip.Friend.Client.PostRawAsync("/api/me/payment-details",
            new SavePaymentDetailRequest(PaymentDetailType.Iban, "Broken", "GB00 WEST 1234 5698 7654 32"));
        Assert.True(badIban.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity, $"Got {badIban.StatusCode}");

        var upi = await trip.Friend.Client.PostJsonAsync<PaymentDetailDto>("/api/me/payment-details",
            new SavePaymentDetailRequest(PaymentDetailType.Upi, "GPay", "nimal@okbank", IsPreferred: true));

        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "qr.png");
        var withQr = await (await trip.Friend.Client.PostAsync($"/api/payment-details/{upi.Id}/qr", form)).ReadAsync<PaymentDetailDto>();
        Assert.True(withQr.HasQrCode);

        // A co-member sees the details and can fetch the QR image.
        var roster = await trip.Organizer.Client.GetJsonAsync<List<MemberPaymentDetailsDto>>($"{trip.Url}/payment-details");
        Assert.Equal("nimal@okbank", roster.Single(m => m.MemberId == trip.FriendMember.Id).Details.Single().AccountIdentifier);
        var qr = await trip.Organizer.Client.GetAsync($"/api/payment-details/{upi.Id}/qr");
        await qr.ExpectAsync(HttpStatusCode.OK);
        Assert.Equal(Png, await qr.Content.ReadAsByteArrayAsync());

        // Someone who shares no event with the owner cannot.
        await (await outsider.Client.GetAsync($"/api/payment-details/{upi.Id}/qr")).ExpectAsync(HttpStatusCode.NotFound);

        // A text file renamed to .png is refused by the signature check.
        var fake = new MultipartFormDataContent();
        var text = new ByteArrayContent("not an image"u8.ToArray());
        text.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        fake.Add(text, "file", "qr.png");
        var refused = await trip.Friend.Client.PostAsync($"/api/payment-details/{upi.Id}/qr", fake);
        Assert.True(refused.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity, $"Got {refused.StatusCode}");
    }

    [IntegrationFact]
    public async Task Share_link_gives_an_anonymous_read_only_view_until_revoked()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 900m, "Villa");

        var created = await trip.Organizer.Client.PostJsonAsync<CreatedShareLinkDto>($"{trip.Url}/share-links",
            new CreateShareLinkRequest("Family", 7));
        Assert.True(created.Token.Length >= 40);

        var anon = api.Anonymous();
        var view = await anon.GetElementAsync($"/api/public/events/{created.Token}");
        Assert.Equal("Matara trip", view.GetProperty("title").GetString());
        var raw = view.GetRawText();
        Assert.DoesNotContain("@example.test", raw);  // no emails
        Assert.DoesNotContain("receipt", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, view.GetProperty("balances").GetArrayLength());

        var wrongToken = created.Token[..^1] + (created.Token[^1] == 'A' ? 'B' : 'A');
        await (await anon.GetAsync($"/api/public/events/{wrongToken}")).ExpectAsync(HttpStatusCode.NotFound);

        var links = await trip.Organizer.Client.GetJsonAsync<List<ShareLinkDto>>($"{trip.Url}/share-links");
        Assert.Equal(1, links.Single().AccessCount);
        Assert.DoesNotContain(created.Token, JsonSerializer.Serialize(links));

        await trip.Organizer.Client.PostJsonAsync<ShareLinkDto>($"{trip.Url}/share-links/{created.Link.Id}/revoke");
        await (await anon.GetAsync($"/api/public/events/{created.Token}")).ExpectAsync(HttpStatusCode.NotFound);
    }
}
