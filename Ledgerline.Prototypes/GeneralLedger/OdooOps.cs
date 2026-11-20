namespace Ledgerline.Prototypes.GeneralLedger;

public record ORepReq(string Type, decimal Percent = 100, string? Account = null, List<string>? Tags = null);
/// use = sale / purchase / none; computation = percent / fixed / division / group
public record OTaxReq(string Name, string? Use = null, string? Scope = null, string? Computation = null, decimal? Amount = null,
    bool? PriceInclude = null, bool? IncludeBaseAmount = null, bool? AnalyticCost = null, string? TaxGroup = null, string? InvoiceLabel = null,
    bool? Active = null, List<string>? Children = null, bool? CashBasis = null, string? TransitionAccount = null,
    List<ORepReq>? InvoiceRepartition = null, List<ORepReq>? RefundRepartition = null);

/// Odoo tax setup through the API (create or replace by name).
public static class OdooOps
{
    public static OTax PutTax(BcMaster m, OTaxReq r)
    {
        var c = m.Odoo;
        var t = c.Taxes.FirstOrDefault(x => x.Name == r.Name);
        if (t == null) c.Taxes.Add(t = new OTax { Id = c.Taxes.Select(x => x.Id).DefaultIfEmpty(0).Max() + 1, Name = r.Name, Sequence = (c.Taxes.Count + 1) * 10 });
        if (r.Use != null) t.Use = r.Use switch
        {
            "sale" or "销售" => OTaxUse.Sale, "purchase" or "采购" => OTaxUse.Purchase, "none" or "无" => OTaxUse.None,
            _ => throw new ArgumentException($"税种看不懂：{r.Use}（sale / purchase / none）")
        };
        if (r.Scope != null) t.Scope = r.Scope switch { "goods" or "consu" or "商品" => "商品", "service" or "服务" => "服务", "" => "", _ => throw new ArgumentException($"范围看不懂：{r.Scope}") };
        if (r.Computation != null) t.Type = r.Computation switch
        {
            "percent" or "价格百分比" => OAmountType.Percent, "fixed" or "固定金额" => OAmountType.Fixed,
            "division" or "含税价倒算" => OAmountType.Division, "group" or "税组" => OAmountType.Group,
            _ => throw new ArgumentException($"计算方式看不懂：{r.Computation}（percent / fixed / division / group）")
        };
        if (r.Amount is { } a) t.Amount = a;
        if (r.PriceInclude is { } pi) t.PriceInclude = pi;
        if (r.IncludeBaseAmount is { } ib) t.IncludeBaseAmount = ib;
        if (r.AnalyticCost is { } ac) t.AnalyticCost = ac;
        if (r.TaxGroup != null) t.TaxGroup = r.TaxGroup;
        if (r.InvoiceLabel != null) t.InvoiceLabel = r.InvoiceLabel;
        if (r.Active is { } act) t.Active = act;
        if (r.Children != null) { foreach (var ch in r.Children) c.Tax(ch); t.Children = r.Children.ToList(); }
        if (r.CashBasis is { } cb) t.CashBasis = cb;
        if (r.TransitionAccount != null) t.TransitionAccountId = m.AccByCode(r.TransitionAccount);
        if (t.CashBasis && t.TransitionAccountId == null) throw new ArgumentException("收付实现制的税要有过渡科目（transitionAccount）");
        List<ORep> Reps(List<ORepReq> l) => l.Select(p => new ORep
        {
            Type = p.Type is "base" or "基" ? "base" : p.Type is "tax" or "税" ? "tax" : throw new ArgumentException($"分配行类型看不懂：{p.Type}（base / tax）"),
            Percent = p.Percent, AccountId = p.Account == null ? null : m.AccByCode(p.Account), Tags = p.Tags ?? []
        }).ToList();
        if (r.InvoiceRepartition != null) t.Invoice = Reps(r.InvoiceRepartition);
        if (r.RefundRepartition != null) t.Refund = Reps(r.RefundRepartition);
        if (t.Type != OAmountType.Group && (t.Invoice.Count == 0 || t.Refund.Count == 0))
            throw new ArgumentException("要有发票和退款两张分配表（invoiceRepartition / refundRepartition）");
        m.Log("Odoo 税", t.Name, "设置", null, $"{t.Type.Text()} {t.Amount}", "修改");
        return t;
    }

    public static OFiscalPosition PutFiscalPosition(BcMaster m, OFiscalPosition r)
    {
        var c = m.Odoo;
        foreach (var x in r.TaxMap) { c.Tax(x.From); if (x.To != "") c.Tax(x.To); }
        foreach (var x in r.AccountMap) { m.AccByCode(x.From); m.AccByCode(x.To); }
        c.FiscalPositions.RemoveAll(f => f.Name == r.Name);
        c.FiscalPositions.Add(r);
        m.Log("Odoo 财政位置", r.Name, "设置", null, $"{r.TaxMap.Count} 个税映射", "修改");
        return r;
    }
}
