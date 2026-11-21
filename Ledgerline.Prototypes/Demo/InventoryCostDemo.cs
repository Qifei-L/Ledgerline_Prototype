using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// DEMO: item charges (商品附加费) on an imported steel batch, and a receipt invoiced in the next month (货到票未到).
/// VAT is placed so that the tax amounts of the existing returns stay the same: the goods vendor is foreign (0%, the import VAT
/// is customs' business), international freight is zero-rated, customs duty is not VAT, and the steel is exported (0%).
public static class InventoryCostDemo
{
    static DateTime D(int y, int m, int d) => new(y, m, d);
    static LineReq L(string item, decimal qty, decimal price) => new(item, qty, price, null, null, 0, 0, null);

    const string Cr = "进口冷轧钢卷", Ss = "进口不锈钢板", Pipe = "镀锌钢管";
    const string Mill = "Overseas Steel Mill Ltd.", Forwarder = "远航国际货运代理", Customs = "上海海关（关税）";

    /// Starter data: interim accounts and expected cost posting, item charges and their posting setup, the steel items' weights,
    /// the vendors of the import story.
    public static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.PutGroup(m, new("gen-prod", "附加费", "商品附加费（运费、保险、关税、装卸）"));
        GlOps.PutGroup(m, new("vat-bus", "进口", "境外供应商的进口货物（发票不含中国增值税）"));
        GlOps.PutGroup(m, new("vat-prod", "零税率", "国际运输服务（零税率）"));
        GlOps.PutGroup(m, new("vat-prod", "不征税", "不征增值税（关税等）"));
        GlOps.PutVatSetup(m, new("进口", "13%", 0, "222101", "222102", VatIdentifier: "IMP0", VatClause: "进口货物的增值税由海关征收"));
        GlOps.PutVatSetup(m, new("国内一般", "零税率", 0, "222101", "222102", VatIdentifier: "ZERO", VatClause: "国际运输服务适用增值税零税率"));
        GlOps.PutVatSetup(m, new("国内一般", "不征税", 0, "222101", "222102", VatIdentifier: "NOVAT"));
        GlOps.PutVatSetup(m, new("海关", "不征税", 0, "222101", "222102", VatIdentifier: "NOVAT", VatClause: "关税不是增值税"));
        // A foreign goods vendor posts its goods with the 境外 business group.
        GlOps.PutGeneralSetup(m, new("境外", "钢材", null, "640103", "1401", "1901"));
        // Item charges: the invoice debits the purchase account 1401; the assignment debits inventory and credits 直接成本应用 1408,
        // its own account (BC: Direct Cost Applied is not the Purch. Account, so the Inventory – G/L reconciliation adds up).
        GlOps.AddGlAccount(gl, new("1408", "直接成本应用"));
        foreach (var bus in new[] { "国内", "境外" })
            GlOps.PutGeneralSetup(m, new(bus, "附加费", null, null, "1401", null, DirectCostApplied: "1408"));
        InventoryCostOps.StarterInterim(gl, ("1409", "存货（暂估）"), ("220202", "应付账款—暂估"));
        foreach (var (no, desc, vat) in new[] { ("FREIGHT", "运费", "6%"), ("INSURANCE", "保险", "6%"), ("CUSTOMS", "关税", "不征税"), ("HANDLING", "装卸", "6%") })
            InventoryCostOps.PutCharge(m, no, new(desc, "附加费", vat));

        // Steel by the ton: 1,000 kg a ton, about 0.127 m³ a ton.
        GlOps.SetItem(m, GlOps.FindItem(m, "热轧钢板"), new("热轧钢板", GrossWeight: 1000, NetWeight: 1000, UnitVolume: 0.127m));
        foreach (var name in new[] { Cr, Ss, Pipe })
            GlOps.AddItem(m, new(name, "吨", Template: "钢材", GrossWeight: 1000, NetWeight: 1000, UnitVolume: 0.127m));

