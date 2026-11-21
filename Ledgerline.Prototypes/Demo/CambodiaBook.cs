using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// Cambodia (books in USD, return filed in KHR): VAT 10%, 0% export, non-taxable supplies, entertainment input VAT not creditable,
/// reverse charge on an imported service (Sub-Decree 49/2024), WHT 10% rent / 15% services to unregistered residents / 14% non-residents.
/// October 2026 posted; the return in KHR at the NBC month-end rate. November: an import where GDCE's customs value differs from
/// the invoice price (duty = item charge into cost; import VAT = Full VAT line with the customs-based VAT base, deductible).
public static class CambodiaBook
{
    const string Steel = "Siam Steel Coil Co., Ltd.", Gdce = "海关总署（GDCE）", Coil = "进口钢卷", ImportVat = "进口增值税（海关征收）";

    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", "银行存款（ABA Bank）"), ("1122", "应收账款"), ("1401", "商品采购"), ("1405", "库存商品"), ("1408", "直接成本应用"),
        ("2202", "应付账款"), ("2241", "其他应付款"),
        ("222101", "销项税（Output VAT）"), ("222102", "进项税（Input VAT）"), ("222103", "应交增值税（结算）"), ("222104", "反向征收增值税（境外服务）"),
        ("222121", "应交预扣税—居民"), ("222122", "应交预扣税—非居民"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入"),
        ("640101", "销售成本"), ("6602", "管理费用"), ("660201", "管理费用—招待费"), ("660202", "管理费用—租金"),
        ("660203", "管理费用—专业服务费"), ("660204", "管理费用—境外 IT 服务"),
    ], "ABA Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        gl.CreateVatPeriods(2026);
        October(gl);
        OpenReturn(gl, "2026-10");
        November(gl);
        gl.M.Clock = null;
        gl.Notes.Add("柬埔寨公司：账用美元（USD，两位小数）记，月度申报用瑞尔（KHR，0 位小数）：公司信息里设了申报币种 KHR、汇率来源 NBC，取期间最后一天（或之前最近一天）的汇率；每条分录换成瑞尔舍入后再汇总。10 月用 2026-10-30（周五，月末最后一个工作日）NBC 4,073（演示用的数）。");
        gl.Notes.Add("增值税看 税务 › 增值税报表（月度申报，可切换申报币种）或增值税申报 VATR-2026-10（瑞尔和美元两列）；P2 预缴利润税 = 营业额 × 1%；V12 取上期申报的 V14（留抵结转）。预扣税看增值税报表「预扣税」或 税务 › 预扣税分录（WHT-R 居民、WHT-NR 非居民）。");
        gl.Notes.Add("待定：反向征收的进项税（V9）现在当月可抵扣，所有者还没定。");
        gl.Notes.Add("进口（海关估价和发票价不一样）：11-03 从泰国 Siam Steel Coil 买进口钢卷 100 吨 × 500 = 50,000 美元（境外供应商不收柬埔寨增值税，0%），"
            + "借 1405 库存商品 50,000，贷 2202 应付账款 50,000。11-06 海关（GDCE）按完税价格 55,000（比发票高 5,000）征税："
            + "关税 7% × 55,000 = 3,850，作为商品附加费 CUSTOMS 按金额分配到 11-03 的入库，进商品成本；"
            + "进口增值税 10% × (55,000 + 3,850) = 5,885，用「全额税」的行记（整行都是税，不进成本），借 222102 进项税，增值税分录的基数填海关的 58,850。"
            + "11-10 从 ABA Bank 付海关 3,850 + 5,885 = 9,735。结果：钢卷单位成本 = (50,000 + 3,850) / 100 = 538.50；"
            + "海关多估的 5,000 不进成本，只让增值税基数变大。11 月申报 V15 进口计税价格 58,850、V16 进口增值税 5,885，算进 V10 可抵扣进项，"
            + "本月没有销项，所以 V14 结转下月留抵（11 月申报用 2026-11-30 NBC 4,070，演示用的数）。看 增值税申报 VATR-2026-11、存货估值、入库成本明细和附加费明细；在海关单据上点「导航」能看到增值税分录、总账分录和价值分录。");
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new("金边仓"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国内客户", "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国外客户", "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国内供应商", "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国外供应商", "2202"));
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

        // Expected cost (receipt before invoice): interim accounts in the chart and the posting setup, posted to G/L (starter data).
        InventoryCostOps.StarterInterim(gl, ("1409", "存货（暂估）"), ("220202", "应付账款—暂估"));
        // Item charges (customs duty): the invoice debits the purchase account 1401; the assignment debits inventory and credits
        // 直接成本应用 1408, its own account (BC: Direct Cost Applied ≠ Purch. Account, so the Inventory – G/L reconciliation adds up).
        Groups(m, "gen-prod", ("附加费", "商品附加费（关税、运费）"), ("进口增值税", "海关征收的进口增值税（全额税，不进成本）"));
        GlOps.PutGeneralSetup(m, new("国内", "附加费", null, null, "1401", null, DirectCostApplied: "1408"));
        InventoryCostOps.PutCharge(m, "CUSTOMS", new("关税", "附加费", "不征税"));

        // VAT. Tags: S10 = taxable sales, S0 = export, NT = non-taxable, P10 = local purchases, RC / RCIN = reverse charge owed / credited, ND.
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

        Groups(m, "wht-bus", ("居民个人", "没有登记、开不出税务发票的居民"), ("非居民", "非居民（所有柬埔寨来源收入 14%）"));
        Groups(m, "wht-prod", ("服务", "服务费"), ("租金", "动产、不动产租金"));
        GlOps.PutWhtSetup(m, new("居民个人", "服务", 15, "222121", null, "服务费 15%", "WHT-R", PayableTags: ["WHT-R"]));
        GlOps.PutWhtSetup(m, new("居民个人", "租金", 10, "222121", null, "租金 10%", "WHT-R", PayableTags: ["WHT-R"]));
        GlOps.PutWhtSetup(m, new("非居民", "服务", 14, "222122", null, "非居民 14%", "WHT-NR", PayableTags: ["WHT-NR"]));

        GlOps.AddContact(m, new("Angkor Build Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "K001-901234567", Country: "KH"));
        GlOps.AddContact(m, new("Phnom Penh Fresh Mart", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "K001-902345678", Country: "KH"));
        GlOps.AddContact(m, new("Bangkok Import Co., Ltd.", GenBusPostingGroup: "出口", VatBusPostingGroup: "出口", CustomerPostingGroup: "国外客户", VatRegistrationNo: "0105556000999", Country: "TH"));
        GlOps.AddContact(m, new("Golden Cement Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K001-903456789", Country: "KH"));
        GlOps.AddContact(m, new("Kampot Farm", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K002-904567890", Country: "KH"));
        GlOps.AddContact(m, new("Riverside Restaurant", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K001-905678901", Country: "KH"));
        GlOps.AddContact(m, new("Dara Chan（仓库业主）", GenBusPostingGroup: "国内", VatBusPostingGroup: "个人", VendorPostingGroup: "国内供应商", Country: "KH", WhtBusPostingGroup: "居民个人"));
        GlOps.AddContact(m, new("Sophea Lim（顾问）", GenBusPostingGroup: "国内", VatBusPostingGroup: "个人", VendorPostingGroup: "国内供应商", Country: "KH", WhtBusPostingGroup: "居民个人"));
        GlOps.AddContact(m, new("Bangkok IT Services Co., Ltd.", GenBusPostingGroup: "境外", VatBusPostingGroup: "境外", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "0105556000888", Country: "TH", WhtBusPostingGroup: "非居民"));
        GlOps.AddContact(m, new(Steel, GenBusPostingGroup: "境外", VatBusPostingGroup: "进口", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "0105556000777", Country: "TH"));
        GlOps.AddContact(m, new(Gdce, GenBusPostingGroup: "国内", VatBusPostingGroup: "海关", VendorPostingGroup: "国内供应商", Country: "KH"));

        GlOps.AddItem(m, new("水泥", "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10"));
        GlOps.AddItem(m, new("新鲜蔬菜", "公斤", GenProdPostingGroup: "农产品", InventoryPostingGroup: "商品", VatProdPostingGroup: "不征税"));
        GlOps.AddItem(m, new("安装服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT10"));
        GlOps.AddItem(m, new("商务招待", "次", Type: "service", GenProdPostingGroup: "招待", VatProdPostingGroup: "招待10"));
        GlOps.AddItem(m, new("仓库租金", "月", Type: "service", GenProdPostingGroup: "租金", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "租金"));
        GlOps.AddItem(m, new("咨询服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new("IT 支持服务", "月", Type: "service", GenProdPostingGroup: "境外服务", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new(Coil, "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10"));
        GlOps.AddItem(m, new(ImportVat, "次", Type: "service", GenProdPostingGroup: "进口增值税", VatProdPostingGroup: "进口VAT"));

        GlOps.PutVatStatement(m, "VAT", "月度申报", MonthlyReturn(false));
        GlOps.PutVatStatement(m, "VAT", "预扣税", new("预扣税月报",
        [
            Tag("RB", "居民：所得额", "WHT-R", "base", null, "WHT-R-B"), Tag("RT", "居民：预扣税额", "WHT-R", "amount", null, "WHT-R"),
            Tag("NB", "非居民：所得额", "WHT-NR", "base", null, "WHT-NR-B"), Tag("NT", "非居民：预扣税额", "WHT-NR", "amount", null, "WHT-NR"),
        ]));
    }

    /// The monthly return. The import rows (V15 / V16) were added in November, when the first import came: October's return was
    /// already suggested without them.
    static VatStatementReq MonthlyReturn(bool imports) => new("月度申报（预缴利润税和增值税部分）",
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
        .. (imports ? new[]
        {
            Tag("V15", "进口货物计税价格（海关完税价格 + 关税）", "IMP", "base", "purchase", "V15"),
            Tag("V16", "进口增值税（海关征收，可抵扣）", "IMP", "amount", "purchase", "V16"),
            F("V10", "可抵扣进项合计", "[V8] + [V9] + [V16]", "V10"),
        } : [F("V10", "可抵扣进项合计", "[V8] + [V9]", "V10")]),
        Carry("V12", "上月结转的留抵税额", "V14", "V12"),
        F("V11", "本月应纳增值税", "max(0, [V2] + [V6] - [V10] - [V12])", "V11"),
        F("V14", "结转下月的留抵税额", "max(0, [V10] + [V12] - [V2] - [V6])", "V14"),
        Tag("ND", "参考：不可抵扣的进项税（招待，计入费用）", "ND", "non-deductible", "purchase"),
        new("95", "核对：总账 222101..222104 净额", "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
    ]);

    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Buy(gl, D(10, 2), "Golden Cement Co., Ltd.", L("水泥", 150, 160));
        Buy(gl, D(10, 3), "Kampot Farm", L("新鲜蔬菜", 1000, 1.5m));
        var rent = Buy(gl, D(10, 1), "Dara Chan（仓库业主）", L("仓库租金", 1, 1500));
        Bc(gl, "sale", D(10, 6), "Angkor Build Co., Ltd.", L("水泥", 100, 250));
        Bc(gl, "sale", D(10, 9), "Bangkok Import Co., Ltd.", L("水泥", 40, 240));
        Bc(gl, "sale", D(10, 11), "Phnom Penh Fresh Mart", L("新鲜蔬菜", 800, 2.5m));
        Bc(gl, "sale", D(10, 15), "Angkor Build Co., Ltd.", L("安装服务", 1, 3000));
        Buy(gl, D(10, 16), "Riverside Restaurant", L("商务招待", 1, 812.35m));
        var advice = Buy(gl, D(10, 18), "Sophea Lim（顾问）", L("咨询服务", 1, 1000));
        var it = Buy(gl, D(10, 20), "Bangkok IT Services Co., Ltd.", L("IT 支持服务", 1, 5000));
        foreach (var inv in new[] { rent, advice, it }) Pay(gl, inv, D(10, 25));
    }

    /// November: an import whose customs value (GDCE) is higher than the invoice price. Duty is an item charge (into cost);
    /// import VAT is a full-VAT line (deductible, not cost) whose VAT base is the customs value + duty. Then the November return.
    static void November(GlBook gl)
    {
        var m = gl.M;
        gl.M.Clock = new DateTime(2026, 11, 30, 17, 0, 0);
        // 1. The first import: the return gets its import rows (October's return was suggested before, without them).
        GlOps.PutVatStatement(m, "VAT", "月度申报", MonthlyReturn(true));
        // 2. Goods: 100 t × 500 = 50,000, received and invoiced; the foreign supplier charges no Cambodian VAT.
        var goods = gl.PostPurchase(new(PurchDocType.Invoice, Steel, D(11, 3), [L(Coil, 100, 500)], VendorInvoiceNo: "SSC-INV-2611-015"));
        // 3. Customs declaration: customs value 55,000; duty 7% × 55,000 = 3,850 (item charge, by amount, to the goods);
        //    import VAT 10% × (55,000 + 3,850) = 5,885, the whole line is VAT, base 58,850.
        const decimal customsValue = 55000m, duty = 3850m;
        var customs = gl.PostPurchase(new(PurchDocType.Invoice, Gdce, D(11, 6),
        [
            new(null, 1, duty, null, null, 0, 0, null, Charge: "CUSTOMS", AssignMethod: "amount", AssignTo: [goods.No]),
            new(ImportVat, 1, Money.Round((customsValue + duty) * 0.10m), null, null, 0, 0, null, VatBaseAmount: customsValue + duty),
        ], VendorInvoiceNo: "GDCE SAD 2611-00873"));
        // 4. Paid to GDCE from the bank: 3,850 + 5,885 = 9,735.
        Pay(gl, customs, D(11, 10));
        gl.M.Clock = new DateTime(2026, 12, 5, 10, 0, 0);
        gl.SuggestReturnLines(gl.CreateVatReturn("2026-11").No);
    }
}
