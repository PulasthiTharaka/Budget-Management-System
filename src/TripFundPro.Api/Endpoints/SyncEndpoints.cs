using TripFundPro.Api.Infrastructure;
using TripFundPro.Application.Features.Categories;
using TripFundPro.Application.Features.Sync;

namespace TripFundPro.Api.Endpoints;

internal static class SyncEndpoints
{
    public static void MapSyncEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/categories", async (ICategoryService svc, CancellationToken ct) => TypedResults.Ok(await svc.ListAsync(ct)))
            .WithTags("Categories")
            .WithSummary("List expense categories");

        api.MapGet("/sync/pull", async (string? since, ISyncService svc, CancellationToken ct) => TypedResults.Ok(await svc.PullAsync(since, ct)))
            .WithTags("Sync")
            .WithSummary("Delta sync for offline clients")
            .WithDescription("""
                Returns every row changed since the `since` token (omit for a full download), including soft-deleted rows
                (`isDeleted: true`) so the client can remove them locally. Store `nextToken` and pass it on the next call.
                Push local changes through the normal endpoints or `POST /api/sync/push`, using client-generated ids and `rowVersion`.
                """);

        api.MapPost("/sync/push", async (SyncPushRequest request, SyncPushProcessor processor, CancellationToken ct) =>
                TypedResults.Ok(await processor.ProcessAsync(request, ct)))
            .WithTags("Sync")
            .WithSummary("Replay a batch of outbox operations in order")
            .WithDescription("""
                Each operation is `{ opId, type, eventId?, entityId?, payload? }`; `payload` is the body the matching REST
                endpoint takes. Results come back per operation: `applied` (with `data`), `conflict` (409), `rejected`
                (400/403/404/422, will never succeed as sent), `failed` (500, processing stopped) or `skipped` (after a
                failure). Max 200 operations per call. Receipts are still uploaded with the multipart endpoint.
                """);
    }
}
