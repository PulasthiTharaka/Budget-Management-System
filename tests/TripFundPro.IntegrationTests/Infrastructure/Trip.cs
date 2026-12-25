using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Members;
using TripFundPro.Domain.Enums;

namespace TripFundPro.IntegrationTests.Infrastructure;

/// <summary>
/// A trip set up through the API: an organizer with an account, a participant with an account (linked by email) and a
/// participant without one.
/// </summary>
public sealed class Trip
{
    public required ApiFixture Api { get; init; }
    public required EventDto Event { get; init; }
    public required UserSession Organizer { get; init; }
    public required UserSession Friend { get; init; }
    public required MemberDto OrganizerMember { get; init; }
    public required MemberDto FriendMember { get; init; }
    public required MemberDto Guest { get; init; }

    public Guid Id => Event.Id;
    public string Url => $"/api/events/{Event.Id}";

    public static async Task<Trip> CreateAsync(ApiFixture api, string currency = "LKR", decimal? budget = 100_000m)
    {
        var organizer = await api.NewUserAsync("Kasun Perera");
        var friend = await api.NewUserAsync("Nimal Silva");

        var evt = await organizer.Client.PostJsonAsync<EventDto>("/api/events", new CreateEventRequest(
            "Matara trip", "Integration test", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 3), budget, currency));
        var url = $"/api/events/{evt.Id}";

        var members = await organizer.Client.GetJsonAsync<List<MemberDto>>($"{url}/members");
        var friendMember = await organizer.Client.PostJsonAsync<MemberDto>($"{url}/members",
            new AddMemberRequest("Nimal Silva", Email: friend.Email));
        var guest = await organizer.Client.PostJsonAsync<MemberDto>($"{url}/members", new AddMemberRequest("Amali Fernando"));

        return new Trip
        {
            Api = api,
            Event = evt,
            Organizer = organizer,
            Friend = friend,
            OrganizerMember = members.Single(m => m.Role == MemberRole.Organizer),
            FriendMember = friendMember,
            Guest = guest,
        };
    }

    public async Task<ExpenseDto> AddEqualExpenseAsync(UserSession by, Guid payerMemberId, decimal amount, string title = "Dinner",
        string category = "Food & Drinks", DateOnly? date = null) =>
        await by.Client.PostJsonAsync<ExpenseDto>($"{Url}/expenses", new SaveExpenseRequest(
            title, payerMemberId, await Api.CategoryIdAsync(by, category), amount, date ?? new DateOnly(2026, 11, 1),
            SplitType.Equal, []));
}
