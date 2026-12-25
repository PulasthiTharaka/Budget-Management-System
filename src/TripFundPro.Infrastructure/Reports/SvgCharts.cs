using System.Globalization;
using System.Text;
using TripFundPro.Application.Features.Budgets;

namespace TripFundPro.Infrastructure.Reports;

/// <summary>
/// Small, dependency-free SVG charts for the PDF reports. Shapes only: labels and legends are laid out by the
/// renderer, because SVG text support in PDF engines is limited.
/// </summary>
internal static class SvgCharts
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v) => v.ToString("0.##", Inv);

    /// <summary>Ring chart of positive values. An empty or all-zero series draws a grey ring.</summary>
    public static string Donut(IReadOnlyList<(decimal Value, string Color)> slices, int size = 160, double thickness = 0.34)
    {
        double r = size / 2.0, ri = r * (1 - thickness), c = r, mid = (r + ri) / 2, width = r - ri;
        double total = (double)slices.Sum(s => Math.Max(0m, s.Value));
        var sb = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {size}\" width=\"{size}\" height=\"{size}\">");

        if (total <= 0)
            return sb.Append($"<circle cx=\"{F(c)}\" cy=\"{F(c)}\" r=\"{F(mid)}\" fill=\"none\" stroke=\"#e4e7ec\" stroke-width=\"{F(width)}\"/></svg>").ToString();

        double angle = -90;
        foreach (var (value, color) in slices.Where(s => s.Value > 0))
        {
            double sweep = (double)value / total * 360;
            if (sweep >= 359.99)
            {
                sb.Append($"<circle cx=\"{F(c)}\" cy=\"{F(c)}\" r=\"{F(mid)}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"{F(width)}\"/>");
                break;
            }

            double a0 = angle * Math.PI / 180, a1 = (angle + sweep) * Math.PI / 180;
            int large = sweep > 180 ? 1 : 0;
            (double X, double Y) P(double rad, double a) => (c + rad * Math.Cos(a), c + rad * Math.Sin(a));
            var (ox0, oy0) = P(r, a0); var (ox1, oy1) = P(r, a1);
            var (ix1, iy1) = P(ri, a1); var (ix0, iy0) = P(ri, a0);
            sb.Append($"<path d=\"M{F(ox0)},{F(oy0)} A{F(r)},{F(r)} 0 {large} 1 {F(ox1)},{F(oy1)} L{F(ix1)},{F(iy1)} " +
                      $"A{F(ri)},{F(ri)} 0 {large} 0 {F(ix0)},{F(iy0)} Z\" fill=\"{color}\" stroke=\"#ffffff\" stroke-width=\"1.5\"/>");
            angle += sweep;
        }
        return sb.Append("</svg>").ToString();
    }

    /// <summary>
    /// Running total as a filled line, daily spend as light bars (on their own scale, up to 40 % of the height) and the
    /// budget as a dashed line. Returns the value at the top of the chart, for the axis label.
    /// </summary>
    public static (string Svg, decimal Top) Trend(IReadOnlyList<DailySpendDto> days, decimal? budget, string lineColor,
        string barColor, int width = 360, int height = 110)
    {
        var sb = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width} {height}\" width=\"{width}\" height=\"{height}\">");
        const double pad = 4;
        double plotH = height - pad * 2;

        decimal top = Math.Max(days.Count > 0 ? days.Max(d => d.Cumulative) : 0, budget ?? 0);
        top = NiceCeiling(top);
        for (int i = 0; i <= 4; i++)
        {
            double y = pad + plotH * i / 4;
            sb.Append($"<line x1=\"0\" y1=\"{F(y)}\" x2=\"{width}\" y2=\"{F(y)}\" stroke=\"#eaecf0\" stroke-width=\"1\"/>");
        }

        if (days.Count == 0 || top == 0) return (sb.Append("</svg>").ToString(), top);

        double step = (double)width / days.Count;
        double Y(decimal v) => pad + plotH - (double)(v / top) * plotH;

        decimal maxDaily = days.Max(d => d.Amount);
        if (maxDaily > 0)
        {
            foreach (var (d, i) in days.Select((d, i) => (d, i)))
            {
                if (d.Amount <= 0) continue;
                double h = (double)(d.Amount / maxDaily) * plotH * 0.4;
                double bw = Math.Max(1, step * 0.7);
                sb.Append($"<rect x=\"{F(i * step + (step - bw) / 2)}\" y=\"{F(pad + plotH - h)}\" width=\"{F(bw)}\" height=\"{F(h)}\" fill=\"{barColor}\"/>");
            }
        }

        var points = days.Select((d, i) => $"{F(i * step + step / 2)},{F(Y(d.Cumulative))}").ToList();
        if (points.Count == 1) points.Insert(0, $"0,{F(Y(days[0].Cumulative))}");
        string first = points[0].Split(',')[0], last = points[^1].Split(',')[0];
        sb.Append($"<path d=\"M{first},{F(pad + plotH)} L{string.Join(" L", points)} L{last},{F(pad + plotH)} Z\" fill=\"{lineColor}\" fill-opacity=\"0.12\"/>");
        sb.Append($"<polyline points=\"{string.Join(' ', points)}\" fill=\"none\" stroke=\"{lineColor}\" stroke-width=\"2\" stroke-linejoin=\"round\"/>");

        if (budget is { } b && b > 0)
        {
            double y = Y(b);
            sb.Append($"<line x1=\"0\" y1=\"{F(y)}\" x2=\"{width}\" y2=\"{F(y)}\" stroke=\"#b42318\" stroke-width=\"1.2\" stroke-dasharray=\"5,4\"/>");
        }

        return (sb.Append("</svg>").ToString(), top);
    }

    /// <summary>Rounds up to 1, 2, 2.5 or 5 × a power of ten, so the axis label is a round number.</summary>
    internal static decimal NiceCeiling(decimal v)
    {
        if (v <= 0) return 0;
        var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)v)));
        foreach (var m in new[] { 1m, 2m, 2.5m, 5m, 10m })
            if (m * magnitude >= v) return m * magnitude;
        return 10 * magnitude;
    }
}
