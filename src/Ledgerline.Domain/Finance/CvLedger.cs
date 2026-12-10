using System.Reflection;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Customer Ledger / Vendor Ledger (Customer / Vendor Ledger Entries) and their detailed ledger entries, BC style.
// A ledger entry is written once, when its document or journal line posts; what happens to it afterwards (applications,
// payment discounts, exchange rate adjustments, realized gains and losses, unapplications) is appended as detailed entries.
// Remaining Amount and Remaining Amt. (LCY) are the sums of the detailed entries (FlowFields in BC).
//
// Application of an amount A between an entry being paid (O, e.g. an invoice) and the paying entry (N, e.g. a payment), same currency:
//   O: apply -A at O's original rate;  N: apply +A at the same LCY amount (applications post nothing to the G/L);
//   O: payment discount / payment tolerance (the rest of O that is let go), at N's rate, to the posting group's discount / tolerance account;
//   N: realized gain / loss = what N really gave in LCY - what O was booked at (to the currency's realized gains / losses account);
//   O and N: the unrealized gain / loss earlier exchange rate adjustments put on them is reversed in proportion (BC behaviour).
// Positive LCY on a gain / loss detailed entry = more receivable or less payable = a gain.

public enum CvSide { Customer, Vendor }
public enum CvDocType { None, Payment, Invoice, CreditMemo, FinanceChargeMemo, Reminder, Refund, DebitNote }
public enum DtlType { InitialEntry, Application, UnrealizedLoss, UnrealizedGain, RealizedLoss, RealizedGain, PaymentDiscount, PaymentTolerance }

public static class CvText
{
    public static string Text(this CvSide s) => s == CvSide.Customer ? L.T("Customer") : L.T("Vendor");
    public static string Text(this CvDocType t) => t switch
    {
        CvDocType.Payment => L.T("Payment"), CvDocType.Invoice => L.T("Invoice"), CvDocType.CreditMemo => L.T("Credit memo"), CvDocType.DebitNote => L.T("Debit memo"),
        CvDocType.FinanceChargeMemo => L.T("Finance charge memo"), CvDocType.Reminder => L.T("Reminder"), CvDocType.Refund => L.T("Refund"), _ => ""
    };
    public static string Text(this DtlType t) => t switch
    {
        DtlType.InitialEntry => L.T("Initial entry"), DtlType.Application => L.T("Application"), DtlType.UnrealizedLoss => L.T("Unrealized loss"), DtlType.UnrealizedGain => L.T("Unrealized gain"),
        DtlType.RealizedLoss => L.T("Realized loss"), DtlType.RealizedGain => L.T("Realized gain"), DtlType.PaymentDiscount => L.T("Payment discount"), _ => L.T("Payment tolerance")
    };
    public static CvDocType ParseDocType(string? s) => L.Norm(s) switch
    {
        null or "" => CvDocType.None,
        "payment" or "Payment" => CvDocType.Payment, "invoice" or "Invoice" => CvDocType.Invoice,
        "credit-memo" or "Credit (alias)" or "Credit memo" => CvDocType.CreditMemo, "debit-note" or "Debit (alias)" or "Debit memo" => CvDocType.DebitNote, "refund" or "Refund" => CvDocType.Refund,
        "finance-charge-memo" or "Finance charge memo" => CvDocType.FinanceChargeMemo, "reminder" or "Reminder" => CvDocType.Reminder,
        _ => throw new ArgumentException(L.T("Unknown document type: {0} (payment / invoice / credit-memo / debit-note / refund)", s))
    };
    public static CvSide ParseSide(string? s) => L.Norm(s) switch
    {
        "customer" or "Customer" => CvSide.Customer, "vendor" or "Vendor" => CvSide.Vendor,
        _ => throw new ArgumentException(L.T("Unknown value: {0} (customer / vendor)", s))
    };
}

/// Customer ledger entry / vendor ledger entry. Amounts carry the G/L sign: a customer invoice and a vendor payment are positive.
public class CvEntry
{
    public int No { get; set; }
    public CvSide Side { get; set; }
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    /// Document Date of the document that made it; blank = the posting date.
    public DateTime? DocumentDate { get; set; }
    /// Salesperson / purchaser code of the document that made it (blank = none).
    public string? Salesperson { get; set; }
    public CvDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public int DocId { get; set; }
    public string ExtDocNo { get; set; } = "";
    public string Description { get; set; } = "";
    /// Currency (blank = LCY), original rate (the rate it posted at) and adjusted rate (the last exchange rate adjustment's).
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; } = 1;
    public decimal AdjustedRate { get; set; } = 1;
    /// Original amount / original amount (LCY): the initial entry.
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    /// Remaining amount / remaining amount (LCY): the sums of the detailed entries (recomputed when the book is loaded).
    public decimal Remaining { get; set; }
    public decimal RemainingLcy { get; set; }
    public DateTime DueDate { get; set; }
    public string PaymentTerms { get; set; } = "";
    /// Payment discount date, original payment discount possible, remaining payment discount possible (in the entry's currency, with the entry's sign).
    public DateTime? PmtDiscDate { get; set; }
    public decimal OrigPmtDiscPossible { get; set; }
    public decimal RemPmtDiscPossible { get; set; }
    /// Max. payment tolerance (positive, in the entry's currency).
    public decimal MaxPaymentTolerance { get; set; }
    public bool Open { get; set; } = true;
    /// Closed by Entry No., Closed at Date, Closed by Amount.
    public int ClosedByNo { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal ClosedByAmount { get; set; }
    /// The receivables / payables account and the posting group it came from.
    public int AccountId { get; set; }
    public string PostingGroup { get; set; } = "";
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    /// Last reminder level and the issued reminder's due date (the next level's grace period counts from it); last finance charge date.
    public int LastReminderLevel { get; set; }
    public DateTime? LastReminderDue { get; set; }
    public DateTime? LastFinChargeDate { get; set; }
    public bool Reversed { get; set; }
    public int ReversalOfNo { get; set; }
}

