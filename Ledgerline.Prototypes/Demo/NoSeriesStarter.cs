using System.Text.RegularExpressions;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// The starter 编号规则 a book gets at setup (BC: the No. Series a new company is set up with), one per setup field
/// (NoSeriesSetup.Fields). The numbers continue the prototype's earlier fixed prefixes (SI-001, CR00001, C00010, ...).
/// A book saved before number series existed gets them on load, each one's last number used taken from the numbers the book
/// already has, so numbering continues without a jump.
public static class NoSeriesStarter
{
    record Starter(string Code, string Description, string StartingNo, bool Manual, int IncrementBy, params string[] Keys);

    static readonly Starter[] All =
    [
        new("CUST", "客户", "C00010", true, 10, "customerNos"),
        new("VEND", "供应商", "V00010", true, 10, "vendorNos"),
        new("S-QUO", "销售报价", "SQ-001", true, 1, "salesQuoteNos"),
        new("S-ORD", "销售订单", "SO-001", true, 1, "salesOrderNos"),
        new("S-INV", "销售发票", "SDI-001", true, 1, "salesInvoiceNos"),
        new("S-CR", "销售贷项通知单", "SDC-001", true, 1, "salesCreditMemoNos"),
        new("S-RETORD", "销售退货订单", "SRO-001", true, 1, "salesReturnOrderNos"),
        new("S-INV+", "已过账销售发票", "SI-001", false, 1, "postedSalesInvoiceNos"),
        new("S-CR+", "已过账销售贷项通知单", "SCM-001", false, 1, "postedSalesCreditMemoNos"),
        new("S-SHPT", "已过账销售发货", "SHPT-001", false, 1, "postedShipmentNos"),
        new("S-RCPT", "已过账退货收货", "RRCPT-001", false, 1, "postedReturnReceiptNos"),
        new("P-QUO", "采购报价", "PQ-001", true, 1, "purchQuoteNos"),
        new("P-BLK", "采购一揽子订单", "PBO-001", true, 1, "blanketPurchOrderNos"),
        new("P-ORD", "采购订单", "PO-001", true, 1, "purchOrderNos"),
        new("P-INV", "采购发票", "PDI-001", true, 1, "purchInvoiceNos"),
        new("P-CR", "采购贷项通知单", "PDC-001", true, 1, "purchCreditMemoNos"),
        new("P-RETORD", "采购退货订单", "PRO-001", true, 1, "purchReturnOrderNos"),
        new("P-INV+", "已过账采购发票", "PI-001", false, 1, "postedPurchInvoiceNos"),
        new("P-CR+", "已过账采购贷项通知单", "PCM-001", false, 1, "postedPurchCreditMemoNos"),
        new("P-RCPT", "已过账采购收货", "RCPT-001", false, 1, "postedReceiptNos"),
        new("P-SHPT", "已过账退货发货", "RSHP-001", false, 1, "postedReturnShptNos"),
        new("T-SHPT", "已过账调拨发货", "TSHP-001", false, 1, "postedTransferShptNos"),
        new("T-RCPT", "已过账调拨收货", "TRCP-001", false, 1, "postedTransferRcptNos"),
        new("I-TRANS", "调拨单据", "TR-001", false, 1, "itemTransferNos"),
        new("I-ADJ", "存货调整单", "ADJ-001", false, 1, "itemAdjustmentNos"),
        new("A-ORD+", "已过账组装单", "PAO-001", false, 1, "postedAssemblyOrderNos"),
        new("GL-JV", "总账凭证", "JV-001", false, 1, "journalVoucherNos"),
        new("GJNL-GEN", "一般日记账", "GJ00001", false, 1, "genJnlNos"),
        new("GJNL-RCPT", "收款日记账", "CR00001", false, 1, "cashReceiptJnlNos"),
        new("GJNL-PMT", "付款日记账", "PV00001", false, 1, "paymentJnlNos"),
        new("GJNL-PURCH", "采购日记账", "PJ00001", false, 1, "purchaseJnlNos"),
        new("GJNL-SALES", "销售日记账", "SJ00001", false, 1, "salesJnlNos"),
    ];

    /// Every setup field the book has no entry for gets its starter series; `used` are the numbers the book already has (a new
    /// book: none). A series of the old one-line form becomes a line; a journal batch without a series takes its template's.
    public static void Ensure(GlBook gl, IReadOnlyCollection<string> used)
    {
        var m = gl.M;
        foreach (var s in m.NoSeries.Where(s => s.Lines.Count == 0 && s.StartingNo != null))
        {
            s.Lines.Add(new NoSeriesLine { LineNo = 10000, StartingNo = s.StartingNo!, LastNoUsed = s.LastNoUsed ?? "" });
            (s.StartingNo, s.LastNoUsed) = (null, null);
        }
        foreach (var st in All.Where(st => st.Keys.Any(k => !m.NoSetup.ContainsKey(k))))
        {
            if (m.NoSeries.All(s => s.Code != st.Code))
                m.NoSeries.Add(new NoSeriesDef
                {
                    Code = st.Code, Description = st.Description, ManualNos = st.Manual,
                    Lines = [new NoSeriesLine { LineNo = 10000, StartingNo = st.StartingNo, IncrementBy = st.IncrementBy, LastNoUsed = LastUsed(st.StartingNo, used) }]
                });
            foreach (var k in st.Keys) m.NoSetup.TryAdd(k, st.Code);
        }
        foreach (var b in gl.Batches.Where(b => b.NoSeries == null)) b.NoSeries = m.NoSetup.GetValueOrDefault(NoSeriesSetup.TemplateKey(b.Template)) ?? "";
    }

    /// The highest used number of the starting no.'s form (same text around the digits, same number of digits); blank if none.
    static string LastUsed(string startingNo, IEnumerable<string> used)
    {
        var d = Regex.Match(startingNo, @"(\d+)(?!.*\d)");
        var form = new Regex($"^{Regex.Escape(startingNo[..d.Index])}\\d{{{d.Length}}}{Regex.Escape(startingNo[(d.Index + d.Length)..])}$");
        return used.Where(n => form.IsMatch(n) && string.CompareOrdinal(n, startingNo) >= 0).Max(StringComparer.Ordinal) ?? "";
    }
}
