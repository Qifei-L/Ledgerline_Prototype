using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// Odoo's tax configuration for the demo, kept apart from BC's VAT: its own tax accounts (2221 1x), so the BC VAT statement
/// and its G/L check are not affected.
public static class OdooDemo
{
    static ORep B(params string[] tags) => new() { Type = "base", Percent = 100, Tags = tags.ToList() };
    static ORep T(BcMaster m, string? acc, decimal pct, params string[] tags) =>
        new() { Type = "tax", Percent = pct, AccountId = acc == null ? null : m.AccByCode(acc), Tags = tags.ToList() };

    public static void Seed(BcMaster m)
    {
        var c = m.Odoo = new OdooConfig();
        c.TagNames = new()
        {
            ["10"] = "应税销售额", ["11"] = "销项税额", ["14"] = "固定金额附加", ["20"] = "出口销售额（零税率）",
            ["30"] = "采购额", ["31"] = "可抵扣进项税", ["32"] = "不可抵扣进项税", ["40"] = "反向征收采购额", ["41"] = "反向征收应交税额",
        };
        var seq = 0;
        OTax Add(OTax t) { t.Id = ++seq; t.Sequence = seq * 10; c.Taxes.Add(t); return t; }
        string Out = "222111", In = "222112", Rc = "222114", Pend = "222115";

        // Sales
        Add(new OTax { Name = "销项税 10%", Use = OTaxUse.Sale, Scope = "", Type = OAmountType.Percent, Amount = 10, TaxGroup = "增值税 10%", InvoiceLabel = "10%",
            Invoice = [B("+10"), T(m, Out, 100, "+11")], Refund = [B("-10"), T(m, Out, 100, "-11")] });
        Add(new OTax { Name = "销项税 5%（含税价）", Use = OTaxUse.Sale, Type = OAmountType.Percent, Amount = 5, PriceInclude = true, TaxGroup = "增值税 5%", InvoiceLabel = "5% 含税",
            Invoice = [B("+10"), T(m, Out, 100, "+11")], Refund = [B("-10"), T(m, Out, 100, "-11")] });
        Add(new OTax { Name = "环保附加 2 元/件", Use = OTaxUse.Sale, Scope = "商品", Type = OAmountType.Fixed, Amount = 2, IncludeBaseAmount = true, TaxGroup = "附加", InvoiceLabel = "环保附加",
            Invoice = [B(), T(m, Out, 100, "+14")], Refund = [B(), T(m, Out, 100, "-14")] });
        Add(new OTax { Name = "销项税组（附加 + 10%）", Use = OTaxUse.Sale, Type = OAmountType.Group, TaxGroup = "增值税 10%", InvoiceLabel = "附加+10%",
            Children = ["环保附加 2 元/件", "销项税 10%"] });
        Add(new OTax { Name = "零税率（出口）", Use = OTaxUse.Sale, Type = OAmountType.Percent, Amount = 0, TaxGroup = "零税率", InvoiceLabel = "0% 出口",
            Invoice = [B("+20"), T(m, Out, 100)], Refund = [B("-20"), T(m, Out, 100)] });
        Add(new OTax { Name = "销项税 10%（收付实现制）", Use = OTaxUse.Sale, Type = OAmountType.Percent, Amount = 10, CashBasis = true, TransitionAccountId = m.AccByCode(Pend),
            TaxGroup = "增值税 10%", InvoiceLabel = "10%（收款时计税）",
            Invoice = [B("+10"), T(m, Out, 100, "+11")], Refund = [B("-10"), T(m, Out, 100, "-11")] });
        // Purchases
        Add(new OTax { Name = "进项税 10%", Use = OTaxUse.Purchase, Type = OAmountType.Percent, Amount = 10, TaxGroup = "增值税 10%", InvoiceLabel = "10%",
            Invoice = [B("+30"), T(m, In, 100, "+31")], Refund = [B("-30"), T(m, In, 100, "-31")] });
        Add(new OTax { Name = "进项税 10%（部分可抵扣）", Use = OTaxUse.Purchase, Type = OAmountType.Percent, Amount = 10, AnalyticCost = true, TaxGroup = "增值税 10%", InvoiceLabel = "10%（60% 可抵扣）",
            Invoice = [B("+30"), T(m, In, 60, "+31"), T(m, null, 40, "+32")], Refund = [B("-30"), T(m, In, 60, "-31"), T(m, null, 40, "-32")] });
        Add(new OTax { Name = "反向征收 10%", Use = OTaxUse.Purchase, Type = OAmountType.Percent, Amount = 10, TaxGroup = "反向征收", InvoiceLabel = "10% 反向征收",
            Invoice = [B("+40"), T(m, In, 100, "+31"), T(m, Rc, -100, "+41")], Refund = [B("-40"), T(m, In, 100, "-31"), T(m, Rc, -100, "-41")] });
        Add(new OTax { Name = "进项税 13%（停用）", Use = OTaxUse.Purchase, Type = OAmountType.Percent, Amount = 13, Active = false, TaxGroup = "增值税 13%", InvoiceLabel = "13%",
            Invoice = [B("+30"), T(m, In, 100, "+31")], Refund = [B("-30"), T(m, In, 100, "-31")] });

        c.FiscalPositions =
        [
            new OFiscalPosition
            {
                Name = "出口", AutoApply = true, Countries = ["SG", "US", "DE", "JP"],
                TaxMap = [new("销项税 10%", "零税率（出口）"), new("销项税 5%（含税价）", "零税率（出口）"), new("销项税组（附加 + 10%）", "零税率（出口）")],
                AccountMap = [new("600101", "600102")]
            },
            new OFiscalPosition
            {
                Name = "境外服务", AutoApply = true, Countries = ["GB", "IE"], VatRequired = true,
                TaxMap = [new("进项税 10%", "反向征收 10%")]
            },
            new OFiscalPosition { Name = "免税单位", TaxMap = [new("销项税 10%", "")] },
        ];

        c.Report =
        [
            new() { Box = "10", Name = "应税销售额", Tags = "10" },
            new() { Box = "11", Name = "销项税额", Tags = "11" },
            new() { Box = "14", Name = "固定金额附加", Tags = "14" },
            new() { Box = "20", Name = "出口销售额（零税率）", Tags = "20" },
            new() { Box = "30", Name = "采购额", Tags = "30" },
            new() { Box = "31", Name = "可抵扣进项税", Tags = "31" },
            new() { Box = "32", Name = "不可抵扣进项税（计入成本）", Tags = "32" },
            new() { Box = "40", Name = "反向征收采购额", Tags = "40" },
            new() { Box = "41", Name = "反向征收应交税额", Tags = "41" },
            new() { Box = "50", Name = "应交合计", Formula = "B11 + B14 + B41" },
            new() { Box = "60", Name = "应纳税额（应交 − 可抵扣）", Formula = "B50 - B31" },
        ];

        // Countries and fiscal positions on the contacts (Odoo picks one automatically by country and VAT no.).
        foreach (var (name, country) in new[] { ("华东机械", "CN"), ("上海钢材供应", "CN"), ("Pacific Trading", "SG"), ("Global Soft Ltd", "GB") })
            if (m.Contacts.FirstOrDefault(x => x.Name == name) is { } ct) ct.Country = country;
    }

