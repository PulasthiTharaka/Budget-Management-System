using ClosedXML.Excel;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Infrastructure.Reports;

/// <summary>Excel export of the full event ledger: one sheet per section, filterable tables, numeric cells.</summary>
internal sealed class ClosedXmlReportRenderer : IExcelReportRenderer
{
    private const string MoneyFormat = "#,##0.00;[Red](#,##0.00);-";

    public byte[] RenderEventWorkbook(EventReportModel m)
    {
        using var wb = new XLWorkbook();
        var cur = m.Header.Currency;

        // ── Summary ──────────────────────────────────────────────────────────────────────────────
        var s = wb.AddWorksheet("Summary");
        s.Cell("A1").Value = m.Header.EventTitle;
        s.Cell("A1").Style.Font.SetBold().Font.SetFontSize(16);
        s.Cell("A2").Value = $"{m.Header.StartDate:dd MMM yyyy}" + (m.Header.EndDate is { } e ? $" – {e:dd MMM yyyy}" : "");
        s.Cell("A3").Value = $"Status: {m.Header.Status} · Currency: {cur} · Generated {m.Header.GeneratedAt:yyyy-MM-dd HH:mm}";

        var kpis = new (string Label, XLCellValue Value)[]
        {
            ("Budget", m.Header.Budget is { } b ? b : Blank.Value),
            ("Total spent", m.TotalSpent),
            ("Advances collected", m.TotalCollected),
            ("Members", m.MemberCount),
            ("Remaining budget", m.Header.Budget is { } bb ? bb - m.TotalSpent : Blank.Value),
        };
        for (int i = 0; i < kpis.Length; i++)
        {
            s.Cell(5 + i, 1).Value = kpis[i].Label;
            s.Cell(5 + i, 2).Value = kpis[i].Value;
            s.Cell(5 + i, 2).Style.NumberFormat.Format = i == 3 ? "0" : MoneyFormat;
        }
        s.Range(5, 1, 9, 1).Style.Font.SetBold();

        int row = 12;
        s.Cell(row - 1, 1).Value = "Spending by category";
        s.Cell(row - 1, 1).Style.Font.SetBold();
        WriteTable(s, row, "Categories", ["Category", "Amount", "Items", "% of total"],
            m.Categories.Select(c => new XLCellValue[] { c.Name, c.Amount, c.Count, (double)c.Percentage / 100 }),
            money: [2], percent: [4]);

        // ── Balances ─────────────────────────────────────────────────────────────────────────────
        var bal = wb.AddWorksheet("Balances");
        WriteTable(bal, 1, "Balances",
            ["Member", "Active", "Advances paid", "Expenses paid", "Settlements paid", "Expense share", "Fund held", "Settlements received", "Net"],
            m.Balances.Select(x => new XLCellValue[]
            {
                x.DisplayName, x.IsActive ? "Yes" : "No", x.AdvancesPaid, x.ExpensesPaid, x.SettlementsPaid,
                x.ExpenseShare, x.FundsHeld, x.SettlementsReceived, x.Net,
            }),
            money: [3, 4, 5, 6, 7, 8, 9]);

        int tRow = m.Balances.Count + 4;
        bal.Cell(tRow - 1, 1).Value = "Suggested settlements";
        bal.Cell(tRow - 1, 1).Style.Font.SetBold();
        WriteTable(bal, tRow, "Transfers", ["From", "To", "Amount"],
            m.SuggestedTransfers.Select(t => new XLCellValue[] { t.FromName, t.ToName, t.Amount }), money: [3]);

        // ── Ledgers ──────────────────────────────────────────────────────────────────────────────
        WriteTable(wb.AddWorksheet("Expenses"), 1, "Expenses",
            ["Date", "Description", "Category", "Paid by", "Split type", "Participants", "Split between", "Amount"],
            m.Expenses.Select(x => new XLCellValue[]
            {
                x.Date.ToDateTime(TimeOnly.MinValue), x.Title, x.Category, x.PaidBy, x.SplitType.ToString(),
                x.ParticipantCount, x.Participants, x.Amount,
            }),
            money: [8], date: [1]);

        WriteTable(wb.AddWorksheet("Advances"), 1, "Advances",
            ["Date", "Paid by", "Received by", "Type", "Method", "Reference", "Amount"],
            m.Advances.Select(x => new XLCellValue[]
            {
                x.Date.ToDateTime(TimeOnly.MinValue), x.Member, x.ReceivedBy, x.Type.ToString(), x.Method.ToString(),
                x.Reference ?? "", x.Type == AdvanceType.Refund ? -x.Amount : x.Amount,
            }),
            money: [7], date: [1]);

        WriteTable(wb.AddWorksheet("Settlements"), 1, "Settlements",
            ["Date", "From", "To", "Status", "Method", "Reference", "Amount"],
            m.Settlements.Select(x => new XLCellValue[]
            {
                x.Date is { } d ? d.ToDateTime(TimeOnly.MinValue) : Blank.Value, x.From, x.To, x.IsSettled ? "Paid" : "Pending",
                x.Method?.ToString() ?? "", x.Reference ?? "", x.Amount,
            }),
            money: [7], date: [1]);

        WriteTable(wb.AddWorksheet("Members"), 1, "Members",
            ["Name", "Role", "Phone", "Email", "Active", "Has account"],
            m.Members.Select(x => new XLCellValue[]
            {
                x.DisplayName, x.Role.ToString(), x.Phone ?? "", x.Email ?? "", x.IsActive ? "Yes" : "No", x.HasAccount ? "Yes" : "No",
            }));

        foreach (var ws in wb.Worksheets) ws.Columns().AdjustToContents(1, 200, 8, 60);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void WriteTable(IXLWorksheet ws, int startRow, string name, string[] headers,
        IEnumerable<XLCellValue[]> rows, int[]? money = null, int[]? date = null, int[]? percent = null)
    {
        for (int c = 0; c < headers.Length; c++) ws.Cell(startRow, c + 1).Value = headers[c];

        int r = startRow;
        foreach (var values in rows)
        {
            r++;
            for (int c = 0; c < values.Length; c++) ws.Cell(r, c + 1).Value = values[c];
        }
        if (r == startRow) { r++; ws.Cell(r, 1).Value = "(none)"; }

        var range = ws.Range(startRow, 1, r, headers.Length);
        var table = range.CreateTable(name);
        table.Theme = XLTableTheme.TableStyleMedium2;

        foreach (var c in money ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = MoneyFormat;
        foreach (var c in date ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = "dd-mmm-yyyy";
        foreach (var c in percent ?? []) ws.Range(startRow + 1, c, r, c).Style.NumberFormat.Format = "0.0%";
    }
}
