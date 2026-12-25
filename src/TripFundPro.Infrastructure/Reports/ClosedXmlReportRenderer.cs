using ClosedXML.Excel;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Infrastructure.Reports;

/// <summary>
/// Excel export of the full event: an executive summary sheet, then one filterable table per ledger with numeric
/// cells, totals rows and frozen headers, so the numbers can be re-checked or pivoted.
/// </summary>
internal sealed class ClosedXmlReportRenderer : IExcelReportRenderer
{
    private const string MoneyFormat = "#,##0.00;[Red](#,##0.00);-";
    private const string RateFormat = "#,##0.0000####";
    private const string DateFormat = "dd-mmm-yyyy";

    private static readonly XLColor Brand = XLColor.FromHtml("#1F4E8C");
    private static readonly XLColor Muted = XLColor.FromHtml("#667085");
    private static readonly XLColor Green = XLColor.FromHtml("#1D7A46"), GreenBg = XLColor.FromHtml("#ECFDF3");
    private static readonly XLColor Amber = XLColor.FromHtml("#B54708"), AmberBg = XLColor.FromHtml("#FFFAEB");
    private static readonly XLColor Red = XLColor.FromHtml("#B42318"), RedBg = XLColor.FromHtml("#FEF3F2");

    public byte[] RenderEventWorkbook(EventReportModel m)
    {
        using var wb = new XLWorkbook();
        wb.Properties.Title = $"{m.Header.EventTitle} – ledger";
        wb.Properties.Author = m.Header.GeneratedBy;
        wb.Properties.Company = "TripFund Pro";

        SummarySheet(wb.AddWorksheet("Summary"), m);
        BalancesSheet(wb.AddWorksheet("Balances"), m);
        DailySheet(wb.AddWorksheet("Daily spend"), m);
        LedgerSheets(wb, m);

        foreach (var ws in wb.Worksheets)
        {
            ws.Columns().AdjustToContents(1, 300, 8, 60);
            ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            ws.PageSetup.FitToPages(1, 0);
            ws.PageSetup.Footer.Center.AddText($"{m.Header.EventTitle} · {ws.Name} · page ");
            ws.PageSetup.Footer.Center.AddText(XLHFPredefinedText.PageNumber);
        }
        // The pace sentence is long: keep its column from being sized to it.
        wb.Worksheet("Summary").Column(1).Width = 26;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ── Summary ──────────────────────────────────────────────────────────────────────────────────

    private static void SummarySheet(IXLWorksheet s, EventReportModel m)
    {
        var h = m.Header;
        var a = m.Analytics;
        var b = a.BurnRate;

        s.Cell("A1").Value = h.EventTitle;
        s.Cell("A1").Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(Brand);
        s.Cell("A2").Value = $"{h.StartDate:dd MMM yyyy}" + (h.EndDate is { } e ? $" – {e:dd MMM yyyy}" : "") + $" · {h.Status} · {h.Currency}";
        s.Cell("A3").Value = $"Generated {h.GeneratedAt:yyyy-MM-dd HH:mm} by {h.GeneratedBy}. Amounts are in {h.Currency}.";
        s.Range("A2:A3").Style.Font.SetFontColor(Muted);

        s.Cell("A5").Value = m.PaceSummary;
        s.Range("A5:H5").Merge().Style.Alignment.SetWrapText().Font.SetItalic();
        s.Row(5).Height = 30;

        var kpis = new (string Label, XLCellValue Value, string Format)[]
        {
            ("Total spent", m.TotalSpent, MoneyFormat),
            ("Budget", h.Budget is { } bud ? bud : Blank.Value, MoneyFormat),
            ("Budget used", a.Budgets.TotalPercentUsed is { } pct ? (double)pct / 100 : Blank.Value, "0.0%"),
            ("Remaining budget", b.Remaining is { } rem ? rem : Blank.Value, MoneyFormat),
            ("Advances collected", m.TotalCollected, MoneyFormat),
            ("Daily average", b.DailyAverage, MoneyFormat),
            ("Days elapsed", b.ElapsedDays, "0"),
            ("Projected total", b.ProjectedTotal is { } p ? p : Blank.Value, MoneyFormat),
            ("Budget runs out on", b.RunsOutOn is { } d ? d.ToDateTime(TimeOnly.MinValue) : Blank.Value, DateFormat),
            ("Members", m.MemberCount, "0"),
            ("Expenses", m.Expenses.Count, "0"),
        };
        int row = 7;
        foreach (var (label, value, format) in kpis)
        {
            s.Cell(row, 1).Value = label;
            s.Cell(row, 2).Value = value;
            s.Cell(row, 2).Style.NumberFormat.Format = format;
            row++;
        }
        s.Range(7, 1, row - 1, 1).Style.Font.SetBold();
        if (a.Budgets.TotalHealth is { } health) Paint(s.Cell(9, 2), health);

        row += 1;
        Title(s.Cell(row, 1), "Category budgets");
        var catStart = row + 1;
        var (_, catEnd) = WriteTable(s, catStart, "CategoryBudgets",
            ["Category", "Spent", "Items", "Cap", "Remaining", "% of cap", "Status", "% of spending"],
            a.Budgets.Categories.Select(c => new XLCellValue[]
            {
                c.Name, c.Spent, c.ExpenseCount,
                c.Cap is { } cap ? cap : Blank.Value,
                c.Remaining is { } r ? r : Blank.Value,
                c.PercentUsed is { } pu ? (double)pu / 100 : Blank.Value,
                c.Health switch { BudgetHealth.Critical => "Over / at risk", BudgetHealth.Warning => "Watch", BudgetHealth.Healthy => "Healthy", _ => "No cap" },
                a.Budgets.TotalSpent == 0 ? 0 : (double)(c.Spent / a.Budgets.TotalSpent),
            }),
            money: [2, 4, 5], percent: [6, 8], totals: [2, 3, 4]);

        // Traffic-light colours for the status column; data bars show the relative spend.
        for (int i = 0; i < a.Budgets.Categories.Count; i++)
            if (a.Budgets.Categories[i].Health is { } ch) Paint(s.Cell(catStart + 1 + i, 7), ch);
        if (a.Budgets.Categories.Count > 0)
            s.Range(catStart + 1, 2, catStart + a.Budgets.Categories.Count, 2).AddConditionalFormat()
                .DataBar(XLColor.FromHtml("#9DB7DC")).LowestValue().HighestValue();

        if (a.ForeignCurrencies.Count > 0)
        {
            row = catEnd + 3;
            Title(s.Cell(row, 1), "Foreign-currency spending");
            WriteTable(s, row + 1, "ForeignCurrencies", ["Currency", "Expenses", "Paid (original)", $"In {h.Currency}", "Average rate"],
                a.ForeignCurrencies.Select(c => new XLCellValue[]
                {
                    c.CurrencyCode, c.ExpenseCount, c.OriginalTotal, c.BaseTotal,
                    c.OriginalTotal == 0 ? Blank.Value : c.BaseTotal / c.OriginalTotal,
                }),
                money: [3, 4], rate: [5]);
        }
    }

    // ── Balances, contribution and payment status ───────────────────────────────────────────────

    private static void BalancesSheet(IXLWorksheet bal, EventReportModel m)
    {
        var flows = m.Analytics.Members.ToDictionary(x => x.MemberId);
        var (_, end) = WriteTable(bal, 1, "Balances",
            ["Member", "Active", "Advances paid", "Expenses paid", "Settlements paid", "Expense share", "Fund held",
             "Settlements received", "Contributed", "Net"],
            m.Balances.Select(x => new XLCellValue[]
            {
                x.DisplayName, x.IsActive ? "Yes" : "No", x.AdvancesPaid, x.ExpensesPaid, x.SettlementsPaid,
                x.ExpenseShare, x.FundsHeld, x.SettlementsReceived,
                flows.TryGetValue(x.MemberId, out var f) ? f.Contributed : Blank.Value, x.Net,
            }),
            money: [3, 4, 5, 6, 7, 8, 9, 10], totals: [3, 4, 5, 6, 7, 8, 9, 10]);
        bal.SheetView.FreezeRows(1);
        bal.Cell(end + 2, 1).Value = "Net = Contributed − Expense share. Positive receives money, negative owes. Only confirmed payments count.";
        bal.Cell(end + 2, 1).Style.Font.SetItalic().Font.SetFontColor(Muted);

        int row = end + 4;
        Title(bal.Cell(row, 1), "Who pays whom (fewest transfers)");
        (_, end) = WriteTable(bal, row + 1, "Transfers", ["From", "To", "Amount"],
            m.SuggestedTransfers.Select(t => new XLCellValue[] { t.FromName, t.ToName, t.Amount }), money: [3], totals: [3]);

        row = end + 3;
        Title(bal.Cell(row, 1), "Payment status");
        var statuses = new[] { SettlementStatus.Confirmed, SettlementStatus.Paid, SettlementStatus.Disputed, SettlementStatus.Pending };
        WriteTable(bal, row + 1, "PaymentStatus", ["Status", "Payments", "Amount"],
            statuses.Select(st =>
            {
                var items = m.Settlements.Where(x => x.Status == st).ToList();
                var label = new ReportSettlementLine(null, "", "", 0, st, null, null).StatusLabel;
                return new XLCellValue[] { label, items.Count, items.Sum(x => x.Amount) };
            }),
            money: [3], totals: [2, 3]);
    }

    // ── Daily spend (chart-ready) ────────────────────────────────────────────────────────────────

    private static void DailySheet(IXLWorksheet ws, EventReportModel m)
    {
        var days = m.Analytics.DailySpend;
        var budget = m.Analytics.Budgets.TotalBudget;
        var (_, end) = WriteTable(ws, 1, "DailySpend", ["Date", "Spent", "Running total", "Budget", "% of budget"],
            days.Select(d => new XLCellValue[]
            {
                d.Date.ToDateTime(TimeOnly.MinValue), d.Amount, d.Cumulative,
                budget is { } b ? b : Blank.Value,
                budget is { } b2 && b2 > 0 ? (double)(d.Cumulative / b2) : Blank.Value,
            }),
            money: [2, 3, 4], date: [1], percent: [5], totals: [2]);
        ws.SheetView.FreezeRows(1);
        if (days.Count > 0)
        {
            ws.Range(2, 2, 1 + days.Count, 2).AddConditionalFormat().DataBar(XLColor.FromHtml("#9DB7DC")).LowestValue().HighestValue();
            if (budget is > 0)
                ws.Range(2, 5, 1 + days.Count, 5).AddConditionalFormat().WhenGreaterThan(0.95).Fill.SetBackgroundColor(RedBg);
        }
        ws.Cell(end + 2, 1).Value = "Select the Date and Running total columns and insert a line chart to plot the trend.";
        ws.Cell(end + 2, 1).Style.Font.SetItalic().Font.SetFontColor(Muted);
    }

    // ── Ledgers ──────────────────────────────────────────────────────────────────────────────────

    private static void LedgerSheets(XLWorkbook wb, EventReportModel m)
    {
        var cur = m.Header.Currency;

        var ex = wb.AddWorksheet("Expenses");
        WriteTable(ex, 1, "Expenses",
            ["Date", "Description", "Category", "Paid by", "Split type", "Items", "Participants", "Split between",
             "Currency", "Original amount", "Exchange rate", $"Amount ({cur})"],
            m.Expenses.Select(x => new XLCellValue[]
            {
                x.Date.ToDateTime(TimeOnly.MinValue), x.Title, x.Category, x.PaidBy, x.SplitType.ToString(),
                x.ItemCount, x.ParticipantCount, x.Participants, x.CurrencyCode, x.OriginalAmount, x.ExchangeRate, x.Amount,
            }),
            money: [10, 12], date: [1], rate: [11], totals: [12]);
        ex.SheetView.FreezeRows(1);

        var sp = wb.AddWorksheet("Splits");
        WriteTable(sp, 1, "Splits",
            ["Date", "Expense", "Category", "Paid by", "Member", "Split type", "How", "Currency", "Original share", $"Share ({cur})"],
            m.Splits.Select(x => new XLCellValue[]
            {
                x.Date.ToDateTime(TimeOnly.MinValue), x.Expense, x.Category, x.PaidBy, x.Member, x.SplitType.ToString(),
                x.SplitDetail, x.CurrencyCode, x.OriginalShare, x.Share,
            }),
            money: [9, 10], date: [1], totals: [10]);
        sp.SheetView.FreezeRows(1);

        var adv = wb.AddWorksheet("Advances");
        WriteTable(adv, 1, "Advances",
            ["Date", "Paid by", "Received by", "Type", "Method", "Reference", "Amount"],
            m.Advances.Select(x => new XLCellValue[]
            {
                x.Date.ToDateTime(TimeOnly.MinValue), x.Member, x.ReceivedBy, x.Type.ToString(), x.Method.ToString(),
                x.Reference ?? "", x.Type == AdvanceType.Refund ? -x.Amount : x.Amount,
            }),
            money: [7], date: [1], totals: [7]);
        adv.SheetView.FreezeRows(1);

        var set = wb.AddWorksheet("Settlements");
        WriteTable(set, 1, "Settlements",
            ["Date", "From", "To", "Status", "Counts in balances", "Method", "Reference", "Amount"],
            m.Settlements.Select(x => new XLCellValue[]
            {
                x.Date is { } d ? d.ToDateTime(TimeOnly.MinValue) : Blank.Value, x.From, x.To, x.StatusLabel,
                x.IsSettled ? "Yes" : "No", x.Method?.ToString() ?? "", x.Reference ?? "", x.Amount,
            }),
            money: [8], date: [1]);
        set.SheetView.FreezeRows(1);
        for (int i = 0; i < m.Settlements.Count; i++)
        {
            var cell = set.Cell(2 + i, 4);
            switch (m.Settlements[i].Status)
            {
                case SettlementStatus.Confirmed: Paint(cell, BudgetHealth.Healthy); break;
                case SettlementStatus.Paid: Paint(cell, BudgetHealth.Warning); break;
                case SettlementStatus.Disputed: Paint(cell, BudgetHealth.Critical); break;
            }
        }

        WriteTable(wb.AddWorksheet("Members"), 1, "Members",
            ["Name", "Role", "Phone", "Email", "Active", "Has account"],
            m.Members.Select(x => new XLCellValue[]
            {
                x.DisplayName, x.Role.ToString(), x.Phone ?? "", x.Email ?? "", x.IsActive ? "Yes" : "No", x.HasAccount ? "Yes" : "No",
            }));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────

    private static void Title(IXLCell cell, string text)
    {
        cell.Value = text;
        cell.Style.Font.SetBold().Font.SetFontSize(12).Font.SetFontColor(Brand);
    }

    private static void Paint(IXLCell cell, BudgetHealth health)
    {
        var (fg, bg) = health switch
        {
            BudgetHealth.Critical => (Red, RedBg),
            BudgetHealth.Warning => (Amber, AmberBg),
            _ => (Green, GreenBg),
        };
        cell.Style.Font.SetFontColor(fg).Font.SetBold().Fill.SetBackgroundColor(bg);
    }

    /// <summary>Writes an Excel table and returns it with the last row it uses (the totals row when there is one).</summary>
    private static (IXLTable Table, int LastRow) WriteTable(IXLWorksheet ws, int startRow, string name, string[] headers,
        IEnumerable<XLCellValue[]> rows, int[]? money = null, int[]? date = null, int[]? percent = null, int[]? rate = null,
        int[]? totals = null)
    {
        for (int c = 0; c < headers.Length; c++) ws.Cell(startRow, c + 1).Value = headers[c];

        int r = startRow;
        foreach (var values in rows)
        {
            r++;
            for (int c = 0; c < values.Length; c++) ws.Cell(r, c + 1).Value = values[c];
        }
        bool empty = r == startRow;
        if (empty) { r++; ws.Cell(r, 1).Value = "(none)"; }

        var table = ws.Range(startRow, 1, r, headers.Length).CreateTable(name);
        table.Theme = XLTableTheme.TableStyleMedium2;

        if (totals is { Length: > 0 } && !empty)
        {
            table.ShowTotalsRow = true;
            table.Field(0).TotalsRowLabel = "Total";
            foreach (var c in totals) table.Field(c - 1).TotalsRowFunction = XLTotalsRowFunction.Sum;
            r++;
            ws.Row(r).Style.Font.SetBold();
        }

        foreach (var c in money ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = MoneyFormat;
        foreach (var c in date ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = DateFormat;
        foreach (var c in percent ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = "0.0%";
        foreach (var c in rate ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = RateFormat;
        return (table, r);
    }
}
