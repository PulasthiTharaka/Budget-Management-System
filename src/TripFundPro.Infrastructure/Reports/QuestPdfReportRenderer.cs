using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Infrastructure.Reports;

/// <summary>
/// QuestPDF implementation of the executive event summary and the member statement.
/// Pure function of the report model: no I/O, thread-safe, registered as a singleton.
/// </summary>
internal sealed class QuestPdfReportRenderer : IPdfReportRenderer
{
    private const string Brand = "#1f4e8c";
    private const string BrandSoft = "#9db7dc";
    private const string Ink = "#101828";
    private const string Positive = "#1d7a46";
    private const string Warning = "#b54708";
    private const string Negative = "#b42318";
    private const string Muted = "#667085";
    private const string Border = "#e4e7ec";
    private const string Zebra = "#f8f9fb";
    private const string White = "#ffffff";
    private const string Consumed = "#e6a817";

    private const int LegendSlices = 6;
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    // ════════════════════════════════════════════════════════════════════════════════════════════
    //  EVENT SUMMARY (executive report)
    // ════════════════════════════════════════════════════════════════════════════════════════════

    public byte[] RenderEventSummary(EventReportModel m) =>
        Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ConfigurePage(page);
                page.Header().Element(c => Header(c, m.Header, "Executive financial summary"));
                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(12);
                    var cur = m.Header.Currency;
                    var a = m.Analytics;

                    // ── Page 1: overview ─────────────────────────────────────────────────────────────
                    col.Item().Element(c => KpiRow(c, m));
                    col.Item().Element(c => PaceBanner(c, m));

                    col.Item().Row(row =>
                    {
                        row.Spacing(14);
                        row.RelativeItem(1).Column(c =>
                        {
                            c.Item().Element(x => Section(x, "Where the money went"));
                            c.Item().PaddingTop(6).Element(x => CategoryDonut(x, m));
                        });
                        row.RelativeItem(1.35f).Column(c =>
                        {
                            c.Item().Element(x => Section(x, "Spending over time"));
                            c.Item().PaddingTop(6).Element(x => TrendChart(x, a.DailySpend, a.Budgets.TotalBudget, cur));
                        });
                    });

                    if (a.Budgets.Categories.Any(b => b.Cap is not null))
                    {
                        col.Item().Element(c => Section(c, "Category budgets"));
                        col.Item().Element(c => CategoryBudgetTable(c, a.Budgets, cur));
                    }
                    else
                    {
                        col.Item().Element(c => Section(c, "Spending by category"));
                        col.Item().Element(c => CategoryChart(c, m));
                    }

                    col.Item().Element(c => Section(c, "Contribution vs consumption"));
                    col.Item().Element(c => FlowChart(c, a.Members));

                    // ── Page 2: settling up ──────────────────────────────────────────────────────────
                    col.Item().PageBreak();
                    col.Item().Element(c => Section(c, "Member balances"));
                    col.Item().Element(c => BalanceTable(c, m.Balances));

                    col.Item().Element(c => Section(c, "Who pays whom (fewest transfers)"));
                    col.Item().Element(c => TransferList(c, m.SuggestedTransfers, cur));

                    if (m.Settlements.Count > 0)
                    {
                        col.Item().Element(c => Section(c, "Payment status"));
                        col.Item().Element(c => SettlementStatusStrip(c, m.Settlements, cur));
                    }

                    if (a.ForeignCurrencies.Count > 0)
                    {
                        col.Item().Element(c => Section(c, "Foreign-currency spending"));
                        col.Item().Element(c => ForeignCurrencyTable(c, a.ForeignCurrencies, cur));
                    }

