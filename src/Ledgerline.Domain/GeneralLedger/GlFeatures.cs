using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

public enum AccType { Posting, Heading, BeginTotal, EndTotal, Total }

public static class AccTypeText
{
    public static string Text(this AccType t) => t switch
    {
        AccType.Posting => L.T("Posting"), AccType.Heading => L.T("Heading"), AccType.BeginTotal => L.T("Begin-total"),
        AccType.EndTotal => L.T("End-total"), _ => L.T("Total")
    };
}

/// Account type of a posting account. It says which statement the account is on (balance sheet / income statement) and, for the five
/// control types (bank and cash, receivables, payables, inventory, fixed assets), that a subledger owns it: those never take direct postings.
/// None: not set yet (a book saved before account types existed); GlBook.KindOf infers it from the code then.
public enum AccKind
{
    None,
    Bank, Receivable, Prepayment, Inventory, FixedAsset, OtherCurrentAsset, NonCurrentAsset,
    Payable, AdvanceReceipt, CurrentLiability, NonCurrentLiability, Equity,
    Income, OtherIncome, Cost, Expense, Depreciation
}

public static class AccKindText
{
    public static string Text(this AccKind k) => k switch
    {
        AccKind.Bank => L.T("Bank and cash"), AccKind.Receivable => L.T("Receivable"), AccKind.Prepayment => L.T("Prepaid"), AccKind.Inventory => L.T("Inventory"),
        AccKind.FixedAsset => L.T("Fixed assets"), AccKind.OtherCurrentAsset => L.T("Other current assets"), AccKind.NonCurrentAsset => L.T("Non-current assets"),
        AccKind.Payable => L.T("Payable"), AccKind.AdvanceReceipt => L.T("Advances received"), AccKind.CurrentLiability => L.T("Current liabilities"),
        AccKind.NonCurrentLiability => L.T("Non-current liabilities"), AccKind.Equity => L.T("Equity"),
        AccKind.Income => L.T("Revenue"), AccKind.OtherIncome => L.T("Other income"), AccKind.Cost => L.T("Cost"), AccKind.Expense => L.T("Expense"),
        AccKind.Depreciation => L.T("Depreciation"), _ => ""
    };

    /// Income statement types: their balances close to current year profit at year end.
    public static bool IsPnl(this AccKind k) => k is AccKind.Income or AccKind.OtherIncome or AccKind.Cost or AccKind.Expense or AccKind.Depreciation;

    /// Control types: a subledger (bank, customers, vendors, inventory, fixed assets) posts to them; a person's G/L line never does.
    public static bool IsControl(this AccKind k) => k is AccKind.Bank or AccKind.Receivable or AccKind.Payable or AccKind.Inventory or AccKind.FixedAsset;

    /// Every type a posting account can take, in the order the chart's picker lists them.
    public static readonly AccKind[] All = Enum.GetValues<AccKind>().Where(k => k != AccKind.None).ToArray();

    public static AccKind Parse(string s) =>
        All.FirstOrDefault(k => k.ToString().Equals(s, StringComparison.OrdinalIgnoreCase) || L.Same(k.Text(), s)) is var k && k != AccKind.None
            ? k : throw new ArgumentException(L.T("Unknown account type: {0}", s));

    /// The type a code suggests, on the Chinese chart (4-digit first level, 6-digit second): used for accounts that have none yet.
    /// pnl: the account's stored profit-and-loss flag, so an account a person marked as profit-and-loss stays on the income statement.
    public static AccKind FromCode(string code, bool pnl)
    {
        bool Is(params string[] codes) => codes.Contains(code);
        bool Under(params string[] prefixes) => prefixes.Any(code.StartsWith);
        if (pnl || code.StartsWith('6'))
            return Under("600", "605") ? AccKind.Income
                : Under("610", "611", "613", "630") ? AccKind.OtherIncome
                : Under("6401", "6402") ? AccKind.Cost
                : AccKind.Expense;
        if (Under("1001", "1002", "1012")) return AccKind.Bank;
        if (Is("1122")) return AccKind.Receivable;
        if (Is("1123")) return AccKind.Prepayment;
        if (Is("1403", "1405", "1406")) return AccKind.Inventory;
        if (Is("1601")) return AccKind.FixedAsset;
        if (Is("2202")) return AccKind.Payable;
        if (Is("2203")) return AccKind.AdvanceReceipt;
        return code.Length == 0 ? AccKind.OtherCurrentAsset : code[0] switch
        {
            '1' => Under("15", "16", "17", "18") ? AccKind.NonCurrentAsset : AccKind.OtherCurrentAsset,
            '2' => Under("25", "26", "27", "28", "29") ? AccKind.NonCurrentLiability : AccKind.CurrentLiability,
            '3' or '4' => AccKind.Equity,
            _ => AccKind.OtherCurrentAsset
        };
    }
}

