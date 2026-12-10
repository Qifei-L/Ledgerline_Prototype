using System.Text.Json;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

// Reversal / correction of a posted document (docs/architecture-and-roadmap.md section 3.3). Every posted document has the same two actions:
//   Reversal = the original stays as it is and a reversing posting cancels it;
//   Correction = reverse the original and post a changed copy: a correction draft (corrected from ...) copies the original as posted, and posting
//          that draft reverses the original (with its chain) and posts the draft in one write.
// One entry here dispatches per kind to the reversal the book already has (credit memo, cancel expense document, transaction reversal,
// undo receipt / undo shipment with the order quantities, undo of a return receipt / shipment, unapplication, plain reversal);
// those functions are unchanged and called from here. What hangs on the document (applications of its ledger entries,
// documents made from its item ledger entries, the second leg of a two-step transfer) is the chain: worked out back to
// front, shown in full before anything runs, and run with the document in one atomic write (all or nothing).

/// One thing the reversal of a posted document undoes, in the order it runs (the document itself last).
/// DocId: the posted document to open (0 = none); AppDocNo: the application document to open (null = none).
public sealed record ChainStep(int Seq, string Kind, string No, int DocId, string? AppDocNo, DateTime Date, decimal Amount, string Why);

/// How a posted document is reversed: the existing function it goes through.
public enum ReversalWay
{
    CreditMemo, CancelBill, ReverseTransaction, Reverse, UndoReceipt, UndoShipment, UndoReturnReceipt, UndoReturnShipment, Unapply,
    UndoInvoice, CancelPrepayment, UndoPrepaymentDeduction, ReverseNote, ReverseRevaluation, ReverseTaxPayment, ReverseReminder
}

/// Where a posted document came from: its reversal takes the permission and approval of that posting.
public enum PostedSource
{
    SalesInvoice, PurchaseInvoice, CustomerBill, VendorBill, Receipt, Payment, BankTransfer, Voucher,
    PurchaseReceipt, SalesShipment, ReturnDoc, Inventory, CustomerApplication, VendorApplication
}

/// The reversal of one posted document: its chain (Steps, the document last), the default reversal date, whether the date can be
/// chosen, what stops it (Blocked: nothing runs), and the entries it would post (Preview).
public sealed record ReversalPlan(string No, string Title, PostedSource Source, decimal Amount, string Currency,
    DateTime DefaultDate, bool DateChoosable, IReadOnlyList<ChainStep> Steps, string? Blocked, PostingPreview? Preview);

public sealed record PostedReverseReq(DateTime? Date = null, string? ReasonCode = null);

/// What a reversal did: the document, and per step what was posted (reversing document no., or the undone application).
public sealed record ReversalDone(string No, IReadOnlyList<string> Done);

public enum CorrectionDraftKind { Voucher, Receipt, Payment, BankTransfer, SalesInvoice, PurchaseInvoice, InvReceipt, InvShipment, Transfer, Application, CreditMemo, DebitNote }

/// A correction draft: its kind and table name, number, the posted document it corrects, and whether it is still open.
public sealed record CorrectionDraftRef(CorrectionDraftKind Kind, string Table, string No, string CorrectsNo, bool Open);

public partial class GlBook
{
    /// Set while a correction draft posts: the draft's own post function runs normally inside PostedDocOps.PostCorrection.
    internal bool InCorrection { get; set; }
}

public static class PostedDocOps
{
    // ---------- what a posted document is ----------

    /// A document that is itself a reversal / credit of another (not a debit note, which adds to it, nor a credit memo the
    /// accountant entered as a credit memo, which is a document of its own).
    public static bool IsReversal(GlDoc d, BcMaster? m = null) =>
        d.AppliesToDocId.Value != 0 && d.Kind is not (GlKind.SalesDebitNote or GlKind.PurchaseDebitNote)
        && !(m != null && m.NoteDrafts.HasPostedDocNo(d.No));

    /// An assembly posts two adjustments: the components out, then the parent in made from them.
    static AssemblyRecord? AssemblyOf(BcMaster m, GlDoc d) =>
        d.Kind == GlKind.Adjustment ? m.Assemblies.ByDocNo(d.No) : null;

