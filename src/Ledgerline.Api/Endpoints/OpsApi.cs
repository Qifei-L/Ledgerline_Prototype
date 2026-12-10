using Ledgerline.Api;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Trade;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ledgerline.Domain.GeneralLedger;
namespace Ledgerline.Api.Endpoints;

/// Warehouse (physical count, assembly, replenishment), orders, price lists, prepayments, bills and Update Document.
/// Every route only forwards to InventoryApp / TradeApp.
public static class OpsApi
{
    public static void MapOpsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Physical count
        api.MapGet("/phys-counts", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.PhysCounts(c)));
        api.MapGet("/phys-counts/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PhysCount(c, no)));
        api.MapPost("/phys-counts", (HttpContext http, PhysCountReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.NewPhysCount(c, r)));
        api.MapPut("/phys-counts/{no}/lines", (HttpContext http, string no, List<PhysCountLineReq> r, int? version, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetPhysCountLines(c, no, r, version)));
        api.MapPut("/phys-counts/{no}/header", (HttpContext http, string no, PhysCountHeaderReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetPhysCountHeader(c, no, r)));
        api.MapDelete("/phys-counts/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeletePhysCount(c, no)));
        api.MapPost("/phys-counts/{no}/post", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PostPhysCount(c, no)));

        // Inventory receipts and inventory shipments (kind = receipt / shipment)
        api.MapGet("/inv-docs", (HttpContext http, string? kind, InventoryApp inv) => ApiExecutor.App(http, c => inv.InvDocs(c, kind)));
        api.MapGet("/inv-docs/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.InvDoc(c, no)));
        api.MapPost("/inv-docs", (HttpContext http, InvDocReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SaveInvDoc(c, null, r)));
        api.MapPut("/inv-docs/{no}", (HttpContext http, string no, InvDocReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SaveInvDoc(c, no, r)));
        api.MapDelete("/inv-docs/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteInvDoc(c, no)));
        api.MapPost("/inv-docs/{no}/post", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PostInvDoc(c, no)));

        // Transfer orders: one step uses post, two steps use ship and then receive
        api.MapGet("/transfers", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Transfers(c)));
        api.MapGet("/transfers/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.Transfer(c, no)));
        api.MapPost("/transfers", (HttpContext http, TransferReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SaveTransfer(c, null, r)));
        api.MapPut("/transfers/{no}", (HttpContext http, string no, TransferReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SaveTransfer(c, no, r)));
        api.MapDelete("/transfers/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteTransfer(c, no)));
        api.MapPost("/transfers/{no}/post", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PostTransfer(c, no)));
        api.MapPost("/transfers/{no}/ship", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.ShipTransfer(c, no)));
        api.MapPost("/transfers/{no}/receive", (HttpContext http, string no, DateTime? date, InventoryApp inv) =>
            ApiExecutor.App(http, c => inv.ReceiveTransfer(c, no, date ?? DateTime.Today)));

        // Assembly
        api.MapGet("/boms", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Boms(c)));
        api.MapPut("/boms", (HttpContext http, BomReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutBom(c, r)));
        api.MapDelete("/boms/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteBom(c, id)));
        api.MapGet("/assemblies", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Assemblies(c)));
        api.MapPost("/assemblies", (HttpContext http, AssemblyReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.Assemble(c, r)));

        // Replenishment
        api.MapGet("/planning", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Plannings(c)));
        api.MapPut("/planning", (HttpContext http, PlanningReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutPlanning(c, r)));
        api.MapDelete("/planning/{item}", (HttpContext http, string item, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeletePlanning(c, item)));
        api.MapGet("/planning/suggestions", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.PlanningSuggestions(c)));
        api.MapPost("/planning/carry-out", (HttpContext http, DateTime date, string? location, InventoryApp inv) => ApiExecutor.App(http, c => inv.CarryOutPlanning(c, date, location)));

        // Orders
        api.MapGet("/orders", (HttpContext http, string? type, TradeApp t) => ApiExecutor.App(http, c => t.Orders(c, type)));
        api.MapGet("/orders/{no}", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.Order(c, no)));
        api.MapPost("/orders", (HttpContext http, OrderReq r, TradeApp t) => ApiExecutor.App(http, c => t.NewOrder(c, r)));
        api.MapPut("/orders/{no}", (HttpContext http, string no, OrderDraftReq r, TradeApp t) => ApiExecutor.App(http, c => t.SaveOrder(c, no, r)));
        api.MapDelete("/orders/{no}", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.DeleteOrder(c, no)));
        api.MapGet("/orders/{no}/totals", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.OrderTotals(c, no)));
        api.MapPost("/orders/{no}/receive", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.Receive(c, no, r)));
        api.MapPost("/orders/{no}/ship", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.Ship(c, no, r)));
        api.MapPost("/orders/{no}/invoice-shipment", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.InvoiceShipment(c, no, r)));
        api.MapPost("/receipts/{no}/undo", (HttpContext http, string no, CancelReq? r, TradeApp t) => ApiExecutor.App(http, c => t.UndoReceipt(c, no, r)));
        api.MapPost("/receipts/{no}/undo-lines", (HttpContext http, string no, UndoLinesReq? r, TradeApp t) => ApiExecutor.App(http, c => t.UndoReceiptLines(c, no, r)));
        api.MapPost("/shipments/{no}/undo", (HttpContext http, string no, UndoLinesReq? r, TradeApp t) => ApiExecutor.App(http, c => t.UndoShipment(c, no, r)));
        api.MapPost("/orders/{no}/invoice", (HttpContext http, string no, OrderPostReq r, TradeApp t) => ApiExecutor.App(http, c => t.Invoice(c, no, r)));
        api.MapPost("/orders/{no}/prepayment-invoice", (HttpContext http, string no, PrepaymentInvoiceReq r, TradeApp t) => ApiExecutor.App(http, c => t.PrepaymentInvoice(c, no, r)));
        api.MapPost("/documents/{no}/partial-return", (HttpContext http, string no, PartialReturnReq r, TradeApp t) => ApiExecutor.App(http, c => t.PartialReturn(c, no, r)));

        // Invoice drafts (sales invoice / purchase invoice: draft -> post)
        api.MapGet("/invoice-drafts", (HttpContext http, string? side, TradeApp t) => ApiExecutor.App(http, c => t.InvoiceDrafts(c, side)));
        api.MapGet("/invoice-drafts/{no}", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.InvoiceDraft(c, no)));
        api.MapPost("/invoice-drafts", (HttpContext http, InvoiceDraftReq r, TradeApp t) => ApiExecutor.App(http, c => t.SaveInvoiceDraft(c, null, r)));
        api.MapPut("/invoice-drafts/{no}", (HttpContext http, string no, InvoiceDraftReq r, TradeApp t) => ApiExecutor.App(http, c => t.SaveInvoiceDraft(c, no, r)));
        api.MapDelete("/invoice-drafts/{no}", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.DeleteInvoiceDraft(c, no)));
        api.MapGet("/invoice-drafts/{no}/totals", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.InvoiceDraftTotals(c, no)));
        api.MapGet("/invoice-source-lines", (HttpContext http, string side, string contact, string? draft, TradeApp t) =>
            ApiExecutor.App(http, c => t.InvoiceSourceLines(c, side, contact, draft)));
        api.MapPost("/invoice-drafts/{no}/post", (HttpContext http, string no, TradeApp t) => ApiExecutor.App(http, c => t.PostInvoiceDraft(c, no)));

        // Price list
        api.MapGet("/price-lines", (HttpContext http, string? type, string? item, TradeApp t) => ApiExecutor.App(http, c => t.Prices(c, type, item)));
        api.MapPost("/price-lines", (HttpContext http, PriceLineReq r, TradeApp t) => ApiExecutor.App(http, c => t.AddPrice(c, r)));
        api.MapPut("/price-lines/{id:int}", (HttpContext http, int id, PriceLineReq r, TradeApp t) => ApiExecutor.App(http, c => t.SetPrice(c, id, r)));
        api.MapDelete("/price-lines/{id:int}", (HttpContext http, int id, TradeApp t) => ApiExecutor.App(http, c => t.DeletePrice(c, id)));

        // Prepayment accounts
        api.MapGet("/setup/prepayment-accounts", (HttpContext http, TradeApp t) => ApiExecutor.App(http, c => t.PrepaymentAccounts(c)));
        api.MapPut("/setup/prepayment-accounts", (HttpContext http, PrepaymentSetupReq r, TradeApp t) => ApiExecutor.App(http, c => t.SetPrepaymentAccounts(c, r)));

        // Expense documents, cancel, correct, update document
        api.MapPost("/bills", (HttpContext http, BillReq r, TradeApp t) => ApiExecutor.App(http, c => t.PostBill(c, r)));
        api.MapPost("/bills/{no}/cancel", (HttpContext http, string no, CancelReq? r, TradeApp t) => ApiExecutor.App(http, c => t.CancelBill(c, no, r)));
        api.MapPost("/documents/{no}/correct", (HttpContext http, string no, CancelReq? r, TradeApp t) => ApiExecutor.App(http, c => t.Correct(c, no, r)));
        api.MapPut("/documents/{no}/update", (HttpContext http, string no, UpdateDocReq r, TradeApp t) => ApiExecutor.App(http, c => t.UpdateDocument(c, no, r)));
    }
}