/// Chart-of-accounts data the inventory prototype's Account doesn't carry.
public class AccInfo
{
    public AccType Type { get; set; }
    /// Account type (posting accounts). Set it with GlBook.SetKind, which keeps IncomeStatement in step.
    public AccKind Kind { get; set; }
    /// e.g. "1000..1999"; several ranges with "|".
    public string Totaling { get; set; } = "";
    public bool IncomeStatement { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Blocked (BC Blocked): nothing posts to it - no document, voucher, reversal or closing.
    public bool Blocked { get; set; }
    /// Direct Posting (BC Direct Posting). Off on a control account (receivables, payables, inventory, bank, fixed assets):
    /// documents and subledger lines still post to it, but a G/L line a person picks (voucher, allocation, bill line,
    /// direct bill, bank match, credit memo account line) is refused, so the subledger and its account never part.
    public bool DirectPosting { get; set; } = true;
    /// Exchange rate revaluation adjustment account of a control account (receivables / payables): the month-end FX valuation of its open items goes there
    /// (shown next to it on the balance sheet), since the control account takes subledger lines only. 0 = not set.
    public int FxValuationAccountId { get; set; }
}

public record Alloc(string Account, decimal Percent, string? Dept, string? Project);

/// A budget amount for one account and month; optionally for one department.
public record BudgetEntry(int AccountId, DateTime Month, decimal Amount, string? Dept = null);

/// G/L features: chart of accounts, dimensions, reversal, allocation, year-end close, budget.
public partial class GlBook
{
    public Dictionary<int, AccInfo> Info { get; } = new();
    public Tables.IDimTable ItemDims { get; private set; } = new Tables.MemDimTable();
    public Tables.IDimTable ContactDims { get; private set; } = new Tables.MemDimTable();
    public List<BudgetEntry> Budget { get; } = new();
    /// Lists show reversed pairs (struck through) when on; hide them when off.
    public bool ShowReversed { get; set; }
    /// What the demo set up on purpose (shown on the home page).
    public List<string> Notes { get; } = new();
    public int RetainedEarningsId => M.AccByCode("4104");

    public AccInfo InfoOf(int accId)
    {
        if (Info.TryGetValue(accId, out var i)) return i;
        var kind = AccKindText.FromCode(M.Acc(accId)?.Code ?? "", false);
        return Info[accId] = new AccInfo { Kind = kind, IncomeStatement = kind.IsPnl() };
    }

    /// A book kept in memory fills in the default of an account's Info the first time anything asks for it, and keeps it. A book
    /// built for one operation (direct mode) would lose what a read-only operation filled in, so it fills in all of them when loaded.
    public void MaterializeAccountInfo()
    {
        foreach (var a in M.Accounts.ToList()) InfoOf(a.Id);
    }

    /// Account type of a posting account: the one set on it, else what its code suggests (a book saved before types existed).
    /// Heading and total rows have none.
    public AccKind KindOf(int accId)
    {
        var i = InfoOf(accId);
        if (i.Type != AccType.Posting) return AccKind.None;
        return i.Kind != AccKind.None ? i.Kind : AccKindText.FromCode(M.Acc(accId)?.Code ?? "", i.IncomeStatement);
    }

    /// Direct posting as it applies: never on a control type, whatever the switch says.
    public bool DirectPostingOf(int accId) => !KindOf(accId).IsControl() && InfoOf(accId).DirectPosting;

