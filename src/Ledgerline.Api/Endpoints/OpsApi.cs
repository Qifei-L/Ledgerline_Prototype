using Ledgerline.Api;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Trade;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Warehouse (physical count, assembly, replenishment), orders, price lists, prepayments, bills and Update Document.
/// Every route only forwards to InventoryApp / TradeApp.
public static class OpsApi
{
    public static void MapOpsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // 实物盘点
        api.MapGet("/phys-counts", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.PhysCounts(c)));
        api.MapGet("/phys-counts/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PhysCount(c, no)));
        api.MapPost("/phys-counts", (HttpContext http, PhysCountReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.NewPhysCount(c, r)));
        api.MapPut("/phys-counts/{no}/lines", (HttpContext http, string no, List<PhysCountLineReq> r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetPhysCountLines(c, no, r)));
        api.MapDelete("/phys-counts/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeletePhysCount(c, no)));
        api.MapPost("/phys-counts/{no}/post", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PostPhysCount(c, no)));

        // 组装
        api.MapGet("/boms", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Boms(c)));
        api.MapPut("/boms", (HttpContext http, BomReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutBom(c, r)));
        api.MapDelete("/boms/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteBom(c, id)));
        api.MapGet("/assemblies", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Assemblies(c)));
        api.MapPost("/assemblies", (HttpContext http, AssemblyReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.Assemble(c, r)));

        // 补货
        api.MapGet("/planning", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Plannings(c)));
        api.MapPut("/planning", (HttpContext http, PlanningReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutPlanning(c, r)));
        api.MapDelete("/planning/{item}", (HttpContext http, string item, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeletePlanning(c, item)));
        api.MapGet("/planning/suggestions", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.PlanningSuggestions(c)));
        api.MapPost("/planning/carry-out", (HttpContext http, DateTime date, string? location, InventoryApp inv) => ApiExecutor.App(http, c => inv.CarryOutPlanning(c, date, location)));

        // 订单
        api.MapGet("/orders", (HttpContext http, string? type, TradeApp t) => ApiExecutor.App(http, c => t.Orders(c, type)));
        api.MapGet("/orders/{no}", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.Order(c, no)));
        api.MapPost("/orders", (HttpContext http, OrderReq r, TradeApp t) => ApiExecutor.App(http, c => t.NewOrder(c, r)));
        api.MapPost("/orders/{no}/receive", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.Receive(c, no, r)));
        api.MapPost("/orders/{no}/ship", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.Ship(c, no, r)));
        api.MapPost("/orders/{no}/invoice-shipment", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.InvoiceShipment(c, no, r)));
        api.MapPost("/receipts/{no}/undo", (HttpContext http, string no, CancelReq? r, TradeApp t) => ApiExecutor.App(http, c => t.UndoReceipt(c, no, r)));
        api.MapPost("/receipts/{no}/undo-lines", (HttpContext http, string no, UndoLinesReq? r, TradeApp t) => ApiExecutor.App(http, c => t.UndoReceiptLines(c, no, r)));
        api.MapPost("/shipments/{no}/undo", (HttpContext http, string no, UndoLinesReq? r, TradeApp t) => ApiExecutor.App(http, c => t.UndoShipment(c, no, r)));
        api.MapPost("/orders/{no}/invoice", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.Invoice(c, no, r)));
        api.MapPost("/orders/{no}/prepayment-invoice", (HttpContext http, string no, PrepaymentInvoiceReq r, TradeApp t) => ApiExecutor.App(http, c => t.PrepaymentInvoice(c, no, r)));
        api.MapPost("/documents/{no}/partial-return", (HttpContext http, string no, PartialReturnReq r, TradeApp t) => ApiExecutor.App(http, c => t.PartialReturn(c, no, r)));

        // 价目表
        api.MapGet("/price-lines", (HttpContext http, string? type, string? item, TradeApp t) => ApiExecutor.App(http, c => t.Prices(c, type, item)));
        api.MapPost("/price-lines", (HttpContext http, PriceLineReq r, TradeApp t) => ApiExecutor.App(http, c => t.AddPrice(c, r)));
        api.MapPut("/price-lines/{id:int}", (HttpContext http, int id, PriceLineReq r, TradeApp t) => ApiExecutor.App(http, c => t.SetPrice(c, id, r)));
        api.MapDelete("/price-lines/{id:int}", (HttpContext http, int id, TradeApp t) => ApiExecutor.App(http, c => t.DeletePrice(c, id)));

        // 预付款科目
        api.MapGet("/setup/prepayment-accounts", (HttpContext http, TradeApp t) => ApiExecutor.App(http, c => t.PrepaymentAccounts(c)));
        api.MapPut("/setup/prepayment-accounts", (HttpContext http, PrepaymentSetupReq r, TradeApp t) => ApiExecutor.App(http, c => t.SetPrepaymentAccounts(c, r)));

        // 费用单、取消、更正、更新单据
        api.MapPost("/bills", (HttpContext http, BillReq r, TradeApp t) => ApiExecutor.App(http, c => t.PostBill(c, r)));
        api.MapPost("/bills/{no}/cancel", (HttpContext http, string no, CancelReq? r, TradeApp t) => ApiExecutor.App(http, c => t.CancelBill(c, no, r)));
        api.MapPost("/documents/{no}/correct", (HttpContext http, string no, CancelReq? r, TradeApp t) => ApiExecutor.App(http, c => t.Correct(c, no, r)));
        api.MapPut("/documents/{no}/update", (HttpContext http, string no, UpdateDocReq r, TradeApp t) => ApiExecutor.App(http, c => t.UpdateDocument(c, no, r)));
    }
}
