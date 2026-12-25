using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Members;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Reports;

// Flat, presentation-ready models handed to the PDF / Excel renderers in Infrastructure.
// Renderers never touch the database, which keeps them pure and easy to test.

public sealed record ReportHeader(
    string EventTitle,
    string? Description,
    DateOnly StartDate,
    DateOnly? EndDate,
    EventStatus Status,
    string Currency,
    decimal? Budget,
    DateTimeOffset GeneratedAt,
    string GeneratedBy);

public sealed record ReportExpenseLine(
    DateOnly Date,
    string Title,
    string Category,
    string CategoryColor,
    string PaidBy,
    decimal Amount,
    SplitType SplitType,
    int ParticipantCount,
    string Participants,
    string CurrencyCode,
    decimal OriginalAmount,
    decimal ExchangeRate,
    int ItemCount = 0)
{
    /// <summary>True when the expense was paid in a currency other than the event's.</summary>
    public bool IsForeign(string baseCurrency) => !string.Equals(CurrencyCode, baseCurrency, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One member's share of one expense: the long-format table behind every balance, for audits and pivots.</summary>
public sealed record ReportSplitLine(
    DateOnly Date,
    string Expense,
    string Category,
    string PaidBy,
    string Member,
    SplitType SplitType,
    string SplitDetail,
    string CurrencyCode,
    decimal OriginalShare,
    decimal Share);

/// <summary>A suggested transfer with where the recipient wants to be paid.</summary>
public sealed record ReportPaymentInstruction(
    string FromName,
    string ToName,
    decimal Amount,
    IReadOnlyList<PaymentDetailDto> RecipientDetails);

public sealed record ReportAdvanceLine(
    DateOnly Date,
    string Member,
    string ReceivedBy,
    AdvanceType Type,
    decimal Amount,
    PaymentMethod Method,
    string? Reference);

public sealed record ReportSettlementLine(
    DateOnly? Date,
    string From,
    string To,
    decimal Amount,
    SettlementStatus Status,
    PaymentMethod? Method,
    string? Reference)
{
    /// <summary>True when the payment is confirmed and counts toward balances.</summary>
    public bool IsSettled => Status == SettlementStatus.Confirmed;

    /// <summary>Label for tables: Confirmed, Awaiting confirmation, Disputed or Pending.</summary>
    public string StatusLabel => Status switch
    {
        SettlementStatus.Confirmed => "Confirmed",
        SettlementStatus.Paid => "Awaiting confirmation",
        SettlementStatus.Disputed => "Disputed",
        _ => "Pending",
    };
}

public sealed record EventReportModel(
    ReportHeader Header,
    decimal TotalSpent,
    decimal TotalCollected,
    int MemberCount,
    IReadOnlyList<CategoryTotalDto> Categories,
    IReadOnlyList<BalanceDto> Balances,
    IReadOnlyList<TransferDto> SuggestedTransfers,
    IReadOnlyList<ReportExpenseLine> Expenses,
    IReadOnlyList<ReportAdvanceLine> Advances,
    IReadOnlyList<ReportSettlementLine> Settlements,
    IReadOnlyList<MemberDto> Members,
    EventAnalyticsDto Analytics,
    IReadOnlyList<ReportSplitLine> Splits)
{
    /// <summary>One-sentence spending pace, for the executive summary.</summary>
    public string PaceSummary => BudgetNarrative.Pace(Analytics.BurnRate, Header.Currency);
}

/// <summary>A participant's share of one expense, with a human-readable explanation of how it was derived.</summary>
public sealed record StatementShareLine(
    DateOnly Date,
    string Title,
    string Category,
    string PaidBy,
    decimal ExpenseTotal,
    SplitType SplitType,
    string SplitDetail,
    decimal Share,
    string CurrencyCode,
    decimal OriginalTotal,
    decimal OriginalShare);

public sealed record MemberStatementModel(
    ReportHeader Header,
    MemberDto Member,
    BalanceDto Balance,
    IReadOnlyList<ReportAdvanceLine> AdvancesPaid,
    IReadOnlyList<ReportAdvanceLine> FundsHeld,
    IReadOnlyList<ReportExpenseLine> ExpensesPaid,
    IReadOnlyList<StatementShareLine> Shares,
    IReadOnlyList<ReportSettlementLine> SettlementsPaid,
    IReadOnlyList<ReportSettlementLine> SettlementsReceived,
    IReadOnlyList<TransferDto> PendingTransfers,
    IReadOnlyList<ReportSettlementLine> InFlight,
    IReadOnlyList<ReportPaymentInstruction> HowToPay);

public interface IPdfReportRenderer
{
    byte[] RenderEventSummary(EventReportModel model);
    byte[] RenderMemberStatement(MemberStatementModel model);
}

public interface IExcelReportRenderer
{
    byte[] RenderEventWorkbook(EventReportModel model);
}

internal static class FileNames
{
    public static string Slug(string text)
    {
        var chars = text.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var slug = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length > 60 ? slug[..60] : slug;
    }

    public static FileContent Pdf(byte[] bytes, string name) => new(bytes, "application/pdf", name + ".pdf");

    public static FileContent Xlsx(byte[] bytes, string name) =>
        new(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
}