    /// The document that reversed this one in full (No and DocId; DocId 0 when a transaction reversal did it), or null.
    public static (string No, int DocId)? ReversedBy(GlBook gl, GlDoc d)
    {
        if (d.Kind == GlKind.Journal && gl.CorrectedBy(d) is { } by) return (by.No, by.Id);
        // Reversed entry for entry (a journal, a credit memo / debit note, a tax payment, a reminder).
        var es = gl.Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).ToList();
        if (es.Count > 0 && es.All(e => e.Reversed) && gl.Entries.Find(es[0].ReversedByNo) is { } r)
            return (L.T("Posting record #{0}", r.RegisterNo), 0);
        if (d.Kind == GlKind.Journal) return null;
        if (!gl.CancelledDocs().Contains(d.Id)) return null;
        var fix = gl.Docs.PostedAppliedTo(d.Id).LastOrDefault();
        return fix == null ? null : (fix.No, fix.Id);
    }

    /// The name accountants know the document by: the table it was entered in, else its kind.
    public static string Title(GlDoc d)
    {
        if (GlBook.IsBill(d)) return L.T("Expense document");
        if (d.Kind == GlKind.Journal)
            foreach (var t in new[] { "Receipt document", "Payment document", "Transfer voucher", "Voucher document" })
                if (L.StartsWithText(d.Origin, t)) return L.T(t);
        return d.Kind.Text();
    }

    public static PostedSource SourceOf(GlDoc d) => d.Kind switch
    {
        GlKind.SalesInvoice => PostedSource.SalesInvoice,
        GlKind.PurchaseInvoice => PostedSource.PurchaseInvoice,
        GlKind.PurchaseReceipt => PostedSource.PurchaseReceipt,
        GlKind.SalesShipment => PostedSource.SalesShipment,
        GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment => PostedSource.ReturnDoc,
        GlKind.Adjustment or GlKind.Transfer => PostedSource.Inventory,
        GlKind.Journal when GlBook.IsBill(d) => GlBook.IsCustomerBill(d) ? PostedSource.CustomerBill : PostedSource.VendorBill,
        GlKind.Journal when L.StartsWithText(d.Origin, "Receipt document", "Receipt document") => PostedSource.Receipt,
        GlKind.Journal when L.StartsWithText(d.Origin, "Payment document", "Payment document") => PostedSource.Payment,
        GlKind.Journal when L.StartsWithText(d.Origin, "Transfer voucher") => PostedSource.BankTransfer,
        _ => PostedSource.Voucher
    };

    /// The reversal date the existing code uses: the document's date, or the first open day when that is outside the
    /// allowed posting period (as the reversal preview on the document card).
    public static DateTime DefaultDate(GlBook gl, GlDoc d) => gl.InRange(d.Date) ? d.Date : gl.FirstOpenDate();

    static ApplicationDoc? AppDoc(BcMaster m, string no) => m.ApplicationDocs.ByNo(no);

    // ---------- the plan ----------

    /// What reversal of a posted document (or a posted application document) would do: the chain, and the entries it would post (tried and
    /// rolled back). Blocked says why it cannot run; then nothing does.
    public static ReversalPlan Plan(GlBook gl, string no, DateTime? date = null)
    {
        var (title, source, amount, currency, defaultDate, choosable) = Root(gl, no);
        Chain? ch = null;
        string? blocked = null;
        try { ch = Build(gl, no); }
        catch (Exception e) when (e is ArgumentException or DomainException) { blocked = e.Message; }
        PostingPreview? preview = null;
        if (ch != null)
        {
            preview = gl.DryRun(L.T("Reverse {0} ({1:yyyy-MM-dd})", no, (date ?? defaultDate)), () => Execute(gl, ch, date, null));
            blocked = preview.Error;
        }
        return new ReversalPlan(no, title, source, amount, currency, defaultDate, choosable, ch?.Steps ?? [], blocked, preview);
    }

    /// Reversal: the chain and the document in one atomic write; refused (nothing runs) when anything in it cannot be reversed.
    public static ReversalDone Reverse(GlBook gl, string no, PostedReverseReq? r)
    {
        if (r?.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        var ch = Build(gl, no);
        return gl.Atomic(() => new ReversalDone(no, Execute(gl, ch, r?.Date, r?.ReasonCode)));
    }

    static (string Title, PostedSource Source, decimal Amount, string Currency, DateTime DefaultDate, bool Choosable) Root(GlBook gl, string no)
    {
        var cur = gl.M.Company.Currency;
        if (AppDoc(gl.M, no) is { } ad)
        {
            var dtl = gl.DtlEntries.OfApplication(ad.Side, ad.ApplicationNo).Where(x => x.ApplicationNo != 0 && x.Type == DtlType.Application).ToList();
            return (L.T("Application document"), ad.Side == CvSide.Customer ? PostedSource.CustomerApplication : PostedSource.VendorApplication,
                dtl.Where(x => !x.Unapplied).Sum(x => Math.Abs(x.AmountLcy)) / 2, cur,
                dtl.Count == 0 ? ad.Date : dtl.Max(x => x.Date), true);
        }
        var d = gl.Doc(no) ?? throw new NotFoundDomainException(L.T("Document not found: {0}", no));
        var amount = gl.Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).Sum(e => e.Debit);
        // Reversed entry for entry: on the original dates, nothing to choose.
        var onOwnDates = Way(gl, d) is ReversalWay.ReverseTransaction or ReversalWay.ReverseNote or ReversalWay.ReverseTaxPayment
            or ReversalWay.ReverseReminder or ReversalWay.UndoPrepaymentDeduction;
        return (Title(d), SourceOf(d), amount, cur, DefaultDate(gl, d), !onOwnDates);
    }

    // ---------- the chain ----------

    sealed record Op(ReversalWay Way, string No, CvSide Side = CvSide.Customer, int App = 0, bool IsRoot = false);

    sealed class Chain
    {
        public readonly List<ChainStep> Steps = new();
        public readonly List<Op> Ops = new();
        public readonly HashSet<string> Seen = new();
        public readonly SortedSet<(int App, CvSide Side)> Apps = new();
        public readonly List<(ChainStep Step, Op Op)> Docs = new();
    }

    /// The chain of a posted document: the applications to undo (latest first), then the documents back to front, the
    /// document itself last. Throws (ArgumentException) when any of them cannot be reversed.
    static Chain Build(GlBook gl, string no)
    {
        var ch = new Chain();
        if (AppDoc(gl.M, no) is { } ad)
        {
            if (ad.Status == ApplicationDocStatus.Open) throw new ArgumentException(L.T("{0} is not posted yet", no));
            if (ad.Status == ApplicationDocStatus.Unapplied) throw new ArgumentException(L.T("{0} has already been reversed", no));
            var root = (ad.ApplicationNo, ad.Side);
            Later(gl, ch, root);
            ch.Apps.Remove(root);
            AppSteps(gl, ch);
            var dtl = AppDtl(gl, ad.Side, ad.ApplicationNo);
            Add(ch, new ChainStep(0, L.T("Application document"), ad.No, 0, ad.No, dtl.Count == 0 ? ad.Date : dtl.Max(x => x.Date),
                dtl.Sum(x => Math.Abs(x.Amount)) / 2, L.T("Application document to reverse")), new Op(ReversalWay.Unapply, ad.No, ad.Side, ad.ApplicationNo, true));
            return ch;
        }
        var d = gl.Doc(no) ?? throw new NotFoundDomainException(L.T("Document not found: {0}", no));
        Doc(gl, ch, d, L.T("Document to reverse"), true);
        AppSteps(gl, ch);
        foreach (var (s, op) in ch.Docs) Add(ch, s, op);
        return ch;
    }

    static void Add(Chain ch, ChainStep s, Op op)
    {
        ch.Steps.Add(s with { Seq = ch.Steps.Count + 1 });
        ch.Ops.Add(op);
    }

    /// A posted document in the chain: first what hangs on it, then itself.
    static void Doc(GlBook gl, Chain ch, GlDoc d, string why, bool root)
    {
        if (!ch.Seen.Add(d.No)) return;
        var way = Check(gl, d);
        if (root && way == ReversalWay.UndoPrepaymentDeduction)
            throw new ArgumentException(L.T("{0} {1} is a credit memo that deducts a prepayment when the order is invoiced: reverse the invoice it deducts from and it is reversed together", Title(d), d.No));

        // An order invoice: the prepayment it deducted goes back first.
        if (way == ReversalWay.UndoInvoice)
            foreach (var o in gl.M.Orders.OfPostedDocNo(d.No))
                foreach (var b in OrderOps.DeductionsOf(gl, o, d).Where(b => ReversedBy(gl, b) == null))
                    Doc(gl, ch, b, L.T("{0} deducted from the prepayment of {1}", d.No, o.No), false);

        // Documents made from its item ledger entries (invoiced from its receipt / shipment lines, item charges assigned to it).
        var iles = gl.Iles.OfDoc(d.Id).Select(i => i.No).ToHashSet();
        if (iles.Count > 0)
        {
            var cancelled = gl.CancelledDocs();
            foreach (var x in gl.Docs.PostedReferencingIles(iles).Where(x => x.Id != d.Id && x.AppliesToDocId.Value != d.Id && !cancelled.Contains(x.Id)).ToList())
                Doc(gl, ch, x, x.Lines.Any(l => l.Assign.Any(a => iles.Contains(a.IleNo))) ? L.T("Item charges were allocated to {0}", d.No) : L.T("Invoiced from {0}", d.No), false);
        }

        // Two-step transfer: the receipt leg goes before its shipment leg.
        if (d.Kind == GlKind.Transfer && gl.M.Transfers.ShippedBy(d.No) is { } tr)
        {
            if (tr.Status == TransferStatus.Shipped) throw new ArgumentException(L.T("Transfer {0} is still in transit: after reversing the shipment it cannot be received", tr.No));
            if (gl.Doc(tr.ReceiveDocNo) is { } rcv) Doc(gl, ch, rcv, L.T("Receipt of transfer {0}", tr.No), false);
        }

        // Assembly: the parent made from the components goes out before the components come back.
        var asm = AssemblyOf(gl.M, d);
        if (asm != null && asm.ConsumptionDocNo == d.No && gl.Doc(asm.OutputDocNo) is { } made)
            Doc(gl, ch, made, L.T("Output of assembly {0}", asm.No), false);

        // Applications of its customer / vendor ledger entries.
        foreach (var e in gl.CvEntries.OfDoc(d.Id, d.No).Where(e => e.ReversalOfNo == 0).ToList())
            foreach (var a in ActiveApps(gl, e)) Later(gl, ch, (a, e.Side));

        ch.Docs.Add((new ChainStep(0, Title(d), d.No, d.Id, null, d.Date,
            gl.Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).Sum(e => e.Debit), why), new Op(way, d.No, IsRoot: root)));

        // Assembly output: its components come back after it (the assembly is reversed as a whole).
        if (asm != null && asm.OutputDocNo == d.No && gl.Doc(asm.ConsumptionDocNo) is { } used)
            Doc(gl, ch, used, L.T("Component consumption of assembly {0}", asm.No), false);
    }

    /// Which existing reversal a document goes through, after checking that it can be reversed at all.
    static ReversalWay Check(GlBook gl, GlDoc d)
    {
        var m = gl.M;
        var title = $"{Title(d)} {d.No}";
        if (!d.Posted) throw new ArgumentException(L.T("{0} is not posted yet", title));
        if (IsReversal(d, m)) throw new ArgumentException(L.T("{0} is itself a reversal document", title));
        if (ReversedBy(gl, d) is { } by) throw new ArgumentException(L.T("{0} has already been reversed by {1}", title, by.No));
        if (d.Kind is GlKind.ProductionConsumption or GlKind.ProductionOutput || L.StartsWithText(d.Origin, "Production", "Manufacturing"))
            throw new ArgumentException(L.T("{0} was posted from a production order: material issue and completion quantities and costs are recorded on the production order; reversing here would put the order out of line, so there is no ready-made reversal", title));
        if (L.StartsWithText(d.Origin, "Drop shipment", "Drop shipment (alias)"))
            throw new ArgumentException(L.T("{0} was posted from a direct shipment: its status is kept on the direct shipment; reversing here would put it out of line, so there is no ready-made reversal", title));
        if (m.Orders.ByPostedDocNo(d.No) is { } order && d.Kind is not (GlKind.PurchaseReceipt or GlKind.SalesShipment
                or GlKind.SalesInvoice or GlKind.PurchaseInvoice)
            && !(GlBook.IsBill(d) && (L.EndsWithFormat(d.Origin, "(prepayment {0})", order.No) || L.EndsWithFormat(d.Origin, "(prepayment deducted {0})", order.No))))
            throw new ArgumentException(L.T("{0} was posted from {1} {2}: there is no ready-made reversal on the order", title, order.Side.Text(), order.No));
        if (m.ReturnOrders.ByPostedDocNo(d.No) is { } ro && d.Kind is not (GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment))
            throw new ArgumentException(L.T("{0} was posted from return order {1}: there is no ready-made reversal on the return order", title, ro.No));
        var way = Way(gl, d);
        switch (way)
        {
            case ReversalWay.CreditMemo:
            case ReversalWay.UndoInvoice:
                if (gl.Docs.PostedAppliedTo(d.Id).FirstOrDefault(x => !gl.EntriesReversed(x)) is { } fix)
                    throw new ArgumentException(L.T("{0} has already issued {1} {2}: it can no longer be reversed as a whole", title, fix.Kind.Text(), fix.No));
                break;
            case ReversalWay.CancelBill:
                if (L.StartsWithText(d.Origin, "Expense bill credit", "Expense invoice credit")) throw new ArgumentException(L.T("{0} is itself a credit memo; there is no ready-made reversal", title));
                break;
            case ReversalWay.ReverseTransaction:
                var txns = gl.Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).Select(e => e.TransactionNo).Distinct().ToList();
                if (txns.Count != 1 || gl.Entries.AnyOtherDocInTransaction(txns[0], d.Id))
                    throw new ArgumentException(L.T("{0} was posted in the same transaction as other documents: it cannot be reversed on its own", title));
                break;
        }
        return way;
    }

    static ReversalWay Way(GlBook gl, GlDoc d)
    {
        var m = gl.M;
        return d.Kind switch
        {
            GlKind.SalesInvoice or GlKind.PurchaseInvoice when m.Orders.HasPostedDocNo(d.No)
                || d.Lines.Any(l => l.ReceiptIleNo != 0 || l.ShipmentIleNo != 0) => ReversalWay.UndoInvoice,
            GlKind.SalesInvoice or GlKind.PurchaseInvoice => ReversalWay.CreditMemo,
            GlKind.Journal when GlBook.IsBill(d) && m.Orders.OfPostedDocNo(d.No).Any(o => L.EndsWithFormat(d.Origin, "(prepayment {0})", o.No))
                => ReversalWay.CancelPrepayment,
            GlKind.Journal when GlBook.IsBill(d) && m.Orders.OfPostedDocNo(d.No).Any(o => L.EndsWithFormat(d.Origin, "(prepayment deducted {0})", o.No))
                => ReversalWay.UndoPrepaymentDeduction,
            GlKind.Journal when GlBook.IsBill(d) => ReversalWay.CancelBill,
            GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo or GlKind.SalesDebitNote or GlKind.PurchaseDebitNote => ReversalWay.ReverseNote,
            GlKind.Revaluation => ReversalWay.ReverseRevaluation,
            GlKind.Journal when L.StartsWithText(d.Origin, "Tax payment") => ReversalWay.ReverseTaxPayment,
            GlKind.Journal when (gl.Reminders.ByIssuedNo(d.No) != null || gl.FinChargeMemos.ByIssuedNo(d.No) != null) => ReversalWay.ReverseReminder,
            GlKind.Journal when gl.CvEntries.OfDoc(d.Id, d.No).Any() || gl.VatEntries.OfDoc(d.Id, d.No).Any()
                => ReversalWay.ReverseTransaction,
            GlKind.Journal => ReversalWay.Reverse,
            GlKind.PurchaseReceipt when m.Orders.AnyReceiptDoc(d.No) => ReversalWay.UndoReceipt,
            GlKind.SalesShipment when m.Orders.AnyShipmentDoc(d.No) => ReversalWay.UndoShipment,
            GlKind.SalesReturnReceipt => ReversalWay.UndoReturnReceipt,
            GlKind.PurchaseReturnShipment => ReversalWay.UndoReturnShipment,
            _ => ReversalWay.Reverse
        };
    }

    static IEnumerable<int> ActiveApps(GlBook gl, CvEntry e) =>
        gl.DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied && x.ApplicationNo != 0).Select(x => x.ApplicationNo).Distinct();

    static List<DtlEntry> AppDtl(GlBook gl, CvSide side, int app) =>
        gl.DtlEntries.OfApplication(side, app).Where(x => x.Type == DtlType.Application && !x.Unapplied).ToList();

    /// An application and every later application of the entries it involves (they have to be undone first).
    static void Later(GlBook gl, Chain ch, (int App, CvSide Side) start)
    {
        var q = new Queue<(int App, CvSide Side)>();
        q.Enqueue(start);
        while (q.Count > 0)
        {
            var a = q.Dequeue();
            if (!ch.Apps.Add(a)) continue;
            foreach (var n in AppDtl(gl, a.Side, a.App).Select(x => x.EntryNo).Distinct())
                foreach (var later in ActiveApps(gl, gl.Cv(a.Side, n)).Where(x => x > a.App)) q.Enqueue((later, a.Side));
        }
    }

    /// The applications as steps, latest first (an entry's latest application is the one Unapply undoes).
    static void AppSteps(GlBook gl, Chain ch)
    {
        foreach (var (app, side) in ch.Apps.Reverse())
        {
            var dtl = AppDtl(gl, side, app);
            var docs = dtl.Select(x => gl.Cv(side, x.EntryNo).DocNo).Distinct().ToList();
            var ad = ApplicationDocOps.ByApplication(gl.M, side, app);
            Add(ch, new ChainStep(0, L.T("Application"), ad?.No ?? L.T("Application #{0}", app), 0, ad?.No, dtl.Count == 0 ? default : dtl.Max(x => x.Date),
                dtl.Sum(x => Math.Abs(x.Amount)) / 2, L.T("{0} entry application: {1}", side.Text(), string.Join(L.T(" / "), docs))), new Op(ReversalWay.Unapply, ad?.No ?? "", side, app));
        }
    }

    // ---------- running the chain ----------

    static List<string> Execute(GlBook gl, Chain ch, DateTime? date, string? reason)
    {
        Keep(gl, ch);
        var done = new List<string>();
        foreach (var op in ch.Ops)
        {
            if (op.Way == ReversalWay.Unapply)
            {
                var dtl = AppDtl(gl, op.Side, op.App);
                if (dtl.Count == 0) continue;
                var on = date is { } x && x >= dtl.Max(y => y.Date) ? x : (DateTime?)null;
                var ad = ApplicationDocOps.ByApplication(gl.M, op.Side, op.App);
                if (ad != null && ad.Status == ApplicationDocStatus.Posted)
                {
                    gl.Touch(ad);
                    ApplicationDocOps.Unapply(gl, ad.No, new ApplicationDocUnapplyReq(on));
                    done.Add(ad.No);
                }
                else
                {
                    var e = dtl.Select(y => gl.Cv(op.Side, y.EntryNo)).First(y => gl.LatestApplication(y) == op.App);
                    gl.Unapply(op.Side, e.No, new UnapplyReq(on));
                    done.Add(L.T("Application #{0}", op.App));
                }
                continue;
            }
            var d = gl.Doc(op.No)!;
            // The document asked for takes the chosen date; a document in its chain is not reversed before its own date.
            var dt = op.IsRoot ? date ?? DefaultDate(gl, d) : date is { } c && c >= d.Date ? c : DefaultDate(gl, d);
            var by = op.Way switch
            {
                ReversalWay.CreditMemo or ReversalWay.Reverse => GlOps.Reverse(gl, d.No, new ReverseReq(dt, null, reason)).No,
                ReversalWay.CancelBill => gl.CancelBill(d.No, new CancelReq(dt, reason)).No,
                ReversalWay.ReverseTransaction => L.T("Posting record #{0}", gl.ReverseTransaction(gl.Entries.OfDoc(d.Id).First(e => e.ReversalOfNo == 0).No, null, reason).No),
                ReversalWay.UndoReceipt => OrderOps.UndoReceipt(gl, d.No, new CancelReq(dt, reason)).No,
                ReversalWay.UndoShipment => OrderOps.UndoShipment(gl, d.No, new UndoLinesReq(dt, null, reason)).No,
                ReversalWay.UndoReturnReceipt => ReturnOrderOps.UndoReturnReceipt(gl, d.No, new UndoLinesReq(dt, null, reason)).No,
                ReversalWay.UndoReturnShipment => ReturnOrderOps.UndoReturnShipment(gl, d.No, new UndoLinesReq(dt, null, reason)).No,
                ReversalWay.UndoInvoice => OrderOps.UndoInvoice(gl, d.No, new CancelReq(dt, reason)).No,
                ReversalWay.CancelPrepayment => OrderOps.CancelPrepayment(gl, d.No, new CancelReq(dt, reason)).No,
                ReversalWay.UndoPrepaymentDeduction => L.T("Posting record #{0}", OrderOps.UndoPrepaymentDeduction(gl, d.No, reason).No),
                ReversalWay.ReverseNote => L.T("Posting record #{0}", gl.ReverseNote(d.No, reason).No),
                ReversalWay.ReverseRevaluation => gl.ReverseRevaluation(d.No, dt, reason).No,
                ReversalWay.ReverseTaxPayment => L.T("Posting record #{0}", gl.ReverseTaxPayment(d.No, reason).No),
                ReversalWay.ReverseReminder => L.T("Posting record #{0}", gl.ReverseIssued(d.No, reason).No),
                _ => throw new ArgumentException(L.T("{0} has no ready-made reversal", d.No))
            };
            // Deferral: the document's whole deferral schedule is reversed with it (a document without a deferral schedule does nothing).
            gl.ReverseDeferrals(d, dt, reason);
            done.Add($"{d.No} → {by}");
        }
        return done;
    }

    /// Orders and return orders the chain changes are not part of the book's lists: put them back as they were if the write
    /// fails or is only tried (the preview).
    static void Keep(GlBook gl, Chain ch)
    {
        var nos = ch.Ops.Where(o => o.Way != ReversalWay.Unapply).Select(o => o.No).ToHashSet();
        foreach (var o in gl.M.Orders.TouchedByDocs(nos).ToList())
        {
            var json = JsonSerializer.Serialize(o);
            gl.OnUndo(() =>
            {
                var back = JsonSerializer.Deserialize<TradeOrder>(json)!;
                o.Lines = back.Lines; o.PostedDocs = back.PostedDocs; o.Status = back.Status;
            });
        }
        foreach (var o in gl.M.ReturnOrders.OfFulfilmentDocs(nos).ToList())
        {
            var json = JsonSerializer.Serialize(o);
            gl.OnUndo(() =>
            {
                var back = JsonSerializer.Deserialize<ReturnOrder>(json)!;
                o.Lines = back.Lines; o.PostedDocs = back.PostedDocs; o.Status = back.Status;
            });
        }
    }

    // ---------- Correction: the correction draft ----------

    /// Posting a correction draft: one write that first reverses the document it corrects (with its chain), then posts the
    /// draft through its own post function. Any failure leaves nothing behind.
    public static T PostCorrection<T>(GlBook gl, string correctsNo, Func<T> post) => gl.Atomic(() =>
    {
        gl.InCorrection = true;
        try
        {
            Reverse(gl, correctsNo, null);
            return post();
        }
        finally { gl.InCorrection = false; }
    });

    /// Every draft that is (or was) a correction: draft no. → the posted document it corrects.
    public static Dictionary<string, string> CorrectionLinks(BcMaster m)
    {
        var map = new Dictionary<string, string>();
        foreach (var r in AllCorrections(m)) map[r.No] = r.CorrectsNo;
        return map;
    }

    /// The open correction draft of a posted document, if any.
    public static CorrectionDraftRef? OpenCorrection(BcMaster m, string no) =>
        AllCorrections(m).FirstOrDefault(r => r.Open && r.CorrectsNo == no);

    /// The draft a correction draft no. is, if it is one.
    public static CorrectionDraftRef? CorrectionOf(BcMaster m, string draftNo) =>
        AllCorrections(m).FirstOrDefault(r => r.No == draftNo);

    static IEnumerable<CorrectionDraftRef> AllCorrections(BcMaster m)
    {
        foreach (var x in m.Vouchers.Corrections())
            yield return new(CorrectionDraftKind.Voucher, L.T("Voucher document"), x.No, x.CorrectsDocNo!, x.Status == VoucherStatus.Open);
        foreach (var x in m.PaymentDocs.Corrections())
            yield return new(x.Direction == PaymentDirection.Receipt ? CorrectionDraftKind.Receipt : CorrectionDraftKind.Payment,
                BankDocOps.TableOf(x.Direction), x.No, x.CorrectsDocNo!, x.Status == BankDocStatus.Open);
        foreach (var x in m.TransferDocs.Corrections())
            yield return new(CorrectionDraftKind.BankTransfer, L.T("Transfer voucher"), x.No, x.CorrectsDocNo!, x.Status == BankDocStatus.Open);
        foreach (var x in m.InvoiceDrafts.Corrections())
            yield return new(x.Side == OrderSide.Sales ? CorrectionDraftKind.SalesInvoice : CorrectionDraftKind.PurchaseInvoice,
                InvoiceDraftOps.InvoiceText(x.Side), x.No, x.CorrectsDocNo!, x.Status == InvoiceDraftStatus.Open);
        foreach (var x in m.InvDocs.Corrections())
            yield return new(x.Kind == InvDocKind.Receipt ? CorrectionDraftKind.InvReceipt : CorrectionDraftKind.InvShipment,
                x.Kind.KindText(), x.No, x.CorrectsDocNo!, x.Status == InvDocStatus.Open);
        foreach (var x in m.Transfers.Corrections())
            yield return new(CorrectionDraftKind.Transfer, L.T("Transfer order"), x.No, x.CorrectsDocNo!, x.Status == TransferStatus.Open);
        foreach (var x in m.ApplicationDocs.Corrections())
            yield return new(CorrectionDraftKind.Application, L.T("Application document"), x.No, x.CorrectsDocNo!, x.Status == ApplicationDocStatus.Open);
        foreach (var x in m.NoteDrafts.Corrections())
            yield return new(x.Kind.IsDebitNote() ? CorrectionDraftKind.DebitNote : CorrectionDraftKind.CreditMemo, x.Kind.Text(), x.No, x.CorrectsDocNo!,
                x.Status == NoteStatus.Draft);
    }

    /// The posted document a correction on this one corrects: a two-step transfer is corrected as a whole, from its shipment leg.
    public static string CorrectionTarget(GlBook gl, string no) =>
        gl.Doc(no) is { Kind: GlKind.Transfer } d && gl.M.Transfers.ReceivedBy(d.No) is { } t
            ? t.ShipDocNo : no;

    /// Why correction has no draft for this document (shown in the correction dialog), or null when StartCorrection can copy it.
    public static string? CorrectionBlocked(GlBook gl, string no)
    {
        var m = gl.M;
        no = CorrectionTarget(gl, no);
        if (OpenCorrection(m, no) != null || AppDoc(m, no) != null || gl.Doc(no) is not { } d) return null;
        var t = $"{Title(d)} {d.No}";
        if (m.Orders.ByPostedDocNo(d.No) is { } od)
            return L.T("{0} was posted from {1} {2}: the order has no correction draft; reverse it and post again on the order", t, od.Side.Text(), od.No);
        if (d.Lines.Any(l => l.ReceiptIleNo != 0 || l.ShipmentIleNo != 0))
            return L.T("{0} was invoiced from receipt / shipment lines: an invoice draft cannot hold such lines; reverse it and invoice again from the receipt / shipment lines", t);
        if (m.Vouchers.HasPostedDocNo(d.No) || m.PaymentDocs.HasPostedDocNo(d.No) || m.TransferDocs.HasPostedDocNo(d.No)
            || m.InvoiceDrafts.HasPostedDocNo(d.No) || m.NoteDrafts.HasPostedDocNo(d.No) || m.InvDocs.HasPostedDocNo(d.No)
            || m.Transfers.AnyShipDocNo(d.No))
            return null;
        if (d.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice)
            return d.Lines.FirstOrDefault(l => l.ChargeNo != null && l.AssignMethod == ChargeAssignMethod.Manual) is { } manual
                ? L.T("The item charge {1} of {0} was assigned entry by entry by hand: an invoice draft cannot hold such an assignment; reverse it and enter a new document directly", t, manual.ChargeNo) : null;
        if (GlBook.IsBill(d))
        {
            if (d.Currency != "") return L.T("{0} is a foreign-currency document: only the local-currency amount excluding tax was recorded at posting, so it cannot be copied as is; reverse it and enter a new document directly", t);
            if (d.Lines.Any(l => l.AccType == LineAccountType.GL && l.VatBaseOnLine != null)) return L.T("{0} has full-tax lines: it cannot be copied as is; reverse it and enter a new document directly", t);
            return null;
        }
        if (d.Kind == GlKind.Journal && d.Origin == "" && d.Currency == "" && !gl.CvEntries.OfDoc(d.Id, d.No).Any()
            && d.Lines.All(l => l.AccountId.Value != 0 && l.ItemId.Value == 0 && l.BankAccountId.Value == 0 && l.BankCode == null
                                && l.VatPostingType == null && l.TaxIds.Count == 0 && l.AccType is null or LineAccountType.GL))
            return null;
        if (m.ReturnOrders.ByPostedDocNo(d.No) is { } ro)
            return L.T("{0} was posted from return order {1}: the return order has no correction draft; reverse it and post again on the return order", t, ro.No);
        return L.T("{0} has no draft that can be copied as is: reverse it and enter a new document directly", t);
    }

    /// Correction: a correction draft that copies the document as posted (corrected from no.). The original stays as it is until the draft
    /// posts. A document with an open correction draft gets that draft back instead of a second one.
    public static CorrectionDraftRef StartCorrection(GlBook gl, string no)
    {
        var m = gl.M;
        no = CorrectionTarget(gl, no);
        if (OpenCorrection(m, no) is { } open) return open;
        if (Plan(gl, no).Blocked is { } why) throw new ArgumentException(why);
        if (CorrectionBlocked(gl, no) is { } cannot) throw new ArgumentException(cannot);

        if (AppDoc(m, no) is { } ad)
        {
            var copy = ApplicationDocOps.Save(m, null, new ApplicationDocReq(ad.Side == CvSide.Customer ? "customer" : "vendor", ad.Date, ad.ContactId,
                ad.EntryNo, ad.Memo, ad.Lines.Select(l => new ApplicationDocLineReq(l.EntryNo, l.Amount)).ToList()));
            copy.CorrectsDocNo = no;
            return CorrectionOf(m, copy.No)!;
        }

        var d = gl.Doc(no)!;
        // Posted from an order (receipt, shipment, invoice, prepayment): reversal, then post again on the order.
        if (m.Orders.ByPostedDocNo(d.No) is { } od)
            throw new ArgumentException(L.T("{0} {1} was posted from {2} {3}: the order has no correction draft; reverse it and post again on the order", Title(d), d.No, od.Side.Text(), od.No));
        if (d.Lines.Any(l => l.ReceiptIleNo != 0 || l.ShipmentIleNo != 0))
            throw new ArgumentException(L.T("{0} {1} was invoiced from receipt / shipment lines: an invoice draft cannot hold such lines; reverse it and invoice again from the receipt / shipment lines", Title(d), d.No));
        string? draftNo = null;
        if (m.Vouchers.ByPostedDocNo(d.No) is { } vd)
        {
            var x = VoucherOps.SaveVoucher(m, null, new VoucherReq(vd.Date, vd.Memo, vd.ReasonCode,
                vd.Lines.Select(l => new VoucherLineReq(l.BankAccountId != 0 ? "" : m.Code(l.AccountId) ?? "", l.Debit, l.Credit, l.Description, l.Dept, l.Project,
                    l.BankAccountId != 0 ? m.BankById(l.BankAccountId)?.Code : null,
                    l.TaxType switch { VatEntryType.Purchase => "purchase", VatEntryType.Sale => "sale", _ => null },
                    TaxCodes(m, l.TaxIds), l.VatBaseAmount,
                    l.Allocations.Select(a => new AllocReq(m.Code(a.AccountId) ?? "", a.Percent, a.Dept, a.Project)).ToList())).ToList(),
                vd.VatDate, vd.Dept, vd.Project, vd.DocumentDate));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (m.PaymentDocs.ByPostedDocNo(d.No) is { } pd)
        {
            var x = BankDocOps.SavePayment(m, pd.Direction, null, new PaymentDocReq(pd.Date, m.BankById(pd.BankAccountId)?.Code, pd.Currency, pd.Description,
                pd.ExtDocNo, pd.ReasonCode, BankDocOps.LinesOf(pd).Select(l => new PaymentLineReq(l.Kind.KindCode(),
                    l.ContactId == 0 ? null : m.ContactById(l.ContactId) is { } c ? (c.Code != "" ? c.Code : c.Name) : null,
                    l.AccountId == 0 ? null : m.Code(l.AccountId), l.Amount, l.Description, l.Dept, l.Project,
                    l.Applies.Count == 0 ? null : l.Applies.Select(a => new ApplyEntryReq(a.EntryNo, a.Amount)).ToList(),
                    m.DeferralTemplate(l.DeferralCode)?.Code, l.DeferralStart, l.DeferralPeriods)).ToList(),
                DocumentDate: pd.DocumentDate, CurrencyRate: pd.CurrencyRate));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (m.TransferDocs.ByPostedDocNo(d.No) is { } bt)
        {
            var x = BankDocOps.SaveTransfer(m, null, new TransferDocReq(bt.Date, m.BankById(bt.FromBankAccountId)?.Code, m.BankById(bt.ToBankAccountId)?.Code,
                bt.Amount, bt.AmountIn, bt.Description, bt.ReasonCode, bt.Dept, bt.Project, DocumentDate: bt.DocumentDate));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (m.InvoiceDrafts.ByPostedDocNo(d.No) is { } idr)
        {
            var x = InvoiceDraftOps.SaveDraft(gl, null, new InvoiceDraftReq(idr.Side == OrderSide.Sales ? "sales" : "purchase",
                m.ContactById(idr.ContactId)?.Name, idr.Date, idr.DueDate, idr.LocationId == 0 ? null : m.LocName(idr.LocationId), idr.Currency,
                idr.ExtDocNo, idr.Comment, idr.Lines.Select(l => new InvoiceDraftLineReq(l.LineType, ItemKey(m, l.ItemId), l.AccountId == 0 ? null : m.Code(l.AccountId),
                    l.Description, l.Qty, l.UnitPrice, l.Amount, TaxCodes(m, l.TaxIds), l.LotNo, l.SerialNo, l.Expiry, l.Dept, l.Project,
                    l.ChargeNo, l.AssignToDocs.ToList(), l.AssignMethod, l.VatBaseAmount, l.SourceDocNo, l.SourceLineNo, l.Assignments.ToList(),
                    l.LineDiscountPct, m.DeferralTemplate(l.DeferralCode)?.Code, l.DeferralStart, l.DeferralPeriods)).ToList(),
                idr.ReasonCode, idr.VatDate, idr.PaymentTerms, idr.Dept, idr.Project, DocumentDate: idr.DocumentDate, CurrencyRate: idr.CurrencyRate,
                PricesIncludeTax: idr.PricesIncludeTax, Salesperson: idr.Salesperson, ShipTo: idr.ShipTo, BillTo: idr.BillTo,
                InvoiceDiscountPct: idr.InvoiceDiscountPct, GenBus: idr.GenBus, PartyGroup: idr.PartyGroup));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (m.InvDocs.ByPostedDocNo(d.No) is { } iv)
        {
            var x = InvDocOps.SaveDoc(m, null, new InvDocReq(iv.Kind == InvDocKind.Receipt ? "receipt" : "shipment", iv.Date, m.LocName(iv.LocationId),
                iv.GenBus == "" ? null : iv.GenBus, iv.ReasonCode, iv.Memo,
                iv.Lines.Select(l => new InvDocLineReq(ItemKey(m, l.ItemId) ?? "", l.Qty, l.UnitCost, l.LotNo, l.SerialNo, l.Expiry, l.Dept, l.Project)).ToList(),
                iv.Dept, iv.Project, iv.DocumentDate));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (m.NoteDrafts.ByPostedDocNo(d.No) is { } nd)
        {
            draftNo = NoteOps.CopyForCorrection(m, nd, no).No;
        }
        else if (m.Transfers.ByShipDocNo(d.No) is { } to)
        {
            var x = InvDocOps.SaveTransfer(m, null, new TransferReq(to.Date, m.LocName(to.FromLocationId), m.LocName(to.ToLocationId), to.Memo,
                to.Lines.Select(l => new TransferLineReq(ItemKey(m, l.ItemId) ?? "", l.Qty, l.LotNo, l.SerialNo, l.Dept, l.Project)).ToList(),
                to.ReasonCode, to.Dept, to.Project, to.DocumentDate));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (d.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice)
        {
            // Posted straight (API / MCP), without a draft: its lines as they posted.
            var side = d.Kind == GlKind.SalesInvoice ? "sales" : "purchase";
            if (d.Lines.FirstOrDefault(l => l.ChargeNo != null && l.AssignMethod == ChargeAssignMethod.Manual) is { } manual)
                throw new ArgumentException(L.T("The item charge {2} of {0} {1} was assigned entry by entry by hand: an invoice draft cannot hold such an assignment; reverse it and enter a new document directly", Title(d), d.No, manual.ChargeNo));
            var x = InvoiceDraftOps.SaveDraft(gl, null, new InvoiceDraftReq(side, m.ContactById(d.ContactId)?.Name, d.Date, d.DueDate,
                d.LocationId.Value == 0 ? null : m.LocName(d.LocationId), d.Currency, d.ExtDocNo == "" ? null : d.ExtDocNo, d.Comment == "" ? null : d.Comment,
                d.Lines.Select(l => l.ChargeNo != null
                    // A charge line: the charge, qty, price, taxes, and its assignment (method and the receipts / invoices it went to).
                    ? new InvoiceDraftLineReq("Charge", null, null, l.Memo, l.Qty, l.Price, null, TaxCodes(m, l.TaxIds), Dept: l.Dept, Project: l.Project,
                        Charge: l.ChargeNo, AssignTo: ChargeTargets(gl, l), AssignMethod: l.AssignMethod, LineDiscountPct: l.LineDiscountPct)
                    : l.ItemId.Value == 0 && l.AccountId.Value != 0
                    // A purchase invoice's G/L account line: account, amount (qty × price, with its sign), taxes, description, dept / project.
                    ? new InvoiceDraftLineReq("Account", null, m.Code(l.AccountId), l.Memo, null, null,
                        GlBook.LineAmount(l.Qty == 0 ? 1 : Math.Abs(l.Qty), l.Price, l.LineDiscountPct, gl.DecimalsOf(d.Currency)), TaxCodes(m, l.TaxIds), Dept: l.Dept, Project: l.Project)
                    : new InvoiceDraftLineReq("Item", ItemKey(m, l.ItemId), null, l.Memo, l.Qty, l.Price, null, TaxCodes(m, l.TaxIds),
                    l.LotNo, l.SerialNo, l.Expiry, l.Dept, l.Project, LineDiscountPct: l.LineDiscountPct)).ToList(), DocumentDate: d.DocumentDate, CurrencyRate: d.EnteredRate,
                PricesIncludeTax: d.PricesIncludeTax, Salesperson: d.Salesperson, ShipTo: d.ShipTo, BillTo: d.BillTo, GenBus: d.GenBus, PartyGroup: d.PartyGroup));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (GlBook.IsBill(d))
        {
            // A bill posted without a draft: its G/L lines at their net amounts (the draft adds the tax on top, as it posted).
            if (d.Currency != "") throw new ArgumentException(L.T("{0} {1} is a foreign-currency document: only the local-currency amount excluding tax was recorded at posting, so it cannot be copied as is; enter a new document directly", Title(d), d.No));
            var gls = d.Lines.Where(l => l.AccType == LineAccountType.GL).ToList();
            if (gls.Any(l => l.VatBaseOnLine != null)) throw new ArgumentException(L.T("{0} {1} has full-tax lines: it cannot be copied as is; enter a new document directly", Title(d), d.No));
            var x = InvoiceDraftOps.SaveDraft(gl, null, new InvoiceDraftReq(GlBook.IsCustomerBill(d) ? "sales" : "purchase", m.ContactById(d.ContactId)?.Name,
                d.Date, d.DueDate, null, d.Currency, d.ExtDocNo == "" ? null : d.ExtDocNo, d.Comment == "" ? null : d.Comment,
                gls.Select(l => new InvoiceDraftLineReq("Account", null, m.Code(l.AccountId), l.Memo, 1, null, l.NetAmount, TaxCodes(m, l.TaxIds),
                    Dept: l.Dept, Project: l.Project)).ToList(), DocumentDate: d.DocumentDate, PartyGroup: d.PartyGroup));
            x.CorrectsDocNo = no; draftNo = x.No;
        }
        else if (d.Kind == GlKind.Journal && d.Origin == "" && d.Currency == ""
                 && !gl.CvEntries.OfDoc(d.Id, d.No).Any()
                 && d.Lines.All(l => l.AccountId.Value != 0 && l.ItemId.Value == 0 && l.BankAccountId.Value == 0 && l.BankCode == null
                                     && l.VatPostingType == null && l.TaxIds.Count == 0 && l.AccType is null or LineAccountType.GL))
        {
            // A plain journal posted straight (API / MCP): a voucher document with its lines.
            var x = VoucherOps.SaveVoucher(m, null, new VoucherReq(d.Date, d.Comment == "" ? null : d.Comment, d.ReasonCode,
                d.Lines.Select(l => new VoucherLineReq(m.Code(l.AccountId) ?? "", l.Debit, l.Credit, l.Memo, l.Dept, l.Project)).ToList(),
                DocumentDate: d.DocumentDate));
            x.CorrectsDocNo = no; draftNo = x.No;
        }

        if (draftNo == null)
        {
            if (m.Orders.ByPostedDocNo(d.No) is { } o)
                throw new ArgumentException(L.T("{0} {1} was posted from {2} {3}: the order has no correction draft; reverse it and post again on the order", Title(d), d.No, o.Side.Text(), o.No));
            if (m.ReturnOrders.ByPostedDocNo(d.No) is { } ro)
                throw new ArgumentException(L.T("{0} {1} was posted from return order {2}: the return order has no correction draft; reverse it and post again on the return order", Title(d), d.No, ro.No));
            throw new ArgumentException(L.T("{0} {1} has no draft that can be copied as is: reverse it and enter a new document directly", Title(d), d.No));
        }
        return CorrectionOf(m, draftNo)!;
    }

    /// Where a posted charge line's assignment went, as the draft takes it: a receipt / invoice no. when it went to all of that
    /// document's inbound entries, else each entry as #no.
    static List<string> ChargeTargets(GlBook gl, GlLine l)
    {
        var to = new List<string>();
        foreach (var g in l.Assign.Select(a => gl.Iles.Get(a.IleNo)).GroupBy(e => e.DocId))
        {
            var all = gl.Iles.OfDoc(g.Key.Value).Where(e => e.Qty > 0).Select(e => e.No).ToHashSet();
            if (all.SetEquals(g.Select(e => e.No))) to.Add(g.First().DocNo);
            else to.AddRange(g.Select(e => $"#{e.No}"));
        }
        return to;
    }

    static string? ItemKey(BcMaster m, int itemId) =>
        itemId == 0 ? null : m.ItemById(itemId) is { } i ? (i.No != "" ? i.No : i.Name) : null;

    static List<string> TaxCodes(BcMaster m, List<int> ids) =>
        ids.Select(id => m.Tax(id)?.Code ?? throw new ArgumentException(L.T("Tax #{0} no longer exists", id))).ToList();
}
