using Ledgerline.Application.Platform;
using Ledgerline.Application.Wms;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Advanced Warehouse WMS (bins, bin contents, Put-away/Pick/Movement activities,
/// two-step Transfer Orders with In-Transit location, and Inventory Revaluation preview & G/L posting).
public static class WmsApi
{
    public static void MapWmsApi(this WebApplication app)
    {
        var wms = app.MapGroup("/api/books/{bookId:int}/wms");

        // ---------- Warehouse Bins & Bin Contents ----------

        wms.MapGet("/bins", (HttpContext http, WmsService svc, AccessControlService access, int bookId,
            string? locationCode, string? zoneType, bool? blocked) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.ListBins(bookId, locationCode, zoneType, blocked);
            }));

        wms.MapGet("/bins/{id:int}", (HttpContext http, WmsService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.GetBin(bookId, id);
            }));

        wms.MapPost("/bins", (HttpContext http, WmsService svc, int bookId, CreateBinReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateBin(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        wms.MapPut("/bins/{id:int}", (HttpContext http, WmsService svc, int bookId, int id, UpdateBinReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateBin(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        wms.MapPost("/bins/receive", (HttpContext http, WmsService svc, int bookId, AdjustBinStockReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.AdjustBinStock(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        wms.MapGet("/bin-contents", (HttpContext http, WmsService svc, AccessControlService access, int bookId,
            string? locationCode, string? itemCode, string? binCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.ListBinContents(bookId, locationCode, itemCode, binCode);
            }));

        // ---------- Warehouse Activities (Put-away / Pick / Movement) ----------

        wms.MapGet("/activities", (HttpContext http, WmsService svc, AccessControlService access, int bookId,
            string? type, string? status, string? locationCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.ListActivities(bookId, type, status, locationCode);
            }));

        wms.MapGet("/activities/{id:int}", (HttpContext http, WmsService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.GetActivity(bookId, id);
            }));

        wms.MapPost("/activities", (HttpContext http, WmsService svc, int bookId, CreateActivityReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateActivity(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        wms.MapPost("/activities/{id:int}/register", (HttpContext http, WmsService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RegisterActivity(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        // ---------- Two-Step Transfer Orders ----------

        wms.MapGet("/transfer-orders", (HttpContext http, WmsService svc, AccessControlService access, int bookId,
            string? status) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.ListTransferOrders(bookId, status);
            }));

        wms.MapGet("/transfer-orders/{id:int}", (HttpContext http, WmsService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.GetTransferOrder(bookId, id);
            }));

        wms.MapPost("/transfer-orders", (HttpContext http, WmsService svc, int bookId, CreateTransferOrderReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateTransferOrder(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        wms.MapPost("/transfer-orders/{id:int}/ship", (HttpContext http, WmsService svc, int bookId, int id,
            ShipTransferOrderReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ShipTransferOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        wms.MapPost("/transfer-orders/{id:int}/receive", (HttpContext http, WmsService svc, int bookId, int id,
            ReceiveTransferOrderReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReceiveTransferOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Inventory Revaluation ----------

        wms.MapGet("/revaluations", (HttpContext http, WmsService svc, AccessControlService access, int bookId,
            string? itemCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.ListRevaluations(bookId, itemCode);
            }));

        wms.MapPost("/revaluations/preview", (HttpContext http, WmsService svc, AccessControlService access, int bookId,
            PreviewRevalReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.InventoryRead);
                return svc.PreviewRevaluation(bookId, req);
            }));

        wms.MapPost("/revaluations/post", (HttpContext http, WmsService svc, int bookId, PostRevalReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostRevaluation(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));
    }
}
