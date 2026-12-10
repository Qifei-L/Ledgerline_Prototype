using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 明细分类账分录（Detailed Cust. / Vend. Ledger Entry）。No = 位置（客户、供应商共用一个号）。
public interface IDtlTable : IAppendTable<DtlEntry>
{
    DtlEntry Get(int no);
    IReadOnlyList<DtlEntry> OfSide(CvSide side);
    /// 某一方某次核销（ApplicationNo）的明细分录。
    IReadOnlyList<DtlEntry> OfApplication(CvSide side, int applicationNo);
    int CountOfParty(CvSide side, int contactId);
    /// 下一个核销号（最大核销号 + 1）。
    int NextApplicationNo();
    bool AnyOfApplication(int applicationNo);
    /// 某条分录现在有效的核销：对方分录号 → 金额合计（不含已撤销的，不含对方号为 0 的）。
    Dictionary<int, decimal> LiveApplications(CvSide side, int entryNo);
    /// 某条分录的全部明细分录，按 No 排。
    List<DtlEntry> OfEntry(CvSide side, int entryNo);
    /// 这些分录的全部明细分录（一条语句），按 No 排。
    List<DtlEntry> OfEntries(CvSide side, ICollection<int> entryNos);
}

public sealed class MemDtlTable : MemAppendTable<DtlEntry>, IDtlTable
{
    // 内存实现按追加顺序建一个按分录的索引（行数变少时重建）。
    Dictionary<(CvSide, int), List<DtlEntry>>? _idx;
    int _idxCount;
    public override void ReplaceAll(IEnumerable<DtlEntry> rows) { _idx = null; base.ReplaceAll(rows); }
    public override void TrimTo(int count) { _idx = null; base.TrimTo(count); }
    public List<DtlEntry> OfEntry(CvSide side, int entryNo)
    {
        if (_idx == null || _idxCount > Rows.Count) { _idx = new(); _idxCount = 0; }
        for (; _idxCount < Rows.Count; _idxCount++)
        {
            var x = Rows[_idxCount];
            if (!_idx.TryGetValue((x.Side, x.EntryNo), out var l)) _idx[(x.Side, x.EntryNo)] = l = new();
            l.Add(x);
        }
        return _idx.GetValueOrDefault((side, entryNo)) ?? [];
    }
    public List<DtlEntry> OfEntries(CvSide side, ICollection<int> entryNos) => entryNos.SelectMany(n => OfEntry(side, n)).OrderBy(x => x.No).ToList();
    public IReadOnlyList<DtlEntry> OfSide(CvSide side) => Rows.Where(x => x.Side == side).ToList();
    public IReadOnlyList<DtlEntry> OfApplication(CvSide side, int applicationNo) => Rows.Where(x => x.Side == side && x.ApplicationNo == applicationNo).ToList();
    public int CountOfParty(CvSide side, int contactId) => Rows.Count(d => d.Side == side && d.ContactId == contactId);
    public int NextApplicationNo() => Rows.Select(x => x.ApplicationNo).DefaultIfEmpty(0).Max() + 1;
    public bool AnyOfApplication(int applicationNo) => Rows.Any(x => x.ApplicationNo == applicationNo);
    public Dictionary<int, decimal> LiveApplications(CvSide side, int entryNo)
    {
        var m = new Dictionary<int, decimal>();
        foreach (var x in Rows)
            if (x.Side == side && x.EntryNo == entryNo && x.Type == DtlType.Application && !x.Unapplied && x.AppliedEntryNo != 0)
                m[x.AppliedEntryNo] = m.GetValueOrDefault(x.AppliedEntryNo) + x.Amount;
        return m;
    }
}
