using TripFundPro.Domain.Enums;

namespace TripFundPro.WebUI.Components.UI;

/// <summary>Semantic colour of a pill, KPI or bar. Maps to the --tf-* tokens.</summary>
public enum Tone { Neutral, Brand, Positive, Warning, Negative, Info }

public static class Tones
{
    public static string Css(Tone tone) => tone switch
    {
        Tone.Brand => "brand",
        Tone.Positive => "positive",
        Tone.Warning => "warning",
        Tone.Negative => "negative",
        Tone.Info => "info",
        _ => "neutral",
    };

    public static Tone For(BudgetHealth? health) => health switch
    {
        BudgetHealth.Healthy => Tone.Positive,
        BudgetHealth.Warning => Tone.Warning,
        BudgetHealth.Critical => Tone.Negative,
        _ => Tone.Neutral,
    };

    public static Tone For(SettlementStatus status) => status switch
    {
        SettlementStatus.Confirmed => Tone.Positive,
        SettlementStatus.Paid => Tone.Warning,
        SettlementStatus.Disputed => Tone.Negative,
        _ => Tone.Neutral,
    };

    public static Tone For(EventStatus status) => status switch
    {
        EventStatus.Active => Tone.Positive,
        EventStatus.Planning => Tone.Info,
        EventStatus.Settling => Tone.Warning,
        EventStatus.Cancelled => Tone.Negative,
        _ => Tone.Neutral,
    };

    /// <summary>Positive = receives money, negative = owes.</summary>
    public static Tone ForNet(decimal net) => net > 0 ? Tone.Positive : net < 0 ? Tone.Negative : Tone.Neutral;

    public static string Label(BudgetHealth? health) => health switch
    {
        BudgetHealth.Healthy => "Healthy",
        BudgetHealth.Warning => "Watch",
        BudgetHealth.Critical => "Over / at risk",
        _ => "No cap",
    };

    public static string Label(SettlementStatus status) => status switch
    {
        SettlementStatus.Confirmed => "Confirmed",
        SettlementStatus.Paid => "Awaiting confirmation",
        SettlementStatus.Disputed => "Disputed",
        _ => "Planned",
    };

    /// <summary>Default categorical chart colours (theme-aware CSS variables).</summary>
    public static string ChartColor(int index) => $"var(--tf-chart-{index % 6 + 1})";
}
