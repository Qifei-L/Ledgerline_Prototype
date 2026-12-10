using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Append-only general ledger (BC style). Posted documents and entries are never changed;
/// corrections and cost adjustments are new documents and new entries.
public partial class GlBook
{
    /// Business Central master data and posting setup. Read at posting time; changes affect new postings only.
    public BcMaster M { get; private set; } = null!;
    public Tables.IDocsTable Docs { get; private set; } = new Tables.MemDocsTable();
    public Ledgerline.Domain.Tables.IEntryTable Entries { get; private set; } = new Ledgerline.Domain.Tables.MemEntryTable();
    public Ledgerline.Domain.Tables.IRegisterTable Registers { get; private set; } = new Ledgerline.Domain.Tables.MemRegisterTable();

    /// Direct mode: when loaded (rows are in the database), the big tables in M are replaced by the database implementation (M is replaced as a whole with the snapshot, so it must be replaced on every load). Not called for restore / copy (rows are in the snapshot).
    public Action<BcMaster>? BindMaster { get; set; }

    /// Direct mode: the ledger of this operation replaces these tables with the database implementation (tables not given stay in-memory). Must be called before FromSnapshot.
    public void UseTables(Ledgerline.Domain.Tables.GlTableSet set)
    {
        if (set.Entries != null) Entries = set.Entries;
        if (set.CvEntries != null) CvEntries = set.CvEntries;
        if (set.DtlEntries != null) DtlEntries = set.DtlEntries;
        if (set.Registers != null) Registers = set.Registers;
        if (set.ExchAdjRegisters != null) ExchAdjRegisters = set.ExchAdjRegisters;
        if (set.WhtEntries != null) WhtEntries = set.WhtEntries;
        if (set.VatEntries != null) VatEntries = set.VatEntries;
        if (set.BankEntries != null) BankEntries = set.BankEntries;
        if (set.Iles != null) Iles = set.Iles;
        if (set.Values != null) Values = set.Values;
        if (set.Docs != null) Docs = set.Docs;
        if (set.ItemDims != null) ItemDims = set.ItemDims;
        if (set.ContactDims != null) ContactDims = set.ContactDims;
        if (set.VatPeriods != null) VatPeriods = set.VatPeriods;
        if (set.VatReturns != null) VatReturns = set.VatReturns;
        if (set.BankRecs != null) BankRecs = set.BankRecs;
        if (set.Reminders != null) Reminders = set.Reminders;
        if (set.FinChargeMemos != null) FinChargeMemos = set.FinChargeMemos;
    }

    /// Switch back to the in-memory implementation (empty tables): the data of the company left when switching company stays in the database, and is used to rebuild from the starting data when the new company has no data.
    public void UnbindTables()
    {
        if (Entries is Ledgerline.Domain.Tables.IDbBacked) Entries = new Ledgerline.Domain.Tables.MemEntryTable();
        if (CvEntries is Ledgerline.Domain.Tables.IDbBacked) CvEntries = new Ledgerline.Domain.Tables.MemCvTable();
        if (DtlEntries is Ledgerline.Domain.Tables.IDbBacked) DtlEntries = new Ledgerline.Domain.Tables.MemDtlTable();
        if (Registers is Ledgerline.Domain.Tables.IDbBacked) Registers = new Ledgerline.Domain.Tables.MemRegisterTable();
        if (ExchAdjRegisters is Ledgerline.Domain.Tables.IDbBacked) ExchAdjRegisters = new Ledgerline.Domain.Tables.MemExchAdjTable();
        if (WhtEntries is Ledgerline.Domain.Tables.IDbBacked) WhtEntries = new Ledgerline.Domain.Tables.MemWhtTable();
        if (VatEntries is Ledgerline.Domain.Tables.IDbBacked) VatEntries = new Ledgerline.Domain.Tables.MemVatTable();
        if (BankEntries is Ledgerline.Domain.Tables.IDbBacked) BankEntries = new Ledgerline.Domain.Tables.MemBankEntryTable();
        if (Iles is Ledgerline.Domain.Tables.IDbBacked) Iles = new Ledgerline.Domain.Tables.MemIleTable();
        if (Values is Ledgerline.Domain.Tables.IDbBacked) Values = new Ledgerline.Domain.Tables.MemValueTable();
        if (Docs is Ledgerline.Domain.Tables.IDbBacked) Docs = new Ledgerline.Domain.Tables.MemDocsTable();
        if (ItemDims is Ledgerline.Domain.Tables.IDbBacked) ItemDims = new Ledgerline.Domain.Tables.MemDimTable();
        if (ContactDims is Ledgerline.Domain.Tables.IDbBacked) ContactDims = new Ledgerline.Domain.Tables.MemDimTable();
        if (VatPeriods is Ledgerline.Domain.Tables.IDbBacked) VatPeriods = new Ledgerline.Domain.Tables.MemVatPeriodTable();
        if (VatReturns is Ledgerline.Domain.Tables.IDbBacked) VatReturns = new Ledgerline.Domain.Tables.MemVatReturnTable();
        if (BankRecs is Ledgerline.Domain.Tables.IDbBacked) BankRecs = new Ledgerline.Domain.Tables.MemBankRecTable();
        if (Reminders is Ledgerline.Domain.Tables.IDbBacked) Reminders = new Ledgerline.Domain.Tables.MemReminderTable();
        if (FinChargeMemos is Ledgerline.Domain.Tables.IDbBacked) FinChargeMemos = new Ledgerline.Domain.Tables.MemReminderTable();
    }

    /// When loading a snapshot: tables with a database implementation are not filled with rows (their rows are in the database and queried on demand).
    static void Load<T>(Ledgerline.Domain.Tables.IAppendTable<T> table, IEnumerable<T> rows, bool rowsInStore) where T : class
    {
        if (!(rowsInStore && table is Ledgerline.Domain.Tables.IDbBacked)) table.ReplaceAll(rows);
    }

    static void Load<T>(Ledgerline.Domain.Tables.IRowTable<T> table, IEnumerable<T> rows, bool rowsInStore) where T : class
    {
        if (!(rowsInStore && table is Ledgerline.Domain.Tables.IDbBacked)) table.ReplaceAll(rows);
    }

    static List<T> Rows<T>(Ledgerline.Domain.Tables.IRowTable<T> table, bool skipDbBacked) where T : class =>
        skipDbBacked && table is Ledgerline.Domain.Tables.IDbBacked ? new() : table.ScanAll().ToList();

    /// When exporting a snapshot: tables with a database implementation are empty when skipDbBacked is set (the direct store writes them itself).
    static List<T> Rows<T>(Ledgerline.Domain.Tables.IAppendTable<T> table, bool skipDbBacked) where T : class =>
        skipDbBacked && table is Ledgerline.Domain.Tables.IDbBacked ? new() : table.ScanAll().ToList();
    public Ledgerline.Domain.Tables.IIleTable Iles { get; private set; } = new Ledgerline.Domain.Tables.MemIleTable();
    public Ledgerline.Domain.Tables.IValueTable Values { get; private set; } = new Ledgerline.Domain.Tables.MemValueTable();
    /// Cost application links between inbound and outbound ILEs (recomputed deterministically by Replay).
    readonly List<ItemApplication> _apps = new();
    bool _appsStale;
    /// A direct load no longer replays the whole book: replay once when needed (applications recorded by Replay are produced only by replay).
    /// The application number (ItemApplication.No) is a display number in the read view and is not stored in the database: always numbered from 1 in the order of a "whole-book replay" (items in replay order, the same item in the order produced).
    /// A partial replay (replaying only the affected items after posting) appends the applications of those items at the end, so when reading (only if a partial replay happened) it is tidied up once,
    /// so that the live ledger, the replay after restart and the new ledger read by every direct operation get the same numbers, which no longer vary with the process history.
    public List<ItemApplication> Applications
    {
        get
        {
            if (_appsStale) { _appsStale = false; _appsReorder = false; Replay(); }
            else if (_appsReorder) { _appsReorder = false; RenumberApplications(); }
            return _apps;
        }
    }
    bool _appsReorder;

    void RenumberApplications()
    {
        var rank = OrderItemsForReplay(null).Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var sorted = _apps.Select((a, i) => (a, i))
            .OrderBy(x => Iles.Find(x.a.InboundIleNo) is { } inb ? rank.GetValueOrDefault(inb.ItemId, int.MaxValue) : int.MaxValue)
            .ThenBy(x => x.i).Select(x => x.a).ToList();
        _apps.Clear();
        _apps.AddRange(sorted);
        for (var i = 0; i < _apps.Count; i++) _apps[i].No = i + 1;
    }
    public DateTime AllowFrom { get; set; }
    public DateTime AllowTo { get; set; }
    /// Closed accounting months (format "yyyy-MM"). Posting into any closed month is rejected with PeriodClosedDomainException.
    public HashSet<string> ClosedMonths { get; } = new(StringComparer.Ordinal);
    readonly ICompanyCatalog _companies;
    /// The open company's code (which catalog entry Reset starts from). Saving and loading are the application's job, not the book's.
    string _companyCode;
    int _id = 1;
    readonly Dictionary<GlKind, int> _seq = new();
    /// Each item's ledger entries in (date, entry no.) order, kept sorted on insert.
    readonly Dictionary<int, List<Ile>> _byItem = new();
    /// Direct load: _byItem is fetched from the database per item when needed (the rows were written by this program and sorted by number), without scanning the whole table.
    bool _lazyIles;
    List<Ile>? ItemList(int id)
    {
        if (_byItem.TryGetValue(id, out var l)) return l;
        if (!_lazyIles) return null;
        return _byItem[id] = Iles.OfItem(id).OrderBy(e => e.Date).ToList();
    }

    /// A new book holds the open company's starter data. A stored book is loaded over it with FromSnapshot by the application.
    /// seedStarterData = false: only the basic setup (no starter data) — for a book that is loaded over right away (direct mode builds
    /// a new book for every operation and loads it from the database).
    public GlBook(ICompanyCatalog? companies = null, string companyCode = "DEMO", bool seedStarterData = true)
    {
        _companies = companies ?? new BasicCompanyCatalog();
        _companyCode = companyCode;
        Reset(!seedStarterData);
    }

    public IReadOnlyList<CompanyDef> Companies => _companies.All;
    /// The open company's code in the catalog (the key the application stores this book's snapshot under).
    public string CompanyCode => _companyCode;

    public GlDoc? Doc(string no) => Docs.ByNo(no);
    public GlDoc? Doc(int id) => Docs.ById(id);
    public GlDoc? Doc(DocId id) => Doc(id.Value);
    public Ile? Ile(IleNo no) => Iles.Find(no.Value);
    public decimal RoundLcy(decimal v) => Money.Round(v, M.Company.AmountDecimals);
    public bool IsMonthClosed(DateTime d) => ClosedMonths.Contains(d.ToString("yyyy-MM"));
    static readonly AsyncLocal<(DateTime? From, DateTime? To, string? User)?> _userPostingWindow = new();
    static readonly AsyncLocal<Action<GlBook, GlDoc>?> _prePostValidator = new();
    static readonly AsyncLocal<(string User, bool RegisterTime)?> _postingUser = new();

    /// Binds a per-user allowed posting date window for the current async/call scope (BC User Setup).
    public static IDisposable UserPostingScope(DateTime? allowFrom, DateTime? allowTo, string? userName = null)
    {
        var prev = _userPostingWindow.Value;
        _userPostingWindow.Value = (allowFrom, allowTo, userName);
        return new ScopeAction(() => _userPostingWindow.Value = prev);
    }

    /// Binds a BC configuration pre-posting validator (dimension combinations, setup checks, variants) for the current scope.
    public static IDisposable PrePostValidatorScope(Action<GlBook, GlDoc> validator)
    {
        var prev = _prePostValidator.Value;
        _prePostValidator.Value = validator;
        return new ScopeAction(() => _prePostValidator.Value = prev);
    }

    /// Binds the user posting in the current scope, and whether their User Setup turns registration time on (G/L setup can turn it on for all).
    public static IDisposable PostingUserScope(string user, bool registerTime)
    {
        var prev = _postingUser.Value;
        _postingUser.Value = (user, registerTime);
        return new ScopeAction(() => _postingUser.Value = prev);
    }

    /// Registration time: a posted document counts in the user's time register for the day (first / last posting time, how many).
    void RegisterPostingTime()
    {
        if (_postingUser.Value is not { } u || !(u.RegisterTime || M.GlSetup.RegisterTime)) return;
        var now = BookNow;
        var e = M.TimeRegister.OfUserDate(u.User, now.Date);
        if (e == null) M.TimeRegister.Add(e = new TimeRegisterEntry { User = u.User, Date = now.Date, FirstAt = now });
        e.LastAt = now;
        e.Postings++;
    }

    /// When posting, stamp the actual instant (UTC) and the poster (the Actor handed over by the entry); only copy values, do not look up users.
    void StampPosted(GlDoc d)
    {
        d.PostedAtUtc = DateTime.UtcNow;
        d.PostedByUserId = M.Actor?.UserId;
        d.PostedBy = M.Actor?.Name ?? "";
    }

