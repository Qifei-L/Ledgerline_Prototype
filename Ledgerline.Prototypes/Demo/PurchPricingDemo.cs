using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// 采购价格和折扣、商品参考、商品变体 setup for a fresh book (PurchPricing.cs). Master data only.
/// - Accounts 640107 采购发票折扣 / 640108 采购行折扣 on the general posting setup goods rows, 640109 采购服务费 as the vendor posting
///   groups' 服务费科目; 采购和应付设置 stays 无折扣 (discounts reduce the cost).
/// - A FIFO item 瓷砖 with variants 60X60 / 80X80, sold by the 平方米 and bought by the 箱 (1.44 平方米), no stock.
/// - Price lists: Golden Cement (a quantity break, a per-袋 price, a 3% discount from 100 吨), 所有供应商 (base prices, a December
///   promotion), Siam Steel Coil (进口钢卷 with a 2% discount from 50 吨).
/// - 供应商发票折扣 for Golden Cement: 2% from 20,000, 3% from 50,000; its 发票折扣代码 is its vendor no. already.
/// - 商品供应商目录 / 商品参考: Golden Cement's item numbers for 水泥 (吨 and 袋) and 瓷砖 by variant, a bar code for 水泥.
public static class PurchPricingDemo
{
    public static void Seed(GlBook gl)
    {
        var m = gl.M;
        if (m.Items.Any(i => i.Name == "瓷砖")) return;
        foreach (var (code, name) in new[] { ("640107", "采购折扣—发票折扣"), ("640108", "采购折扣—行折扣"), ("640109", "采购费用—供应商服务费") })
            if (m.Accounts.All(a => a.Code != code)) GlOps.AddGlAccount(gl, new(code, name));
        foreach (var g in m.GeneralSetups.Where(g => g.GenBus != "" && g.GenProd is "商品" or "农产品").ToList())
            GlOps.PutGeneralSetup(m, new(g.GenBus, g.GenProd, PurchInvDisc: "640107", PurchLineDisc: "640108"));
        foreach (var g in m.VendorGroups) g.ServiceChargeAccId = m.AccByCode("640109");

        var tile = GlOps.AddItem(m, new("瓷砖", "平方米", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10", CostingMethod: "fifo"));
        GlOps.SetItem(m, tile, new("瓷砖", UnitPrice: 14, PriceProfitCalc: "none", UnitsOfMeasure: [new("箱", 1.44m)]));
        gl.AddVariant(tile, "60X60").Description = "瓷砖 600 × 600 mm";
        gl.AddVariant(tile, "80X80").Description = "瓷砖 800 × 800 mm";

        string VendorNo(string name) => m.Contacts.First(c => c.IsVendor && c.Name == name).Vend.No;
        var golden = VendorNo("Golden Cement Co., Ltd.");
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
        var v1 = List("Golden Cement 采购价格", PriceSourceType.Vendor, golden);
        v1.AllowUpdatingDefaults = true;
        Line(v1, "水泥", 160);
        Line(v1, "水泥", 155, minQty: 50);
        Line(v1, "水泥", 8.2m, uom: "袋");
        Line(v1, "水泥", 0, disc: 3, minQty: 100, type: PriceAmountType.Discount);
        Line(v1, "瓷砖", 8.5m, variant: "60X60");
        Line(v1, "瓷砖", 10.5m, variant: "80X80");
        v1.Status = PriceStatus.Active;
        var all = List("所有供应商 采购价格", PriceSourceType.AllVendors, "");
        all.AllowUpdatingDefaults = true;
        Line(all, "水泥", 165);
        Line(all, "水泥", 158, from: new(2026, 12, 1), to: new(2026, 12, 31));
        Line(all, "瓷砖", 9);
        all.Status = PriceStatus.Active;
        var coil = List("Siam Steel Coil 采购价格", PriceSourceType.Vendor, VendorNo("Siam Steel Coil Co., Ltd."));
        Line(coil, "进口钢卷", 500);
        Line(coil, "进口钢卷", 0, disc: 2, minQty: 50, type: PriceAmountType.Discount);
        coil.Status = PriceStatus.Active;

        foreach (var (min, pct) in new[] { (0m, 0m), (20000m, 2m), (50000m, 3m) })
            p.VendorInvoiceDiscs.Add(new VendorInvoiceDisc { Id = p.NextId(), Code = golden, MinimumAmount = min, DiscountPct = pct });

        var cement = GlOps.FindItem(m, "水泥");
        var cat = new ItemVendor { Id = p.NextId(), VendorNo = golden, ItemNo = cement.No, LeadTimeCalculation = "7D", VendorItemNo = "GC-OPC-42.5" };
        p.ItemVendors.Add(cat);
        gl.SyncVendorReference(cat, null);
        foreach (var (item, variant, uom, type, typeNo, refNo, desc) in new[]
        {
            (cement.No, "", "袋", ItemRefType.Vendor, golden, "GC-OPC-42.5-B50", "OPC 42.5 水泥（50 公斤袋装）"),
            (cement.No, "", "", ItemRefType.BarCode, "", "8846001234567", ""),
            (tile.No, "60X60", "", ItemRefType.Vendor, golden, "GC-TILE-6060", "瓷砖 600×600（Golden Cement 编号）"),
            (tile.No, "80X80", "", ItemRefType.Vendor, golden, "GC-TILE-8080", "瓷砖 800×800（Golden Cement 编号）"),
        })
            p.ItemReferences.Add(new ItemReference { Id = p.NextId(), ItemNo = item, VariantCode = variant, UnitOfMeasure = uom, ReferenceType = type, ReferenceTypeNo = typeNo, ReferenceNo = refNo, Description = desc });
    }
}
