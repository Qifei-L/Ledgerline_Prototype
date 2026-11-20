namespace Ledgerline.Prototypes.GeneralLedger;

// 预扣税 (Withholding Tax). BC W1 has none; BC's Asia-Pacific localizations add it with the same shape as VAT:
// WHT business posting group (on the vendor / customer) × WHT product posting group (on the item or line) → WHT posting setup
// (%, revenue type, return form) whose repartition lines say where the WHT goes and which report tags it carries — the same
// engine and tags as VAT, so the same statements report it. WHT is realized on payment: the payer keeps the WHT and pays it to the
// tax office; a customer that withholds from us leaves us a prepaid (creditable) WHT. Every repartition share writes one WHT entry.

/// 预扣税过账设置 row: WHT bus × WHT prod → %, accounts, revenue type and the return form it goes on.
public class WhtSetup
{
    public string WhtBus { get; set; } = "";
    public string WhtProd { get; set; } = "";
    public decimal Percent { get; set; }
    /// 分配行: purchase lines = what we withhold from a vendor (应付预扣税); sale lines = what a customer withheld from us
    /// (预付预扣税, credited against our income tax). Each a % of the WHT → account, with report tags.
    public List<TaxRep> Repartition { get; set; } = new();
    public int PayableAccountId => Repartition.FirstOrDefault(r => r.Use == TaxUse.Purchase)?.AccountId ?? 0;
    public int PrepaidAccountId => Repartition.FirstOrDefault(r => r.Use == TaxUse.Sale)?.AccountId ?? 0;
    /// 收入类型 (e.g. 服务费, 租金): the line it goes to on the return.
    public string RevenueType { get; set; } = "";
    /// 申报表 (e.g. PND53, PND3, PND54, FCT, PIT, WHT-R).
    public string ReturnForm { get; set; } = "";
    public string Code => $"{WhtBus} × {WhtProd} {Percent:0.##}%";
}

public enum WhtEntryType { Purchase, Sale }

/// 预扣税分录 (WHT Entry): one per payment and WHT posting setup row; appended, never changed.
public class WhtEntry
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    /// The payment document and the invoice it paid.
    public string DocNo { get; set; } = "";
    public string InvoiceNo { get; set; } = "";
    public WhtEntryType Type { get; set; }
    public int ContactId { get; set; }
    public string VatRegNo { get; set; } = "";
    public string WhtBus { get; set; } = "";
    public string WhtProd { get; set; } = "";
    public string RevenueType { get; set; } = "";
    public string ReturnForm { get; set; } = "";
    public decimal Base { get; set; }
    public decimal Percent { get; set; }
    public decimal Amount { get; set; }
    public int AccountId { get; set; }
    /// The repartition line it came from and its report tags.
    public int RepIndex { get; set; }
    public List<string> Tags { get; set; } = new();
    /// 预扣税凭证号 (e.g. Thai 50 Tawi): numbered per form and month; only on what we withheld.
    public string CertificateNo { get; set; } = "";
    public int TransactionNo { get; set; }
}

public record WhtSetupReq(string? WhtBusPostingGroup, string? WhtProdPostingGroup, decimal Percent, string? PayableAccount = null,
    string? PrepaidAccount = null, string? RevenueType = null, string? ReturnForm = null, List<TaxRepReq>? Repartition = null,
    List<string>? PayableTags = null, List<string>? PrepaidTags = null);
/// Pay a posted purchase invoice (or receive a posted sales invoice) in full, withholding tax per its lines and realizing
/// the invoice's unrealized VAT (未实现增值税类型 = 收付款时实现).
public record WhtPaymentReq(string Invoice, DateTime Date, string? Bank = null);
public record WhtFormLine(string ReturnForm, string RevenueType, decimal Percent, int Count, decimal Base, decimal Amount);

public static class WhtText
{
    public static string Text(this WhtEntryType t) => t == WhtEntryType.Sale ? "被扣缴（客户代扣）" : "代扣（付款时扣）";
}

public partial class GlBook
{
    public List<WhtEntry> WhtEntries { get; } = new();

    static string PayOrigin(GlDoc inv) => $"{(inv.Kind == GlKind.SalesInvoice ? "收款" : "付款")} {inv.No}";

    /// The payment that settled an invoice through POST /api/wht/payments, if any.
    public GlDoc? PaymentOf(GlDoc inv) => Docs.FirstOrDefault(d => d.Posted && d.Origin == PayOrigin(inv));

    public WhtSetup? WhtRow(string bus, string prod)
    {
        if (bus == "" || prod == "") return null;
        return M.WhtSetups.FirstOrDefault(w => w.WhtBus == bus && w.WhtProd == prod)
            ?? throw new ArgumentException($"缺少预扣税过账设置：{bus} × {prod}");
    }

