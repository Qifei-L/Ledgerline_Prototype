using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// DEMO, November 2026: five Model X SUVs imported from the US into the 外高桥 bonded car yard, through the purchase documents as a
/// user enters them: a USD purchase order (approved, received 11-17 at 7.10 with the VINs on the item tracking lines, invoiced 11-19
/// at 7.12), item charges on their own invoices (ocean freight and insurance in USD, customs duty 15%, consumption tax 5%, brokerage
/// and trucking), import VAT 13% as deductible input VAT (a full-VAT line on the customs invoice), the USD payment on 11-25 at 7.18
/// (realized FX loss), the month-end rate 7.20 (adjustment left to preview), and two cars sold on 11-26 at 450,000 each.
/// Landed cost per car 358,424.42 (the last one 358,424.43, the consumption tax's rounding cent).
public static class CarImportDemo
{
    static DateTime D(int m, int d) => new(2026, m, d);
    static LineReq Line(string item, decimal qty, decimal price, List<TrackReq>? tracking = null, string? serial = null) =>
        new(item, qty, price, null, null, 0, 0, null, Serial: serial, Tracking: tracking);
    static LineReq Charge(string no, decimal amount, string method, string receipt, string? vatProd = null) =>
        new(null, 1, amount, null, null, 0, 0, null, VatProdPostingGroup: vatProd, Charge: no, AssignMethod: method, AssignTo: [receipt]);

    const string Car = "进口汽车 Model X SUV", ImportVat = "进口增值税（海关代征）", Yard = "外高桥汽车仓";
    const string LoneStar = "Lone Star Auto Export LLC", Ocean = "Transpacific Ocean Lines Inc.", Marine = "Atlantic Marine Insurance Co.",
        Customs = "上海海关（关税）", Broker = "上海港通报关有限公司", Trucker = "沪安汽车物流有限公司", Dealer = "上海星辰汽车销售有限公司";
    static readonly string[] Vins = Enumerable.Range(101, 5).Select(n => $"1LSAX5E41TF000{n}").ToArray();

    public static void Load(GlBook gl)
    {
        Setup(gl);
        Documents(gl);
    }

