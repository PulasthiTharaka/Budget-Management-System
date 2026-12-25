using System.Net;
using System.Net.Http.Headers;
using TripFundPro.Api.Auth;
using TripFundPro.Api.Endpoints;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.IntegrationTests.Infrastructure;

namespace TripFundPro.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AuthAndAccessTests(ApiFixture api)
{
    [IntegrationFact]
    public async Task Register_issues_tokens_and_me_returns_the_user()
    {
        var user = await api.NewUserAsync("Sahan Jayasuriya");

        var me = await user.Client.GetJsonAsync<UserInfo>("/api/auth/me");
        Assert.Equal(user.Email, me.Email);
        Assert.Equal("Sahan Jayasuriya", me.DisplayName);
    }

    [IntegrationFact]
    public async Task Refresh_tokens_rotate_and_a_reused_token_is_rejected()
    {
        var user = await api.NewUserAsync("Rotation User");
        var anon = api.Anonymous();

        var first = await anon.PostJsonAsync<TokenResponse>("/api/auth/refresh", new RefreshRequest(user.Tokens.RefreshToken));
        Assert.NotEqual(user.Tokens.RefreshToken, first.RefreshToken);

        var reuse = await anon.PostRawAsync("/api/auth/refresh", new RefreshRequest(user.Tokens.RefreshToken));
        await reuse.ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task Wrong_password_and_missing_token_are_401()
    {
        var user = await api.NewUserAsync("Login User");
        var anon = api.Anonymous();

        await (await anon.PostRawAsync("/api/auth/login", new LoginRequest(user.Email, "not-the-password"))).ExpectAsync(HttpStatusCode.Unauthorized);
        await (await anon.GetAsync("/api/events")).ExpectAsync(HttpStatusCode.Unauthorized);

        var bad = api.Anonymous();
        bad.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not.a.jwt");
        await (await bad.GetAsync("/api/events")).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task Linked_member_sees_the_event_and_an_outsider_gets_404_everywhere()
    {
        var trip = await Trip.CreateAsync(api);
        var outsider = await api.NewUserAsync("Outsider");

        var mine = await trip.Friend.Client.GetJsonAsync<List<EventDto>>("/api/events");
        Assert.Contains(mine, e => e.Id == trip.Id);

        foreach (var url in new[]
                 {
                     trip.Url, $"{trip.Url}/balances", $"{trip.Url}/expenses", $"{trip.Url}/analytics",
                     $"{trip.Url}/activity", $"{trip.Url}/payment-details", $"{trip.Url}/reports/summary.pdf",
                 })
        {
            await (await outsider.Client.GetAsync(url)).ExpectAsync(HttpStatusCode.NotFound);
        }
        Assert.DoesNotContain(await outsider.Client.GetJsonAsync<List<EventDto>>("/api/events"), e => e.Id == trip.Id);
    }

    [IntegrationFact]
    public async Task Participants_cannot_do_organizer_actions()
    {
        var trip = await Trip.CreateAsync(api);
        var food = await api.CategoryIdAsync(trip.Friend, "Food & Drinks");

        await (await trip.Friend.Client.PutRawAsync($"{trip.Url}/budgets/{food}", new { amount = 1000 })).ExpectAsync(HttpStatusCode.Forbidden);
        await (await trip.Friend.Client.PostRawAsync($"{trip.Url}/share-links", new { label = "x" })).ExpectAsync(HttpStatusCode.Forbidden);
        await (await trip.Friend.Client.PostRawAsync($"{trip.Url}/members", new { displayName = "Someone" })).ExpectAsync(HttpStatusCode.Forbidden);

        // Reading is fine.
        await trip.Friend.Client.GetJsonAsync<BalanceSheetDto>($"{trip.Url}/balances");
    }
}