    /// The setups that make an account a subledger's control account, in the accountant's words ("Customer posting group Domestic customers").
    /// Each needs the account to be of the given type.
    public List<(AccKind Kind, string Use)> ControlUses(int accId)
    {
        var l = new List<(AccKind, string)>();
        foreach (var g in M.CustomerGroups.Where(g => g.AccountId == accId)) l.Add((AccKind.Receivable, L.T("Customer posting group {0}", g.Code)));
        foreach (var g in M.VendorGroups.Where(g => g.AccountId == accId)) l.Add((AccKind.Payable, L.T("Vendor posting group {0}", g.Code)));
        foreach (var g in M.BankGroups.Where(g => g.AccountId == accId)) l.Add((AccKind.Bank, L.T("Bank account posting group {0}", g.Code)));
        foreach (var s in M.InventorySetups.Where(s => s.InventoryAccountId == accId))
            l.Add((AccKind.Inventory, L.T("Inventory posting setup {0} × {1}", (s.Location == "" ? L.T("(no warehouse)") : s.Location), s.InvGroup)));
        return l;
    }

    /// Sets an account's account type (and with it balance sheet / income statement). Refused while a posting group uses it as a control account
    /// of another type: the subledger's entries would land on an account of the wrong kind.
    public void SetKind(int accId, AccKind kind)
    {
        var i = InfoOf(accId);
        if (kind == AccKind.None) throw new ArgumentException(L.T("Select an account type"));
        if (i.Type != AccType.Posting) throw new ArgumentException(L.T("{0} is a {1} line and has no account type", M.AccLabel(accId), i.Type.Text()));
        if (ControlUses(accId).FirstOrDefault(u => u.Kind != kind) is { Use: not null } used)
            throw new ArgumentException(L.T("{0} is an account of {1}; the type can only be \"{2}\"", M.AccLabel(accId), used.Use, used.Kind.Text()));
        var old = KindOf(accId);
        if (old == kind && i.Kind == kind) return;
        i.Kind = kind;
        i.IncomeStatement = kind.IsPnl();
        M.Log(L.T("Account"), M.Code(accId), L.T("Account type"), old.Text(), kind.Text());
    }

    /// A posting group or inventory setup is about to use this account as its control account: it must be of that type.
    public void RequireKind(string accountCode, AccKind kind, string what)
    {
        var id = M.AccByCode(accountCode);
        var k = KindOf(id);
        if (k != kind) throw new ArgumentException(L.T("{0} requires an account of type \"{1}\": {2} is \"{3}\"", what, kind.Text(), M.AccLabel(id), k.Text()));
    }

    /// Postings a module makes itself (fixed assets, manufacturing, projects, service) go through the journal but are not
    /// a person's G/L line: inside this scope direct posting is not checked, as BC's system-created entries.
    public IDisposable SystemPosting()
    {
        _systemPosting++;
        return new Scope(() => _systemPosting--);
    }

    int _systemPosting;

    sealed class Scope(Action done) : IDisposable
    {
        bool _done;
        public void Dispose() { if (!_done) { _done = true; done(); } }
    }

    /// Every G/L entry passes here: the account exists, is a posting account (totals and headings take no entries) and is not blocked.
    void CheckPostable(int accId)
    {
        if (M.Acc(accId) == null) throw new ArgumentException(L.T("Account #{0} does not exist (an account in the related setup is not set)", accId));
        var i = InfoOf(accId);
        if (i.Type != AccType.Posting) throw new ArgumentException(L.T("Account {0} is a {1} account and cannot be posted", M.AccLabel(accId), i.Type.Text()));
        if (i.Blocked) throw new ArgumentException(L.T("Account {0} is blocked and cannot be posted", M.AccLabel(accId)));
    }

    /// A G/L line a person picked (tagged G/L account): the account must take direct postings.
    void CheckDirectPosting(int accId)
    {
        if (_systemPosting == 0 && !DirectPostingOf(accId))
            throw new ArgumentException(L.T("Account {0} does not allow direct posting: it is a control account and can only be posted by documents or sub-ledgers such as customers/vendors, bank, inventory, fixed assets", M.AccLabel(accId)));
    }

