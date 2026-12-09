using Ledgerline.Api;
using Ledgerline.Application.Trade;
using Ledgerline.Domain.GeneralLedger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Sales & Purchase Credit Memos, strictly symmetric Sales & Purchase Debit Notes,
/// Sales & Purchase Return Orders (SRO/PRO -> SRR/PRS -> SCM/PCM + full/partial Undo), and Returned Not Credited report.
/// Every route only forwards to NotesApp.
public static class NotesAndReturnsApi
{
    public static void MapNotesAndReturnsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ==================== Credit Memos (SCM / PCM) ====================

        api.MapGet("/credit-memos", (HttpContext http, string? side, string? status, NotesApp n) =>
            ApiExecutor.App(http, c => n.Notes(c, isDebitNote: false, side, status)));
        api.MapGet("/credit-memos/{no}", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.Note(c, isDebitNote: false, no)));
        api.MapPost("/credit-memos", (HttpContext http, NoteDraftReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.NewNote(c, isDebitNote: false, r)));
        api.MapPost("/credit-memos/copy-from-invoice", (HttpContext http, CopyFromInvoiceReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.CopyFromInvoice(c, isDebitNote: false, r)));
        api.MapPut("/credit-memos/{no}", (HttpContext http, string no, NoteDraftReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.UpdateNote(c, isDebitNote: false, no, r)));
        api.MapDelete("/credit-memos/{no}", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.DeleteNote(c, isDebitNote: false, no)));
        api.MapPost("/credit-memos/{no}/post", (HttpContext http, string no, PostNoteReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.PostNote(c, isDebitNote: false, no, r)));
        api.MapPost("/credit-memos/{no}/apply", (HttpContext http, string no, ApplyCreditMemoReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.ApplyCreditMemo(c, no, r)));
        api.MapGet("/credit-memos/{no}/totals", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.NoteTotals(c, no)));

        // ==================== Debit Notes (SDN / PDN) ====================

        api.MapGet("/debit-notes", (HttpContext http, string? side, string? status, NotesApp n) =>
            ApiExecutor.App(http, c => n.Notes(c, isDebitNote: true, side, status)));
        api.MapGet("/debit-notes/{no}", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.Note(c, isDebitNote: true, no)));
        api.MapPost("/debit-notes", (HttpContext http, NoteDraftReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.NewNote(c, isDebitNote: true, r)));
        api.MapPost("/debit-notes/copy-from-invoice", (HttpContext http, CopyFromInvoiceReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.CopyFromInvoice(c, isDebitNote: true, r)));
        api.MapPut("/debit-notes/{no}", (HttpContext http, string no, NoteDraftReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.UpdateNote(c, isDebitNote: true, no, r)));
        api.MapDelete("/debit-notes/{no}", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.DeleteNote(c, isDebitNote: true, no)));
        api.MapPost("/debit-notes/{no}/post", (HttpContext http, string no, PostNoteReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.PostNote(c, isDebitNote: true, no, r)));
        api.MapGet("/debit-notes/{no}/totals", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.NoteTotals(c, no)));

        // ==================== Return Orders (SRO / PRO) ====================

        api.MapGet("/return-orders", (HttpContext http, string? side, NotesApp n) => ApiExecutor.App(http, c => n.ReturnOrders(c, side)));
        api.MapGet("/return-orders/{no}", (HttpContext http, string no, NotesApp n) => ApiExecutor.App(http, c => n.ReturnOrder(c, no)));
        api.MapPost("/return-orders", (HttpContext http, ReturnOrderReq r, NotesApp n) => ApiExecutor.App(http, c => n.NewReturnOrder(c, r)));
        api.MapPut("/return-orders/{no}", (HttpContext http, string no, ReturnOrderReq r, NotesApp n) =>
            ApiExecutor.App(http, c => n.SaveReturnOrder(c, no, r)));
        api.MapDelete("/return-orders/{no}", (HttpContext http, string no, NotesApp n) =>
            ApiExecutor.App(http, c => n.DeleteReturnOrder(c, no)));
        api.MapPost("/return-orders/{no}/receive", (HttpContext http, string no, ReturnActionReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.ReceiveReturn(c, no, r)));
        api.MapPost("/return-orders/{no}/ship", (HttpContext http, string no, ReturnActionReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.ShipReturn(c, no, r)));
        api.MapPost("/return-orders/{no}/credit", (HttpContext http, string no, ReturnActionReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.CreditReturn(c, no, r)));
        api.MapPost("/return-receipts/{no}/undo", (HttpContext http, string no, UndoLinesReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.UndoReturnReceipt(c, no, r)));
        api.MapPost("/return-shipments/{no}/undo", (HttpContext http, string no, UndoLinesReq? r, NotesApp n) =>
            ApiExecutor.App(http, c => n.UndoReturnShipment(c, no, r)));

        // ==================== Returned Not Credited Report ====================

        api.MapGet("/reports/returned-not-credited", (HttpContext http, DateTime? asOf, NotesApp n) =>
            ApiExecutor.App(http, c => n.ReturnedNotCredited(c, asOf)));
    }
}