                    // ── Ledgers ──────────────────────────────────────────────────────────────────────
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
                        col.Item().Element(c => Section(c, $"Recorded payments ({m.Settlements.Count})"));
                        col.Item().Element(c => SettlementTable(c, m.Settlements));
                        col.Item().Text("Only confirmed payments count toward balances.").FontSize(7.5f).FontColor(Muted);
                    }
                });
                page.Footer().Element(Footer);
            });
        })
        .WithMetadata(new DocumentMetadata
        {
            Title = $"{m.Header.EventTitle} – financial summary",
            Author = m.Header.GeneratedBy,
            Creator = "TripFund Pro",
            CreationDate = m.Header.GeneratedAt,
        })
        .GeneratePdf();

    private static void KpiRow(IContainer container, EventReportModel m)
    {
        var cur = m.Header.Currency;
        var a = m.Analytics;
        container.Row(row =>
        {
            row.Spacing(8);
            Kpi(row.RelativeItem(), "Total spent", Money(m.TotalSpent, cur), Brand, $"{m.Expenses.Count} expenses");

            if (a.Budgets.TotalBudget is { } budget)
            {
                var pct = a.Budgets.TotalPercentUsed ?? 0;
                Kpi(row.RelativeItem(), "Budget used", $"{pct.ToString("0.#", Num)}%", HealthColor(a.Budgets.TotalHealth),
                    $"of {Money(budget, cur)}");
            }
            else Kpi(row.RelativeItem(), "Budget", "Not set", Muted, "set one to track pace");

            Kpi(row.RelativeItem(), "Collected", Money(m.TotalCollected, cur), null, "advances, net of refunds");
            Kpi(row.RelativeItem(), "Daily average", Money(a.BurnRate.DailyAverage, cur), null,
                $"over {a.BurnRate.ElapsedDays} {(a.BurnRate.ElapsedDays == 1 ? "day" : "days")}");
            Kpi(row.RelativeItem(), "Members", m.MemberCount.ToString(Num), null,
                m.Header.EndDate is { } end ? $"{end.DayNumber - m.Header.StartDate.DayNumber + 1}-day event" : "open-ended");
        });
    }

    private static void PaceBanner(IContainer container, EventReportModel m)
    {
        var b = m.Analytics.BurnRate;
        var (bg, fg) = b.Budget is null || b.Spent == 0 ? ("#f2f4f7", Ink)
            : b.Remaining < 0 || !b.OnTrack ? ("#fef3f2", Negative)
            : m.Analytics.Budgets.TotalHealth == BudgetHealth.Warning ? ("#fffaeb", Warning)
            : ("#ecfdf3", Positive);

        container.Background(bg).BorderLeft(3).BorderColor(fg).PaddingVertical(7).PaddingHorizontal(10).Text(t =>
        {
            t.Span("Pace  ").Bold().FontColor(fg);
            t.Span(m.PaceSummary).FontColor(Ink);
        });
    }

    private static void CategoryDonut(IContainer container, EventReportModel m)
    {
        var cats = m.Analytics.Budgets.Categories.Where(c => c.Spent > 0).OrderByDescending(c => c.Spent).ToList();
        if (cats.Count == 0)
        {
            container.Text("No expenses recorded yet.").FontColor(Muted);
            return;
        }

        var slices = cats.Take(LegendSlices).Select(c => (c.Spent, c.Name, c.Color)).ToList();
        if (cats.Count > LegendSlices) slices.Add((cats.Skip(LegendSlices).Sum(c => c.Spent), "Other", "#98a2b3"));
        var total = slices.Sum(s => s.Spent);

        container.Row(row =>
        {
            row.ConstantItem(96).Height(96).Svg(SvgCharts.Donut(slices.Select(s => (s.Spent, s.Color)).ToList())).FitArea();
            row.RelativeItem().PaddingLeft(10).AlignMiddle().Column(c =>
            {
                c.Spacing(2);
                foreach (var s in slices)
                {
                    c.Item().Row(r =>
                    {
                        r.ConstantItem(7).AlignMiddle().Height(7).Background(s.Color);
                        r.RelativeItem().PaddingLeft(4).Text(s.Name).FontSize(8);
                        r.AutoItem().Text($"{(total == 0 ? 0 : s.Spent / total * 100).ToString("0", Num)}%").FontSize(8).FontColor(Muted);
                    });
                }
            });
        });
    }

    private static void TrendChart(IContainer container, IReadOnlyList<DailySpendDto> days, decimal? budget, string cur)
    {
        if (days.Count == 0 || days.All(d => d.Amount == 0))
        {
            container.Text("No spending recorded yet.").FontColor(Muted);
            return;
        }

        var (svg, top) = SvgCharts.Trend(days, budget, Brand, BrandSoft);
        container.Column(c =>
        {
            c.Item().Row(r =>
            {
                r.RelativeItem().Text(Money(top, cur)).FontSize(7).FontColor(Muted);
                r.AutoItem().Element(x => Legend(x, [(Brand, "running total", true), (BrandSoft, "daily spend", false),
                    .. budget is null ? Array.Empty<(string, string, bool)>() : [(Negative, "budget", true)]]));
            });
            c.Item().PaddingVertical(2).Svg(svg).FitWidth();
            c.Item().Row(r =>
            {
                r.RelativeItem().Text(Date(days[0].Date)).FontSize(7).FontColor(Muted);
                r.AutoItem().Text(Date(days[^1].Date)).FontSize(7).FontColor(Muted);
            });
        });
    }

    private static void CategoryBudgetTable(IContainer container, BudgetOverviewDto o, string cur) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(2.2f);
                c.RelativeColumn(3);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(1.6f);
                c.ConstantColumn(42);
                c.ConstantColumn(62);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Category");
                HeadCell(h.Cell(), "");
                HeadCell(h.Cell(), "Spent", right: true);
                HeadCell(h.Cell(), "Cap", right: true);
                HeadCell(h.Cell(), "Used", right: true);
                HeadCell(h.Cell(), "Status");
            });

            foreach (var b in o.Categories)
            {
                t.Cell().PaddingVertical(4).Row(r =>
                {
                    r.ConstantItem(8).AlignMiddle().Height(8).Background(b.Color);
                    r.RelativeItem().PaddingLeft(5).Text(b.Name);
                });
                t.Cell().PaddingVertical(5).PaddingRight(8).Element(c =>
                    Bar(c, b.Cap is { } cap && cap > 0 ? (float)(b.Spent / cap) : 0, b.Cap is null ? Border : HealthBarColor(b.Health)));
                t.Cell().PaddingVertical(4).AlignRight().Text(Amount(b.Spent));
                t.Cell().PaddingVertical(4).AlignRight().Text(b.Cap is { } c2 ? Amount(c2) : "—").FontColor(Muted);
                t.Cell().PaddingVertical(4).AlignRight().Text(b.PercentUsed is { } p ? $"{p.ToString("0", Num)}%" : "").FontColor(Muted);
                t.Cell().PaddingVertical(3).PaddingLeft(6).Element(c => HealthPill(c, b.Health));
            }

            t.Cell().ColumnSpan(2).PaddingTop(4).Text("All categories").Bold();
            t.Cell().PaddingTop(4).AlignRight().Text(Money(o.TotalSpent, cur)).Bold();
            t.Cell().PaddingTop(4).AlignRight().Text(o.CategoryCapsTotal > 0 ? Amount(o.CategoryCapsTotal) : "—").FontColor(Muted);
            t.Cell().ColumnSpan(2);
        });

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
                t.Cell().PaddingVertical(5).PaddingRight(8).Element(c => Bar(c, max == 0 ? 0 : (float)(cat.Amount / max), cat.Color));
                t.Cell().PaddingVertical(4).AlignRight().Text(Money(cat.Amount, m.Header.Currency));
                t.Cell().PaddingVertical(4).AlignRight().Text($"{cat.Percentage.ToString("0.#", Num)}%").FontColor(Muted);
                t.Cell().PaddingVertical(4).AlignRight().Text(cat.Count.ToString(Num)).FontColor(Muted);
            }
        });
    }

    /// <summary>Two bars per member on one scale: what they put in and what they used.</summary>
    private static void FlowChart(IContainer container, IReadOnlyList<MemberFlowDto> members)
    {
        if (members.Count == 0)
        {
            container.Text("No members yet.").FontColor(Muted);
            return;
        }

        var max = members.Max(x => Math.Max(Math.Max(x.Contributed, 0), x.Consumed));
        container.Column(col =>
        {
            col.Item().PaddingBottom(4).Element(x => Legend(x,
                [(Brand, "contributed (paid in, minus fund cash held)", false), (Consumed, "consumed (share of expenses)", false)]));
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.RelativeColumn(2.2f);
                    c.RelativeColumn(4);
                    c.RelativeColumn(1.6f);
                    c.RelativeColumn(1.8f);
                });
                foreach (var x in members)
                {
                    t.Cell().PaddingVertical(3).AlignMiddle().Text(x.IsActive ? x.DisplayName : $"{x.DisplayName} (inactive)");
                    t.Cell().PaddingVertical(3).PaddingRight(8).Column(c =>
                    {
                        c.Spacing(1.5f);
                        c.Item().Element(e => Bar(e, max == 0 ? 0 : (float)(Math.Max(x.Contributed, 0) / max), Brand, 5, White));
                        c.Item().Element(e => Bar(e, max == 0 ? 0 : (float)(x.Consumed / max), Consumed, 5, White));
                    });
                    t.Cell().PaddingVertical(3).AlignRight().AlignMiddle().Column(c =>
                    {
                        c.Item().AlignRight().Text(Amount(x.Contributed)).FontSize(7.5f).FontColor(Brand);
                        c.Item().AlignRight().Text(Amount(x.Consumed)).FontSize(7.5f).FontColor(Warning);
                    });
                    t.Cell().PaddingVertical(3).AlignRight().AlignMiddle().Text(NetLabel(x.Net)).Bold().FontColor(NetColor(x.Net));
                }
            });
        });
    }

    private static void BalanceTable(IContainer container, IReadOnlyList<BalanceDto> balances) =>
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
            container.Background("#ecfdf3").Padding(8).Text("Everyone is settled up.").FontColor(Positive);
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

    private static void SettlementStatusStrip(IContainer container, IReadOnlyList<ReportSettlementLine> rows, string cur)
    {
        var groups = new (SettlementStatus Status, string Label, string Color)[]
        {
            (SettlementStatus.Confirmed, "Confirmed", Positive),
            (SettlementStatus.Paid, "Awaiting confirmation", Warning),
            (SettlementStatus.Disputed, "Disputed", Negative),
            (SettlementStatus.Pending, "Planned", Muted),
        };
        container.Row(row =>
        {
            row.Spacing(8);
            foreach (var (status, label, color) in groups)
            {
                var items = rows.Where(r => r.Status == status).ToList();
                Kpi(row.RelativeItem(), label, Money(items.Sum(r => r.Amount), cur), items.Count == 0 ? Muted : color,
                    $"{items.Count} {(items.Count == 1 ? "payment" : "payments")}");
            }
        });
    }

    private static void ForeignCurrencyTable(IContainer container, IReadOnlyList<CurrencyTotalDto> rows, string cur) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(1.2f);
                c.RelativeColumn(1);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.RelativeColumn(1.6f);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Currency");
                HeadCell(h.Cell(), "Expenses", right: true);
                HeadCell(h.Cell(), "Paid", right: true);
                HeadCell(h.Cell(), $"In {cur}", right: true);
                HeadCell(h.Cell(), "Avg. rate", right: true);
            });
            int i = 0;
            foreach (var r in rows)
            {
                var bg = i++ % 2 == 1 ? Zebra : White;
                Cell(t, bg, r.CurrencyCode, bold: true);
                Cell(t, bg, r.ExpenseCount.ToString(Num), right: true);
                Cell(t, bg, Money(r.OriginalTotal, r.CurrencyCode), right: true);
                Cell(t, bg, Money(r.BaseTotal, cur), right: true);
                Cell(t, bg, r.OriginalTotal == 0 ? "—" : (r.BaseTotal / r.OriginalTotal).ToString("#,##0.####", Num), right: true, muted: true);
            }
        });

    // ════════════════════════════════════════════════════════════════════════════════════════════
    //  MEMBER STATEMENT
    // ════════════════════════════════════════════════════════════════════════════════════════════

    public byte[] RenderMemberStatement(MemberStatementModel m) =>
        Document.Create(doc =>
        {
            doc.Page(page =>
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
                        Line("Confirmed payments you made", b.SettlementsPaid, credit: true, show: b.SettlementsPaid != 0);
                        Line("Your share of expenses", b.ExpenseShare, credit: false);
                        Line("Group fund held by you (as collector)", b.FundsHeld, credit: false, show: b.FundsHeld != 0);
                        Line("Confirmed payments you received", b.SettlementsReceived, credit: false, show: b.SettlementsReceived != 0);
                        t.Cell().PaddingTop(6).Text("Net balance").Bold();
                        t.Cell().PaddingTop(6).AlignRight().Text(NetLabel(b.Net, cur)).Bold().FontColor(NetColor(b.Net));
                    });

                    if (m.PendingTransfers.Count > 0)
                    {
                        col.Item().Element(c => Section(c, "What to do next"));
                        col.Item().Element(c => TransferList(c, m.PendingTransfers, cur));
                    }

                    if (m.HowToPay.Count > 0)
                    {
                        col.Item().Element(c => Section(c, "How to pay"));
                        col.Item().Element(c => PaymentInstructions(c, m.HowToPay, cur));
                    }

                    if (m.InFlight.Count > 0)
                    {
                        col.Item().Element(c => Section(c, "Payments not yet confirmed"));
                        col.Item().Element(c => SettlementTable(c, m.InFlight));
                        col.Item().Text("These count toward balances once the recipient (or an organizer) confirms them.")
                            .FontSize(7.5f).FontColor(Muted);
                    }

                    col.Item().Element(c => Section(c, $"Your share of expenses ({m.Shares.Count})"));
                    if (m.Shares.Count == 0) col.Item().Text("You were not part of any expense.").FontColor(Muted);
                    else col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(62);
                            c.RelativeColumn(3);
                            c.RelativeColumn(1.6f);
                            c.RelativeColumn(1.8f);
                            c.RelativeColumn(1.8f);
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
                            bool foreign = !string.Equals(s.CurrencyCode, cur, StringComparison.OrdinalIgnoreCase);
                            Cell(t, bg, Date(s.Date));
                            Cell(t, bg, string.IsNullOrEmpty(s.Category) ? s.Title : $"{s.Title}  ·  {s.Category}");
                            Cell(t, bg, s.PaidBy);
                            TwoLineCell(t, bg, Amount(s.ExpenseTotal), foreign ? Money(s.OriginalTotal, s.CurrencyCode) : null);
                            Cell(t, bg, s.SplitDetail, muted: true);
                            TwoLineCell(t, bg, Amount(s.Share), foreign ? Money(s.OriginalShare, s.CurrencyCode) : null, bold: true);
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
                        col.Item().Element(c => Section(c, "Confirmed payments"));
                        col.Item().Element(c => SettlementTable(c, [.. m.SettlementsPaid, .. m.SettlementsReceived]));
                    }
                });
                page.Footer().Element(Footer);
            });
        })
        .WithMetadata(new DocumentMetadata
        {
            Title = $"{m.Header.EventTitle} – statement for {m.Member.DisplayName}",
            Author = m.Header.GeneratedBy,
            Creator = "TripFund Pro",
            CreationDate = m.Header.GeneratedAt,
        })
        .GeneratePdf();

    private static void PaymentInstructions(IContainer container, IReadOnlyList<ReportPaymentInstruction> rows, string cur) =>
        container.Column(col =>
        {
            col.Spacing(6);
            foreach (var p in rows)
            {
                col.Item().Border(1).BorderColor(Border).Column(card =>
                {
                    card.Item().Background(Zebra).PaddingVertical(5).PaddingHorizontal(8).Row(r =>
                    {
                        r.RelativeItem().Text(t =>
                        {
                            t.Span("Pay ").FontColor(Muted);
                            t.Span(p.ToName).Bold();
                        });
                        r.AutoItem().Text(Money(p.Amount, cur)).Bold().FontColor(Brand);
                    });
                    card.Item().PaddingVertical(5).PaddingHorizontal(8).Column(c =>
                    {
                        c.Spacing(3);
                        if (p.RecipientDetails.Count == 0)
                        {
                            c.Item().Text($"{p.ToName} has not added payment details yet. Ask them how they want to be paid.")
                                .FontColor(Muted);
                            return;
                        }
                        foreach (var d in p.RecipientDetails.OrderByDescending(d => d.IsPreferred))
                            c.Item().Element(x => PaymentDetailLine(x, d));
                    });
                });
            }
        });

    private static void PaymentDetailLine(IContainer container, PaymentDetailDto d) =>
        container.Column(c =>
        {
            c.Item().Text(t =>
            {
                t.Span($"{d.Label}  ").Bold();
                t.Span($"({TypeLabel(d.Type)})  ").FontColor(Muted).FontSize(8);
                t.Span(d.AccountIdentifier).SemiBold().LetterSpacing(0.04f);
                if (d.IsPreferred) t.Span("   preferred").FontColor(Positive).FontSize(7.5f);
                if (d.HasQrCode) t.Span("   QR code in the app").FontColor(Muted).FontSize(7.5f);
            });
            var extra = new[] { d.AccountName, d.BankName, d.BranchOrSwift }.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            if (extra.Count > 0) c.Item().Text(string.Join(" · ", extra)).FontSize(8).FontColor(Muted);
            if (!string.IsNullOrWhiteSpace(d.Notes)) c.Item().Text(d.Notes).FontSize(8).FontColor(Muted).Italic();
        });

    private static string TypeLabel(PaymentDetailType type) => type switch
    {
        PaymentDetailType.BankAccount => "bank account",
        PaymentDetailType.Iban => "IBAN",
        PaymentDetailType.Upi => "UPI",
        PaymentDetailType.MobileWallet => "mobile wallet",
        _ => "other",
    };

    // ════════════════════════════════════════════════════════════════════════════════════════════
    //  Shared building blocks
    // ════════════════════════════════════════════════════════════════════════════════════════════

    private static void ConfigurePage(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.Margin(32);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));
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
                c.Item().AlignRight().Text($"Status: {h.Status} · {h.Currency}").FontColor(Muted);
                c.Item().AlignRight().Text($"Generated {h.GeneratedAt:dd MMM yyyy HH:mm} by {h.GeneratedBy}").FontSize(7).FontColor(Muted);
            });
        });

    private static void Footer(IContainer container) =>
        container.BorderTop(1).BorderColor(Border).PaddingTop(4).Row(r =>
        {
            r.RelativeItem().Text("Confidential to event members · Positive net = receives money · Negative net = owes money")
                .FontSize(7).FontColor(Muted);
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

    private static void Kpi(IContainer container, string label, string value, string? color = null, string? note = null) =>
        container.Border(1).BorderColor(Border).Background(Zebra).Padding(8).Column(c =>
        {
            c.Item().Text(label).FontSize(8).FontColor(Muted);
            c.Item().Text(value).FontSize(12).Bold().FontColor(color ?? Ink);
            if (note is not null) c.Item().Text(note).FontSize(7).FontColor(Muted);
        });

    /// <summary>Chart key drawn with shapes, so it does not depend on symbol glyphs in the font.</summary>
    private static void Legend(IContainer container, IReadOnlyList<(string Color, string Label, bool Line)> entries) =>
        container.Row(r =>
        {
            r.Spacing(8);
            foreach (var (color, label, line) in entries)
            {
                r.AutoItem().Row(e =>
                {
                    if (line) e.ConstantItem(10).AlignMiddle().Height(2).Background(color);
                    else e.ConstantItem(7).AlignMiddle().Height(7).Background(color);
                    e.AutoItem().PaddingLeft(3).Text(label).FontSize(7).FontColor(Muted);
                });
            }
        });

    /// <summary>Horizontal progress bar; the fill is clamped to 0–100 %.</summary>
    private static void Bar(IContainer container, float fraction, string color, float height = 9, string background = Zebra)
    {
        float filled = Math.Clamp(fraction, 0, 1);
        container.Height(height).Background(background).Row(r =>
        {
            if (filled > 0) r.RelativeItem(Math.Max(filled, 0.01f)).Background(color);
            if (filled < 1) r.RelativeItem(1 - filled);
        });
    }

    private static void HealthPill(IContainer container, BudgetHealth? health)
    {
        if (health is null)
        {
            container.Text("no cap").FontSize(7.5f).FontColor(Muted);
            return;
        }
        var (bg, label) = health switch
        {
            BudgetHealth.Critical => ("#fef3f2", "Over / at risk"),
            BudgetHealth.Warning => ("#fffaeb", "Watch"),
            _ => ("#ecfdf3", "Healthy"),
        };
        container.AlignLeft().Background(bg).PaddingHorizontal(4).PaddingVertical(1)
            .Text(label).FontSize(7.5f).Bold().FontColor(HealthColor(health));
    }

    /// <summary>Brighter fills for bars; <see cref="HealthColor"/> is the darker shade used for text.</summary>
    private static string HealthBarColor(BudgetHealth? health) => health switch
    {
        BudgetHealth.Critical => "#d92d20",
        BudgetHealth.Warning => "#f79009",
        _ => "#12b76a",
    };

    private static string HealthColor(BudgetHealth? health) => health switch
    {
        BudgetHealth.Critical => Negative,
        BudgetHealth.Warning => Warning,
        BudgetHealth.Healthy => Positive,
        _ => Ink,
    };

    private static void ExpenseTable(IContainer container, IReadOnlyList<ReportExpenseLine> rows, string cur, bool showParticipants) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(62);
                c.RelativeColumn(3);
                c.RelativeColumn(1.7f);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(showParticipants ? 2.4f : 1.2f);
                c.RelativeColumn(1.9f);
            });
            t.Header(h =>
            {
                HeadCell(h.Cell(), "Date");
                HeadCell(h.Cell(), "Description");
                HeadCell(h.Cell(), "Category");
                HeadCell(h.Cell(), "Paid by");
                HeadCell(h.Cell(), showParticipants ? "Split between" : "Split");
                HeadCell(h.Cell(), $"Amount ({cur})", right: true);
            });
            int i = 0;
            foreach (var e in rows)
            {
                var bg = i++ % 2 == 1 ? Zebra : White;
                var split = e.SplitType == SplitType.Itemized && e.ItemCount > 0 ? $"Itemized, {e.ItemCount} items" : e.SplitType.ToString();
                Cell(t, bg, Date(e.Date));
                Cell(t, bg, e.Title);
                Cell(t, bg, e.Category);
                Cell(t, bg, e.PaidBy);
                Cell(t, bg, showParticipants ? $"{split} · {e.Participants}" : $"{split} ({e.ParticipantCount})", muted: true);
                TwoLineCell(t, bg, Amount(e.Amount),
                    e.IsForeign(cur) ? $"{Money(e.OriginalAmount, e.CurrencyCode)} @ {e.ExchangeRate.ToString("#,##0.####", Num)}" : null);
            }
            t.Cell().ColumnSpan(5).PaddingTop(4).AlignRight().Text("Total").Bold();
            t.Cell().PaddingTop(4).AlignRight().Text(Money(rows.Sum(r => r.Amount), cur)).Bold();
        });

    private static void AdvanceTable(IContainer container, IReadOnlyList<ReportAdvanceLine> rows, string cur) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(62);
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

    private static void SettlementTable(IContainer container, IReadOnlyList<ReportSettlementLine> rows) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(62);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(1.9f);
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
                t.Cell().Background(bg).PaddingVertical(4).PaddingHorizontal(4).Text(s.StatusLabel).FontColor(s.Status switch
                {
                    SettlementStatus.Confirmed => Positive,
                    SettlementStatus.Paid => Warning,
                    SettlementStatus.Disputed => Negative,
                    _ => Muted,
                });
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

    /// <summary>Right-aligned amount with an optional muted second line (e.g. the original foreign amount).</summary>
    private static void TwoLineCell(TableDescriptor t, string bg, string main, string? sub, bool bold = false) =>
        t.Cell().Background(bg).PaddingVertical(4).PaddingHorizontal(4).Column(c =>
        {
            var span = c.Item().AlignRight().Text(main);
            if (bold) span.Bold();
            if (sub is not null) c.Item().AlignRight().Text(sub).FontSize(7).FontColor(Muted);
        });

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
