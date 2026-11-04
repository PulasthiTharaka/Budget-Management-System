using TripFundPro.Domain.Common;

namespace TripFundPro.Domain.Entities;

/// <summary>Global expense category (Fuel, Food, Lodging…). Seeded, but admins can add more.</summary>
public class ExpenseCategory : BaseEntity
{
    public required string Name { get; set; }

    /// <summary>Bootstrap Icons name, e.g. "fuel-pump". Mobile clients map it to their own icon set.</summary>
    public string Icon { get; set; } = "tag";
    public string? Description { get; set; }

    /// <summary>Hex colour used by charts, e.g. "#2a78d6".</summary>
    public string Color { get; set; } = "#6c757d";
    public int SortOrder { get; set; }
}