    /// Basic setup: extra accounts and the chart's headings and totals.
    void ResetFeatures()
    {
        Info.Clear(); ItemDims.ReplaceAll([]); ContactDims.ReplaceAll([]); Budget.Clear(); Notes.Clear();
        // Setup data: show reversed pairs by default; reversals post on the opposite side by default.
        ShowReversed = true;
        CorrectionDefault = false;
        void Total(string code, string name, AccType t, string totaling = "")
        {
            var a = new Account { Id = M.NextId(), Code = code, Name = name };
            M.Accounts.Add(a);
            Info[a.Id] = new AccInfo { Type = t, Totaling = totaling };
        }
        Total("1000", L.T("Assets"), AccType.BeginTotal);
        Total("1999", L.T("Sum of assets"), AccType.EndTotal, "1000..1999");
        Total("2000", L.T("Liabilities"), AccType.BeginTotal);
        Total("2999", L.T("Total liabilities"), AccType.EndTotal, "2000..2999");
        Total("4000", L.T("Owner's equity"), AccType.BeginTotal);
        Total("4999", L.T("Total owner's equity"), AccType.EndTotal, "4000..4999");
        Total("6000", L.T("Profit and loss"), AccType.BeginTotal);
        Total("6999", L.T("Total profit and loss"), AccType.EndTotal, "6000..6999");
        Total("9999", L.T("Total (should be 0)"), AccType.Total, "1000..6999");
        foreach (var a in M.Accounts) InfoOf(a.Id);
    }

    /// Codes compare as text, so "600101" falls in "6000..6999".
    public static bool InTotaling(string code, string totaling) => totaling.Split('|').Any(part =>
    {
        var r = part.Split("..");
        return r.Length == 2
            ? string.CompareOrdinal(code, r[0]) >= 0 && string.CompareOrdinal(code, r[1]) <= 0
            : code == part;
    });

    /// Chart in code order, with indentation from begin/end totals.
    public List<(Account Acc, AccInfo Info, int Indent)> Chart()
    {
        var list = new List<(Account, AccInfo, int)>();
        var level = 0;
        foreach (var a in M.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var i = InfoOf(a.Id);
            if (i.Type == AccType.EndTotal) level = Math.Max(0, level - 1);
            list.Add((a, i, level));
            if (i.Type == AccType.BeginTotal) level++;
        }
        return list;
    }

    /// FlowField-like sums: net change in [from, to] and balance at "to"; totals add up their range.
    public (decimal Net, decimal Balance) Amounts(Account a, DateTime from, DateTime to, bool withClosing,
        Dictionary<int, decimal> net, Dictionary<int, decimal> bal)
    {
        var i = InfoOf(a.Id);
        return i.Type switch
        {
            AccType.Posting => (net.GetValueOrDefault(a.Id), bal.GetValueOrDefault(a.Id)),
            AccType.EndTotal or AccType.Total => M.Accounts.Where(x => InfoOf(x.Id).Type == AccType.Posting && InTotaling(x.Code, i.Totaling))
                .Aggregate((0m, 0m), (s, x) => (s.Item1 + net.GetValueOrDefault(x.Id), s.Item2 + bal.GetValueOrDefault(x.Id))),
            _ => (0, 0)
        };
    }

    /// Debit and credit turnover in [from, to], per account (red-ink corrections reduce the side they sit on).
    public (Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit) Turnover(DateTime from, DateTime to, bool withClosing)
    {
        return Entries.TurnoverByAccount(from, to, withClosing);
    }

    public (Dictionary<int, decimal> Net, Dictionary<int, decimal> Bal) Sums(DateTime from, DateTime to, bool withClosing) =>
        (Entries.NetByAccount(from, to, withClosing), Entries.BalancesAsOf(to));

    /// Entries whose account matches a code, a "a..b" range or "a|b".
    public bool AccountMatches(GlEntry e, string filter)
    {
        var code = M.Acc(e.AccountId)?.Code ?? "";
        return filter.Contains("..") || filter.Contains('|') ? InTotaling(code, filter) : code == filter;
    }

    // ---------- dimensions ----------
    /// Line, then document, then contact, then item, then account default.
    (string?, string?) Dims(GlDoc d, GlLine? l, int item, int acc)
    {
        var c = ContactDims.Get(d.ContactId);
        var it = ItemDims.Get(item);
        var a = Info.TryGetValue(acc, out var ai) ? (ai.Dept, ai.Project) : (null, null);
        return (l?.Dept ?? d.Dept ?? c.Dept ?? it.Dept ?? a.Item1,
                l?.Project ?? d.Project ?? c.Project ?? it.Project ?? a.Item2);
    }