    /// What the import needs set up first (2026-11-03): accounts, posting groups and setup rows, the car yard, item charges, the car and
    /// the import VAT item, the vendors and the dealer, the USD rates of the month.
    static void Setup(GlBook gl)
    {
        var m = gl.M;
        gl.M.Clock = D(11, 3).AddHours(9);
        foreach (var (code, name) in new[] { ("140501", "库存商品—进口汽车"), ("2001", "短期借款"), ("600105", "汽车销售收入"), ("640106", "汽车销售成本") })
            GlOps.AddGlAccount(gl, new(code, name));
        GlOps.PutGroup(m, new("gen-prod", "汽车", "整车（进口汽车）"));
        GlOps.PutGroup(m, new("inventory", "进口汽车", "进口整车"));
        GlOps.PutGroup(m, new("gen-prod", "进口增值税", "海关代征的进口增值税（全额税，不进成本）"));
        GlOps.PutGroup(m, new("vat-prod", "9%", "交通运输服务 9%"));
        GlOps.AddLocation(m, new(Yard));
        foreach (var loc in new[] { "", Yard, "主仓库" })
            GlOps.PutInventorySetup(m, new(loc, "进口汽车", "140501", "1409"));
        foreach (var bus in new[] { "境外", "国内", "" })
            GlOps.PutGeneralSetup(m, new(bus, "汽车", bus == "国内" ? "600105" : null, "640106", "1401", "1901", InvtAccrualInterim: "220202"));
        // International freight and insurance (the CIF part of an import) carry no Chinese VAT; trucking is a 9% transport service.
        GlOps.PutVatSetup(m, new("进口", "零税率", 0, "222101", "222102", VatIdentifier: "ZERO",
            VatClause: "国际运输及其保险（进口货物的 CIF 部分），不征中国增值税；进口增值税由海关按 CIF 计征"));
        GlOps.PutVatSetup(m, new("国内一般", "9%", 9, "222101", "222102", VatIdentifier: "VAT9"));
        InventoryCostOps.PutCharge(m, "CONSUMPTION", new("进口消费税", "附加费", "不征税"));
        InventoryCostOps.PutCharge(m, "TRUCKING", new("国内陆运", "附加费", "9%"));
        InventoryCostOps.PutCharge(m, "BROKERAGE", new("港杂和报关代理费", "附加费", "6%"));
        GlOps.AddItem(m, new(Car, "辆", Type: "inventory", CostingMethod: "specific", TrackingCode: "serial", GenProdPostingGroup: "汽车",
            InventoryPostingGroup: "进口汽车", VatProdPostingGroup: "13%", UnitPrice: 450000, PriceProfitCalc: "none"));
        GlOps.AddItem(m, new(ImportVat, "次", Type: "service", GenProdPostingGroup: "进口增值税", VatProdPostingGroup: "全额"));
        GlOps.AddContact(m, new(LoneStar, GenBusPostingGroup: "境外", VatBusPostingGroup: "进口", VendorPostingGroup: "国外供应商", Country: "US",
            CurrencyCode: "USD", PaymentTermsCode: "60天", VatRegistrationNo: "US-EIN-76-0000001"));
        GlOps.AddContact(m, new(Ocean, GenBusPostingGroup: "境外", VatBusPostingGroup: "进口", VendorPostingGroup: "国外供应商", Country: "US",
            CurrencyCode: "USD", PaymentTermsCode: "30天", VatRegistrationNo: "US-EIN-95-0000002"));
        GlOps.AddContact(m, new(Marine, GenBusPostingGroup: "境外", VatBusPostingGroup: "进口", VendorPostingGroup: "国外供应商", Country: "US",
            CurrencyCode: "USD", PaymentTermsCode: "30天", VatRegistrationNo: "US-EIN-13-0000003"));
        GlOps.AddContact(m, new(Broker, GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", VendorPostingGroup: "国内供应商", Country: "CN",
            PaymentTermsCode: "30天", VatRegistrationNo: "91310115DEMO00021B"));
        GlOps.AddContact(m, new(Trucker, GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", VendorPostingGroup: "国内供应商", Country: "CN",
            PaymentTermsCode: "30天", VatRegistrationNo: "91310115DEMO00022C"));
        GlOps.AddContact(m, new(Dealer, GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", CustomerPostingGroup: "国内客户", Country: "CN",
            PaymentTermsCode: "30天", VatRegistrationNo: "91310115DEMO00023D"));
        FinanceOps.PutRates(m, "USD", [new(D(11, 17), 7.10m), new(D(11, 19), 7.12m), new(D(11, 25), 7.18m), new(D(11, 30), 7.20m)]);
    }

