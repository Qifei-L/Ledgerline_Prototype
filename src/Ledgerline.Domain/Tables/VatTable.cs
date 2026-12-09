using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 增值税分录（VAT Entry）。No = 位置。
public interface IVatTable : IAppendTable<VatEntry>
{
    VatEntry Get(int no);
    IReadOnlyList<VatEntry> OfDoc(int docId, string docNo);
    IReadOnlyList<VatEntry> OfDocNo(string docNo);
    int CountOfDocNo(string docNo, DateTime? postingDate = null);
    /// 同一次过账（Transaction）的分录。
    IReadOnlyList<VatEntry> OfTransaction(int transactionNo);
    IReadOnlyList<VatEntry> OfTransactions(HashSet<int> transactionNos);
    /// 由某次收付款核销（CvApplicationNo）产生的分录。
    IReadOnlyList<VatEntry> OfCvApplication(int applicationNo);
    /// 被某条结算分录关闭的分录（不含它自己）。
    IReadOnlyList<VatEntry> ClosedBy(int no);
    /// 税款日期在 [from, to]（null = 不限）。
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
