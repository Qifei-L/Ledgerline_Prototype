using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Resources;

public static class ResourcesEndpoints
{
    public static RouteGroupBuilder MapResourcesEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/resources").WithTags("Resources");

        grp.MapGet("", async (HttpContext ctx, string bookSlug, ResourceType? type, ResourcesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListResourcesAsync(await resolveCaller(ctx, bookSlug, ct), type, ct)));

        grp.MapGet("/{id:int}", async (HttpContext ctx, string bookSlug, int id, ResourcesService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetResourceAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("", async (HttpContext ctx, string bookSlug, UpsertResourceRequest req, ResourcesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertResourceAsync(await resolveCaller(ctx, bookSlug, ct), null, req, ct)));

        grp.MapPut("/{id:int}", async (HttpContext ctx, string bookSlug, int id, UpsertResourceRequest req, ResourcesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertResourceAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/ledger", async (HttpContext ctx, string bookSlug, int? resourceId, int? projectId, ResourcesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLedgerEntriesAsync(await resolveCaller(ctx, bookSlug, ct), resourceId, projectId, ct)));

        grp.MapPost("/ledger", async (HttpContext ctx, string bookSlug, PostResourceEntryRequest req, ResourcesService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostEntryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
