namespace Ledgerline.Prototypes.GeneralLedger;

// Odoo's tax configuration (account.tax, repartition lines, fiscal positions, tax tags, tax report), next to BC's VAT.
// Amounts on journal items keep the G/L sign; tax tags carry their own sign: the report adds "+X" items and subtracts "−X" items
// (each by the item's absolute amount), so refunds use the "−" tags.

public enum OTaxUse { Sale, Purchase, None }
public enum OAmountType { Percent, Fixed, Division, Group }

public static class OdooText
{
    public static string Text(this OTaxUse u) => u switch { OTaxUse.Sale => "销售", OTaxUse.Purchase => "采购", _ => "无" };
    public static string Text(this OAmountType t) => t switch
    {
        OAmountType.Fixed => "固定金额", OAmountType.Division => "含税价倒算", OAmountType.Group => "税组", _ => "价格百分比"
    };
}

/// 分配表的一行 (account.tax.repartition.line): 基 or 税, a %, an account (blank = the invoice line's own account) and tax tags.
public class ORep
{
    /// base / tax
    public string Type { get; set; } = "tax";
    public decimal Percent { get; set; } = 100;
    public int? AccountId { get; set; }
    public List<string> Tags { get; set; } = new();
}

/// 税 (account.tax).
public class OTax
{
    public int Id { get; set; }
    public int Sequence { get; set; }
    public string Name { get; set; } = "";
    public OTaxUse Use { get; set; }
    /// 范围: 商品 / 服务 / "" (any)
    public string Scope { get; set; } = "";
    public OAmountType Type { get; set; }
    /// Percent / division: the rate in %; fixed: the amount per unit.
    public decimal Amount { get; set; }
    public bool PriceInclude { get; set; }
    /// 影响后续税的税基
    public bool IncludeBaseAmount { get; set; }
    /// 计入分析成本
    public bool AnalyticCost { get; set; }
    /// 税组 (display group on the invoice totals) and 发票上的显示名.
    public string TaxGroup { get; set; } = "";
    public string InvoiceLabel { get; set; } = "";
    public bool Active { get; set; } = true;
    /// 税组: child taxes, computed in this order.
    public List<string> Children { get; set; } = new();
    /// 收付实现制 (收款时计税): the tax waits on a transition account until payment.
    public bool CashBasis { get; set; }
    public int? TransitionAccountId { get; set; }
    public List<ORep> Invoice { get; set; } = new();
    public List<ORep> Refund { get; set; } = new();
}

/// 财政位置 (account.fiscal.position).
public class OFiscalPosition
{
    public string Name { get; set; } = "";
    public bool AutoApply { get; set; }
    /// Countries it applies to automatically (blank = any).
    public List<string> Countries { get; set; } = new();
    /// 需要税号
    public bool VatRequired { get; set; }
    /// Tax A → tax B ("" = removed).
    public List<OTaxMap> TaxMap { get; set; } = new();
    public List<OAccountMap> AccountMap { get; set; } = new();
}

public record OTaxMap(string From, string To);
public record OAccountMap(string From, string To);

/// One line of the tax report: a box summing tags, or a formula over other boxes (B11 + B14 − B31).
public class OReportLine
{
    public string Box { get; set; } = "";
    public string Name { get; set; } = "";
    /// Tag codes, comma-separated: each adds its "+code" items and subtracts its "−code" items.
    public string Tags { get; set; } = "";
    public string Formula { get; set; } = "";
}

/// An Odoo-style invoice posted through the API: kept for payments (cash basis).
public class OInvoice
{
    public string No { get; set; } = "";
    public int DocId { get; set; }
    public string Type { get; set; } = "";
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public List<OCashBasis> CashBasis { get; set; } = new();
}

/// A tax line waiting on the transition account until payment, with the tags it gets then.
public class OCashBasis
{
    public string Tax { get; set; } = "";
    public int TransitionAccountId { get; set; }
    public int RealAccountId { get; set; }
    public decimal Amount { get; set; }
    public List<string> Tags { get; set; } = new();
    public int BaseAccountId { get; set; }
    public decimal BaseAmount { get; set; }
    public List<string> BaseTags { get; set; } = new();
    public decimal Moved { get; set; }
    public decimal BaseMoved { get; set; }
}

