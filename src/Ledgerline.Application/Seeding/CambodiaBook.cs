using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using static Ledgerline.Application.Seeding.Kit;

namespace Ledgerline.Application.Seeding;

/// Cambodia (books in USD, KHR as a parallel currency): VAT 10%, 0% export, non-taxable supplies, entertainment input VAT not creditable,
/// reverse charge on an imported service (Sub-Decree 49/2024), WHT 10% rent / 15% services to unregistered residents / 14% non-residents.
/// October 2026 posted; every entry in KHR at its own date's NBC rate. November: an import where GDCE's customs value differs from
/// the invoice price (duty = item charge into cost; import VAT = Full VAT line with the customs-based VAT base, deductible).
public static class CambodiaBook
{
    const string Steel = "Siam Steel Coil Co., Ltd.", Gdce = "海关总署（GDCE）", Coil = "进口钢卷", ImportVat = "进口增值税（海关征收）";

    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", "银行存款（ABA Bank）"), ("1122", "应收账款"), ("1401", "商品采购"), ("1405", "库存商品"),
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
        gl.Notes.Add("柬埔寨公司：账用美元（USD，两位小数）记，瑞尔（KHR，0 位小数）是平行币种：每笔总账分录和增值税分录过账时，按它自己过账日期的 NBC 汇率（汇率表里当天的，节假日用之前最近一天的）换成瑞尔、舍入到整数；一批分录瑞尔借贷差几瑞尔的尾差、收付款时美元单据在瑞尔里的汇兑差都记 6602 管理费用（只有瑞尔金额）。汇率是 Frankfurter 取的 NBC 真实数，如 2026-10-30 1 USD = 4,081 KHR（汇率表按两个金额存 4081 KHR = 1 USD）。");
        gl.Notes.Add("增值税看 税务 › 增值税报表（月度申报，币种选 KHR 就是瑞尔：各分录上的瑞尔金额直接加总，不再按月末汇率整月换算）或增值税申报 VATR-2026-10（美元）；P2 预缴利润税 = 营业额 × 1%；V12 取上期申报的 V14（留抵结转）。预扣税看增值税报表「预扣税」或 税务 › 预扣税分录（WHT-R 居民、WHT-NR 非居民）。试算平衡可以看 KHR 平行币种。");
        gl.Notes.Add("待定：反向征收的进项税（V9）现在当月可抵扣，所有者还没定。");
        gl.Notes.Add("进口（海关估价和发票价不一样）：11-03 从泰国 Siam Steel Coil 买进口钢卷 100 吨 × 500 = 50,000 美元（境外供应商不收柬埔寨增值税，0%），"
            + "借 1405 库存商品 50,000，贷 2202 应付账款 50,000。11-06 海关（GDCE）按完税价格 55,000（比发票高 5,000）征税："
            + "关税 7% × 55,000 = 3,850，作为商品附加费 CUSTOMS 按金额分配到 11-03 的入库，进商品成本；"
            + "进口增值税 10% × (55,000 + 3,850) = 5,885，用「全额税」的行记（整行都是税，不进成本），借 222102 进项税，增值税分录的基数填海关的 58,850。"
            + "11-10 从 ABA Bank 付海关 3,850 + 5,885 = 9,735。结果：钢卷单位成本 = (50,000 + 3,850) / 100 = 538.50；"
            + "海关多估的 5,000 不进成本，只让增值税基数变大。11 月申报 V15 进口计税价格 58,850、V16 进口增值税 5,885，算进 V10 可抵扣进项，"
            + "本月没有销项，所以 V14 结转下月留抵（瑞尔金额是每笔分录按自己日期的 NBC 汇率换算的，如 11-06 海关单 4,088）。看 增值税申报 VATR-2026-11、存货估值、入库成本明细和附加费明细；在海关单据上点「导航」能看到增值税分录、总账分录和价值分录。");
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new("金边仓"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国内客户", "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国外客户", "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国内供应商", "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国外供应商", "2202"));
        Kit.Groups(m, "inventory", ("商品", "外购待售的商品"));
        foreach (var loc in new[] { "", "金边仓" }) GlOps.PutInventorySetup(m, new(loc, "商品", "1405"));
        Kit.Groups(m, "gen-bus", ("国内", "境内客户、供应商"), ("出口", "境外客户（出口销售）"), ("进口", "境外供应商（进口采购）"));
        Kit.Groups(m, "gen-prod", ("商品", "外购待售的商品"), ("农产品", "农产品（免税）"), ("服务", "提供或购买的服务"),
            ("招待", "业务招待（进项不可抵扣）"), ("租金", "房屋、仓库租金"), ("境外服务", "境外供应商提供的服务"));
        foreach (var bus in new[] { "国内", "出口", "进口", "" })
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
        // Purely configurable VAT + WHT Taxes and Fiscal Positions
        GlOps.PutTax(m, new("VAT10", "柬埔寨增值税 10%", 10, Repartition: [Sale("222101", "S10"), Buy(100, "222102", "P10")]));
        GlOps.PutTax(m, new("NONTAX", "不征增值税 0%（农产品等）", 0, Repartition: [Sale("222101", "NT"), Buy(100, "222102")], Clause: "不征增值税（2023 年《税法》第 63 条）"));
        GlOps.PutTax(m, new("VAT10ND", "招待费 10%（进项不可抵扣）", 10, Repartition: [Sale("222101", "S10"), Buy(100, null, "ND")], Clause: "招待、娱乐的进项税不得抵扣（《税法》第 70 条）"));
        GlOps.PutTax(m, new("ZERO", "出口零税率 0%", 0, Repartition: [Sale("222101", "S0")], Clause: "出口货物 0%"));
        GlOps.PutTax(m, new("RC10", "非居民服务反向征收 10%", 10, Repartition: [Sale("222101"), Buy(100, "222102", "RCIN"), Buy(-100, "222104", "RC")],
            Clause: "非居民提供的服务由买方反向征收 10%（Sub-Decree 49/2024 第 23(3) 条）"));
        GlOps.PutTax(m, new("NOVAT", "未登记卖方 / 关税不征税 0%", 0, Repartition: [Buy(100, "222102")], Clause: "不征增值税"));
        GlOps.PutTax(m, new("IMP0", "进口货物（发票不含柬税）", 0, Repartition: [Buy(100, "222102")], Clause: "进口货物的增值税由海关在进口环节征收，不在供应商发票上"));
        GlOps.PutTax(m, new("IMP10", "海关进口增值税 10%（全额税）", 10, AmountType: TaxAmountType.FullTax, Repartition: [Buy(100, "222102", "IMP")],
            Clause: "进口增值税 10%，基数 = 海关完税价格 + 关税（可抵扣进项税）"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));
        Riel(gl);

        GlOps.PutTax(m, new("WHT-R-SVC", "居民个人服务预扣税 15%", 15, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "WHT-R", RevenueType: "服务费 15%",
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["WHT-R"])]));
        GlOps.PutTax(m, new("WHT-R-RENT", "居民个人租金预扣税 10%", 10, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "WHT-R", RevenueType: "租金 10%",
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["WHT-R"])]));
        GlOps.PutTax(m, new("WHT-NR", "非居民预扣税 14%", 14, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "WHT-NR", RevenueType: "非居民 14%",
            Repartition: [new(TaxUse.Purchase, 100, "222122", ["WHT-NR"])]));

        GlOps.PutFiscalPosition(m, new("EXPORT", "出口客户（0%）", "出口货物 0% 零税率", [new(SourceCategory: TaxCategory.Vat, DestTax: "ZERO")]));
        GlOps.PutFiscalPosition(m, new("FOREIGN", "非居民服务供应商（RC10 + WHT-NR）", "非居民服务反向征收 10% + 预扣税 14%",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "RC10"), new(SourceCategory: TaxCategory.Wht, DestTax: "WHT-NR")]));
        GlOps.PutFiscalPosition(m, new("RES-IND", "未登记居民个人（无 VAT）", "居民个人不带增值税", [new(SourceCategory: TaxCategory.Vat, DestTax: "NOVAT")]));
        GlOps.PutFiscalPosition(m, new("IMPORT", "境外货物进口供应商", "发票不含柬埔寨增值税", [new(SourceCategory: TaxCategory.Vat, DestTax: "IMP0")]));
        GlOps.PutFiscalPosition(m, new("CUSTOMS", "海关总署（GDCE）", "关税不征增值税，进口增值税用全额税", [new("VAT10", DestTax: "NOVAT")]));

        Groups(m, "gen-prod", ("附加费", "商品附加费（关税、运费）"), ("进口增值税", "海关征收的进口增值税（全额税，不进成本）"));
        GlOps.PutGeneralSetup(m, new("国内", "附加费", null, null, "1401", null, DirectCostApplied: "1401"));
        InventoryCostOps.PutCharge(m, "CUSTOMS", new("关税", "附加费", ["NOVAT"]));

        GlOps.AddContact(m, new("Angkor Build Co., Ltd.", GenBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "K001-901234567", Country: "KH"));
        GlOps.AddContact(m, new("Phnom Penh Fresh Mart", GenBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "K001-902345678", Country: "KH"));
        GlOps.AddContact(m, new("Bangkok Import Co., Ltd.", GenBusPostingGroup: "出口", FiscalPosition: "EXPORT", CustomerPostingGroup: "国外客户", VatRegistrationNo: "0105556000999", Country: "TH"));
        GlOps.AddContact(m, new("Golden Cement Co., Ltd.", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K001-903456789", Country: "KH"));
        GlOps.AddContact(m, new("Kampot Farm", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K002-904567890", Country: "KH"));
        GlOps.AddContact(m, new("Riverside Restaurant", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "K001-905678901", Country: "KH"));
        GlOps.AddContact(m, new("Dara Chan（仓库业主）", GenBusPostingGroup: "国内", FiscalPosition: "RES-IND", VendorPostingGroup: "国内供应商", Country: "KH"));
        GlOps.AddContact(m, new("Sophea Lim（顾问）", GenBusPostingGroup: "国内", FiscalPosition: "RES-IND", VendorPostingGroup: "国内供应商", Country: "KH"));
        GlOps.AddContact(m, new("Bangkok IT Services Co., Ltd.", GenBusPostingGroup: "进口", FiscalPosition: "FOREIGN", VendorPostingGroup: "国外供应商", VatRegistrationNo: "0105556000888", Country: "TH"));
        GlOps.AddContact(m, new(Steel, GenBusPostingGroup: "进口", FiscalPosition: "IMPORT", VendorPostingGroup: "国外供应商", VatRegistrationNo: "0105556000777", Country: "TH"));
        GlOps.AddContact(m, new(Gdce, GenBusPostingGroup: "国内", FiscalPosition: "CUSTOMS", VendorPostingGroup: "国内供应商", Country: "KH"));

        GlOps.AddItem(m, new("水泥", "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", Taxes: ["VAT10"]));
        GlOps.AddItem(m, new("新鲜蔬菜", "公斤", GenProdPostingGroup: "农产品", InventoryPostingGroup: "商品", Taxes: ["NONTAX"]));
        GlOps.AddItem(m, new("安装服务", "次", Type: ItemType.Service, GenProdPostingGroup: "服务", Taxes: ["VAT10"]));
        GlOps.AddItem(m, new("商务招待", "次", Type: ItemType.Service, GenProdPostingGroup: "招待", Taxes: ["VAT10ND"]));
        GlOps.AddItem(m, new("仓库租金", "月", Type: ItemType.Service, GenProdPostingGroup: "租金", Taxes: ["VAT10", "WHT-R-RENT"]));
        GlOps.AddItem(m, new("咨询服务", "次", Type: ItemType.Service, GenProdPostingGroup: "服务", Taxes: ["VAT10", "WHT-R-SVC"]));
        GlOps.AddItem(m, new("IT 支持服务", "月", Type: ItemType.Service, GenProdPostingGroup: "境外服务", Taxes: ["VAT10", "WHT-R-SVC"]));
        GlOps.AddItem(m, new(Coil, "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", Taxes: ["VAT10"]));
        GlOps.AddItem(m, new(ImportVat, "次", Type: ItemType.Service, GenProdPostingGroup: "进口增值税", Taxes: ["IMP10"]));

        GlOps.PutVatStatement(m, "VAT", "月度申报", MonthlyReturn(false));
        GlOps.PutVatStatement(m, "VAT", "预扣税", new("预扣税月报",
        [
            Tag("RB", "居民：所得额", "WHT-R", "base", null, "WHT-R-B"), Tag("RT", "居民：预扣税额", "WHT-R", "amount", null, "WHT-R"),
            Tag("NB", "非居民：所得额", "WHT-NR", "base", null, "WHT-NR-B"), Tag("NT", "非居民：预扣税额", "WHT-NR", "amount", null, "WHT-NR"),
        ]));
    }

    /// NBC 公布的 USD/KHR 汇率（1 USD = ? KHR，经 Frankfurter v2 取的真实数），2026-09-30 ~ 2026-12-04 的每个公布日；
    /// 周末、节假日没有数，过账时用之前最近一天的。
    static readonly (int M, int D, decimal Khr)[] NbcUsdKhr =
    [
        (9, 30, 4055), (10, 1, 4054), (10, 2, 4056), (10, 5, 4057), (10, 6, 4061), (10, 7, 4062), (10, 8, 4066), (10, 9, 4069),
        (10, 13, 4070), (10, 14, 4070), (10, 16, 4067), (10, 19, 4067), (10, 20, 4070), (10, 21, 4072), (10, 22, 4077), (10, 23, 4079),
        (10, 26, 4084), (10, 27, 4084), (10, 28, 4083), (10, 30, 4081), (11, 2, 4080), (11, 3, 4084), (11, 4, 4085), (11, 5, 4086),
        (11, 6, 4088), (11, 10, 4090), (11, 11, 4084), (11, 12, 4078), (11, 13, 4073), (11, 16, 4066), (11, 17, 4065), (11, 18, 4067),
        (11, 19, 4066), (11, 20, 4063), (11, 26, 4059), (11, 27, 4060), (11, 30, 4061), (12, 1, 4064), (12, 2, 4068), (12, 3, 4071),
        (12, 4, 4072),
    ];

    /// 瑞尔：币种 KHR（0 位小数）和 NBC 汇率（汇率表存 1 KHR = 1/4081 USD 这种），再设成平行币种（位置 1，按交易币种金额、
    /// 过账日期的汇率换算；尾差、汇兑差记 6602 管理费用）。在第一笔过账之前设，之后每笔分录和增值税分录都带瑞尔金额。
    static void Riel(GlBook gl)
    {
        var m = gl.M;
        // 收付款时美元单据在瑞尔里的汇兑差（各按自己日期的汇率）记在 KHR 币种卡的汇兑损益科目；账上没有单独的汇兑损益科目，也记 6602。
        FinanceOps.PutCurrency(m, "KHR", new("柬埔寨瑞尔", 0, "6602", "6602", "6602", "6602"));
        FinanceOps.PutRates(m, "KHR", NbcUsdKhr.Select(r => ExchRateReq.Pair(D(r.M, r.D), r.Khr, 1m)).ToList(),
            RateSource.Download, "Frankfurter（NBC）");
        gl.AddParallelCurrency(new(1, "KHR", 0, "transaction", "posting", "6602", "6602"));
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
        Bc(gl, "purchase", D(10, 2), "Golden Cement Co., Ltd.", Ln("水泥", 150, 160));
        Bc(gl, "purchase", D(10, 3), "Kampot Farm", Ln("新鲜蔬菜", 1000, 1.5m));
        var rent = Bc(gl, "purchase", D(10, 1), "Dara Chan（仓库业主）", Ln("仓库租金", 1, 1500));
        Bc(gl, "sale", D(10, 6), "Angkor Build Co., Ltd.", Ln("水泥", 100, 250));
        Bc(gl, "sale", D(10, 9), "Bangkok Import Co., Ltd.", Ln("水泥", 40, 240));
        Bc(gl, "sale", D(10, 11), "Phnom Penh Fresh Mart", Ln("新鲜蔬菜", 800, 2.5m));
        Bc(gl, "sale", D(10, 15), "Angkor Build Co., Ltd.", Ln("安装服务", 1, 3000));
        Bc(gl, "purchase", D(10, 16), "Riverside Restaurant", Ln("商务招待", 1, 812.35m));
        var advice = Bc(gl, "purchase", D(10, 18), "Sophea Lim（顾问）", Ln("咨询服务", 1, 1000));
        var it = Bc(gl, "purchase", D(10, 20), "Bangkok IT Services Co., Ltd.", Ln("IT 支持服务", 1, 5000));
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
        var goods = GlOps.Post(gl, new("purchase", D(11, 3), Steel, m.Locations[0].Name, null, [Ln(Coil, 100, 500)], ExternalDocNo: "SSC-INV-2611-015"));
        // 3. Customs declaration: customs value 55,000; duty 7% × 55,000 = 3,850 (item charge, by amount, to the goods);
        //    import VAT 10% × (55,000 + 3,850) = 5,885, the whole line is VAT, base 58,850.
        const decimal customsValue = 55000m, duty = 3850m;
        var customs = GlOps.Post(gl, new("purchase", D(11, 6), Gdce, null, null,
        [
            new(null, 1, duty, null, null, 0, 0, null, Charge: "CUSTOMS", AssignMethod: ChargeAssignMethod.Amount, AssignTo: [goods.No]),
            new(ImportVat, 1, Money.Round((customsValue + duty) * 0.10m), null, null, 0, 0, null, VatBaseAmount: customsValue + duty),
        ], ExternalDocNo: "GDCE SAD 2611-00873"));
        // 4. Paid to GDCE from the bank: 3,850 + 5,885 = 9,735.
        Pay(gl, customs, D(11, 10));
        gl.M.Clock = new DateTime(2026, 12, 5, 10, 0, 0);
        gl.SuggestReturnLines(gl.CreateVatReturn("2026-11").No);
    }
}