    // ---------- reversal ----------
    /// Reverse a whole transaction (from one of its entries). Only journal postings can be reversed;
    /// sales and purchase documents are corrected with credit memos.
    /// Default for reversals: red ink (correction) or the opposite side. Each reversal can override it.
    public bool CorrectionDefault { get; set; }

    public GlRegister ReverseTransaction(int entryNo, bool? correction = null, string? reason = null)
    {
        var e = Entries.Find(entryNo) ?? throw new ArgumentException(L.T("No entry #{0}", entryNo));
        return ReverseEntries(Entries.OfTransaction(e.TransactionNo).ToList(), L.T("Reverse transaction #{0}", e.TransactionNo), correction ?? CorrectionDefault, reason);
    }

    public GlRegister ReverseRegister(int regNo, bool? correction = null, string? reason = null)
    {
        var r = Registers.Find(regNo) ?? throw new ArgumentException(L.T("No posting record #{0}", regNo));
        // Lines a parallel currency added later gave the register are kept after it (same register no.).
        var es = Entries.RangeByNo(r.From, r.To).Concat(Entries.OfRegisterNo(regNo).Where(e => e.No > r.To)).ToList();
        return ReverseEntries(es, L.T("Reverse posting record #{0}", regNo), correction ?? CorrectionDefault, reason);
    }

    /// notes: a credit memo / debit note's own transaction may be reversed too (ReverseNote); taxPayment: the tax entries are a
    /// tax payment's (ReverseTaxPayment checks and mirrors them); after: more mirroring inside the same register (value entries).
    GlRegister ReverseEntries(List<GlEntry> es, string what, bool correction, string? reason, bool notes = false, bool taxPayment = false, Action? after = null) => Atomic(() =>
    {
        if (reason != null && M.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException(L.T("Reason code not found: {0}", reason));
        if (es.Count == 0) throw new ArgumentException(L.T("No entries to reverse"));
        if (es.Any(x => x.Reversed)) throw new ArgumentException(L.T("Some of the entries have already been reversed"));
        if (es.Any(x => x.ReversalOfNo != 0)) throw new ArgumentException(L.T("A reversing entry cannot be reversed again"));
        if (es.Any(x => x.Closing)) throw new ArgumentException(L.T("Closing entries cannot be reversed"));
        var kinds = es.Select(x => Doc(x.DocId)?.Kind).Distinct().ToList();
        if (kinds.Any(k => k != GlKind.Journal && !(notes && k is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo or GlKind.SalesDebitNote or GlKind.PurchaseDebitNote)))
            throw new ArgumentException(L.T("Only entries from ordinary vouchers or receipt/payment vouchers can be reversed; sales and purchase documents need a credit memo, and cost adjustments cannot be reversed"));
        foreach (var dt in es.Select(x => x.Date).Distinct())
            CheckPeriodOpen(dt);
        foreach (var acc in es.Select(x => (int)x.AccountId).Distinct()) CheckPostable(acc);
        var txns = es.Select(x => x.TransactionNo).ToHashSet();
        if (taxPayment) CheckTaxPaymentReversible(txns); else CheckVatReversible(txns);
        CheckCvReversible(txns);
        CheckWhtReversible(txns);
        var reg = Open(what, "REVERSAL");
        foreach (var x in es)
        {
            // Opposite side (credit 500 for a debit 500), or red ink: the same side, negative (debit −500).
            var (debit, credit) = correction ? (-x.Debit, -x.Credit) : (x.Credit, x.Debit);
            Entries.Add(new GlEntry
            {
                No = Entries.Count + 1, Date = x.Date, DocId = x.DocId, DocNo = x.DocNo, AccountId = x.AccountId,
                Debit = debit, Credit = credit, ContactId = x.ContactId, LocationId = x.LocationId,
                Memo = L.T("Reverse {0}", x.Memo), Source = L.T("Reverse entry #{0}", x.No), RegisterNo = reg.No, TransactionNo = _txn,
                Dept = x.Dept, Project = x.Project, ReversalOfNo = x.No, Reversed = true,
                SourceCode = "REVERSAL", ReasonCode = reason ?? x.ReasonCode, Correction = correction,
                Currency = x.Currency, AmountFcy = -x.AmountFcy, Parallel = Neg(x.Parallel), ParallelOnly = x.ParallelOnly
            });
            // Both sides of the pair are marked reversed.
            Touch(x);
            x.Reversed = true;
            x.ReversedByNo = Entries.Count;
        }
        if (taxPayment) ReverseTaxPaymentVat(txns); else ReverseVat(txns);
        ReverseCv(txns);
        ReverseBank(txns);
        ReverseWht(txns);
        after?.Invoke();
        Close();
        return reg;
    });

    /// Reversal of a posted credit memo / debit note (BC has none: it is corrected by the opposite document; here, as a journal
    /// transaction): its transaction reversed entry for entry on their own dates (G/L, tax, the customer / vendor entry), and the
    /// item charges a purchase debit note assigned taken back off the entries they went to (value entries of the same kind and
    /// accounts, opposite amount; Adjust Cost carries it on). A note that moved goods in or out is not reversed this way.
    public GlRegister ReverseNote(string no, string? reason = null)
    {
        var d = Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        var title = $"{d.Kind.Text()} {d.No}";
        if (d.Kind is not (GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo or GlKind.SalesDebitNote or GlKind.PurchaseDebitNote) || !d.Posted)
            throw new ArgumentException(L.T("{0} is not a posted credit or debit memo", no));
        if (Iles.AnyOfDoc(d.Id))
            throw new ArgumentException(L.T("{0} has items returned to or from stock: no document can reverse these items in and out at their original cost; enter a reversing document", title));
        if (Values.OfDocNo(d.No).Any(v => v.ChargeNo == null && !v.IsAdjustment))
            throw new ArgumentException(L.T("{0} touched inventory value: there is no ready-made reversal", title));
        var mine = Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).ToList();
        if (mine.Count == 0) throw new ArgumentException(L.T("{0} has no entries", title));
        var txns = mine.Select(e => e.TransactionNo).Distinct().ToList();
        if (txns.Count != 1 || Entries.AnyOtherDocInTransaction(txns[0], d.Id))
            throw new ArgumentException(L.T("{0} was posted in the same transaction as other documents: it cannot be reversed on its own", title));
        var charges = Values.OfDocNo(d.No).Where(v => v.ChargeNo != null && !v.IsAdjustment).ToList();
        return ReverseEntries(mine, L.T("Reverse {0}", d.No), CorrectionDefault, reason, notes: true, after: () =>
        {
            foreach (var ve in charges)
            {
                var rv = AddValue(d, Iles.Get(ve.IleNo),ve.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
                rv.EntryType = ve.EntryType;
                rv.ChargeNo = ve.ChargeNo;
            }
        });
    }

    /// Every entry a document posted (not its reversals) is reversed: a reversal by transaction (ReverseTransaction / ReverseNote) did it.
    public bool EntriesReversed(GlDoc d)
    {
        var es = Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).ToList();
        return es.Count > 0 && es.All(e => e.Reversed);
    }