public class OdooConfig
{
    public List<OTax> Taxes { get; set; } = new();
    public List<OFiscalPosition> FiscalPositions { get; set; } = new();
    public Dictionary<string, string> TagNames { get; set; } = new();
    public List<OReportLine> Report { get; set; } = new();
    public List<OInvoice> Invoices { get; set; } = new();

    public OTax Tax(string name) => Taxes.FirstOrDefault(t => t.Name == name) ?? throw new ArgumentException($"找不到 Odoo 税：{name}");
    public string TagText(string tag) => TagNames.TryGetValue(tag.TrimStart('+', '-'), out var n) ? $"{tag} {n}" : tag;
}

// ---------- requests and results ----------
public record OLineReq(string? Label, string? Item, string? Account, decimal Qty, decimal Price, List<string>? Taxes);
/// type = out_invoice / out_refund / in_invoice / in_refund
public record OInvoiceReq(string Type, DateTime? Date, string Contact, List<OLineReq> Lines, bool? PriceIncluded = null, string? FiscalPosition = null);
public record OPaymentReq(string Invoice, decimal Amount, DateTime Date, string? Bank = null);

public record OTaxResult(OTax Tax, decimal Base, decimal Amount);
public record OLineResult(string Label, int AccountId, decimal Qty, decimal Price, List<string> Taxes, List<string> Mapped, decimal Subtotal, decimal Total, List<OTaxResult> Results);
/// A journal item (account.move.line).
public record OItem(string Label, int AccountId, decimal Balance, List<string> Tags, string Kind, string? Tax = null);
public record OMove(string Type, int ContactId, string? FiscalPosition, List<OLineResult> Lines, List<OItem> Items, decimal Untaxed, decimal Tax, decimal Total,
    List<OCashBasis> CashBasis, List<string> Notes);

public static class OdooEngine
{
    static bool IsRefund(string type) => type.EndsWith("refund");
    static bool IsSale(string type) => type.StartsWith("out");

    /// Leaf taxes of a tax (a group expands into its children, in order).
    public static List<OTax> Leaves(OdooConfig c, OTax t, int depth = 0)
    {
        if (depth > 5) throw new ArgumentException($"税组 {t.Name} 循环引用");
        return t.Type == OAmountType.Group ? t.Children.SelectMany(n => Leaves(c, c.Tax(n), depth + 1)).ToList() : [t];
    }

    /// Odoo's compute_all, simplified: price-included taxes are peeled off the price first (last one first),
    /// then every tax is computed in order on a base that grows by the amount of each tax marked 影响后续税的税基.
    public static (decimal Subtotal, List<OTaxResult> Results) Compute(OdooConfig c, List<OTax> taxes, decimal price, decimal qty, bool forceIncluded)
    {
        var leaves = taxes.SelectMany(t => Leaves(c, t)).ToList();
        bool Incl(OTax t) => t.PriceInclude || (forceIncluded && t.Type is OAmountType.Percent or OAmountType.Division);
        var gross = Money.Round(price * qty);
        var included = new Dictionary<OTax, decimal>();
        var baseExcl = gross;
        foreach (var t in Enumerable.Reverse(leaves).Where(Incl))
        {
            var r = t.Amount / 100;
            var amt = Money.Round(t.Type switch
            {
                OAmountType.Fixed => qty * t.Amount,
                OAmountType.Division => baseExcl * r,
                _ => baseExcl - baseExcl / (1 + r)
            });
            included[t] = amt;
            baseExcl -= amt;
        }
        var b = baseExcl;
        var results = new List<OTaxResult>();
        foreach (var t in leaves)
        {
            var r = t.Amount / 100;
            var amt = included.TryGetValue(t, out var a) ? a : Money.Round(t.Type switch
            {
                OAmountType.Fixed => qty * t.Amount,
                OAmountType.Division => r >= 1 ? 0 : b / (1 - r) - b,
                _ => b * r
            });
            results.Add(new OTaxResult(t, b, amt));
            if (t.IncludeBaseAmount) b += amt;
        }
        return (baseExcl, results);
    }

