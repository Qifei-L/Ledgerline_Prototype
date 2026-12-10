using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// VAT Entry. No = position.
public interface IVatTable : IAppendTable<VatEntry>
{
    VatEntry Get(int no);
    IReadOnlyList<VatEntry> OfDoc(int docId, string docNo);
    IReadOnlyList<VatEntry> OfDocNo(string docNo);
    int CountOfDocNo(string docNo, DateTime? postingDate = null);
    /// The entries of the same posting (Transaction).
    IReadOnlyList<VatEntry> OfTransaction(int transactionNo);
    IReadOnlyList<VatEntry> OfTransactions(HashSet<int> transactionNos);
    /// The entries produced by one payment / receipt application (CvApplicationNo).
    IReadOnlyList<VatEntry> OfCvApplication(int applicationNo);
    /// The entries closed by one settlement entry (not including itself).
    IReadOnlyList<VatEntry> ClosedBy(int no);
    /// Tax date within [from, to] (null = no limit).
    IReadOnlyList<VatEntry> VatDateBetween(DateTime? from, DateTime? to);
    int CountOfTax(int taxId);
}

public sealed class MemVatTable : MemAppendTable<VatEntry>, IVatTable
{
    public IReadOnlyList<VatEntry> OfDoc(int docId, string docNo) => Rows.Where(v => v.DocId == docId && v.DocNo == docNo).ToList();
    public IReadOnlyList<VatEntry> OfDocNo(string docNo) => Rows.Where(v => v.DocNo == docNo).ToList();
    public int CountOfDocNo(string docNo, DateTime? postingDate = null) => Rows.Count(v => v.DocNo == docNo && (postingDate == null || v.PostingDate == postingDate));
    public IReadOnlyList<VatEntry> OfTransaction(int transactionNo) => Rows.Where(v => v.TransactionNo == transactionNo).ToList();
    public IReadOnlyList<VatEntry> OfTransactions(HashSet<int> transactionNos) => Rows.Where(v => transactionNos.Contains(v.TransactionNo)).ToList();
    public IReadOnlyList<VatEntry> OfCvApplication(int applicationNo) => Rows.Where(v => v.CvApplicationNo == applicationNo).ToList();
    public IReadOnlyList<VatEntry> ClosedBy(int no) => Rows.Where(o => o.ClosedByNo == no && o.No != no).ToList();
    public IReadOnlyList<VatEntry> VatDateBetween(DateTime? from, DateTime? to) => Rows.Where(v => (from == null || v.VatDate >= from) && (to == null || v.VatDate <= to)).ToList();
    public int CountOfTax(int taxId) => Rows.Count(e => e.TaxId == taxId);
}