        GlOps.AddContact(m, new(Mill, GenBusPostingGroup: "境外", VatBusPostingGroup: "进口", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "KR-DEMO-0008", Country: "KR", PaymentTermsCode: "60天"));
        GlOps.AddContact(m, new(Forwarder, GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "91310000DEMO00009F", Country: "CN", PaymentTermsCode: "30天"));
        // Customs is paid at once: 立即付款 (due on the document date).
        FinanceOps.PutPaymentTerms(m, "立即付款", new("立即付款", "0D"));
        GlOps.AddContact(m, new(Customs, GenBusPostingGroup: "国内", VatBusPostingGroup: "海关", VendorPostingGroup: "国内供应商", Country: "CN",
            PaymentTermsCode: "立即付款"));
    }

    /// October (while October is open): a purchase order approved, received with its expected cost, invoiced at the same price; part exported.
    public static void October(GlBook gl)
    {
        var po = gl.EnterDraft(new(PurchDocType.Order, Mill, D(2026, 10, 1), [L(Cr, 60, 4000), L(Ss, 40, 9000)], "主仓库"));
        gl.ReleaseOrApprove(po);
        gl.PostDraftOn(po, D(2026, 10, 8), "receive", "OSM-DN-2610");
        gl.PostDraftOn(po, D(2026, 10, 15), "invoice", "OSM-INV-2610");
        GlOps.Post(gl, new("sale", D(2026, 10, 20), "Pacific Trading", "主仓库", null, [L(Cr, 20, 4800), L(Ss, 10, 10500)], ExternalDocNo: "PT-PO-1020"));
    }

    /// November / December (October closed for posting): a second export, the forwarder's and customs' invoices assigned to the
    /// October receipt, Adjust Cost for the two steel items; then the 货到票未到 case.
    public static void NovemberDecember(GlBook gl)
    {
        var m = gl.M;
        var rc = gl.Docs.First(d => d.Posted && d.Kind == GlKind.PurchaseReceipt && d.ExtDocNo == "OSM-DN-2610").No;
        GlOps.Post(gl, new("sale", D(2026, 11, 10), "Pacific Trading", "主仓库", null, [L(Cr, 25, 4800), L(Ss, 15, 10500)], ExternalDocNo: "PT-PO-1110"));
        gl.PostPurchase(new(PurchDocType.Invoice, Forwarder, D(2026, 11, 12),
            [new(null, 1, 15000, null, null, 0, 0, null, VatProdPostingGroup: "零税率", Charge: "FREIGHT", AssignMethod: "weight", AssignTo: [rc])],
            "主仓库", VendorInvoiceNo: "YH-2611-088"));
        gl.PostPurchase(new(PurchDocType.Invoice, Customs, D(2026, 11, 14),
            [new(null, 1, 36000, null, null, 0, 0, null, Charge: "CUSTOMS", AssignMethod: "amount", AssignTo: [rc])],
            "主仓库", VendorInvoiceNo: "海关缴款书 2611-0042"));
        gl.AdjustCost([GlOps.FindItem(m, Cr).Id, GlOps.FindItem(m, Ss).Id]);

        // 货到票未到: ordered and received 11-28 at the order price; one part exported 12-01; the invoice comes 12-05 at 5,050:
        // the order is reopened, the cost changed, approved again and invoiced.
        var po = gl.EnterDraft(new(PurchDocType.Order, "上海钢材供应", D(2026, 11, 25), [L(Pipe, 20, 5000)], "主仓库"));
        gl.ReleaseOrApprove(po);
        var pipe = gl.PostDraftOn(po, D(2026, 11, 28), "receive", "SHGC-DN-1128").Single();
        GlOps.Post(gl, new("sale", D(2026, 12, 1), "Pacific Trading", "主仓库", null, [L(Pipe, 8, 6500)], ExternalDocNo: "PT-PO-1201"));
        gl.Reopen(po);
        po.Lines[0].DirectUnitCost = 5050;
        po.DocumentDate = D(2026, 12, 5);
        gl.ReleaseOrApprove(po);
        gl.PostDraftOn(po, D(2026, 12, 5), "invoice", "SHGC-INV-1205");
        gl.AdjustCost([GlOps.FindItem(m, Pipe).Id]);

        gl.Notes.Add($"商品附加费：{Mill} 10-08 收货 {rc}（冷轧钢卷 60 吨 × 4,000，不锈钢板 40 吨 × 9,000，先记预期成本到 1409 / 220202），10-15 按收货行开票，"
            + "同价，冲回暂估、记实际成本。10-20、11-10 出口给 Pacific Trading（冷轧 20 + 25 吨，不锈 10 + 15 吨）。11-12 货代运费 15,000 按重量分配（60% / 40%：9,000 / 6,000），"
            + "11-14 关税 36,000 按金额分配（240,000 : 360,000 → 14,400 / 21,600）。单位成本：冷轧 4,000 → (240,000 + 9,000 + 14,400) / 60 = 4,390；"
            + "不锈 9,000 → (360,000 + 6,000 + 21,600) / 40 = 9,690。11-14 只对这两个商品调整成本：已卖的冷轧 45 吨 × 390 = 17,550（10 月那笔 7,800 记在允许过账的第一天 11-01，"
            + "11 月那笔 9,750 记 11-10），不锈 25 吨 × 690 = 17,250（6,900 记 11-01，10,350 记 11-10）；剩下冷轧 15 吨 65,850、不锈 15 吨 145,350。看 存货 › 入库成本明细、附加费明细。");
        gl.Notes.Add($"货到票未到：上海钢材供应 11-28 收镀锌钢管 20 吨 {pipe.No}，按订单价 5,000 记预期成本 100,000（借 1409 存货（暂估），贷 220202 应付账款—暂估），"
            + "所以 11-30 的资产负债表上有暂估；12-01 出口 8 吨，成本按 5,000 记 40,000；12-05 发票单价 5,050（101,000 + 13% 税），冲回暂估、记实际成本，"
            + "差额 1,000 留在存货里；调整成本把已卖 8 吨的差额 8 × 50 = 400 补进 12-01 的销售成本，剩 12 吨 60,600。看 存货 › 收货未开票、存货估值（11-30 和 12-31）。");
    }
}