    /// The fiscal position for a contact: the one named on the contact, else the first auto-applied one whose countries
    /// (and 需要税号) match.
    public static OFiscalPosition? FiscalPosition(OdooConfig c, Contact contact, string? forced)
    {
        var name = forced ?? (contact.FiscalPosition == "" ? null : contact.FiscalPosition);
        if (name != null) return c.FiscalPositions.FirstOrDefault(f => f.Name == name) ?? throw new ArgumentException($"找不到财政位置：{name}");
        return c.FiscalPositions.FirstOrDefault(f => f.AutoApply && (f.Countries.Count == 0 || f.Countries.Contains(contact.Country))
            && (!f.VatRequired || contact.VatRegNo != ""));
    }

    /// The whole journal entry an invoice would make: lines, taxes after the fiscal position, journal items with accounts and tags.
    public static OMove Build(BcMaster m, OInvoiceReq r)
    {
        var c = m.Odoo;
        if (r.Type is not ("out_invoice" or "out_refund" or "in_invoice" or "in_refund"))
            throw new ArgumentException($"类型看不懂：{r.Type}（out_invoice / out_refund / in_invoice / in_refund）");
        var contact = m.Contacts.FirstOrDefault(x => x.Name == r.Contact) ?? throw new ArgumentException($"找不到往来方：{r.Contact}");
        var fp = FiscalPosition(c, contact, r.FiscalPosition);
        var sale = IsSale(r.Type);
        var refund = IsRefund(r.Type);
        // Balance sign of the base lines: a customer invoice credits income (−), a vendor bill debits expense (+); refunds the other way.
        var s = (sale ? -1 : 1) * (refund ? -1 : 1);
        var notes = new List<string>();
        if (fp != null) notes.Add($"财政位置：{fp.Name}");
        var lines = new List<OLineResult>();
        var items = new List<OItem>();
        var pending = new List<OCashBasis>();

        foreach (var l in r.Lines)
        {
            // 1. Account (item's G/L account by BC's posting setup, or the given account), mapped by the fiscal position.
            var acc = l.Account != null ? m.AccByCode(l.Account)
                : l.Item != null ? (m.ItemByName(l.Item) is { } it ? (sale ? m.Sales(it, contact) : m.Purchase(it, contact)).Id : throw new ArgumentException($"找不到商品：{l.Item}"))
                : m.AccByCode(sale ? "600101" : "6602");
            if (fp?.AccountMap.FirstOrDefault(a => a.From == m.Code(acc)) is { } am) acc = m.AccByCode(am.To);
            // 2. Taxes, mapped by the fiscal position.
            var names = l.Taxes ?? [];
            var mapped = names.Select(n => fp?.TaxMap.FirstOrDefault(x => x.From == n) is { } x ? x.To : n).Where(n => n != "").ToList();
            var taxes = mapped.Select(c.Tax).ToList();
            foreach (var t in taxes.SelectMany(t => Leaves(c, t)))
                if (t.Use != OTaxUse.None && (t.Use == OTaxUse.Sale) != sale) notes.Add($"注意：{t.Name} 是{t.Use.Text()}税，用在了{(sale ? "销售" : "采购")}单据上");
            var (subtotal, results) = Compute(c, taxes, l.Price, l.Qty, r.PriceIncluded == true);
            var label = l.Label ?? l.Item ?? m.AccLabel(acc);
            lines.Add(new OLineResult(label, acc, l.Qty, l.Price, names.ToList(), mapped, subtotal, subtotal + results.Sum(x => x.Amount), results));

            // 3. Journal items: the base line carries every base tag; each tax line follows its repartition.
            var reps = (OTax t) => refund ? t.Refund : t.Invoice;
            // Cash-basis taxes tag their base only when paid (on the payment's base pair), not on the invoice.
            var baseTags = results.Where(x => !x.Tax.CashBasis).SelectMany(x => reps(x.Tax).Where(p => p.Type == "base").SelectMany(p => p.Tags)).Distinct().ToList();
            items.Add(new OItem(label, acc, s * subtotal, baseTags, "基"));
            for (var i = 0; i < results.Count; i++)
            {
                var (t, bas, amt) = results[i];
                // A tax that 影响后续税的税基 also carries the base tags of the taxes after it.
                var laterBase = t.IncludeBaseAmount
                    ? results.Skip(i + 1).SelectMany(x => reps(x.Tax).Where(p => p.Type == "base").SelectMany(p => p.Tags)).Distinct().ToList() : [];
                foreach (var p in reps(t).Where(p => p.Type == "tax"))
                {
                    var part = Money.Round(amt * p.Percent / 100);
                    var real = p.AccountId ?? acc;
                    var tags = p.Tags.Concat(laterBase).Distinct().ToList();
                    if (t.CashBasis && t.TransitionAccountId is int tr)
                    {
                        items.Add(new OItem($"{t.InvoiceLabel}（待转）", tr, s * part, laterBase, "税", t.Name));
                        pending.Add(new OCashBasis
                        {
                            Tax = t.Name, TransitionAccountId = tr, RealAccountId = real, Amount = s * part, Tags = p.Tags.ToList(),
                            BaseAccountId = acc, BaseAmount = s * bas * p.Percent / 100, BaseTags = reps(t).Where(q => q.Type == "base").SelectMany(q => q.Tags).ToList()
                        });
                    }
                    else items.Add(new OItem(t.InvoiceLabel + (p.AccountId == null ? "（计入本行科目）" : ""), real, s * part, tags, "税", t.Name));
                }
            }
        }
        // 4. Receivable / payable: whatever balances the entry.
        var party = sale ? m.Receivables(contact).Id : m.Payables(contact).Id;
        var sum = items.Sum(x => x.Balance);
        items.Add(new OItem(sale ? "应收" : "应付", party, -sum, [], "往来"));
        var untaxed = lines.Sum(x => x.Subtotal);
        var total = Math.Abs(sum);
        if (pending.Count > 0) notes.Add("有收付实现制的税：税额先记过渡科目，收付款时按比例转到正式税科目并打上税务标签");
        return new OMove(r.Type, contact.Id, fp?.Name, lines, items, untaxed, total - untaxed, total, pending, notes);
    }
}

