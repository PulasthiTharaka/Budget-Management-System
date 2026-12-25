using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Sync;
using TripFundPro.Domain.Enums;
using TripFundPro.IntegrationTests.Infrastructure;

namespace TripFundPro.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class SyncAndReportTests(ApiFixture api)
{
    private sealed record PushResult(string OpId, string Status, int HttpStatus, string? Title, string? Detail, JsonElement? Data);
    private sealed record PushResponse(List<PushResult> Results, bool Completed);

    private static JsonElement Payload(object body) => JsonSerializer.SerializeToElement(body, Json.Options);

    [IntegrationFact]
    public async Task Pull_returns_everything_once_then_only_changes()
    {
        var trip = await Trip.CreateAsync(api);
        var food = await api.CategoryIdAsync(trip.Friend, "Food & Drinks");
        await trip.Organizer.Client.PutJsonAsync<BudgetOverviewDto>($"{trip.Url}/budgets/{food}", new SetCategoryBudgetRequest(5000m));
        var expense = await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 3000m);

        var full = await trip.Friend.Client.GetJsonAsync<SyncPullResponse>("/api/sync/pull");
        Assert.Contains(full.Events, e => e.Id == trip.Id);
        Assert.Equal(3, full.Members.Count(m => m.EventId == trip.Id));
        var pulled = Assert.Single(full.Expenses, e => e.Id == expense.Id);
        Assert.Equal(3, pulled.Splits.Count);
        Assert.Equal("LKR", pulled.CurrencyCode);
        Assert.Contains(full.CategoryBudgets, b => b.EventId == trip.Id && b.Amount == 5000m);
        Assert.NotEmpty(full.Categories);

        var nothingNew = await trip.Friend.Client.GetJsonAsync<SyncPullResponse>($"/api/sync/pull?since={Uri.EscapeDataString(full.NextToken)}");
        Assert.DoesNotContain(nothingNew.Expenses, e => e.EventId == trip.Id);

        await (await trip.Organizer.Client.DeleteAsync($"{trip.Url}/expenses/{expense.Id}")).ExpectAsync(HttpStatusCode.NoContent);
        var delta = await trip.Friend.Client.GetJsonAsync<SyncPullResponse>($"/api/sync/pull?since={Uri.EscapeDataString(nothingNew.NextToken)}");
        Assert.True(Assert.Single(delta.Expenses, e => e.Id == expense.Id).IsDeleted);
    }

    [IntegrationFact]
    public async Task Push_applies_in_order_is_idempotent_and_reports_conflicts_and_rejections()
    {
        var trip = await Trip.CreateAsync(api);
        var food = await api.CategoryIdAsync(trip.Friend, "Food & Drinks");
        var expenseId = Guid.CreateVersion7();
        var create = new SaveExpenseRequest("Kottu", trip.FriendMember.Id, food, 1500m, new DateOnly(2026, 11, 2), SplitType.Equal, [], Id: expenseId);

        var first = await trip.Friend.Client.PostJsonAsync<PushResponse>("/api/sync/push", new SyncPushRequest(
        [
            new("1", SyncOperationTypes.ExpenseCreate, trip.Id, Payload: Payload(create)),
            new("2", SyncOperationTypes.ExpenseCreate, trip.Id, Payload: Payload(create)), // replayed after a timeout
            new("3", "expense.teleport", trip.Id),
            new("4", SyncOperationTypes.ExpenseUpdate, trip.Id, expenseId, Payload(create with { TotalAmount = 1800m, RowVersion = 1 })),
        ]));

        Assert.True(first.Completed);
        Assert.Equal(["applied", "applied", "rejected", "conflict"], first.Results.Select(r => r.Status));
        Assert.Equal([200, 200, 400, 409], first.Results.Select(r => r.HttpStatus));
        Assert.Equal(expenseId, first.Results[0].Data!.Value.GetProperty("id").GetGuid());

        var rowVersion = first.Results[1].Data!.Value.GetProperty("rowVersion").GetUInt64();
        var second = await trip.Friend.Client.PostJsonAsync<PushResponse>("/api/sync/push", new SyncPushRequest(
        [
            new("5", SyncOperationTypes.ExpenseUpdate, trip.Id, expenseId, Payload(create with { TotalAmount = 1800m, RowVersion = rowVersion })),
        ]));
        Assert.Equal("applied", second.Results.Single().Status);

        var stored = await trip.Organizer.Client.GetJsonAsync<ExpenseDto>($"{trip.Url}/expenses/{expenseId}");
        Assert.Equal(1800m, stored.TotalAmount);

        // An outsider's push is rejected per operation, exactly like the REST call (404, not 403).
        var outsider = await api.NewUserAsync("Outsider");
        var denied = await outsider.Client.PostJsonAsync<PushResponse>("/api/sync/push", new SyncPushRequest(
            [new("6", SyncOperationTypes.ExpenseDelete, trip.Id, expenseId)]));
        Assert.Equal(404, denied.Results.Single().HttpStatus);
    }

    [IntegrationFact]
    public async Task Reports_download_for_members()
    {
        var trip = await Trip.CreateAsync(api);
        await trip.AddEqualExpenseAsync(trip.Organizer, trip.OrganizerMember.Id, 4500m);

        var pdf = await trip.Friend.Client.GetAsync($"{trip.Url}/reports/summary.pdf");
        await pdf.ExpectAsync(HttpStatusCode.OK);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.True((await pdf.Content.ReadAsByteArrayAsync()).AsSpan().StartsWith("%PDF-"u8));

        var statement = await trip.Friend.Client.GetAsync($"{trip.Url}/reports/members/{trip.Guest.Id}/statement.pdf");
        await statement.ExpectAsync(HttpStatusCode.OK);
        Assert.Contains("statement", statement.Content.Headers.ContentDisposition?.FileName ?? "");

        var xlsx = await trip.Friend.Client.GetAsync($"{trip.Url}/reports/summary.xlsx");
        await xlsx.ExpectAsync(HttpStatusCode.OK);
        using var wb = new XLWorkbook(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync()));
        Assert.Equal(1, wb.Worksheet("Expenses").Table("Expenses").DataRange.RowCount());
        Assert.Equal(3, wb.Worksheet("Splits").Table("Splits").DataRange.RowCount());
    }
}
