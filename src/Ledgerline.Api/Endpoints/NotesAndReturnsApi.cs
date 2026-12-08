using Ledgerline.Api;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Sales & Purchase Credit Memos, strictly symmetric Sales & Purchase Debit Notes,
/// Sales & Purchase Return Orders (SRO/PRO -> SRR/PRS -> SCM/PCM + full/partial Undo), and Returned Not Credited report.
public static class NotesAndReturnsApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult W(HttpContext http, string perm, Func<GlBook, PostingApprovalCheck?> approval, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Check(approval), f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    static bool IsSalesSide(string? side) => side?.Trim().ToLowerInvariant() is "sales" or "sale" or "customer" or "销售";

    static string NoteWritePermByNo(string no) =>
        no.StartsWith("SCM", StringComparison.OrdinalIgnoreCase) || no.StartsWith("SDN", StringComparison.OrdinalIgnoreCase)
            ? Permissions.ArWrite
            : Permissions.ApWrite;

    static string ApplyPermByNo(string no) =>
        no.StartsWith("SCM", StringComparison.OrdinalIgnoreCase) ? Permissions.ArApply : Permissions.ApApply;

    static string CopyPerm(CopyFromInvoiceReq r) =>
        r.InvoiceNo.StartsWith("SI", StringComparison.OrdinalIgnoreCase) ? Permissions.ArWrite : Permissions.ApWrite;

    static ApprovalDocType ApprovalTypeOf(NoteDocKind kind) => kind switch
    {
        NoteDocKind.SalesCreditMemo => ApprovalDocType.SalesCreditMemo,
        NoteDocKind.PurchaseCreditMemo => ApprovalDocType.PurchaseCreditMemo,
        NoteDocKind.SalesDebitNote => ApprovalDocType.SalesDebitNote,
        NoteDocKind.PurchaseDebitNote => ApprovalDocType.PurchaseDebitNote,
        _ => ApprovalDocType.SalesCreditMemo
    };

    static string CurrencyOf(GlBook gl, string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? gl.M.Company.Currency : currency;

    static PostingApprovalCheck? DraftCreateApproval(GlBook gl, NoteDocKind kind, NoteDraftReq r)
    {
        if (!r.PostImmediately) return null;
        return new PostingApprovalCheck(ApprovalTypeOf(kind), r.ExternalDocNo ?? "", NoteOps.EstimateReqAmount(r), CurrencyOf(gl, r.CurrencyCode));
    }

    static PostingApprovalCheck? CopyApproval(GlBook gl, bool isDebitNote, CopyFromInvoiceReq r)
    {
        if (!r.PostImmediately) return null;
        var orig = gl.Doc(r.InvoiceNo);
        if (orig == null) return null;
        var isSales = orig.Kind == GlKind.SalesInvoice;
        var kind = isDebitNote
            ? (isSales ? NoteDocKind.SalesDebitNote : NoteDocKind.PurchaseDebitNote)
            : (isSales ? NoteDocKind.SalesCreditMemo : NoteDocKind.PurchaseCreditMemo);
        decimal amt = r.Lines is { Count: > 0 }
            ? r.Lines.Sum(rl => rl.LineNo >= 1 && rl.LineNo <= orig.Lines.Count ? Math.Abs(rl.Qty * orig.Lines[rl.LineNo - 1].Price) : 0m)
            : orig.Lines.Where(l => l.ChargeNo == null && l.ItemId != 0).Sum(l => Math.Abs(l.Qty * l.Price));
        return new PostingApprovalCheck(ApprovalTypeOf(kind), r.ExternalDocNo ?? orig.No, amt, CurrencyOf(gl, orig.Currency));
    }

    static PostingApprovalCheck DraftPostApproval(GlBook gl, string no)
    {
        var draft = NoteOps.Draft(gl.M, no);
        return new PostingApprovalCheck(ApprovalTypeOf(draft.Kind), draft.No, NoteOps.EstimateDraftAmount(draft), CurrencyOf(gl, draft.Currency));
    }

    static PostingApprovalCheck ReturnFulfillApproval(GlBook gl, string no, ReturnActionReq? r)
    {
        var o = ReturnOrderOps.Order(gl.M, no);
        var amt = ReturnOrderOps.EstimateActionAmount(o, r, l => l.Qty - l.QtyReturned);
        return new PostingApprovalCheck(ApprovalDocType.ReturnOrder, o.No, amt, CurrencyOf(gl, o.Currency));
    }

    static PostingApprovalCheck ReturnCreditApproval(GlBook gl, string no, ReturnActionReq? r)
    {
        var o = ReturnOrderOps.Order(gl.M, no);
        var amt = ReturnOrderOps.EstimateActionAmount(o, r, l => l.QtyReturned - l.QtyCredited);
        var docType = o.Side == ReturnOrderSide.SalesReturn ? ApprovalDocType.SalesCreditMemo : ApprovalDocType.PurchaseCreditMemo;
        return new PostingApprovalCheck(docType, o.No, amt, CurrencyOf(gl, o.Currency));
    }

    // ---------- Projections ----------

    static object DraftOut(GlBook gl, NoteDraft n) => new
    {
        id = n.Id,
        no = n.No,
        kind = n.Kind.ToString(),
        type = n.Kind.Text(),
        side = n.Kind.IsSales() ? "sales" : "purchase",
        status = n.Status.ToString(),
        statusText = n.Status.Text(),
        isDraft = true,
        contactId = n.ContactId.Value,
        contact = gl.M.ContactById(n.ContactId.Value)?.Name,
        date = D(n.Date),
        location = n.LocationId.IsNone ? null : gl.M.LocName(n.LocationId.Value),
        currency = n.Currency == "" ? null : n.Currency,
        externalDocumentNo = n.ExtDocNo == "" ? null : n.ExtDocNo,
        appliesToDocNo = n.AppliesToDocNo == "" ? null : n.AppliesToDocNo,
        reasonCode = n.ReasonCode == "" ? null : n.ReasonCode,
        exactCostReversing = n.ExactCostReversing,
        postedDocNo = n.PostedDocNo == "" ? null : n.PostedDocNo,
        totalAmount = n.Lines.Sum(l => l.Amount),
        lines = n.Lines.Select(l => new
        {
            lineNo = l.LineNo,
            lineType = l.LineType,
            itemId = l.ItemId == 0 ? (int?)null : l.ItemId,
            item = l.ItemId == 0 ? null : gl.M.ItemById(l.ItemId)?.Name,
            accountId = l.AccountId == 0 ? (int?)null : l.AccountId,
            account = l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId),
            chargeNo = l.ChargeNo,
            description = l.Description,
            qty = l.Qty,
            unitPrice = l.UnitPrice,
            amount = l.Amount,
            taxes = l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
            lotNo = l.LotNo,
            serialNo = l.SerialNo,
            expiry = D(l.Expiry),
            unitOfMeasure = l.UnitOfMeasure,
            variantCode = l.VariantCode,
            assignToDocs = l.AssignToDocs,
            assignMethod = l.AssignMethod,
            origLine = l.OrigLine < 0 ? (int?)null : l.OrigLine + 1,
            origIleNo = l.OrigIleNo == 0 ? (int?)null : l.OrigIleNo,
            dept = l.Dept,
            project = l.Project
        }).ToList()
    };

    static object PostedNoteOut(GlBook gl, GlDoc d)
    {
        var draft = gl.M.NoteDrafts.FirstOrDefault(x => x.PostedDocNo.Equals(d.No, StringComparison.OrdinalIgnoreCase));
        var isSales = d.Kind is GlKind.SalesCreditMemo or GlKind.SalesDebitNote;
        var cv = gl.CvEntries.FirstOrDefault(e => e.DocId == d.Id && e.DocNo == d.No);
        return new
        {
            id = d.Id,
            no = d.No,
            draftNo = draft?.No,
            kind = d.Kind.ToString(),
            type = d.Kind.Text(),
            side = isSales ? "sales" : "purchase",
            status = "Posted",
            statusText = "已过账",
            isDraft = false,
            contactId = d.ContactId,
            contact = gl.M.ContactById(d.ContactId)?.Name,
            date = D(d.Date),
            dueDate = D(d.DueDate),
            location = d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
            currency = d.Currency == "" ? null : d.Currency,
            currencyRate = d.Currency == "" ? (decimal?)null : d.Rate,
            externalDocumentNo = d.ExtDocNo == "" ? null : d.ExtDocNo,
            appliesToDocNo = d.OriginalDocNo != "" ? d.OriginalDocNo : (d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No),
            reasonCode = d.ReasonCode,
            origin = d.Origin == "" ? null : d.Origin,
            register = d.RegisterNo,
            totalAmount = cv != null ? Math.Abs(cv.Amount) : d.Lines.Sum(l => Math.Abs((l.Qty == 0 ? 1m : l.Qty) * l.Price)),
            totalAmountLcy = cv != null ? Math.Abs(cv.AmountLcy) : (decimal?)null,
            open = cv?.Open,
            remainingAmount = cv?.Remaining,
            remainingAmountLcy = cv?.RemainingLcy,
            cvEntryNo = cv?.No,
            cvDocType = cv?.DocType.Text(),
            lines = d.Lines.Select((l, idx) => new
            {
                lineNo = idx + 1,
                lineType = l.ChargeNo != null ? "Charge" : l.ItemId != 0 ? "Item" : "Account",
                item = l.ItemId == 0 ? null : gl.M.ItemById(l.ItemId)?.Name,
                account = l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId),
                chargeNo = l.ChargeNo,
                description = l.Memo,
                qty = l.Qty,
                unitPrice = l.Price,
                netAmount = l.NetAmount,
                taxes = l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
                lotNo = l.LotNo,
                serialNo = l.SerialNo,
                expiry = D(l.Expiry),
                unitOfMeasure = l.UnitOfMeasure,
                variantCode = l.VariantCode,
                returnReceiptIleNo = l.ReturnReceiptIleNo == 0 ? (int?)null : l.ReturnReceiptIleNo,
                returnShipmentIleNo = l.ReturnShipmentIleNo == 0 ? (int?)null : l.ReturnShipmentIleNo,
                assignments = l.ChargeNo == null ? null : l.Assign.Select(a => new
                {
                    itemLedgerEntryNo = a.IleNo,
                    doc = gl.Iles[a.IleNo - 1].DocNo,
                    item = gl.M.ItemById(gl.Iles[a.IleNo - 1].ItemId)?.Name,
                    qtyToAssign = a.Qty,
                    amountToAssign = a.Amount
                })
            }).ToList(),
            entries = gl.Entries.Where(e => e.DocId == d.Id).Select(e => new
            {
                no = e.No,
                date = D(e.Date),
                doc = e.DocNo,
                account = gl.M.AccLabel(e.AccountId),
                debit = e.Debit,
                credit = e.Credit,
                memo = e.Memo,
                source = e.Source
            }).ToList(),
            vatEntries = gl.VatEntries.Where(v => v.DocId == d.Id && v.DocNo == d.No).Select(v => new
            {
                no = v.No,
                type = v.Type.Text(),
                taxCode = gl.TaxCodeOf(v),
                @base = v.Base,
                amount = v.Amount,
                nonDeductible = v.NonDeductible,
                account = gl.M.AccLabel(v.AccountId)
            }).ToList()
        };
    }

    static object ReturnOrderOut(GlBook gl, ReturnOrder o) => new
    {
        id = o.Id,
        no = o.No,
        side = o.Side == ReturnOrderSide.SalesReturn ? "sales" : "purchase",
        type = o.Side.Text(),
        contactId = o.ContactId.Value,
        contact = gl.M.ContactById(o.ContactId.Value)?.Name,
        date = D(o.Date),
        location = gl.M.LocName(o.LocationId.Value),
        currency = o.Currency == "" ? null : o.Currency,
        externalDocumentNo = o.ExtDocNo == "" ? null : o.ExtDocNo,
        origInvoiceNo = o.OrigInvoiceNo == "" ? null : o.OrigInvoiceNo,
        reasonCode = o.ReasonCode == "" ? null : o.ReasonCode,
        exactCostReversing = o.ExactCostReversing,
        status = o.Status.ToString(),
        statusText = o.Status.Text(),
        postedDocuments = o.PostedDocs,
        lines = o.Lines.Select(l => new
        {
            lineNo = l.LineNo,
            itemId = l.ItemId,
            item = gl.M.ItemById(l.ItemId)?.Name,
            qty = l.Qty,
            unitPrice = l.UnitPrice,
            taxes = l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList(),
            qtyReturned = l.QtyReturned,
            qtyCredited = l.QtyCredited,
            outstandingToReturn = l.OutstandingToReturn,
            outstandingToCredit = l.OutstandingToCredit,
            origIleNo = l.OrigIleNo == 0 ? (int?)null : l.OrigIleNo,
            lotNo = l.LotNo,
            serialNo = l.SerialNo,
            expiry = D(l.Expiry),
            unitOfMeasure = l.UnitOfMeasure,
            variantCode = l.VariantCode,
            receiptsOrShipments = l.ReceiptsOrShipments.Select(rf => new
            {
                docNo = rf.DocNo,
                lineNo = rf.LineNo,
                ileNo = rf.IleNo,
                qty = rf.Qty,
                qtyCredited = rf.QtyCredited,
                qtyUndone = rf.QtyUndone,
                openToCredit = rf.OpenToCredit
            }).ToList()
        }).ToList()
    };

    static object DocRefOut(GlBook gl, GlDoc d) => new
    {
        no = d.No,
        kind = d.Kind.ToString(),
        type = d.Kind.Text(),
        date = D(d.Date),
        register = d.RegisterNo,
        entriesCount = gl.Entries.Count(e => e.DocId == d.Id)
    };

    static List<object> ListNotes(GlBook gl, bool isDebitNote, string? side, string? status)
    {
        bool? wantSales = string.IsNullOrWhiteSpace(side) ? null : IsSalesSide(side);
        var st = status?.Trim().ToLowerInvariant();
        var includeDrafts = st is null or "" or "all" or "draft" or "草稿";
        var includePosted = st is null or "" or "all" or "posted" or "已过账";

        var result = new List<object>();
        if (includeDrafts)
        {
            var drafts = gl.M.NoteDrafts
                .Where(n => n.Kind.IsDebitNote() == isDebitNote
                    && n.Status == NoteStatus.Draft
                    && (wantSales == null || n.Kind.IsSales() == wantSales.Value))
                .OrderByDescending(n => n.Date).ThenByDescending(n => n.Id);
            foreach (var n in drafts) result.Add(DraftOut(gl, n));
        }
        if (includePosted)
        {
            var posted = gl.Docs
                .Where(d => d.Posted
                    && (isDebitNote
                        ? d.Kind is GlKind.SalesDebitNote or GlKind.PurchaseDebitNote
                        : d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo)
                    && (wantSales == null || (d.Kind is GlKind.SalesCreditMemo or GlKind.SalesDebitNote) == wantSales.Value))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id);
            foreach (var d in posted) result.Add(PostedNoteOut(gl, d));
        }
        return result;
    }

    static object GetNote(GlBook gl, bool isDebitNote, string no)
    {
        var draft = gl.M.NoteDrafts.FirstOrDefault(x => x.No.Equals(no, StringComparison.OrdinalIgnoreCase) && x.Kind.IsDebitNote() == isDebitNote);
        if (draft != null)
        {
            if (draft.Status == NoteStatus.Posted && !string.IsNullOrWhiteSpace(draft.PostedDocNo) && gl.Doc(draft.PostedDocNo) is { } postedDoc)
                return PostedNoteOut(gl, postedDoc);
            return DraftOut(gl, draft);
        }

        var doc = gl.Doc(no);
        if (doc != null && doc.Posted && (isDebitNote
            ? doc.Kind is GlKind.SalesDebitNote or GlKind.PurchaseDebitNote
            : doc.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo))
            return PostedNoteOut(gl, doc);

        throw new NotFoundDomainException($"找不到{(isDebitNote ? "借项通知单" : "贷项通知单")}：{no}");
    }

    public static void MapNotesAndReturnsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ==================== Credit Memos (SCM / PCM) ====================

        api.MapGet("/credit-memos", (HttpContext http, string? side, string? status) =>
            Do(http, Permissions.TradeRead, gl => ListNotes(gl, isDebitNote: false, side, status)));

        api.MapGet("/credit-memos/{no}", (HttpContext http, string no) =>
            Do(http, Permissions.TradeRead, gl => GetNote(gl, isDebitNote: false, no)));

        api.MapPost("/credit-memos", (HttpContext http, NoteDraftReq r) =>
        {
            var kind = NoteText.ParseCreditSide(r.Side);
            var perm = kind.IsSales() ? Permissions.ArWrite : Permissions.ApWrite;
            return W(http, perm,
                gl => DraftCreateApproval(gl, kind, r),
                gl =>
                {
                    var draft = NoteOps.NewNoteDraft(gl, kind, r);
                    if (!r.PostImmediately) return DraftOut(gl, draft);
                    var (_, doc) = NoteOps.PostNoteDraft(gl, draft.No);
                    return PostedNoteOut(gl, doc);
                });
        });

        api.MapPost("/credit-memos/copy-from-invoice", (HttpContext http, CopyFromInvoiceReq r) =>
            W(http, CopyPerm(r),
                gl => CopyApproval(gl, isDebitNote: false, r),
                gl =>
                {
                    var orig = gl.Doc(r.InvoiceNo) ?? throw new NotFoundDomainException($"找不到原发票：{r.InvoiceNo}");
                    var kind = orig.Kind == GlKind.SalesInvoice ? NoteDocKind.SalesCreditMemo : NoteDocKind.PurchaseCreditMemo;
                    var draft = NoteOps.CopyFromInvoice(gl, kind, r);
                    if (!r.PostImmediately) return DraftOut(gl, draft);
                    var (_, doc) = NoteOps.PostNoteDraft(gl, draft.No);
                    return PostedNoteOut(gl, doc);
                }));

        api.MapPut("/credit-memos/{no}", (HttpContext http, string no, NoteDraftReq r) =>
            WExempt(http, NoteWritePermByNo(no), "贷项通知单草稿修改",
                gl => DraftOut(gl, NoteOps.UpdateNoteDraft(gl, no, r))));

        api.MapDelete("/credit-memos/{no}", (HttpContext http, string no) =>
            WExempt(http, NoteWritePermByNo(no), "贷项通知单草稿删除",
                gl => { NoteOps.DeleteNoteDraft(gl, no); return new { deleted = no }; }));

        api.MapPost("/credit-memos/{no}/post", (HttpContext http, string no, PostNoteReq? r) =>
            W(http, NoteWritePermByNo(no),
                gl => DraftPostApproval(gl, no),
                gl =>
                {
                    var (_, doc) = NoteOps.PostNoteDraft(gl, no, r);
                    return PostedNoteOut(gl, doc);
                }));

        api.MapPost("/credit-memos/{no}/apply", (HttpContext http, string no, ApplyCreditMemoReq r) =>
            WExempt(http, ApplyPermByNo(no), "贷项通知单核销", gl =>
            {
                var (appNo, cmEntry) = NoteOps.ApplyCreditMemo(gl, no, r);
                return new
                {
                    applicationNo = appNo,
                    documentNo = cmEntry.DocNo,
                    entryNo = cmEntry.No,
                    open = cmEntry.Open,
                    remainingAmount = cmEntry.Remaining,
                    remainingAmountLcy = cmEntry.RemainingLcy
                };
            }));

        // ==================== Debit Notes (SDN / PDN) ====================

        api.MapGet("/debit-notes", (HttpContext http, string? side, string? status) =>
            Do(http, Permissions.TradeRead, gl => ListNotes(gl, isDebitNote: true, side, status)));

        api.MapGet("/debit-notes/{no}", (HttpContext http, string no) =>
            Do(http, Permissions.TradeRead, gl => GetNote(gl, isDebitNote: true, no)));

        api.MapPost("/debit-notes", (HttpContext http, NoteDraftReq r) =>
        {
            var kind = NoteText.ParseDebitSide(r.Side);
            var perm = kind.IsSales() ? Permissions.ArWrite : Permissions.ApWrite;
            return W(http, perm,
                gl => DraftCreateApproval(gl, kind, r),
                gl =>
                {
                    var draft = NoteOps.NewNoteDraft(gl, kind, r);
                    if (!r.PostImmediately) return DraftOut(gl, draft);
                    var (_, doc) = NoteOps.PostNoteDraft(gl, draft.No);
                    return PostedNoteOut(gl, doc);
                });
        });

        api.MapPost("/debit-notes/copy-from-invoice", (HttpContext http, CopyFromInvoiceReq r) =>
            W(http, CopyPerm(r),
                gl => CopyApproval(gl, isDebitNote: true, r),
                gl =>
                {
                    var orig = gl.Doc(r.InvoiceNo) ?? throw new NotFoundDomainException($"找不到原发票：{r.InvoiceNo}");
                    var kind = orig.Kind == GlKind.SalesInvoice ? NoteDocKind.SalesDebitNote : NoteDocKind.PurchaseDebitNote;
                    var draft = NoteOps.CopyFromInvoice(gl, kind, r);
                    if (!r.PostImmediately) return DraftOut(gl, draft);
                    var (_, doc) = NoteOps.PostNoteDraft(gl, draft.No);
                    return PostedNoteOut(gl, doc);
                }));

        api.MapPut("/debit-notes/{no}", (HttpContext http, string no, NoteDraftReq r) =>
            WExempt(http, NoteWritePermByNo(no), "借项通知单草稿修改",
                gl => DraftOut(gl, NoteOps.UpdateNoteDraft(gl, no, r))));

        api.MapDelete("/debit-notes/{no}", (HttpContext http, string no) =>
            WExempt(http, NoteWritePermByNo(no), "借项通知单草稿删除",
                gl => { NoteOps.DeleteNoteDraft(gl, no); return new { deleted = no }; }));

        api.MapPost("/debit-notes/{no}/post", (HttpContext http, string no, PostNoteReq? r) =>
            W(http, NoteWritePermByNo(no),
                gl => DraftPostApproval(gl, no),
                gl =>
                {
                    var (_, doc) = NoteOps.PostNoteDraft(gl, no, r);
                    return PostedNoteOut(gl, doc);
                }));

        // ==================== Return Orders (SRO / PRO) ====================

        api.MapGet("/return-orders", (HttpContext http, string? side) =>
            Do(http, Permissions.TradeRead, gl =>
            {
                ReturnOrderSide? filter = string.IsNullOrWhiteSpace(side) ? null : ReturnOrderText.ParseSide(side);
                return gl.M.ReturnOrders
                    .Where(o => filter == null || o.Side == filter.Value)
                    .OrderByDescending(o => o.Date).ThenByDescending(o => o.Id)
                    .Select(o => ReturnOrderOut(gl, o)).ToList();
            }));

        api.MapGet("/return-orders/{no}", (HttpContext http, string no) =>
            Do(http, Permissions.TradeRead, gl => ReturnOrderOut(gl, ReturnOrderOps.Order(gl.M, no))));

        api.MapPost("/return-orders", (HttpContext http, ReturnOrderReq r) =>
            WExempt(http, Permissions.TradeWrite, "退货订单草稿",
                gl => ReturnOrderOut(gl, ReturnOrderOps.NewReturnOrder(gl, r))));

        api.MapPost("/return-orders/{no}/receive", (HttpContext http, string no, ReturnActionReq? r) =>
            W(http, Permissions.TradeWrite,
                gl => ReturnFulfillApproval(gl, no, r),
                gl => DocRefOut(gl, ReturnOrderOps.ReceiveSalesReturn(gl, no, r))));

        api.MapPost("/return-orders/{no}/ship", (HttpContext http, string no, ReturnActionReq? r) =>
            W(http, Permissions.TradeWrite,
                gl => ReturnFulfillApproval(gl, no, r),
                gl => DocRefOut(gl, ReturnOrderOps.ShipPurchaseReturn(gl, no, r))));

        api.MapPost("/return-orders/{no}/credit", (HttpContext http, string no, ReturnActionReq? r) =>
            W(http, Permissions.TradeWrite,
                gl => ReturnCreditApproval(gl, no, r),
                gl => PostedNoteOut(gl, ReturnOrderOps.CreditReturnOrder(gl, no, r))));

        api.MapPost("/return-receipts/{no}/undo", (HttpContext http, string no, UndoLinesReq? r) =>
            WExempt(http, Permissions.TradeWrite, "撤销销售退货收货",
                gl => DocRefOut(gl, ReturnOrderOps.UndoReturnReceipt(gl, no, r))));

        api.MapPost("/return-shipments/{no}/undo", (HttpContext http, string no, UndoLinesReq? r) =>
            WExempt(http, Permissions.TradeWrite, "撤销采购退货发货",
                gl => DocRefOut(gl, ReturnOrderOps.UndoReturnShipment(gl, no, r))));

        // ==================== Returned Not Credited Report ====================

        api.MapGet("/reports/returned-not-credited", (HttpContext http, DateTime? asOf) =>
            Do(http, Permissions.InventoryRead, gl =>
            {
                var date = (asOf ?? gl.Today()).Date;
                var rows = gl.ReturnedNotCredited(date);
                return new
                {
                    asOf = D(date),
                    lines = rows.Select(r => new
                    {
                        side = r.Side,
                        docNo = r.Doc.No,
                        docType = r.Doc.Kind.Text(),
                        date = D(r.Ile.Date),
                        contact = gl.M.ContactById(r.Doc.ContactId)?.Name,
                        item = gl.M.ItemById(r.Ile.ItemId)?.Name,
                        itemLedgerEntryNo = r.Ile.No,
                        qtyReturned = r.QtyReturned,
                        qtyCredited = r.QtyCredited,
                        qtyNotCredited = r.Open,
                        expectedCostOpen = r.ExpectedOpen
                    }).ToList(),
                    totalSalesReturnExpected = rows.Where(r => r.Side == "SalesReturn").Sum(r => r.ExpectedOpen),
                    totalPurchaseReturnExpected = rows.Where(r => r.Side == "PurchaseReturn").Sum(r => r.ExpectedOpen)
                };
            }));
    }
}
