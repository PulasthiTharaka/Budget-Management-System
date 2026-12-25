using System.Reflection;
using ClosedXML.Excel;
using QuestPDF.Infrastructure;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Members;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;

namespace TripFundPro.UnitTests;

/// <summary>
/// Renders both PDF reports and the Excel workbook from a sample model. Set TRIPFUND_REPORT_OUT to a folder to keep
/// the generated files for a visual check.
/// </summary>
public class ReportRenderingTests
{
    private static readonly Assembly Infra = typeof(TripFundPro.Infrastructure.DependencyInjection).Assembly;

    static ReportRenderingTests() => QuestPDF.Settings.License = LicenseType.Community;

    private static T Create<T>(string typeName) => (T)Activator.CreateInstance(Infra.GetType(typeName, throwOnError: true)!)!;

    [Fact]
    public void Event_summary_and_statement_render_as_pdf()
    {
        var pdf = Create<IPdfReportRenderer>("TripFundPro.Infrastructure.Reports.QuestPdfReportRenderer");
        var (summary, statement) = SampleModels();

        var summaryBytes = pdf.RenderEventSummary(summary);
        var statementBytes = pdf.RenderMemberStatement(statement);

        Assert.True(summaryBytes.AsSpan().StartsWith("%PDF-"u8));
        Assert.True(statementBytes.AsSpan().StartsWith("%PDF-"u8));
        Save("sample-summary.pdf", summaryBytes);
        Save("sample-statement.pdf", statementBytes);
    }

    [Fact]
    public void Empty_event_renders_without_charts_or_ledgers()
    {
        var pdf = Create<IPdfReportRenderer>("TripFundPro.Infrastructure.Reports.QuestPdfReportRenderer");
        var excel = Create<IExcelReportRenderer>("TripFundPro.Infrastructure.Reports.ClosedXmlReportRenderer");
        var (full, _) = SampleModels();
        var empty = full with
        {
            Header = full.Header with { Budget = null, EndDate = null },
            TotalSpent = 0, TotalCollected = 0, Categories = [], Balances = [], SuggestedTransfers = [], Expenses = [],
            Advances = [], Settlements = [], Splits = [],
            Analytics = full.Analytics with
            {
                BurnRate = new BurnRateDto(0, 0, 0, null, null, null, null, null, null, true),
                DailySpend = [],
                Budgets = new BudgetOverviewDto(Guid.Empty, "LKR", null, 0, null, null, 0, []),
                Members = [],
                ForeignCurrencies = [],
            },
        };

        Assert.True(pdf.RenderEventSummary(empty).AsSpan().StartsWith("%PDF-"u8));
        Assert.True(excel.RenderEventWorkbook(empty).AsSpan().StartsWith("PK"u8));
    }

    [Fact]
    public void Event_workbook_has_summary_ledgers_and_totals()
    {
        var excel = Create<IExcelReportRenderer>("TripFundPro.Infrastructure.Reports.ClosedXmlReportRenderer");
        var (model, _) = SampleModels();
        var bytes = excel.RenderEventWorkbook(model);

        Assert.True(bytes.AsSpan().StartsWith("PK"u8)); // xlsx is a zip package
        Save("sample-ledger.xlsx", bytes);

        using var wb = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(["Summary", "Balances", "Daily spend", "Expenses", "Splits", "Advances", "Settlements", "Members"],
            wb.Worksheets.Select(w => w.Name));

        var expenses = wb.Worksheet("Expenses").Table("Expenses");
        Assert.True(expenses.ShowTotalsRow);
        Assert.Equal(model.Expenses.Count, expenses.DataRange.RowCount());
        var usd = expenses.DataRange.Rows().Single(r => r.Field("Currency").GetString() == "USD");
        Assert.Equal(30m, usd.Field("Original amount").GetValue<decimal>());
        Assert.Equal(9000m, usd.Field("Amount (LKR)").GetValue<decimal>());

        Assert.Equal(model.Splits.Count, wb.Worksheet("Splits").Table("Splits").DataRange.RowCount());
        Assert.Equal(model.Analytics.DailySpend.Count, wb.Worksheet("Daily spend").Table("DailySpend").DataRange.RowCount());

        var caps = wb.Worksheet("Summary").Table("CategoryBudgets");
        var lodging = caps.DataRange.Rows().Single(r => r.Field("Category").GetString() == "Lodging");
        Assert.Equal("Over / at risk", lodging.Field("Status").GetString());
    }

    [Fact]
    public void Splits_add_up_to_the_expense_totals()
    {
        var (model, _) = SampleModels();
        Assert.Equal(model.Expenses.Sum(e => e.Amount), model.Splits.Sum(s => s.Share));
    }