    /// 付款 / 收款 with WHT: the whole invoice amount is settled; the WHT per WHT posting setup row is calculated on the
    /// invoice lines' amounts excluding VAT and kept back (vendor) or left with the customer (prepaid WHT).
    public GlDoc PostWhtPayment(WhtPaymentReq r)
    {
        // 1. The invoice: posted, not corrected, not paid yet.
        var inv = Doc(r.Invoice) ?? throw new ArgumentException($"找不到单据：{r.Invoice}");
        if (!inv.Posted || inv.Kind is not (GlKind.PurchaseInvoice or GlKind.SalesInvoice)) throw new ArgumentException($"{inv.No} 不是已过账的采购或销售发票");
        if (CorrectedBy(inv) is { } cm) throw new ArgumentException($"{inv.No} 已经被 {cm.No} 冲销");
        if (PaymentOf(inv) is { } paid) throw new ArgumentException($"{inv.No} 已经由 {paid.No} 付清");
        var contact = M.ContactById(inv.ContactId)!;
        var sale = inv.Kind == GlKind.SalesInvoice;
        var party = sale ? M.Receivables(contact) : M.Payables(contact);
        var gross = Math.Abs(Entries.Where(e => e.DocId == inv.Id && e.AccountId == party.Id).Sum(e => e.Debit - e.Credit));
        var bank = (r.Bank == null ? M.BankAccounts.FirstOrDefault() : M.BankAccounts.FirstOrDefault(b => b.Code == r.Bank))
            ?? throw new ArgumentException($"找不到银行账户：{r.Bank}");

        // 2. WHT per setup row, on the line amounts excluding VAT, split by its repartition lines.
        var use = sale ? TaxUse.Sale : TaxUse.Purchase;
        var wht = new List<(WhtSetup S, TaxPart P)>();
        foreach (var g in inv.Lines.Select(l => (Setup: WhtRow(contact.WhtBus, l.WhtProd ?? M.ItemById(l.ItemId)?.WhtProd ?? ""),
                         Base: l.NetAmount != 0 ? l.NetAmount : Money.Round(Math.Abs(l.Qty) * l.Price)))
                     .Where(x => x.Setup != null).GroupBy(x => x.Setup!))
        {
            var bas = g.Sum(x => x.Base);
            var reps = g.Key.Repartition.Where(x => x.Use == use).ToList();
            if (reps.Count == 0) throw new ArgumentException($"预扣税过账设置 {g.Key.Code} 没有{(sale ? "被代扣（销售）" : "代扣（采购）")}的分配行");
            foreach (var p in TaxEngine.Split(reps, bas, Money.Round(bas * g.Key.Percent / 100))) wht.Add((g.Key, p));
        }
        var pending = PendingAtPayment(inv);
        foreach (var u in pending) CheckVatPeriod(r.Date);

        // 3. The payment: party cleared in full, bank gets the rest; unrealized VAT moves to its real account.
        var d = NewDoc(GlKind.Journal, r.Date);
        d.ContactId = inv.ContactId;
        d.Origin = PayOrigin(inv);
        var kept = wht.Sum(x => x.P.Amount);
        var memo = $"{d.Origin}{(kept == 0 ? "" : "（含预扣税）")}";
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = acc, Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        var s = sale ? -1 : 1;   // a vendor payment debits payables; a receipt credits receivables
        d.Lines.Add(J(party.Id, s * gross, memo));
        foreach (var (w, p) in wht)
        {
            if (p.Rep.AccountId == 0) throw new ArgumentException($"预扣税过账设置 {w.Code} 的分配行没有科目");
            d.Lines.Add(J(p.Rep.AccountId, -s * p.Amount, $"预扣税 {w.Code}（{w.ReturnForm} {w.RevenueType}）"));
        }
        d.Lines.Add(J(bank.AccountId, -s * (gross - kept), memo));
        foreach (var (acc, amt, m) in RealizeLines(pending)) d.Lines.Add(J(acc, amt, m));
        if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException(err); }
        Realize(d, "收付款", pending, r.Date);

        // 4. WHT entries (one per repartition share); what we withheld gets a certificate number per form and month.
        var txn = Entries.First(e => e.DocId == d.Id).TransactionNo;
        foreach (var (w, p) in wht)
        {
            var cert = sale ? "" : WhtEntries.LastOrDefault(x => x.TransactionNo == txn && x.WhtBus == w.WhtBus && x.WhtProd == w.WhtProd)?.CertificateNo
                ?? $"{w.ReturnForm}-{r.Date:yyyyMM}-{WhtEntries.Where(x => x.Type == WhtEntryType.Purchase && x.ReturnForm == w.ReturnForm && x.Date.Year == r.Date.Year && x.Date.Month == r.Date.Month).Select(x => x.CertificateNo).Distinct().Count() + 1:000}";
            WhtEntries.Add(new WhtEntry
            {
                No = WhtEntries.Count + 1, Date = r.Date, DocNo = d.No, InvoiceNo = inv.No, Type = sale ? WhtEntryType.Sale : WhtEntryType.Purchase,
                ContactId = contact.Id, VatRegNo = contact.VatRegNo, WhtBus = w.WhtBus, WhtProd = w.WhtProd, RevenueType = w.RevenueType,
                // Withheld from us: not on our WHT return; kept apart as 被代扣 (the customer files it, we credit it).
                ReturnForm = sale ? "被代扣" : w.ReturnForm, Base = p.Base, Percent = w.Percent, Amount = p.Amount, AccountId = p.Rep.AccountId,
                RepIndex = p.Index, Tags = p.Rep.Tags.ToList(), CertificateNo = cert, TransactionNo = txn
            });
        }
        return d;
    }

    public IEnumerable<WhtEntry> WhtIn(string? form, DateTime from, DateTime to) =>
        WhtEntries.Where(w => w.Date >= from && w.Date <= to && (string.IsNullOrEmpty(form) || w.ReturnForm == form));

    /// A WHT return's lines: per form, revenue type and %, the number of payees' entries, base and tax.
    public List<WhtFormLine> WhtReport(string? form, DateTime from, DateTime to) => WhtIn(form, from, to)
        .GroupBy(w => (w.ReturnForm, w.RevenueType, w.Percent))
        .Select(g => new WhtFormLine(g.Key.ReturnForm, g.Key.RevenueType, g.Key.Percent, g.Count(), g.Sum(x => x.Base), g.Sum(x => x.Amount)))
        .OrderBy(x => x.ReturnForm).ThenBy(x => x.RevenueType).ToList();
}
