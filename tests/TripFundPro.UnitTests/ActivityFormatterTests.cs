using TripFundPro.Application.Features.Activity;

namespace TripFundPro.UnitTests;

public class ActivityFormatterTests
{
    private static readonly Guid Pulasthi = Guid.CreateVersion7(), Nimal = Guid.CreateVersion7(), Amali = Guid.CreateVersion7();
    private static readonly Guid Dinner = Guid.CreateVersion7(), Food = Guid.CreateVersion7(), Payment = Guid.CreateVersion7();
    private static readonly DateTimeOffset At = new(2026, 12, 13, 18, 30, 0, TimeSpan.Zero);

    private static readonly ActivityLookups Lookups = new()
    {
        Currency = "LKR",
        ActorNames = new Dictionary<string, string> { ["u-pulasthi"] = "Pulasthi", ["u-nimal"] = "Nimal" },
        MemberNames = new Dictionary<Guid, string> { [Pulasthi] = "Pulasthi", [Nimal] = "Nimal", [Amali] = "Amali" },
        CategoryNames = new Dictionary<Guid, string> { [Food] = "Food & Drinks" },
        Expenses = new Dictionary<Guid, ActivityLookups.ExpenseInfo> { [Dinner] = new("Dinner at Ella", 14500m, "LKR", 14500m) },
        Settlements = new Dictionary<Guid, ActivityLookups.SettlementInfo> { [Payment] = new(Amali, Nimal, 5000m) },
    };

    private static ActivityItemDto Format(string entity, Guid id, string action, string? json, string? user = "u-pulasthi") =>
        ActivityFormatter.Format(new ActivityEntry(1, At, user, entity, id.ToString(), action, json), Lookups);

    [Fact]
    public void Amount_change_reads_as_a_sentence()
    {
        var item = Format("Expense", Dinner, "Updated", """{"TotalAmount":{"old":12000.00,"new":14500.00},"OriginalAmount":{"old":12000.00,"new":14500.00}}""");

        Assert.Equal("Pulasthi updated 'Dinner at Ella' from LKR 12,000.00 to LKR 14,500.00", item.Summary);
        Assert.Equal("Expense", item.EntityType);
        Assert.Contains(item.Changes, c => c is { Field: "Amount", From: "LKR 12,000.00", To: "LKR 14,500.00" });
    }

    [Fact]
    public void Foreign_expense_shows_both_currencies()
    {
        var item = Format("Expense", Guid.CreateVersion7(), "Created",
            """{"Title":"Snorkel trip","TotalAmount":13644.38,"CurrencyCode":"USD","OriginalAmount":45.50,"ExchangeRate":299.87654321}""");

        Assert.Equal("Pulasthi added 'Snorkel trip' (USD 45.50 ≈ LKR 13,644.38)", item.Summary);
        Assert.Empty(item.Changes); // creates are summarised, not itemised
    }

    [Fact]
    public void Deleted_expense_uses_the_stored_title()
    {
        Assert.Equal("Nimal deleted 'Dinner at Ella'", Format("Expense", Dinner, "Deleted", null, "u-nimal").Summary);
    }

    [Fact]
    public void Ids_in_changes_become_names()
    {
        var item = Format("Expense", Dinner, "Updated",
            $$$"""{"PayerMemberId":{"old":"{{{Pulasthi}}}","new":"{{{Nimal}}}"},"CategoryId":{"old":null,"new":"{{{Food}}}"},"ExpenseDate":{"old":"2026-12-12","new":"2026-12-13"},"Split":{"old":null,"new":"changed"}}""");

        Assert.Equal("Pulasthi updated 'Dinner at Ella'", item.Summary);
        Assert.Contains(item.Changes, c => c is { Field: "Paid by", From: "Pulasthi", To: "Nimal" });
        Assert.Contains(item.Changes, c => c is { Field: "Category", From: null, To: "Food & Drinks" });
        Assert.Contains(item.Changes, c => c is { Field: "Date", From: "12 Dec 2026", To: "13 Dec 2026" });
        Assert.Contains(item.Changes, c => c is { Field: "Split details", To: "changed" });
    }

    [Fact]
    public void Settlement_confirmation_by_the_recipient()
    {
        var item = Format("Settlement", Payment, "Updated", """{"Status":{"old":"Paid","new":"Confirmed"}}""", "u-nimal");
        Assert.Equal("Nimal confirmed receiving LKR 5,000.00 from Amali", item.Summary);
    }

    [Theory]
    [InlineData("""{"Status":{"old":"Pending","new":"Paid"}}""", "Pulasthi marked the payment of LKR 5,000.00 from Amali to Nimal as paid")]
    [InlineData("""{"Status":{"old":"Confirmed","new":"Paid"}}""", "Pulasthi un-confirmed the payment of LKR 5,000.00 from Amali to Nimal")]
    [InlineData("""{"Status":{"old":1,"new":2}}""", "Pulasthi confirmed the payment of LKR 5,000.00 from Amali to Nimal")] // old numeric rows
    [InlineData("""{"Status":{"old":"Paid","new":"Disputed"},"DisputeReason":{"old":null,"new":"Not received"}}""",
        "Pulasthi disputed the payment of LKR 5,000.00 from Amali to Nimal: \"Not received\"")]
    public void Settlement_status_changes(string json, string expected)
    {
        Assert.Equal(expected, Format("Settlement", Payment, "Updated", json).Summary);
    }

    [Fact]
    public void Member_and_event_changes()
    {
        Assert.Equal("Pulasthi made Amali an organizer",
            Format("EventMember", Amali, "Updated", """{"Role":{"old":"Participant","new":"Organizer"}}""").Summary);
        Assert.Equal("Pulasthi deactivated Amali",
            Format("EventMember", Amali, "Updated", """{"IsActive":{"old":true,"new":false}}""").Summary);
        Assert.Equal("Pulasthi moved the event from Active to Settling",
            Format("Event", Guid.CreateVersion7(), "Updated", """{"Status":{"old":1,"new":2}}""").Summary);
        Assert.Equal("Pulasthi changed the budget from none to LKR 150,000.00",
            Format("Event", Guid.CreateVersion7(), "Updated", """{"Budget":{"old":null,"new":150000}}""").Summary);
    }

    [Fact]
    public void Budget_receipt_and_share_link_entries()
    {
        Assert.Equal("Pulasthi set the Food & Drinks budget to LKR 40,000.00",
            Format("EventCategoryBudget", Guid.CreateVersion7(), "Created", $$"""{"CategoryId":"{{Food}}","Amount":40000}""").Summary);
        Assert.Equal("Pulasthi attached a receipt to 'Dinner at Ella'",
            Format("ReceiptAttachment", Guid.CreateVersion7(), "Created", $$"""{"ExpenseId":"{{Dinner}}","FileName":"bill.jpg"}""").Summary);
        Assert.Equal("Pulasthi revoked a share link",
            Format("EventShareLink", Guid.CreateVersion7(), "Updated", """{"RevokedAt":{"old":null,"new":"2026-12-13T18:30:00+00:00"}}""").Summary);
    }

    [Fact]
    public void Unknown_actor_and_broken_json_never_throw()
    {
        var item = Format("Expense", Dinner, "Updated", "{not json", user: "u-gone");
        Assert.Equal("Someone updated 'Dinner at Ella'", item.Summary);
        Assert.Equal("System created the event", Format("Event", Guid.CreateVersion7(), "Created", "{}", user: null).Summary);
    }
}
