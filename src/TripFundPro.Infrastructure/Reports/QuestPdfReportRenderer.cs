using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Infrastructure.Reports;

/// <summary>
/// QuestPDF implementation of the event summary and member statement reports.
/// Pure function of the report model: no I/O, thread-safe, registered as a singleton.
/// </summary>
internal sealed class QuestPdfReportRenderer : IPdfReportRenderer
{
    private const string Brand = "#1f4e8c";
    private const string Positive = "#1d7a46";
    private const string Negative = "#b42318";
    private const string Muted = "#667085";
    private const string Border = "#e4e7ec";
    private const string Zebra = "#f8f9fb";
    private const string White = "#ffffff";

    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    // ════════════════════════════════════════════════════════════════════════════════════════════
    //  EVENT SUMMARY
    // ════════════════════════════════════════════════════════════════════════════════════════════

    public byte[] RenderEventSummary(EventReportModel m) =>
        Document.Create(doc => doc.Page(page =>
        {
            ConfigurePage(page);
            page.Header().Element(c => Header(c, m.Header, "Event Financial Summary"));
            page.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(14);
                var cur = m.Header.Currency;

                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    Kpi(row.RelativeItem(), "Budget", m.Header.Budget is { } b ? Money(b, cur) : "—");
                    Kpi(row.RelativeItem(), "Total spent", Money(m.TotalSpent, cur), Brand);
                    Kpi(row.RelativeItem(), "Advances collected", Money(m.TotalCollected, cur));
                    Kpi(row.RelativeItem(), "Members", m.MemberCount.ToString(Num));
                    if (m.Header.Budget is { } budget)
                    {
                        var remaining = budget - m.TotalSpent;
                        Kpi(row.RelativeItem(), remaining >= 0 ? "Under budget" : "Over budget",
                            Money(Math.Abs(remaining), cur), remaining >= 0 ? Positive : Negative);
                    }
                });

                col.Item().Element(c => Section(c, "Spending by category"));
                col.Item().Element(c => CategoryChart(c, m));

                col.Item().Element(c => Section(c, "Member balances"));
                col.Item().Element(c => BalanceTable(c, m.Balances, cur));

                col.Item().Element(c => Section(c, "Suggested settlements (fewest transfers)"));
                col.Item().Element(c => TransferList(c, m.SuggestedTransfers, cur));

                col.Item().PageBreak();
                col.Item().Element(c => Section(c, $"Expense ledger ({m.Expenses.Count})"));
                col.Item().Element(c => ExpenseTable(c, m.Expenses, cur, showParticipants: true));

                if (m.Advances.Count > 0)
                {
                    col.Item().Element(c => Section(c, $"Advances ({m.Advances.Count})"));
                    col.Item().Element(c => AdvanceTable(c, m.Advances, cur));
                }

                if (m.Settlements.Count > 0)
                {
                    col.Item().Element(c => Section(c, $"Recorded settlements ({m.Settlements.Count})"));
                    col.Item().Element(c => SettlementTable(c, m.Settlements, cur));
                }
            });
            page.Footer().Element(Footer);
        })).GeneratePdf();

    private static void CategoryChart(IContainer container, EventReportModel m)
    {
        if (m.Categories.Count == 0)
        {
            container.Text("No expenses recorded yet.").FontColor(Muted);
            return;
        }

        var max = m.Categories.Max(c => c.Amount);
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(2.2f);
                c.RelativeColumn(4);
                c.RelativeColumn(1.6f);
                c.ConstantColumn(45);
                c.ConstantColumn(40);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Category");
                HeadCell(h.Cell(), "");
                HeadCell(h.Cell(), "Amount", right: true);
                HeadCell(h.Cell(), "Share", right: true);
                HeadCell(h.Cell(), "Items", right: true);
            });

            foreach (var cat in m.Categories)
            {
                t.Cell().PaddingVertical(4).Row(r =>
                {
                    r.ConstantItem(8).AlignMiddle().Height(8).Width(8).Background(cat.Color);
                    r.RelativeItem().PaddingLeft(5).Text(cat.Name);
                });
                // Horizontal bar proportional to the largest category.
                t.Cell().PaddingVertical(5).PaddingRight(8).Row(r =>
                {
                    float filled = max == 0 ? 0 : (float)(cat.Amount / max);
                    if (filled > 0) r.RelativeItem(Math.Max(filled, 0.01f)).Height(9).Background(cat.Color);
                    if (filled < 1) r.RelativeItem(1 - filled).Height(9).Background(Zebra);
                });
                t.Cell().PaddingVertical(4).AlignRight().Text(Money(cat.Amount, m.Header.Currency));
                t.Cell().PaddingVertical(4).AlignRight().Text($"{cat.Percentage.ToString("0.#", Num)}%").FontColor(Muted);
                t.Cell().PaddingVertical(4).AlignRight().Text(cat.Count.ToString(Num)).FontColor(Muted);
            }
        });
    }

    private static void BalanceTable(IContainer container, IReadOnlyList<BalanceDto> balances, string cur) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(2.4f);
                for (int i = 0; i < 5; i++) c.RelativeColumn(1.5f);
                c.RelativeColumn(1.8f);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Member");
                HeadCell(h.Cell(), "Advances", right: true);
                HeadCell(h.Cell(), "Paid out", right: true);
                HeadCell(h.Cell(), "Share", right: true);
                HeadCell(h.Cell(), "Fund held", right: true);
                HeadCell(h.Cell(), "Settled", right: true);
                HeadCell(h.Cell(), "Net", right: true);
            });

            int i = 0;
            foreach (var b in balances)
            {
                var bg = i++ % 2 == 1 ? Zebra : White;
                Cell(t, bg, b.IsActive ? b.DisplayName : $"{b.DisplayName} (inactive)");
                Cell(t, bg, Amount(b.AdvancesPaid), right: true);
                Cell(t, bg, Amount(b.ExpensesPaid), right: true);
                Cell(t, bg, Amount(b.ExpenseShare), right: true);
                Cell(t, bg, Amount(b.FundsHeld), right: true);
                Cell(t, bg, Amount(b.SettlementsPaid - b.SettlementsReceived), right: true);
                t.Cell().Background(bg).PaddingVertical(4).PaddingHorizontal(4).AlignRight()
                    .Text(NetLabel(b.Net)).Bold().FontColor(NetColor(b.Net));
            }
        });

    private static void TransferList(IContainer container, IReadOnlyList<TransferDto> transfers, string cur)
    {
        if (transfers.Count == 0)
        {
            container.Background("#ecfdf3").Padding(8).Text("Everyone is settled up. 🎉").FontColor(Positive);
            return;
        }

        container.Column(col =>
        {
            col.Spacing(4);
            foreach (var t in transfers)
            {
                col.Item().Border(1).BorderColor(Border).Padding(6).Row(r =>
                {
                    r.RelativeItem().Text(text =>
                    {
                        text.Span(t.FromName).Bold();
                        text.Span("  pays  ").FontColor(Muted);
                        text.Span(t.ToName).Bold();
                    });
                    r.AutoItem().Text(Money(t.Amount, cur)).Bold().FontColor(Brand);
                });
            }
        });
    }

    // ════════════════════════════════════════════════════════════════════════════════════════════
    //  MEMBER STATEMENT
    // ════════════════════════════════════════════════════════════════════════════════════════════

    public byte[] RenderMemberStatement(MemberStatementModel m) =>
        Document.Create(doc => doc.Page(page =>
        {
            ConfigurePage(page);
            page.Header().Element(c => Header(c, m.Header, $"Statement for {m.Member.DisplayName}"));
            page.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(14);
                var cur = m.Header.Currency;
                var b = m.Balance;

                // Verdict banner
                col.Item().Background(b.Net > 0 ? "#ecfdf3" : b.Net < 0 ? "#fef3f2" : "#f2f4f7").Padding(12).Row(r =>
                {
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().Text(b.Net > 0 ? "You will receive" : b.Net < 0 ? "You need to pay" : "You are all settled")
                            .FontSize(11).FontColor(Muted);
                        c.Item().Text(b.Net == 0 ? "Nothing outstanding" : Money(Math.Abs(b.Net), cur))
                            .FontSize(22).Bold().FontColor(NetColor(b.Net));
                    });
                    r.AutoItem().AlignMiddle().Column(c =>
                    {
                        c.Item().AlignRight().Text($"Contact: {m.Member.Phone ?? m.Member.Email ?? "—"}").FontColor(Muted);
                        c.Item().AlignRight().Text($"Role: {m.Member.Role}").FontColor(Muted);
                    });
                });

                // How the number was calculated
                col.Item().Element(c => Section(c, "How your balance is calculated"));
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.ConstantColumn(130); });
                    void Line(string label, decimal value, bool credit, bool show = true)
                    {
                        if (!show) return;
                        t.Cell().BorderBottom(1).BorderColor(Border).PaddingVertical(4).Text(label);
                        t.Cell().BorderBottom(1).BorderColor(Border).PaddingVertical(4).AlignRight()
                            .Text($"{(credit ? "+" : "−")} {Money(value, cur)}").FontColor(credit ? Positive : Negative);
                    }
                    Line("Advances you paid into the fund", b.AdvancesPaid, credit: true);
                    Line("Expenses you paid for the group", b.ExpensesPaid, credit: true);
                    Line("Settlement payments you made", b.SettlementsPaid, credit: true, show: b.SettlementsPaid != 0);
                    Line("Your share of expenses", b.ExpenseShare, credit: false);
                    Line("Group fund held by you (as collector)", b.FundsHeld, credit: false, show: b.FundsHeld != 0);
                    Line("Settlement payments you received", b.SettlementsReceived, credit: false, show: b.SettlementsReceived != 0);
                    t.Cell().PaddingTop(6).Text("Net balance").Bold();
                    t.Cell().PaddingTop(6).AlignRight().Text(NetLabel(b.Net, cur)).Bold().FontColor(NetColor(b.Net));
                });

                if (m.PendingTransfers.Count > 0)
                {
                    col.Item().Element(c => Section(c, "What to do next"));
                    col.Item().Element(c => TransferList(c, m.PendingTransfers, cur));
                }

                col.Item().Element(c => Section(c, $"Your share of expenses ({m.Shares.Count})"));
                if (m.Shares.Count == 0) col.Item().Text("You were not part of any expense.").FontColor(Muted);
                else col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(66);
                        c.RelativeColumn(3);
                        c.RelativeColumn(1.6f);
                        c.RelativeColumn(1.6f);
                        c.RelativeColumn(1.6f);
                        c.RelativeColumn(1.6f);
                    });
                    t.Header(h =>
                    {
                        HeadCell(h.Cell(), "Date");
                        HeadCell(h.Cell(), "Expense");
                        HeadCell(h.Cell(), "Paid by");
                        HeadCell(h.Cell(), "Total", right: true);
                        HeadCell(h.Cell(), "Split");
                        HeadCell(h.Cell(), "Your share", right: true);
                    });
                    int i = 0;
                    foreach (var s in m.Shares)
                    {
                        var bg = i++ % 2 == 1 ? Zebra : White;
                        Cell(t, bg, Date(s.Date));
                        Cell(t, bg, $"{s.Title}  ·  {s.Category}");
                        Cell(t, bg, s.PaidBy);
                        Cell(t, bg, Amount(s.ExpenseTotal), right: true);
                        Cell(t, bg, s.SplitDetail);
                        Cell(t, bg, Amount(s.Share), right: true, bold: true);
                    }
                    t.Cell().ColumnSpan(5).PaddingTop(4).AlignRight().Text("Total share").Bold();
                    t.Cell().PaddingTop(4).AlignRight().Text(Money(m.Shares.Sum(s => s.Share), cur)).Bold();
                });

                if (m.ExpensesPaid.Count > 0)
                {
                    col.Item().Element(c => Section(c, $"Expenses you paid ({m.ExpensesPaid.Count})"));
                    col.Item().Element(c => ExpenseTable(c, m.ExpensesPaid, cur, showParticipants: false));
                }
                if (m.AdvancesPaid.Count > 0)
                {
                    col.Item().Element(c => Section(c, "Advances you paid"));
                    col.Item().Element(c => AdvanceTable(c, m.AdvancesPaid, cur));
                }
                if (m.FundsHeld.Count > 0)
                {
                    col.Item().Element(c => Section(c, "Advances you collected from others"));
                    col.Item().Element(c => AdvanceTable(c, m.FundsHeld, cur));
                }
                if (m.SettlementsPaid.Count + m.SettlementsReceived.Count > 0)
                {
                    col.Item().Element(c => Section(c, "Settlement payments"));
                    col.Item().Element(c => SettlementTable(c, [.. m.SettlementsPaid, .. m.SettlementsReceived], cur));
                }
            });
            page.Footer().Element(Footer);
        })).GeneratePdf();

    // ════════════════════════════════════════════════════════════════════════════════════════════
    //  Shared building blocks
    // ════════════════════════════════════════════════════════════════════════════════════════════

    private static void ConfigurePage(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontSize(9).FontColor("#101828"));
    }

    private static void Header(IContainer container, ReportHeader h, string subtitle) =>
        container.BorderBottom(2).BorderColor(Brand).PaddingBottom(8).Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                c.Item().Text("TripFund Pro").FontSize(9).Bold().FontColor(Brand).LetterSpacing(0.05f);
                c.Item().Text(h.EventTitle).FontSize(18).Bold();
                c.Item().Text(subtitle).FontSize(11).FontColor(Muted);
            });
            row.AutoItem().AlignBottom().Column(c =>
            {
                var dates = h.EndDate is { } end && end != h.StartDate ? $"{Date(h.StartDate)} – {Date(end)}" : Date(h.StartDate);
                c.Item().AlignRight().Text(dates);
                c.Item().AlignRight().Text($"Status: {h.Status}").FontColor(Muted);
                c.Item().AlignRight().Text($"Generated {h.GeneratedAt:dd MMM yyyy HH:mm} by {h.GeneratedBy}").FontSize(7).FontColor(Muted);
            });
        });

    private static void Footer(IContainer container) =>
        container.BorderTop(1).BorderColor(Border).PaddingTop(4).Row(r =>
        {
            r.RelativeItem().Text("Positive net = receives money · Negative net = owes money").FontSize(7).FontColor(Muted);
            r.AutoItem().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });

    private static void Section(IContainer container, string title) =>
        container.PaddingTop(4).BorderBottom(1).BorderColor(Border).PaddingBottom(3)
            .Text(title).FontSize(12).Bold().FontColor(Brand);

    private static void Kpi(IContainer container, string label, string value, string? color = null) =>
        container.Border(1).BorderColor(Border).Background(Zebra).Padding(8).Column(c =>
        {
            c.Item().Text(label).FontSize(8).FontColor(Muted);
            c.Item().Text(value).FontSize(12).Bold().FontColor(color ?? "#101828");
        });

    private static void ExpenseTable(IContainer container, IReadOnlyList<ReportExpenseLine> rows, string cur, bool showParticipants) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(66);
                c.RelativeColumn(3);
                c.RelativeColumn(1.7f);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(showParticipants ? 2.4f : 1.2f);
                c.RelativeColumn(1.6f);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Date");
                HeadCell(h.Cell(), "Description");
                HeadCell(h.Cell(), "Category");
                HeadCell(h.Cell(), "Paid by");
                HeadCell(h.Cell(), showParticipants ? "Split between" : "Split");
                HeadCell(h.Cell(), "Amount", right: true);
            });
            int i = 0;
            foreach (var e in rows)
            {
                var bg = i++ % 2 == 1 ? Zebra : White;
                Cell(t, bg, Date(e.Date));
                Cell(t, bg, e.Title);
                Cell(t, bg, e.Category);
                Cell(t, bg, e.PaidBy);
                Cell(t, bg, showParticipants ? $"{e.SplitType} · {e.Participants}" : $"{e.SplitType} ({e.ParticipantCount})", muted: true);
                Cell(t, bg, Amount(e.Amount), right: true);
            }
            t.Cell().ColumnSpan(5).PaddingTop(4).AlignRight().Text("Total").Bold();
            t.Cell().PaddingTop(4).AlignRight().Text(Money(rows.Sum(r => r.Amount), cur)).Bold();
        });

    private static void AdvanceTable(IContainer container, IReadOnlyList<ReportAdvanceLine> rows, string cur) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(66);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.RelativeColumn(1.4f);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(1.6f);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Date");
                HeadCell(h.Cell(), "Paid by");
                HeadCell(h.Cell(), "Received by");
                HeadCell(h.Cell(), "Method");
                HeadCell(h.Cell(), "Reference");
                HeadCell(h.Cell(), "Amount", right: true);
            });
            int i = 0;
            foreach (var a in rows)
            {
                var bg = i++ % 2 == 1 ? Zebra : White;
                Cell(t, bg, Date(a.Date));
                Cell(t, bg, a.Member);
                Cell(t, bg, a.ReceivedBy);
                Cell(t, bg, a.Method.ToString(), muted: true);
                Cell(t, bg, a.Reference ?? "", muted: true);
                Cell(t, bg, a.Type == AdvanceType.Refund ? $"({Amount(a.Amount)}) refund" : Amount(a.Amount), right: true);
            }
            var net = rows.Sum(r => r.Type == AdvanceType.Refund ? -r.Amount : r.Amount);
            t.Cell().ColumnSpan(5).PaddingTop(4).AlignRight().Text("Net collected").Bold();
            t.Cell().PaddingTop(4).AlignRight().Text(Money(net, cur)).Bold();
        });

    private static void SettlementTable(IContainer container, IReadOnlyList<ReportSettlementLine> rows, string cur) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(66);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(1.2f);
                c.RelativeColumn(1.6f);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Date");
                HeadCell(h.Cell(), "From");
                HeadCell(h.Cell(), "To");
                HeadCell(h.Cell(), "Reference");
                HeadCell(h.Cell(), "Status");
                HeadCell(h.Cell(), "Amount", right: true);
            });
            int i = 0;
            foreach (var s in rows)
            {
                var bg = i++ % 2 == 1 ? Zebra : White;
                Cell(t, bg, s.Date is { } d ? Date(d) : "—");
                Cell(t, bg, s.From);
                Cell(t, bg, s.To);
                Cell(t, bg, s.Reference ?? "", muted: true);
                Cell(t, bg, s.IsSettled ? "Paid" : "Pending", muted: !s.IsSettled);
                Cell(t, bg, Amount(s.Amount), right: true);
            }
        });

    private static void HeadCell(IContainer cell, string text, bool right = false)
    {
        var c = cell.Background(Brand).PaddingVertical(5).PaddingHorizontal(4);
        (right ? c.AlignRight() : c).Text(text).FontSize(8).Bold().FontColor(Colors.White);
    }

    private static void Cell(TableDescriptor t, string bg, string text, bool right = false, bool muted = false, bool bold = false)
    {
        var c = t.Cell().Background(bg).PaddingVertical(4).PaddingHorizontal(4);
        var span = (right ? c.AlignRight() : c).Text(text);
        if (muted) span.FontColor(Muted);
        if (bold) span.Bold();
    }

    private static string Amount(decimal v) => v.ToString("#,##0.00;(#,##0.00);-", Num);
    private static string Money(decimal v, string cur) => $"{cur} {v.ToString("#,##0.00", Num)}";
    private static string Date(DateOnly d) => d.ToString("dd MMM yyyy", Num);
    private static string NetColor(decimal net) => net > 0 ? Positive : net < 0 ? Negative : Muted;

    private static string NetLabel(decimal net, string? cur = null)
    {
        var text = cur is null ? Math.Abs(net).ToString("#,##0.00", Num) : Money(Math.Abs(net), cur);
        return net > 0 ? $"+{text} gets" : net < 0 ? $"−{text} owes" : "settled";
    }
}
