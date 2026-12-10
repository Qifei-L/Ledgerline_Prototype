using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 预提所得税分录（Withholding Entry）。No = 位置。
public interface IWhtTable : IAppendTable<WhtEntry>
{
    IReadOnlyList<WhtEntry> OfDocNo(string docNo);
    /// 某张发票、某个税种、某一段（RepIndex）已记的预提。
    IReadOnlyList<WhtEntry> OfInvoice(string invoiceNo, int taxId, int repIndex);
    IReadOnlyList<WhtEntry> OfTransactions(HashSet<int> transactionNos);
    /// 同一次过账、某税种最后一条。
    WhtEntry? LastOfTransaction(int transactionNo, int taxId);
    /// 日期在 [from, to]（含两端）的分录，可限申报表。
    IReadOnlyList<WhtEntry> Between(DateTime from, DateTime to, string? form = null);
    /// 某申报表某年月已经用了多少个采购证书号。
    int PurchaseCertificateCount(string returnForm, int year, int month);
    int CountOfTax(int taxId);
    DateTime? MaxDate();
}

public sealed class MemWhtTable : MemAppendTable<WhtEntry>, IWhtTable
{
    public IReadOnlyList<WhtEntry> OfDocNo(string docNo) => Rows.Where(w => w.DocNo == docNo).ToList();
    public IReadOnlyList<WhtEntry> OfInvoice(string invoiceNo, int taxId, int repIndex) =>
        Rows.Where(x => x.InvoiceNo == invoiceNo && x.TaxId == taxId && x.RepIndex == repIndex).ToList();
    public IReadOnlyList<WhtEntry> OfTransactions(HashSet<int> transactionNos) => Rows.Where(w => transactionNos.Contains(w.TransactionNo)).ToList();
    public WhtEntry? LastOfTransaction(int transactionNo, int taxId) => Rows.LastOrDefault(x => x.TransactionNo == transactionNo && x.TaxId == taxId);
    public IReadOnlyList<WhtEntry> Between(DateTime from, DateTime to, string? form = null) =>
        Rows.Where(w => w.Date >= from && w.Date <= to && (string.IsNullOrEmpty(form) || w.ReturnForm == form)).ToList();
    public int PurchaseCertificateCount(string returnForm, int year, int month) =>
        Rows.Where(x => x.Type == WhtEntryType.Purchase && x.ReturnForm == returnForm && x.Date.Year == year && x.Date.Month == month).Select(x => x.CertificateNo).Distinct().Count();
    public int CountOfTax(int taxId) => Rows.Count(e => e.TaxId == taxId);
    public DateTime? MaxDate() => Rows.Select(w => (DateTime?)w.Date).Max();
}
