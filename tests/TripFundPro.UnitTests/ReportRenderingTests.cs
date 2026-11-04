using System.Reflection;
using QuestPDF.Infrastructure;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Members;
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
    public void Event_workbook_renders_as_xlsx()
    {
        var excel = Create<IExcelReportRenderer>("TripFundPro.Infrastructure.Reports.ClosedXmlReportRenderer");
        var bytes = excel.RenderEventWorkbook(SampleModels().Summary);

        Assert.True(bytes.AsSpan().StartsWith("PK"u8)); // xlsx is a zip package
        Save("sample-ledger.xlsx", bytes);
    }

    private static void Save(string name, byte[] bytes)
    {
        var dir = Environment.GetEnvironmentVariable("TRIPFUND_REPORT_OUT");
        if (!string.IsNullOrEmpty(dir)) File.WriteAllBytes(Path.Combine(dir, name), bytes);
    }

    private static (EventReportModel Summary, MemberStatementModel Statement) SampleModels()
    {
        Guid kasun = Guid.CreateVersion7(), nimal = Guid.CreateVersion7(), amali = Guid.CreateVersion7(), sahan = Guid.CreateVersion7();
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
            new(Guid.NewGuid(), "Lodging", "house-door", "#5a3fc0", 30000, 1, 47.4m),
            new(Guid.NewGuid(), "Food & Drinks", "cup-hot", "#e6a817", 12500.50m, 1, 19.8m),
            new(Guid.NewGuid(), "Fuel", "fuel-pump", "#eb6834", 12000, 1, 19.0m),
            new(Guid.NewGuid(), "Activities", "bicycle", "#1d9a8a", 9000, 1, 14.2m),
        };
        var expenses = new List<ReportExpenseLine>
        {
            new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "#5a3fc0", "Kasun Perera", 30000, SplitType.Equal, 4, "Amali Fernando, Kasun Perera, Nimal Silva, Sahan Jayasuriya"),
            new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "#eb6834", "Nimal Silva", 12000, SplitType.Equal, 3, "Amali Fernando, Nimal Silva, Sahan Jayasuriya"),
            new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "#1d9a8a", "Kasun Perera", 9000, SplitType.Percentage, 3, "Amali Fernando, Kasun Perera, Sahan Jayasuriya"),
            new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "#e6a817", "Amali Fernando", 12500.50m, SplitType.Shares, 4, "Amali Fernando, Kasun Perera, Nimal Silva, Sahan Jayasuriya"),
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
            new(new DateOnly(2026, 11, 4), "Sahan Jayasuriya", "Nimal Silva", 5000, true, PaymentMethod.BankTransfer, "TRX-001"),
        };
        var members = new List<MemberDto>
        {
            new(kasun, Guid.Empty, "Kasun Perera", "0771234567", "kasun@example.test", MemberRole.Organizer, true, true, 1),
            new(nimal, Guid.Empty, "Nimal Silva", "0711111111", null, MemberRole.Participant, true, true, 1),
            new(amali, Guid.Empty, "Amali Fernando", null, null, MemberRole.Participant, true, false, 1),
            new(sahan, Guid.Empty, "Sahan Jayasuriya", null, null, MemberRole.Participant, true, false, 1),
        };

        var summary = new EventReportModel(header, 63500.50m, 38000, 4, categories, balances, transfers, expenses, advances, settlements, members);

        var statement = new MemberStatementModel(header, members[3], balances[3],
            [advances[3], advances[4]], [], [],
            [
                new(new DateOnly(2026, 11, 1), "Beach villa (2 nights)", "Lodging", "Kasun Perera", 30000, SplitType.Equal, "Equal ÷ 4", 7500),
                new(new DateOnly(2026, 11, 1), "Fuel (both ways)", "Fuel", "Nimal Silva", 12000, SplitType.Equal, "Equal ÷ 3", 4000),
                new(new DateOnly(2026, 11, 2), "Snorkeling", "Activities", "Kasun Perera", 9000, SplitType.Percentage, "25%", 2250),
                new(new DateOnly(2026, 11, 2), "Seafood dinner", "Food & Drinks", "Amali Fernando", 12500.50m, SplitType.Shares, "1 of 5 shares", 2500.10m),
            ],
            [], [], transfers.Where(t => t.FromMemberId == sahan).ToList());

        return (summary, statement);
    }
}