public partial class GlBook
{
    /// Post an Odoo-style invoice as a journal document whose entries carry the tax tags.
    public OInvoice PostOdooInvoice(OInvoiceReq r)
    {
        var date = r.Date ?? throw new ArgumentException("要有日期");
        var mv = OdooEngine.Build(M, r);
        var no = $"OINV-{M.Odoo.Invoices.Count + 1:000}";
        var d = PostOdooItems(no, date, mv.ContactId, $"Odoo {OdooTypeText(r.Type)}", mv.Items);
        var inv = new OInvoice { No = no, DocId = d.Id, Type = r.Type, ContactId = mv.ContactId, Date = date, Total = mv.Total, CashBasis = mv.CashBasis };
        M.Odoo.Invoices.Add(inv);
        return inv;
    }

    /// A payment: bank against receivable / payable; for cash-basis taxes, the paid share moves from the transition account
    /// to the real tax account and gets its tags now (plus a base pair carrying the base tags).
    public GlDoc PostOdooPayment(OPaymentReq r)
    {
        var inv = M.Odoo.Invoices.FirstOrDefault(i => i.No == r.Invoice) ?? throw new ArgumentException($"找不到 Odoo 发票：{r.Invoice}");
        if (r.Amount <= 0 || inv.Paid + r.Amount > inv.Total) throw new ArgumentException($"付款金额要在 0 ~ {inv.Total - inv.Paid:N2} 之间");
        var contact = M.ContactById(inv.ContactId)!;
        var sale = inv.Type.StartsWith("out");
        var refund = inv.Type.EndsWith("refund");
        // Receivable on a customer invoice is a debit: the payment credits it.
        var partySign = (sale ? -1 : 1) * (refund ? -1 : 1);
        var party = sale ? M.Receivables(contact).Id : M.Payables(contact).Id;
        var bank = M.BankAccounts.FirstOrDefault(b => b.Code == (r.Bank ?? "工行"))?.AccountId ?? M.AccByCode("1002");
        var items = new List<OItem>
        {
            new("收付款", bank, -partySign * r.Amount, [], "银行"),
            new(sale ? "应收" : "应付", party, partySign * r.Amount, [], "往来")
        };
        var share = r.Amount / inv.Total;
        var last = inv.Paid + r.Amount == inv.Total;
        foreach (var p in inv.CashBasis)
        {
            var amt = last ? p.Amount - p.Moved : Money.Round(p.Amount * share);
            var bas = last ? p.BaseAmount - p.BaseMoved : Money.Round(p.BaseAmount * share);
            items.Add(new($"{p.Tax}（转出过渡科目）", p.TransitionAccountId, -amt, [], "税"));
            items.Add(new($"{p.Tax}（收款时计税）", p.RealAccountId, amt, p.Tags, "税", p.Tax));
            items.Add(new($"{p.Tax} 税基（收款时）", p.BaseAccountId, bas, p.BaseTags, "基", p.Tax));
            items.Add(new($"{p.Tax} 税基（对冲）", p.BaseAccountId, -bas, [], "基", p.Tax));
            p.Moved += amt; p.BaseMoved += bas;
        }
        var d = PostOdooItems($"OPAY-{Docs.Count(x => x.No.StartsWith("OPAY-")) + 1:000}", r.Date, inv.ContactId, $"Odoo 收付款 {inv.No}", items);
        inv.Paid += r.Amount;
        return d;
    }