    /// Sample invoices: the calculator offers them, and the demo posts a few in November.
    public static readonly (string Name, OInvoiceReq Req)[] Samples =
    [
        ("税组：环保附加（固定金额、影响后续税基）+ 10%", new("out_invoice", null, "华东机械", [new("设备配件", null, "600101", 10, 100, ["销项税组（附加 + 10%）"])])),
        ("含税价：5%，价格里已含税", new("out_invoice", null, "华东机械", [new("零售商品", null, "600101", 1, 1050, ["销项税 5%（含税价）"])])),
        ("出口：财政位置把 10% 换成零税率、收入科目换成出口收入", new("out_invoice", null, "Pacific Trading", [new("出口设备", null, "600101", 5, 2000, ["销项税 10%"])])),
        ("部分可抵扣进项：60% 进进项税，40% 计入费用", new("in_invoice", null, "上海钢材供应", [new("办公设备维修", null, "6602", 1, 1000, ["进项税 10%（部分可抵扣）"])])),
        ("反向征收：财政位置把进项税换成反向征收", new("in_invoice", null, "Global Soft Ltd", [new("境外软件订阅", null, "6602", 1, 20000, ["进项税 10%"])])),
        ("收付实现制：税先进过渡科目，收款时再计税", new("out_invoice", null, "华东机械", [new("咨询服务", null, "600104", 1, 8000, ["销项税 10%（收付实现制）"])])),
        ("客户退款：用退款分配表（−标签）", new("out_refund", null, "华东机械", [new("退回设备配件", null, "600101", 2, 100, ["销项税组（附加 + 10%）"])])),
    ];

    /// Post the samples in November 2026 (plus half a payment on the cash-basis one) so the tax report has numbers.
    public static void Post(GlBook gl)
    {
        var day = 10;
        foreach (var (_, req) in Samples.Where(s => !s.Name.StartsWith("含税价")))
            gl.PostOdooInvoice(req with { Date = new DateTime(2026, 11, day++) });
        var cash = gl.M.Odoo.Invoices.First(i => i.CashBasis.Count > 0);
        gl.PostOdooPayment(new(cash.No, Math.Round(cash.Total / 2, 2), new DateTime(2026, 11, 19)));
    }
}
