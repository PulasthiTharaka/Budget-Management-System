using TripFundPro.Domain.Entities;

namespace TripFundPro.Infrastructure.Persistence.Configurations;

/// <summary>Default categories. Fixed ids so mobile clients and migrations agree on them.</summary>
internal static class CategorySeed
{
    private static readonly DateTimeOffset Seeded = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ExpenseCategory C(string id, string name, string icon, string color, int order, string description) => new()
    {
        Id = Guid.Parse(id),
        Name = name,
        Icon = icon,
        Color = color,
        SortOrder = order,
        Description = description,
        CreatedAt = Seeded,
        CreatedBy = "seed",
    };

    public static readonly ExpenseCategory[] All =
    [
        C("0190a000-0000-7000-8000-000000000001", "Transport", "bus-front", "#2a78d6", 1, "Vehicle hire, bus, train, taxi"),
        C("0190a000-0000-7000-8000-000000000002", "Fuel", "fuel-pump", "#eb6834", 2, "Petrol, diesel, charging"),
        C("0190a000-0000-7000-8000-000000000003", "Food & Drinks", "cup-hot", "#e6a817", 3, "Meals, snacks, beverages"),
        C("0190a000-0000-7000-8000-000000000004", "Lodging", "house-door", "#5a3fc0", 4, "Hotels, villas, camping"),
        C("0190a000-0000-7000-8000-000000000005", "Tickets & Entry", "ticket-perforated", "#d23c7e", 5, "Entrance fees, passes, events"),
        C("0190a000-0000-7000-8000-000000000006", "Activities", "bicycle", "#1d9a8a", 6, "Tours, water sports, guides"),
        C("0190a000-0000-7000-8000-000000000007", "Gifts", "gift", "#c0392b", 7, "Farewell gifts, souvenirs"),
        C("0190a000-0000-7000-8000-000000000008", "Supplies", "bag", "#7f8c8d", 8, "Groceries, decorations, equipment"),
        C("0190a000-0000-7000-8000-000000000009", "Other", "three-dots", "#6c757d", 99, "Anything else"),
    ];
}