    private static void Save(string name, byte[] bytes)
    {
        var dir = Environment.GetEnvironmentVariable("TRIPFUND_REPORT_OUT");
        if (!string.IsNullOrEmpty(dir)) File.WriteAllBytes(Path.Combine(dir, name), bytes);
    }

    private static (EventReportModel Summary, MemberStatementModel Statement) SampleModels()
    {
        Guid kasun = Guid.CreateVersion7(), nimal = Guid.CreateVersion7(), amali = Guid.CreateVersion7(), sahan = Guid.CreateVersion7();
        Guid lodgingId = Guid.NewGuid(), foodId = Guid.NewGuid(), fuelId = Guid.NewGuid(), activitiesId = Guid.NewGuid();
        var header = new ReportHeader("Matara Annual Trip 2026", "Three days by the beach", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 3),
            EventStatus.Settling, "LKR", 60000m, DateTimeOffset.Now, "Kasun");

        var balances = new List<BalanceDto>
        {
            new(kasun, "Kasun Perera", true, 10000, 38000, 39000, 15300.10m, 0, 0, 49000, 53300.10m, -4300.10m),
            new(nimal, "Nimal Silva", true, 10000, 0, 12000, 12500.20m, 0, 0, 22000, 12500.20m, 9499.80m),
            new(amali, "Amali Fernando", true, 10000, 0, 12500.50m, 13750.10m, 0, 0, 22500.50m, 13750.10m, 8750.40m),
            new(sahan, "Sahan Jayasuriya", true, 8000, 0, 0, 21950.10m, 0, 0, 8000, 21950.10m, -13950.10m),
        };
        var transfers = new List<TransferDto>
        {
            new(sahan, "Sahan Jayasuriya", nimal, "Nimal Silva", 9499.80m),
            new(sahan, "Sahan Jayasuriya", amali, "Amali Fernando", 4450.30m),
            new(kasun, "Kasun Perera", amali, "Amali Fernando", 4300.10m),
        };
        var categories = new List<CategoryTotalDto>
        {
            new(lodgingId, "Lodging", "house-door", "#5a3fc0", 30000, 1, 47.2m),
            new(foodId, "Food & Drinks", "cup-hot", "#e6a817", 12500.50m, 1, 19.7m),
            new(fuelId, "Fuel", "fuel-pump", "#eb6834", 12000, 1, 18.9m),
            new(activitiesId, "Activities", "bicycle", "#1d9a8a", 9000, 1, 14.2m),
        };
        const string all = "Amali Fernando, Kasun Perera, Nimal Silva, Sahan Jayasuriya";
        var expenses = new List<ReportExpenseLine>
        {
            new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "#5a3fc0", "Kasun Perera", 30000, SplitType.Equal, 4, all, "LKR", 30000, 1),
            new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "#eb6834", "Nimal Silva", 12000, SplitType.Equal, 3, "Amali Fernando, Nimal Silva, Sahan Jayasuriya", "LKR", 12000, 1),
            new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "#1d9a8a", "Kasun Perera", 9000, SplitType.Percentage, 3, "Amali Fernando, Kasun Perera, Sahan Jayasuriya", "USD", 30, 300),
            new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "#e6a817", "Amali Fernando", 12500.50m, SplitType.Itemized, 4, all, "LKR", 12500.50m, 1, ItemCount: 6),
        };
        var splits = new List<ReportSplitLine>
        {
            new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "Kasun Perera", "Amali Fernando", SplitType.Equal, "Equal ÷ 4", "LKR", 7500, 7500),
            new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "Kasun Perera", "Kasun Perera", SplitType.Equal, "Equal ÷ 4", "LKR", 7500, 7500),
            new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "Kasun Perera", "Nimal Silva", SplitType.Equal, "Equal ÷ 4", "LKR", 7500, 7500),
            new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "Kasun Perera", "Sahan Jayasuriya", SplitType.Equal, "Equal ÷ 4", "LKR", 7500, 7500),
            new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "Nimal Silva", "Amali Fernando", SplitType.Equal, "Equal ÷ 3", "LKR", 4000, 4000),
            new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "Nimal Silva", "Nimal Silva", SplitType.Equal, "Equal ÷ 3", "LKR", 4000, 4000),
            new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "Nimal Silva", "Sahan Jayasuriya", SplitType.Equal, "Equal ÷ 3", "LKR", 4000, 4000),
            new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "Kasun Perera", "Amali Fernando", SplitType.Percentage, "50%", "USD", 15, 4500),
            new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "Kasun Perera", "Kasun Perera", SplitType.Percentage, "25%", "USD", 7.5m, 2250),
            new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "Kasun Perera", "Sahan Jayasuriya", SplitType.Percentage, "25%", "USD", 7.5m, 2250),
            new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "Amali Fernando", "Amali Fernando", SplitType.Itemized, "Itemized (2 of 6 items)", "LKR", 2250.10m, 2250.10m),
            new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "Amali Fernando", "Kasun Perera", SplitType.Itemized, "Itemized (3 of 6 items)", "LKR", 5550.20m, 5550.20m),
            new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "Amali Fernando", "Nimal Silva", SplitType.Itemized, "Itemized (2 of 6 items)", "LKR", 2200.10m, 2200.10m),
            new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "Amali Fernando", "Sahan Jayasuriya", SplitType.Itemized, "Itemized (2 of 6 items)", "LKR", 2500.10m, 2500.10m),
        };
        var advances = new List<ReportAdvanceLine>
        {
            new(new DateOnly(2026, 10, 20), "Kasun Perera", "Kasun Perera", AdvanceType.Contribution, 10000, PaymentMethod.Cash, null),
            new(new DateOnly(2026, 10, 20), "Nimal Silva", "Kasun Perera", AdvanceType.Contribution, 10000, PaymentMethod.BankTransfer, "BOC-5521"),
            new(new DateOnly(2026, 10, 20), "Amali Fernando", "Kasun Perera", AdvanceType.Contribution, 10000, PaymentMethod.BankTransfer, "SAMP-118"),
            new(new DateOnly(2026, 10, 20), "Sahan Jayasuriya", "Kasun Perera", AdvanceType.Contribution, 10000, PaymentMethod.Cash, null),
            new(new DateOnly(2026, 10, 25), "Sahan Jayasuriya", "Kasun Perera", AdvanceType.Refund, 2000, PaymentMethod.Cash, null),
        };
        var settlements = new List<ReportSettlementLine>
        {
            new(new DateOnly(2026, 11, 4), "Sahan Jayasuriya", "Nimal Silva", 5000, SettlementStatus.Paid, PaymentMethod.BankTransfer, "TRX-001"),
            new(new DateOnly(2026, 11, 4), "Kasun Perera", "Amali Fernando", 1000, SettlementStatus.Disputed, PaymentMethod.Cash, null),
            new(null, "Sahan Jayasuriya", "Amali Fernando", 4450.30m, SettlementStatus.Pending, null, null),
        };
        var members = new List<MemberDto>
        {
            new(kasun, Guid.Empty, "Kasun Perera", "0771234567", "kasun@example.test", MemberRole.Organizer, true, true, 1),
            new(nimal, Guid.Empty, "Nimal Silva", "0711111111", null, MemberRole.Participant, true, true, 1),
            new(amali, Guid.Empty, "Amali Fernando", null, null, MemberRole.Participant, true, false, 1),
            new(sahan, Guid.Empty, "Sahan Jayasuriya", null, null, MemberRole.Participant, true, false, 1),
        };

        var budgets = new BudgetOverviewDto(Guid.Empty, "LKR", 60000, 63500.50m, 105.8m, BudgetHealth.Critical, 55000,
        [
            new(lodgingId, "Lodging", "house-door", "#5a3fc0", 30000, 1, 28000, -2000, 107.1m, BudgetHealth.Critical, Guid.NewGuid(), 1),
            new(foodId, "Food & Drinks", "cup-hot", "#e6a817", 12500.50m, 1, 15000, 2499.50m, 83.3m, BudgetHealth.Warning, Guid.NewGuid(), 1),
            new(activitiesId, "Activities", "bicycle", "#1d9a8a", 9000, 1, 12000, 3000, 75m, BudgetHealth.Warning, Guid.NewGuid(), 1),
            new(fuelId, "Fuel", "fuel-pump", "#eb6834", 12000, 1, null, null, null, null, null, null),
        ]);
        var analytics = new EventAnalyticsDto(Guid.Empty, "LKR", new DateOnly(2026, 11, 5),
            new BurnRateDto(3, 63500.50m, 21166.83m, 60000, -3500.50m, 0, new DateOnly(2026, 11, 5), 0, 63500.50m, false),
            [
                new(new DateOnly(2026, 11, 1), 42000, 42000),
                new(new DateOnly(2026, 11, 2), 21500.50m, 63500.50m),
                new(new DateOnly(2026, 11, 3), 0, 63500.50m),
            ],
            budgets,
            [
                new(sahan, "Sahan Jayasuriya", true, 8000, 21950.10m, -13950.10m),
                new(kasun, "Kasun Perera", true, 11000, 15300.10m, -4300.10m),
                new(amali, "Amali Fernando", true, 22500.50m, 13750.10m, 8750.40m),
                new(nimal, "Nimal Silva", true, 22000, 12500.20m, 9499.80m),
            ],
            [new("USD", 30, 9000, 1)]);

        var summary = new EventReportModel(header, 63500.50m, 38000, 4, categories, balances, transfers, expenses, advances,
            settlements, members, analytics, splits);

        var nimalBank = new PaymentDetailDto(Guid.NewGuid(), PaymentDetailType.BankAccount, "BOC savings", "N. Silva", "8001234567",
            "Bank of Ceylon", "Matara", "Use the trip name as the reference", true, true, null, 1);
        var amaliUpi = new PaymentDetailDto(Guid.NewGuid(), PaymentDetailType.Upi, "UPI", null, "amali@okbank",
            null, null, null, false, false, amali, 1);

        var statement = new MemberStatementModel(header, members[3], balances[3],
            [advances[3], advances[4]], [], [],
            [
                new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "Kasun Perera", 30000, SplitType.Equal, "Equal ÷ 4", 7500, "LKR", 30000, 7500),
                new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "Nimal Silva", 12000, SplitType.Equal, "Equal ÷ 3", 4000, "LKR", 12000, 4000),
                new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "Kasun Perera", 9000, SplitType.Percentage, "25%", 2250, "USD", 30, 7.5m),
                new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "Amali Fernando", 12500.50m, SplitType.Itemized, "Itemized (2 of 6 items)", 2500.10m, "LKR", 12500.50m, 2500.10m),
            ],
            [], [], transfers.Where(t => t.FromMemberId == sahan).ToList(),
            [settlements[0]],
            [
                new("Sahan Jayasuriya", "Nimal Silva", 9499.80m, [nimalBank]),
                new("Sahan Jayasuriya", "Amali Fernando", 4450.30m, [amaliUpi]),
            ]);

        return (summary, statement);
    }
}

