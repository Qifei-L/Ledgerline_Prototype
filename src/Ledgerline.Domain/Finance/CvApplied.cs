namespace Ledgerline.Domain.GeneralLedger;

/// One counterpart of a customer / vendor ledger entry's live applications: the other entry and the amount applied
/// between them (positive, in the entries' currency; unapplied applications are left out).
public record AppliedPart(CvEntry Other, decimal Amount);

// Read-only lookups for showing "what was applied to what" in lists: each call asks the tables for just that entry
// (detailed entries of the entry, then the counterparts by number), so nothing scans a whole ledger.
public partial class GlBook
{
    /// The entries this entry is applied to (a payment: the invoices it paid; an invoice: the payments that paid it).
    public IReadOnlyList<AppliedPart> AppliedOf(CvEntry e) =>
        DtlEntries.LiveApplications(e.Side, e.No)
            .Where(p => p.Value != 0 && CvEntries.Find(e.Side, p.Key) != null)
            .Select(p => new AppliedPart(CvEntries.Find(e.Side, p.Key)!, Math.Abs(p.Value)))
            .OrderBy(p => p.Other.Date).ThenBy(p => p.Other.No).ToList();

    /// A customer / vendor ledger entry by number, or null.
    public CvEntry? CvOrNull(CvSide side, int no) => CvEntries.Find(side, no);

    /// The customer / vendor ledger entries a bank entry was posted with (same transaction and document).
    public IReadOnlyList<CvEntry> CvOfBank(BankEntry b) =>
        b.TransactionNo == 0 ? [] : CvEntries.OfTransactions([b.TransactionNo]).Where(e => e.DocNo == b.DocNo).ToList();
}
