namespace Ledgerline.Domain.GeneralLedger;

/// One counterpart of a customer / vendor ledger entry's live applications: the other entry and the amount applied
/// between them (positive, in the entries' currency; unapplied applications are left out).
public record AppliedPart(CvEntry Other, decimal Amount);

// Read-only lookups for showing "what was applied to what" in lists: built in one pass over the detailed entries and
// kept until an entry or a detailed entry is added (an unapplication appends, so the counts change too).
public partial class GlBook
{
    sealed record AppliedIndex(int Version, int CvCount, int DtlCount, Dictionary<(CvSide, int), CvEntry> ByNo,
        Dictionary<(CvSide, int), List<AppliedPart>> Parts, Dictionary<int, List<CvEntry>> ByTxn);

    AppliedIndex? _applied;

    AppliedIndex Applied()
    {
        var idx = _applied;
        if (idx != null && idx.Version == _version && idx.CvCount == CvEntries.Count && idx.DtlCount == DtlEntries.Count) return idx;
        // 1. Entries by number and by transaction.
        var byNo = new Dictionary<(CvSide, int), CvEntry>();
        var byTxn = new Dictionary<int, List<CvEntry>>();
        foreach (var e in CvEntries.ScanAll())
        {
            byNo[(e.Side, e.No)] = e;
            if (!byTxn.TryGetValue(e.TransactionNo, out var l)) byTxn[e.TransactionNo] = l = new();
            l.Add(e);
        }
        // 2. Live application amounts per entry and counterpart.
        var sums = new Dictionary<(CvSide, int), Dictionary<int, decimal>>();
        foreach (var x in DtlEntries.ScanAll())
        {
            if (x.Type != DtlType.Application || x.Unapplied || x.AppliedEntryNo == 0) continue;
            if (!sums.TryGetValue((x.Side, x.EntryNo), out var m)) sums[(x.Side, x.EntryNo)] = m = new();
            m[x.AppliedEntryNo] = m.GetValueOrDefault(x.AppliedEntryNo) + x.Amount;
        }
        // 3. Counterparts oldest first.
        var parts = new Dictionary<(CvSide, int), List<AppliedPart>>();
        foreach (var (key, m) in sums)
            parts[key] = m.Where(p => p.Value != 0 && byNo.ContainsKey((key.Item1, p.Key)))
                .Select(p => new AppliedPart(byNo[(key.Item1, p.Key)], Math.Abs(p.Value)))
                .OrderBy(p => p.Other.Date).ThenBy(p => p.Other.No).ToList();
        idx = new AppliedIndex(_version, CvEntries.Count, DtlEntries.Count, byNo, parts, byTxn);
        _applied = idx;
        return idx;
    }

    /// The entries this entry is applied to (a payment: the invoices it paid; an invoice: the payments that paid it).
    public IReadOnlyList<AppliedPart> AppliedOf(CvEntry e) => Applied().Parts.GetValueOrDefault((e.Side, e.No)) ?? [];

    /// A customer / vendor ledger entry by number, or null.
    public CvEntry? CvOrNull(CvSide side, int no) => Applied().ByNo.GetValueOrDefault((side, no));

    /// The customer / vendor ledger entries a bank entry was posted with (same transaction and document).
    public IReadOnlyList<CvEntry> CvOfBank(BankEntry b) =>
        b.TransactionNo == 0 ? [] : (Applied().ByTxn.GetValueOrDefault(b.TransactionNo) ?? []).Where(e => e.DocNo == b.DocNo).ToList();
}
