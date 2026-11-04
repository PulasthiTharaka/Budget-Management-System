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
                Push local changes through the normal endpoints using client-generated ids and `rowVersion`.
                """);
    }
}
