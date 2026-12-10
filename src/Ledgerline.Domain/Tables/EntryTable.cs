using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// The filter of the G/L entry list page (account, document no., date, department, project, source code, reason code); null = no limit.
public sealed record EntryQuery(int? AccountId = null, string? DocNo = null, DateTime? From = null, DateTime? To = null,
    string? Dept = null, string? Project = null, string? SourceCode = null, string? ReasonCode = null, IReadOnlyCollection<int>? AccountIds = null);

/// G/L entry table (G/L Entry). No = position.
public interface IEntryTable : IAppendTable<GlEntry>
{
    /// The entries of one document (system id), ordered by No.
    IReadOnlyList<GlEntry> OfDoc(int docId);
    /// Fetch a page sorted by one column ("no" / "date" / "docId" / "accountId" / "transactionNo" / "registerNo"; equal values by append order) (used for the first page of a dataset query).
    /// A column not supported, or the in-memory implementation: returns null and the caller goes through the whole table. Total = Count.
    IReadOnlyList<GlEntry>? PageOf(string field, bool desc, int skip, int take);
    /// The entries of a document number (including reversals and preview documents), ordered by No; the number is compared case-insensitively and with no other variation.
    IReadOnlyList<GlEntry> OfDocNo(string docNo);
    /// The entries of the same posting (Transaction).
    IReadOnlyList<GlEntry> OfTransaction(int transactionNo);
    /// The entries with the same register number (RegisterNo).
    IReadOnlyList<GlEntry> OfRegisterNo(int registerNo);
    /// Entries whose No is in [fromNo, toNo] (the From..To of the register).
    IReadOnlyList<GlEntry> RangeByNo(int fromNo, int toNo);
    /// The entries of an account, the date may be limited (both ends included), ordered by No.
    IReadOnlyList<GlEntry> OfAccount(int accountId, DateTime? from = null, DateTime? to = null);
    /// Entries dated within [from, to] (null = no limit), year-end closing entries may be excluded.
    IReadOnlyList<GlEntry> Between(DateTime? from, DateTime? to, bool withClosing = true);
    /// List page: fetch rows by the filter (ordered by No), skip/take paging (take null = to the end).
    IReadOnlyList<GlEntry> Filter(EntryQuery f, int skip = 0, int? take = null);
    /// The number of rows that meet the filter.
    int CountOf(EntryQuery f);
    /// Entries without a document (DocId = 0), ordered by No descending.
    IReadOnlyList<GlEntry> WithoutDoc();
    /// The system ids of documents (DocId != 0) whose entries are all reversed (used to hide reversal pairs).
    HashSet<int> FullyReversedDocs();
    /// The way a document number (case-insensitive) was written the first time it appears in entries; none = null.
    string? FindDocNo(string docNo);
    bool AnyOnAccount(int accountId);
    bool AnyClosing(int year);
    bool AnyClosingOn(DateTime date);
    /// Whether the same posting has entries of other documents.
    bool AnyOtherDocInTransaction(int transactionNo, int docId);
    /// The balance of an account up to a day (debit - credit); asOf = null no date limit.
    decimal Balance(int accountId, DateTime? asOf = null);
    /// The balance of each account up to a day (debit - credit).
    Dictionary<int, decimal> BalancesAsOf(DateTime asOf);
    /// The debit and credit turnover of each account within [from, to] (a red-ink correction reduces the side it is on).
    (Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit) TurnoverByAccount(DateTime from, DateTime to, bool withClosing);
    /// The net turnover of each account within [from, to] (debit - credit).
    Dictionary<int, decimal> NetByAccount(DateTime from, DateTime to, bool withClosing);
    /// The debit and credit totals of all entries.
    (decimal Debit, decimal Credit) Totals();
    /// The latest date among entries; no entries = null.
    DateTime? MaxDate();
    /// The earliest date among entries; no entries = null.
    DateTime? MinDate();
    /// The departments, projects (non-empty, distinct) and years that appear on entries.
    IReadOnlyList<string> DistinctDepts();
    IReadOnlyList<string> DistinctProjects();
    IReadOnlyList<int> DistinctYears();
    int MaxTransactionNo();
    int CountOfSourceOrReason(string code, bool reason);
}

/// In-memory implementation: one List, position = number. Queries filter in memory (as fast or slow as before), and the interface shape is what the database implementation has to write as SQL.
public sealed class MemEntryTable : IEntryTable
{
    public IReadOnlyList<GlEntry>? PageOf(string field, bool desc, int skip, int take) => null;
    readonly List<GlEntry> _rows = new();
    public int Count => _rows.Count;
    public void Add(GlEntry row) => _rows.Add(row);
    public GlEntry? Find(int no) => no >= 1 && no <= _rows.Count ? _rows[no - 1] : null;
    public GlEntry? Last() => _rows.Count == 0 ? null : _rows[^1];
    public IEnumerable<GlEntry> ScanAll() => _rows;
    public void ReplaceAll(IEnumerable<GlEntry> rows) { _rows.Clear(); _rows.AddRange(rows); }
    public void TrimTo(int count) { while (_rows.Count > count) _rows.RemoveAt(_rows.Count - 1); }

