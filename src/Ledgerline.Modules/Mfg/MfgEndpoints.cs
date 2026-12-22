using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Mfg;

public static class MfgEndpoints
{
    public static RouteGroupBuilder MapMfgEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/mfg").WithTags("Manufacturing");

        grp.MapGet("/boms", async (HttpContext ctx, string bookSlug, int? parentItemId, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBomsAsync(await resolveCaller(ctx, bookSlug, ct), parentItemId, ct)));

        grp.MapPost("/boms", async (HttpContext ctx, string bookSlug, UpsertBomRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBomAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapGet("/work-centers", async (HttpContext ctx, string bookSlug, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListWorkCentersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/work-centers", async (HttpContext ctx, string bookSlug, UpsertWorkCenterRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertWorkCenterAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapGet("/routings", async (HttpContext ctx, string bookSlug, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRoutingsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/routings", async (HttpContext ctx, string bookSlug, UpsertRoutingRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertRoutingAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapGet("/production-orders", async (HttpContext ctx, string bookSlug, ProductionOrderStatus? status, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListProductionOrdersAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));

        grp.MapGet("/production-orders/{id:int}", async (HttpContext ctx, string bookSlug, int id, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetProductionOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/production-orders", async (HttpContext ctx, string bookSlug, CreateProductionOrderRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateProductionOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/production-orders/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelProductionOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/production-orders/{id:int}/release", async (HttpContext ctx, string bookSlug, int id, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReleaseProductionOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/production-orders/{id:int}/consumption", async (HttpContext ctx, string bookSlug, int id, DateOnly postingDate, decimal? qty, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostConsumptionAsync(await resolveCaller(ctx, bookSlug, ct), id, postingDate, qty, ct)));

        grp.MapPost("/production-orders/{id:int}/output", async (HttpContext ctx, string bookSlug, int id, PostProductionOutputRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostOutputAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapPost("/production-orders/{id:int}/finish", async (HttpContext ctx, string bookSlug, int id, FinishProductionOrderRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.FinishProductionOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/subcontracts", async (HttpContext ctx, string bookSlug, int? productionOrderId, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSubcontractOrdersAsync(await resolveCaller(ctx, bookSlug, ct), productionOrderId, ct)));

        grp.MapPost("/subcontracts", async (HttpContext ctx, string bookSlug, CreateSubcontractOrderRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateSubcontractOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/subcontracts/{id:int}/settle", async (HttpContext ctx, string bookSlug, int id, SettleSubcontractRequest req, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.SettleSubcontractOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/mrp", async (HttpContext ctx, string bookSlug, MfgService svc, CancellationToken ct) =>
            Results.Ok(await svc.RunMrpAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        return bookGroup;
    }
}
