using Microsoft.AspNetCore.Mvc;
using TripFundPro.Application.Features.Activity;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Sharing;

namespace TripFundPro.Api.Endpoints;

/// <summary>Budgets, analytics, activity feed, payment details and share links.</summary>
internal static class InsightEndpoints
{
    public static void MapInsightEndpoints(this RouteGroupBuilder api)
    {
        MapBudgets(api.MapGroup("/events/{eventId:guid}").WithTags("Budgets & analytics"));
        MapActivity(api.MapGroup("/events/{eventId:guid}/activity").WithTags("Activity"));
        MapPaymentDetails(api);
        MapShareLinks(api.MapGroup("/events/{eventId:guid}/share-links").WithTags("Share links"));
        MapPublic(api.MapGroup("/public").WithTags("Public"));
    }

    private static void MapBudgets(RouteGroupBuilder g)
    {
        g.MapGet("/budgets", async (Guid eventId, IBudgetService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetOverviewAsync(eventId, ct)))
            .WithSummary("Spending against the overall and per-category budgets")
            .WithDescription("`health` is Healthy (< 75 %), Warning (75–95 %) or Critical (> 95 %). Uncapped categories show spending only.");
        g.MapPut("/budgets/{categoryId:guid}", async (Guid eventId, Guid categoryId, SetCategoryBudgetRequest request,
                IBudgetService svc, CancellationToken ct) => TypedResults.Ok(await svc.SetCategoryBudgetAsync(eventId, categoryId, request, ct)))
            .WithSummary("Set a category budget (organizer)")
            .WithDescription("Creates or updates the cap. Send `rowVersion` when updating; `id` makes an offline create idempotent.");
        g.MapDelete("/budgets/{categoryId:guid}", async (Guid eventId, Guid categoryId, IBudgetService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.RemoveCategoryBudgetAsync(eventId, categoryId, ct)))
            .WithSummary("Remove a category budget (organizer)");
        g.MapGet("/analytics", async (Guid eventId, IBudgetService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAnalyticsAsync(eventId, ct)))
            .WithSummary("Burn rate, daily spend trend, budgets and contribution vs consumption per member");
    }

    private static void MapActivity(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Guid eventId, long? before, int? pageSize, IActivityService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListAsync(eventId, new ActivityQuery(before, pageSize ?? 30), ct)))
            .WithSummary("Human-readable activity feed, newest first")
            .WithDescription("Page backwards by passing the previous response's `nextBefore` as `before`.");
    }

    private static void MapPaymentDetails(RouteGroupBuilder api)
    {
        var mine = api.MapGroup("/me/payment-details").WithTags("Payment details");
        mine.MapGet("/", async (IPaymentDetailService svc, CancellationToken ct) => TypedResults.Ok(await svc.ListMineAsync(ct)))
            .WithSummary("My payment details");
        mine.MapPost("/", async (SavePaymentDetailRequest request, IPaymentDetailService svc, CancellationToken ct) =>
            {
                var d = await svc.SaveMineAsync(null, request, ct);
                return TypedResults.Created($"/api/me/payment-details/{d.Id}", d);
            })
            .WithSummary("Add a payment detail (bank account, IBAN, UPI id, wallet)")
            .WithDescription("IBANs are checked with the mod-97 checksum; UPI ids must look like name@bank. Shown only to people who share an event with you.");
        mine.MapPut("/{detailId:guid}", async (Guid detailId, SavePaymentDetailRequest request, IPaymentDetailService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.SaveMineAsync(detailId, request, ct)))
            .WithSummary("Update a payment detail");
        mine.MapDelete("/{detailId:guid}", async (Guid detailId, IPaymentDetailService svc, CancellationToken ct) =>
            {
                await svc.DeleteMineAsync(detailId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Delete a payment detail");

        var qr = api.MapGroup("/payment-details/{detailId:guid}/qr").WithTags("Payment details");
        qr.MapPost("/", async (Guid detailId, IFormFile file, IPaymentDetailService svc, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                return TypedResults.Ok(await svc.UploadQrCodeAsync(detailId, new UploadQrCodeRequest(file.ContentType, file.Length, stream), ct));
            })
            .DisableAntiforgery() // bearer-token API: no ambient cookies, so no CSRF exposure
            .WithMetadata(new RequestSizeLimitAttribute(3 * 1024 * 1024))
            .WithSummary("Upload a QR code image (multipart, field `file`, PNG/JPEG/WEBP, max 2 MB)");
        qr.MapGet("/", async (Guid detailId, IPaymentDetailService svc, CancellationToken ct) =>
            {
                var f = await svc.OpenQrCodeAsync(detailId, ct);
                return TypedResults.Stream(f.Content, f.ContentType);
            })
            .WithSummary("Download a QR code image (owner or co-members)");

        var evt = api.MapGroup("/events/{eventId:guid}").WithTags("Payment details");
        evt.MapGet("/payment-details", async (Guid eventId, IPaymentDetailService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListForEventAsync(eventId, ct)))
            .WithSummary("How each member of the event can be paid");
        evt.MapPost("/members/{memberId:guid}/payment-details", async (Guid eventId, Guid memberId, SavePaymentDetailRequest request,
                IPaymentDetailService svc, CancellationToken ct) =>
            {
                var d = await svc.SaveForMemberAsync(eventId, memberId, null, request, ct);
                return TypedResults.Created($"/api/events/{eventId}/members/{memberId}/payment-details/{d.Id}", d);
            })
            .WithSummary("Add payment details for a member without an account (organizer)");
        evt.MapPut("/members/{memberId:guid}/payment-details/{detailId:guid}", async (Guid eventId, Guid memberId, Guid detailId,
                SavePaymentDetailRequest request, IPaymentDetailService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.SaveForMemberAsync(eventId, memberId, detailId, request, ct)))
            .WithSummary("Update payment details of a member without an account (organizer)");
        evt.MapDelete("/members/{memberId:guid}/payment-details/{detailId:guid}", async (Guid eventId, Guid memberId, Guid detailId,
                IPaymentDetailService svc, CancellationToken ct) =>
            {
                await svc.DeleteForMemberAsync(eventId, memberId, detailId, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Delete payment details of a member without an account (organizer)");
    }

    private static void MapShareLinks(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Guid eventId, IShareLinkService svc, CancellationToken ct) => TypedResults.Ok(await svc.ListAsync(eventId, ct)))
            .WithSummary("List share links (organizer)");
        g.MapPost("/", async (Guid eventId, CreateShareLinkRequest request, IShareLinkService svc, CancellationToken ct) =>
            {
                var created = await svc.CreateAsync(eventId, request, ct);
                return TypedResults.Created($"/api/events/{eventId}/share-links/{created.Link.Id}", created);
            })
            .WithSummary("Create a read-only public link (organizer)")
            .WithDescription("The `token` is returned only now. The public view is `GET /api/public/events/{token}`; the web app serves it at `/s/{token}`.");
        g.MapPost("/{linkId:guid}/revoke", async (Guid eventId, Guid linkId, IShareLinkService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.RevokeAsync(eventId, linkId, ct)))
            .WithSummary("Revoke a share link (organizer)");
    }

    private static void MapPublic(RouteGroupBuilder g)
    {
        g.MapGet("/events/{token}", async (string token, IPublicEventService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAsync(token, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("public")
            .WithSummary("Read-only view of an event through a share link (no sign-in)")
            .WithDescription("Balances, suggested transfers, budgets and the expense list. No contact details, receipts or payment details. Unknown, expired and revoked links all return 404.");
    }
}
