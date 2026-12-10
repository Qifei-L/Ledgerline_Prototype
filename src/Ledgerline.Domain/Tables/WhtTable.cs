using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Withholding Entry. No = position.
public interface IWhtTable : IAppendTable<WhtEntry>
{
    IReadOnlyList<WhtEntry> OfDocNo(string docNo);
    /// The withholding already recorded for one invoice, one tax and one segment (RepIndex).
    IReadOnlyList<WhtEntry> OfInvoice(string invoiceNo, int taxId, int repIndex);
    IReadOnlyList<WhtEntry> OfTransactions(HashSet<int> transactionNos);
    /// The last one of a tax in the same posting.
    WhtEntry? LastOfTransaction(int transactionNo, int taxId);
    /// Entries dated within [from, to] (both ends included), the return may be limited.
    IReadOnlyList<WhtEntry> Between(DateTime from, DateTime to, string? form = null);
    /// How many purchase certificate numbers a return has already used in a year and month.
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
