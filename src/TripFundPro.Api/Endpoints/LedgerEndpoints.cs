using Microsoft.AspNetCore.Mvc;
using TripFundPro.Application.Features.Advances;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Api.Endpoints;

internal static class LedgerEndpoints
{
    public static void MapLedgerEndpoints(this RouteGroupBuilder api)
    {
        MapAdvances(api.MapGroup("/events/{eventId:guid}/advances").WithTags("Advances"));
        MapExpenses(api.MapGroup("/events/{eventId:guid}/expenses").WithTags("Expenses"));
        MapReceipts(api.MapGroup("/events/{eventId:guid}/receipts").WithTags("Receipts"));
        MapSettlements(api.MapGroup("/events/{eventId:guid}").WithTags("Settlements"));
        MapReports(api.MapGroup("/events/{eventId:guid}/reports").WithTags("Reports"));
    }

    private static void MapAdvances(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Guid eventId, IAdvanceService svc, CancellationToken ct) => TypedResults.Ok(await svc.ListAsync(eventId, ct)))
            .WithSummary("List advances");
        g.MapGet("/{advanceId:guid}", async (Guid eventId, Guid advanceId, IAdvanceService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAsync(eventId, advanceId, ct)))
            .WithSummary("Get an advance");
        g.MapPost("/", async (Guid eventId, SaveAdvanceRequest request, IAdvanceService svc, CancellationToken ct) =>
            {
                var a = await svc.CreateAsync(eventId, request, ct);
                return TypedResults.Created($"/api/events/{eventId}/advances/{a.Id}", a);
            })
            .WithSummary("Record an advance / fund collection (organizer)")
            .WithDescription("`receivedByMemberId` is who holds the cash (defaults to the caller). Use `type: Refund` to return money.");
        g.MapPut("/{advanceId:guid}", async (Guid eventId, Guid advanceId, SaveAdvanceRequest request, IAdvanceService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.UpdateAsync(eventId, advanceId, request, ct)))
            .WithSummary("Update an advance (organizer)");
        g.MapDelete("/{advanceId:guid}", async (Guid eventId, Guid advanceId, IAdvanceService svc, CancellationToken ct) =>
            {
                await svc.DeleteAsync(eventId, advanceId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Delete an advance (organizer)");
    }

    private static void MapExpenses(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Guid eventId, [AsParameters] ExpenseQuery query, IExpenseService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListAsync(eventId, query, ct)))
            .WithSummary("List expenses (filter + paging)");
        g.MapGet("/{expenseId:guid}", async (Guid eventId, Guid expenseId, IExpenseService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAsync(eventId, expenseId, ct)))
            .WithSummary("Get an expense with its split and receipts");
        g.MapPost("/", async (Guid eventId, SaveExpenseRequest request, IExpenseService svc, CancellationToken ct) =>
            {
                var e = await svc.CreateAsync(eventId, request, ct);
                return TypedResults.Created($"/api/events/{eventId}/expenses/{e.Id}", e);
            })
            .WithSummary("Record an expense")
            .WithDescription("""
                Split types:
                * `Equal` – `splits` lists the participants (empty = all active members).
                * `Exact` – each split has `amount`; must total `totalAmount`.
                * `Percentage` – each split has `percentage`; must total 100.
                * `Shares` – each split has `units` (weights).
                * `Itemized` – `items[]` (name, amount, memberIds); tax, tip or discount is spread in proportion.
                Foreign currency: set `currencyCode` and `exchangeRate` (event-currency units per one unit); `totalAmount`
                and split amounts are then in that currency, and the response's `totalAmount` is the converted base amount.
                Participants may only record expenses they paid themselves.
                """);
        g.MapPut("/{expenseId:guid}", async (Guid eventId, Guid expenseId, SaveExpenseRequest request, IExpenseService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.UpdateAsync(eventId, expenseId, request, ct)))
            .WithSummary("Update an expense");
        g.MapDelete("/{expenseId:guid}", async (Guid eventId, Guid expenseId, IExpenseService svc, CancellationToken ct) =>
            {
                await svc.DeleteAsync(eventId, expenseId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Delete an expense");
    }

    private static void MapReceipts(RouteGroupBuilder g)
    {
        g.MapPost("/", async (Guid eventId, [FromForm] ReceiptTarget target, [FromForm] Guid targetId, IFormFile file,
                [FromForm] Guid? id, IReceiptService svc, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                var receipt = await svc.UploadAsync(eventId,
                    new UploadReceiptRequest(target, targetId, file.FileName, file.ContentType, file.Length, stream, id), ct);
                return TypedResults.Created($"/api/events/{eventId}/receipts/{receipt.Id}", receipt);
            })
            .DisableAntiforgery() // bearer-token API: no ambient cookies, so no CSRF exposure
            .WithMetadata(new RequestSizeLimitAttribute(11 * 1024 * 1024))
            .WithSummary("Upload a receipt (multipart/form-data)")
            .WithDescription("Fields: `target` (Expense|Advance|Settlement), `targetId`, `file` (JPEG/PNG/WEBP/HEIC/PDF, max 10 MB), optional `id`.");

        g.MapGet("/{receiptId:guid}", async (Guid eventId, Guid receiptId, bool? download, IReceiptService svc, CancellationToken ct) =>
            {
                var file = await svc.OpenAsync(eventId, receiptId, ct);
                return TypedResults.Stream(file.Content, file.ContentType, download == true ? file.FileName : null, enableRangeProcessing: true);
            })
            .WithSummary("Download / view a receipt file");

        g.MapDelete("/{receiptId:guid}", async (Guid eventId, Guid receiptId, IReceiptService svc, CancellationToken ct) =>
            {
                await svc.DeleteAsync(eventId, receiptId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Remove a receipt");
    }

    private static void MapSettlements(RouteGroupBuilder g)
    {
        g.MapGet("/balances", async (Guid eventId, ISettlementService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetBalanceSheetAsync(eventId, ct)))
            .WithSummary("Balance sheet + minimal settlement plan")
            .WithDescription("Net > 0 means the member gets money back; < 0 means they owe. `suggestedTransfers` is the fewest-transfers plan.");
        g.MapGet("/settlements", async (Guid eventId, ISettlementService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListAsync(eventId, ct)))
            .WithSummary("List recorded settlements");
        g.MapPost("/settlements", async (Guid eventId, RecordSettlementRequest request, ISettlementService svc, CancellationToken ct) =>
            {
                var s = await svc.RecordAsync(eventId, request, ct);
                return TypedResults.Created($"/api/events/{eventId}/settlements/{s.Id}", s);
            })
            .WithSummary("Record a settlement payment")
            .WithDescription("Use `isSettled: false` for a planned payment. A sent payment recorded by the payer waits for the recipient to confirm it.");
        g.MapPost("/settlements/{settlementId:guid}/mark-paid", async (Guid eventId, Guid settlementId, MarkSettlementPaidRequest request,
                ISettlementService svc, CancellationToken ct) => TypedResults.Ok(await svc.MarkPaidAsync(eventId, settlementId, request, ct)))
            .WithSummary("Mark a payment as paid")
            .WithDescription("Called by the payer, the payment waits for the recipient to confirm it. Called by the recipient or an organizer, it is confirmed at once.");
        g.MapPost("/settlements/{settlementId:guid}/confirm", async (Guid eventId, Guid settlementId, ConfirmSettlementRequest? request,
                ISettlementService svc, CancellationToken ct) => TypedResults.Ok(await svc.ConfirmAsync(eventId, settlementId, request ?? new(), ct)))
            .WithSummary("Confirm receipt of a payment (recipient or organizer)")
            .WithDescription("Only confirmed payments change balances.");
        g.MapPost("/settlements/{settlementId:guid}/dispute", async (Guid eventId, Guid settlementId, DisputeSettlementRequest request,
                ISettlementService svc, CancellationToken ct) => TypedResults.Ok(await svc.DisputeAsync(eventId, settlementId, request, ct)))
            .WithSummary("Dispute a payment that did not arrive (recipient or organizer)");
        g.MapPost("/settlements/{settlementId:guid}/revoke-confirmation", async (Guid eventId, Guid settlementId, ConfirmSettlementRequest? request,
                ISettlementService svc, CancellationToken ct) => TypedResults.Ok(await svc.RevokeConfirmationAsync(eventId, settlementId, request ?? new(), ct)))
            .WithSummary("Un-confirm a payment (organizer)");
        g.MapGet("/settle-up", async (Guid eventId, ISettlementService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetSettleUpAsync(eventId, ct)))
            .WithSummary("Who pays whom: suggested transfers with the recipients' payment details and payments in flight");
        g.MapDelete("/settlements/{settlementId:guid}", async (Guid eventId, Guid settlementId, ISettlementService svc, CancellationToken ct) =>
            {
                await svc.DeleteAsync(eventId, settlementId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Delete a settlement");
    }

    private static void MapReports(RouteGroupBuilder g)
    {
        g.MapGet("/summary.pdf", async (Guid eventId, IReportService svc, CancellationToken ct) =>
            {
                var f = await svc.EventSummaryPdfAsync(eventId, ct);
                return TypedResults.File(f.Content, f.ContentType, f.FileName);
            })
            .WithSummary("Executive financial summary (PDF)")
            .WithDescription("Page 1: KPIs, spending pace, category donut, daily trend, category budgets, contribution vs consumption. " +
                             "Page 2: balances, who pays whom, payment status, foreign-currency totals. Then the full ledgers.");
        g.MapGet("/summary.xlsx", async (Guid eventId, IReportService svc, CancellationToken ct) =>
            {
                var f = await svc.EventSummaryExcelAsync(eventId, ct);
                return TypedResults.File(f.Content, f.ContentType, f.FileName);
            })
            .WithSummary("Full ledger workbook (Excel)")
            .WithDescription("Sheets: Summary (KPIs, category budgets, currencies), Balances (+ transfers, payment status), " +
                             "Daily spend, Expenses (with original currency and rate), Splits (one row per member per expense), " +
                             "Advances, Settlements, Members. Every sheet is a filterable Excel table with totals.");
        g.MapGet("/members/{memberId:guid}/statement.pdf", async (Guid eventId, Guid memberId, IReportService svc, CancellationToken ct) =>
            {
                var f = await svc.MemberStatementPdfAsync(eventId, memberId, ct);
                return TypedResults.File(f.Content, f.ContentType, f.FileName);
            })
            .WithSummary("Individual member statement (PDF)")
            .WithDescription("Balance derivation, what to pay to whom with the recipients' payment details, unconfirmed payments, " +
                             "and the member's share of every expense (original currency shown for foreign expenses).");
    }
}
