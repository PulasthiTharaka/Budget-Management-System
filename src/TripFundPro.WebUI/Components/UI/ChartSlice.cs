namespace TripFundPro.WebUI.Components.UI;

/// <summary>One segment of a donut chart. Color is any CSS colour; null picks a theme chart colour.</summary>
public sealed record ChartSlice(string Label, decimal Value, string? Color = null);
