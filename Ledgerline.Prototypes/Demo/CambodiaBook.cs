using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// Cambodia (books in USD, return filed in KHR): the company's master data and setup only, no business data (no posted documents,
/// ledger entries, drafts, journal lines or opening balances; items have no stock).
/// - VAT 10%, 0% export, non-taxable supplies, entertainment input VAT not creditable, reverse charge on services from non-residents
///   (Sub-Decree 49/2024), imports: the foreign supplier's invoice carries no VAT, GDCE collects the import VAT as a full-VAT line.
/// - WHT 10% rent / 15% services to unregistered residents / 14% non-residents.
/// - Expected cost posted to G/L: inventory / accrual / COGS interim accounts; item charges with their own Direct Cost Applied account.
/// - Payment terms, reminder and finance charge terms, payment tolerance, a THB currency with rates, number series for serials / lots.
public static class CambodiaBook
{
    const string Steel = "Siam Steel Coil Co., Ltd.", Gdce = "海关总署（GDCE）", Coil = "进口钢卷", ImportVat = "进口增值税（海关征收）";

    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", "银行存款（ABA Bank）"), ("1122", "应收账款"), ("1123", "预付账款"), ("1401", "商品采购"), ("1405", "库存商品"), ("1408", "直接成本应用"),
        ("2202", "应付账款"), ("2241", "其他应付款"),
        ("222101", "销项税（Output VAT）"), ("222102", "进项税（Input VAT）"), ("222103", "应交增值税（结算）"), ("222104", "反向征收增值税（境外服务）"),
        ("222121", "应交预扣税—居民"), ("222122", "应交预扣税—非居民"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入"), ("6051", "其他业务收入—催款手续费"),
        ("640101", "销售成本"), ("640190", "销售成本（暂估）"), ("6602", "管理费用"), ("660201", "管理费用—招待费"), ("660202", "管理费用—租金"),
        ("660203", "管理费用—专业服务费"), ("660204", "管理费用—境外 IT 服务"),
        ("660301", "财务费用—利息收支"), ("660302", "财务费用—汇兑损益（已实现）"), ("660303", "财务费用—汇兑损益（未实现）"),
        ("660304", "财务费用—现金折扣"), ("660305", "财务费用—银行手续费"), ("660306", "财务费用—付款容差"),
    ], "ABA Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Terms(gl);
        Setup(gl);
        Inventory(gl);
        // Approval users (BUYER → MANAGER → CFO, DEPUTY as substitute) and the purchase order / invoice workflows (Approvals.cs).
        _ = gl.Appr;
        gl.CreateVatPeriods(2026);
        gl.M.Clock = null;
        gl.Notes.Add("柬埔寨公司：账用美元（USD，两位小数）记，月度申报用瑞尔（KHR，0 位小数）：公司信息里设了申报币种 KHR、汇率来源 NBC，取期间最后一天（或之前最近一天）的汇率；每条分录换成瑞尔舍入后再汇总。");
        gl.Notes.Add("只有主数据和设置：科目表、过账组和过账设置、增值税和预扣税设置、增值税报表、付款条件、币种和汇率、仓库和库位、往来方、商品、附加费、银行账户、审批用户和工作流、财务报表。没有过账单据和分录，商品都是 0 库存。");
        gl.Notes.Add("增值税看 税务 › 增值税报表（月度申报，可切换申报币种）；P2 预缴利润税 = 营业额 × 1%；V12 取上期申报的 V14（留抵结转）。进口：境外供应商的发票不带柬埔寨增值税（进口 × VAT10，0%）；"
            + "海关（GDCE）的关税用附加费 CUSTOMS 分配到入库、进成本；进口增值税用商品「" + ImportVat + "」（海关 × 进口VAT，全额税）的行记进项税，整行都是税、不进成本（增值税基数 = 海关完税价格 + 关税）。");
        gl.Notes.Add("待定：反向征收的进项税（V9）现在当月可抵扣，所有者还没定。");
    }

    /// Payment terms, reminder / finance charge terms, payment tolerance and a THB currency (before the contacts that use them).
    static void Terms(GlBook gl)
    {
        var m = gl.M;
        FinanceOps.PutPaymentTerms(m, "立即付款", new("立即付款", "0D"));
        FinanceOps.PutPaymentTerms(m, "COD", new("货到付款", "0D"));
        FinanceOps.PutPaymentTerms(m, "30天", new("30 天内付款", "30D"));
        FinanceOps.PutPaymentTerms(m, "60天", new("60 天内付款", "60D"));
        FinanceOps.PutPaymentTerms(m, "2%10天净30", new("10 天内付款折扣 2%，30 天内付清", "30D", "10D", 2));
        FinanceOps.PutReminderTerms(m, "标准", new("标准催款：三级", 3, [new("5D", "7D", 5), new("7D", "7D", 10), new("7D", "7D", 20)]));
        FinanceOps.PutFinChargeTerms(m, "1.5%月", new("逾期利息每 30 天 1.5%", 1.5m, 30, "5D", 0, 1, "15D"));
        FinanceOps.SetTolerance(m, new(0.5m, 1));
        FinanceOps.PutCurrency(m, "THB", new("泰铢", 2, "660303", "660302", "660303", "660302"));
        FinanceOps.PutRates(m, "THB", [new(new DateTime(2026, 10, 1), 0.0280m), new(new DateTime(2026, 11, 1), 0.0283m)]);
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new("金边仓"));
        foreach (var g in new[] { "国内客户", "国外客户" })
        {
            GlOps.PutPartyGroup(m, m.CustomerGroups, new(g, "1122"));
            FinanceOps.PutGroup(m, true, new(g, "1122", "660304", "660304", "660306", "660306", "660301", "6051"));
        }
        foreach (var g in new[] { "国内供应商", "国外供应商" })
        {
            GlOps.PutPartyGroup(m, m.VendorGroups, new(g, "2202"));
            FinanceOps.PutGroup(m, false, new(g, "2202", "660304", "660304", "660306", "660306"));
        }
        foreach (var loc in new[] { "", "金边仓" }) GlOps.PutInventorySetup(m, new(loc, "商品", "1405"));
        foreach (var bus in new[] { "国内", "出口", "境外", "" })
        {
            var sales = bus == "出口" ? "600102" : bus == "" ? null : "600101";
            GlOps.PutGeneralSetup(m, new(bus, "商品", sales, "640101", "1401", "640101"));
            GlOps.PutGeneralSetup(m, new(bus, "农产品", sales, "640101", "1401", "640101"));
            if (bus == "") continue;
            foreach (var (prod, acc) in new[] { ("服务", "660203"), ("招待", "660201"), ("租金", "660202"), ("境外服务", "660204") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }
        // 采购预付款科目 on the goods rows: a purchase order's prepayment invoice debits it.
        foreach (var prod in new[] { "商品", "农产品" })
            foreach (var bus in new[] { "国内", "境外" }) GlOps.PutGeneralSetup(m, new(bus, prod, PurchPrepayments: "1123"));

        // VAT. Tags: S10 = taxable sales, S0 = export, NT = non-taxable, P10 = local purchases, RC / RCIN = reverse charge owed / credited,
        // IMP = import VAT collected by GDCE, ND = not creditable.
        Groups(m, "vat-bus", ("国内", "柬埔寨境内登记了增值税的往来方"), ("出口", "境外客户（0%）"), ("境外", "非居民供应商（反向征收）"), ("个人", "没有登记增值税的个人"));
        Groups(m, "vat-prod", ("VAT10", "一般 10%"), ("不征税", "不征增值税（未加工农产品等，《税法》第 63 条）"), ("招待10", "招待费（进项税不得抵扣）"));
        GlOps.PutVatSetup(m, new("国内", "VAT10", 10, VatIdentifier: "VAT10", Repartition: [Sale("222101", "S10"), Buy(100, "222102", "P10")]));
        GlOps.PutVatSetup(m, new("国内", "不征税", 0, VatIdentifier: "NONTAX", Repartition: [Sale("222101", "NT"), Buy(100, "222102")],
            VatClause: "不征增值税（2023 年《税法》第 63 条）"));
        GlOps.PutVatSetup(m, new("国内", "招待10", 10, VatIdentifier: "VAT10ND", Repartition: [Sale("222101", "S10"), Buy(100, null, "ND")],
            VatClause: "招待、娱乐的进项税不得抵扣（《税法》第 70 条）"));
        foreach (var prod in new[] { "VAT10", "不征税" })
            GlOps.PutVatSetup(m, new("出口", prod, 0, VatIdentifier: "ZERO", Repartition: [Sale("222101", "S0")], VatClause: "出口货物 0%"));
        GlOps.PutVatSetup(m, new("境外", "VAT10", 10, VatIdentifier: "RC10", CalcType: "reverse-charge",
            Repartition: [Sale("222101"), Buy(100, "222102", "RCIN"), Buy(-100, "222104", "RC")],
            VatClause: "非居民提供的服务由买方反向征收 10%（Sub-Decree 49/2024 第 23(3) 条）"));
        GlOps.PutVatSetup(m, new("个人", "VAT10", 0, VatIdentifier: "NOVAT", Repartition: [Buy(100, "222102")], VatClause: "卖方没有登记增值税，发票不带税"));
        // Imports (tag IMP): the foreign supplier's invoice carries no Cambodian VAT; GDCE collects the import VAT on the customs value
        // + duty. It is posted as a 全额税 line on the customs document (the whole line is VAT) with the base stated on the line.
        Groups(m, "vat-bus", ("进口", "境外供应商的进口货物（发票不含柬埔寨增值税）"), ("海关", "海关总署（GDCE）：关税和进口增值税"));
        Groups(m, "vat-prod", ("进口VAT", "海关征收的进口增值税（全额税）"));
        GlOps.PutVatSetup(m, new("进口", "VAT10", 0, VatIdentifier: "IMP0", Repartition: [Buy(100, "222102")],
            VatClause: "进口货物的增值税由海关在进口环节征收，不在供应商发票上"));
        GlOps.PutVatSetup(m, new("海关", "不征税", 0, VatIdentifier: "NOVAT", Repartition: [Buy(100, "222102")], VatClause: "关税不是增值税"));
        GlOps.PutVatSetup(m, new("海关", "进口VAT", 10, VatIdentifier: "IMP10", CalcType: "full-vat", Repartition: [Buy(100, "222102", "IMP")],
            VatClause: "进口增值税 10%，基数 = 海关完税价格 + 关税（可抵扣进项税）"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));
        // The return is filed in KHR at the NBC rate of the period's last day (Friday 30 Oct 2026 for October, Monday 30 Nov for November).
        GlOps.SetReturnCurrency(m, new("KHR", 0, "NBC", [new(new DateTime(2026, 10, 30), 4073m), new(new DateTime(2026, 11, 30), 4070m)]));

        // WHT groups and posting setup: Demo/WhtDemo.cs (seeded after this book; the cards below name its groups).

        GlOps.AddContact(m, new("Angkor Build Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "K001-901234567", Country: "KH",
            PaymentTermsCode: "2%10天净30", ReminderTermsCode: "标准", FinChargeTermsCode: "1.5%月", CreditLimit: 50000));
        GlOps.AddContact(m, new("Phnom Penh Fresh Mart", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "K001-902345678", Country: "KH",
            PaymentTermsCode: "30天"));
        GlOps.AddContact(m, new("Bangkok Import Co., Ltd.", GenBusPostingGroup: "出口", VatBusPostingGroup: "出口", CustomerPostingGroup: "国外客户", VatRegistrationNo: "0105556000999", Country: "TH",
            PaymentTermsCode: "60天", ApplicationMethod: "apply-to-oldest"));
        GlOps.AddContact(m, new("Golden Cement Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K001-903456789", Country: "KH",
            PaymentTermsCode: "30天"));
        GlOps.AddContact(m, new("Kampot Farm", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K002-904567890", Country: "KH",
            PaymentTermsCode: "COD"));
        GlOps.AddContact(m, new("Riverside Restaurant", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K001-905678901", Country: "KH",
            PaymentTermsCode: "立即付款"));
        GlOps.AddContact(m, new("Dara Chan（仓库业主）", GenBusPostingGroup: "国内", VatBusPostingGroup: "个人", VendorPostingGroup: "国内供应商", Country: "KH", WhtBusPostingGroup: "居民个人",
            PaymentTermsCode: "立即付款"));
        GlOps.AddContact(m, new("Sophea Lim（顾问）", GenBusPostingGroup: "国内", VatBusPostingGroup: "个人", VendorPostingGroup: "国内供应商", Country: "KH", WhtBusPostingGroup: "居民个人",
            PaymentTermsCode: "30天"));
        GlOps.AddContact(m, new("Bangkok IT Services Co., Ltd.", GenBusPostingGroup: "境外", VatBusPostingGroup: "境外", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "0105556000888", Country: "TH", WhtBusPostingGroup: "非居民", PaymentTermsCode: "30天"));
        GlOps.AddContact(m, new(Steel, GenBusPostingGroup: "境外", VatBusPostingGroup: "进口", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "0105556000777", Country: "TH", PaymentTermsCode: "60天"));
        // Customs is paid at once: 立即付款 (due on the document date).
        GlOps.AddContact(m, new(Gdce, GenBusPostingGroup: "国内", VatBusPostingGroup: "海关", VendorPostingGroup: "国内供应商", Country: "KH", PaymentTermsCode: "立即付款"));

        GlOps.AddItem(m, new("水泥", "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10", UnitPrice: 250, PriceProfitCalc: "none"));
        GlOps.SetItem(m, GlOps.FindItem(m, "水泥"), new("水泥", UnitsOfMeasure: [new("袋", 0.05m)], GrossWeight: 1000, NetWeight: 1000));
        GlOps.AddItem(m, new("新鲜蔬菜", "公斤", GenProdPostingGroup: "农产品", InventoryPostingGroup: "商品", VatProdPostingGroup: "不征税", UnitPrice: 2.5m, PriceProfitCalc: "none"));
        GlOps.AddItem(m, new("安装服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT10", UnitPrice: 3000, PriceProfitCalc: "none"));
        GlOps.AddItem(m, new("商务招待", "次", Type: "service", GenProdPostingGroup: "招待", VatProdPostingGroup: "招待10"));
        GlOps.AddItem(m, new("仓库租金", "月", Type: "service", GenProdPostingGroup: "租金", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "租金"));
        GlOps.AddItem(m, new("咨询服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new("IT 支持服务", "月", Type: "service", GenProdPostingGroup: "境外服务", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new(Coil, "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10", UnitPrice: 650, PriceProfitCalc: "none",
            GrossWeight: 1000, NetWeight: 1000));
        GlOps.AddItem(m, new(ImportVat, "次", Type: "service", GenProdPostingGroup: "进口增值税", VatProdPostingGroup: "进口VAT"));

        GlOps.PutVatStatement(m, "VAT", "月度申报", MonthlyReturn());
        GlOps.PutVatStatement(m, "VAT", "预扣税", new("预扣税月报",
        [
            Tag("RB", "居民：所得额", "WHT-R", "base", null, "WHT-R-B"), Tag("RT", "居民：预扣税额", "WHT-R", "amount", null, "WHT-R"),
            Tag("NB", "非居民：所得额", "WHT-NR", "base", null, "WHT-NR-B"), Tag("NT", "非居民：预扣税额", "WHT-NR", "amount", null, "WHT-NR"),
        ]));
    }

    /// Item charges, expected cost posting to G/L, and serial / lot number series with a serial-tracked item.
    static void Inventory(GlBook gl)
    {
        var m = gl.M;
        // Item charges: the invoice debits the purchase account 1401; the assignment debits inventory and credits 直接成本应用 1408,
        // its own account (BC: Direct Cost Applied ≠ Purch. Account, so the Inventory – G/L reconciliation adds up).
        Groups(m, "gen-prod", ("附加费", "商品附加费（运费、保险、关税、装卸）"), ("进口增值税", "海关征收的进口增值税（全额税，不进成本）"));
        foreach (var bus in new[] { "国内", "境外" })
            GlOps.PutGeneralSetup(m, new(bus, "附加费", null, null, "1401", null, DirectCostApplied: "1408"));
        foreach (var (no, desc, vat) in new[] { ("FREIGHT", "运费", "VAT10"), ("INSURANCE", "保险", "VAT10"), ("CUSTOMS", "关税", "不征税"), ("HANDLING", "装卸", "VAT10") })
            InventoryCostOps.PutCharge(m, no, new(desc, "附加费", vat));

        // Expected cost (receipt before invoice, shipment before invoice) posted to G/L: interim accounts on the inventory posting setup,
        // 存货应计科目（暂估）and 销售成本科目（暂估）on every general posting setup row with a COGS account.
        InventoryCostOps.StarterInterim(gl, ("1409", "存货（暂估）"), ("220202", "应付账款—暂估"), ("640190", "销售成本（暂估）"));

        // Item tracking: number series for serial and lot numbers; a serial-tracked item with specific costing.
        if (m.NoSeries.All(s => s.Code != "SN")) m.NoSeries.Add(new NoSeriesDef { Code = "SN", Description = "序列号", StartingNo = "SN000001" });
        if (m.NoSeries.All(s => s.Code != "LOT")) m.NoSeries.Add(new NoSeriesDef { Code = "LOT", Description = "批号", StartingNo = "LOT000001" });
        var genset = GlOps.AddItem(m, new("柴油发电机", "台", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10",
            CostingMethod: "specific", TrackingCode: "serial", UnitPrice: 12000, PriceProfitCalc: "none"));
        genset.SerialNos = "SN";
    }

    /// The monthly return (预缴利润税 and the VAT part), with the import rows V15 / V16.
    static VatStatementReq MonthlyReturn() => new("月度申报（预缴利润税和增值税部分）",
    [
        Text("预缴利润税"),
        F("P1", "营业额（不含增值税）", "[V1] + [V3] + [V4]", "P1"),
        F("P2", "预缴利润税 1%", "[P1] * 0.01", "P2"),
        Text("增值税"),
        Tag("V1", "应税销售额（10%）", "S10", "base", "sale", "V1"),
        Tag("V2", "销项税额", "S10", "amount", "sale", "V2"),
        Tag("V3", "零税率销售额（出口）", "S0", "base", "sale", "V3"),
        Tag("V4", "不征税销售额", "NT", "base", "sale", "V4"),
        Tag("V5", "反向征收：非居民服务额", "RC", "base", "sale", "V5"),
        Tag("V6", "反向征收：应缴增值税", "RC", "amount", "sale", "V6"),
        Tag("V7", "本地采购额（可抵扣）", "P10", "base", "purchase", "V7"),
        Tag("V8", "本地采购进项税", "P10", "amount", "purchase", "V8"),
        Tag("V9", "反向征收进项税（待定：是否当月可抵扣）", "RCIN", "amount", "purchase", "V9"),
        Tag("V15", "进口货物计税价格（海关完税价格 + 关税）", "IMP", "base", "purchase", "V15"),
        Tag("V16", "进口增值税（海关征收，可抵扣）", "IMP", "amount", "purchase", "V16"),
        F("V10", "可抵扣进项合计", "[V8] + [V9] + [V16]", "V10"),
        Carry("V12", "上月结转的留抵税额", "V14", "V12"),
        F("V11", "本月应纳增值税", "max(0, [V2] + [V6] - [V10] - [V12])", "V11"),
        F("V14", "结转下月的留抵税额", "max(0, [V10] + [V12] - [V2] - [V6])", "V14"),
        Tag("ND", "参考：不可抵扣的进项税（招待，计入费用）", "ND", "non-deductible", "purchase"),
        new("95", "核对：总账 222101..222104 净额", "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
    ]);
}
