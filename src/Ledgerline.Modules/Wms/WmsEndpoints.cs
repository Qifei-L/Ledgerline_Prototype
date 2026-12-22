using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Wms;

public static class WmsEndpoints
{
    public static RouteGroupBuilder MapWmsEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var wms = bookGroup.MapGroup("/wms").WithTags("Warehouse");

        wms.MapGet("/bins", async (HttpContext ctx, string bookSlug, string? locationCode, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBinsAsync(await resolveCaller(ctx, bookSlug, ct), locationCode, ct)));

        wms.MapPost("/bins", async (HttpContext ctx, string bookSlug, UpsertBinRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBinAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapGet("/bin-contents", async (HttpContext ctx, string bookSlug, string? locationCode, string? binCode, int? itemId, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBinContentsAsync(await resolveCaller(ctx, bookSlug, ct), locationCode, binCode, itemId, ct)));

        wms.MapPost("/bin-contents/adjust", async (HttpContext ctx, string bookSlug, AdjustBinContentRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.AdjustBinContentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapGet("/activities", async (HttpContext ctx, string bookSlug, WmsActivityType? type, WmsActivityStatus? status, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListActivitiesAsync(await resolveCaller(ctx, bookSlug, ct), type, status, ct)));

        wms.MapGet("/activities/{id:int}", async (HttpContext ctx, string bookSlug, int id, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetActivityAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        wms.MapPost("/activities", async (HttpContext ctx, string bookSlug, CreateWarehouseActivityRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateActivityAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapPost("/activities/{id:int}/register", async (HttpContext ctx, string bookSlug, int id, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.RegisterActivityAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        wms.MapPost("/activities/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelActivityAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        wms.MapGet("/transfer-orders", async (HttpContext ctx, string bookSlug, TransferOrderStatus? status, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListTransferOrdersAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));

        wms.MapGet("/transfer-orders/{id:int}", async (HttpContext ctx, string bookSlug, int id, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTransferOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        wms.MapPost("/transfer-orders", async (HttpContext ctx, string bookSlug, CreateTransferOrderRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateTransferOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapPost("/transfer-orders/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelTransferOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        wms.MapPost("/transfer-orders/{id:int}/ship", async (HttpContext ctx, string bookSlug, int id, List<TransferOrderQtyLineInput>? lines, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ShipTransferOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, lines, ct)));

        wms.MapPost("/transfer-orders/{id:int}/receive", async (HttpContext ctx, string bookSlug, int id, List<TransferOrderQtyLineInput>? lines, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReceiveTransferOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, lines, ct)));

        wms.MapGet("/revaluations", async (HttpContext ctx, string bookSlug, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRevaluationsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        wms.MapPost("/revaluations", async (HttpContext ctx, string bookSlug, PostRevaluationRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostRevaluationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapPost("/transfers", async (HttpContext ctx, string bookSlug, WarehouseTransferRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostTransferAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapGet("/phys-counts", async (HttpContext ctx, string bookSlug, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPhysCountsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        wms.MapPost("/phys-counts", async (HttpContext ctx, string bookSlug, CreatePhysCountRequest req, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreatePhysCountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        wms.MapPost("/phys-counts/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, WmsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostPhysCountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        return bookGroup;
    }
}