    sealed class ScopeAction(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    /// Current business date/time in this book's configured clock (bound via IBookClock in BookCommandExecutor).
    public DateTime BookNow => M.Clock ?? DateTime.UtcNow;
    public DateTime Today() => BookNow.Date;

    public bool InRange(DateTime d)
    {
        if (d < AllowFrom || d > AllowTo || IsMonthClosed(d)) return false;
        if (_userPostingWindow.Value is { } w)
        {
            if (w.From is { } uf && d < uf) return false;
            if (w.To is { } ut && d > ut) return false;
        }
        return true;
    }

    public DateTime FirstOpenDate()
    {
        if (AllowFrom > AllowTo)
            throw new Ledgerline.Domain.Platform.PeriodClosedDomainException(L.T("The allowed posting period range is empty"), AllowFrom.ToString("yyyy-MM"));
        var d = AllowFrom.Date;
        while (d <= AllowTo.Date)
        {
            if (!IsMonthClosed(d)) return d;
            d = new DateTime(d.Year, d.Month, 1).AddMonths(1);
        }
        throw new Ledgerline.Domain.Platform.PeriodClosedDomainException(
            L.T("All months in the allowed posting period {0:yyyy-MM-dd} ~ {1:yyyy-MM-dd} are closed", AllowFrom, AllowTo),
            AllowFrom.ToString("yyyy-MM"));
    }

    public void CheckPeriodOpen(DateTime d)
    {
        var ym = d.ToString("yyyy-MM");
        if (ClosedMonths.Contains(ym))
            throw new Ledgerline.Domain.Platform.PeriodClosedDomainException(L.T("Accounting period {0} is closed; cannot post on {1:yyyy-MM-dd}", ym, d), ym);
        if (d < AllowFrom || d > AllowTo)
            throw new Ledgerline.Domain.Platform.PeriodClosedDomainException(L.T("{0:yyyy-MM-dd} is outside the allowed posting period {1:yyyy-MM-dd} ~ {2:yyyy-MM-dd}", d, AllowFrom, AllowTo), ym);
        if (_userPostingWindow.Value is { } w)
        {
            if (w.From is { } uf && d < uf)
                throw new Ledgerline.Domain.Platform.PeriodClosedDomainException(L.T("User {0} is allowed to post from {1:yyyy-MM-dd}; cannot post on {2:yyyy-MM-dd}", w.User ?? L.T("Current user"), uf, d), ym);
            if (w.To is { } ut && d > ut)
                throw new Ledgerline.Domain.Platform.PeriodClosedDomainException(L.T("User {0} is allowed to post until {1:yyyy-MM-dd}; cannot post on {2:yyyy-MM-dd}", w.User ?? L.T("Current user"), ut, d), ym);
        }
    }

    public string CloseMonth(int year, int month)
    {
        if (year < 1900 || year > 2999 || month < 1 || month > 12)
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Invalid accounting month: {0}-{1:00}", year, month));
        var ym = $"{year:0000}-{month:00}";
        ClosedMonths.Add(ym);
        M.Log(L.T("Period control"), ym, L.T("Status"), L.T("Period open"), L.T("Period closed"));
        return ym;
    }

    public string ReopenMonth(int year, int month)
    {
        if (year < 1900 || year > 2999 || month < 1 || month > 12)
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Invalid accounting month: {0}-{1:00}", year, month));
        var ym = $"{year:0000}-{month:00}";
        if (!ClosedMonths.Remove(ym))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Accounting period {0} is not closed", ym));
        M.Log(L.T("Period control"), ym, L.T("Status"), L.T("Period closed"), L.T("Period open"));
        return ym;
    }

    string NextNo(GlKind k)
    {
        var n = _seq[k] = _seq.GetValueOrDefault(k) + 1;
        return $"{k.Prefix()}-{n:000}";
    }

    /// After loading: next document id, number series per kind, and the per-item entry index.
    /// The number counters that move forward even when an operation fails and is rolled back (a book kept in memory loses the numbers
    /// a failed posting used; it does not give them back): document id, document number per kind, transaction number.
    public sealed record NumberCounters(int DocId, IReadOnlyDictionary<GlKind, int> DocSeq, int LastTxn);

    public NumberCounters Counters() => new(_id, new Dictionary<GlKind, int>(_seq), _lastTxn);

    /// Never lower a counter: the values the store kept from earlier operations (failed ones included) count too.
    public void RaiseCounters(NumberCounters c)
    {
        if (c.DocId > _id) _id = c.DocId;
        if (c.LastTxn > _lastTxn) _lastTxn = c.LastTxn;
        foreach (var (k, v) in c.DocSeq) if (v > _seq.GetValueOrDefault(k)) _seq[k] = v;
    }

    /// rowsInStore (direct store load): the rows were written to the database by this program, so the remaining amount of customer / vendor entries and the account number of bank entries need not be recomputed / filled in again (importing old data goes through rowsInStore = false)
    void RestoreCounters(bool rowsInStore = false)
    {
        _id = Docs.MaxId() + 1;
        _lastTxn = Entries.MaxTransactionNo();
        _seq.Clear();
        _version++;
        if (!rowsInStore) M.EnsureIds();   // Direct load: the rows were written by this program, the Ids are all there, and NextIdValue is stored with the setup rows, so there is no need to scan again
        // Backfill BankAccountId on older ledger/rec records if loaded from legacy data.
        if (!rowsInStore) foreach (var e in BankEntries.ScanAll()) if (e.BankAccountId == 0 && e.Bank != "") e.BankAccountId = M.BankAccounts.FirstOrDefault(b => b.Code == e.Bank)?.Id ?? 0;
        if (!rowsInStore) foreach (var r in BankRecs.ScanAll()) if (r.BankAccountId == 0 && r.Bank != "") r.BankAccountId = M.BankAccounts.FirstOrDefault(b => b.Code == r.Bank)?.Id ?? 0;
        // Older books: give items without a number one, in creation order.
        if (!rowsInStore) for (var i = 0; i < M.Items.Count; i++) if (M.Items.At(i).No == "") M.Items.At(i).No = (10001 + i).ToString();
        foreach (var (kind, n) in Docs.MaxSeqByKind()) _seq[kind] = n;
        _byItem.Clear();
        _apps.Clear();
        _appsStale = false; _appsReorder = false;
        _lazyIles = rowsInStore;
        if (!rowsInStore)
        {
            foreach (var e in Iles.ScanAll()) Index(e);
            RecalcRemaining();
            if (Iles.Count > 0) Replay();
        }
        else _appsStale = Iles.Count > 0;
    }

    void Index(Ile e)
    {
        if (_lazyIles && !_byItem.ContainsKey(e.ItemId)) return;   // This item's list has not been fetched yet; when it is fetched the database already has this row
        if (!_byItem.TryGetValue(e.ItemId, out var list)) _byItem[e.ItemId] = list = new();
        var i = list.Count;
        while (i > 0 && (list[i - 1].Date > e.Date)) i--;
        list.Insert(i, e);
    }

    public GlDoc NewDoc(GlKind k, DateTime date) =>
        new() { Id = _id++, Kind = k, No = NextNo(k), Date = date, LocationId = LocationId.From(M.DefaultLocationForNew) };

    // ---------- posting ----------
    GlRegister? _reg;

    /// One G/L line. fcy: the line's exact amount in the document's currency (a foreign-currency document); without it the line
    /// is in LCY, or in the bank's currency on a bank line. Its parallel amounts are translated (or the exact ones given just before).
    void Gl(GlDoc d, DateTime date, Cell acc, decimal dmc, string memo, int loc = 0, int item = 0, GlLine? line = null, decimal? fcy = null)
    {
        var exact = _parExact;
        _parExact = null;
        if (dmc == 0)
        {
            // Nothing in LCY, yet an amount in the document's currency (a tax of a few KHR): it stays in the parallel currencies.
            if (fcy is { } f && f != 0 && d.Currency != "" && ParallelFor(d, date, d.Currency, f, 0, exact) is { } only)
                AddParOnly(d, date, acc, only, memo, d.Currency, f);
            return;
        }
        CheckPostable(acc.Id);
        var (dept, proj) = Dims(d, line, item, acc.Id);
        var (debit, credit) = Sides(dmc, d.Correction);
        var (cur, amountF) = TxAmount(d, acc.Id, dmc, fcy);
        Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocId = DocId.From(d.Id), DocNo = d.No, AccountId = AccountId.From(acc.Id),
            Debit = debit, Credit = credit, ContactId = d.ContactId, LocationId = LocationId.From(loc),
            Memo = memo, Source = acc.Source, RegisterNo = _reg!.No, TransactionNo = _txn, Dept = dept, Project = proj,
            SourceCode = _reg!.SourceCode, ReasonCode = line?.ReasonCode ?? d.ReasonCode, Correction = d.Correction,
            Currency = cur, AmountFcy = amountF, Parallel = ParallelFor(d, date, cur, amountF, dmc, exact)
        });
        BankFromGl(Entries.Last()!, d, dmc);
    }

    /// Debit/credit for an amount (+ debit, − credit). A correction (red ink) keeps the amount on the side
    /// the original entry was on, negative: debit −500 instead of credit 500.
    public static (decimal Debit, decimal Credit) Sides(decimal dmc, bool correction) => correction
        ? (dmc < 0 ? dmc : 0, dmc > 0 ? -dmc : 0)
        : (dmc > 0 ? dmc : 0, dmc < 0 ? -dmc : 0);

    int _txn, _lastTxn;
    void NewTransaction() => _txn = ++_lastTxn;

    GlRegister Open(string what, string sourceCode)
    {
        NewTransaction();
        _parBudget.Clear();
        _parExact = null;
        _cvGlUsed.Clear();
        return _reg = new GlRegister
        {
            No = Registers.NextNo, What = what, From = Entries.Count + 1, SourceCode = sourceCode,
            PostedAtUtc = DateTime.UtcNow, PostedByUserId = M.Actor?.UserId, PostedBy = M.Actor?.Name ?? ""
        };
    }

    static string SourceCodeOf(GlDoc d) => d.Kind switch
    {
        GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote or GlKind.SalesShipment or GlKind.SalesReturnReceipt => "SALES",
        GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseDebitNote or GlKind.PurchaseReceipt or GlKind.PurchaseReturnShipment => "PURCHASES",
        GlKind.Adjustment => "INVTADJ",
        GlKind.Transfer => "TRANSFER",
        GlKind.Revaluation => "REVAL",
        GlKind.ProductionConsumption or GlKind.ProductionOutput => "MFG",
        _ => L.StartsWithText(d.Origin, "Payment received", "Receipt document", "Receipt document") ? "RECEIPT"
           : L.StartsWithText(d.Origin, "Payment") ? "PAYMENT"
           : L.StartsWithText(d.Origin, "Expense bill") ? "PURCHASES"
           : "VOUCHER"
    };
    void Close()
    {
        BalanceParallel();
        _reg!.To = Entries.Count;
        VerifyRegisterBalanced(_reg);
        Registers.Add(_reg);
    }

    /// Hard accounting invariant: every single posting register (documents, adjust-cost, revaluation, VAT settle, close-year,
    /// reversals, applications, exchange adjustments) MUST balance DR == CR before finalizing; unbalanced postings throw and roll back.
    void VerifyRegisterBalanced(GlRegister reg)
    {
        if (reg.To < reg.From) return;
        decimal debit = 0m, credit = 0m;
        foreach (var e in Entries.RangeByNo(reg.From, reg.To))
        {
            debit += e.Debit;
            credit += e.Credit;
        }
        if (debit != credit)
            throw new Ledgerline.Domain.Platform.UnbalancedEntryDomainException(
                L.T("Posting batch #{0} ({1}) is unbalanced: debit {2:N2} ≠ credit {3:N2} (difference {4:N2}); rolled back as a whole", reg.No, reg.What, debit, credit, debit - credit),
                debit, credit);
    }


    /// Post a draft. Returns an error string for validation failures, or null on success.
    /// Rolls back completely on ANY exception (including DomainException, NotFound, Forbidden, PeriodClosed, Unbalanced).
    public string? Post(GlDoc d)
    {
        if (d.Posted) return L.T("{0} is posted and can no longer be changed", d.No);
        if (IsMonthClosed(d.Date)) return L.T("Accounting period {0:yyyy-MM} is closed; cannot post on {1:yyyy-MM-dd}", d.Date, d.Date);
        if (d.Date < AllowFrom || d.Date > AllowTo) return L.T("{0:yyyy-MM-dd} is outside the allowed posting period {1:yyyy-MM-dd} ~ {2:yyyy-MM-dd}", d.Date, AllowFrom, AllowTo);
        if (_userPostingWindow.Value is { } uw)
        {
            if (uw.From is { } uf && d.Date < uf) return L.T("User {0} is allowed to post from {1:yyyy-MM-dd}; cannot post on {2:yyyy-MM-dd}", uw.User ?? L.T("Current user"), uf, d.Date);
            if (uw.To is { } ut && d.Date > ut) return L.T("User {0} is allowed to post until {1:yyyy-MM-dd}; cannot post on {2:yyyy-MM-dd}", uw.User ?? L.T("Current user"), ut, d.Date);
        }
        if (d.Lines.Count == 0) return L.T("No lines");
        if (d.Kind == GlKind.Journal && d.Lines.Sum(l => l.Debit - l.Credit) != 0) return L.T("Voucher debits and credits do not balance");
        var orig = d.AppliesToDocId == 0 ? null : Doc(d.AppliesToDocId);
        if (d.AppliesToDocId != 0 && (orig == null || !orig.Posted)) return L.T("The original document does not exist or is not posted");

        var mark = MarkNow();
        _depth++;
        using var _ = Money.Scope(M.Company.AmountDecimals);
        using var __ = Money.VatScope(M.GlSetup.VatRoundingType);
        try
        {
            CheckSetupBeforePost(d);
            _prePostValidator.Value?.Invoke(this, d);
            var err = PostCore(d, orig);
            if (err == null) NoteEnteredRate(d);
            return err;
        }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.ValidationDomainException or Ledgerline.Domain.Platform.PeriodClosedDomainException or Ledgerline.Domain.Platform.UnbalancedEntryDomainException)
        {
            // Nothing half-posted stays behind: cut every list back to where it was and undo what changed in place.
            Rollback(mark, false);
            Docs.Remove(d);
            d.Posted = false;
            return e.Message;
        }
        catch
        {
            // Any other exception (NotFoundDomainException, ForbiddenDomainException, unexpected error) MUST also roll back completely before propagating.
            // When the rollback itself fails (the database transaction was aborted by the failing statement) it must not cover the original exception.
            try { Rollback(mark, false); Docs.Remove(d); } catch { }
            d.Posted = false;
            throw;
        }
        finally { _hook = null; _bankCtx = null; _parExact = null; _calcF = null; _depth--; if (_depth == 0) _undo.Clear(); }
    }

    /// The exchange rate typed by hand on a document is written back to the rate table: after a successful posting, if this currency has no manual value on the posting day it is recorded as that day's manual value, and later documents of the same day default to it.
    /// If that day already has a manual value it is left alone (the document still posts with what it entered). In trial posting (DryRun, preview) neither foreign nor parallel currencies are written back: a rollback cannot undo the rate table.
    void NoteEnteredRate(GlDoc d)
    {
        if (_dryRuns > 0) return;
        NoteEnteredParallelRates(d);
        if (d.Currency == "" || d.EnteredRate is not { } rate) return;
        if (M.ExchRates.OfDate(d.Currency, d.Date.Date) is { Hand: not null }) return;
        FinanceOps.PutRates(M, d.Currency, [new ExchRateReq(d.Date.Date, rate)]);
        M.Log(L.T("Currency exchange rate"), $"{d.Currency} {d.Date:yyyy-MM-dd}", L.T("Manual value source"), null, L.T("Document {0} entered by hand", d.No), L.T("Created"));
    }

    /// The parallel currency rate typed by hand on a document is written back to the rate table in the same way: stored on its translation date (posting date or document date). On the document it is "1 local currency = x parallel currency",
    /// and the rate table stores it as given as two amounts "x parallel currency = 1 local currency" (not rounded). If that day already has a manual value it is left alone.
    void NoteEnteredParallelRates(GlDoc d)
    {
        foreach (var p in M.ParallelCurrencies)
        {
            if (ParRateOf(d, p) is not { } x) continue;
            var date = TranslationDate(p, d, d.Date).Date;
            if (M.ExchRates.OfDate(p.Currency, date) is { Hand: not null }) continue;
            FinanceOps.PutRates(M, p.Currency, [ExchRateReq.Pair(date, x, 1m)]);
            M.Log(L.T("Currency exchange rate"), $"{p.Currency} {date:yyyy-MM-dd}", L.T("Manual value source"), null, L.T("Document {0} parallel currency rate entered by hand: 1 {1} = {2:0.######} {3}", d.No, M.Company.Currency, x, p.Currency), L.T("Created"));
        }
    }

    /// Blocked items can't be bought or sold (BC's Blocked / Sales Blocked / Purchasing Blocked).
    static void CheckBlocked(Item item, GlKind kind)
    {
        if (item.Blocked) throw new ArgumentException(L.T("Item {0} is blocked", item.Name));
        if (item.SalesBlocked && kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote or GlKind.SalesShipment or GlKind.SalesReturnReceipt)
            throw new ArgumentException(L.T("Item {0} is blocked for sales", item.Name));
        if (item.PurchaseBlocked && kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseDebitNote or GlKind.PurchaseReceipt or GlKind.PurchaseReturnShipment)
            throw new ArgumentException(L.T("Item {0} is blocked for purchases", item.Name));
    }

    /// Blocked on documents that move goods: shipments, receipts, returns, and a sales invoice shipping its own stock lines.
    /// Customer Ship / Invoice stop shipping (returns still come in); All stops every document; vendor All stops receipts and returns.
    /// Undoing a posted shipment / receipt is always allowed. Ledger entries (invoices, payments, ...) are checked in NewCv.
    void CheckPartyBlocked(GlDoc d, GlDoc? orig, Contact? c)
    {
        if (c == null) return;
        CvSide? side = d.Kind switch
        {
            GlKind.SalesShipment or GlKind.SalesReturnReceipt or GlKind.SalesInvoice => CvSide.Customer,
            GlKind.PurchaseReceipt or GlKind.PurchaseReturnShipment => CvSide.Vendor,
            _ => null
        };
        if (side is not { } s || d.Kind != GlKind.SalesInvoice && orig != null) return;
        if (c.PrivacyBlocked) throw new ArgumentException(L.T("{0} {1} is frozen for privacy and cannot be posted", s.Text(), c.Name));
        var b = (s == CvSide.Customer ? c.Cust : c.Vend).Blocked;
        var ships = d.Kind == GlKind.SalesShipment
            || d.Kind == GlKind.SalesInvoice && d.Lines.Any(l => l.ItemId != 0 && l.ChargeNo == null && l.ShipmentIleNo == 0
                && M.ItemById(l.ItemId)?.Type == ItemType.Inventory);
        var stop = b == PartyBlocked.All || s == CvSide.Customer && ships && b is PartyBlocked.Ship or PartyBlocked.Invoice;
        if (stop) throw new ArgumentException(L.T("{0} {1} is frozen ({2}) and cannot be posted{3}", s.Text(), c.Name, b.Text(), d.Kind.Text()));
    }

    string? PostCore(GlDoc d, GlDoc? orig)
    {
        if (d.VatDate != null && d.VatDate != d.Date && !M.Vat.UseVatDate) throw new ArgumentException(L.T("General ledger setup does not have \"Use VAT date\" turned on; the VAT date must equal the posting date"));
        if (d.Lines.Any(l => l.TaxIds.Count > 0)) CheckVatPeriod(d.VatDate ?? d.Date);
        if (!Docs.Contains(d)) Docs.Add(d);
        var reg = Open(L.T("Post {0}", d.No), SourceCodeOf(d));
        d.RegisterNo = reg.No;
        _ileFcy.Clear();
        var contact = M.PostingContact(d);
        CheckPartyBlocked(d, orig, contact);
        var newIles = new List<Ile>();
        decimal gross = 0, grossF = 0;
        if (d.Kind != GlKind.Journal && d.Currency != "") d.Rate = DocRate(d.Currency, d.Date, d.EnteredRate);
        var fcy = d.Kind != GlKind.Journal && d.Currency != "";
        // Charge (Item) lines and lines invoicing/crediting receipts/shipments/returns: their value entries are appended after the new item ledger entries.
        var charges = new List<(GlLine Line, ItemCharge Charge, decimal Total)>();
        var uncharged = new List<(GlLine Line, GlLine Orig)>();
        var uninvoiced = new List<(GlLine Line, GlLine Orig, decimal Cost)>();
        var invoiced = new List<(GlLine Line, decimal Actual)>();
        var invoicedShipments = new List<GlLine>();
        var creditedReturnReceipts = new List<GlLine>();
        var creditedReturnShipments = new List<(GlLine Line, decimal ReturnNet)>();

        foreach (var l in d.Lines)
        {
            _calcF = null;
            if (d.Kind == GlKind.Journal)
            {
                if (l.AccType == LineAccountType.GL) CheckDirectPosting(l.AccountId);
                if (l.VatPostingType is { } pt && l.TaxIds.Count > 0)
                {
                    var lineTaxes = l.TaxIds.Select(id => M.Tax(id) ?? throw new ArgumentException(L.T("Tax #{0} not found", id))).ToList();
                    var dmc = l.Debit - l.Credit;
                    var use = pt == VatEntryType.Sale ? TaxUse.Sale : TaxUse.Purchase;
                    var vres = TaxEngine.ComputeAll(lineTaxes, use, TaxDoc.Invoice, Math.Abs(dmc), 1, amountIncludesTax: true, fullTaxBase: l.VatBaseOnLine);
                    var g = Math.Sign(dmc);
                    var glDrafts = new List<(Cell Acc, decimal Amount, string Memo)>();
                    var vatDrafts = new List<VatDraft>();
                    foreach (var vc in vres.Calcs) Distribute(vc.Tax, vc, g, l.AccountId, l.Memo, glDrafts, vatDrafts);
                    // A foreign-currency line (a bill): the same split in the document's currency gives each line its own amount in it.
                    LineTaxResult? vresF = null;
                    List<(Cell Acc, decimal Amount, string Memo)>? glDraftsF = null;
                    List<VatDraft>? vatDraftsF = null;
                    if (l.AmountFcy is { } lineF && d.Currency != "")
                    {
                        using (Money.Scope(DecimalsOf(d.Currency)))
                            vresF = TaxEngine.ComputeAll(lineTaxes, use, TaxDoc.Invoice, Math.Abs(lineF), 1, amountIncludesTax: true, fullTaxBase: l.VatBaseOnLine);
                        glDraftsF = new();
                        vatDraftsF = new();
                        foreach (var vc in vresF.Calcs) Distribute(vc.Tax, vc, g, l.AccountId, l.Memo, glDraftsF, vatDraftsF);
                        if (glDraftsF.Count != glDrafts.Count || glDraftsF.Where((x, i) => x.Acc.Id != glDrafts[i].Acc.Id).Any()) glDraftsF = null;
                        if (glDraftsF == null || vatDraftsF.Count != vatDrafts.Count
                            || vatDraftsF.Where((x, i) => x.Tax.Id != vatDrafts[i].Tax.Id || x.AccountId != vatDrafts[i].AccountId).Any()) vatDraftsF = null;
                    }
                    if (!vres.FullTax)
                    {
                        Gl(d, d.Date, new Cell(l.AccountId, d.Origin == "" ? L.T("Manual voucher") : d.Origin), g * (vres.NetAmount + vres.IntoLine), l.Memo, 0, 0, l,
                            vresF == null ? null : g * (vresF.NetAmount + vresF.IntoLine));
                        var ge = Entries.Last()!;
                        ge.GenPostingType = pt; ge.TaxCode = string.Join(", ", vres.Calcs.Select(c => c.Tax.Code)); ge.VatAmount = g * vres.Calcs.Sum(c => c.TaxAmount);
                    }
                    for (var i = 0; i < glDrafts.Count; i++) Gl(d, d.Date, glDrafts[i].Acc, glDrafts[i].Amount, glDrafts[i].Memo, 0, 0, l, glDraftsF?[i].Amount);
                    for (var i = 0; i < vatDrafts.Count; i++) AddVatEntry(d, L.T("Voucher"), vatDrafts[i], null, vatDraftsF?[i]);
                    continue;
                }
                if (l.BankAccountId != 0) _bankCtx = (l.BankAccountId, l.BankAmount, L.StartsWithText(d.Origin, "Payment received", "Payment", "Receipt document", "Receipt document") ? L.T("Payment") : "");
                else if (l.BankCode != null) _bankCtx = (Bank(l.BankCode).Id, l.BankAmount, L.StartsWithText(d.Origin, "Payment received", "Payment", "Receipt document", "Receipt document") ? L.T("Payment") : "");
                Gl(d, d.Date, new Cell(l.AccountId, d.Origin == "" ? L.T("Manual voucher") : d.Origin), l.Debit - l.Credit, l.Memo, 0, 0, l, l.AmountFcy);
                _bankCtx = null;
                continue;
            }
            // Standalone G/L Account line on Credit Memo or Debit Note (pure price/rebate/surcharge/fee adjustment, zero inventory movement),
            // and on a Purchase Invoice (posted as on a purchase debit note: the account debited, payables credited; a negative amount credits the account).
            if (l.ItemId == 0 && l.AccountId != 0 && l.ChargeNo == null && l.ReceiptIleNo == 0 && l.ShipmentIleNo == 0
                && l.ReturnReceiptIleNo == 0 && l.ReturnShipmentIleNo == 0)
            {
                if (d.Kind is not (GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo or GlKind.SalesDebitNote or GlKind.PurchaseDebitNote or GlKind.PurchaseInvoice))
                    throw new ArgumentException(L.T("{0} does not support G/L account lines", d.Kind.Text()));
                if (InfoOf(l.AccountId).Type != AccType.Posting)
                    throw new ArgumentException(L.T("Account {0} is not a posting account", M.AccLabel(l.AccountId)));
                CheckDirectPosting(l.AccountId);
                var accTaxes = l.TaxIds.Select(id => M.Tax(id) ?? throw new ArgumentException(L.T("Tax #{0} not found", id))).ToList();
                var qtyEff = l.Qty == 0 ? 1m : Math.Abs(l.Qty);
                var accAmountF = LineAmount(qtyEff, l.Price, l.LineDiscountPct, DecimalsOf(d.Currency));
                var accAmount = fcy ? ToLcy(accAmountF, d.Rate) : accAmountF;
                var accCalc = LineTaxes(d, accTaxes, accAmount, qtyEff, l.VatBase);
                var accNet = accCalc.NetAmount;
                l.NetAmount = accNet;
                LineTaxResult accCalcF;
                using (Money.Scope(DecimalsOf(d.Currency)))
                    accCalcF = fcy ? LineTaxes(d, accTaxes, accAmountF, qtyEff, l.VatBase) : accCalc;
                var accGrossSign = d.Kind is GlKind.SalesDebitNote or GlKind.PurchaseCreditMemo ? 1 : -1;
                grossF += accGrossSign * (accCalcF.NetAmount + accCalcF.Charged);
                // The line's own amounts in the document's currency (its G/L lines and its taxes).
                _calcF = fcy ? accCalcF : null;
                decimal? netF = fcy ? accCalcF.NetAmount : null, netNdF = fcy ? accCalcF.NetAmount + accCalcF.IntoLine : null;

                var label = string.IsNullOrWhiteSpace(l.Memo) ? M.AccLabel(l.AccountId) : l.Memo;
                var cell = new Cell(l.AccountId, L.T("{0} account line", d.Kind.Text()));
                switch (d.Kind)
                {
                    case GlKind.SalesCreditMemo:
                    {
                        if (!accCalc.FullTax) Gl(d, d.Date, cell, accNet, L.T("{0} (sales credit)", label), 0, 0, l, netF);
                        var (vat, _) = PostAccountLineTaxes(d, l, label, accCalc, l.AccountId);
                        gross -= accNet + vat;
                        break;
                    }
                    case GlKind.PurchaseCreditMemo:
                    {
                        var (vat, nd) = PostAccountLineTaxes(d, l, label, accCalc, accCalc.FullTax ? 0 : l.AccountId);
                        if (!accCalc.FullTax) Gl(d, d.Date, cell, -(accNet + nd), L.T("{0} (purchase credit)", label), 0, 0, l, -netNdF);
                        gross += accNet + vat;
                        break;
                    }
                    case GlKind.SalesDebitNote:
                    {
                        if (!accCalc.FullTax) Gl(d, d.Date, cell, -accNet, L.T("{0} (sales debit)", label), 0, 0, l, -netF);
                        var (vat, _) = PostAccountLineTaxes(d, l, label, accCalc, l.AccountId);
                        gross += accNet + vat;
                        break;
                    }
                    case GlKind.PurchaseDebitNote:
                    case GlKind.PurchaseInvoice:
                    {
                        var (vat, nd) = PostAccountLineTaxes(d, l, label, accCalc, accCalc.FullTax ? 0 : l.AccountId);
                        if (!accCalc.FullTax) Gl(d, d.Date, cell, accNet + nd, L.T("{0} ({1})", label, (d.Kind == GlKind.PurchaseInvoice ? L.T("Purchases") : L.T("Purchase debit"))), 0, 0, l, netNdF);
                        gross -= accNet + vat;
                        break;
                    }
                }
                _calcF = null;
                continue;
            }
            var charge = l.ChargeNo == null ? null : M.Charge(l.ChargeNo);
            var item = charge != null ? ChargeItem(charge) : M.ItemById(l.ItemId)!;
            if (charge == null) CheckBlocked(item, d.Kind);
            var taxes = l.TaxIds.Select(id => M.Tax(id) ?? throw new ArgumentException(L.T("Tax #{0} not found", id))).ToList();
            // A foreign-currency document: the line amount (and its tax) in the currency, then in LCY at the document's rate.
            var amountF = LineAmount(Math.Abs(l.Qty), l.Price, l.LineDiscountPct, DecimalsOf(d.Currency));
            var amount = fcy ? ToLcy(amountF, d.Rate) : amountF;
            // The tax engine decides the net amount (price-included peels tax off; full-tax has net 0; supports multi-tax + compound tax).
            var calc = LineTaxes(d, taxes, amount, l.Qty, l.VatBase);
            var net = calc.NetAmount;
            l.NetAmount = net;
            LineTaxResult calcF;
            using (Money.Scope(DecimalsOf(d.Currency)))
                calcF = fcy ? LineTaxes(d, taxes, amountF, l.Qty, l.VatBase) : calc;
            _calcF = fcy ? calcF : null;
            var grossSign = d.Kind is GlKind.SalesInvoice or GlKind.SalesDebitNote or GlKind.PurchaseCreditMemo ? 1 : -1;
            if (d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote
                       or GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseDebitNote)
                grossF += grossSign * (calcF.NetAmount + calcF.Charged);
            var ol = orig != null && l.OrigLine >= 0 ? orig.Lines[l.OrigLine] : null;
            if (charge != null)
            {
                if (d.Kind == GlKind.SalesDebitNote)
                {
                    var s = M.Sales(item, contact);
                    l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
                    if (!calc.FullTax) Gl(d, d.Date, s, -net, L.T("{0} (sales additional fee)", item.Name), 0, 0, l, NetF(-1));
                    var (vat, _) = PostLineTaxes(d, l, item, calc, s.Id);
                    gross += net + vat;
                    continue;
                }
                if (d.Kind == GlKind.PurchaseCreditMemo && ol?.ChargeNo != null && orig != null)
                {
                    // Reversal of an invoice's charge line: its amount back off the purchase account, its assignments reversed below.
                    PostChargeCreditLine(d, l, ol, orig, item, calc, net, ref gross);
                    uncharged.Add((l, ol));
                    continue;
                }
                if (d.Kind is not (GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote))
                    throw new ArgumentException(L.T("This prototype only posts item charge lines on purchase invoices, purchase debit memos or sales debit memos"));
                charges.Add((l, charge, PostChargeLine(d, l, item, contact!, calc, net, ref gross)));
                continue;
            }
            if ((l.ReceiptIleNo != 0 || l.ShipmentIleNo != 0) && d.Kind is GlKind.PurchaseCreditMemo or GlKind.SalesCreditMemo)
            {
                // Undo invoicing: a credit memo line on the same receipt / shipment entry as the invoice line it reverses.
                if (ol == null || orig == null || ol.ReceiptIleNo != l.ReceiptIleNo || ol.ShipmentIleNo != l.ShipmentIleNo
                    || (d.Kind == GlKind.PurchaseCreditMemo ? l.ReceiptIleNo == 0 : l.ShipmentIleNo == 0))
                    throw new ArgumentException(L.T("A credit memo can only reverse invoicing on lines where the original invoice was invoiced from the same receipt / shipment line"));
                uninvoiced.Add((l, ol, PostUninvoiceLine(d, l, ol, orig, item, calc, net, ref gross)));
                continue;
            }
            if (l.ReceiptIleNo != 0)
            {
                if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException(L.T("Only purchase invoices can be invoiced from receipt lines"));
                invoiced.Add((l, PostReceiptInvoiceLine(d, l, item, calc, net, ref gross)));
                continue;
            }
            if (l.ShipmentIleNo != 0)
            {
                if (d.Kind != GlKind.SalesInvoice) throw new ArgumentException(L.T("Only sales invoices can be invoiced from shipment lines"));
                invoicedShipments.Add(PostShipmentInvoiceLine(d, l, item, contact!, calc, net, ref gross));
                continue;
            }
            if (l.ReturnReceiptIleNo != 0)
            {
                if (d.Kind != GlKind.SalesCreditMemo) throw new ArgumentException(L.T("Only sales credit memos can be created from sales return receipt lines"));
                creditedReturnReceipts.Add(PostReturnReceiptCreditLine(d, l, item, contact!, ol, orig, calc, net, ref gross));
                continue;
            }
            if (l.ReturnShipmentIleNo != 0)
            {
                if (d.Kind != GlKind.PurchaseCreditMemo) throw new ArgumentException(L.T("Only purchase credit memos can be created from purchase return shipment lines"));
                creditedReturnShipments.Add((l, PostReturnShipmentCreditLine(d, l, item, calc, net, ref gross)));
                continue;
            }
            if (d.Kind is GlKind.PurchaseReceipt or GlKind.SalesShipment or GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment && item.Type != ItemType.Inventory)
                throw new ArgumentException(L.T("{0} is not an inventory item: receipts, shipments and return receipts/shipments only handle inventory items", item.Name));
            if (item.Type != ItemType.Inventory || d.Kind is GlKind.SalesDebitNote or GlKind.PurchaseDebitNote)
            {
                // Services / non-inventory, and item lines of debit memos (only for price difference / additional fees, no physical stock movement happens)
                PostNonStock(d, l, item, contact, ol, orig, calc, net, ref gross);
                continue;
            }
            if (d.LocationId == 0)
                throw new Ledgerline.Domain.Platform.ValidationDomainException(M.InvSetup.LocationMandatory
                    ? L.T("Inventory setup requires a warehouse: document {0} contains inventory item {1}; specify a warehouse", d.No, item.Name)
                    : L.T("Document {0} contains inventory item {1}; a warehouse must be specified or a default warehouse set in inventory setup", d.No, item.Name));
            var inv = M.Inventory(item, d.LocationId);
            var ile = new Ile
            {
                No = Iles.NextNo + newIles.Count, Date = d.Date, DocId = DocId.From(d.Id), DocNo = d.No, ItemId = ItemId.From(item.Id),
                LocationId = d.LocationId, InvAccountId = AccountId.From(inv.Id), SourceCode = reg.SourceCode,
                LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry, VariantCode = l.VariantCode
            };
            switch (d.Kind)
            {
                case GlKind.PurchaseInvoice:
                {
                    // Non-deductible VAT is part of the cost: it goes into the inventory value with the net amount.
                    var (vat, nd) = PostLineTaxes(d, l, item, calc, inv.Id);
                    ile.Qty = l.Qty; ile.FixedAmount = net + nd;
                    if (fcy) _ileFcy[ile.No] = calcF.NetAmount + calcF.IntoLine;
                    ile.OffsetAccountId = AccountId.From(M.Cogs(item, contact).Id);
                    gross -= net + vat;
                    break;
                }
                case GlKind.SalesInvoice:
                {
                    var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
                    l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source; l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
                    ile.Qty = -l.Qty; ile.OffsetAccountId = AccountId.From(c.Id);
                    Gl(d, d.Date, s, -net, L.T("{0} revenue", item.Name), 0, item.Id, l, NetF(-1));
                    var (vat, _) = PostLineTaxes(d, l, item, calc, s.Id);
                    gross += net + vat;
                    break;
                }
                case GlKind.SalesCreditMemo:
                {
                    if (ol != null && ol.SalesAccountId != 0)
                    {
                        // Revenue, tax and COGS go back exactly where the original line posted them.
                        l.SalesAccountId = ol.SalesAccountId; l.CogsAccountId = ol.CogsAccountId;
                        l.SalesSource = L.T("{0} (originally {1})", ol.SalesSource, orig!.No); l.CogsSource = L.T("{0} (originally {1})", ol.CogsSource, orig.No);
                        ile.ApplyFromIle = l.ApplyFromIleNo != 0 ? l.ApplyFromIleNo : (ol.ShipmentIleNo != 0 ? ol.ShipmentIleNo : ol.IleNo);
                    }
                    else
                    {
                        var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
                        l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source; l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
                        if (l.ApplyFromIleNo != 0) ile.ApplyFromIle = l.ApplyFromIleNo;
                    }
                    ile.Qty = l.Qty;
                    ile.OffsetAccountId = l.CogsAccountId;
                    Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, L.T("{0} reverse revenue", item.Name), 0, item.Id, l, NetF(1));
                    var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                    gross -= net + vat;
                    break;
                }
                case GlKind.PurchaseCreditMemo:
                {
                    // A line invoiced from a receipt has no entry of its own: the goods go back out of the receipt's entry.
                    var srcNo = l.ApplyFromIleNo != 0 ? l.ApplyFromIleNo : (ol != null ? (ol.ReceiptIleNo != 0 ? ol.ReceiptIleNo : ol.IleNo) : 0);
                    ile.Qty = -l.Qty;
                    if (srcNo != 0)
                    {
                        var src = Iles.Get(srcNo);
                        ile.ApplyFromIle = src.No;
                        ile.InvAccountId = src.InvAccountId;
                    }
                    ile.OffsetAccountId = AccountId.From(M.Cogs(item, contact).Id);
                    var (vat, _) = PostLineTaxes(d, l, item, calc, ile.InvAccountId);
                    gross += net + vat;
                    break;
                }
                case GlKind.Transfer:
                    // Two entries: out of one location, into the other at the same cost.
                    ile.Qty = -l.Qty;
                    var into = new Ile
                    {
                        No = ile.No + 1, Date = d.Date, DocId = DocId.From(d.Id), DocNo = d.No, ItemId = ItemId.From(item.Id), LocationId = d.ToLocationId,
                        Qty = l.Qty, ApplyFromIle = ile.No, InvAccountId = AccountId.From(M.Inventory(item, d.ToLocationId).Id), SourceCode = reg.SourceCode,
                        LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry
                    };
                    l.IleNo = ile.No;
                    newIles.Add(ile);
                    newIles.Add(into);
                    continue;
                case GlKind.PurchaseReceipt when ol != null:
                {
                    // Undo Receipt (full or partial quantity): reverses exact proportional expected cost & interim GL.
                    var src = Iles.Get(ol.IleNo);
                    var srcValues = Values.OfIle(src.No).ToList();
                    // A charge assigned and since reversed (reversal of its invoice) nets to 0 and no longer stops the undo.
                    if (srcValues.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo).Any(g => g.Sum(v => v.Amount) != 0))
                        throw new ArgumentException(L.T("Item charges have already been allocated to {1} of {0}; the receipt cannot be undone", orig!.No, item.Name));
                    var openQty = src.Qty - srcValues.Sum(v => v.InvoicedQty);
                    var undoQty = l.Qty > 0 ? l.Qty : openQty;
                    if (openQty <= 0) throw new ArgumentException(L.T("{1} of {0} has been fully invoiced or undone; there is no quantity to undo", orig!.No, item.Name));
                    if (undoQty > openQty) throw new ArgumentException(L.T("The uninvoiced quantity of {1} of {0} is only {2:0.####}; cannot undo {3:0.####}", orig!.No, item.Name, openQty, undoQty));
                    var onHand = Iles.Qty(src.ItemId, src.LocationId, src.LotNo, src.SerialNo);
                    if (onHand < undoQty) throw new ArgumentException(L.T("Only {1:0.####} of {0} is in stock; not enough to undo {3:0.####} received on {2}", item.Name, onHand, orig!.No, undoQty));
                    var undoneExp = UndoneReceiptExpected(src.No);
                    var expOpen = srcValues.Sum(v => v.ExpectedAmount) + undoneExp.Expected;
                    var revExp = undoQty == openQty ? expOpen : RoundLcy(expOpen * undoQty / openQty);
                    ile.Qty = -undoQty; ile.ApplyFromIle = src.No; ile.FromReceipt = true;
                    ile.InvAccountId = src.InvAccountId; ile.OffsetAccountId = src.OffsetAccountId;
                    ile.InterimAccountId = src.InterimAccountId; ile.AccrualAccountId = src.AccrualAccountId;
                    ile.FixedAmount = -revExp;
                    break;
                }
                case GlKind.PurchaseReceipt:
                    // Expected cost: the receipt's amount, or standard cost for Standard items, until the invoice comes.
                    // The indirect cost is not part of it: the accrual is what the vendor will bill; BC posts the indirect cost value
                    // entry only with the invoiced quantity, and Adjust Cost carries it to what was sold in between.
                    ile.Qty = l.Qty;
                    ile.FixedAmount = item.Costing == CostingMethod.Standard ? RoundLcy(l.Qty * item.StandardCost) : net;
                    ile.FromReceipt = true;
                    ile.OffsetAccountId = AccountId.From(M.Cogs(item, contact).Id);
                    if (M.InvSetup.ExpectedCostPostingToGl)
                    {
                        ile.InterimAccountId = AccountId.From(M.InventoryInterim(item, d.LocationId).Id);
                        ile.AccrualAccountId = AccountId.From(M.InvtAccrualInterim(item, contact).Id);
                    }
                    break;
                case GlKind.SalesShipment when ol != null:
                {
                    // Undo Sales Shipment (full or partial quantity before invoicing): restores stock & reverses expected COGS.
                    var src = Iles.Get(ol.IleNo);
                    var srcValues = Values.OfIle(src.No).ToList();
                    var shippedAbs = Math.Abs(src.Qty);
                    var invoicedAbs = Math.Abs(srcValues.Sum(v => v.InvoicedQty));
                    var openQty = shippedAbs - invoicedAbs;
                    var undoQty = l.Qty > 0 ? l.Qty : openQty;
                    if (openQty <= 0) throw new ArgumentException(L.T("{1} of {0} has been fully invoiced or undone; there is no shipped quantity to undo", orig!.No, item.Name));
                    if (undoQty > openQty) throw new ArgumentException(L.T("The uninvoiced shipped quantity of {1} of {0} is only {2:0.####}; cannot undo {3:0.####}", orig!.No, item.Name, openQty, undoQty));
                    var undoneExp = UndoneShipmentExpected(src.No);
                    var expOpen = srcValues.Sum(v => v.ExpectedAmount) + undoneExp.Expected; // negative on outbound shipment
                    var revExp = undoQty == openQty ? expOpen : RoundLcy(expOpen * undoQty / openQty);
                    ile.Qty = undoQty; ile.ApplyFromIle = src.No; ile.FromShipment = true;
                    ile.InvAccountId = src.InvAccountId; ile.OffsetAccountId = src.OffsetAccountId;
                    ile.InterimAccountId = src.InterimAccountId; ile.AccrualAccountId = src.AccrualAccountId;
                    ile.FixedAmount = -revExp; // positive restoring stock value
                    break;
                }
                case GlKind.SalesShipment:
                {
                    var c = M.Cogs(item, contact);
                    l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
                    ile.Qty = -l.Qty; ile.FromShipment = true; ile.OffsetAccountId = AccountId.From(c.Id);
                    if (M.InvSetup.ExpectedCostPostingToGl)
                    {
                        ile.InterimAccountId = AccountId.From(M.InventoryInterim(item, d.LocationId).Id);
                        ile.AccrualAccountId = AccountId.From(M.CogsInterim(item, contact).Id);
                    }
                    break;
                }
                case GlKind.SalesReturnReceipt when ol != null:
                {
                    // Undo Sales Return Receipt (full or partial before crediting)
                    var src = Iles.Get(ol.IleNo);
                    var srcValues = Values.OfIle(src.No).ToList();
                    var openQty = src.Qty - srcValues.Sum(v => v.InvoicedQty);
                    var undoQty = l.Qty > 0 ? l.Qty : openQty;
                    if (openQty <= 0) throw new ArgumentException(L.T("{1} of {0} has been fully credited or undone; there is no quantity to undo", orig!.No, item.Name));
                    if (undoQty > openQty) throw new ArgumentException(L.T("The uncredited quantity of {1} of {0} is only {2:0.####}; cannot undo {3:0.####}", orig!.No, item.Name, openQty, undoQty));
                    var onHand = Iles.Qty(src.ItemId, src.LocationId, src.LotNo, src.SerialNo);
                    if (onHand < undoQty) throw new ArgumentException(L.T("Only {1:0.####} of {0} is in stock; not enough to undo {3:0.####} of the return receipt {2}", item.Name, onHand, orig!.No, undoQty));
                    var undoneExp = UndoneReturnReceiptExpected(src.No);
                    var expOpen = srcValues.Sum(v => v.ExpectedAmount) + undoneExp.Expected;
                    var revExp = undoQty == openQty ? expOpen : RoundLcy(expOpen * undoQty / openQty);
                    ile.Qty = -undoQty; ile.ApplyFromIle = src.No; ile.FromReturnReceipt = true;
                    ile.InvAccountId = src.InvAccountId; ile.OffsetAccountId = src.OffsetAccountId;
                    ile.InterimAccountId = src.InterimAccountId; ile.AccrualAccountId = src.AccrualAccountId;
                    ile.FixedAmount = -revExp;
                    break;
                }
                case GlKind.SalesReturnReceipt:
                {
                    var c = M.Cogs(item, contact);
                    l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
                    ile.Qty = l.Qty; ile.FromReturnReceipt = true; ile.OffsetAccountId = AccountId.From(c.Id);
                    if (l.ApplyFromIleNo != 0) ile.ApplyFromIle = l.ApplyFromIleNo;
                    if (M.InvSetup.ExpectedCostPostingToGl)
                    {
                        ile.InterimAccountId = AccountId.From(M.InventoryInterim(item, d.LocationId).Id);
                        ile.AccrualAccountId = AccountId.From(M.CogsInterim(item, contact).Id);
                    }
                    break;
                }
                case GlKind.PurchaseReturnShipment when ol != null:
                {
                    // Undo Purchase Return Shipment (full or partial before crediting)
                    var src = Iles.Get(ol.IleNo);
                    var srcValues = Values.OfIle(src.No).ToList();
                    var shippedAbs = Math.Abs(src.Qty);
                    var creditedAbs = Math.Abs(srcValues.Sum(v => v.InvoicedQty));
                    var openQty = shippedAbs - creditedAbs;
                    var undoQty = l.Qty > 0 ? l.Qty : openQty;
                    if (openQty <= 0) throw new ArgumentException(L.T("{1} of {0} has been fully credited or undone; there is no return shipment quantity to undo", orig!.No, item.Name));
                    if (undoQty > openQty) throw new ArgumentException(L.T("The uncredited return shipment quantity of {1} of {0} is only {2:0.####}; cannot undo {3:0.####}", orig!.No, item.Name, openQty, undoQty));
                    var undoneExp = UndoneReturnShipmentExpected(src.No);
                    var expOpen = srcValues.Sum(v => v.ExpectedAmount) + undoneExp.Expected; // negative on outbound
                    var revExp = undoQty == openQty ? expOpen : RoundLcy(expOpen * undoQty / openQty);
                    ile.Qty = undoQty; ile.ApplyFromIle = src.No; ile.FromReturnShipment = true;
                    ile.InvAccountId = src.InvAccountId; ile.OffsetAccountId = src.OffsetAccountId;
                    ile.InterimAccountId = src.InterimAccountId; ile.AccrualAccountId = src.AccrualAccountId;
                    ile.FixedAmount = -revExp; // positive restoring stock value
                    break;
                }
                case GlKind.PurchaseReturnShipment:
                {
                    ile.Qty = -l.Qty; ile.FromReturnShipment = true;
                    if (l.ApplyFromIleNo != 0)
                    {
                        var src = Iles.Get(l.ApplyFromIleNo);
                        ile.ApplyFromIle = src.No;
                        ile.InvAccountId = src.InvAccountId;
                    }
                    ile.OffsetAccountId = AccountId.From(M.Cogs(item, contact).Id);
                    if (M.InvSetup.ExpectedCostPostingToGl)
                    {
                        ile.InterimAccountId = AccountId.From(M.InventoryInterim(item, d.LocationId).Id);
                        ile.AccrualAccountId = AccountId.From(M.InvtAccrualInterim(item, contact).Id);
                    }
                    break;
                }
                case GlKind.ProductionConsumption:
                    ile.Qty = -Math.Abs(l.Qty);
                    ile.OffsetAccountId = AccountId.From(l.OffsetAccountOverrideId ?? M.InvAdj(item).Id);
                    break;
                case GlKind.ProductionOutput:
                    ile.Qty = Math.Abs(l.Qty);
                    if (l.CostAmount is decimal mfgCost) ile.FixedAmount = mfgCost;
                    if (l.SourceIleNos is { Count: > 0 }) { ile.SourceIleNos = l.SourceIleNos.ToList(); ile.SourceShare = l.SourceShare; }
                    ile.OffsetAccountId = AccountId.From(l.OffsetAccountOverrideId ?? M.InvAdj(item).Id);
                    break;
                case GlKind.Adjustment:
                    ile.Qty = l.Qty;
                    if (l.Qty > 0 && l.CostAmount is decimal costAmount) ile.FixedAmount = costAmount;
                    if (l.Qty > 0 && l.SourceIleNos is { Count: > 0 }) { ile.SourceIleNos = l.SourceIleNos.ToList(); ile.SourceShare = l.SourceShare; }
                    ile.OffsetAccountId = AccountId.From(l.OffsetAccountOverrideId ?? M.InvAdj(item).Id);
                    if (ol != null) ile.ApplyFromIle = ol.IleNo;
                    break;
            }
            l.IleNo = ile.No;
            newIles.Add(ile);
        }
        _calcF = null;
        // A purchase invoice with G/L account lines (which may be negative): its total may be 0, never below (payables credit, gross ≤ 0).
        if (d.Kind == GlKind.PurchaseInvoice && (fcy ? grossF : gross) > 0
            && d.Lines.Any(x => x.ItemId == 0 && x.AccountId != 0 && x.ChargeNo == null && x.ReceiptIleNo == 0))
            throw new ArgumentException(L.T("{0} total cannot be less than 0 (negative account-line amounts exceed the total of the other lines)", d.Kind.Text()));
        if (!fcy && (d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote && M.SalesSetup.InvoiceRounding
                     || d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseDebitNote && M.PurchaseSetup.InvoiceRounding))
            gross = InvoiceRounding(d, contact!, gross);
        if (d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseDebitNote
                   or GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote)
            PartyEntry(d, orig, contact!, gross, fcy ? grossF : gross);

        // Inventory value: purchases at their invoiced amount (or StandardCost + Variance); everything else at the cost the replay gives now.
        foreach (var e in newIles) Iles.Add(e);
        foreach (var e in newIles) Index(e);
        var exp = Replay(newIles.Select(e => (int)e.ItemId).Distinct());
        foreach (var ile in newIles)
        {
            if (ile.FromReceipt) { PostReceiptValue(d, ile); continue; }
            if (ile.FromShipment) { PostShipmentValue(d, ile, exp); continue; }
            if (ile.FromReturnReceipt) { PostReturnReceiptValue(d, ile, exp); continue; }
            if (ile.FromReturnShipment) { PostReturnShipmentValue(d, ile, exp); continue; }
            var item = M.ItemById(ile.ItemId)!;
            var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);

            // Standard Cost inbound variance handling: inventory receives Qty * StandardCost; difference posts to Variance account.
            if (item.Costing == CostingMethod.Standard && ile.Qty > 0 && ile.FixedAmount is decimal actualInb
                && d.Kind is GlKind.PurchaseInvoice or GlKind.Adjustment or GlKind.ProductionOutput)
            {
                var stdVal = RoundLcy(ile.Qty * item.StandardCost);
                // A purchase's / an output's indirect cost: inventory stays at standard, so it goes into the variance against Overhead applied.
                var indStd = d.Kind == GlKind.PurchaseInvoice || IsOutput(d, ile) ? IndirectOf(item, actualInb) : 0;
                var variance = actualInb + indStd - stdVal;
                var offset = d.Kind is GlKind.PurchaseInvoice or GlKind.Transfer ? 0 : ile.OffsetAccountId;
                var ve = AddValue(d, ile, d.Date, ile.InvAccountId, offset, stdVal, false);
                ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty;
                Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), stdVal, L.T("{0} inventory (standard cost)", item.Name), ile.LocationId, item.Id, line);
                if (offset != 0)
                    Gl(d, d.Date, new Cell(offset, OffsetSource(d, ile)), -actualInb, $"{item.Name} {(d.Kind == GlKind.Adjustment ? L.T("Adjustment") : L.T("Cost"))}", ile.LocationId, item.Id, line);
                if (variance != 0)
                {
                    var varCell = d.Kind == GlKind.ProductionOutput ? M.MfgVariance(item)
                        : d.Kind == GlKind.PurchaseInvoice ? M.PurchaseVariance(item, contact)
                        : M.InventoryVariance(item);
                    var vve = AddValue(d, ile, d.Date, 0, varCell.Id, variance, false);
                    vve.EntryType = ValueEntryType.Variance;
                    Gl(d, d.Date, varCell, variance, L.T("{0} standard cost variance", item.Name), ile.LocationId, item.Id, line);
                }
                if (indStd != 0) Gl(d, d.Date, M.OverheadApplied(item, d.Kind == GlKind.PurchaseInvoice ? contact : null), -indStd, L.T("{0} overhead applied ({1:0.##}%)", item.Name, item.IndirectCostPercent), ile.LocationId, item.Id, line);
                continue;
            }

            var first = true;
            var parts = ile.FixedAmount is decimal f && item.Costing != CostingMethod.Standard
                ? [(ile.InvAccountId, f)]
                : exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
            foreach (var (acc, amount) in parts)
            {
                // PurchaseCreditMemo offsets AP directly (no COGS pair unless return price != cost, handled below).
                var offset = d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.Transfer ? 0 : ile.OffsetAccountId;
                var ve = AddValue(d, ile, d.Date, acc, offset, amount, false);
                // Shipped / received and invoiced at once: the first value entry carries the quantity, invoiced in full.
                if (first) { ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty; first = false; }
                // A foreign-currency purchase invoice's inventory line is the invoice line's amount in its currency.
                Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), amount, L.T("{0} inventory", item.Name), ile.LocationId, item.Id, line,
                    ile.FixedAmount != null && _ileFcy.TryGetValue(ile.No, out var invF) ? invF : null);
                if (offset != 0) Gl(d, d.Date, new Cell(offset, OffsetSource(d, ile)), -amount, $"{item.Name} {(d.Kind == GlKind.Adjustment ? L.T("Adjustment") : L.T("Cost"))}", ile.LocationId, item.Id, line);
            }
            // Indirect Cost: a purchase also puts the item's indirect cost % of its direct cost into inventory, against Overhead applied;
            // so does an assembly / production output, on the cost of what it was made from (blank gen. bus: no vendor).
            if (d.Kind == GlKind.PurchaseInvoice && ile.FixedAmount is decimal direct && item.Costing != CostingMethod.Standard)
                PostIndirect(d, ile, item, contact, line, direct, "");
            else if (IsOutput(d, ile) && item.Costing != CostingMethod.Standard)
                PostIndirect(d, ile, item, null, line, parts.Sum(p => p.Item2), "");
        }
        foreach (var (l, actual) in invoiced) InvoiceReceipt(d, l, actual);
        foreach (var l in invoicedShipments) InvoiceShipment(d, l);
        foreach (var l in creditedReturnReceipts) CreditReturnReceipt(d, l);
        foreach (var (l, retNet) in creditedReturnShipments) CreditReturnShipment(d, l, retNet);
        foreach (var (l, ch, total) in charges) AssignCharge(d, contact!, l, ch, total);
        if (uncharged.Count > 0) UnassignCharges(d, orig!, uncharged);
        if (uninvoiced.Count > 0) UninvoiceEntries(d, orig!, uninvoiced);
        // A vendor return at a cost different from its price: ONLY the actual difference goes to variance/COGS so the entry balances.
        if (d.Kind == GlKind.PurchaseCreditMemo && newIles.Count > 0)
        {
            // The returned goods' share of the indirect cost their purchase put into inventory goes back to Overhead applied.
            foreach (var e in newIles.Where(e => e.ApplyFromIle != 0 && e.Qty < 0))
            {
                var src = Iles.Get(e.ApplyFromIle);
                var srcInd = Values.OfIle(src.No).Where(v => v.EntryType == ValueEntryType.IndirectCost).Sum(v => v.Amount);
                if (srcInd == 0 || src.Qty == 0) continue;
                var item = M.ItemById(e.ItemId)!;
                var share = RoundLcy(srcInd * -e.Qty / src.Qty);
                Gl(d, d.Date, M.OverheadApplied(item, contact), share, L.T("{0} return reverses overhead applied ({1})", item.Name, src.DocNo), e.LocationId, item.Id, d.Lines.FirstOrDefault(x => x.IleNo == e.No));
            }
            var diff = Entries.OfRegisterNo(reg.No).Sum(e => e.Debit - e.Credit);
            if (diff != 0) Gl(d, d.Date, new Cell(newIles[0].OffsetAccountId, L.T("Purchase return cost difference")), -diff, L.T("Purchase return cost difference"));
        }
        var hook = _hook;
        _hook = null;
        hook?.Invoke(d);
        CheckSetupAfterEntries(d, newIles);
        d.Posted = true;
        StampPosted(d);
        if (_depth == 1) RegisterPostingTime();
        Close();
        return null;
    }

    /// Invoice Rounding (BC): the document total rounded to a multiple of G/L setup's precision, in its rounding type
    /// (half away from zero / up / down, on the absolute amount); the difference posts to the customer / vendor posting group's invoice rounding account,
    /// with no tax. Returns the rounded total (signed like gross: receivables debit +, payables credit −).
    decimal InvoiceRounding(GlDoc d, Contact contact, decimal gross)
    {
        var p = M.GlSetup.InvoiceRoundingPrecision;
        if (p <= 0) return gross;
        var rounded = M.GlSetup.InvRoundingType.RoundTo(gross, p);
        var diff = rounded - gross;
        if (diff == 0) return gross;
        var sale = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote;
        var (groups, code, kind, setup) = sale
            ? (M.CustomerGroups, contact.CustomerGroup, L.T("Customer"), L.T("Sales"))
            : (M.VendorGroups, contact.VendorGroup, L.T("Vendor"), L.T("Purchases"));
        var g = groups.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException(L.T("{0} has no {1} posting group", contact.Name, kind));
        if (g.InvRoundingAccId == 0) throw new ArgumentException(L.T("{0} posting group {1} has no invoice rounding account ({2} setup has \"Invoice rounding\" on; this document's difference is {3:0.####})", kind, g.Code, setup, diff));
        Gl(d, d.Date, new Cell(g.InvRoundingAccId, L.T("{0} posting group {1} invoice rounding", kind, g.Code)), -diff, L.T("Invoice rounding"));
        return rounded;
    }

    /// The receivables / payables line of a sales or purchase document and its customer / vendor ledger entry; a credit memo
    /// is applied to the invoice it corrects (BC: Applies-to Doc. No. on a corrective credit memo).
    void PartyEntry(GlDoc d, GlDoc? orig, Contact contact, decimal gross, decimal grossF)
    {
        var sale = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote;
        var control = sale ? M.Receivables(contact) : M.Payables(contact);
        Gl(d, d.Date, control, gross, sale ? L.T("Receivable") : L.T("Payable"), fcy: grossF);
        var side = sale ? CvSide.Customer : CvSide.Vendor;
        var type = d.Kind switch
        {
            GlKind.SalesInvoice or GlKind.PurchaseInvoice => CvDocType.Invoice,
            GlKind.SalesDebitNote or GlKind.PurchaseDebitNote => CvDocType.DebitNote,
            _ => CvDocType.CreditMemo
        };
        var dueType = type == CvDocType.DebitNote ? CvDocType.Invoice : type;
        var (due, discDate, pct) = d.DueDate != null || d.PmtDiscDate != null ? (d.DueDate ?? d.DocumentDate ?? d.Date, d.PmtDiscDate, d.PmtDiscPct)
            : DueDates(contact, d.DocumentDate ?? d.Date, dueType);
        if (type is CvDocType.Invoice or CvDocType.DebitNote) { d.DueDate = due; d.PmtDiscDate = discDate; d.PmtDiscPct = pct; }
        var e = NewCv(side, d, contact, type, grossF, gross, control, $"{d.Kind.Text()} {d.No}", due, discDate, pct);
        if (orig != null && type == CvDocType.CreditMemo
            && CvEntries.OfDoc(orig.Id, orig.No, side).FirstOrDefault(x => x.Open) is { } inv && e.Remaining != 0)
            ApplySet(d, e, [new ApplyTarget(inv)], d.Date, NextApplicationNo());
    }

    void PostNonStock(GlDoc d, GlLine l, Item item, Contact? contact, GlLine? ol, GlDoc? orig, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var what = item.Type.Text();
        var full = calc.FullTax;
        switch (d.Kind)
        {
            case GlKind.PurchaseInvoice:
            {
                var (vat, nd) = PostLineTaxes(d, l, item, calc, full ? 0 : M.Purchase(item, contact).Id);
                if (!full) Gl(d, d.Date, M.Purchase(item, contact), net + nd, L.T("{0} purchase ({1}) {2}", item.Name, what, (nd != 0 ? L.T(", including non-deductible input tax") : "")), 0, item.Id, l, NetF(1, true));
                gross -= net + vat;
                break;
            }
            case GlKind.PurchaseDebitNote:
            {
                var (vat, nd) = PostLineTaxes(d, l, item, calc, full ? 0 : M.Purchase(item, contact).Id);
                if (!full) Gl(d, d.Date, M.Purchase(item, contact), net + nd, L.T("{0} purchase debit memo{1}", item.Name, (nd != 0 ? L.T(", including non-deductible input tax") : "")), 0, item.Id, l, NetF(1, true));
                gross -= net + vat;
                break;
            }
            case GlKind.SalesInvoice:
            {
                if (!full)
                {
                    var s = M.Sales(item, contact);
                    l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
                    Gl(d, d.Date, s, -net, L.T("{0} revenue ({1})", item.Name, what), 0, item.Id, l, NetF(-1));
                }
                var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                gross += net + vat;
                break;
            }
            case GlKind.SalesDebitNote:
            {
                if (!full)
                {
                    var s = M.Sales(item, contact);
                    l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
                    Gl(d, d.Date, s, -net, L.T("{0} sales debit memo", item.Name), 0, item.Id, l, NetF(-1));
                }
                var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                gross += net + vat;
                break;
            }
            case GlKind.SalesCreditMemo:
            {
                if (ol != null && ol.SalesAccountId != 0)
                {
                    l.SalesAccountId = ol.SalesAccountId; l.SalesSource = L.T("{0} (originally {1})", ol.SalesSource, orig!.No);
                }
                else
                {
                    var s = M.Sales(item, contact);
                    l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
                }
                if (!full) Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, L.T("{0} reverse revenue", item.Name), 0, item.Id, l, NetF(1));
                var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
                gross -= net + vat;
                break;
            }
            case GlKind.PurchaseCreditMemo:
            {
                var (vat, nd) = PostLineTaxes(d, l, item, calc, full ? 0 : M.Purchase(item, contact).Id);
                if (!full) Gl(d, d.Date, M.Purchase(item, contact), -(net + nd), L.T("{0} reverse purchase", item.Name), 0, item.Id, l, NetF(-1, true));
                gross += net + vat;
                break;
            }
            default:
                throw new ArgumentException(L.T("{0} is a {1} item and cannot be used in inventory adjustments or transfers", item.Name, what));
        }
    }

    ValueEntry AddValue(GlDoc d, Ile ile, DateTime date, int acc, int offset, decimal amount, bool adj)
    {
        var v = new ValueEntry
        {
            No = Values.NextNo, IleNo = IleNo.From(ile.No), Date = date, DocNo = d.No, ItemId = ile.ItemId,
            Amount = amount, InvAccountId = AccountId.From(acc), OffsetAccountId = AccountId.From(offset), IsAdjustment = adj, ValuationDate = ile.Date,
            SourceCode = _reg!.SourceCode
        };
        Values.Add(v);
        return v;
    }

    /// An item made here: a production output, or an assembly's output (an adjustment in, built from consumed entries).
    static bool IsOutput(GlDoc d, Ile ile) => ile.Qty > 0
        && (d.Kind == GlKind.ProductionOutput || d.Kind == GlKind.Adjustment && ile.SourceIleNos is { Count: > 0 });

    /// Indirect Cost of a purchase: the item's indirect cost % of its direct cost.
    decimal IndirectOf(Item item, decimal direct) => item.IndirectCostPercent == 0 ? 0 : RoundLcy(direct * item.IndirectCostPercent / 100);

    /// A purchase's indirect cost: a value entry of type indirect cost on the inbound entry, Dr Inventory / Cr Overhead applied.
    void PostIndirect(GlDoc d, Ile ile, Item item, Contact? contact, GlLine? line, decimal direct, string from)
    {
        var amount = IndirectOf(item, direct);
        if (amount == 0) return;
        var oh = M.OverheadApplied(item, contact);
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, oh.Id, amount, false);
        ve.EntryType = ValueEntryType.IndirectCost;
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), amount, L.T("{0} inventory (overhead {1:0.##}%{2})", item.Name, item.IndirectCostPercent, from), ile.LocationId, item.Id, line);
        Gl(d, d.Date, oh, -amount, L.T("{0} overhead applied ({1:0.##}%{2})", item.Name, item.IndirectCostPercent, from), ile.LocationId, item.Id, line);
    }

    string InvSource(Item item, Ile ile, int acc)
    {
        try { var c = M.Inventory(item, ile.LocationId); return c.Id == acc ? c.Source : L.T("Inventory account at receipt"); }
        catch (ArgumentException) { return L.T("Inventory account at receipt"); }
    }

    string OffsetSource(GlDoc d, Ile ile) => d.Kind switch
    {
        GlKind.SalesInvoice => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.SalesCreditMemo => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.SalesReturnReceipt => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.Adjustment => L.T("② Adjustment account"),
        _ => L.T("② Cost account")
    };

    // ---------- cost ----------
    sealed class Pool { public int Loc; public int Acc; public decimal Qty; public decimal Value; }
    sealed class FifoLayer
    {
        public int IleNo; public int Loc; public int Acc; public DateTime Date; public DateTime? Expiry;
        public string? LotNo; public decimal QtyRem; public decimal ValRem;
    }
    sealed class NegOut { public int IleNo; public int Loc; public int Acc; public decimal QtyRem; }

    /// Expands requested itemIds with any downstream assembled/manufactured parent items (via SourceIleNos)
    /// and orders items topologically so components are ALWAYS replayed before their parent products.
    List<int> OrderItemsForReplay(IEnumerable<int>? requested)
    {
        // Build dependency graph: componentItemId -> parentItemIds (from ILEs with SourceIleNos)
        var dependents = new Dictionary<int, HashSet<int>>();
        var prereqs = new Dictionary<int, HashSet<int>>();
        foreach (var ile in Iles.WithSources())
        {
            if (ile.SourceIleNos is not { Count: > 0 }) continue;
            foreach (var srcNo in ile.SourceIleNos)
            {
                if (Iles.Find(srcNo) is not { } srcIle) continue;
                var compItem = srcIle.ItemId;
                if (compItem == ile.ItemId) continue;
                if (!dependents.TryGetValue(compItem, out var ds)) dependents[compItem] = ds = [];
                ds.Add(ile.ItemId);
                if (!prereqs.TryGetValue(ile.ItemId, out var ps)) prereqs[ile.ItemId] = ps = [];
                ps.Add(compItem);
            }
        }

        HashSet<int> scope;
        if (requested == null)
        {
            scope = _lazyIles ? Iles.ItemIds().ToHashSet() : _byItem.Keys.ToHashSet();
        }
        else
        {
            scope = new HashSet<int>(requested);
            // Include prerequisites AND downstream dependents so assembly/mfg cost adjustments propagate end-to-end
            var queue = new Queue<int>(scope);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (prereqs.TryGetValue(cur, out var ps))
                    foreach (var p in ps) if (scope.Add(p)) queue.Enqueue(p);
                if (dependents.TryGetValue(cur, out var ds))
                    foreach (var d in ds) if (scope.Add(d)) queue.Enqueue(d);
            }
        }

        // Kahn topological sort
        var inDeg = scope.ToDictionary(id => id, id => prereqs.TryGetValue(id, out var ps) ? ps.Count(scope.Contains) : 0);
        var ready = new Queue<int>(inDeg.Where(kv => kv.Value == 0).Select(kv => kv.Key).OrderBy(x => x));
        var ordered = new List<int>(scope.Count);
        while (ready.Count > 0)
        {
            var id = ready.Dequeue();
            ordered.Add(id);
            if (dependents.TryGetValue(id, out var ds))
                foreach (var d in ds.Where(scope.Contains))
                    if (--inDeg[d] == 0) ready.Enqueue(d);
        }
        // Fallback for any unexpected cycle
        foreach (var id in scope.Where(x => !ordered.Contains(x))) ordered.Add(id);
        return ordered;
    }

    /// What every item ledger entry's cost should be, per inventory account, replaying chronologically by posting date.
    /// Implements all four costing methods: Average (per-location default or company-wide), FIFO (with FEFO + ItemApplication + negative fill),
    /// Standard (fixed standard cost + chronological standard revaluations), and Specific (per lot/serial), plus assembly/production cost rollup.
    public Dictionary<(int Ile, int Acc), decimal> Replay(IEnumerable<int>? itemIds = null, DateTime? upToDate = null)
    {
        var exp = new Dictionary<(int Ile, int Acc), decimal>();
        var totals = new Dictionary<int, decimal>();
        decimal Total(int no) => totals.GetValueOrDefault(no);
        void Add(int no, int acc, decimal v)
        {
            exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
            totals[no] = totals.GetValueOrDefault(no) + v;
        }
        bool Get(int no, out Ile e) { e = Iles.Find(no)!; return e != null; }
        GetIle getIle = Get;

        // When only some of the items are replayed, the direct cost is taken only from the entries of those items (the whole value entry table is not read in the database).
        var orderedIds = OrderItemsForReplay(itemIds);
        var itemSet = orderedIds.ToHashSet();
        var (direct, indirect) = itemIds == null ? (DirectCosts(), IndirectCosts()) : Values.DirectCostsOf(itemSet);
        decimal Fixed(Ile e, decimal f) => direct.TryGetValue(e.No, out var posted) ? posted : f;

        // Index revaluation ValueEntries per item for chronological interleaving
        var revalsByItem = Values.Revaluations(itemIds == null ? null : itemSet, upToDate)
            .GroupBy(v => v.ItemId)
            .ToDictionary(g => g.Key, g => g.OrderBy(v => v.Date).ThenBy(v => v.No).ToList());
        var recordApps = upToDate == null;
        if (recordApps && itemIds != null && !_appsStale) _appsReorder = true;   // Partial replay: application numbers etc. are tidied up when read (Applications)
        if (recordApps) _apps.RemoveAll(a => Iles.Find(a.InboundIleNo) is { } inb && itemSet.Contains(inb.ItemId));
        var nextAppNo = _apps.Count == 0 ? 1 : _apps.Max(a => a.No) + 1;
        void AddApp(int inb, int outb, decimal qty, decimal cost, bool fillsNeg = false)
        {
            if (!recordApps || qty <= 0) return;
            _apps.Add(new ItemApplication { No = nextAppNo++, InboundIleNo = IleNo.From(inb), OutboundIleNo = IleNo.From(outb), Qty = qty, CostAllocated = cost, FillsNegative = fillsNeg });
        }

        // Helper: resolve inbound cost from SourceIleNos (assembly/mfg rollup), FixedAmount, ApplyFromIle, or fallback
        decimal? ResolveInboundFixed(Ile e)
        {
            if (e.SourceIleNos is { Count: > 0 })
            {
                decimal sum = e.ExtraOutputCost;
                foreach (var srcNo in e.SourceIleNos)
                    sum += -Total(srcNo); // consumed ILEs have negative cost total
                var share = e.SourceShare > 0m ? e.SourceShare : 1m;
                return RoundLcy(sum * share) + indirect.GetValueOrDefault(e.No);
            }
            if (e.FixedAmount is decimal f) return Fixed(e, f);
            if (e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var from) && from.Qty != 0)
                return RoundLcy(e.Qty * Math.Abs(Total(from.No)) / Math.Abs(from.Qty));
            return null;
        }

        foreach (var id in orderedIds)
        {
            var item = M.ItemById(id) ?? throw new Ledgerline.Domain.Platform.NotFoundDomainException(L.T("Item #{0} not found", id));
            var g = (ItemList(id) ?? []).Where(e => upToDate == null || e.Date <= upToDate.Value).ToList();
            var revals = revalsByItem.GetValueOrDefault(ItemId.From(id)) ?? [];

            switch (item.Costing)
            {
                case CostingMethod.Specific:
                    ReplaySpecific(g, revals, Add, Total, getIle, ResolveInboundFixed, AddApp);
                    break;
                case CostingMethod.Fifo:
                    ReplayFifo(item, g, revals, Add, Total, getIle, ResolveInboundFixed, AddApp);
                    break;
                case CostingMethod.Standard:
                    ReplayStandard(item, g, revals, Add);
                    break;
                case CostingMethod.Average:
                    ReplayAverage(g, revals, M.InvSetup.AverageCostCalcType, Add, Total, getIle, ResolveInboundFixed);
                    break;
                default:
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Unsupported costing method: {0}", item.Costing));
            }
        }
        return exp;
    }

    /// Weighted Average costing:
    /// - ItemLocation (default): each (Location, InvAccount) has its own pool; outbound strictly drains its own Location (fixes cross-location 78.65 inflation).
    /// - Item: outbound still relieves its own Location's inventory account, valued at company-wide moving average.
    void ReplayAverage(
        List<Ile> g, List<ValueEntry> revals, AverageCostCalcType calcType,
        Action<int, int, decimal> add, Func<int, decimal> total, GetIle get, Func<Ile, decimal?> resolveInb)
    {
        var pools = new List<Pool>();
        var lastUnitByLoc = new Dictionary<int, decimal>();
        decimal lastGlobalUnit = 0m;
        var rvIdx = 0;

        Pool P(int loc, int acc)
        {
            var p = pools.FirstOrDefault(x => x.Loc == loc && x.Acc == acc);
            if (p == null) pools.Add(p = new Pool { Loc = loc, Acc = acc });
            return p;
        }

        void ApplyRevalsBefore(DateTime date)
        {
            while (rvIdx < revals.Count && revals[rvIdx].Date < date)
            {
                var rv = revals[rvIdx++];
                var ile = Iles.Get(rv.IleNo);
                var p = P(ile.LocationId, rv.InvAccountId);
                p.Value += rv.Amount;
                add(rv.IleNo, rv.InvAccountId, rv.Amount);
            }
        }

        void ApplyRevalsFor(Ile e)
        {
            while (rvIdx < revals.Count && revals[rvIdx].Date == e.Date && revals[rvIdx].IleNo == e.No)
            {
                var rv = revals[rvIdx++];
                var p = P(e.LocationId, rv.InvAccountId);
                p.Value += rv.Amount;
                add(rv.IleNo, rv.InvAccountId, rv.Amount);
            }
        }

        foreach (var e in g)
        {
            ApplyRevalsBefore(e.Date);

            decimal CurrentAvg(int loc)
            {
                if (calcType == AverageCostCalcType.Item)
                {
                    var tq = pools.Sum(p => p.Qty);
                    return tq > 0 ? pools.Sum(p => p.Value) / tq : lastGlobalUnit;
                }
                var locPools = pools.Where(p => p.Loc == loc).ToList();
                var lq = locPools.Sum(p => p.Qty);
                return lq > 0 ? locPools.Sum(p => p.Value) / lq
                    : lastUnitByLoc.TryGetValue(loc, out var lu) ? lu
                    : lastGlobalUnit;
            }

            if (e.Qty > 0)
            {
                var amount = resolveInb(e) ?? RoundLcy(e.Qty * CurrentAvg(e.LocationId));
                var p = P(e.LocationId, e.InvAccountId);
                p.Qty += e.Qty; p.Value += amount;
                add(e.No, p.Acc, amount);
                if (p.Qty == 0 && p.Value != 0) { add(e.No, p.Acc, -p.Value); p.Value = 0; }
            }
            else
            {
                var remaining = -e.Qty;
                if ((e.FromReceipt || e.FromReturnReceipt) && e.FixedAmount is decimal undoFixed)
                {
                    // Undo Purchase Receipt / Undo Sales Return Receipt keeps its exact reversed expected amount so later invoicing/crediting never creates ghost diffs.
                    var p = P(e.LocationId, e.InvAccountId);
                    p.Qty -= remaining; p.Value += undoFixed; add(e.No, p.Acc, undoFixed);
                    remaining = 0;
                }
                else if (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var inb) && inb.Qty != 0)
                {
                    var p = P(inb.LocationId, inb.InvAccountId);
                    var cost = RoundLcy(remaining * Math.Abs(total(inb.No)) / Math.Abs(inb.Qty));
                    p.Qty -= remaining; p.Value -= cost; add(e.No, p.Acc, -cost);
                    remaining = 0;
                }

                // Strictly drain pools matching THIS outbound entry's LocationId (oldest account first for COA/group migration safety)
                var locPools = pools.Where(p => p.Loc == e.LocationId && p.Qty > 0).ToList();
                var companyAvg = calcType == AverageCostCalcType.Item ? CurrentAvg(e.LocationId) : 0m;
                foreach (var p in locPools)
                {
                    if (remaining == 0) break;
                    var take = Math.Min(remaining, p.Qty);
                    decimal cost;
                    if (take == p.Qty) cost = p.Value;
                    else if (calcType == AverageCostCalcType.Item) cost = RoundLcy(take * companyAvg);
                    else cost = RoundLcy(take * p.Value / p.Qty);
                    p.Qty -= take; p.Value -= cost; add(e.No, p.Acc, -cost);
                    remaining -= take;
                }

                if (remaining > 0)
                {
                    var p = P(e.LocationId, e.InvAccountId);
                    var cost = RoundLcy(remaining * CurrentAvg(e.LocationId));
                    p.Qty -= remaining; p.Value -= cost; add(e.No, p.Acc, -cost);
                }
            }

            ApplyRevalsFor(e);
            var locQ = pools.Where(p => p.Loc == e.LocationId).Sum(p => p.Qty);
            if (locQ > 0) lastUnitByLoc[e.LocationId] = pools.Where(p => p.Loc == e.LocationId).Sum(p => p.Value) / locQ;
            var allQ = pools.Sum(p => p.Qty);
            if (allQ > 0) lastGlobalUnit = pools.Sum(p => p.Value) / allQ;
        }
        ApplyRevalsBefore(DateTime.MaxValue);
    }

    /// FIFO (and FEFO for LotExpiry items) with ItemApplication cost linking, negative stock fill, and chronological Revaluation.
    void ReplayFifo(
        Item item, List<Ile> g, List<ValueEntry> revals,
        Action<int, int, decimal> add, Func<int, decimal> total, GetIle get, Func<Ile, decimal?> resolveInb,
        Action<int, int, decimal, decimal, bool> addApp)
    {
        var layers = new List<FifoLayer>();
        var negatives = new List<NegOut>();
        var allocCostByOut = new Dictionary<int, decimal>();
        var lastUnitByLoc = new Dictionary<int, decimal>();
        decimal lastGlobalUnit = 0m;
        var rvIdx = 0;

        void ApplyOneReval(ValueEntry rv)
        {
            var layer = layers.FirstOrDefault(l => l.IleNo == rv.IleNo && l.QtyRem > 0);
            if (layer != null) layer.ValRem += rv.Amount;
            else
            {
                var ile = Iles.Get(rv.IleNo);
                var fallback = layers.LastOrDefault(l => l.Loc == ile.LocationId && l.QtyRem > 0);
                if (fallback != null) fallback.ValRem += rv.Amount;
            }
            add(rv.IleNo, rv.InvAccountId, rv.Amount);
        }

        void ApplyRevalsBefore(DateTime date)
        {
            while (rvIdx < revals.Count && revals[rvIdx].Date < date)
                ApplyOneReval(revals[rvIdx++]);
        }

        foreach (var e in g)
        {
            ApplyRevalsBefore(e.Date);

            if (e.Qty > 0)
            {
                var unitFallback = lastUnitByLoc.TryGetValue(e.LocationId, out var lu) ? lu : lastGlobalUnit;
                var amount = resolveInb(e) ?? RoundLcy(e.Qty * unitFallback);
                add(e.No, e.InvAccountId, amount);
                if (e.Qty > 0)
                {
                    var u = amount / e.Qty;
                    lastUnitByLoc[e.LocationId] = u;
                    lastGlobalUnit = u;
                }

                var qtyRem = e.Qty;
                var valRem = amount;

                // Fill open negative outbounds at the same location oldest-first (BC / Rust fill_negative)
                foreach (var neg in negatives.Where(n => n.Loc == e.LocationId && n.QtyRem > 0).ToList())
                {
                    if (qtyRem <= 0) break;
                    var take = Math.Min(neg.QtyRem, qtyRem);
                    var cost = take == qtyRem ? valRem : RoundLcy(take * valRem / qtyRem);
                    qtyRem -= take; valRem -= cost; neg.QtyRem -= take;
                    addApp(e.No, neg.IleNo, take, cost, true);
                    allocCostByOut[neg.IleNo] = allocCostByOut.GetValueOrDefault(neg.IleNo) + cost;
                    var prevOutVal = total(neg.IleNo);
                    var estRem = neg.QtyRem > 0 ? RoundLcy(neg.QtyRem * (lastUnitByLoc.TryGetValue(e.LocationId, out var lu2) ? lu2 : lastGlobalUnit)) : 0m;
                    var allocSum = allocCostByOut.GetValueOrDefault(neg.IleNo);
                    var target = -(allocSum + estRem);
                    var diff = target - prevOutVal;
                    if (diff != 0) add(neg.IleNo, neg.Acc, diff);
                }
                negatives.RemoveAll(n => n.QtyRem <= 0);

                if (qtyRem > 0)
                {
                    layers.Add(new FifoLayer
                    {
                        IleNo = e.No, Loc = e.LocationId, Acc = e.InvAccountId,
                        Date = e.Date, Expiry = e.Expiry, LotNo = e.LotNo,
                        QtyRem = qtyRem, ValRem = valRem
                    });
                }
                while (rvIdx < revals.Count && revals[rvIdx].Date == e.Date && revals[rvIdx].IleNo == e.No)
                    ApplyOneReval(revals[rvIdx++]);
            }
            else
            {
                var remaining = -e.Qty;

                if ((e.FromReceipt || e.FromReturnReceipt) && e.FixedAmount is decimal undoFixed)
                {
                    var exactLayer = layers.FirstOrDefault(l => l.IleNo == e.ApplyFromIle && l.QtyRem > 0);
                    var absCost = -undoFixed;
                    if (exactLayer != null)
                    {
                        exactLayer.QtyRem = Math.Max(0, exactLayer.QtyRem - remaining);
                        exactLayer.ValRem -= absCost;
                    }
                    add(e.No, e.InvAccountId, undoFixed);
                    addApp(e.ApplyFromIle, e.No, remaining, absCost, false);
                    remaining = 0;
                }
                else if (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var inb) && inb.Qty != 0)
                {
                    var exactLayer = layers.FirstOrDefault(l => l.IleNo == inb.No && l.QtyRem > 0);
                    decimal cost;
                    if (exactLayer != null && exactLayer.QtyRem >= remaining)
                    {
                        cost = remaining == exactLayer.QtyRem ? exactLayer.ValRem : RoundLcy(remaining * exactLayer.ValRem / exactLayer.QtyRem);
                        exactLayer.QtyRem -= remaining;
                        exactLayer.ValRem -= cost;
                    }
                    else
                    {
                        cost = RoundLcy(remaining * Math.Abs(total(inb.No)) / Math.Abs(inb.Qty));
                        if (exactLayer != null) { exactLayer.QtyRem = Math.Max(0, exactLayer.QtyRem - remaining); exactLayer.ValRem = Math.Max(0, exactLayer.ValRem - cost); }
                    }
                    add(e.No, inb.InvAccountId, -cost);
                    addApp(inb.No, e.No, remaining, cost, false);
                    remaining = 0;
                }

                if (remaining > 0)
                {
                    IEnumerable<FifoLayer> candidates = layers.Where(l => l.Loc == e.LocationId && l.QtyRem > 0
                        && (e.LotNo == null || string.Equals(l.LotNo, e.LotNo, StringComparison.OrdinalIgnoreCase)));
                    candidates = item.Tracking == TrackingCode.LotExpiry
                        ? candidates.OrderBy(l => l.Expiry ?? DateTime.MaxValue).ThenBy(l => l.Date).ThenBy(l => l.IleNo)
                        : candidates.OrderBy(l => l.Date).ThenBy(l => l.IleNo);

                    foreach (var layer in candidates.ToList())
                    {
                        if (remaining <= 0) break;
                        var take = Math.Min(remaining, layer.QtyRem);
                        var cost = take == layer.QtyRem ? layer.ValRem : RoundLcy(take * layer.ValRem / layer.QtyRem);
                        layer.QtyRem -= take;
                        layer.ValRem -= cost;
                        add(e.No, layer.Acc, -cost);
                        addApp(layer.IleNo, e.No, take, cost, false);
                        allocCostByOut[e.No] = allocCostByOut.GetValueOrDefault(e.No) + cost;
                        remaining -= take;
                    }
                }

                if (remaining > 0)
                {
                    var unitEst = lastUnitByLoc.TryGetValue(e.LocationId, out var lu) ? lu : lastGlobalUnit;
                    var estCost = RoundLcy(remaining * unitEst);
                    add(e.No, e.InvAccountId, -estCost);
                    negatives.Add(new NegOut { IleNo = e.No, Loc = e.LocationId, Acc = e.InvAccountId, QtyRem = remaining });
                }
            }
        }
        ApplyRevalsBefore(DateTime.MaxValue);
    }

    /// Standard Cost valuation: every inbound and outbound is valued strictly at the active StandardCost on its date
    /// (with chronological Revaluation entries updating the active standard cost after entries on/before the revaluation date).
    void ReplayStandard(Item item, List<Ile> g, List<ValueEntry> revals, Action<int, int, decimal> add)
    {
        var stdCost = item.StandardCost;
        if (revals.Count > 0)
        {
            var firstDirect = Values.FirstDirectWithQty(item.Id);
            if (firstDirect != null && firstDirect.IleQty != 0)
                stdCost = Math.Round(firstDirect.Amount / firstDirect.IleQty, 4, MidpointRounding.AwayFromZero);
        }

        var rvIdx = 0;
        void ApplyRevalsBefore(DateTime date)
        {
            while (rvIdx < revals.Count && revals[rvIdx].Date < date)
            {
                var rv = revals[rvIdx++];
                add(rv.IleNo, rv.InvAccountId, rv.Amount);
                if (rv.RevalUnitCost is decimal newStd) stdCost = newStd;
            }
        }

        foreach (var e in g)
        {
            ApplyRevalsBefore(e.Date);
            var amt = RoundLcy(e.Qty * stdCost);
            add(e.No, e.InvAccountId, amt);
            while (rvIdx < revals.Count && revals[rvIdx].Date == e.Date && revals[rvIdx].IleNo == e.No)
            {
                var rv = revals[rvIdx++];
                add(rv.IleNo, rv.InvAccountId, rv.Amount);
                if (rv.RevalUnitCost is decimal newStd) stdCost = newStd;
            }
        }
        ApplyRevalsBefore(DateTime.MaxValue);
    }

    /// Specific costing: every lot / serial is its own cost bucket; outbound takes the cost of the same lot / serial.
    void ReplaySpecific(
        List<Ile> g, List<ValueEntry> revals,
        Action<int, int, decimal> add, Func<int, decimal> total, GetIle get, Func<Ile, decimal?> resolveInb,
        Action<int, int, decimal, decimal, bool> addApp)
    {
        var buckets = new Dictionary<(int Loc, string Key), (decimal Qty, decimal Value, int Acc, int InbIle)>();
        var rvIdx = 0;

        void ApplyOneReval(ValueEntry rv)
        {
            var ile = Iles.Get(rv.IleNo);
            var key = (ile.LocationId, ile.SerialNo ?? ile.LotNo ?? "");
            if (buckets.TryGetValue(key, out var b))
                buckets[key] = (b.Qty, b.Value + rv.Amount, b.Acc, b.InbIle);
            add(rv.IleNo, rv.InvAccountId, rv.Amount);
        }

        void ApplyRevalsBefore(DateTime date)
        {
            while (rvIdx < revals.Count && revals[rvIdx].Date < date)
                ApplyOneReval(revals[rvIdx++]);
        }

        foreach (var e in g)
        {
            ApplyRevalsBefore(e.Date);
            var key = (e.LocationId, e.SerialNo ?? e.LotNo ?? "");
            (decimal Qty, decimal Value, int Acc, int InbIle) b = buckets.GetValueOrDefault(key, (0m, 0m, e.InvAccountId, 0));
            if (e.Qty > 0)
            {
                var amount = resolveInb(e) ?? 0m;
                b = (b.Qty + e.Qty, b.Value + amount, e.InvAccountId, e.No);
                add(e.No, e.InvAccountId, amount);
            }
            else if ((e.FromReceipt || e.FromReturnReceipt) && e.FixedAmount is decimal undoFixed)
            {
                var take = -e.Qty;
                b = (b.Qty - take, b.Value + undoFixed, b.Acc, b.InbIle);
                add(e.No, e.InvAccountId, undoFixed);
                if (e.ApplyFromIle != 0) addApp(e.ApplyFromIle, e.No, take, -undoFixed, false);
            }
            else
            {
                var take = -e.Qty;
                var cost = b.Qty > 0 && take >= b.Qty ? b.Value : b.Qty > 0 ? RoundLcy(take * b.Value / b.Qty) : 0m;
                b = (b.Qty - take, b.Value - cost, b.Acc, b.InbIle);
                add(e.No, b.Acc, -cost);
                if (b.InbIle != 0) addApp(b.InbIle, e.No, take, cost, false);
            }
            buckets[key] = b;
            while (rvIdx < revals.Count && revals[rvIdx].Date == e.Date && revals[rvIdx].IleNo == e.No)
                ApplyOneReval(revals[rvIdx++]);
        }
        ApplyRevalsBefore(DateTime.MaxValue);
    }

    delegate bool GetIle(int no, out Ile e);

    public record Pending(Ile Ile, int Acc, decimal Diff, DateTime Date);

    /// Differences between what entries should cost and what was posted (excluding Variance entries which post to P&L).
    public List<Pending> PendingAdjustments(HashSet<int>? items = null)
    {
        var exp = Replay(items);
        var expItems = exp.Keys.Select(k => Iles.Get(k.Ile).ItemId).ToHashSet();
        var act = Values.ActualByIleAccount(items == null ? null : expItems.Select(i => i.Value).ToList());
        var list = new List<Pending>();
        DateTime? firstOpen = null;
        foreach (var key in exp.Keys.Union(act.Keys).OrderBy(k => k.Item1))
        {
            if (key.Item2 == 0) continue;
            var diff = exp.GetValueOrDefault(key) - act.GetValueOrDefault(key);
            if (diff == 0) continue;
            var ile = Iles.Get(key.Item1);
            var targetDate = InRange(ile.Date) ? ile.Date : (firstOpen ??= FirstOpenDate());
            list.Add(new(ile, key.Item2, diff, targetDate));
        }
        return list;
    }

    /// Adjust Cost: append value entries and G/L entries for every difference atomically, checking open periods & DR == CR.
    /// items: BC's Item No. Filter on Adjust Cost - Item Entries; null = every item.
    public int AdjustCost(HashSet<int>? items = null) => Atomic(() =>
    {
        var pending = PendingAdjustments(items);
        if (pending.Count == 0) return 0;
        foreach (var dt in pending.Select(p => p.Date).Distinct()) CheckPeriodOpen(dt);
        var reg = Open(L.T("Adjust cost"), "ADJCOST");
        foreach (var p in pending)
        {
            // Shown as "Adjust cost SI-033": the document whose cost this corrects (the run itself is the register).
            var pseudo = new GlDoc { Id = 0, No = L.T("Adjust cost {0}", p.Ile.DocNo) };
            var item = M.ItemById(p.Ile.ItemId)!;
            AddValue(pseudo, p.Ile, p.Date, p.Acc, p.Ile.OffsetAccountId, p.Diff, true);
            var memo = L.T("{0} adjust cost ({1} {2:MM-dd})", item.Name, p.Ile.DocNo, p.Ile.Date);
            Gl(pseudo, p.Date, new Cell(p.Acc, L.T("Inventory account at receipt")), p.Diff, memo, p.Ile.LocationId, item.Id);
            // Transfer legs have no offset: their two adjustments offset each other.
            if (p.Ile.OffsetAccountId != 0)
                Gl(pseudo, p.Date, new Cell(p.Ile.OffsetAccountId, L.T("Cost/adjustment accounts recorded at posting")), -p.Diff, memo, p.Ile.LocationId, item.Id);
        }
        Close();
        return pending.Count;
    });

    // ---------- corrections ----------
    /// Partial or full credit memo for a posted Sales or Purchase Invoice (tracks returned qty per line to prevent over-returns).
    public record ReturnLineReq(int LineNo, decimal Qty);

    /// Returns how much of each 0-based line on orig has already been returned by posted credit memos.
    public Dictionary<int, decimal> ReturnedQtys(GlDoc orig)
    {
        var map = new Dictionary<int, decimal>();
        foreach (var cm in Docs.PostedAppliedTo(orig.Id).Where(x => x.Kind is not (GlKind.SalesDebitNote or GlKind.PurchaseDebitNote) && !EntriesReversed(x)))
            foreach (var l in cm.Lines.Where(l => l.OrigLine >= 0))
                map[l.OrigLine] = map.GetValueOrDefault(l.OrigLine) + Math.Abs(l.Qty);
        return map;
    }

    public GlDoc PartialCreditMemo(GlDoc orig, DateTime date, List<ReturnLineReq>? lines = null)
    {
        if (!orig.Posted) throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("{0} has not been posted", orig.No));
        if (orig.Kind is not (GlKind.SalesInvoice or GlKind.PurchaseInvoice))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Partial return only applies to posted sales or purchase invoices ({0} is {1})", orig.No, orig.Kind.Text()));

        var returned = ReturnedQtys(orig);
        var kind = orig.Kind == GlKind.SalesInvoice ? GlKind.SalesCreditMemo : GlKind.PurchaseCreditMemo;
        var picks = new List<(int Idx, GlLine Orig, decimal Qty)>();

        if (lines == null || lines.Count == 0)
        {
            for (var i = 0; i < orig.Lines.Count; i++)
            {
                var ol = orig.Lines[i];
                if (ol.ChargeNo != null) continue; // skip charge lines on default item return unless explicitly selected
                var rem = Math.Abs(ol.Qty) - returned.GetValueOrDefault(i);
                if (rem > 0) picks.Add((i, ol, rem));
            }
            if (picks.Count == 0) throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("All lines of {0} have been returned", orig.No));
        }
        else
        {
            var seen = new HashSet<int>();
            foreach (var r in lines)
            {
                var idx = r.LineNo - 1;
                if (idx < 0 || idx >= orig.Lines.Count)
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("{0} does not have line {1}", orig.No, r.LineNo));
                if (!seen.Add(idx))
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Line {0} is duplicated in the return request", r.LineNo));
                var ol = orig.Lines[idx];
                if (ol.ChargeNo != null)
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Line {0} is an item charge ({1}); reverse or adjust the item charge separately", r.LineNo, ol.ChargeNo));
                if (r.Qty <= 0)
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Line {0}: return quantity must be greater than 0", r.LineNo));
                var rem = Math.Abs(ol.Qty) - returned.GetValueOrDefault(idx);
                if (r.Qty > rem)
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Line {0}: at most {1:0.####} can still be returned, not {2:0.####}", r.LineNo, rem, r.Qty));
                picks.Add((idx, ol, r.Qty));
            }
        }

        var d = NewDoc(kind, date);
        d.ContactId = orig.ContactId; d.LocationId = orig.LocationId; d.AppliesToDocId = DocId.From(orig.Id);
        d.Currency = orig.Currency; d.Rate = orig.Rate; d.EnteredRate = orig.EnteredRate; d.PricesIncludeTax = orig.PricesIncludeTax; d.Salesperson = orig.Salesperson;
        d.GenBus = orig.GenBus; d.PartyGroup = orig.PartyGroup;
        d.ParallelRates = orig.ParallelRates;
        d.ShipTo = orig.ShipTo; d.BillTo = orig.BillTo;
        d.Lines = picks.Select(p =>
        {
            var line = new GlLine
            {
                ItemId = p.Orig.ItemId, Qty = p.Qty, Price = p.Orig.Price, LineDiscountPct = p.Orig.LineDiscountPct, TaxIds = p.Orig.TaxIds.ToList(),
                Memo = L.T("Partial return {0} line {1}", orig.No, p.Idx + 1), OrigLine = p.Idx,
                LotNo = p.Orig.LotNo, SerialNo = p.Orig.SerialNo, Expiry = p.Orig.Expiry,
                Dept = p.Orig.Dept, Project = p.Orig.Project
            };
            // A purchase invoice's G/L account line credits back on its own account (qty = the share of the line).
            if (IsInvoiceAccountLine(orig, p.Orig)) CopyAccountLine(p.Orig, line, line.Memo);
            return line;
        }).ToList();
        return d;
    }

    /// Credit memo for an invoice, or reversal of a journal / adjustment / receipt / shipment, as a new document copying the lines.
    public GlDoc Correction(GlDoc orig, DateTime date, List<ReturnLineReq>? partialLines = null)
    {
        if (orig.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice)
        {
            if (partialLines is { Count: > 0 })
            {
                var pcm = PartialCreditMemo(orig, date, partialLines);
                pcm.Dept = orig.Dept; pcm.Project = orig.Project;
                return pcm;
            }
        }
        var kind = orig.Kind switch
        {
            GlKind.SalesInvoice => GlKind.SalesCreditMemo,
            GlKind.PurchaseInvoice => GlKind.PurchaseCreditMemo,
            _ => orig.Kind
        };
        var d = NewDoc(kind, date);
        d.ContactId = orig.ContactId; d.LocationId = orig.LocationId; d.AppliesToDocId = DocId.From(orig.Id);
        d.Currency = orig.Currency; d.Rate = orig.Rate; d.EnteredRate = orig.EnteredRate; d.PricesIncludeTax = orig.PricesIncludeTax; d.Salesperson = orig.Salesperson;
        d.GenBus = orig.GenBus; d.PartyGroup = orig.PartyGroup;
        d.ParallelRates = orig.ParallelRates;
        d.ShipTo = orig.ShipTo; d.BillTo = orig.BillTo;
        if (orig.Kind == GlKind.Transfer) { d.LocationId = orig.ToLocationId; d.ToLocationId = orig.LocationId; }
        if (partialLines is { Count: > 0 } && orig.Kind is GlKind.PurchaseReceipt or GlKind.SalesShipment or GlKind.SalesReturnReceipt or GlKind.PurchaseReturnShipment)
        {
            d.Lines = partialLines.Select(p =>
            {
                var idx = p.LineNo - 1;
                if (idx < 0 || idx >= orig.Lines.Count)
                    throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("{0} does not have line {1}", orig.No, p.LineNo));
                var l = orig.Lines[idx];
                return new GlLine
                {
                    ItemId = l.ItemId, Qty = p.Qty, Price = l.Price, LineDiscountPct = l.LineDiscountPct, TaxIds = l.TaxIds.ToList(),
                    Memo = L.T("Partial reversal {0} line {1}", orig.No, p.LineNo), OrigLine = idx,
                    LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry
                };
            }).ToList();
            return d;
        }
        d.Lines = orig.Lines.Select((l, i) =>
        {
            var line = new GlLine
            {
                ItemId = l.ItemId, Qty = kind == GlKind.Adjustment ? -l.Qty : l.Qty, Price = l.Price, LineDiscountPct = l.LineDiscountPct, TaxIds = l.TaxIds.ToList(),
                AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, Memo = L.T("Reverse {0}", orig.No), OrigLine = i,
                LotNo = l.LotNo, SerialNo = l.SerialNo, Expiry = l.Expiry,
                // A bank line reverses on the same bank account (not the first bank on that G/L account), in the bank's currency.
                BankAccountId = l.BankAccountId, BankCode = l.BankCode, BankAmount = -l.BankAmount,
                AccType = l.AccType == LineAccountType.Bank ? l.AccType : null, AccNo = l.AccType == LineAccountType.Bank ? l.AccNo : null,
                AmountFcy = l.BankAccountId != 0 || l.BankCode != null ? -l.AmountFcy : null,
                // Item and charge lines keep their dimensions; a charge line is reversed with its assignments (PostCore, from the original).
                Dept = l.Dept, Project = l.Project,
                ChargeId = l.ChargeId, ChargeNo = l.ChargeNo, AssignMethod = l.AssignMethod
            };
            if (IsInvoiceAccountLine(orig, l)) CopyAccountLine(l, line, line.Memo);
            return line;
        }).ToList();
        d.Dept = orig.Dept; d.Project = orig.Project;
        return d;
    }

    /// Undo invoicing: the credit memo for an invoice with lines made from posted receipt / shipment lines. Those lines stay on their
    /// receipt / shipment entry, so posting it takes the invoicing off (the goods stay received / shipped, not invoiced).
    public GlDoc UninvoiceMemo(GlDoc orig, DateTime date)
    {
        var d = Correction(orig, date);
        foreach (var l in d.Lines.Where(l => l.OrigLine >= 0))
        {
            l.ReceiptIleNo = orig.Lines[l.OrigLine].ReceiptIleNo;
            l.ShipmentIleNo = orig.Lines[l.OrigLine].ShipmentIleNo;
        }
        return d;
    }

    /// A G/L account line on a purchase invoice (no item, no charge, not from a receipt).
    static bool IsInvoiceAccountLine(GlDoc orig, GlLine l) =>
        orig.Kind == GlKind.PurchaseInvoice && l.ItemId == 0 && l.AccountId != 0 && l.ChargeNo == null && l.ReceiptIleNo == 0;

    /// A credit memo line reversing an invoice's G/L account line: the same account, amount with its sign, taxes and full-tax
    /// base, dept / project, and the line's description after the reversal note.
    static void CopyAccountLine(GlLine l, GlLine line, string note)
    {
        line.AccountId = l.AccountId; line.Price = l.Price; line.LineDiscountPct = l.LineDiscountPct; line.TaxIds = l.TaxIds.ToList(); line.VatBase = l.VatBase;
        line.Dept = l.Dept; line.Project = l.Project;
        line.Memo = string.IsNullOrWhiteSpace(l.Memo) ? note : $"{note} {l.Memo}";
    }

    public GlDoc? CorrectedBy(GlDoc d) => Docs.PostedAppliedTo(d.Id).FirstOrDefault(x => x.Kind is not (GlKind.SalesDebitNote or GlKind.PurchaseDebitNote) && !EntriesReversed(x));

    // ---------- views ----------
    public Dictionary<int, decimal> Balances(DateTime asOf) => Entries.BalancesAsOf(asOf);

    public decimal ItemQty(int itemId) => ItemList(itemId)?.Sum(i => i.Qty) ?? 0;
    public decimal ItemQty(ItemId itemId) => ItemQty(itemId.Value);
    public IReadOnlyList<Ile> ItemIles(int itemId) => ItemList(itemId) ?? [];
    public decimal ItemValue(int itemId) => ItemValues().GetValueOrDefault(itemId);
    public decimal ItemValue(ItemId itemId) => ItemValue(itemId.Value);

    // Stock value per item, recomputed when value entries change (count, or a rollback / reset / load).
    Dictionary<int, decimal>? _valueByItem;
    (int, int) _valueKey = (-1, -1);
    int _version;
    public Dictionary<int, decimal> ItemValues()
    {
        if (_valueByItem != null && _valueKey == (Values.Count, _version)) return _valueByItem;
        var d = Values.AmountByItem();
        _valueKey = (Values.Count, _version);
        return _valueByItem = d;
    }
    public Dictionary<int, decimal> ItemValueByAccount(int itemId) => Values.OfItem(itemId).Where(v => v.EntryType != ValueEntryType.Variance && v.InvAccountId != 0)
        .GroupBy(v => (int)v.InvAccountId).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));

    // ---------- demo ----------
    /// The open company (BC: one company per country; each has its own setup and entries).
    public CompanyInfo Company => M.Company;

    /// The catalog's code for a company code (switching companies is keyed by it).
    public string CatalogCode(string code) => _companies.Find(code).Code;

    /// Switch to another company: only which company is open. The caller keeps the one being left, then loads the other's
    /// stored snapshot with FromSnapshot or starts it from its starter data with Reset(false).
    public void UseCompany(string code) => _companyCode = CatalogCode(code);

    /// Back to the open company's starter book, or to its basic setup only (chart of accounts; setup tables empty).
    public void Reset(bool empty)
    {
        var def = _companies.Find(_companyCode);
        // Direct mode: the change log and time register are database table objects, so a reset must empty their rows (they cannot be swapped for empty in-memory tables, otherwise the old rows in the database would still be there).
        var dbLog = M?.ChangeLog as Tables.IDbBacked is not null ? M!.ChangeLog : null;
        var dbTime = M?.TimeRegister as Tables.IDbBacked is not null ? M!.TimeRegister : null;
        var old = M;
        M = def.Basic();
        M.KeepDbTables(old);
        if (dbLog != null) { dbLog.ReplaceAll([]); M.ChangeLog = dbLog; }
        if (dbTime != null) { dbTime.ReplaceAll([]); M.TimeRegister = dbTime; }
        M.Company = def.Info();
        M.WriteSetupDefaults();
        def.Setups?.Invoke(M);
        using var _ = Money.Scope(M.Company.AmountDecimals);
        Docs.ReplaceAll([]); Entries.ReplaceAll([]); Registers.ReplaceAll([]); Iles.ReplaceAll([]); Values.ReplaceAll([]); _apps.Clear(); _appsStale = false; _appsReorder = false;
        ClosedMonths.Clear();
        _seq.Clear(); _byItem.Clear(); _lazyIles = false; _lastTxn = 0; _version++;
        Views.Clear(); Analyses.Clear();
        VatEntries.ReplaceAll([]); VatPeriods.ReplaceAll([]); VatReturns.ReplaceAll([]); WhtEntries.ReplaceAll([]);
        CvEntries.ReplaceAll([]); DtlEntries.ReplaceAll([]); BankEntries.ReplaceAll([]); BankRecs.ReplaceAll([]); Reminders.ReplaceAll([]); FinChargeMemos.ReplaceAll([]); ExchAdjRegisters.ReplaceAll([]);
        _undo.Clear();
        ResetFeatures();
        _id = 1;
        AllowFrom = def.AllowFrom;
        AllowTo = def.AllowTo;
        if (!empty) def.Seed(this);
    }

}
