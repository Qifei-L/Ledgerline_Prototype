using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// The summary of one party's open entries: open amount (LCY, signed), number overdue, overdue amount (signed).
public sealed record CvOpenStats(decimal OpenAmount, int OverdueCount, decimal OverdueAmount);

/// Customer / vendor ledger entries (Cust. / Vend. Ledger Entry). No is numbered from 1 within each side (customer / vendor), and is not a position.
public interface ICvTable : IAppendable
{
    void Add(CvEntry row);
    /// The entry of one side and number; null if none.
    CvEntry? Find(CvSide side, int no);
    /// The No of the next one on this side.
    int NextNo(CvSide side);
    /// Rows appended after the mark (used by trial posting).
    IReadOnlyList<CvEntry> After(int count);
    /// Full table scan. The caller must record it in the report as "remaining full table scan".
    IEnumerable<CvEntry> ScanAll();
    void ReplaceAll(IEnumerable<CvEntry> rows);
    IReadOnlyList<CvEntry> OfSide(CvSide side);
    /// The entries of a document (system id + number), may be limited to one side.
    IReadOnlyList<CvEntry> OfDoc(int docId, string docNo, CvSide? side = null);
    /// The entries of a party.
    IReadOnlyList<CvEntry> OfParty(CvSide side, int contactId);
    IReadOnlyList<CvEntry> OfTransactions(HashSet<int> transactionNos);
    /// The number of unsettled entries of a currency on one side.
    int CountOpen(string currency, CvSide side);
    /// Entries dated no later than key, of the selected side, with a currency in currencies (null = any), ordered by side and number. (exchange rate revaluation)
    IReadOnlyList<CvEntry> UpTo(DateTime key, bool customers, bool vendors, ICollection<string>? currencies);
    /// The total LCY balance of this side's open (Open, not reversed) entries, and the number and total balance of overdue ones (customer: balance > 0, vendor: balance < 0, due date earlier than today).
    CvOpenStats OpenStats(CvSide side, DateTime today);
    /// Open, not reversed entries that still have a balance (Remaining != 0), the document type may be limited (not given = any); in append order.
    IReadOnlyList<CvEntry> OpenWithBalance(params CvDocType[] docTypes);
    /// The entries of this side for a document (system id).
    IReadOnlyList<CvEntry> OfDocId(int docId, CvSide side);
    /// The total balance of the open entries of these documents (system ids).
    decimal OpenRemainingOfDocs(ICollection<int> docIds);
    /// The currencies that appear on open entries (distinct; local currency = "").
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

/// The statistics of one party (the numbers in the card sidebar, LCY, as of a day); the fields are the same as GlBook.CvStats.
public sealed record CvPartyStats(decimal Balance, decimal BalanceDue, decimal InvoicedThisYear, decimal PaidThisYear, DateTime? LastPayment,
    decimal LastPaymentAmount, int OpenInvoices, int OverdueInvoices, decimal DiscountsThisYear);

/// The batch way to fetch party statistics (the database implementation sums all parties in one SQL; the in-memory one does not have it and the caller works them out one by one).
public interface ICvPartyStats
{
    /// The statistics of this side's parties as of asOf (contactIds null = all); a party with no entries is not in the result.
    Dictionary<int, CvPartyStats> PartyStats(CvSide side, DateTime asOf, ICollection<int>? contactIds);
}

/// The open entries of one day (used for aging): the database implementation uses two SQL statements (detailed entries summed by entry + fetching those entries), the in-memory one does not have it and the caller works them out one by one.
public interface ICvOpenAt
{
    /// Entries dated no later than asOf whose detailed entry total (original currency) as of asOf is not zero, in append order, with that day's balance (original currency, LCY).
    List<(CvEntry Entry, decimal Rem, decimal RemLcy)> OpenAt(CvSide side, DateTime asOf);
}
