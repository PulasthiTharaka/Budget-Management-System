using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Members;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Reports;

public interface IReportService
{
    Task<FileContent> EventSummaryPdfAsync(Guid eventId, CancellationToken ct = default);
    Task<FileContent> EventSummaryExcelAsync(Guid eventId, CancellationToken ct = default);
    Task<FileContent> MemberStatementPdfAsync(Guid eventId, Guid memberId, CancellationToken ct = default);
}

internal sealed class ReportService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    ICurrentUser currentUser,
    TimeProvider clock,
    IPdfReportRenderer pdf,
    IExcelReportRenderer excel) : IReportService
{
    public async Task<FileContent> EventSummaryPdfAsync(Guid eventId, CancellationToken ct = default)
    {
        var model = await BuildEventModelAsync(eventId, ct);
        return FileNames.Pdf(pdf.RenderEventSummary(model), $"{FileNames.Slug(model.Header.EventTitle)}-summary");
    }

    public async Task<FileContent> EventSummaryExcelAsync(Guid eventId, CancellationToken ct = default)
    {
        var model = await BuildEventModelAsync(eventId, ct);
        return FileNames.Xlsx(excel.RenderEventWorkbook(model), $"{FileNames.Slug(model.Header.EventTitle)}-ledger");
    }

    public async Task<FileContent> MemberStatementPdfAsync(Guid eventId, Guid memberId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);

        var member = ledger.Members.FirstOrDefault(m => m.Id == memberId) ?? throw new NotFoundException("Member", memberId);
        var balance = ledger.Balances.FirstOrDefault(b => b.MemberId == memberId)?.ToDto()
                      ?? throw new NotFoundException("Member balance", memberId);

        var shares = ledger.Expenses
            .SelectMany(e => e.Splits.Where(s => s.MemberId == memberId).Select(s => (e, s)))
            .Select(x => new StatementShareLine(
                x.e.ExpenseDate, x.e.Title, x.e.Category?.Name ?? "", ledger.NameOf(x.e.PayerMemberId),
                x.e.TotalAmount, x.e.SplitType, SplitDetail(x.e, x.s), x.s.ShareAmount,
                x.e.CurrencyCode, x.e.OriginalAmount, x.s.OriginalShareAmount))
            .ToList();

        var transfers = ledger.TransferDtos().Where(t => t.FromMemberId == memberId || t.ToMemberId == memberId).ToList();

        // Where to send money: recipients' payment details, only for the transfers this member has to make.
        var payees = ledger.Members.Where(m => transfers.Any(t => t.FromMemberId == memberId && t.ToMemberId == m.Id)).ToList();
        var details = payees.Count == 0 ? [] : await PaymentDetailService.LoadForMembersAsync(db, payees, ct);
        var howToPay = transfers.Where(t => t.FromMemberId == memberId)
            .Select(t => new ReportPaymentInstruction(t.FromName, t.ToName, t.Amount, details.GetValueOrDefault(t.ToMemberId, [])))
            .ToList();

        var model = new MemberStatementModel(
            Header(ctx.Event),
            member.ToDto(),
            balance,
            ledger.Advances.Where(a => a.MemberId == memberId).Select(a => AdvanceLine(a, ledger)).ToList(),
            ledger.Advances.Where(a => a.ReceivedByMemberId == memberId && a.MemberId != memberId).Select(a => AdvanceLine(a, ledger)).ToList(),
            ledger.Expenses.Where(e => e.PayerMemberId == memberId).Select(e => ExpenseLine(e, ledger)).ToList(),
            shares,
            ledger.Settlements.Where(s => s.IsSettled && s.FromMemberId == memberId).Select(s => SettlementLine(s, ledger)).ToList(),
            ledger.Settlements.Where(s => s.IsSettled && s.ToMemberId == memberId).Select(s => SettlementLine(s, ledger)).ToList(),
            transfers,
            ledger.Settlements
                .Where(s => !s.IsSettled && s.Status != SettlementStatus.Pending && (s.FromMemberId == memberId || s.ToMemberId == memberId))
                .Select(s => SettlementLine(s, ledger)).ToList(),
            howToPay);

        return FileNames.Pdf(pdf.RenderMemberStatement(model),
            $"{FileNames.Slug(ctx.Event.Title)}-{FileNames.Slug(member.DisplayName)}-statement");
    }

    private async Task<EventReportModel> BuildEventModelAsync(Guid eventId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireMemberAsync(db, eventId, ct);
        var ledger = await EventLedger.LoadAsync(db, ctx.Event, ct);

        return new EventReportModel(
            Header(ctx.Event),
            ledger.TotalSpent,
            ledger.TotalCollected,
            ledger.Members.Count(m => m.IsActive && !m.IsDeleted),
            EventService.CategoryBreakdown(ledger),
            ledger.BalanceDtos(),
            ledger.TransferDtos(),
            ledger.Expenses.Select(e => ExpenseLine(e, ledger)).ToList(),
            ledger.Advances.Select(a => AdvanceLine(a, ledger)).ToList(),
            ledger.Settlements.Select(s => SettlementLine(s, ledger)).ToList(),
            ledger.Members.Where(m => !m.IsDeleted).OrderByDescending(m => m.Role).ThenBy(m => m.DisplayName).Select(m => m.ToDto()).ToList(),
            await BudgetService.BuildAnalyticsAsync(db, ledger, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), ct),
            ledger.Expenses
                .SelectMany(e => e.Splits.Select(s => new ReportSplitLine(
                    e.ExpenseDate, e.Title, e.Category?.Name ?? "", ledger.NameOf(e.PayerMemberId), ledger.NameOf(s.MemberId),
                    e.SplitType, SplitDetail(e, s), e.CurrencyCode, s.OriginalShareAmount, s.ShareAmount)))
                .OrderBy(s => s.Date).ThenBy(s => s.Expense).ThenBy(s => s.Member, StringComparer.OrdinalIgnoreCase)
                .ToList());
    }

    private ReportHeader Header(Event e) => new(
        e.Title, e.Description, e.StartDate, e.EndDate, e.Status, e.Currency, e.Budget,
        clock.GetLocalNow(), currentUser.Name ?? currentUser.Email ?? "TripFund Pro");

    private static ReportExpenseLine ExpenseLine(Expense e, EventLedger l) => new(
        e.ExpenseDate, e.Title, e.Category?.Name ?? "", e.Category?.Color ?? "#6c757d", l.NameOf(e.PayerMemberId),
        e.TotalAmount, e.SplitType, e.Splits.Count,
        string.Join(", ", e.Splits.Select(s => l.NameOf(s.MemberId)).Order(StringComparer.OrdinalIgnoreCase)),
        e.CurrencyCode, e.OriginalAmount, e.ExchangeRate, e.Items.Count);

    private static ReportAdvanceLine AdvanceLine(Advance a, EventLedger l) => new(
        a.Date, l.NameOf(a.MemberId), l.NameOf(a.ReceivedByMemberId), a.Type, a.Amount, a.PaymentMethod, a.Reference);

    private static ReportSettlementLine SettlementLine(Settlement s, EventLedger l) => new(
        s.SettledDate, l.NameOf(s.FromMemberId), l.NameOf(s.ToMemberId), s.Amount, s.Status, s.PaymentMethod, s.PaymentReference);

    private static string SplitDetail(Expense e, ExpenseSplit s) => e.SplitType switch
    {
        SplitType.Equal => $"Equal ÷ {e.Splits.Count}",
        SplitType.Percentage => $"{s.Percentage:0.##}%",
        SplitType.Shares => $"{s.Units:0.##} of {e.Splits.Sum(x => x.Units ?? 0):0.##} shares",
        SplitType.Itemized => $"Itemized ({e.Items.Count(i => i.MemberIds.Contains(s.MemberId))} of {e.Items.Count} items)",
        _ => "Exact amount",
    };
}
