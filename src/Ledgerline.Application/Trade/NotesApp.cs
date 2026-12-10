using Ledgerline.Application.Governance;
using Ledgerline.Application.Ledger;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

/// Credit / debit memos (SCM/PCM, SDN/PDN), return orders (SRO/PRO -> receive / ship -> credit memo, can be undone), returned-not-invoiced report.
/// Every method first goes through BookCommandExecutor (permissions, lock, and for those to be posted, approval first), writes are then audited; it returns read-only data.
public sealed class NotesApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    // ---------- Memos ----------

    public IReadOnlyList<NoteView> Notes(Caller c, bool isDebitNote, string? side, string? status) =>
        exec.Read(c, Permissions.TradeRead, gl => ListNotes(gl, isDebitNote, side, status));

    public NoteView Note(Caller c, bool isDebitNote, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => GetNote(gl, isDebitNote, no));

    /// Create a new memo draft; with PostImmediately it posts directly (approval first).
    public NoteView NewNote(Caller c, bool isDebitNote, NoteDraftReq r)
    {
        var kind = isDebitNote ? NoteText.ParseDebitSide(r.Side) : NoteText.ParseCreditSide(r.Side);
        return exec.Write(c, kind.IsSales() ? Permissions.ArWrite : Permissions.ApWrite,
            ApprovalRequirement.Check(gl => DraftCreateApproval(gl, kind, r)), r.PostImmediately
                ? (isDebitNote ? AuditAction.TradeDebitNotePosted : AuditAction.TradeCreditMemoPosted)
                : (isDebitNote ? AuditAction.TradeDebitNoteCreated : AuditAction.TradeCreditMemoCreated), gl =>
            {
                var draft = NoteOps.NewNoteDraft(gl, kind, r);
                if (!r.PostImmediately) return (NoteView)DraftOf(gl, draft);
                var (_, doc) = NoteOps.PostNoteDraft(gl, draft.No);
                return PostedOf(gl, doc);
            }, NoteNo);
    }

    /// Create a memo by copying from the original invoice; with PostImmediately it posts directly.
    public NoteView CopyFromInvoice(Caller c, bool isDebitNote, CopyFromInvoiceReq r) =>
        exec.Write(c, CopyPerm(r), ApprovalRequirement.Check(gl => CopyApproval(gl, isDebitNote, r)),
            r.PostImmediately
                ? (isDebitNote ? AuditAction.TradeDebitNoteCopiedAndPosted : AuditAction.TradeCreditMemoCopiedAndPosted)
                : (isDebitNote ? AuditAction.TradeDebitNoteCopied : AuditAction.TradeCreditMemoCopied), gl =>
            {
                var orig = gl.Doc(r.InvoiceNo) ?? throw new NotFoundDomainException(L.T("Original invoice not found: {0}", r.InvoiceNo));
                var isSales = orig.Kind == GlKind.SalesInvoice;
                var kind = isDebitNote
                    ? (isSales ? NoteDocKind.SalesDebitNote : NoteDocKind.PurchaseDebitNote)
                    : (isSales ? NoteDocKind.SalesCreditMemo : NoteDocKind.PurchaseCreditMemo);
                var draft = NoteOps.CopyFromInvoice(gl, kind, r);
                if (!r.PostImmediately) return (NoteView)DraftOf(gl, draft);
                var (_, doc) = NoteOps.PostNoteDraft(gl, draft.No);
                return PostedOf(gl, doc);
            }, NoteNo);

    public DraftNoteView UpdateNote(Caller c, bool isDebitNote, string no, NoteDraftReq r) =>
        exec.Write(c, NoteWritePermByNo(no), ApprovalRequirement.Exempt(isDebitNote ? L.T("Debit memo draft change") : L.T("Credit memo draft change")),
            isDebitNote ? AuditAction.TradeDebitNoteSaved : AuditAction.TradeCreditMemoSaved, gl => DraftOf(gl, NoteOps.UpdateNoteDraft(gl, no, r)), v => v.No);

    public DeletedView<string> DeleteNote(Caller c, bool isDebitNote, string no) =>
        exec.Write(c, NoteWritePermByNo(no), ApprovalRequirement.Exempt(isDebitNote ? L.T("Debit memo draft deletion") : L.T("Credit memo draft deletion")),
            isDebitNote ? AuditAction.TradeDebitNoteDeleted : AuditAction.TradeCreditMemoDeleted, gl =>
            {
                NoteOps.DeleteNoteDraft(gl, no);
                return new DeletedView<string>(no);
            }, v => v.Deleted);

    public PostedNoteView PostNote(Caller c, bool isDebitNote, string no, PostNoteReq? r) =>
        exec.Write(c, NoteWritePermByNo(no), ApprovalRequirement.Check(gl => DraftPostApproval(gl, no)),
            isDebitNote ? AuditAction.TradeDebitNotePosted : AuditAction.TradeCreditMemoPosted, gl =>
        {
            var (_, doc) = NoteOps.PostNoteDraft(gl, no, r);
            return PostedOf(gl, doc);
        }, v => $"{no} → {v.No}");

    // ---------- Memo card (the page saves as you fill in, and checks only at posting) ----------

    /// One memo draft (both unposted and posted ones are given); not found when it is not of this kind.
    public DraftNoteView NoteDraft(Caller c, bool isDebitNote, string no) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var d = NoteOps.Draft(gl.M, no);
            if (d.Kind.IsDebitNote() != isDebitNote) throw new NotFoundDomainException(L.T("{0} not found: {1}", (isDebitNote ? L.T("Debit memo") : L.T("Credit memo")), no));
            return DraftOf(gl, d);
        });

    /// Save the draft: no = null creates a new one; the party and lines may be incomplete, and are checked only at posting.
    public DraftNoteView SaveNote(Caller c, bool isDebitNote, string? no, NoteDraftReq r)
    {
        var kind = isDebitNote ? NoteText.ParseDebitSide(r.Side) : NoteText.ParseCreditSide(r.Side);
        return exec.Write(c, kind.IsSales() ? Permissions.ArWrite : Permissions.ApWrite,
            ApprovalRequirement.Exempt(isDebitNote ? L.T("Debit memo draft change") : L.T("Credit memo draft change")),
            isDebitNote ? AuditAction.TradeDebitNoteSaved : AuditAction.TradeCreditMemoSaved,
            gl => DraftOf(gl, NoteOps.SaveNoteDraft(gl, kind, no, r)), v => v.No);
    }

    /// The posting confirmation (PostPreviewDialog) of a memo draft: the same trial posting, the entries it would write as Find entries shows them.
    public PostPreviewView NotePostPreview(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => PostPreviewView.Of(gl, NoteOps.PreviewNoteDraft(gl, no)));

    /// The draft's totals: trial-post the draft once (the same path as posting, and for a correction the original is reversed first), and take the total including tax from the party entry; tax amount = total including tax - excluding tax.
    public NoteTotalsView NoteTotals(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var d = NoteOps.Draft(gl.M, no);
            var baseCur = gl.M.Company.Currency;
            var cur = d.Currency == "" ? baseCur : d.Currency;
            var net = d.Lines.Sum(l => l.Amount);
            var p = NoteOps.PreviewNoteDraft(gl, no);
            var cv = p.Error == null ? p.Cv.LastOrDefault() : null;
            if (cv == null) return new NoteTotalsView(p.Error ?? L.T("The trial posting produced no customer/vendor entries"), net, 0m, net, cur, null, baseCur);
            var total = Math.Abs(cv.Amount);
            return new NoteTotalsView(null, net, total - net, total, cur, d.Currency == "" ? null : Math.Abs(cv.AmountLcy), baseCur,
                TradeViews.ParallelTotals(gl, p));
        });

    /// What the memo card needs to pick from (read-only for the UI).
    public NoteCardData NoteCardPage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new NoteCardData(Parties(gl), gl.M.Locations.Select(l => l.Name).ToList(),
            gl.M.Currencies.Select(x => x.Code).ToList(), gl.M.Company.Currency, TaxPicks(gl), Reasons(gl),
            gl.M.ItemCharges.OrderBy(x => x.No).Select(x => new ItemChargePick(x.No, x.Description)).ToList(),
            gl.Docs.Posted().Where(d => d.Kind is GlKind.PurchaseReceipt or GlKind.PurchaseInvoice && gl.Iles.AnyInboundOfDoc(d.Id))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
                .Select(d => new InboundDocPick(d.No, d.Kind.Text(), gl.M.ContactById(d.ContactId)?.Name ?? "", D(d.Date))).ToList(),
            InvoicePicks(gl), LedgerApp.DefaultPostDateOf(gl), DefaultLoc(gl)));

    /// The item lines selectable when copying from a posted invoice: for credit memos / return orders by the quantity that can still be credited (invoiced quantity less what was already credited / returned), for debit memos by the invoiced quantity.
    public IReadOnlyList<InvoiceCopyLineView> InvoiceCopyLines(Caller c, string invoiceNo, bool forDebitNote) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var orig = gl.Doc(invoiceNo.Trim()) ?? throw new NotFoundDomainException(L.T("Original invoice not found: {0}", invoiceNo));
            if (!orig.Posted || orig.Kind is not (GlKind.SalesInvoice or GlKind.PurchaseInvoice))
                throw new ValidationDomainException(L.T("{0} is not a posted sales / purchase invoice", orig.No));
            var returned = gl.ReturnedQtys(orig);
            var list = new List<InvoiceCopyLineView>();
            for (var i = 0; i < orig.Lines.Count; i++)
            {
                var ol = orig.Lines[i];
                if (ol.ChargeNo != null || ol.ItemId == 0) continue;
                var item = gl.M.ItemById(ol.ItemId);
                var qty = Math.Abs(ol.Qty);
                var open = forDebitNote ? qty : qty - returned.GetValueOrDefault(i);
                var ile = ol.ShipmentIleNo != 0 ? ol.ShipmentIleNo : ol.ReceiptIleNo != 0 ? ol.ReceiptIleNo : ol.IleNo;
                list.Add(new InvoiceCopyLineView(i + 1, ol.ItemId, item?.Name, item?.Type == ItemType.Inventory, qty, Math.Max(0m, open), ol.Price,
                    Taxes(gl, ol.TaxIds), ol.LotNo, ol.SerialNo, D(ol.Expiry), ol.UnitOfMeasure ?? item?.Unit, ol.VariantCode, ile));
            }
            return list;
        });

    public CreditMemoAppliedView ApplyCreditMemo(Caller c, string no, ApplyCreditMemoReq r) =>
        exec.Write(c, ApplyPermByNo(no), ApprovalRequirement.Exempt(L.T("Credit memo application")), AuditAction.TradeCreditMemoApplied, gl =>
        {
            var (appNo, e) = NoteOps.ApplyCreditMemo(gl, no, r);
            return new CreditMemoAppliedView(appNo, e.DocNo, e.No, e.Open, e.Remaining, e.RemainingLcy);
        }, v => $"{v.DocumentNo} #{v.ApplicationNo}");

    // ---------- Return orders ----------

    public IReadOnlyList<ReturnOrderView> ReturnOrders(Caller c, string? side) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            ReturnOrderSide? filter = string.IsNullOrWhiteSpace(side) ? null : ReturnOrderText.ParseSide(side);
            return gl.M.ReturnOrders.ScanAll()
                .Where(o => filter == null || o.Side == filter.Value)
                .OrderByDescending(o => o.Date).ThenByDescending(o => o.Id)
                .Select(o => ReturnOrderOf(gl, o)).ToList();
        });

    public ReturnOrderView ReturnOrder(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => ReturnOrderOf(gl, ReturnOrderOps.Order(gl.M, no)));

    public ReturnOrderView NewReturnOrder(Caller c, ReturnOrderReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Return order draft")), AuditAction.TradeReturnOrderCreated,
            gl => ReturnOrderOf(gl, ReturnOrderOps.NewReturnOrder(gl, r)), v => v.No);

    /// Save a return order (the page saves as you fill in): no = null creates a new one; it can be changed only if nothing was received / shipped / credited yet. The party and lines may be incomplete, and are checked only on receive / ship / credit memo.
    public ReturnOrderView SaveReturnOrder(Caller c, string? no, ReturnOrderReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Return order draft")), AuditAction.TradeReturnOrderSaved,
            gl => ReturnOrderOf(gl, ReturnOrderOps.SaveReturnOrder(gl, no, r)), v => v.No);

    /// Delete a return order: only one that has not been received / shipped / credited yet.
    public DeletedView<string> DeleteReturnOrder(Caller c, string no) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Return order draft")), AuditAction.TradeReturnOrderDeleted,
            gl => new DeletedView<string>(ReturnOrderOps.DeleteReturnOrder(gl.M, no).No), v => v.Deleted);

    /// What the return order card needs to pick from (read-only for the UI).
    public ReturnCardData ReturnCardPage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new ReturnCardData(Parties(gl), gl.M.Locations.Select(l => l.Name).ToList(),
            gl.M.Currencies.Select(x => x.Code).ToList(), gl.M.Company.Currency, TaxPicks(gl), Reasons(gl), InvoicePicks(gl),
            LedgerApp.DefaultPostDateOf(gl), DefaultLoc(gl)));

    public ReturnDocView ReceiveReturn(Caller c, string no, ReturnActionReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ReturnFulfillApproval(gl, no, r)), AuditAction.TradeReturnOrderReceived,
            gl => ReturnDoc(gl, ReturnOrderOps.ReceiveSalesReturn(gl, no, r)), v => $"{no} → {v.No}");

    public ReturnDocView ShipReturn(Caller c, string no, ReturnActionReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ReturnFulfillApproval(gl, no, r)), AuditAction.TradeReturnOrderShipped,
            gl => ReturnDoc(gl, ReturnOrderOps.ShipPurchaseReturn(gl, no, r)), v => $"{no} → {v.No}");

    public PostedNoteView CreditReturn(Caller c, string no, ReturnActionReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ReturnCreditApproval(gl, no, r)), AuditAction.TradeReturnOrderCredited,
            gl => PostedOf(gl, ReturnOrderOps.CreditReturnOrder(gl, no, r)), v => $"{no} → {v.No}");

    /// The posting confirmation (PostPreviewDialog) of a return order step: a trial run of crediting it, or of receiving (sales) / shipping
    /// (purchase) the returned goods, with the same lines.
    public PostPreviewView ReturnPostPreview(Caller c, string no, bool credit, bool sales, ReturnActionReq r) =>
        exec.Read(c, Permissions.TradeRead, gl => PostPreviewView.Of(gl, gl.DryRunKeeping(no, gl.M.ReturnOrders.ByNo(no, true), () => credit
            ? (object?)ReturnOrderOps.CreditReturnOrder(gl, no, r)
            : sales ? ReturnOrderOps.ReceiveSalesReturn(gl, no, r) : ReturnOrderOps.ShipPurchaseReturn(gl, no, r))));

    public ReturnDocView UndoReturnReceipt(Caller c, string no, UndoLinesReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Undo sales return receipt")), AuditAction.TradeReturnReceiptUndone,
            gl => ReturnDoc(gl, ReturnOrderOps.UndoReturnReceipt(gl, no, r)), v => $"{no} → {v.No}");

    public ReturnDocView UndoReturnShipment(Caller c, string no, UndoLinesReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Undo purchase return shipment")), AuditAction.TradeReturnShipmentUndone,
            gl => ReturnDoc(gl, ReturnOrderOps.UndoReturnShipment(gl, no, r)), v => $"{no} → {v.No}");

    // ---------- Returned, not invoiced ----------

    public ReturnedNotCreditedView ReturnedNotCredited(Caller c, DateTime? asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var date = (asOf ?? gl.Today()).Date;
            var rows = gl.ReturnedNotCredited(date);
            return new ReturnedNotCreditedView(D(date),
                rows.Select(r => new ReturnedNotCreditedLine(r.Side, r.Doc.No, r.Doc.Kind.Text(), D(r.Ile.Date), gl.M.ContactById(r.Doc.ContactId)?.Name,
                    gl.M.ItemById(r.Ile.ItemId)?.Name, r.Ile.No, r.QtyReturned, r.QtyCredited, r.Open, r.ExpectedOpen)).ToList(),
                rows.Where(r => r.Side == "SalesReturn").Sum(r => r.ExpectedOpen),
                rows.Where(r => r.Side == "PurchaseReturn").Sum(r => r.ExpectedOpen));
        });

    // ---------- UI ----------

    /// The credit / debit memo page (read-only for the UI): drafts (not yet posted), posted memos, the party entries and the number of the document reversed for each posted document (by document system id),
    /// parties, posted sales / purchase invoices (newest first), purchase receipts / invoices that have an inbound quantity (newest first), detail accounts (sorted by code),
    /// items and tax codes that are not blocked, warehouses, default warehouse name, item charges, open invoice / debit-memo party entries, the name table, company name.
    public NotePageData NotePage(Caller c, bool isDebitNote) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var drafts = gl.M.NoteDrafts.ScanAll().Where(n => n.Kind.IsDebitNote() == isDebitNote && n.Status == NoteStatus.Draft).ToList();
            var posted = gl.Docs.Posted().Where(d => (isDebitNote
                ? d.Kind is GlKind.SalesDebitNote or GlKind.PurchaseDebitNote
                : d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo)).ToList();
            var cv = new Dictionary<int, CvEntry>();
            foreach (var d in posted)
                if (gl.CvEntries.OfDoc(d.Id, d.No).FirstOrDefault() is { } e) cv[d.Id] = e;
            var appliesTo = posted.Where(d => d.AppliesToDocId != 0).ToDictionary(d => (int)d.Id, d => gl.Doc(d.AppliesToDocId)?.No);
            var invoices = gl.Docs.Posted().Where(d => d.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice)
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).ToList();
            var inbound = gl.Docs.Posted().Where(d => d.Kind is GlKind.PurchaseReceipt or GlKind.PurchaseInvoice
                    && gl.Iles.AnyInboundOfDoc(d.Id))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).ToList();
            var accounts = gl.M.Accounts.Where(a => gl.InfoOf(a.Id).Type == AccType.Posting).OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
            var open = gl.CvEntries.OpenWithBalance(CvDocType.Invoice, CvDocType.DebitNote).ToList();
            return new NotePageData(gl.Company.Name, drafts, posted, cv, appliesTo, gl.M.Contacts.ScanAll().ToList(), invoices, inbound, accounts,
                gl.M.Items.ScanAll().Where(i => !i.Blocked).ToList(), gl.M.Taxes.Where(t => !t.Blocked).ToList(), gl.M.Locations.ToList(),
                gl.M.InvSetup.DefaultLocationId != 0 ? gl.M.LocName(gl.M.InvSetup.DefaultLocationId) : gl.M.Locations.FirstOrDefault()?.Name,
                gl.M.ItemCharges.ToList(), open, NamesView.Of(gl));
        });

    /// The return order page (read-only for the UI): return orders (newest first), the cut-off date of returned-not-invoiced (when asOf is empty, the later of the latest posted document date and the default posting date)
    /// and the returned-not-invoiced rows on that day, parties, posted documents (newest first), inventory items that are not blocked (by number), warehouses, default warehouse name, the name table, company name.
    public ReturnPageData ReturnPage(Caller c, DateTime? asOf) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var def = LedgerApp.DefaultPostDateOf(gl);
            var maxDoc = gl.Docs.Posted().Select(d => d.Date).DefaultIfEmpty(def).Max();
            var date = asOf ?? (maxDoc > def ? maxDoc : def);
            return new ReturnPageData(gl.Company.Name, gl.M.ReturnOrders.ScanAll().OrderByDescending(o => o.Date).ThenByDescending(o => o.Id).ToList(),
                date, gl.ReturnedNotCredited(date), gl.M.Contacts.ScanAll().ToList(),
                gl.Docs.Posted().OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).ToList(),
                gl.M.Items.ScanAll().Where(i => i.Type == ItemType.Inventory && !i.Blocked).OrderBy(i => i.No).ToList(), gl.M.Locations.ToList(),
                gl.M.InvSetup.DefaultLocationId != 0 ? gl.M.LocName(gl.M.InvSetup.DefaultLocationId) : gl.M.Locations.FirstOrDefault()?.Name ?? "",
                NamesView.Of(gl), gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, i => i.No));
        });

    // ---------- Permissions, approval ----------

    static string NoteNo(NoteView v) => v switch { DraftNoteView d => d.No, PostedNoteView p => p.No, _ => "" };

    static bool IsSalesSide(string? side) => L.Norm(side?.Trim().ToLowerInvariant()) is "sales" or "sale" or "customer" or "Sales";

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

    // ---------- Copying data (only called inside the lock) ----------

    static List<NoteView> ListNotes(GlBook gl, bool isDebitNote, string? side, string? status)
    {
        bool? wantSales = string.IsNullOrWhiteSpace(side) ? null : IsSalesSide(side);
        var st = status?.Trim().ToLowerInvariant();
        var includeDrafts = L.Norm(st) is null or "" or "all" or "draft" or "Draft";
        var includePosted = L.Norm(st) is null or "" or "all" or "posted" or "Posted";

        var result = new List<NoteView>();
        if (includeDrafts)
        {
            var drafts = gl.M.NoteDrafts.ScanAll()
                .Where(n => n.Kind.IsDebitNote() == isDebitNote
                    && n.Status == NoteStatus.Draft
                    && (wantSales == null || n.Kind.IsSales() == wantSales.Value))
                .OrderByDescending(n => n.Date).ThenByDescending(n => n.Id);
            foreach (var n in drafts) result.Add(DraftOf(gl, n));
        }
        if (includePosted)
        {
            var posted = gl.Docs.ScanAll()
                .Where(d => d.Posted
                    && (isDebitNote
                        ? d.Kind is GlKind.SalesDebitNote or GlKind.PurchaseDebitNote
                        : d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo)
                    && (wantSales == null || (d.Kind is GlKind.SalesCreditMemo or GlKind.SalesDebitNote) == wantSales.Value))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id);
            foreach (var d in posted) result.Add(PostedOf(gl, d));
        }
        return result;
    }

    static NoteView GetNote(GlBook gl, bool isDebitNote, string no)
    {
        var draft = gl.M.NoteDrafts.ByNo(no, true) is { } nd0 && nd0.Kind.IsDebitNote() == isDebitNote ? nd0 : null;
        if (draft != null)
        {
            if (draft.Status == NoteStatus.Posted && !string.IsNullOrWhiteSpace(draft.PostedDocNo) && gl.Doc(draft.PostedDocNo) is { } postedDoc)
                return PostedOf(gl, postedDoc);
            return DraftOf(gl, draft);
        }

        var doc = gl.Doc(no);
        if (doc != null && doc.Posted && (isDebitNote
            ? doc.Kind is GlKind.SalesDebitNote or GlKind.PurchaseDebitNote
            : doc.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo))
            return PostedOf(gl, doc);

        throw new NotFoundDomainException(L.T("{0} not found: {1}", (isDebitNote ? L.T("Debit memo") : L.T("Credit memo")), no));
    }

    static List<string> Taxes(GlBook gl, IEnumerable<int> ids) =>
        ids.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList();

    static List<PartyPick> Parties(GlBook gl) => gl.M.Contacts.Parties().OrderBy(x => x.Name)
        .Select(x => new PartyPick(x.Id, x.Name, x.IsCustomer, x.IsVendor, x.Currency)).ToList();

    static List<TaxPick> TaxPicks(GlBook gl) =>
        gl.M.Taxes.Where(t => !t.Blocked).OrderBy(t => t.Code).Select(t => new TaxPick(t.Code, t.Name, t.Rate)).ToList();

    static List<ReasonPick> Reasons(GlBook gl) =>
        gl.M.ReasonCodes.OrderBy(x => x.Code).Select(x => new ReasonPick(x.Code, x.Description)).ToList();

    static List<NoteInvoicePick> InvoicePicks(GlBook gl) =>
        gl.Docs.Posted().Where(d => d.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice)
            .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
            .Select(d => new NoteInvoicePick(d.No, d.Kind == GlKind.SalesInvoice ? "sales" : "purchase", gl.M.ContactById(d.ContactId)?.Name ?? "",
                D(d.Date), d.Currency == "" ? null : d.Currency, d.LocationId == 0 ? null : gl.M.LocName(d.LocationId))).ToList();

    static string? DefaultLoc(GlBook gl) => gl.M.DefaultLocationForNew != 0 ? gl.M.LocName(gl.M.DefaultLocationForNew) : null;

    static DraftNoteView DraftOf(GlBook gl, NoteDraft n) => new DraftNoteView(n.Id, n.No, n.Kind.ToString(), n.Kind.Text(), n.Kind.IsSales() ? "sales" : "purchase",
        n.Status.ToString(), n.Status.Text(), true, n.ContactId.Value, gl.M.ContactById(n.ContactId.Value)?.Name, D(n.Date),
        n.LocationId.IsNone ? null : gl.M.LocName(n.LocationId.Value), n.Currency == "" ? null : n.Currency, n.ExtDocNo == "" ? null : n.ExtDocNo,
        n.AppliesToDocNo == "" ? null : n.AppliesToDocNo, n.ReasonCode == "" ? null : n.ReasonCode, n.ExactCostReversing,
        n.PostedDocNo == "" ? null : n.PostedDocNo, n.Lines.Sum(l => l.Amount),
        n.Lines.Select(l => new DraftNoteLineView(l.LineNo, l.LineType, l.ItemId == 0 ? null : l.ItemId, l.ItemId == 0 ? null : gl.M.ItemById(l.ItemId)?.Name,
            l.AccountId == 0 ? null : l.AccountId, l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), l.ChargeNo, l.Description, l.Qty, l.UnitPrice,
            l.Amount, Taxes(gl, l.TaxIds), l.LotNo, l.SerialNo, D(l.Expiry), l.UnitOfMeasure, l.VariantCode, l.AssignToDocs.ToList(), l.AssignMethod == ChargeAssignMethod.None ? null : l.AssignMethod,
            l.OrigLine < 0 ? null : l.OrigLine + 1, l.OrigIleNo == 0 ? null : l.OrigIleNo, l.Dept, l.Project, l.LineDiscountPct)).ToList(),
        n.Dept, n.Project, D(n.VatDate), n.Comment == "" ? null : n.Comment, D(n.DueDate), D(n.DocumentDate), n.CurrencyRate, n.PricesIncludeTax, n.Salesperson, n.ShipTo, n.BillTo,
        n.ParallelRates?.ToDictionary(kv => kv.Key, kv => kv.Value)) with { Version = n.Version };

    static PostedNoteView PostedOf(GlBook gl, GlDoc d)
    {
        var draft = gl.M.NoteDrafts.ByPostedDocNo(d.No, true);
        var isSales = d.Kind is GlKind.SalesCreditMemo or GlKind.SalesDebitNote;
        var cv = gl.CvEntries.OfDoc(d.Id, d.No).FirstOrDefault();
        return new PostedNoteView(d.Id, d.No, draft?.No, d.Kind.ToString(), d.Kind.Text(), isSales ? "sales" : "purchase", "Posted", L.T("Posted"), false,
            d.ContactId.Value, gl.M.ContactById(d.ContactId)?.Name, D(d.Date), D(d.DueDate), d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
            d.Currency == "" ? null : d.Currency, d.Currency == "" ? null : d.Rate, d.ExtDocNo == "" ? null : d.ExtDocNo,
            d.OriginalDocNo != "" ? d.OriginalDocNo : (d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No),
            d.ReasonCode, d.Origin == "" ? null : d.Origin, d.RegisterNo,
            cv != null ? Math.Abs(cv.Amount) : d.Lines.Sum(l => Math.Abs((l.Qty == 0 ? 1m : l.Qty) * l.Price)),
            cv != null ? Math.Abs(cv.AmountLcy) : null, cv?.Open, cv?.Remaining, cv?.RemainingLcy, cv?.No, cv?.DocType.Text(),
            d.Lines.Select((l, idx) => new PostedNoteLineView(idx + 1, l.ChargeNo != null ? "Charge" : l.ItemId != 0 ? "Item" : "Account",
                l.ItemId == 0 ? null : gl.M.ItemById(l.ItemId)?.Name, l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), l.ChargeNo, l.Memo,
                l.Qty, l.Price, l.NetAmount, Taxes(gl, l.TaxIds), l.LotNo, l.SerialNo, D(l.Expiry), l.UnitOfMeasure, l.VariantCode,
                l.ReturnReceiptIleNo == 0 ? null : l.ReturnReceiptIleNo, l.ReturnShipmentIleNo == 0 ? null : l.ReturnShipmentIleNo,
                l.ChargeNo == null ? null : l.Assign.Select(a => new ChargeAssignmentView(a.IleNo.Value, gl.Iles.Get(a.IleNo).DocNo,
                    gl.M.ItemById(gl.Iles.Get(a.IleNo).ItemId)?.Name, a.Qty, a.Amount)).ToList())).ToList(),
            gl.Entries.OfDoc(d.Id).Select(e => new NoteGlEntryView(e.No, D(e.Date), e.DocNo, gl.M.AccLabel(e.AccountId),
                e.Debit, e.Credit, e.Memo, e.Source)).ToList(),
            gl.VatEntries.OfDoc(d.Id, d.No).Select(v => new NoteVatEntryView(v.No, v.Type.Text(), gl.TaxCodeOf(v),
                v.Base, v.Amount, v.NonDeductible, gl.M.AccLabel(v.AccountId))).ToList());
    }

    static ReturnOrderView ReturnOrderOf(GlBook gl, ReturnOrder o) => new ReturnOrderView(o.Id, o.No, o.Side == ReturnOrderSide.SalesReturn ? "sales" : "purchase",
        o.Side.Text(), o.ContactId.Value, gl.M.ContactById(o.ContactId.Value)?.Name, D(o.Date), gl.M.LocName(o.LocationId.Value),
        o.Currency == "" ? null : o.Currency, o.ExtDocNo == "" ? null : o.ExtDocNo, o.OrigInvoiceNo == "" ? null : o.OrigInvoiceNo,
        o.ReasonCode == "" ? null : o.ReasonCode, o.ExactCostReversing, o.Status.ToString(), o.Status.Text(), o.PostedDocs.ToList(),
        o.Lines.Select(l => new ReturnOrderLineView(l.LineNo, l.ItemId, gl.M.ItemById(l.ItemId)?.Name, l.Qty, l.UnitPrice, Taxes(gl, l.TaxIds),
            l.QtyReturned, l.QtyCredited, l.OutstandingToReturn, l.OutstandingToCredit, l.OrigIleNo == 0 ? null : l.OrigIleNo, l.LotNo, l.SerialNo,
            D(l.Expiry), l.UnitOfMeasure, l.VariantCode,
            l.ReceiptsOrShipments.Select(rf => new ReturnFulfillmentView(rf.DocNo, rf.LineNo, rf.IleNo, rf.Qty, rf.QtyCredited, rf.QtyUndone, rf.OpenToCredit)).ToList(),
            l.OrigLine < 0 ? null : l.OrigLine + 1, l.LineDiscountPct
        )).ToList(),
        o.Dept, o.Project, D(o.VatDate), o.Comment == "" ? null : o.Comment, o.Editable, D(o.DocumentDate), o.CurrencyRate, o.PricesIncludeTax, o.Salesperson, o.ShipTo, o.BillTo) with { Version = o.Version };

    static ReturnDocView ReturnDoc(GlBook gl, GlDoc d) =>
        new(d.No, d.Kind.ToString(), d.Kind.Text(), D(d.Date), d.RegisterNo, gl.Entries.OfDoc(d.Id).Count);
}
