using Ledgerline.Application.Wms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Advanced Warehouse WMS (bins, bin contents, Put-away/Pick/Movement activities,
/// two-step Transfer Orders with In-Transit location, and Inventory Revaluation preview & G/L posting).
/// Only forwards: permissions, lock, saving and audit are all done in the service through the unified entry.
public static class WmsApi
{
    public static void MapWmsApi(this WebApplication app)
    {
        var wms = app.MapGroup("/api/books/{bookId:int}/wms");

        // ---------- Warehouse Bins & Bin Contents ----------

        wms.MapGet("/bins", (HttpContext http, WmsService svc, string? locationCode, string? zoneType, bool? blocked) =>
            ApiExecutor.App(http, c => svc.ListBins(c, locationCode, zoneType, blocked)));

        wms.MapGet("/bins/{id:int}", (HttpContext http, WmsService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetBin(c, id)));

        wms.MapPost("/bins", (HttpContext http, WmsService svc, CreateBinReq req) =>
            ApiExecutor.App(http, c => svc.CreateBin(c, req), StatusCodes.Status201Created));

        wms.MapPut("/bins/{id:int}", (HttpContext http, WmsService svc, int id, UpdateBinReq req) =>
            ApiExecutor.App(http, c => svc.UpdateBin(c, id, req)));

        wms.MapPost("/bins/receive", (HttpContext http, WmsService svc, AdjustBinStockReq req) =>
            ApiExecutor.App(http, c => svc.AdjustBinStock(c, req)));

        wms.MapGet("/bin-contents", (HttpContext http, WmsService svc, string? locationCode, string? itemCode, string? binCode) =>
            ApiExecutor.App(http, c => svc.ListBinContents(c, locationCode, itemCode, binCode)));

        // ---------- Warehouse Activities (Put-away / Pick / Movement) ----------

        wms.MapGet("/activities", (HttpContext http, WmsService svc, string? type, string? status, string? locationCode) =>
            ApiExecutor.App(http, c => svc.ListActivities(c, type, status, locationCode)));

        wms.MapGet("/activities/{id:int}", (HttpContext http, WmsService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetActivity(c, id)));

        wms.MapPost("/activities", (HttpContext http, WmsService svc, CreateActivityReq req) =>
            ApiExecutor.App(http, c => svc.CreateActivity(c, req), StatusCodes.Status201Created));

        wms.MapPost("/activities/{id:int}/register", (HttpContext http, WmsService svc, int id) =>
            ApiExecutor.App(http, c => svc.RegisterActivity(c, id)));

        // ---------- Two-Step Transfer Orders ----------

        wms.MapGet("/transfer-orders", (HttpContext http, WmsService svc, string? status) =>
            ApiExecutor.App(http, c => svc.ListTransferOrders(c, status)));

        wms.MapGet("/transfer-orders/{id:int}", (HttpContext http, WmsService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetTransferOrder(c, id)));

        wms.MapPost("/transfer-orders", (HttpContext http, WmsService svc, CreateTransferOrderReq req) =>
            ApiExecutor.App(http, c => svc.CreateTransferOrder(c, req), StatusCodes.Status201Created));

        wms.MapPost("/transfer-orders/{id:int}/ship", (HttpContext http, WmsService svc, int id, ShipTransferOrderReq? req) =>
            ApiExecutor.App(http, c => svc.ShipTransferOrder(c, id, req)));

        wms.MapPost("/transfer-orders/{id:int}/receive", (HttpContext http, WmsService svc, int id, ReceiveTransferOrderReq? req) =>
            ApiExecutor.App(http, c => svc.ReceiveTransferOrder(c, id, req)));

        // ---------- Inventory Revaluation ----------

        wms.MapGet("/revaluations", (HttpContext http, WmsService svc, string? itemCode) =>
            ApiExecutor.App(http, c => svc.ListRevaluations(c, itemCode)));

        wms.MapPost("/revaluations/preview", (HttpContext http, WmsService svc, PreviewRevalReq req) =>
            ApiExecutor.App(http, c => svc.PreviewRevaluation(c, req)));

        wms.MapPost("/revaluations/post", (HttpContext http, WmsService svc, PostRevalReq req) =>
            ApiExecutor.App(http, c => svc.PostRevaluation(c, req), StatusCodes.Status201Created));
    }
}
