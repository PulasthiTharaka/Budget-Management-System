using TripFundPro.Application.Common;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Application.Features.Reports;

namespace TripFundPro.WebUI.Services;

/// <summary>
/// Cookie-authenticated download endpoints for the web UI (receipt viewer, report buttons). Access is checked by
/// the same application services the REST API uses, so a user can only download files of events they belong to.
/// </summary>
internal static class FileEndpoints
{
    public static void MapFileEndpoints(this IEndpointRouteBuilder app)
    {
        var files = app.MapGroup("/files/events/{eventId:guid}").RequireAuthorization();

        files.MapGet("/receipts/{receiptId:guid}", async (Guid eventId, Guid receiptId, bool? download, IReceiptService svc, CancellationToken ct) =>
        {
            try
            {
                var f = await svc.OpenAsync(eventId, receiptId, ct);
                return Results.Stream(f.Content, f.ContentType, download == true ? f.FileName : null, enableRangeProcessing: true);
            }
            catch (NotFoundException)
            {
                return Results.NotFound();
            }
        });

        files.MapGet("/reports/summary.pdf", (Guid eventId, IReportService svc, CancellationToken ct) =>
            Send(() => svc.EventSummaryPdfAsync(eventId, ct)));

        files.MapGet("/reports/summary.xlsx", (Guid eventId, IReportService svc, CancellationToken ct) =>
            Send(() => svc.EventSummaryExcelAsync(eventId, ct)));

        files.MapGet("/reports/members/{memberId:guid}/statement.pdf", (Guid eventId, Guid memberId, IReportService svc, CancellationToken ct) =>
            Send(() => svc.MemberStatementPdfAsync(eventId, memberId, ct)));

        // Payout QR codes: visible to the owner and to people who share an event with them; everyone else gets 404.
        app.MapGet("/files/payment-details/{detailId:guid}/qr", async (Guid detailId, IPaymentDetailService svc, CancellationToken ct) =>
        {
            try
            {
                var f = await svc.OpenQrCodeAsync(detailId, ct);
                return Results.Stream(f.Content, f.ContentType);
            }
            catch (NotFoundException)
            {
                return Results.NotFound();
            }
        }).RequireAuthorization();
    }

    private static async Task<IResult> Send(Func<Task<FileContent>> generate)
    {
        try
        {
            var f = await generate();
            // PDFs open inline in a new tab; Excel downloads.
            return f.ContentType == "application/pdf"
                ? Results.File(f.Content, f.ContentType)
                : Results.File(f.Content, f.ContentType, f.FileName);
        }
        catch (NotFoundException)
        {
            return Results.NotFound();
        }
    }
}