    // ---------- hiding reversed pairs ----------
    /// Documents that cancel out: a correction that fully cancels its original (all lines, full quantity), and that original.
    public HashSet<int> CancelledDocs()
    {
        var set = new HashSet<int>();
        // A credit memo that was itself reversed (ReverseNote) corrects nothing any more.
        var fixesOf = Docs.PostedCorrections().Where(x => !EntriesReversed(x)).ToLookup(x => x.AppliesToDocId);
        // Look only at originals that have a correction document (fetched by number, without reading all posted vouchers).
        foreach (var o in fixesOf.Select(g => Docs.ById(g.Key.Value)).Where(x => x != null && x.Posted && x.AppliesToDocId == 0).Select(x => x!))
        {
            var fixes = fixesOf[DocId.From(o.Id)].ToList();
            if (fixes.Count == 0) continue;
            var full = o.Kind == GlKind.Journal || o.Lines.Select((l, i) =>
                fixes.SelectMany(f => f.Lines).Where(x => x.OrigLine == i).Sum(x => Math.Abs(x.Qty)) >= Math.Abs(l.Qty)).All(b => b);
            if (!full) continue;
            set.Add(o.Id);
            foreach (var f in fixes) set.Add(f.Id);
        }
        // Journals reversed entry by entry ("reverse transaction" / "reverse posting record"): every entry of the document reversed.
        foreach (var id in Entries.FullyReversedDocs()) set.Add(id);
        return set;
    }