/// Detailed Cust. / Vendor Ledg. Entry: appended, never changed (an unapplication appends the opposite).
public class DtlEntry
{
    public int No { get; set; }
    public CvSide Side { get; set; }
    public int EntryNo { get; set; }
    public DtlType Type { get; set; }
    public DateTime Date { get; set; }
    public CvDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    public int ContactId { get; set; }
    /// Applied Cust./Vend. Ledger Entry No. and the application this belongs to.
    public int AppliedEntryNo { get; set; }
    public int ApplicationNo { get; set; }
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    public bool Unapplied { get; set; }
    public int UnappliedByNo { get; set; }
    public DateTime InitialDueDate { get; set; }
    public CvDocType InitialDocType { get; set; }
    /// The receivables / payables account and the account on the other side (discount, tolerance, gains / losses); 0 = no G/L.
    public int ControlAccountId { get; set; }
    public int OffsetAccountId { get; set; }
    /// On the paid entry's application: the payment discount it still had (restored by an unapplication).
    public decimal? RemPmtDiscBefore { get; set; }
    /// Parallel-currency amount by slot, signed like AmountLcy; missing = 0.
    public Dictionary<int, decimal>? Parallel { get; set; }
}

public record ApplyTarget(CvEntry Entry, decimal? Max = null);
public record ApplyEntryReq(int EntryNo, decimal? Amount = null);
/// Post Application: the applying entry and the entries it is applied to (amount = how much of each; blank = all).
/// Memo (the description of the application document): added to the posting batch's description (after the "Application ..." line of the posting batch / register); blank = as before.
public record ApplyReq(string Side, int EntryNo, List<ApplyEntryReq> Entries, DateTime? Date = null, string? Memo = null);
public record UnapplyReq(DateTime? Date = null);

public partial class GlBook
{
    public Ledgerline.Domain.Tables.ICvTable CvEntries { get; private set; } = new Ledgerline.Domain.Tables.MemCvTable();
    public Ledgerline.Domain.Tables.IDtlTable DtlEntries { get; private set; } = new Ledgerline.Domain.Tables.MemDtlTable();

    // ---------- undo: everything a posting changes in place can be put back if it fails (or was only a preview) ----------
    readonly List<Action> _undo = new();
    int _depth;
    static readonly MethodInfo Mwc = typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// Direct mode: a row that was Touched tells the database table object "this row may have changed" (see the dirty rows of PgAppendTable).
    public Action<object>? OnTouched { get; set; }

    /// Remember an object's fields before changing them.
    internal void Touch<T>(T o) where T : class
    {
        OnTouched?.Invoke(o);
        var copy = (T)Mwc.Invoke(o, null)!;
        _undo.Add(() =>
        {
            foreach (var p in typeof(T).GetProperties())
                if (p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0) p.SetValue(o, p.GetValue(copy));
        });
    }

    /// Change a row in place without an undo record (it was just added in this posting, and undoing works by trimming the appended rows): only tell the database table object that this row changed.
    internal void Dirty(object o) => OnTouched?.Invoke(o);

    internal void OnUndo(Action a) => _undo.Add(a);

    static Ledgerline.Domain.Tables.IAppendable AppendableOf<T>(List<T> l) => new Ledgerline.Domain.Tables.ListAppendable<T>(l);

    Ledgerline.Domain.Tables.IAppendable[] Appendable() =>
        [Docs, Entries, Iles, Values, Registers, VatEntries, CvEntries, DtlEntries, BankEntries, WhtEntries, Reminders, FinChargeMemos, BankRecs, ExchAdjRegisters];

    public record BookMark(int[] Counts, int Undo, int Id, Dictionary<GlKind, int> Seq, int Txn, int LastTxn);

    public BookMark MarkNow() => new(Appendable().Select(l => l.Count).ToArray(), _undo.Count, _id, new(_seq), _txn, _lastTxn);

    /// Cut every list back to the mark and undo every change since; with scalars, the number series too (a preview).
    public void Rollback(BookMark m, bool scalars)
    {
        var lists = Appendable();
        for (var i = 0; i < lists.Length; i++) lists[i].TrimTo(m.Counts[i]);
        foreach (var list in _byItem.Values) list.RemoveAll(x => x.No > m.Counts[2]);
        for (var i = _undo.Count - 1; i >= m.Undo; i--) _undo[i]();
        _undo.RemoveRange(m.Undo, _undo.Count - m.Undo);
        if (scalars) { _id = m.Id; _seq.Clear(); foreach (var (k, v) in m.Seq) _seq[k] = v; _txn = m.Txn; _lastTxn = m.LastTxn; }
        _version++;
        _apps.Clear(); _appsStale = false;
        if (_lazyIles) _appsStale = Iles.Count > 0;
        else if (Iles.Count > 0) Replay();
    }

    /// Roll back while an exception is being thrown outward: if the rollback itself also fails (in database mode the transaction was aborted by a statement that failed, and the SQL the rollback has to send gets 25P02 "transaction aborted"),
    /// it must not cover the original exception, otherwise the caller cannot recognize the original error (for example a 40001 conflict under repeatable read would not be retried).
    void RollbackQuietly(BookMark mark)
    {
        try { Rollback(mark, false); }
        catch { /* The original exception is more useful, and is thrown on by the caller's throw */ }
    }

