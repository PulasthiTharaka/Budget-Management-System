using System.Globalization;
using System.Text.Json;

namespace TripFundPro.Application.Features.Activity;

/// <summary>
/// Turns raw audit rows into readable sentences, for example
/// "Pulasthi updated 'Dinner at Ella' from LKR 12,000.00 to LKR 14,500.00". Pure and deterministic, so it is unit-tested
/// without a database.
/// </summary>
public static class ActivityFormatter
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>Columns that are bookkeeping, not something a person changed.</summary>
    private static readonly HashSet<string> HiddenFields =
    [
        "Id", "EventId", "IsDeleted", "DeletedAt", "DeletedBy", "ConfirmedAt", "ConfirmedBy", "TokenHash", "StorageKey",
        "QrStorageKey", "QrContentType", "ExpenseId", "AdvanceId", "SettlementId", "Target", "SizeBytes", "ContentType",
    ];

    private static readonly HashSet<string> MoneyFields = ["TotalAmount", "Amount", "Budget"];

    private static readonly Dictionary<string, string> FieldLabels = new()
    {
        ["TotalAmount"] = "Amount",
        ["OriginalAmount"] = "Amount paid",
        ["CurrencyCode"] = "Currency",
        ["ExchangeRate"] = "Exchange rate",
        ["ExpenseDate"] = "Date",
        ["PayerMemberId"] = "Paid by",
        ["CategoryId"] = "Category",
        ["SplitType"] = "Split",
        ["Split"] = "Split details",
        ["MemberId"] = "Member",
        ["ReceivedByMemberId"] = "Received by",
        ["FromMemberId"] = "From",
        ["ToMemberId"] = "To",
        ["PaymentMethod"] = "Method",
        ["PaymentReference"] = "Reference",
        ["SettledDate"] = "Paid on",
        ["DisputeReason"] = "Dispute reason",
        ["DisplayName"] = "Name",
        ["IsActive"] = "Active",
        ["UserId"] = "Account",
        ["StartDate"] = "Start",
        ["EndDate"] = "End",
        ["RevokedAt"] = "Revoked",
        ["ExpiresAt"] = "Expires",
    };

    public static ActivityItemDto Format(ActivityEntry e, ActivityLookups l)
    {
        var actor = Actor(e.UserId, l);
        var changes = ParseChanges(e);
        var id = Guid.TryParse(e.EntityId, out var g) ? g : Guid.Empty;

        var (type, icon, summary) = e.EntityName switch
        {
            "Expense" => ("Expense", "receipt", Expense(e, actor, id, changes, l)),
            "Advance" => ("Advance", "piggy-bank", Advance(e, actor, id, changes, l)),
            "Settlement" => ("Settlement", "arrow-left-right", Settlement(e, actor, id, changes, l)),
            "EventMember" => ("Member", "person", Member(e, actor, id, changes, l)),
            "Event" => ("Event", "calendar-event", Event(e, actor, changes, l)),
            "ReceiptAttachment" => ("Receipt", "paperclip", Receipt(e, actor, id, changes, l)),
            "EventCategoryBudget" => ("Budget", "bullseye", Budget(e, actor, id, changes, l)),
            "EventShareLink" => ("ShareLink", "link-45deg", ShareLink(e, actor, changes)),
            _ => (e.EntityName, "clock-history", $"{actor} {e.Action.ToLowerInvariant()} a {e.EntityName.ToLowerInvariant()}"),
        };

        var visible = e.Action == "Updated"
            ? changes.Where(c => !HiddenFields.Contains(c.Key))
                .Select(c => new ActivityChangeDto(Label(c.Key), Display(c.Key, c.Value.Old, l), Display(c.Key, c.Value.New, l)))
                .ToList()
            : [];

        return new ActivityItemDto(e.Id, e.Timestamp, actor, e.Action, type, e.EntityId, icon, summary, visible);
    }

    // ── Sentences per entity ──────────────────────────────────────────────────────────────────────────────────────

    private static string Expense(ActivityEntry e, string actor, Guid id, Changes c, ActivityLookups l)
    {
        l.Expenses.TryGetValue(id, out var info);
        var title = Str(c, "Title") ?? info?.Title ?? "an expense";
        var currency = Str(c, "CurrencyCode") ?? info?.CurrencyCode ?? l.Currency;

        switch (e.Action)
        {
            case "Created":
                var total = Dec(c, "TotalAmount") ?? info?.TotalAmount ?? 0;
                var original = Dec(c, "OriginalAmount") ?? info?.OriginalAmount ?? total;
                return $"{actor} added '{title}' ({ExpenseMoney(total, original, currency, l.Currency)})";
            case "Deleted":
                return $"{actor} deleted '{title}'";
            default:
                if (c.TryGetValue("TotalAmount", out var amount))
                    return $"{actor} updated '{title}' from {MoneyOf(amount.Old, l.Currency)} to {MoneyOf(amount.New, l.Currency)}";
                if (c.TryGetValue("Title", out var renamed))
                    return $"{actor} renamed '{AsText(renamed.Old)}' to '{AsText(renamed.New)}'";
                return $"{actor} updated '{title}'";
        }
    }

    private static string Advance(ActivityEntry e, string actor, Guid id, Changes c, ActivityLookups l)
    {
        l.Advances.TryGetValue(id, out var info);
        var member = Name(GuidOf(c, "MemberId") ?? info?.MemberId, l);
        var receiver = Name(GuidOf(c, "ReceivedByMemberId") ?? info?.ReceivedByMemberId, l);
        var amount = Money(Dec(c, "Amount") ?? info?.Amount ?? 0, l.Currency);
        var refund = Str(c, "Type") is { } t ? t is "Refund" or "1" : info?.IsRefund ?? false;

        return e.Action switch
        {
            "Created" when refund => $"{actor} recorded a refund of {amount} from {receiver} to {member}",
            "Created" => $"{actor} recorded {member}'s advance of {amount} to {receiver}",
            "Deleted" => $"{actor} deleted {member}'s {(refund ? "refund" : "advance")} of {amount}",
            _ when c.TryGetValue("Amount", out var a) =>
                $"{actor} changed {member}'s {(refund ? "refund" : "advance")} from {MoneyOf(a.Old, l.Currency)} to {MoneyOf(a.New, l.Currency)}",
            _ => $"{actor} updated {member}'s {(refund ? "refund" : "advance")}",
        };
    }

    private static string Settlement(ActivityEntry e, string actor, Guid id, Changes c, ActivityLookups l)
    {
        l.Settlements.TryGetValue(id, out var info);
        var from = Name(GuidOf(c, "FromMemberId") ?? info?.FromMemberId, l);
        var to = Name(GuidOf(c, "ToMemberId") ?? info?.ToMemberId, l);
        var amount = Money(Dec(c, "Amount") ?? info?.Amount ?? 0, l.Currency);
        var payment = $"the payment of {amount} from {from} to {to}";

        if (e.Action == "Created")
        {
            return Status(Str(c, "Status")) switch
            {
                "Confirmed" => $"{actor} recorded and confirmed a payment of {amount} from {from} to {to}",
                "Paid" => $"{actor} recorded a payment of {amount} from {from} to {to}",
                _ => $"{actor} planned a payment of {amount} from {from} to {to}",
            };
        }
        if (e.Action == "Deleted") return $"{actor} deleted {payment}";

        if (c.TryGetValue("Status", out var status))
        {
            var before = Status(AsText(status.Old));
            return Status(AsText(status.New)) switch
            {
                "Confirmed" when actor == to => $"{actor} confirmed receiving {amount} from {from}",
                "Confirmed" => $"{actor} confirmed {payment}",
                "Paid" when before == "Confirmed" => $"{actor} un-confirmed {payment}",
                "Paid" => $"{actor} marked {payment} as paid",
                "Disputed" => $"{actor} disputed {payment}" + (Str(c, "DisputeReason") is { } why ? $": \"{why}\"" : ""),
                _ => $"{actor} updated {payment}",
            };
        }
        return $"{actor} updated {payment}";
    }

    private static string Member(ActivityEntry e, string actor, Guid id, Changes c, ActivityLookups l)
    {
        var name = Str(c, "DisplayName") ?? Name(id, l);
        if (e.Action == "Created") return $"{actor} added {name} to the event";
        if (e.Action == "Deleted") return $"{actor} removed {name}";

        if (c.TryGetValue("Role", out var role))
            return AsText(role.New) is "Organizer" or "1" ? $"{actor} made {name} an organizer" : $"{actor} made {name} a participant";
        if (c.TryGetValue("IsActive", out var active))
            return AsText(active.New) == "true" ? $"{actor} reactivated {name}" : $"{actor} deactivated {name}";
        if (c.TryGetValue("DisplayName", out var renamed))
            return $"{actor} renamed {AsText(renamed.Old)} to {AsText(renamed.New)}";
        if (c.TryGetValue("UserId", out var link) && link.New is not null)
            return $"{actor} linked {name} to an account";
        return $"{actor} updated {name}'s details";
    }

    private static string Event(ActivityEntry e, string actor, Changes c, ActivityLookups l)
    {
        if (e.Action == "Created") return $"{actor} created the event";
        if (e.Action == "Deleted") return $"{actor} deleted the event";
        if (c.TryGetValue("Status", out var status))
            return $"{actor} moved the event from {EventStatusName(AsText(status.Old))} to {EventStatusName(AsText(status.New))}";
        if (c.TryGetValue("Budget", out var budget))
            return $"{actor} changed the budget from {MoneyOf(budget.Old, l.Currency, "none")} to {MoneyOf(budget.New, l.Currency, "none")}";
        return $"{actor} updated the event details";
    }

    private static string Receipt(ActivityEntry e, string actor, Guid id, Changes c, ActivityLookups l)
    {
        l.Receipts.TryGetValue(id, out var info);
        var expenseId = GuidOf(c, "ExpenseId") ?? info?.ExpenseId;
        var advanceId = GuidOf(c, "AdvanceId") ?? info?.AdvanceId;
        var settlementId = GuidOf(c, "SettlementId") ?? info?.SettlementId;

        var target = expenseId is { } x && l.Expenses.TryGetValue(x, out var exp) ? $"'{exp.Title}'"
            : advanceId is { } a && l.Advances.TryGetValue(a, out var adv) ? $"{Name(adv.MemberId, l)}'s advance"
            : settlementId is { } s && l.Settlements.TryGetValue(s, out var st) ? $"the payment from {Name(st.FromMemberId, l)} to {Name(st.ToMemberId, l)}"
            : "an entry";

        return e.Action == "Deleted" ? $"{actor} removed a receipt from {target}" : $"{actor} attached a receipt to {target}";
    }

    private static string Budget(ActivityEntry e, string actor, Guid id, Changes c, ActivityLookups l)
    {
        var categoryId = GuidOf(c, "CategoryId") ?? (l.BudgetCategories.TryGetValue(id, out var cat) ? cat : null);
        var category = categoryId is { } ci && l.CategoryNames.TryGetValue(ci, out var n) ? n : "category";

        if (e.Action == "Deleted") return $"{actor} removed the {category} budget";
        if (e.Action == "Updated" && c.TryGetValue("Amount", out var a))
            return $"{actor} changed the {category} budget from {MoneyOf(a.Old, l.Currency)} to {MoneyOf(a.New, l.Currency)}";
        return $"{actor} set the {category} budget to {Money(Dec(c, "Amount") ?? 0, l.Currency)}";
    }

    private static string ShareLink(ActivityEntry e, string actor, Changes c)
    {
        var label = Str(c, "Label") is { } lbl ? $" ('{lbl}')" : "";
        if (e.Action == "Created") return $"{actor} created a read-only share link{label}";
        if (e.Action == "Deleted") return $"{actor} deleted a share link";
        return c.ContainsKey("RevokedAt") ? $"{actor} revoked a share link" : $"{actor} updated a share link";
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Change(JsonElement? Old, JsonElement? New);

    private sealed class Changes(Dictionary<string, Change> inner) : Dictionary<string, Change>(inner);

    private static Changes ParseChanges(ActivityEntry e)
    {
        var result = new Dictionary<string, Change>();
        if (string.IsNullOrWhiteSpace(e.ChangesJson)) return new Changes(result);

        try
        {
            using var doc = JsonDocument.Parse(e.ChangesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return new Changes(result);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var v = p.Value.Clone();
                result[p.Name] = e.Action == "Updated" && v.ValueKind == JsonValueKind.Object &&
                                 v.TryGetProperty("old", out var o) && v.TryGetProperty("new", out var n)
                    ? new Change(o, n)
                    : new Change(null, v);
            }
        }
        catch (JsonException)
        {
            // A malformed row should never break the feed; it is shown with the generic sentence.
        }
        return new Changes(result);
    }

    private static string Actor(string? userId, ActivityLookups l) => userId is null
        ? "System"
        : l.ActorNames.TryGetValue(userId, out var name) ? name : "Someone";

    private static string Name(Guid? memberId, ActivityLookups l) =>
        memberId is { } id && l.MemberNames.TryGetValue(id, out var n) ? n : "a member";

    private static string Label(string field) => FieldLabels.TryGetValue(field, out var label) ? label : SplitWords(field);

    private static string SplitWords(string s) =>
        string.Concat(s.Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + char.ToLowerInvariant(ch) : ch.ToString()));

    private static string? Display(string field, JsonElement? value, ActivityLookups l)
    {
        if (value is not { } v || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (field == "Split") return "changed";
        if (MoneyFields.Contains(field) && v.ValueKind == JsonValueKind.Number) return Money(v.GetDecimal(), l.Currency);
        if (field == "OriginalAmount" && v.ValueKind == JsonValueKind.Number) return v.GetDecimal().ToString("N2", Culture);
        if (field == "CategoryId" && Guid.TryParse(v.GetString(), out var cat))
            return l.CategoryNames.TryGetValue(cat, out var cn) ? cn : "another category";
        if (field.EndsWith("MemberId", StringComparison.Ordinal) && Guid.TryParse(v.GetString(), out var mem)) return Name(mem, l);
        if (field == "UserId") return "linked";

        var text = AsText(v);
        if (text is null) return null;
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", Culture, DateTimeStyles.None, out var d)) return d.ToString("d MMM yyyy", Culture);
        if (DateTimeOffset.TryParse(text, Culture, DateTimeStyles.None, out var dt) && text.Contains('T'))
            return dt.ToString("d MMM yyyy HH:mm", Culture);
        return text switch { "true" => "Yes", "false" => "No", _ => text };
    }

    private static string? AsText(JsonElement? value) => value switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } v => v.GetString(),
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        { } v => v.GetRawText(),
    };

    private static string? Str(Changes c, string key) => c.TryGetValue(key, out var ch) ? AsText(ch.New) : null;

    private static decimal? Dec(Changes c, string key) =>
        c.TryGetValue(key, out var ch) && ch.New is { ValueKind: JsonValueKind.Number } n ? n.GetDecimal() : null;

    private static Guid? GuidOf(Changes c, string key) =>
        c.TryGetValue(key, out var ch) && ch.New is { ValueKind: JsonValueKind.String } s && Guid.TryParse(s.GetString(), out var g) ? g : null;

    /// <summary>Older audit rows stored enums as numbers.</summary>
    private static string? Status(string? value) => value switch
    {
        "0" => "Pending",
        "1" => "Paid",
        "2" => "Confirmed",
        "3" => "Disputed",
        _ => value,
    };

    private static string? EventStatusName(string? value) => value switch
    {
        "0" => "Planning",
        "1" => "Active",
        "2" => "Settling",
        "3" => "Closed",
        "4" => "Cancelled",
        _ => value,
    };

    public static string Money(decimal amount, string currency) => $"{currency} {amount.ToString("N2", Culture)}";

    private static string MoneyOf(JsonElement? value, string currency, string whenEmpty = "nothing") =>
        value is { ValueKind: JsonValueKind.Number } n ? Money(n.GetDecimal(), currency) : whenEmpty;

    private static string ExpenseMoney(decimal total, decimal original, string currency, string baseCurrency) =>
        string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase)
            ? Money(total, baseCurrency)
            : $"{Money(original, currency)} ≈ {Money(total, baseCurrency)}";
}
