using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 一方未结分录的汇总：未结金额（本位币，带符号）、逾期笔数、逾期金额（带符号）。
public sealed record CvOpenStats(decimal OpenAmount, int OverdueCount, decimal OverdueAmount);

/// 客户 / 供应商分类账分录（Cust. / Vend. Ledger Entry）。No 在每一方（客户 / 供应商）内各自从 1 编号，不是位置。
public interface ICvTable : IAppendable
{
    void Add(CvEntry row);
    /// 某一方、某号的分录；没有返回 null。
    CvEntry? Find(CvSide side, int no);
    /// 这一方下一条的 No。
    int NextNo(CvSide side);
    /// 标记点之后追加的行（试过账用）。
    IReadOnlyList<CvEntry> After(int count);
    /// 整表扫描。调用处要在报告里记为「剩余整表扫描」。
    IEnumerable<CvEntry> ScanAll();
    void ReplaceAll(IEnumerable<CvEntry> rows);
    IReadOnlyList<CvEntry> OfSide(CvSide side);
    /// 某单据（系统号 + 单号）的分录，可限一方。
    IReadOnlyList<CvEntry> OfDoc(int docId, string docNo, CvSide? side = null);
    /// 某往来方的分录。
    IReadOnlyList<CvEntry> OfParty(CvSide side, int contactId);
    IReadOnlyList<CvEntry> OfTransactions(HashSet<int> transactionNos);
    /// 某币种、某一方未结清的分录数。
    int CountOpen(string currency, CvSide side);
    /// 日期不晚于 key、这一方被选中、币种在 currencies 里（null = 不限）的分录，按方、号排。（汇率重估）
    IReadOnlyList<CvEntry> UpTo(DateTime key, bool customers, bool vendors, ICollection<string>? currencies);
    /// 这一方未结（Open、未冲销）分录的本位币余额合计，以及逾期的（客户：余额 > 0，供应商：余额 < 0，到期日早于 today）笔数和余额合计。
    CvOpenStats OpenStats(CvSide side, DateTime today);
    /// 未结、未冲销、还有余额（Remaining ≠ 0）的分录，可限单据类型（不给 = 不限）；按追加顺序。
    IReadOnlyList<CvEntry> OpenWithBalance(params CvDocType[] docTypes);
    /// 某单据（系统号）在这一方的分录。
    IReadOnlyList<CvEntry> OfDocId(int docId, CvSide side);
    /// 这些单据（系统号）的未结分录的余额合计。
    decimal OpenRemainingOfDocs(ICollection<int> docIds);
    /// 未结分录上出现过的币种（去重；本位币 = ""）。
    IReadOnlyList<string> OpenCurrencies();
}

public sealed class MemCvTable : ICvTable
{
    readonly List<CvEntry> _rows = new();
    public int Count => _rows.Count;
    public void TrimTo(int count) { while (_rows.Count > count) _rows.RemoveAt(_rows.Count - 1); }
    public void Add(CvEntry row) => _rows.Add(row);
    public CvEntry? Find(CvSide side, int no) => _rows.FirstOrDefault(e => e.Side == side && e.No == no);
    public int NextNo(CvSide side) => _rows.Count(x => x.Side == side) + 1;
    public IReadOnlyList<CvEntry> After(int count) => _rows.Skip(count).ToList();
    public IEnumerable<CvEntry> ScanAll() => _rows;
    public void ReplaceAll(IEnumerable<CvEntry> rows) { _rows.Clear(); _rows.AddRange(rows); }
    public IReadOnlyList<CvEntry> OfSide(CvSide side) => _rows.Where(e => e.Side == side).ToList();
    public IReadOnlyList<CvEntry> OfDoc(int docId, string docNo, CvSide? side = null) =>
        _rows.Where(e => e.DocId == docId && e.DocNo == docNo && (side == null || e.Side == side)).ToList();
    public IReadOnlyList<CvEntry> OfParty(CvSide side, int contactId) => _rows.Where(e => e.Side == side && e.ContactId == contactId).ToList();
    public IReadOnlyList<CvEntry> OfTransactions(HashSet<int> transactionNos) => _rows.Where(e => transactionNos.Contains(e.TransactionNo)).ToList();
    public int CountOpen(string currency, CvSide side) => _rows.Count(e => e.Currency == currency && e.Open && e.Side == side);
    public CvOpenStats OpenStats(CvSide side, DateTime today)
    {
        var open = _rows.Where(e => e.Side == side && e.Open && !e.Reversed).ToList();
        var late = open.Where(e => (side == CvSide.Customer ? e.RemainingLcy > 0m : e.RemainingLcy < 0m) && e.DueDate < today).ToList();
        return new CvOpenStats(open.Sum(e => e.RemainingLcy), late.Count, late.Sum(e => e.RemainingLcy));
    }
    public IReadOnlyList<CvEntry> OpenWithBalance(params CvDocType[] docTypes) =>
        _rows.Where(e => e.Open && !e.Reversed && e.Remaining != 0m && (docTypes.Length == 0 || docTypes.Contains(e.DocType))).ToList();
    public IReadOnlyList<CvEntry> OfDocId(int docId, CvSide side) => _rows.Where(e => e.DocId == docId && e.Side == side).ToList();
    public decimal OpenRemainingOfDocs(ICollection<int> docIds) => _rows.Where(e => docIds.Contains(e.DocId) && e.Open).Sum(e => e.Remaining);
    public IReadOnlyList<string> OpenCurrencies() => _rows.Where(e => e.Open).Select(e => e.Currency ?? "").Distinct().ToList();
    public IReadOnlyList<CvEntry> UpTo(DateTime key, bool customers, bool vendors, ICollection<string>? currencies) =>
        _rows.Where(e => e.Date <= key && (e.Side == CvSide.Customer ? customers : vendors) && (currencies == null || currencies.Contains(e.Currency)))
            .OrderBy(e => e.Side).ThenBy(e => e.No).ToList();
}

/// 一个往来方的统计（卡片侧栏数字，本位币，截至某天）；字段同 GlBook.CvStats。
public sealed record CvPartyStats(decimal Balance, decimal BalanceDue, decimal InvoicedThisYear, decimal PaidThisYear, DateTime? LastPayment,
    decimal LastPaymentAmount, int OpenInvoices, int OverdueInvoices, decimal DiscountsThisYear);

/// 往来方统计的批量取法（数据库实现一条 SQL 汇总全部往来方；内存实现没有，调用方一个个算）。
public interface ICvPartyStats
{
    /// 这一方各往来方截至 asOf 的统计（contactIds 为 null = 全部）；没有分录的往来方不在结果里。
    Dictionary<int, CvPartyStats> PartyStats(CvSide side, DateTime asOf, ICollection<int>? contactIds);
}

/// 某一天的未清分录（账龄用）：数据库实现两条 SQL（明细分录按分录汇总 + 取这些分录），内存实现没有，调用方一条条算。
public interface ICvOpenAt
{
    /// 日期不晚于 asOf、截至 asOf 明细分录合计（原币）不为零的分录，按追加顺序，带这一天的余额（原币、本位币）。
    List<(CvEntry Entry, decimal Rem, decimal RemLcy)> OpenAt(CvSide side, DateTime asOf);
}