    public IReadOnlyList<GlEntry> OfDoc(int docId) => _rows.Where(e => e.DocId.Value == docId).ToList();
    public IReadOnlyList<GlEntry> OfDocNo(string docNo) => _rows.Where(e => e.DocNo == docNo).ToList();
    public IReadOnlyList<GlEntry> OfTransaction(int transactionNo) => _rows.Where(e => e.TransactionNo == transactionNo).ToList();
    public IReadOnlyList<GlEntry> OfRegisterNo(int registerNo) => _rows.Where(e => e.RegisterNo == registerNo).ToList();
    public IReadOnlyList<GlEntry> RangeByNo(int fromNo, int toNo) =>
        _rows.Skip(Math.Max(0, fromNo - 1)).Take(Math.Max(0, toNo - fromNo + 1)).ToList();
    public IReadOnlyList<GlEntry> After(int count) => _rows.Skip(count).ToList();
    public IReadOnlyList<GlEntry> OfAccount(int accountId, DateTime? from = null, DateTime? to = null) =>
        _rows.Where(e => e.AccountId.Value == accountId && (from == null || e.Date >= from) && (to == null || e.Date <= to)).ToList();
    public IReadOnlyList<GlEntry> Between(DateTime? from, DateTime? to, bool withClosing = true) =>
        _rows.Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to) && (withClosing || !e.Closing)).ToList();

    static bool Match(GlEntry e, EntryQuery f) =>
        (f.AccountId == null || e.AccountId.Value == f.AccountId) && (f.AccountIds == null || f.AccountIds.Contains(e.AccountId.Value)) && (f.DocNo == null || e.DocNo == f.DocNo)
        && (f.From == null || e.Date >= f.From) && (f.To == null || e.Date <= f.To)
        && (f.Dept == null || e.Dept == f.Dept) && (f.Project == null || e.Project == f.Project)
        && (f.SourceCode == null || e.SourceCode == f.SourceCode) && (f.ReasonCode == null || e.ReasonCode == f.ReasonCode);
    public IReadOnlyList<GlEntry> Filter(EntryQuery f, int skip = 0, int? take = null)
    {
        var q = _rows.Where(e => Match(e, f)).Skip(skip);
        return (take is { } n ? q.Take(n) : q).ToList();
    }
    public int CountOf(EntryQuery f) => _rows.Count(e => Match(e, f));
    public IReadOnlyList<GlEntry> WithoutDoc() => _rows.Where(e => e.DocId == 0).Reverse().ToList();

    public HashSet<int> FullyReversedDocs() =>
        _rows.Where(e => e.DocId != 0).GroupBy(e => e.DocId).Where(g => g.All(e => e.Reversed)).Select(g => g.Key.Value).ToHashSet();
    public string? FindDocNo(string docNo) => _rows.FirstOrDefault(e => e.DocNo.Equals(docNo, StringComparison.OrdinalIgnoreCase))?.DocNo;
    public bool AnyOnAccount(int accountId) => _rows.Any(e => e.AccountId.Value == accountId);
    public bool AnyClosing(int year) => _rows.Any(e => e.Closing && e.Date.Year == year);
    public bool AnyClosingOn(DateTime date) => _rows.Any(e => e.Closing && e.Date == date);
    public bool AnyOtherDocInTransaction(int transactionNo, int docId) => _rows.Any(e => e.TransactionNo == transactionNo && e.DocId.Value != docId);
    public decimal Balance(int accountId, DateTime? asOf = null) =>
        _rows.Where(e => e.AccountId.Value == accountId && (asOf == null || e.Date <= asOf)).Sum(e => e.Debit - e.Credit);
    public Dictionary<int, decimal> BalancesAsOf(DateTime asOf) =>
        _rows.Where(e => e.Date <= asOf).GroupBy(e => e.AccountId.Value).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit));
    public (Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit) TurnoverByAccount(DateTime from, DateTime to, bool withClosing)
    {
        var es = _rows.Where(e => e.Date >= from && e.Date <= to && (withClosing || !e.Closing)).GroupBy(e => e.AccountId.Value).ToList();
        return (es.ToDictionary(g => g.Key, g => g.Sum(e => e.Debit)), es.ToDictionary(g => g.Key, g => g.Sum(e => e.Credit)));
    }
    public Dictionary<int, decimal> NetByAccount(DateTime from, DateTime to, bool withClosing) =>
        _rows.Where(e => e.Date >= from && e.Date <= to && (withClosing || !e.Closing)).GroupBy(e => e.AccountId.Value)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit));
    public (decimal Debit, decimal Credit) Totals() => (_rows.Sum(e => e.Debit), _rows.Sum(e => e.Credit));
    public DateTime? MaxDate() => _rows.Count == 0 ? null : _rows.Max(e => e.Date);
    public DateTime? MinDate() => _rows.Count == 0 ? null : _rows.Min(e => e.Date);
    public IReadOnlyList<string> DistinctDepts() => _rows.Select(e => e.Dept).OfType<string>().Distinct().ToList();
    public IReadOnlyList<string> DistinctProjects() => _rows.Select(e => e.Project).OfType<string>().Distinct().ToList();
    public IReadOnlyList<int> DistinctYears() => _rows.Select(e => e.Date.Year).Distinct().ToList();
    public int MaxTransactionNo() => _rows.Select(e => e.TransactionNo).DefaultIfEmpty(0).Max();
    public int CountOfSourceOrReason(string code, bool reason) => _rows.Count(e => (reason ? e.ReasonCode : e.SourceCode) == code);
}
