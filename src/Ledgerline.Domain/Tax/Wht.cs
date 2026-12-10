using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Withholding Tax now uses the exact same configurable Tax master entity (TaxCategory.Wht)
// and FiscalPosition mapping rules as VAT — zero WHT posting group matrices!
// Any Tax with Category == TaxCategory.Wht on an invoice line is withheld proportionally at payment time.

public enum WhtEntryType { Purchase, Sale }

/// WHT Entry: one per payment, WHT Tax and repartition line; appended, never changed.
public class WhtEntry
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    public string DocNo { get; set; } = "";
    public string InvoiceNo { get; set; } = "";
    public WhtEntryType Type { get; set; }
    public int ContactId { get; set; }
    public string VatRegNo { get; set; } = "";
    public int TaxId { get; set; }
    public string TaxCode { get; set; } = "";
    public string RevenueType { get; set; } = "";
    public string ReturnForm { get; set; } = "";
    public decimal Base { get; set; }
    public decimal Percent { get; set; }
    public decimal Amount { get; set; }
    public int AccountId { get; set; }
    public int RepIndex { get; set; }
    public List<string> Tags { get; set; } = new();
    /// WHT certificate number (e.g. Thai 50 Tawi): numbered per form and month; only on what we withheld.
    public string CertificateNo { get; set; } = "";
    public int TransactionNo { get; set; }
}

public record WhtPaymentReq(string Invoice, DateTime Date, string? Bank = null, decimal? Amount = null, string? DocNo = null);
public record WhtFormLine(string ReturnForm, string RevenueType, decimal Percent, int Count, decimal Base, decimal Amount);

public static class WhtText
{
    public static string Text(this WhtEntryType t) => t == WhtEntryType.Sale ? L.T("Withheld (by customer)") : L.T("Withholding (at payment)");
}

public partial class GlBook
{
    public Ledgerline.Domain.Tables.IWhtTable WhtEntries { get; private set; } = new Ledgerline.Domain.Tables.MemWhtTable();

    static string PayOrigin(GlDoc inv) => $"{(inv.Kind == GlKind.SalesInvoice || IsCustomerBill(inv) ? L.T("Payment received") : L.T("Payment"))} {inv.No}";

    public string TaxCodeOf(WhtEntry w) => w.TaxId != 0 ? (M.Tax(w.TaxId)?.Code ?? w.TaxCode) : w.TaxCode;

    /// All withholding taxes on an invoice, computed from each line's TaxIds (where Category == Wht) on its net amount excluding VAT.
    List<(Tax Tax, TaxPart Part)> WhtOfInvoice(GlDoc inv, bool sale)
    {
        var use = sale ? TaxUse.Sale : TaxUse.Purchase;
        var wht = new List<(Tax Tax, TaxPart Part)>();
        var pairs = inv.Lines.SelectMany(l =>
        {
            var bas = l.NetAmount != 0 ? l.NetAmount : Money.Round(Math.Abs(l.Qty) * l.Price);
            return l.TaxIds.Select(M.Tax).Where(t => t is { IsWithholding: true }).Select(t => (Tax: t!, Base: bas));
        });
        foreach (var g in pairs.GroupBy(x => x.Tax.Id))
        {
            var t = g.First().Tax;
            var bas = g.Sum(x => x.Base);
            var reps = t.Repartition.Where(r => r.Use == use).ToList();
            if (reps.Count == 0) continue; // e.g. a purchase-only WHT on a sale line has no sale repartition line
            foreach (var p in TaxEngine.Split(reps, bas, Money.Round(bas * t.Rate))) wht.Add((t, p));
        }
        return wht;
    }

    /// Reversal of a payment with WHT: what we withheld has a WHT certificate given out with its number, which a reversal cannot take back.
    void CheckWhtReversible(HashSet<int> txns)
    {
        if (WhtEntries.OfTransactions(txns).FirstOrDefault(w => w.CertificateNo != "") is { } w)
            throw new ArgumentException(L.T("The withholding tax withheld by {0} has a withholding tax certificate {1} issued: it cannot be reversed once the certificate is issued", w.DocNo, w.CertificateNo));
    }

    /// The WHT entries of a reversed transaction, mirrored (same date, invoice, tax and form, opposite base and amount), so the
    /// invoice's WHT still to withhold and the WHT report come back to what they were.
    void ReverseWht(HashSet<int> txns)
    {
        foreach (var w in WhtEntries.OfTransactions(txns))
            WhtEntries.Add(new WhtEntry
            {
                No = WhtEntries.NextNo, Date = w.Date, DocNo = w.DocNo, InvoiceNo = w.InvoiceNo, Type = w.Type, ContactId = w.ContactId,
                VatRegNo = w.VatRegNo, TaxId = w.TaxId, TaxCode = w.TaxCode, RevenueType = w.RevenueType, ReturnForm = w.ReturnForm,
                Base = -w.Base, Percent = w.Percent, Amount = -w.Amount, AccountId = w.AccountId, RepIndex = w.RepIndex, Tags = w.Tags.ToList(),
                CertificateNo = w.CertificateNo, TransactionNo = _txn
            });
    }

    public IEnumerable<WhtEntry> WhtIn(string? form, DateTime from, DateTime to) =>
        WhtEntries.Between(from, to, form);

    public List<WhtFormLine> WhtReport(string? form, DateTime from, DateTime to) => WhtIn(form, from, to)
        .GroupBy(w => (w.ReturnForm, w.RevenueType, w.Percent))
        .Select(g => new WhtFormLine(g.Key.ReturnForm, g.Key.RevenueType, g.Key.Percent, g.Count(), g.Sum(x => x.Base), g.Sum(x => x.Amount)))
        .OrderBy(x => x.ReturnForm).ThenBy(x => x.RevenueType).ToList();
}