public class BudgetNarrativeTests
{
    [Fact]
    public void Nothing_spent() =>
        Assert.Equal("No spending recorded yet.", BudgetNarrative.Pace(new BurnRateDto(2, 0, 0, 50000, 50000, null, null, 3, 0, true), "LKR"));

    [Fact]
    public void Over_budget() =>
        Assert.Equal("Over budget by LKR 3,500.50 (LKR 21,166.83 a day over 3 days).",
            BudgetNarrative.Pace(new BurnRateDto(3, 63500.50m, 21166.83m, 60000, -3500.50m, 0, null, 0, 63500.50m, false), "LKR"));

    [Fact]
    public void On_track() =>
        Assert.Equal("On track: at LKR 10,000.00 a day over 3 days, spending should end around LKR 70,000.00, LKR 30,000.00 under budget.",
            BudgetNarrative.Pace(new BurnRateDto(3, 30000, 10000, 100000, 70000, 7, new DateOnly(2026, 12, 20), 4, 70000, true), "LKR"));

    [Fact]
    public void Runs_out_before_the_end() =>
        Assert.Equal("At LKR 10,000.00 a day over 3 days the budget runs out on 15 Dec, 2 days before the end; projected total LKR 70,000.00 (LKR 20,000.00 over).",
            BudgetNarrative.Pace(new BurnRateDto(3, 30000, 10000, 50000, 20000, 2, new DateOnly(2026, 12, 15), 4, 70000, false), "LKR"));

    [Fact]
    public void Finished_under_budget() =>
        Assert.Equal("Finished LKR 20,000.00 under budget, at LKR 16,000.00 a day over 5 days.",
            BudgetNarrative.Pace(new BurnRateDto(5, 80000, 16000, 100000, 20000, 1.2m, null, 0, 80000, true), "LKR"));

    [Fact]
    public void Open_ended_without_budget() =>
        Assert.Equal("Spent USD 300.00 at USD 100.00 a day over 3 days. No budget is set.",
            BudgetNarrative.Pace(new BurnRateDto(3, 300, 100, null, null, null, null, null, null, true), "USD"));

    [Fact]
    public void Open_ended_with_budget_shows_runway() =>
        Assert.Equal("At LKR 100.00 a day over 1 day the remaining LKR 900.00 lasts about 9 more days (until 22 Dec).",
            BudgetNarrative.Pace(new BurnRateDto(1, 100, 100, 1000, 900, 9, new DateOnly(2026, 12, 22), null, null, true), "LKR"));
}
