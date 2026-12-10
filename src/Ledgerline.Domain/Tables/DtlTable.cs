using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Detailed ledger entries (Detailed Cust. / Vend. Ledger Entry). No = position (customers and vendors share one number).
public interface IDtlTable : IAppendTable<DtlEntry>
{
    DtlEntry Get(int no);
    IReadOnlyList<DtlEntry> OfSide(CvSide side);
    /// The detailed entries of one application (ApplicationNo) on one side.
    IReadOnlyList<DtlEntry> OfApplication(CvSide side, int applicationNo);
    int CountOfParty(CvSide side, int contactId);
    /// The next application number (largest application number + 1).
    int NextApplicationNo();
    bool AnyOfApplication(int applicationNo);
    /// The applications now in effect on an entry: counterpart entry no. -> total amount (not including those undone, and not those whose counterpart number is 0).
    Dictionary<int, decimal> LiveApplications(CvSide side, int entryNo);
    /// All detailed entries of one entry, ordered by No.
    List<DtlEntry> OfEntry(CvSide side, int entryNo);
    /// All detailed entries of these entries (one statement), ordered by No.
    List<DtlEntry> OfEntries(CvSide side, ICollection<int> entryNos);
}

public sealed class MemDtlTable : MemAppendTable<DtlEntry>, IDtlTable
{
    // The in-memory implementation builds an index by entry in append order (rebuilt when the number of rows gets smaller).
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