    /// Run a write as one unit: if ANY exception is thrown (ArgumentException, DomainException, or unexpected),
    /// nothing it did stays behind. Also binds per-book Money decimal precision for the duration of the operation.
    public T Atomic<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        using var _ = Money.Scope(M.Company.AmountDecimals);
        try { return f(); }
        catch { RollbackQuietly(mark); throw; }
        finally { _depth--; if (_depth == 0) { _undo.Clear(); _parExact = null; } }
    }

    // ---------- lookups ----------
    public List<DtlEntry> DtlOf(CvEntry e) => DtlEntries.OfEntry(e.Side, e.No);

    public CvEntry Cv(CvSide side, int no) => CvEntries.Find(side, no)
        ?? throw new ArgumentException(L.T("No {0} ledger entry #{1}", side.Text(), no));

    public IEnumerable<CvEntry> CvOf(CvSide side) => CvEntries.OfSide(side);

    public decimal RemainingAt(CvEntry e, DateTime asOf) => DtlOf(e).Where(x => x.Date <= asOf).Sum(x => x.Amount);
    public decimal RemainingLcyAt(CvEntry e, DateTime asOf) => DtlOf(e).Where(x => x.Date <= asOf).Sum(x => x.AmountLcy);

    /// The contact's balance in LCY (all entries, or up to a date).
    public decimal BalanceLcy(CvSide side, int contactId, DateTime? asOf = null) =>
        CvEntries.OfParty(side, contactId).Sum(e => asOf is { } d ? RemainingLcyAt(e, d) : e.RemainingLcy);

    /// After loading: Remaining amounts from the detailed entries.
    void RecalcRemaining()
    {
        foreach (var e in CvEntries.ScanAll())
        {
            var d = DtlOf(e);
            e.Remaining = d.Sum(x => x.Amount);
            e.RemainingLcy = d.Sum(x => x.AmountLcy);
        }
    }

    PartyGroup GroupOf(CvEntry e) => (e.Side == CvSide.Customer ? M.CustomerGroups : M.VendorGroups).FirstOrDefault(g => g.Code == e.PostingGroup)
        ?? throw new ArgumentException(L.T("{0} posting group not found: {1}", e.Side.Text(), e.PostingGroup));

    int GroupAcc(CvEntry e, decimal offsetDmc, Func<PartyGroup, int> debit, Func<PartyGroup, int> credit, string what)
    {
        var g = GroupOf(e);
        var id = offsetDmc > 0 ? debit(g) : credit(g);
        if (id == 0) throw new ArgumentException(L.T("{0} posting group {1} has no {2}{3} account", e.Side.Text(), g.Code, what, (offsetDmc > 0 ? L.T("Debit") : L.T("Credit"))));
        return id;
    }

    int GainAcc(string currency, bool realized, bool gain)
    {
        var c = Cur(currency) ?? throw new ArgumentException(L.T("Local-currency entries have no exchange gain or loss"));
        var id = (realized, gain) switch
        {
            (true, true) => c.RealizedGainsAccId, (true, false) => c.RealizedLossesAccId,
            (false, true) => c.UnrealizedGainsAccId, _ => c.UnrealizedLossesAccId
        };
        if (id == 0) throw new ArgumentException(L.T("Currency {0} has no {1}{2} account", c.Code, (realized ? L.T("Realized") : L.T("Unrealized")), (gain ? L.T("gain") : L.T("loss"))));
        return id;
    }

    // ---------- writing entries ----------
    /// Blocked (BC Blocked) on a new customer / vendor ledger entry. Customer All: nothing posts; Invoice: no invoice or debit note
    /// (credit memos, payments and refunds still post). Vendor All: nothing posts; Payment: no payment. Privacy blocked stops everything.
    void CheckPartyBlocked(CvSide side, Contact c, CvDocType type)
    {
        if (c.PrivacyBlocked) throw new ArgumentException(L.T("{0} {1} is frozen for privacy and cannot be posted", side.Text(), c.Name));
        var b = (side == CvSide.Customer ? c.Cust : c.Vend).Blocked;
        var stop = b == PartyBlocked.All
            || side == CvSide.Customer && b == PartyBlocked.Invoice && type is CvDocType.Invoice or CvDocType.DebitNote
            || side == CvSide.Vendor && b == PartyBlocked.Payment && type == CvDocType.Payment;
        if (stop) throw new ArgumentException(L.T("{0} {1} is frozen ({2}) and cannot be posted{3}", side.Text(), c.Name, b.Text(), type.Text()));
    }

    /// A new ledger entry and its initial detailed entry. Discount and tolerance come from the document's payment terms.
    internal CvEntry NewCv(CvSide side, GlDoc d, Contact c, CvDocType type, decimal amount, decimal amountLcy, Cell control, string description,
        DateTime? due = null, DateTime? discDate = null, decimal discPct = 0)
    {
        CheckPartyBlocked(side, c, type);
        var group = side == CvSide.Customer ? c.CustomerGroup ?? "" : c.VendorGroup ?? "";
        var e = new CvEntry
        {
            No = CvEntries.NextNo(side), Side = side, ContactId = c.Id, Date = d.Date, DocumentDate = d.DocumentDate, Salesperson = d.Salesperson,
            DocType = type, DocNo = d.No, DocId = d.Id,
            ExtDocNo = d.ExtDocNo, Description = description, Currency = d.Currency, Rate = d.Rate, AdjustedRate = d.Rate,
            Amount = amount, AmountLcy = amountLcy, DueDate = due ?? d.Date, PmtDiscDate = discDate, PaymentTerms = d.PaymentTerms,
            AccountId = control.Id, PostingGroup = group, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
        };
        if (discPct != 0 && discDate != null) e.OrigPmtDiscPossible = e.RemPmtDiscPossible = RoundIn(e.Currency, amount * discPct / 100);
        if (type is CvDocType.Invoice or CvDocType.CreditMemo or CvDocType.DebitNote && (M.PaymentTolerancePct > 0 || M.MaxPaymentTolerance > 0))
        {
            var byPct = M.PaymentTolerancePct > 0 ? RoundIn(e.Currency, Math.Abs(amount) * M.PaymentTolerancePct / 100) : decimal.MaxValue;
            var byMax = M.MaxPaymentTolerance > 0 ? RoundIn(e.Currency, M.MaxPaymentTolerance / d.Rate) : decimal.MaxValue;
            e.MaxPaymentTolerance = Math.Min(byPct, byMax);
        }
        CvEntries.Add(e);
        AddDtl(e, DtlType.InitialEntry, d.Date, amount, amountLcy, d.No, type, par: CvInitialParallel(d, control.Id, amount, amountLcy));
        // Nothing left to pay or apply (a zero-amount document): closed at posting, as BC (Open = remaining ≠ 0).
        CloseIfZero(e, e, d.Date, 0);
        return e;
    }

    DtlEntry AddDtl(CvEntry e, DtlType t, DateTime date, decimal amount, decimal lcy, string docNo, CvDocType docType,
        int applied = 0, int app = 0, int offset = 0, Dictionary<int, decimal>? par = null)
    {
        Touch(e);
        e.Remaining += amount;
        e.RemainingLcy += lcy;
        var x = new DtlEntry
        {
            No = DtlEntries.NextNo, Side = e.Side, EntryNo = e.No, Type = t, Date = date, DocType = docType, DocNo = docNo, Currency = e.Currency,
            Amount = amount, AmountLcy = lcy, ContactId = e.ContactId, AppliedEntryNo = applied, ApplicationNo = app, TransactionNo = _txn,
            RegisterNo = _reg?.No ?? 0, InitialDueDate = e.DueDate, InitialDocType = e.DocType, ControlAccountId = e.AccountId, OffsetAccountId = offset,
            Parallel = Clean(par)
        };
        DtlEntries.Add(x);
        return x;
    }

    /// The G/L side of a detailed entry: the receivables / payables account and the account on the other side, in LCY and in
    /// the parallel currencies exactly as the detailed entry has them (lines in parallel currencies only when LCY has none).
    void DtlGl(GlDoc d, DateTime date, CvEntry e, decimal lcy, int offset, string memo, Dictionary<int, decimal>? par = null)
    {
        par = Clean(par);
        if (lcy == 0 && par == null) return;
        var keep = d.ContactId;
        d.ContactId = ContactId.From(e.ContactId);
        var control = new Cell(e.AccountId, L.T("{0} posting group {1}", e.Side.Text(), e.PostingGroup));
        if (lcy != 0)
        {
            _parExact = par ?? new();
            Gl(d, date, control, lcy, memo);
            _parExact = Neg(par) ?? new();
            Gl(d, date, new Cell(offset, memo), -lcy, memo);
        }
        else
        {
            AddParOnly(d, date, control, par!, memo);
            AddParOnly(d, date, new Cell(offset, memo), Neg(par)!, memo);
        }
        d.ContactId = keep;
    }

    decimal UnrealizedOf(CvEntry e) => DtlOf(e).Where(x => x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss).Sum(x => x.AmountLcy);

    int NextApplicationNo() => DtlEntries.NextApplicationNo();

    // ---------- application ----------
    /// Apply the applying entry (and other entries of its sign) to entries of the opposite sign, oldest first.
    /// Called while a posting is open (a payment, a journal, a credit memo) or by PostApplication. Returns the amount applied.
    internal decimal ApplySet(GlDoc d, CvEntry applying, List<ApplyTarget> targets, DateTime date, int appNo)
    {
        var all = targets.Select(t => t.Entry).Append(applying).Distinct().ToList();
        foreach (var e in all)
        {
            if (e.Side != applying.Side || e.ContactId != applying.ContactId) throw new ArgumentException(L.T("Entry #{0} does not belong to the same {1}", e.No, applying.Side.Text()));
            if (e.Currency != applying.Currency) throw new ArgumentException(L.T("Currency {1} of entry #{0} differs from {3} of #{2} (applying across currencies is not supported)", e.No, Show(e.Currency), applying.No, Show(applying.Currency)));
            if (!e.Open) throw new ArgumentException(L.T("{0} ledger entry #{1} ({2}) is already settled", e.Side.Text(), e.No, e.DocNo));
            if (e.Date > date) throw new ArgumentException(L.T("Application date {0:yyyy-MM-dd} is before the posting date {2:yyyy-MM-dd} of entry #{1}", date, e.No, e.Date));
        }
        var left = targets.Where(t => t.Max != null).ToDictionary(t => t.Entry.No, t => t.Max!.Value);
        var sign = Math.Sign(applying.Remaining);
        var opposite = targets.Select(t => t.Entry).Where(e => Math.Sign(e.Remaining) == -sign).OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
        var same = targets.Select(t => t.Entry).Where(e => e != applying && Math.Sign(e.Remaining) == sign).OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
        same.Add(applying);
        decimal total = 0;
        foreach (var o in opposite)
            foreach (var n in same)
            {
                if (o.Remaining == 0) break;
                if (n.Remaining == 0) continue;
                var avail = left.TryGetValue(n.No, out var ln) ? ln : Math.Abs(n.Remaining);
                decimal? cap = left.TryGetValue(o.No, out var lo) ? lo : null;
                if (avail <= 0 || cap <= 0) continue;
                var (a, x) = ApplyPair(d, n, o, avail, cap, date, appNo);
                if (left.ContainsKey(n.No)) left[n.No] -= a;
                if (left.ContainsKey(o.No)) left[o.No] -= a + x;
                if (n == applying) total += a;
                else if (o == applying) total += a + x;
            }
        if (total == 0 && !DtlEntries.AnyOfApplication(appNo)) throw new ArgumentException(L.T("There is nothing to apply (only open entries in opposite directions can be applied to each other)"));
        return total;
    }

    static string Show(string cur) => cur == "" ? L.T("Local currency") : cur;

    /// One application between N (the paying side) and O (the paid side). Returns what N gave and what O let go (discount, tolerance).
    (decimal A, decimal X) ApplyPair(GlDoc d, CvEntry n, CvEntry o, decimal avail, decimal? cap, DateTime date, int appNo)
    {
        int sO = Math.Sign(o.Remaining), sN = Math.Sign(n.Remaining);
        if (sO == 0 || sN == 0 || sO == sN) return (0, 0);
        decimal remO = Math.Abs(o.Remaining), remN = Math.Abs(n.Remaining);
        avail = Math.Min(avail, remN);
        var capO = Math.Min(remO, cap ?? remO);

        // 1. How much: payment discount if paid in full by the discount date; tolerance if the payment falls short by no more than allowed.
        // (Only a payment or a refund earns a discount or a tolerance; a credit memo just applies its amount.)
        decimal disc = 0, tol = 0, a;
        var paying = n.DocType is CvDocType.Payment or CvDocType.Refund;
        var discAmt = paying ? Math.Abs(o.RemPmtDiscPossible) : 0;
        if (discAmt != 0 && o.PmtDiscDate is { } dd && date <= dd && capO == remO && avail >= remO - discAmt) { disc = discAmt; a = remO - disc; }
        else
        {
            a = Math.Min(avail, capO);
            if (paying && capO == remO && a == remN && a < remO && o.MaxPaymentTolerance > 0 && remO - a <= o.MaxPaymentTolerance) tol = remO - a;
        }
        var x = disc + tol;
        if (a <= 0 && x == 0) return (0, 0);
        bool closeO = a + x == remO, closeN = a == remN;

        // 2. Unrealized gains / losses from earlier adjustments, reversed in proportion.
        var uO = UnrealizedOf(o); var uN = UnrealizedOf(n);
        var revO = uO == 0 ? 0 : closeO ? -uO : -Money.Round(uO * (a + x) / remO);
        var revN = uN == 0 ? 0 : closeN ? -uN : -Money.Round(uN * a / remN);

        // 3. LCY: O leaves at its own rate; the discount / tolerance at N's rate; N's own value against O's gives the realized gain / loss.
        var extras = new List<(DtlType T, decimal F, decimal L)>();
        if (disc != 0) extras.Add((DtlType.PaymentDiscount, disc, -sO * Money.Round(disc * n.Rate)));
        if (tol != 0) extras.Add((DtlType.PaymentTolerance, tol, -sO * Money.Round(tol * n.Rate)));
        var bookO = closeO ? o.RemainingLcy + revO : sO * Money.Round((a + x) * o.Rate);
        var appLcy = -bookO - extras.Sum(e => e.L);
        var bookN = closeN ? n.RemainingLcy + revN : sN * Money.Round(a * n.Rate);
        var realized = appLcy - bookN;

        // 3b. The same in each parallel currency, on its own: O leaves at its carrying amount in it (in proportion, all of it when it
        // closes), the discount / tolerance at N's own rate in it, and N's carrying amount against that gives the realized gain / loss.
        var appP = new Dictionary<int, decimal>();
        var extrasP = extras.Select(_ => new Dictionary<int, decimal>()).ToList();
        var realizedP = new Dictionary<int, decimal>();
        foreach (var p in M.ParallelCurrencies)
        {
            var s = p.Slot;
            decimal remPO = ParRemaining(o, s), remPN = ParRemaining(n, s);
            var bookOp = closeO ? remPO : Money.Round(remPO * (a + x) / remO, p.Decimals);
            var rateN = n.Amount == 0 ? 0 : ParInitial(n, s) / n.Amount;
            for (var i = 0; i < extras.Count; i++) extrasP[i][s] = -sO * Money.Round(extras[i].F * rateN, p.Decimals);
            appP[s] = -bookOp - extrasP.Sum(m => m[s]);
            var bookNp = closeN ? remPN : Money.Round(remPN * a / remN, p.Decimals);
            realizedP[s] = appP[s] - bookNp;
        }

        // 4. Write the detailed entries (and the G/L for those that have an account on the other side).
        var docNo = d.No; var dt = n.DocType;
        if (revO != 0) Unreal(d, o, n, revO, uO > 0, date, appNo);
        if (revN != 0) Unreal(d, n, o, revN, uN > 0, date, appNo);
        var discBefore = o.RemPmtDiscPossible;
        AddDtl(o, DtlType.Application, date, -sO * a, appLcy, docNo, dt, n.No, appNo, par: appP).RemPmtDiscBefore = discBefore;
        AddDtl(n, DtlType.Application, date, sO * a, -appLcy, docNo, dt, o.No, appNo, par: Neg(appP));
        for (var i = 0; i < extras.Count; i++)
        {
            var (t, f, l) = extras[i];
            var acc = t == DtlType.PaymentDiscount
                ? GroupAcc(o, -l, g => g.PmtDiscDebitAccId, g => g.PmtDiscCreditAccId, L.T("Payment discount"))
                : GroupAcc(o, -l, g => g.PmtTolDebitAccId, g => g.PmtTolCreditAccId, L.T("Payment tolerance"));
            AddDtl(o, t, date, -sO * f, l, docNo, dt, n.No, appNo, acc, extrasP[i]);
            DtlGl(d, date, o, l, acc, $"{t.Text()} {o.DocNo}", extrasP[i]);
        }
        if (realized != 0)
        {
            var acc = GainAcc(n.Currency, true, realized > 0);
            AddDtl(n, realized > 0 ? DtlType.RealizedGain : DtlType.RealizedLoss, date, 0, realized, docNo, dt, o.No, appNo, acc);
            DtlGl(d, date, n, realized, acc, L.T("Realized exchange {0} {1}↔{2}", (realized > 0 ? L.T("gain") : L.T("loss")), n.DocNo, o.DocNo));
        }
        foreach (var (s, v) in realizedP.Where(kv => kv.Value != 0))
        {
            // A base-currency item uses the parallel currency's own gain / loss accounts.
            var p = ParallelOf(s);
            var acc = GainAcc(n.Currency == "" ? p.Currency : n.Currency, true, v > 0);
            var par = new Dictionary<int, decimal> { [s] = v };
            AddDtl(n, v > 0 ? DtlType.RealizedGain : DtlType.RealizedLoss, date, 0, 0, docNo, dt, o.No, appNo, acc, par);
            DtlGl(d, date, n, 0, acc, L.T("Parallel currency {0} realized exchange {1} {2}↔{3}", p.Currency, (v > 0 ? L.T("gain") : L.T("loss")), n.DocNo, o.DocNo), par);
        }

        // 5. Unrealized VAT of either document is realized in proportion (BC: unrealized VAT on partial payments).
        RealizeVatPart(d, o, a + x, closeO, date, appNo);
        RealizeVatPart(d, n, a, closeN, date, appNo);

        // 6. Closed?
        CloseIfZero(o, n, date, a + x);
        CloseIfZero(n, o, date, a);
        if (o.Remaining == 0 && o.RemPmtDiscPossible != 0) { Touch(o); o.RemPmtDiscPossible = 0; }
        if (o.Remaining != 0 && disc == 0 && o.PmtDiscDate is { } d2 && date > d2 && o.RemPmtDiscPossible != 0) { /* lapsed: kept as BC keeps it */ }
        return (a, x);
    }

    void Unreal(GlDoc d, CvEntry e, CvEntry other, decimal lcy, bool wasGain, DateTime date, int appNo)
    {
        var acc = GainAcc(e.Currency, false, wasGain);
        AddDtl(e, wasGain ? DtlType.UnrealizedGain : DtlType.UnrealizedLoss, date, 0, lcy, d.No, other.DocType, other.No, appNo, acc);
        DtlGl(d, date, e, lcy, acc, L.T("Reverse unrealized exchange {0} {1}", (wasGain ? L.T("gain") : L.T("loss")), e.DocNo));
    }

    void CloseIfZero(CvEntry e, CvEntry by, DateTime date, decimal amount)
    {
        if (e.Remaining != 0) return;
        Touch(e);
        e.Open = false; e.ClosedByNo = by.No; e.ClosedAt = date; e.ClosedByAmount = amount;
    }

    /// Unrealized VAT (realized on receipt / payment) of the entry's document: realized in proportion to what was applied (all of what is left when it closes).
    void RealizeVatPart(GlDoc d, CvEntry e, decimal applied, bool closing, DateTime date, int appNo)
    {
        if (e.DocId == 0 || e.Amount == 0) return;
        var pending = VatEntries.OfDoc(e.DocId, e.DocNo).Where(v => v.RemainingUnrealizedAmount != 0 && v.UnrealizedEntryNo == 0
            && M.Tax(v.TaxId)?.Trigger == TaxTrigger.Payment).ToList();
        if (pending.Count == 0) return;
        CheckVatPeriod(date);
        var share = applied / Math.Abs(e.Amount);
        foreach (var u in pending)
        {
            decimal amt = closing ? u.RemainingUnrealizedAmount : Money.Round(u.UnrealizedAmount * share);
            decimal bas = closing ? u.RemainingUnrealizedBase : Money.Round(u.UnrealizedBase * share);
            if (Math.Abs(amt) > Math.Abs(u.RemainingUnrealizedAmount)) amt = u.RemainingUnrealizedAmount;
            if (Math.Abs(bas) > Math.Abs(u.RemainingUnrealizedBase)) bas = u.RemainingUnrealizedBase;
            if (amt == 0 && bas == 0) continue;
            var keep = d.ContactId; d.ContactId = ContactId.From(e.ContactId);
            Gl(d, date, new Cell(u.RealAccountId, L.T("Realize VAT")), amt, L.T("Realize VAT (entry #{0} {1})", u.No, u.DocNo));
            Gl(d, date, new Cell(u.AccountId, L.T("Unrealized VAT")), -amt, L.T("Transfer out unrealized VAT (entry #{0} {1})", u.No, u.DocNo));
            d.ContactId = keep;
            Touch(u);
            u.RemainingUnrealizedAmount -= amt; u.RemainingUnrealizedBase -= bas;
            AddVatEntry(d, L.T("Receipts and payments"), new VatDraft(u.Type, M.Tax(u.TaxId)!, bas, u.RealNonDeductible ? 0 : amt, u.RealNonDeductible ? amt : 0,
                u.RealAccountId, u.RepIndex, u.Tags), date);
            var r = VatEntries.Last()!;
            r.UnrealizedEntryNo = u.No; r.ContactId = u.ContactId; r.VatRegNo = u.VatRegNo; r.CvApplicationNo = appNo;
        }
    }

    // ---------- Post application / Unapply ----------
    /// Post Application: apply posted entries to each other (no new document). Gains / losses and discounts post on the application date.
    public int PostApplication(ApplyReq r) => Atomic(() =>
    {
        var side = CvText.ParseSide(r.Side);
        var applying = Cv(side, r.EntryNo);
        var targets = r.Entries.Where(x => x.EntryNo != r.EntryNo).Select(x => new ApplyTarget(Cv(side, x.EntryNo), x.Amount)).ToList();
        if (targets.Count == 0) throw new ArgumentException(L.T("Select at least one entry to apply"));
        var date = r.Date ?? targets.Select(t => t.Entry.Date).Append(applying.Date).Max();
        CheckPeriodOpen(date);
        Open(L.T("Apply {0} entry #{1} {2}{3}", side.Text(), applying.No, applying.DocNo, (string.IsNullOrWhiteSpace(r.Memo) ? "" : L.T(": {0}", r.Memo.Trim()))),
            side == CvSide.Customer ? "SALESAPPL" : "PURCHAPPL");
        var d = new GlDoc { Id = 0, No = applying.DocNo, Date = date, ContactId = ContactId.From(applying.ContactId), Kind = GlKind.Journal };
        var app = NextApplicationNo();
        ApplySet(d, applying, targets, date, app);
        CloseRegister();
        return app;
    });

    /// The latest application an entry took part in (the one Unapply undoes).
    public int LatestApplication(CvEntry e) => DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied).Select(x => x.ApplicationNo).DefaultIfEmpty(0).Max();

    /// Unapply: append the opposite of every detailed entry of the application, reverse its G/L and realized VAT, reopen the entries.
    public int Unapply(CvSide side, int entryNo, UnapplyReq? r) => Atomic(() =>
    {
        var e0 = Cv(side, entryNo);
        var app = LatestApplication(e0);
        if (app == 0) throw new ArgumentException(L.T("{0} ledger entry #{1} has no application to unapply", side.Text(), entryNo));
        var dtl = DtlEntries.OfApplication(side, app).Where(x => !x.Unapplied).ToList();
        var entries = dtl.Select(x => x.EntryNo).Distinct().Select(no => Cv(side, no)).ToList();
        var last = dtl.Max(x => x.No);
        foreach (var e in entries)
        {
            if (DtlOf(e).FirstOrDefault(x => x.ApplicationNo > app && x.Type == DtlType.Application && !x.Unapplied) is { } later)
                throw new ArgumentException(L.T("Entry #{0} was applied again afterwards (application #{1}); unapply the later one first", e.No, later.ApplicationNo));
            if (DtlOf(e).Any(x => x.No > last && x.ApplicationNo == 0 && x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss))
                throw new ArgumentException(L.T("Entry #{0} was revalued in foreign currency after this application; this application cannot be unapplied", e.No));
            if (e.Reversed) throw new ArgumentException(L.T("Entry #{0} is reversed", e.No));
        }
        var date = r?.Date ?? dtl.Max(x => x.Date);
        if (date < dtl.Max(x => x.Date)) throw new ArgumentException(L.T("Unapply date cannot be earlier than the application date"));
        CheckPeriodOpen(date);
        Open(L.T("Reverse application #{0} ({1})", app, side.Text()), side == CvSide.Customer ? "UNAPPSALES" : "UNAPPPURCH");
        var d = new GlDoc { Id = 0, No = dtl[0].DocNo, Date = date, ContactId = ContactId.From(e0.ContactId), Kind = GlKind.Journal };
        foreach (var x in dtl.AsEnumerable().Reverse())
        {
            var e = entries.First(y => y.No == x.EntryNo);
            var back = AddDtl(e, x.Type, date, -x.Amount, -x.AmountLcy, d.No, x.DocType, x.AppliedEntryNo, app, x.OffsetAccountId, Neg(x.Parallel));
            back.Unapplied = true; back.UnappliedByNo = back.No;
            Touch(x); x.Unapplied = true; x.UnappliedByNo = back.No;
            if (x.OffsetAccountId != 0) DtlGl(d, date, e, -x.AmountLcy, x.OffsetAccountId, L.T("Reverse application: {0} {1}", x.Type.Text(), e.DocNo), Neg(x.Parallel));
            if (x.RemPmtDiscBefore is { } before) { Touch(e); e.RemPmtDiscPossible = before; }
        }
        foreach (var v in VatEntries.OfCvApplication(app).Where(v => !v.Reversed).ToList())
        {
            if (v.Closed) throw new ArgumentException(L.T("VAT entry #{0} realized by the application is already settled; the application cannot be reversed", v.No));
            CheckVatPeriod(date);
            var u = VatEntries.Get(v.UnrealizedEntryNo);
            var amt = v.Amount + v.NonDeductible;
            Gl(d, date, new Cell(v.AccountId, L.T("Reverse realized VAT")), -amt, L.T("Reverse realized VAT (entry #{0})", u.No));
            Gl(d, date, new Cell(u.AccountId, L.T("Unrealized VAT")), amt, L.T("Transfer back unrealized VAT (entry #{0})", u.No));
            var rv = v.Copy();
            rv.No = VatEntries.NextNo; rv.Base = -v.Base; rv.Amount = -v.Amount; rv.NonDeductible = -v.NonDeductible; rv.PostingDate = date; rv.VatDate = date;
            NegateFcyAndPar(rv);
            rv.TransactionNo = _txn; rv.RegisterNo = _reg!.No; rv.Reversed = true; rv.ReversalOfNo = v.No; rv.DocNo = d.No; rv.DocId = 0;
            VatEntries.Add(rv);
            Touch(v); v.Reversed = true; v.ReversedByNo = rv.No;
            Touch(u); u.RemainingUnrealizedAmount += amt; u.RemainingUnrealizedBase += v.Base;
        }
        foreach (var e in entries)
            if (e.Remaining != 0 && !e.Open) { Touch(e); e.Open = true; e.ClosedByNo = 0; e.ClosedAt = null; e.ClosedByAmount = 0; }
        CloseRegister();
        return app;
    });

    /// Close the open register; a register that appended no G/L entry is not kept (only detailed entries were written).
    void CloseRegister()
    {
        BalanceParallel();
        _reg!.To = Entries.Count;
        if (_reg.To >= _reg.From)
        {
            VerifyRegisterBalanced(_reg);
            Registers.Add(_reg);
        }
    }

    // ---------- reversal of journal transactions ----------
    /// Reversal transaction of a payment or journal line with customer / vendor / bank entries: must be unapplied first; the reversing entries
    /// close the originals (BC).
    void CheckCvReversible(HashSet<int> txns)
    {
        foreach (var e in CvEntries.OfTransactions(txns))
            if (e.Reversed) throw new ArgumentException(L.T("{0} ledger entry #{1} is reversed", e.Side.Text(), e.No));
            else if (DtlOf(e).Any(x => x.Type != DtlType.InitialEntry && !x.Unapplied && x.ApplicationNo != 0 || x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss && x.ApplicationNo == 0))
                throw new ArgumentException(L.T("{0} ledger entry #{1} ({2}) has been applied or had its rate adjusted: reverse the application before reversing", e.Side.Text(), e.No, e.DocNo));
        foreach (var b in BankEntries.OfTransactions(txns))
            if (b.StatementStatus == BankStmtStatus.Closed) throw new ArgumentException(L.T("Bank ledger entry #{0} is reconciled (statement {1}) and cannot be reversed", b.No, b.StatementNo));
    }

    void ReverseCv(HashSet<int> txns, DateTime? onDate = null)
    {
        foreach (var e in CvEntries.OfTransactions(txns).Where(e => !e.Reversed).ToList())
        {
            var r = new CvEntry
            {
                No = CvEntries.NextNo(e.Side), Side = e.Side, ContactId = e.ContactId, Date = onDate ?? e.Date, DocType = e.DocType, DocNo = e.DocNo,
                DocId = e.DocId, Description = L.T("Reverse {0}", e.Description), Currency = e.Currency, Rate = e.Rate, AdjustedRate = e.Rate, Amount = -e.Amount,
                AmountLcy = -e.AmountLcy, DueDate = e.DueDate, AccountId = e.AccountId, PostingGroup = e.PostingGroup, TransactionNo = _txn,
                RegisterNo = _reg!.No, Reversed = true, ReversalOfNo = e.No
            };
            CvEntries.Add(r);
            var initP = M.ParallelCurrencies.ToDictionary(p => p.Slot, p => ParInitial(e, p.Slot));
            var remP = M.ParallelCurrencies.ToDictionary(p => p.Slot, p => ParRemaining(e, p.Slot));
            AddDtl(r, DtlType.InitialEntry, r.Date, r.Amount, r.AmountLcy, r.DocNo, r.DocType, par: Neg(initP));
            var app = NextApplicationNo();
            var rem = e.Remaining; var remL = e.RemainingLcy;
            AddDtl(e, DtlType.Application, r.Date, -rem, -remL, r.DocNo, r.DocType, r.No, app, par: Neg(remP));
            AddDtl(r, DtlType.Application, r.Date, rem, remL, r.DocNo, r.DocType, e.No, app, par: remP);
            Touch(e); e.Reversed = true; e.RemPmtDiscPossible = 0;
            CloseIfZero(e, r, r.Date, rem); CloseIfZero(r, e, r.Date, rem);
        }
    }

    // ---------- reports ----------
    public record AgingItem(CvEntry Entry, decimal Remaining, decimal RemainingLcy, int DaysOverdue, int Bucket);
    public record AgingRow(Contact Contact, decimal[] Buckets, decimal Total, decimal TotalFcy, string Currency, List<AgingItem> Items);

    /// Aging (Aged Accounts Receivable / Payable) by due date, in LCY: bucket 0 = not due, then periods of `days` days overdue, last = older.
    public List<AgingRow> Aging(CvSide side, DateTime asOf, int days = 30, int periods = 3)
    {
        var rows = new List<AgingRow>();
        // The entries that still have a balance as of this day, and the balances. The database implementation fetches them in one go (settled entries are not read, and the detailed entries are not queried once per entry).
        var open = CvEntries is Ledgerline.Domain.Tables.ICvOpenAt bulk
            ? bulk.OpenAt(side, asOf)
            : CvEntries.OfSide(side).Where(e => e.Date <= asOf).Select(e => (Entry: e, Rem: RemainingAt(e, asOf)))
                .Where(x => x.Rem != 0).Select(x => (x.Entry, x.Rem, RemLcy: RemainingLcyAt(x.Entry, asOf))).ToList();
        var contacts = M.Contacts.ByIds(open.Select(x => x.Entry.ContactId).Distinct().ToList()).ToDictionary(c => (int)c.Id);
        foreach (var g in open.GroupBy(x => x.Entry.ContactId))
        {
            var items = new List<AgingItem>();
            foreach (var (e, rem, remLcy) in g)
            {
                var over = (asOf - e.DueDate).Days;
                var bucket = over <= 0 ? 0 : Math.Min(periods + 1, (over - 1) / days + 1);
                items.Add(new AgingItem(e, rem, remLcy, over, bucket));
            }
            if (items.Count == 0) continue;
            var b = new decimal[periods + 2];
            foreach (var i in items) b[i.Bucket] += i.RemainingLcy;
            var curs = items.Select(i => i.Entry.Currency).Distinct().ToList();
            rows.Add(new AgingRow(contacts.GetValueOrDefault(g.Key) ?? M.ContactById(g.Key)!, b, b.Sum(), curs.Count == 1 ? items.Sum(i => i.Remaining) : 0, curs.Count == 1 ? curs[0] : "*",
                items.OrderBy(i => i.Entry.DueDate).ToList()));
        }
        return rows.OrderBy(r => r.Contact.Name).ToList();
    }

    public record StatementLine(DateTime Date, string DocType, string DocNo, string Description, DateTime? Due, decimal Amount, decimal Balance);
    public record Statement(Contact Contact, string Currency, DateTime From, DateTime To, decimal Opening, List<StatementLine> Lines, decimal Closing,
        List<AgingItem> Overdue);

    /// Statement (Customer / Vendor Statement) in each currency the contact uses: opening balance, the period's movements (documents,
    /// discounts, tolerance), closing balance and what is overdue at the end.
    public List<Statement> Statements(CvSide side, int contactId, DateTime from, DateTime to)
    {
        var c = M.ContactById(contactId) ?? throw new ArgumentException(L.T("Customer/vendor not found"));
        var list = new List<Statement>();
        foreach (var g in CvEntries.OfParty(side, contactId).GroupBy(e => e.Currency).OrderBy(g => g.Key))
        {
            var dtl = g.SelectMany(DtlOf).ToList();
            var opening = dtl.Where(x => x.Date < from).Sum(x => x.Amount);
            var bal = opening;
            var lines = new List<StatementLine>();
            foreach (var x in dtl.Where(x => x.Date >= from && x.Date <= to && x.Amount != 0 && x.Type != DtlType.Application).OrderBy(x => x.Date).ThenBy(x => x.No))
            {
                bal += x.Amount;
                var e = g.First(y => y.No == x.EntryNo);
                var what = x.Type == DtlType.InitialEntry ? e.DocType.Text() : x.Type.Text() + (x.Unapplied ? L.T("(unapplied)") : "");
                lines.Add(new StatementLine(x.Date, what, x.Type == DtlType.InitialEntry ? e.DocNo : x.DocNo,
                    x.Type == DtlType.InitialEntry ? e.Description : $"{e.DocNo}", x.Type == DtlType.InitialEntry && e.DocType != CvDocType.Payment ? e.DueDate : null, x.Amount, bal));
            }
            var overdue = g.Select(e => (e, rem: RemainingAt(e, to))).Where(x => x.rem != 0 && x.e.DueDate < to && x.e.Date <= to)
                .Select(x => new AgingItem(x.e, x.rem, RemainingLcyAt(x.e, to), (to - x.e.DueDate).Days, 0)).ToList();
            if (lines.Count == 0 && opening == 0 && overdue.Count == 0) continue;
            list.Add(new Statement(c, g.Key, from, to, opening, lines, bal, overdue));
        }
        return list;
    }

    public record CvStats(decimal Balance, decimal BalanceDue, decimal InvoicedThisYear, decimal PaidThisYear, DateTime? LastPayment, decimal LastPaymentAmount,
        int OpenInvoices, int OverdueInvoices, decimal DiscountsThisYear);

    /// The FactBox figures of a customer / vendor card (LCY), as of a date.
    public CvStats Stats(CvSide side, int contactId, DateTime asOf)
    {
        var all = CvEntries.OfParty(side, contactId);
        var es = all.Where(e => !e.Reversed && e.ReversalOfNo == 0).ToList();
        var year = new DateTime(asOf.Year, 1, 1);
        // Fetch the detailed entries of all this party's entries in one go (no need to query once per entry).
        var dtl = DtlEntries.OfEntries(side, all.Select(e => e.No).ToList()).ToLookup(x => x.EntryNo);
        decimal RemLcy(CvEntry e) => dtl[e.No].Where(x => x.Date <= asOf).Sum(x => x.AmountLcy);
        decimal Rem(CvEntry e) => dtl[e.No].Where(x => x.Date <= asOf).Sum(x => x.Amount);
        var bal = all.Sum(e => RemLcy(e));
        var due = es.Where(e => e.DueDate < asOf).Sum(e => RemLcy(e));
        var inv = es.Where(e => e.DocType is CvDocType.Invoice && e.Date >= year && e.Date <= asOf).Sum(e => e.AmountLcy);
        var pays = es.Where(e => e.DocType == CvDocType.Payment && e.Date <= asOf).ToList();
        var last = pays.MaxBy(e => e.Date);
        var disc = es.SelectMany(e => dtl[e.No]).Where(x => x.Type == DtlType.PaymentDiscount && x.Date >= year && x.Date <= asOf).Sum(x => x.AmountLcy);
        return new CvStats(bal, due, inv, pays.Where(e => e.Date >= year).Sum(e => e.AmountLcy), last?.Date, last?.AmountLcy ?? 0,
            es.Count(e => e.DocType == CvDocType.Invoice && Rem(e) != 0),
            es.Count(e => e.DocType == CvDocType.Invoice && Rem(e) != 0 && e.DueDate < asOf), disc);
    }

    static readonly CvStats NoStats = new(0, 0, 0, 0, null, 0, 0, 0, 0);

    /// The Stats of a batch of parties (contactIds null = all parties of this side). The database implementation sums them in one SQL; the in-memory one works them out one by one. A party with no entries gets all zeros.
    public Dictionary<int, CvStats> StatsOf(CvSide side, DateTime asOf, IReadOnlyCollection<int> contactIds, bool all = false)
    {
        if (CvEntries is Ledgerline.Domain.Tables.ICvPartyStats bulk)
        {
            var rows = bulk.PartyStats(side, asOf, all ? null : contactIds.ToArray());
            return contactIds.Distinct().ToDictionary(id => id, id => rows.TryGetValue(id, out var r)
                ? new CvStats(r.Balance, r.BalanceDue, r.InvoicedThisYear, r.PaidThisYear, r.LastPayment, r.LastPaymentAmount, r.OpenInvoices, r.OverdueInvoices, r.DiscountsThisYear)
                : NoStats);
        }
        return contactIds.Distinct().ToDictionary(id => id, id => Stats(side, id, asOf));
    }
}