    GlDoc PostOdooItems(string no, DateTime date, int contactId, string origin, List<OItem> items)
    {
        var d = new GlDoc { Id = _id++, Kind = GlKind.Journal, No = no, Date = date, ContactId = contactId, Origin = origin };
        var kept = items.Where(x => x.Balance != 0).ToList();
        foreach (var x in kept)
            d.Lines.Add(new GlLine { AccountId = x.AccountId, Debit = x.Balance > 0 ? x.Balance : 0, Credit = x.Balance < 0 ? -x.Balance : 0, Memo = x.Label });
        if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException(err); }
        var es = Entries.Where(e => e.DocId == d.Id).ToList();
        for (var i = 0; i < es.Count && i < kept.Count; i++)
        {
            es[i].ContactId = contactId;
            if (kept[i].Tags.Count > 0) es[i].Tags = kept[i].Tags.ToList();
        }
        return d;
    }

    public static string OdooTypeText(string t) => t switch
    {
        "out_invoice" => "客户发票", "out_refund" => "客户退款", "in_invoice" => "供应商账单", "in_refund" => "供应商退款", _ => t
    };

    // ---------- tax report by tags ----------
    public record OReportRow(OReportLine Line, decimal Amount);

    /// Each box: its tags' "+" items minus "−" items (absolute amounts), or a formula over other boxes.
    public List<OReportRow> OdooReport(DateTime from, DateTime to)
    {
        var sums = new Dictionary<string, decimal>();
        foreach (var e in Entries.Where(e => e.Tags != null && e.Date >= from && e.Date <= to))
            foreach (var t in e.Tags!)
                sums[t] = sums.GetValueOrDefault(t) + Math.Abs(e.Debit - e.Credit);
        var box = new Dictionary<string, decimal>();
        var rows = new List<OReportRow>();
        foreach (var l in M.Odoo.Report)
        {
            decimal v = 0;
            if (l.Formula != "")
            {
                var sign = 1;
                foreach (var tok in l.Formula.Replace("+", " + ").Replace("-", " - ").Replace("−", " - ").Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (tok == "+") sign = 1; else if (tok == "-") sign = -1;
                    else { v += sign * box.GetValueOrDefault(tok.TrimStart('B', 'b')); sign = 1; }
                }
            }
            else
                foreach (var code in l.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    v += sums.GetValueOrDefault("+" + code) - sums.GetValueOrDefault("-" + code);
            box[l.Box] = v;
            rows.Add(new OReportRow(l, v));
        }
        return rows;
    }
}