    static void Documents(GlBook gl)
    {
        var m = gl.M;
        // 1. The order: 5 cars × USD 40,000, approved (BUYER → MANAGER → CFO), received 11-17 with the VINs, invoiced 11-19.
        gl.M.Clock = D(11, 5).AddHours(10);
        var po = gl.EnterDraft(new(PurchDocType.Order, LoneStar, D(11, 5),
            [Line(Car, 5, 40000, Vins.Select(v => new TrackReq(Serial: v)).ToList())], Yard));
        gl.ReleaseOrApprove(po);
        gl.M.Clock = D(11, 17).AddHours(15);
        var receipt = gl.PostDraftOn(po, D(11, 17), "receive", "LSAE-BL-26-0457").Single();
        gl.M.Clock = D(11, 19).AddHours(11);
        var invoice = gl.PostDraftOn(po, D(11, 19), "invoice", "LSAE-INV-26-0457").Single();

        // 2. Item charges on their own invoices, each assigned to the receipt by amount (the five cars cost the same: a fifth each).
        GlDoc Bill(string vendor, DateTime date, string ext, params LineReq[] lines) =>
            gl.PostPurchase(new(PurchDocType.Invoice, vendor, date, lines.ToList(), Yard, VendorInvoiceNo: ext));
        var freight = Bill(Ocean, D(11, 19), "TOL-FR-26-1119", Charge("FREIGHT", 6000, "amount", receipt.No, "零税率"));
        var insurance = Bill(Marine, D(11, 19), "AMI-PO-26-0311", Charge("INSURANCE", 1000, "amount", receipt.No, "零税率"));
        // Customs value (CIF) = (200,000 + 6,000 + 1,000) USD × 7.12 = 1,473,840.00; duty 15%; consumption tax 5% on (CIF + duty) / (1 − 5%);
        // import VAT 13% on CIF + duty + consumption tax, all VAT (a full-VAT line with the customs' base), deductible input VAT.
        const decimal cif = 1473840m;
        var duty = Money.Round(cif * 0.15m);
        var consumption = Money.Round((cif + duty) / 0.95m * 0.05m);
        var vatBase = cif + duty + consumption;
        gl.M.Clock = D(11, 20).AddHours(10);
        var dutyBill = Bill(Customs, D(11, 20), "海关专用缴款书 2611-0815-A01", Charge("CUSTOMS", duty, "amount", receipt.No));
        var taxBill = Bill(Customs, D(11, 20), "海关专用缴款书 2611-0815-L04", Charge("CONSUMPTION", consumption, "amount", receipt.No),
            new(ImportVat, 1, Money.Round(vatBase * 0.13m), null, null, 0, 0, null, VatBaseAmount: vatBase));
        gl.M.Clock = D(11, 21).AddHours(14);
        Bill(Broker, D(11, 21), "GT-FP-26110021", Charge("BROKERAGE", 3000, "amount", receipt.No));
        Bill(Trucker, D(11, 21), "HA-FP-26110037", Charge("TRUCKING", 5000, "amount", receipt.No));

        // 3. Customs is paid at once (立即付款) from 工行; the USD bills from a short-term USD loan into 中行美元户 (11-24),
        //    paid 11-25 at 7.18: realized FX loss (200,000 + 6,000) × 0.06 = 12,360. The insurance stays open (30 days).
        gl.PostPayment(new(dutyBill.No, D(11, 20), "工行"));
        gl.PostPayment(new(taxBill.No, D(11, 20), "工行"));
        gl.M.Clock = D(11, 24).AddHours(10);
        gl.Batch("借款", create: true);
        gl.AddJournalLine("借款", new JournalLineReq(D(11, 24), null, null, "BOC-STL-2611-07", "bank", "中行美元户", "中国银行短期美元借款（进口汽车付汇）",
            206000, "gl", "2001", CurrencyCode: "USD"));
        gl.PostJournal("借款");
        gl.M.Clock = D(11, 25).AddHours(10);
        gl.PostPayment(new(invoice.No, D(11, 25), "中行美元户"));
        gl.PostPayment(new(freight.No, D(11, 25), "中行美元户"));

        // 4. Two cars sold (specific costing: each leaves at its own landed cost).
        gl.M.Clock = D(11, 26).AddHours(15);
        var sale = GlOps.Post(gl, new("sale", D(11, 26), Dealer, Yard, null, [Line(Car, 1, 450000, serial: Vins[0]), Line(Car, 1, 450000, serial: Vins[4])]));
        gl.AdjustCost([GlOps.FindItem(m, Car).Id]);

        gl.Notes.Add($"进口汽车（{Car}，按序列号追踪、个别计价）：采购订单 11-05 经 BUYER → MANAGER → CFO 审批；11-17 按 7.10 收货 {receipt.No}（5 辆，车架号 {Vins[0]}–{Vins[4][^3..]}，"
            + $"预期成本 5 × 284,000 记 1409 / 220202），11-19 按 7.12 开票 {invoice.No}（USD 200,000，冲回暂估，实际 5 × 284,800）。"
            + $"附加费各自开票、按金额分配到收货：海运费 {freight.No} USD 6,000、保险 {insurance.No} USD 1,000（各 × 7.12），关税 {dutyBill.No} {duty:N2}（CIF {cif:N2} × 15%），"
            + $"消费税 {taxBill.No} {consumption:N2}（(CIF + 关税) ÷ 95% × 5%，最后一辆多 0.01），报关港杂 3,000（6%），国内陆运 5,000（9%）。每辆到岸成本 358,424.42，最后一辆 358,424.43，"
            + $"5 辆合计 1,792,122.11。进口增值税 {Money.Round(vatBase * 0.13m):N2}（13% × {vatBase:N2}）在 {taxBill.No} 上用「全额」行记进项税，不进成本。"
            + $"海关 11-20 从工行付清（立即付款）；11-24 借中行短期美元借款 USD 206,000（2001），11-25 按 7.18 付 Lone Star 和 Transpacific，已实现汇兑损失 12,360；"
            + $"保险费 USD 1,000 未付，11-30 汇率 7.20 的调整（未实现损失 80）只在汇率调整里预览。11-26 {sale.No} 卖出 {Vins[0][^3..]} 和 {Vins[4][^3..]} 两辆（各 450,000），"
            + "销售成本 716,848.85；在库 3 辆 1,075,273.26。看 应付 › 已过账采购发票、已过账审批分录，存货 › 商品分类账分录（序列号）和附加费明细。");
    }
}
