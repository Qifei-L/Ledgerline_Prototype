using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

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
        foreach (var loc in new[] { "", "曼谷仓" }) GlOps.PutInventorySetup(m, new(loc, "商品", "1405"));

        // General posting setup: what each kind of goods / service posts to (sales, COGS, purchase).
        foreach (var bus in new[] { "国内", "出口", "境外", "" })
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

        // VAT: 7% (Royal Decree No. 807 keeps 7% to 30 Sep 2027), 0% export, exempt, entertainment not creditable, PP36, unregistered seller.
        // Tags: S7 / S0 / SEX = sales at 7%, zero-rated, exempt; P7 = purchases with creditable input VAT; ND = not creditable; PP36.
        Groups(m, "vat-bus", ("国内", "泰国境内登记了增值税的往来方"), ("出口", "境外客户（出口零税率）"), ("境外", "境外供应商（PP36 自行申报）"),
            ("个人", "没有登记增值税的个人（发票不带税）"));
        Groups(m, "vat-prod", ("VAT7", "一般货物和服务 7%"), ("免税", "免税（未加工农产品、不动产租赁）"), ("招待7", "招待费（进项税不得抵扣）"));
        GlOps.PutVatSetup(m, new("国内", "VAT7", 7, VatIdentifier: "VAT7", Repartition: [Sale("222101", "S7"), Buy(100, "222102", "P7")]));
        GlOps.PutVatSetup(m, new("国内", "免税", 0, VatIdentifier: "EXEMPT", Repartition: [Sale("222101", "SEX"), Buy(100, "222102", "PEX")],
            VatClause: "免税（《税法典》第 81 条：未加工农产品、不动产租赁）"));
        GlOps.PutVatSetup(m, new("国内", "招待7", 7, VatIdentifier: "VAT7ND", Repartition: [Sale("222101", "S7"), Buy(100, null, "ND")],
            VatClause: "招待费的进项税不得抵扣（《税法典》第 82/5 条），计入费用"));
        foreach (var prod in new[] { "VAT7", "免税" })
            GlOps.PutVatSetup(m, new("出口", prod, 0, VatIdentifier: "ZERO", Repartition: [Sale("222101", "S0")], VatClause: "出口货物零税率（《税法典》第 80/1 条）"));
        // PP36: the buyer owes 7% at once (−100% → 222104); the input VAT (+100%) waits on 222105 until the PP36 VAT is paid.
        GlOps.PutVatSetup(m, new("境外", "VAT7", 7, VatIdentifier: "PP36", CalcType: "reverse-charge",
            Repartition: [Sale("222101"), BuyLater(100, "222102", "P7"), Buy(-100, "222104", "PP36")],
            Unrealized: "tax-payment", UnrealizedPurchaseAccount: "222105", TaxPaymentForm: "PP36",
            VatClause: "境外服务：付款方按 PP36 自行申报缴纳 7%（《税法典》第 83/6 条）；进项税在缴纳 PP36 的当月抵扣"));
        foreach (var prod in new[] { "VAT7", "免税" })
            GlOps.PutVatSetup(m, new("个人", prod, 0, VatIdentifier: "NOVAT", Repartition: [Buy(100, "222102")], VatClause: "卖方没有登记增值税，发票不带税"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        // WHT (BC Asia-Pacific style): juristic payee → PND53, individual → PND3, foreign → PND54. Withheld at payment; same tags engine.
        Groups(m, "wht-bus", ("公司", "泰国法人（PND53）"), ("个人", "泰国个人（PND3）"), ("境外", "境外收款人（PND54）"));
        Groups(m, "wht-prod", ("服务", "服务费、专业服务费"), ("广告", "广告费"), ("运输", "运输费"), ("租金", "租金"), ("特许权", "特许权使用费（软件许可）"));
        foreach (var (prod, pct, type) in new[] { ("服务", 3m, "服务费"), ("广告", 2m, "广告费"), ("运输", 1m, "运输费"), ("租金", 5m, "租金") })
            GlOps.PutWhtSetup(m, new("公司", prod, pct, "222122", "1221", $"{type} {pct}%", "PND53", PayableTags: ["PND53"], PrepaidTags: ["WHT-IN"]));
        GlOps.PutWhtSetup(m, new("个人", "服务", 3, "222121", "1221", "服务费 3%（第 40(2) 条所得）", "PND3", PayableTags: ["PND3"], PrepaidTags: ["WHT-IN"]));
        GlOps.PutWhtSetup(m, new("个人", "租金", 5, "222121", "1221", "租金 5%（第 40(5) 条所得）", "PND3", PayableTags: ["PND3"], PrepaidTags: ["WHT-IN"]));
        GlOps.PutWhtSetup(m, new("境外", "特许权", 15, "222123", null, "特许权使用费 15%（第 70 条）", "PND54", PayableTags: ["PND54"]));
        GlOps.PutWhtSetup(m, new("境外", "服务", 15, "222123", null, "服务费 15%（第 70 条）", "PND54", PayableTags: ["PND54"]));

        // Customers and vendors
        GlOps.AddContact(m, new("Bangkok Retail Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户",
            VatRegistrationNo: "0105556000011", Country: "TH", WhtBusPostingGroup: "公司"));
        GlOps.AddContact(m, new("Thai Fresh Market Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户",
            VatRegistrationNo: "0105556000022", Country: "TH", WhtBusPostingGroup: "公司"));
        GlOps.AddContact(m, new("Lion City Imports Pte. Ltd.", GenBusPostingGroup: "出口", VatBusPostingGroup: "出口", CustomerPostingGroup: "国外客户",
            VatRegistrationNo: "SG201912345K", Country: "SG"));
        GlOps.AddContact(m, new("Siam Office Supply Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "0105556000033", Country: "TH", WhtBusPostingGroup: "公司"));
        GlOps.AddContact(m, new("Chanthaburi Fruit Cooperative", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "0225556000044", Country: "TH"));
        GlOps.AddContact(m, new("Krungthep Media Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "0105556000055", Country: "TH", WhtBusPostingGroup: "公司"));
        GlOps.AddContact(m, new("Speedy Logistics Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "0105556000066", Country: "TH", WhtBusPostingGroup: "公司"));
        GlOps.AddContact(m, new("Rama Property Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "0105556000077", Country: "TH", WhtBusPostingGroup: "公司"));
        GlOps.AddContact(m, new("Sukhumvit Restaurant Co., Ltd.", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "0105556000088", Country: "TH"));
        GlOps.AddContact(m, new("Nok Srisuk（自由译者）", GenBusPostingGroup: "国内", VatBusPostingGroup: "个人", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "3100500000099", Country: "TH", WhtBusPostingGroup: "个人"));
        GlOps.AddContact(m, new("CloudSoft Pte. Ltd.", GenBusPostingGroup: "境外", VatBusPostingGroup: "境外", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "SG201800001C", Country: "SG", WhtBusPostingGroup: "境外"));

        // Items
        GlOps.AddItem(m, new("办公设备", "台", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT7"));
        GlOps.AddItem(m, new("新鲜榴莲", "公斤", GenProdPostingGroup: "农产品", InventoryPostingGroup: "商品", VatProdPostingGroup: "免税"));
        GlOps.AddItem(m, new("咨询服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT7", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new("广告服务", "次", Type: "service", GenProdPostingGroup: "广告", VatProdPostingGroup: "VAT7", WhtProdPostingGroup: "广告"));
        GlOps.AddItem(m, new("运输服务", "次", Type: "service", GenProdPostingGroup: "运输", VatProdPostingGroup: "VAT7", WhtProdPostingGroup: "运输"));
        GlOps.AddItem(m, new("办公室租金", "月", Type: "service", GenProdPostingGroup: "租金", VatProdPostingGroup: "免税", WhtProdPostingGroup: "租金"));
        GlOps.AddItem(m, new("商务招待", "次", Type: "service", GenProdPostingGroup: "招待", VatProdPostingGroup: "招待7"));
        GlOps.AddItem(m, new("翻译服务", "次", Type: "service", GenProdPostingGroup: "专业服务", VatProdPostingGroup: "VAT7", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new("软件许可", "年", Type: "service", GenProdPostingGroup: "软件", VatProdPostingGroup: "VAT7", WhtProdPostingGroup: "特许权"));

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
        var freight = Bc(gl, "purchase", D(11, 3), "Speedy Logistics Co., Ltd.", L("运输服务", 1, 30000));
        Pay(gl, freight, D(11, 10), amount: 16050);
        Pay(gl, freight, D(11, 20));
    }

    /// October 2026: documents with VAT from the posting setup, WHT at payment; PP36 paid on 7 November.
    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Bc(gl, "purchase", D(10, 2), "Siam Office Supply Co., Ltd.", L("办公设备", 80, 8000));
        Bc(gl, "purchase", D(10, 3), "Chanthaburi Fruit Cooperative", L("新鲜榴莲", 1200, 70));
        var rent = Bc(gl, "purchase", D(10, 1), "Rama Property Co., Ltd.", L("办公室租金", 1, 60000));
        Bc(gl, "sale", D(10, 5), "Bangkok Retail Co., Ltd.", L("办公设备", 50, 14000));
        Bc(gl, "sale", D(10, 8), "Lion City Imports Pte. Ltd.", L("办公设备", 20, 11500));
        Bc(gl, "sale", D(10, 10), "Thai Fresh Market Co., Ltd.", L("新鲜榴莲", 1000, 120));
        var ad = Bc(gl, "purchase", D(10, 12), "Krungthep Media Co., Ltd.", L("广告服务", 1, 50000));
        var freight = Bc(gl, "purchase", D(10, 14), "Speedy Logistics Co., Ltd.", L("运输服务", 1, 20000));
        Bc(gl, "purchase", D(10, 16), "Sukhumvit Restaurant Co., Ltd.", L("商务招待", 1, 15000));
        var tr = Bc(gl, "purchase", D(10, 18), "Nok Srisuk（自由译者）", L("翻译服务", 1, 10000));
        var lic = Bc(gl, "purchase", D(10, 20), "CloudSoft Pte. Ltd.", L("软件许可", 1, 100000));
        var fee = Bc(gl, "sale", D(10, 22), "Bangkok Retail Co., Ltd.", L("咨询服务", 1, 80000));
        foreach (var inv in new[] { rent, ad, freight, tr, lic }) Pay(gl, inv, D(10, 25));
        Pay(gl, fee, D(10, 28));


        // PP36 for October paid on 7 November: the 7,000 owed is paid and the input VAT is realized (credited on the November PP30).
        gl.M.Clock = new DateTime(2026, 11, 7, 10, 0, 0);
        gl.PostTaxPayment(new("PP36", D(10, 1), D(10, 31), D(11, 7)));
    }
}
