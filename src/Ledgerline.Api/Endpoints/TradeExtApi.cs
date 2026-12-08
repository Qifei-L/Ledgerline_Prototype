using Ledgerline.Application.Platform;
using Ledgerline.Application.TradeExt;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Advanced Trade & Procurement extensions:
/// Blanket Orders, Purchase Requisitions, Drop Shipments, Tiered Pricing, Copy Posted Document, and Fulfillment Undo.
public static class TradeExtApi
{
    public static void MapTradeExtApi(this WebApplication app)
    {
        var ext = app.MapGroup("/api/books/{bookId:int}/trade-ext");

        // ---------- Blanket Orders ----------

        ext.MapGet("/blanket-orders", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId,
            string? side, string? status, string? contactCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.ListBlanketOrders(bookId, side, status, contactCode);
            }));

        ext.MapPost("/blanket-orders", (HttpContext http, TradeExtService svc, int bookId, CreateBlanketOrderReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateBlanketOrder(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        ext.MapGet("/blanket-orders/{id:int}", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.GetBlanketOrder(bookId, id);
            }));

        ext.MapPost("/blanket-orders/{id:int}/release", (HttpContext http, TradeExtService svc, int bookId, int id, ReleaseBlanketReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReleaseToOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        ext.MapPost("/blanket-orders/{id:int}/close", (HttpContext http, TradeExtService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CloseBlanketOrder(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        // ---------- Purchase Requisitions ----------

        ext.MapGet("/requisitions", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId,
            string? status, string? department) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.ListRequisitions(bookId, status, department);
            }));

        ext.MapPost("/requisitions", (HttpContext http, TradeExtService svc, int bookId, CreateRequisitionReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateRequisition(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        ext.MapGet("/requisitions/{id:int}", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.GetRequisition(bookId, id);
            }));

        ext.MapPost("/requisitions/{id:int}/submit", (HttpContext http, TradeExtService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.SubmitRequisition(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        ext.MapPost("/requisitions/{id:int}/approve", (HttpContext http, TradeExtService svc, int bookId, int id, ApproveRequisitionReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ApproveRequisition(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        ext.MapPost("/requisitions/{id:int}/reject", (HttpContext http, TradeExtService svc, int bookId, int id, RejectRequisitionReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RejectRequisition(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        ext.MapPost("/requisitions/{id:int}/convert-po", (HttpContext http, TradeExtService svc, int bookId, int id, ConvertRequisitionReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ConvertToPurchaseOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        // ---------- Drop Shipments ----------

        ext.MapGet("/drop-shipments", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId, string? status) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.ListDropShipments(bookId, status);
            }));

        ext.MapPost("/drop-shipments", (HttpContext http, TradeExtService svc, int bookId, CreateDropShipmentReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateDropShipment(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        ext.MapGet("/drop-shipments/{id:int}", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.GetDropShipment(bookId, id);
            }));

        ext.MapPost("/drop-shipments/{id:int}/fulfill", (HttpContext http, TradeExtService svc, int bookId, int id, FulfillDropShipmentReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.FulfillDropShipment(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Tiered Pricing & Best-Price Quote ----------

        ext.MapGet("/pricing/rules", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId,
            string? side, string? itemCode, string? contactCode, bool? activeOnly) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.ListPriceRules(bookId, side, itemCode, contactCode, activeOnly ?? false);
            }));

        ext.MapPost("/pricing/rules", (HttpContext http, TradeExtService svc, int bookId, CreatePriceRuleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreatePriceRule(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        ext.MapPut("/pricing/rules/{id:int}", (HttpContext http, TradeExtService svc, int bookId, int id, UpdatePriceRuleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdatePriceRule(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        ext.MapDelete("/pricing/rules/{id:int}", (HttpContext http, TradeExtService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                svc.DeletePriceRule(uid, bookId, id, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        ext.MapGet("/pricing/quote", (HttpContext http, TradeExtService svc, AccessControlService access, IBookClock clock, int bookId,
            string side, string itemCode, string? contactCode, decimal? qty, DateTime? date, string? currency) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.ResolveBestPrice(
                    bookId,
                    TradeExtService.ParseSide(side),
                    itemCode,
                    contactCode,
                    qty ?? 1m,
                    (date ?? clock.TodayInBook(bookId)).Date,
                    currency);
            }));

        // ---------- Copy Posted Document ----------

        ext.MapPost("/copy-document", (HttpContext http, TradeExtService svc, int bookId, CopyDocReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CopyPostedDocument(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        // ---------- Fulfillment Undo ----------

        ext.MapGet("/undo-fulfillment", (HttpContext http, TradeExtService svc, AccessControlService access, int bookId, string? orderNo) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.TradeRead);
                return svc.ListFulfillmentUndos(bookId, orderNo);
            }));

        ext.MapPost("/undo-fulfillment", (HttpContext http, TradeExtService svc, int bookId, UndoFulfillmentReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UndoFulfillment(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));
    }
}