    /// Hidden by default: entries marked reversed, and entries of documents that cancel out.
    public bool Hidden(GlEntry e, HashSet<int> cancelled) => e.Reversed || (e.DocId != 0 && cancelled.Contains(e.DocId));
    public bool Hidden(Ile e, HashSet<int> cancelled) => cancelled.Contains(e.DocId);
    public bool Hidden(ValueEntry v, HashSet<int> cancelled) => Iles.Find(v.IleNo) is { } ile && cancelled.Contains(ile.DocId);

    // ---------- allocation ----------
    /// Split an amount by percentages; the rounding remainder goes to the last share.
    public static List<(Alloc A, decimal Amount)> Allocate(decimal amount, List<Alloc> parts)
    {
        if (parts.Sum(p => p.Percent) != 100) throw new ArgumentException(L.T("Allocation percentages must total 100"));
        var list = parts.Select(p => (p, Money.Round(amount * p.Percent / 100))).ToList();
        var diff = amount - list.Sum(x => x.Item2);
        list[^1] = (list[^1].p, list[^1].Item2 + diff);
        return list;
    }

    // ---------- year-end close ----------
    /// Close the income statement: zero every P&L account into retained earnings on the closing date. A year can be closed
    /// again: the balance counts the earlier closings, so a rerun closes only what was posted to the year since (closed for the rest).
    public GlRegister CloseYear(int year, int retainedEarningsId) => Atomic(() =>
    {
        var date = new DateTime(year, 12, 31);
        CheckPeriodOpen(date);
        var runs = Registers.OfSource("CLOSEINC").Count(r =>Entries.RangeByNo(r.From, r.To).Any(e => e.Date.Year == year));
        // In LCY and in each parallel currency: an account with a balance in either is closed.
        var slots = M.ParallelCurrencies.Select(p => p.Slot).ToList();
        var bal = Entries.Between(new DateTime(year, 1, 1), new DateTime(year, 12, 31)).Where(e => InfoOf(e.AccountId).IncomeStatement)
            .GroupBy(e => e.AccountId)
            .Select(g => (Acc: g.Key, Bal: g.Sum(e => e.Debit - e.Credit), Par: slots.ToDictionary(s => s, s => g.Sum(e => e.Par(s)))))
            .Where(x => x.Bal != 0 || x.Par.Values.Any(v => v != 0)).ToList();
        if (bal.Count == 0) throw new ArgumentException(runs > 0 ? L.T("The profit and loss of year {0} has been fully closed; no balance remains", year) : L.T("Year {0} has no profit and loss balance", year));
        foreach (var (acc, _, _) in bal) CheckPostable(acc);
        CheckPostable(retainedEarningsId);
        var reg = Open(L.T("Close profit and loss C{0:yyyy-MM-dd}", date), "CLOSEINC");
        var doc = new GlDoc { Id = 0, No = runs == 0 ? L.T("Close {0}", year) : L.T("Close {0}-{1}", year, runs + 1) };
        void Add(int acc, decimal dmc, Dictionary<int, decimal> par, string memo) => Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocNo = doc.No, AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0,
            Memo = memo, Source = L.T("Close profit and loss"), RegisterNo = reg.No, TransactionNo = _txn, Closing = true, SourceCode = "CLOSEINC",
            AmountFcy = dmc, Parallel = Clean(par), ParallelOnly = dmc == 0
        });
        foreach (var (acc, b, par) in bal) Add(acc, -b, Neg(par) ?? new(), L.T("Close profit and loss"));
        Add(retainedEarningsId, bal.Sum(x => x.Bal), slots.ToDictionary(s => s, s => bal.Sum(x => x.Par[s])), L.T("Transfer current-year profit to retained earnings"));
        Close();
        return reg;
    });

    // ---------- budget ----------
    public void SetBudget(int accountId, DateTime month, decimal amount, string? dept = null)
    {
        M.RequireModuleFeature(ModuleFeature.Budget);
        var m = new DateTime(month.Year, month.Month, 1);
        Budget.RemoveAll(b => b.AccountId == accountId && b.Month == m && b.Dept == dept);
        Budget.Add(new BudgetEntry(accountId, m, amount, dept));
    }
}
