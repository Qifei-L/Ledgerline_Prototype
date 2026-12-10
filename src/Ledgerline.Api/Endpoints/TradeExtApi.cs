using Ledgerline.Application.TradeExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Advanced Trade & Procurement extensions:
/// Blanket Orders, Purchase Requisitions, Drop Shipments, Tiered Pricing, Copy Posted Document, and Fulfillment Undo.
/// Only forwards: permissions, lock, saving and audit are all done in TradeExtService through the unified entry.
public static class TradeExtApi
{
    public static void MapTradeExtApi(this WebApplication app)
    {
        var ext = app.MapGroup("/api/books/{bookId:int}/trade-ext");

        // ---------- Blanket Orders ----------

        ext.MapGet("/blanket-orders", (HttpContext http, TradeExtService svc, string? side, string? status, string? contactCode) =>
            ApiExecutor.App(http, c => svc.ListBlanketOrders(c, side, status, contactCode)));

        ext.MapPost("/blanket-orders", (HttpContext http, TradeExtService svc, CreateBlanketOrderReq req) =>
            ApiExecutor.App(http, c => svc.CreateBlanketOrder(c, req), StatusCodes.Status201Created));

        ext.MapGet("/blanket-orders/{id:int}", (HttpContext http, TradeExtService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetBlanketOrder(c, id)));

        ext.MapPost("/blanket-orders/{id:int}/release", (HttpContext http, TradeExtService svc, int id, ReleaseBlanketReq? req) =>
            ApiExecutor.App(http, c => svc.ReleaseToOrder(c, id, req), StatusCodes.Status201Created));

        ext.MapPost("/blanket-orders/{id:int}/close", (HttpContext http, TradeExtService svc, int id) =>
            ApiExecutor.App(http, c => svc.CloseBlanketOrder(c, id)));

        // ---------- Purchase Requisitions ----------

        ext.MapGet("/requisitions", (HttpContext http, TradeExtService svc, string? status, string? department) =>
            ApiExecutor.App(http, c => svc.ListRequisitions(c, status, department)));

        ext.MapPost("/requisitions", (HttpContext http, TradeExtService svc, CreateRequisitionReq req) =>
            ApiExecutor.App(http, c => svc.CreateRequisition(c, req), StatusCodes.Status201Created));

        ext.MapGet("/requisitions/{id:int}", (HttpContext http, TradeExtService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetRequisition(c, id)));

        ext.MapPost("/requisitions/{id:int}/submit", (HttpContext http, TradeExtService svc, int id) =>
            ApiExecutor.App(http, c => svc.SubmitRequisition(c, id)));

        ext.MapPost("/requisitions/{id:int}/approve", (HttpContext http, TradeExtService svc, int id, ApproveRequisitionReq? req) =>
            ApiExecutor.App(http, c => svc.ApproveRequisition(c, id, req)));

        ext.MapPost("/requisitions/{id:int}/reject", (HttpContext http, TradeExtService svc, int id, RejectRequisitionReq? req) =>
            ApiExecutor.App(http, c => svc.RejectRequisition(c, id, req)));

        ext.MapPost("/requisitions/{id:int}/convert-po", (HttpContext http, TradeExtService svc, int id, ConvertRequisitionReq? req) =>
            ApiExecutor.App(http, c => svc.ConvertToPurchaseOrder(c, id, req), StatusCodes.Status201Created));

        // ---------- Drop Shipments ----------

        ext.MapGet("/drop-shipments", (HttpContext http, TradeExtService svc, string? status) =>
            ApiExecutor.App(http, c => svc.ListDropShipments(c, status)));

        ext.MapPost("/drop-shipments", (HttpContext http, TradeExtService svc, CreateDropShipmentReq req) =>
            ApiExecutor.App(http, c => svc.CreateDropShipment(c, req), StatusCodes.Status201Created));

        ext.MapGet("/drop-shipments/{id:int}", (HttpContext http, TradeExtService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetDropShipment(c, id)));

        ext.MapPost("/drop-shipments/{id:int}/fulfill", (HttpContext http, TradeExtService svc, int id, FulfillDropShipmentReq? req) =>
            ApiExecutor.App(http, c => svc.FulfillDropShipment(c, id, req)));

        // ---------- Tiered Pricing & Best-Price Quote ----------

        ext.MapGet("/pricing/rules", (HttpContext http, TradeExtService svc, string? side, string? itemCode, string? contactCode, bool? activeOnly) =>
            ApiExecutor.App(http, c => svc.ListPriceRules(c, side, itemCode, contactCode, activeOnly ?? false)));

        ext.MapPost("/pricing/rules", (HttpContext http, TradeExtService svc, CreatePriceRuleReq req) =>
            ApiExecutor.App(http, c => svc.CreatePriceRule(c, req), StatusCodes.Status201Created));

        ext.MapPut("/pricing/rules/{id:int}", (HttpContext http, TradeExtService svc, int id, UpdatePriceRuleReq req) =>
            ApiExecutor.App(http, c => svc.UpdatePriceRule(c, id, req)));

        ext.MapDelete("/pricing/rules/{id:int}", (HttpContext http, TradeExtService svc, int id) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeletePriceRule(c, id);
                return new { ok = true };
            }));

        ext.MapGet("/pricing/quote", (HttpContext http, TradeExtService svc,
            string side, string itemCode, string? contactCode, decimal? qty, DateTime? date, string? currency) =>
            ApiExecutor.App(http, c => svc.ResolveBestPrice(c, side, itemCode, contactCode, qty ?? 1m, date, currency)));

        // ---------- Copy Posted Document ----------

        ext.MapPost("/copy-document", (HttpContext http, TradeExtService svc, CopyDocReq req) =>
            ApiExecutor.App(http, c => svc.CopyPostedDocument(c, req), StatusCodes.Status201Created));

        // ---------- Fulfillment Undo ----------

        ext.MapGet("/undo-fulfillment", (HttpContext http, TradeExtService svc, string? orderNo) =>
            ApiExecutor.App(http, c => svc.ListFulfillmentUndos(c, orderNo)));

        ext.MapPost("/undo-fulfillment", (HttpContext http, TradeExtService svc, UndoFulfillmentReq req) =>
            ApiExecutor.App(http, c => svc.UndoFulfillment(c, req), StatusCodes.Status201Created));
    }
}
