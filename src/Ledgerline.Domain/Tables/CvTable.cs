using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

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
    public IReadOnlyList<CvEntry> UpTo(DateTime key, bool customers, bool vendors, ICollection<string>? currencies) =>
        _rows.Where(e => e.Date <= key && (e.Side == CvSide.Customer ? customers : vendors) && (currencies == null || currencies.Contains(e.Currency)))
            .OrderBy(e => e.Side).ThenBy(e => e.No).ToList();
}
