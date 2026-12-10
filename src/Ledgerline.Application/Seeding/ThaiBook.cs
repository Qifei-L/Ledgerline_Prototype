using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using static Ledgerline.Application.Seeding.Kit;

namespace Ledgerline.Application.Seeding;

/// Thailand (THB): a small trading and service company, VAT 7%, export 0%, exempt sales, PP36 on an imported licence,
/// WHT on PND3 / PND53 / PND54 and WHT withheld by a customer. October 2026 posted; the PP36 VAT paid on 7 November, which
/// realizes the PP36 input VAT for the November PP30.
public static class ThaiBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", "银行存款（Bangkok Bank）"), ("1122", "应收账款（ลูกหนี้การค้า）"), ("1221", "预付所得税—被客户代扣（ภาษีถูกหัก ณ ที่จ่าย）"),
        ("1401", "商品采购"), ("1405", "库存商品（สินค้าคงเหลือ）"),
        ("2202", "应付账款（เจ้าหนี้การค้า）"), ("2241", "其他应付款"),
        ("222101", "销项税（ภาษีขาย）"), ("222102", "进项税（ภาษีซื้อ）"), ("222103", "应交增值税（结算）"), ("222104", "应交 PP36 增值税（ภ.พ.36）"),
        ("222105", "待抵扣进项税—PP36 未缴（未实现）"),
        ("222121", "应交预扣税 PND3（个人）"), ("222122", "应交预扣税 PND53（公司）"), ("222123", "应交预扣税 PND54（境外）"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入"),
        ("640101", "销售成本"), ("6601", "销售费用—广告"), ("660102", "销售费用—运输"), ("6602", "管理费用"),
        ("660201", "管理费用—招待费"), ("660202", "管理费用—租金"), ("660203", "管理费用—专业服务费"), ("660204", "管理费用—软件许可费"),
    ], "Bangkok Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        gl.CreateVatPeriods(2026);
        October(gl);
        OpenReturn(gl, "2026-10");
        November(gl);
        gl.M.Clock = null;
        gl.Notes.Add("泰国公司（THB，金额两位小数）。一套税：增值税过账设置（业务组 × 产品组）决定用哪个税，每行的分配行决定税记到哪个科目、带哪些标签；PP30 / PP36 / 预扣税报表按标签汇总。");
        gl.Notes.Add("PP30 看 税务 › 增值税报表（PP30）或增值税申报 VATR-2026-10；第 8 栏应纳、第 9 栏多缴、第 10 栏取上期申报的第 12 栏（留抵结转）。预扣税看增值税报表「预扣税」（PND3 / PND53 / PND54 / 被客户代扣）或 税务 › 预扣税分录。");
        gl.Notes.Add("10-20 CloudSoft 的软件许可按 PP36 反向征收：应交 7,000 当月记 222104；进项 7,000 先记 222105（未实现），11-07 缴 PP36 时才转进项税，所以算进 11 月的 PP30。");
        gl.Notes.Add("11 月 Speedy Logistics 的运费发票 32,100（含 7% 增值税）分两次付：11-10 付一半 16,050，按比例扣 1% 预扣税 150、银行付 15,900；11-20 付清，扣剩下的 150。两张付款都核销到同一张发票（应付 › 供应商分类账分录，点分录看明细）。");
        gl.Notes.Add("10 月 25 日的付款（JV-）按预扣税过账设置扣税：付广告 2%、运输 1%、租金 5%（PND53），个人翻译 3%（PND3），境外软件许可 15%（PND54）；10 月 28 日收咨询费时客户扣了 3%。");
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new("曼谷仓"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国内客户", "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国外客户", "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国内供应商", "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国外供应商", "2202"));
        Kit.Groups(m, "inventory", ("商品", "外购待售的商品"));
        foreach (var loc in new[] { "", "曼谷仓" }) GlOps.PutInventorySetup(m, new(loc, "商品", "1405"));

        Kit.Groups(m, "gen-bus", ("国内", "境内客户、供应商"), ("出口", "境外客户（出口销售）"), ("进口", "境外供应商（进口采购）"));
        Kit.Groups(m, "gen-prod", ("商品", "外购待售的商品"), ("农产品", "农产品（免税）"), ("服务", "提供或购买的服务"),
            ("广告", "广告服务"), ("运输", "运输服务"), ("租金", "房屋、仓库租金"), ("招待", "业务招待（进项不可抵扣）"),
            ("专业服务", "翻译、设计等专业服务"), ("软件", "软件许可（特许权使用费）"));
        // General posting setup: what each kind of goods / service posts to (sales, COGS, purchase).
        foreach (var bus in new[] { "国内", "出口", "进口", "" })
        {
            var sales = bus == "出口" ? "600102" : bus == "" ? null : "600101";
            GlOps.PutGeneralSetup(m, new(bus, "商品", sales, "640101", "1401", "640101"));
            GlOps.PutGeneralSetup(m, new(bus, "农产品", sales, "640101", "1401", "640101"));
            if (bus == "") continue;
            GlOps.PutGeneralSetup(m, new(bus, "服务", "600104", null, "660203", null));
            foreach (var (prod, acc) in new[] { ("广告", "6601"), ("运输", "660102"), ("租金", "660202"), ("招待", "660201"), ("专业服务", "660203"), ("软件", "660204") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }

        // Expected cost (receipt before invoice): interim accounts in the chart and the posting setup, posted to G/L (starter data).
        InventoryCostOps.StarterInterim(gl, ("1409", "存货（暂估）"), ("220202", "应付账款—暂估"));

        // Purely configurable VAT + WHT Taxes and Fiscal Positions (zero 2D posting-group matrices!)
        GlOps.PutTax(m, new("VAT7", "泰国增值税 7%", 7, Repartition: [Sale("222101", "S7"), Buy(100, "222102", "P7")]));
        GlOps.PutTax(m, new("EXEMPT", "免税 0%（农产品/不动产租赁）", 0, Repartition: [Sale("222101", "SEX"), Buy(100, "222102", "PEX")],
            Clause: "免税（《税法典》第 81 条：未加工农产品、不动产租赁）"));
        GlOps.PutTax(m, new("VAT7ND", "招待费 7%（进项不可抵扣）", 7, Repartition: [Sale("222101", "S7"), Buy(100, null, "ND")],
            Clause: "招待费的进项税不得抵扣（《税法典》第 82/5 条），计入费用"));
        GlOps.PutTax(m, new("ZERO", "出口零税率 0%", 0, Repartition: [Sale("222101", "S0")], Clause: "出口货物零税率（《税法典》第 80/1 条）"));
        GlOps.PutTax(m, new("PP36", "境外服务 PP36（7% 缴税后抵扣）", 7, Trigger: TaxTrigger.TaxPayment, UnrealizedPurchaseAccount: "222105", TaxPaymentForm: "PP36",
            Repartition: [Sale("222101"), BuyLater(100, "222102", "P7"), Buy(-100, "222104", "PP36")],
            Clause: "境外服务：付款方按 PP36 自行申报缴纳 7%（《税法典》第 83/6 条）；进项税在缴纳 PP36 的当月抵扣"));
        GlOps.PutTax(m, new("NOVAT", "未登记增值税卖方 0%", 0, Repartition: [Buy(100, "222102")], Clause: "卖方没有登记增值税，发票不带税"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        // WHT Taxes (same Tax master entity with Category = "wht", realized at payment)
        foreach (var (code, pct, type) in new[] { ("WHT53-SVC", 3m, "服务费"), ("WHT53-AD", 2m, "广告费"), ("WHT53-TRANS", 1m, "运输费"), ("WHT53-RENT", 5m, "租金") })
            GlOps.PutTax(m, new(code, $"PND53 {type} {pct}%", pct, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND53", RevenueType: $"{type} {pct}%",
                Repartition: [new(TaxUse.Purchase, 100, "222122", ["PND53"]), new(TaxUse.Sale, 100, "1221", ["WHT-IN"])]));
        GlOps.PutTax(m, new("WHT3-SVC", "PND3 个人服务费 3%", 3, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND3", RevenueType: "服务费 3%（第 40(2) 条所得）",
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["PND3"]), new(TaxUse.Sale, 100, "1221", ["WHT-IN"])]));
        GlOps.PutTax(m, new("WHT3-RENT", "PND3 个人租金 5%", 5, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND3", RevenueType: "租金 5%（第 40(5) 条所得）",
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["PND3"]), new(TaxUse.Sale, 100, "1221", ["WHT-IN"])]));
        GlOps.PutTax(m, new("WHT54-ROY", "PND54 境外特许权 15%", 15, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND54", RevenueType: "特许权使用费 15%（第 70 条）",
            Repartition: [new(TaxUse.Purchase, 100, "222123", ["PND54"])]));
        GlOps.PutTax(m, new("WHT54-SVC", "PND54 境外服务费 15%", 15, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND54", RevenueType: "服务费 15%（第 70 条）",
            Repartition: [new(TaxUse.Purchase, 100, "222123", ["PND54"])]));

        // Fiscal Positions: only non-standard counterparties need mapping rules!
        GlOps.PutFiscalPosition(m, new("EXPORT", "出口客户（零税率）", "出口销售 0% 零税率，不适用国内预扣税",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "ZERO"), new(SourceCategory: TaxCategory.Wht, DestTax: null)]));
        GlOps.PutFiscalPosition(m, new("INDIVIDUAL", "泰国个人（未登记 VAT / PND3）", "个人卖方不带增值税，预扣税改按 PND3 申报",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "NOVAT"), new("WHT53-SVC", DestTax: "WHT3-SVC"), new("WHT53-RENT", DestTax: "WHT3-RENT")]));
        GlOps.PutFiscalPosition(m, new("FOREIGN", "境外供应商（PP36 + PND54）", "境外服务按 PP36 自行申报，预扣税改按 PND54",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "PP36"), new("WHT53-SVC", DestTax: "WHT54-SVC")]));

        // Customers and vendors
        GlOps.AddContact(m, new("Bangkok Retail Co., Ltd.", GenBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "0105556000011", Country: "TH"));
        GlOps.AddContact(m, new("Thai Fresh Market Co., Ltd.", GenBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "0105556000022", Country: "TH"));
        GlOps.AddContact(m, new("Lion City Imports Pte. Ltd.", GenBusPostingGroup: "出口", FiscalPosition: "EXPORT", CustomerPostingGroup: "国外客户", VatRegistrationNo: "SG201912345K", Country: "SG"));
        GlOps.AddContact(m, new("Siam Office Supply Co., Ltd.", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0105556000033", Country: "TH"));
        GlOps.AddContact(m, new("Chanthaburi Fruit Cooperative", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0225556000044", Country: "TH"));
        GlOps.AddContact(m, new("Krungthep Media Co., Ltd.", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0105556000055", Country: "TH"));
        GlOps.AddContact(m, new("Speedy Logistics Co., Ltd.", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0105556000066", Country: "TH"));
        GlOps.AddContact(m, new("Rama Property Co., Ltd.", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0105556000077", Country: "TH"));
        GlOps.AddContact(m, new("Sukhumvit Restaurant Co., Ltd.", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0105556000088", Country: "TH"));
        GlOps.AddContact(m, new("Nok Srisuk（自由译者）", GenBusPostingGroup: "国内", FiscalPosition: "INDIVIDUAL", VendorPostingGroup: "国内供应商", VatRegistrationNo: "3100500000099", Country: "TH"));
        GlOps.AddContact(m, new("CloudSoft Pte. Ltd.", GenBusPostingGroup: "进口", FiscalPosition: "FOREIGN", VendorPostingGroup: "国外供应商", VatRegistrationNo: "SG201800001C", Country: "SG"));

        // Items carry their default Taxes directly (multi-tax: VAT + WHT on the same item!)
        GlOps.AddItem(m, new("办公设备", "台", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", Taxes: ["VAT7"]));
        GlOps.AddItem(m, new("新鲜榴莲", "公斤", GenProdPostingGroup: "农产品", InventoryPostingGroup: "商品", Taxes: ["EXEMPT"]));
        GlOps.AddItem(m, new("咨询服务", "次", Type: ItemType.Service, GenProdPostingGroup: "服务", Taxes: ["VAT7", "WHT53-SVC"]));
        GlOps.AddItem(m, new("广告服务", "次", Type: ItemType.Service, GenProdPostingGroup: "广告", Taxes: ["VAT7", "WHT53-AD"]));
        GlOps.AddItem(m, new("运输服务", "次", Type: ItemType.Service, GenProdPostingGroup: "运输", Taxes: ["VAT7", "WHT53-TRANS"]));
        GlOps.AddItem(m, new("办公室租金", "月", Type: ItemType.Service, GenProdPostingGroup: "租金", Taxes: ["EXEMPT", "WHT53-RENT"]));
        GlOps.AddItem(m, new("商务招待", "次", Type: ItemType.Service, GenProdPostingGroup: "招待", Taxes: ["VAT7ND"]));
        GlOps.AddItem(m, new("翻译服务", "次", Type: ItemType.Service, GenProdPostingGroup: "专业服务", Taxes: ["VAT7", "WHT53-SVC"]));
        GlOps.AddItem(m, new("软件许可", "年", Type: ItemType.Service, GenProdPostingGroup: "软件", Taxes: ["VAT7", "WHT54-ROY"]));

        Statements(m);
    }

    /// PP30 laid out by its boxes (tags and formulas), PP36, and the month's WHT forms.
    static void Statements(BcMaster m)
    {
        GlOps.PutVatStatement(m, "VAT", "PP30", new("ภ.พ.30 增值税月报（PP30）",
        [
            Text("销售"),
            F("1", "1. 本月销售额合计", "[2] + [3] + [4]", "1"),
            Tag("2", "2. 减：零税率销售额", "S0", "base", "sale", "2"),
            Tag("3", "3. 减：免税销售额", "SEX", "base", "sale", "3"),
            Tag("4", "4. 应税销售额", "S7", "base", "sale", "4"),
            Tag("5", "5. 本月销项税额", "S7", "amount", "sale", "5"),
            Text("采购"),
            Tag("6", "6. 可抵扣进项的采购额", "P7", "base", "purchase", "6"),
            Tag("7", "7. 本月进项税额", "P7", "amount", "purchase", "7"),
            Text("应纳税额"),
            F("8", "8. 本月应纳（销项 > 进项）", "max(0, [5] - [7])", "8"),
            F("9", "9. 本月多缴（进项 > 销项）", "max(0, [7] - [5])", "9"),
            Carry("10", "10. 上月结转的多缴税额", "12", "10"),
            F("11", "11. 应缴税额", "max(0, [8] - [10])", "11"),
            F("12", "12. 结转下月的多缴税额", "max(0, [9] + [10] - [8])", "12"),
            Tag("ND", "参考：不可抵扣的进项税（招待费，计入费用）", "ND", "non-deductible", "purchase"),
            new("95", "核对：总账 222101..222102 净额", "account", AccountTotaling: "222101..222102", CalcOppositeSign: true),
        ]));
        GlOps.PutVatStatement(m, "VAT", "PP36", new("ภ.พ.36 境外服务自行申报（PP36）",
        [
            Tag("1", "付给境外的服务费 / 许可费", "PP36", "base", "sale", "1"),
            Tag("2", "应缴增值税 7%", "PP36", "amount", "sale", "2"),
        ]));
        GlOps.PutVatStatement(m, "VAT", "预扣税", new("预扣税月报（ภ.ง.ด.3 / 53 / 54）和被客户代扣",
        [
            Tag("53B", "PND53 所得额", "PND53", "base", null, "53B"), Tag("53T", "PND53 预扣税额", "PND53", "amount", null, "53T"),
            Tag("3B", "PND3 所得额", "PND3", "base", null, "3B"), Tag("3T", "PND3 预扣税额", "PND3", "amount", null, "3T"),
            Tag("54B", "PND54 所得额", "PND54", "base", null, "54B"), Tag("54T", "PND54 预扣税额", "PND54", "amount", null, "54T"),
            Tag("WB", "被客户代扣的所得额（收到 50 ทวิ）", "WHT-IN", "base", null, "WB"), Tag("WT", "被客户代扣的税额（抵企业所得税）", "WHT-IN", "amount", null, "WT"),
        ]));
    }

    /// November 2026: a freight invoice paid in two parts; each payment withholds its share of the 1% WHT (BC APAC: WHT at payment).
    static void November(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 11, 20, 16, 0, 0);
        var freight = Bc(gl, "purchase", D(11, 3), "Speedy Logistics Co., Ltd.", Ln("运输服务", 1, 30000));
        Pay(gl, freight, D(11, 10), amount: 16050);
        Pay(gl, freight, D(11, 20));
    }

    /// October 2026: documents with VAT from the posting setup, WHT at payment; PP36 paid on 7 November.
    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Bc(gl, "purchase", D(10, 2), "Siam Office Supply Co., Ltd.", Ln("办公设备", 80, 8000));
        Bc(gl, "purchase", D(10, 3), "Chanthaburi Fruit Cooperative", Ln("新鲜榴莲", 1200, 70));
        var rent = Bc(gl, "purchase", D(10, 1), "Rama Property Co., Ltd.", Ln("办公室租金", 1, 60000));
        Bc(gl, "sale", D(10, 5), "Bangkok Retail Co., Ltd.", Ln("办公设备", 50, 14000));
        Bc(gl, "sale", D(10, 8), "Lion City Imports Pte. Ltd.", Ln("办公设备", 20, 11500));
        Bc(gl, "sale", D(10, 10), "Thai Fresh Market Co., Ltd.", Ln("新鲜榴莲", 1000, 120));
        var ad = Bc(gl, "purchase", D(10, 12), "Krungthep Media Co., Ltd.", Ln("广告服务", 1, 50000));
        var freight = Bc(gl, "purchase", D(10, 14), "Speedy Logistics Co., Ltd.", Ln("运输服务", 1, 20000));
        Bc(gl, "purchase", D(10, 16), "Sukhumvit Restaurant Co., Ltd.", Ln("商务招待", 1, 15000));
        var tr = Bc(gl, "purchase", D(10, 18), "Nok Srisuk（自由译者）", Ln("翻译服务", 1, 10000));
        var lic = Bc(gl, "purchase", D(10, 20), "CloudSoft Pte. Ltd.", Ln("软件许可", 1, 100000));
        var fee = Bc(gl, "sale", D(10, 22), "Bangkok Retail Co., Ltd.", Ln("咨询服务", 1, 80000));
        foreach (var inv in new[] { rent, ad, freight, tr, lic }) Pay(gl, inv, D(10, 25));
        Pay(gl, fee, D(10, 28));


        // PP36 for October paid on 7 November: the 7,000 owed is paid and the input VAT is realized (credited on the November PP30).
        gl.M.Clock = new DateTime(2026, 11, 7, 10, 0, 0);
        gl.PostTaxPayment(new("PP36", D(10, 1), D(10, 31), D(11, 7)));
    }
}
