using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// 采购价格和折扣、商品参考、商品变体 demo data for a fresh CN book (PurchPricing.cs). Master data only — nothing is posted, so every
/// demo posting stays as it was; books saved before this part get nothing (BcMaster.Pricing stays null).
/// - Accounts 640107 采购发票折扣 / 640108 采购行折扣 on the general posting setup (国内 / 出口 / 境外 × 钢材 / 贵金属 / 成品), 640109 采购服务费
///   as the vendor posting groups' 服务费科目; 采购和应付设置 stays 无折扣 (the CN practice: discounts reduce the cost).
/// - A new FIFO item 法兰螺栓 (10012) with variants M8 / M10, no stock.
/// - Price lists: P00001 上海钢材供应 (vendor prices with a quantity break, a per-箱 price, variant prices, a 3% discount on 热轧钢板 from 10 t),
///   P00002 所有供应商 (base prices, a December promotion, an LCY price for 进口不锈钢板), P00003 Overseas Steel Mill in USD.
/// - 供应商发票折扣 V00010: 2% from 50,000, 3% from 100,000 (CNY); the vendor's 发票折扣代码 is V00010 already.
/// - 商品供应商目录 / 商品参考: 上海钢材供应's item numbers for 精密轴承 (件 and 箱) and 法兰螺栓 M8 / M10, a bar code for 精密轴承.
public static class PurchPricingDemo
{
    public static void Seed(GlBook gl)
    {
        var m = gl.M;
        if (m.Pricing != null || m.Items.Any(i => i.Name == "法兰螺栓")) return;
        foreach (var (code, name) in new[] { ("640107", "采购折扣—发票折扣"), ("640108", "采购折扣—行折扣"), ("640109", "采购费用—供应商服务费") })
            if (m.Accounts.All(a => a.Code != code)) GlOps.AddGlAccount(gl, new(code, name));
        foreach (var g in m.GeneralSetups.Where(g => g.GenBus != "" && g.GenProd is "钢材" or "贵金属" or "成品").ToList())
            GlOps.PutGeneralSetup(m, new(g.GenBus, g.GenProd, PurchInvDisc: "640107", PurchLineDisc: "640108"));
        foreach (var g in m.VendorGroups) g.ServiceChargeAccId = m.AccByCode("640109");

        var bolt = GlOps.AddItem(m, new("法兰螺栓", "件", Template: "成品", CostingMethod: "fifo"));
        GlOps.SetItem(m, bolt, new("法兰螺栓", UnitPrice: 6, PriceProfitCalc: "none", UnitsOfMeasure: [new("盒", 100)]));
        gl.AddVariant(bolt, "M8").Description = "法兰螺栓 M8 × 30";
        gl.AddVariant(bolt, "M10").Description = "法兰螺栓 M10 × 40";

        var p = gl.PpEdit();
        PriceListHeader List(string desc, PriceSourceType type, string source, string currency = "")
        {
            var h = gl.NewPriceList();
            h.Description = desc; h.SourceType = type; h.SourceNo = source; h.CurrencyCode = currency;
            return h;
        }
        void Line(PriceListHeader h, string item, decimal cost, decimal disc = 0, decimal minQty = 0, string uom = "", string variant = "",
            PriceAmountType type = PriceAmountType.Any, DateTime? from = null, DateTime? to = null)
        {
            var l = gl.NewPriceListLine(h);
            l.ItemNo = GlOps.FindItem(m, item).No; l.DirectUnitCost = cost; l.LineDiscountPct = disc; l.MinimumQuantity = minQty;
            l.UnitOfMeasure = uom; l.VariantCode = variant; l.AmountType = type;
            if (from != null || to != null) { l.StartingDate = from; l.EndingDate = to; }
        }
        var v1 = List("上海钢材供应 采购价格", PriceSourceType.Vendor, "V00010");
        v1.AllowUpdatingDefaults = true;
        Line(v1, "精密轴承", 78);
        Line(v1, "精密轴承", 75, minQty: 100);
        Line(v1, "精密轴承", 3600, uom: "箱");
        Line(v1, "热轧钢板", 0, disc: 3, minQty: 10, type: PriceAmountType.Discount);
        Line(v1, "法兰螺栓", 2.5m, variant: "M8");
        Line(v1, "法兰螺栓", 3.2m, variant: "M10");
        v1.Status = PriceStatus.Active;
        var all = List("所有供应商 采购价格", PriceSourceType.AllVendors, "");
        all.AllowUpdatingDefaults = true;
        Line(all, "精密轴承", 80);
        Line(all, "精密轴承", 76, from: new(2026, 12, 1), to: new(2026, 12, 31));
        Line(all, "法兰螺栓", 3);
        Line(all, "进口不锈钢板", 8000);
        all.Status = PriceStatus.Active;
        var usd = List("Overseas Steel Mill 美元价格", PriceSourceType.Vendor, "V00040", "USD");
        Line(usd, "进口不锈钢板", 1100);
        Line(usd, "进口不锈钢板", 0, disc: 2, minQty: 20, type: PriceAmountType.Discount);
        usd.Status = PriceStatus.Active;

        foreach (var (min, pct) in new[] { (0m, 0m), (50000m, 2m), (100000m, 3m) })
            p.VendorInvoiceDiscs.Add(new VendorInvoiceDisc { Id = p.NextId(), Code = "V00010", MinimumAmount = min, DiscountPct = pct });

        var bearing = GlOps.FindItem(m, "精密轴承");
        var cat = new ItemVendor { Id = p.NextId(), VendorNo = "V00010", ItemNo = bearing.No, LeadTimeCalculation = "5D", VendorItemNo = "SG-BRG-6204" };
        p.ItemVendors.Add(cat);
        gl.SyncVendorReference(cat, null);
        foreach (var (item, variant, uom, type, typeNo, refNo, desc) in new[]
        {
            (bearing.No, "", "箱", ItemRefType.Vendor, "V00010", "SG-BRG-6204-B50", "6204 轴承（50 件装）"),
            (bearing.No, "", "", ItemRefType.BarCode, "", "6901234567892", ""),
            (bolt.No, "M8", "", ItemRefType.Vendor, "V00010", "SG-BOLT-M8", "法兰螺栓 M8×30（上钢编号）"),
            (bolt.No, "M10", "", ItemRefType.Vendor, "V00010", "SG-BOLT-M10", "法兰螺栓 M10×40（上钢编号）"),
        })
            p.ItemReferences.Add(new ItemReference { Id = p.NextId(), ItemNo = item, VariantCode = variant, UnitOfMeasure = uom, ReferenceType = type, ReferenceTypeNo = typeNo, ReferenceNo = refNo, Description = desc });
    }
}
