using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 总账分录列表页的筛选（账户、单号、日期、部门、项目、来源代码、原因代码）；null = 不限。
public sealed record EntryQuery(int? AccountId = null, string? DocNo = null, DateTime? From = null, DateTime? To = null,
    string? Dept = null, string? Project = null, string? SourceCode = null, string? ReasonCode = null, IReadOnlyCollection<int>? AccountIds = null);

/// 总账分录表（G/L Entry）。No = 位置。
public interface IEntryTable : IAppendTable<GlEntry>
{
    /// 某一单据（系统号）下的分录，按 No 排。
    IReadOnlyList<GlEntry> OfDoc(int docId);
    /// 按一列排序（"no" / "date" / "docId" / "accountId" / "transactionNo" / "registerNo"；同值按追加顺序）取一页（数据集查询的第一页用）。
    /// 不支持这一列、或内存实现：返回 null，调用方走整表。总数 = Count。
    IReadOnlyList<GlEntry>? PageOf(string field, bool desc, int skip, int take);
    /// 某个单号（含冲销、预览单据）下的分录，按 No 排；单号不分大小写以外的变形。
    IReadOnlyList<GlEntry> OfDocNo(string docNo);
    /// 同一次过账（Transaction）的分录。
    IReadOnlyList<GlEntry> OfTransaction(int transactionNo);
    /// 登记簿号（RegisterNo）相同的分录。
    IReadOnlyList<GlEntry> OfRegisterNo(int registerNo);
    /// No 在 [fromNo, toNo] 的分录（登记簿的 From..To）。
    IReadOnlyList<GlEntry> RangeByNo(int fromNo, int toNo);
    /// 某科目的分录，可限日期（含两端），按 No 排。
    IReadOnlyList<GlEntry> OfAccount(int accountId, DateTime? from = null, DateTime? to = null);
    /// 日期在 [from, to] 的分录（null = 不限），可排除年结分录。
    IReadOnlyList<GlEntry> Between(DateTime? from, DateTime? to, bool withClosing = true);
    /// 列表页：按筛选取行（按 No 排），skip/take 分页（take 为 null = 到底）。
    IReadOnlyList<GlEntry> Filter(EntryQuery f, int skip = 0, int? take = null);
    /// 满足筛选的行数。
    int CountOf(EntryQuery f);
    /// 没有单据的分录（DocId = 0），按 No 倒序。
    IReadOnlyList<GlEntry> WithoutDoc();
    /// 单据（DocId != 0）的分录全部已冲销的单据系统号（冲销成对隐藏用）。
    HashSet<int> FullyReversedDocs();
    /// 单号（不分大小写）第一次出现在分录里的写法；没有 = null。
    string? FindDocNo(string docNo);
    bool AnyOnAccount(int accountId);
    bool AnyClosing(int year);
    bool AnyClosingOn(DateTime date);
    /// 同一次过账里有没有别的单据的分录。
    bool AnyOtherDocInTransaction(int transactionNo, int docId);
    /// 某科目到某日的余额（借 - 贷）；asOf = null 不限日期。
    decimal Balance(int accountId, DateTime? asOf = null);
    /// 各科目到某日的余额（借 - 贷）。
    Dictionary<int, decimal> BalancesAsOf(DateTime asOf);
    /// [from, to] 内每个科目的借方、贷方发生额（红字更正减它所在的那一方）。
    (Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit) TurnoverByAccount(DateTime from, DateTime to, bool withClosing);
    /// [from, to] 内每个科目的净发生额（借 - 贷）。
    Dictionary<int, decimal> NetByAccount(DateTime from, DateTime to, bool withClosing);
    /// 全部分录的借方、贷方合计。
    (decimal Debit, decimal Credit) Totals();
    /// 分录中最晚的日期；没有分录 = null。
    DateTime? MaxDate();
    /// 分录中最早的日期；没有分录 = null。
    DateTime? MinDate();
    /// 分录上出现过的部门、项目（非空、去重）、年份。
    IReadOnlyList<string> DistinctDepts();
    IReadOnlyList<string> DistinctProjects();
    IReadOnlyList<int> DistinctYears();
    int MaxTransactionNo();
    int CountOfSourceOrReason(string code, bool reason);
}

/// 内存实现：一个 List，位置 = 号。查询是在内存里筛（和以前一样快慢），接口形状就是数据库实现要写成 SQL 的那些。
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
