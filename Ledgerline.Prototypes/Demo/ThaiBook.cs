using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// Thailand (THB): a small trading and service company, VAT 7%, export 0%, exempt sales, PP36 on an imported licence,
/// WHT on PND3 / PND53 / PND54 and WHT withheld by a customer. October 2026 posted in both tax models.
public static class ThaiBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", "银行存款（Bangkok Bank）"), ("1122", "应收账款（ลูกหนี้การค้า）"), ("1221", "预付所得税—被客户代扣（ภาษีถูกหัก ณ ที่จ่าย）"),
        ("1222", "预付所得税—被客户代扣（Odoo）"), ("1401", "商品采购（Odoo 用）"), ("1405", "库存商品（สินค้าคงเหลือ）"),
        ("2202", "应付账款（เจ้าหนี้การค้า）"), ("2241", "其他应付款"),
        ("222101", "销项税（ภาษีขาย）"), ("222102", "进项税（ภาษีซื้อ）"), ("222103", "应交增值税（结算）"), ("222104", "应交 PP36 增值税（ภ.พ.36）"),
        ("222111", "销项税（Odoo）"), ("222112", "进项税（Odoo）"), ("222114", "应交 PP36 增值税（Odoo）"),
        ("222121", "应交预扣税 PND3（个人）"), ("222122", "应交预扣税 PND53（公司）"), ("222123", "应交预扣税 PND54（境外）"),
        ("222131", "应交预扣税 PND3（Odoo）"), ("222132", "应交预扣税 PND53（Odoo）"), ("222133", "应交预扣税 PND54（Odoo）"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入"),
        ("640101", "销售成本"), ("6601", "销售费用—广告"), ("660102", "销售费用—运输"), ("6602", "管理费用"),
        ("660201", "管理费用—招待费"), ("660202", "管理费用—租金"), ("660203", "管理费用—专业服务费"), ("660204", "管理费用—软件许可费"),
    ], "Bangkok Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        OdooSetup(gl.M);
        gl.CreateVatPeriods(2026);
        October(gl);
        OpenReturn(gl, "2026-10");
        gl.M.Clock = null;
        gl.Notes.Add("泰国公司（THB，金额两位小数）。2026 年 10 月的业务按 BC 和 Odoo 两种税务模型各过了一遍：BC 单据用增值税过账设置，Odoo 单据（OINV-）用 Odoo 税和标签，各用各的税科目。");
        gl.Notes.Add("BC：PP30 看 税务 › 增值税报表（PP30 / PP36 两张）或增值税申报 VATR-2026-10；预扣税看 税务 › 预扣税分录（PND3 / PND53 / PND54，和客户代扣的 3%）。Odoo：税务 › 税务报表（按标签），选 2026-10。");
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

        // VAT: 7% (Royal Decree No. 807 keeps 7% to 30 Sep 2027), 0% export, exempt, entertainment not creditable, PP36, unregistered seller.
        Groups(m, "vat-bus", ("国内", "泰国境内登记了增值税的往来方"), ("出口", "境外客户（出口零税率）"), ("境外", "境外供应商（PP36 自行申报）"),
            ("个人", "没有登记增值税的个人（发票不带税）"));
        Groups(m, "vat-prod", ("VAT7", "一般货物和服务 7%"), ("免税", "免税（未加工农产品、不动产租赁）"), ("招待7", "招待费（进项税不得抵扣）"));
        GlOps.PutVatSetup(m, new("国内", "VAT7", 7, "222101", "222102", VatIdentifier: "VAT7"));
        GlOps.PutVatSetup(m, new("国内", "免税", 0, "222101", "222102", VatIdentifier: "EXEMPT", VatClause: "免税（《税法典》第 81 条：未加工农产品、不动产租赁）"));
        GlOps.PutVatSetup(m, new("国内", "招待7", 7, "222101", "222102", VatIdentifier: "VAT7ND", NonDeductiblePercent: 100,
            VatClause: "招待费的进项税不得抵扣（《税法典》第 82/5 条），计入费用"));
        GlOps.PutVatSetup(m, new("出口", "VAT7", 0, "222101", "222102", VatIdentifier: "ZERO", VatClause: "出口货物零税率（《税法典》第 80/1 条）"));
        GlOps.PutVatSetup(m, new("出口", "免税", 0, "222101", "222102", VatIdentifier: "EXEMPT"));
        GlOps.PutVatSetup(m, new("境外", "VAT7", 7, "222101", "222102", VatIdentifier: "PP36", CalcType: "reverse-charge", ReverseChargeVat: "222104",
            VatClause: "境外服务：付款方按 PP36 自行申报缴纳 7%（《税法典》第 83/6 条）"));
        GlOps.PutVatSetup(m, new("个人", "VAT7", 0, "222101", "222102", VatIdentifier: "NOVAT", VatClause: "卖方没有登记增值税，发票不带税"));
        GlOps.PutVatSetup(m, new("个人", "免税", 0, "222101", "222102", VatIdentifier: "NOVAT"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        // WHT (BC Asia-Pacific style): juristic payee → PND53, individual → PND3, foreign → PND54. Withheld at payment.
        Groups(m, "wht-bus", ("公司", "泰国法人（PND53）"), ("个人", "泰国个人（PND3）"), ("境外", "境外收款人（PND54）"));
        Groups(m, "wht-prod", ("服务", "服务费、专业服务费"), ("广告", "广告费"), ("运输", "运输费"), ("租金", "租金"), ("特许权", "特许权使用费（软件许可）"));
        foreach (var (prod, pct, type) in new[] { ("服务", 3m, "服务费"), ("广告", 2m, "广告费"), ("运输", 1m, "运输费"), ("租金", 5m, "租金") })
            GlOps.PutWhtSetup(m, new("公司", prod, pct, "222122", "1221", $"{type} {pct}%", "PND53"));
        GlOps.PutWhtSetup(m, new("个人", "服务", 3, "222121", "1221", "服务费 3%（第 40(2) 条所得）", "PND3"));
        GlOps.PutWhtSetup(m, new("个人", "租金", 5, "222121", "1221", "租金 5%（第 40(5) 条所得）", "PND3"));
        GlOps.PutWhtSetup(m, new("境外", "特许权", 15, "222123", null, "特许权使用费 15%（第 70 条）", "PND54"));
        GlOps.PutWhtSetup(m, new("境外", "服务", 15, "222123", null, "服务费 15%（第 70 条）", "PND54"));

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

    /// PP30 laid out by its boxes, and PP36 for the imported service.
    static void Statements(BcMaster m)
    {
        GlOps.PutVatStatement(m, "VAT", "PP30", new("ภ.พ.30 增值税月报（PP30）",
        [
            Text("销售"),
            Row("10", "1. 本月销售额合计", "20..40", "1"),
            V("20", "2. 减：零税率销售额", "sale", "出口", null, "base", "2"),
            V("30", "3. 减：免税销售额", "sale", "国内", "免税", "base", "3"),
            V("40", "4. 应税销售额", "sale", "国内", "VAT7", "base", "4"),
            V("50", "5. 本月销项税额", "sale", "国内", "VAT7", "amount", "5"),
            Text("采购"),
            V("61", "境内采购额（VAT7）", "purchase", "国内", "VAT7", "base", print: false),
            V("62", "境外服务额（PP36）", "purchase", "境外", "VAT7", "base", print: false),
            Row("60", "6. 可抵扣进项的采购额", "61|62", "6"),
            V("71", "境内进项税", "purchase", "国内", "VAT7", "amount", print: false),
            V("72", "PP36 已缴增值税", "purchase", "境外", "VAT7", "amount", print: false),
            Row("70", "7. 本月进项税额", "71|72", "7"),
            Text("应纳税额"),
            Row("75", "进项税（取负数）", "70", opp: true, print: false),
            Row("80", "8/9. 本月应纳（正数）/ 多缴（负数），未减上月留抵", "50|75", "8/9"),
            V("90", "参考：不可抵扣的进项税（招待费，计入费用）", "purchase", "国内", "招待7", "non-deductible"),
            new("95", "核对：总账 222101..222102 净额", "account", AccountTotaling: "222101..222102", CalcOppositeSign: true),
        ]));
        GlOps.PutVatStatement(m, "VAT", "PP36", new("ภ.พ.36 境外服务自行申报（PP36）",
        [
            V("10", "付给境外的服务费 / 许可费", "sale", "境外", null, "base", "1"),
            V("20", "应缴增值税 7%", "sale", "境外", null, "amount", "2"),
        ]));
    }

    static void OdooSetup(BcMaster m)
    {
        var c = m.Odoo = new OdooConfig();
        string Out = "222111", In = "222112", Pp36 = "222114";
        c.TagNames = new()
        {
            ["TH2"] = "零税率销售额", ["TH3"] = "免税销售额", ["TH4"] = "应税销售额", ["TH5"] = "销项税额", ["TH6"] = "可抵扣进项的采购额", ["TH7"] = "进项税额",
            ["THND"] = "不可抵扣进项税", ["TH36B"] = "PP36 付款额", ["TH36T"] = "PP36 增值税", ["53B"] = "PND53 所得额", ["53T"] = "PND53 税额",
            ["3B"] = "PND3 所得额", ["3T"] = "PND3 税额", ["54B"] = "PND54 所得额", ["54T"] = "PND54 税额", ["W3B"] = "被代扣的所得额", ["W3T"] = "被代扣的税额",
        };
        Tax(c, "销项 VAT 7%", OTaxUse.Sale, 7, "VAT 7%", [B("+TH4"), T(m, Out, 100, "+TH5")]);
        Tax(c, "零税率 0%（出口）", OTaxUse.Sale, 0, "VAT 0%", [B("+TH2"), T(m, Out, 100)]);
        Tax(c, "免税销售", OTaxUse.Sale, 0, "免税", [B("+TH3"), T(m, Out, 100)]);
        Tax(c, "进项 VAT 7%", OTaxUse.Purchase, 7, "VAT 7%", [B("+TH6"), T(m, In, 100, "+TH7")]);
        Tax(c, "进项 VAT 7%（招待，不可抵扣）", OTaxUse.Purchase, 7, "VAT 7%", [B(), T(m, null, 100, "+THND")]);
        Tax(c, "免税采购", OTaxUse.Purchase, 0, "免税", [B(), T(m, In, 100)]);
        Tax(c, "PP36 7%（境外服务）", OTaxUse.Purchase, 7, "PP36", [B("+TH36B", "+TH6"), T(m, In, 100, "+TH7"), T(m, Pp36, -100, "+TH36T")]);
        // WHT as negative taxes on the bill (Odoo's classic way): the payable shrinks, the WHT account is credited.
        foreach (var (name, pct) in new[] { ("预扣税 3% 服务（PND53）", 3m), ("预扣税 2% 广告（PND53）", 2m), ("预扣税 1% 运输（PND53）", 1m), ("预扣税 5% 租金（PND53）", 5m) })
            Tax(c, name, OTaxUse.Purchase, -pct, "预扣税", [B("+53B"), T(m, "222132", 100, "+53T")]);
        Tax(c, "预扣税 3% 个人服务（PND3）", OTaxUse.Purchase, -3, "预扣税", [B("+3B"), T(m, "222131", 100, "+3T")]);
        Tax(c, "预扣税 15% 境外（PND54）", OTaxUse.Purchase, -15, "预扣税", [B("+54B"), T(m, "222133", 100, "+54T")]);
        Tax(c, "被客户代扣 3%", OTaxUse.Sale, -3, "预扣税", [B("+W3B"), T(m, "1222", 100, "+W3T")]);

        c.FiscalPositions =
        [
            new OFiscalPosition { Name = "出口", TaxMap = [new("销项 VAT 7%", "零税率 0%（出口）")], AccountMap = [new("600101", "600102")] },
            new OFiscalPosition { Name = "境外服务（PP36）", TaxMap = [new("进项 VAT 7%", "PP36 7%（境外服务）")] },
        ];
        c.Report =
        [
            new() { Box = "2", Name = "PP30 2. 零税率销售额", Tags = "TH2" },
            new() { Box = "3", Name = "PP30 3. 免税销售额", Tags = "TH3" },
            new() { Box = "4", Name = "PP30 4. 应税销售额", Tags = "TH4" },
            new() { Box = "1", Name = "PP30 1. 本月销售额合计", Formula = "B2 + B3 + B4" },
            new() { Box = "5", Name = "PP30 5. 本月销项税额", Tags = "TH5" },
            new() { Box = "6", Name = "PP30 6. 可抵扣进项的采购额", Tags = "TH6" },
            new() { Box = "7", Name = "PP30 7. 本月进项税额", Tags = "TH7" },
            new() { Box = "8", Name = "PP30 8/9. 应纳（正）/ 多缴（负），未减上月留抵", Formula = "B5 - B7" },
            new() { Box = "ND", Name = "参考：不可抵扣进项税（计入费用）", Tags = "THND" },
            new() { Box = "36B", Name = "PP36 付给境外的金额", Tags = "TH36B" },
            new() { Box = "36T", Name = "PP36 应缴增值税", Tags = "TH36T" },
            new() { Box = "53B", Name = "PND53 所得额", Tags = "53B" },
            new() { Box = "53T", Name = "PND53 预扣税额", Tags = "53T" },
            new() { Box = "3B", Name = "PND3 所得额", Tags = "3B" },
            new() { Box = "3T", Name = "PND3 预扣税额", Tags = "3T" },
            new() { Box = "54B", Name = "PND54 所得额", Tags = "54B" },
            new() { Box = "54T", Name = "PND54 预扣税额", Tags = "54T" },
            new() { Box = "W3B", Name = "被客户代扣的所得额（50 ทวิ 收到）", Tags = "W3B" },
            new() { Box = "W3T", Name = "被客户代扣的税额（抵企业所得税）", Tags = "W3T" },
        ];
        foreach (var (name, fp) in new[] { ("Lion City Imports Pte. Ltd.", "出口"), ("CloudSoft Pte. Ltd.", "境外服务（PP36）") })
            m.Contacts.First(x => x.Name == name).FiscalPosition = fp;
    }

    /// October 2026, once with BC documents (VAT posting setup, WHT at payment) and once with Odoo invoices (taxes and tags).
    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        // ---- BC ----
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

        // ---- Odoo: the same month as customer invoices / vendor bills with Odoo taxes ----
        Odoo(gl, "purchase", D(10, 2), "Siam Office Supply Co., Ltd.", O("办公设备", 80, 8000, "进项 VAT 7%"));
        Odoo(gl, "purchase", D(10, 3), "Chanthaburi Fruit Cooperative", O("新鲜榴莲", 1200, 70, "免税采购"));
        Odoo(gl, "purchase", D(10, 1), "Rama Property Co., Ltd.", O("办公室租金", 1, 60000, "免税采购", "预扣税 5% 租金（PND53）"));
        Odoo(gl, "sale", D(10, 5), "Bangkok Retail Co., Ltd.", O("办公设备", 50, 14000, "销项 VAT 7%"));
        Odoo(gl, "sale", D(10, 8), "Lion City Imports Pte. Ltd.", O("办公设备", 20, 11500, "销项 VAT 7%"));
        Odoo(gl, "sale", D(10, 10), "Thai Fresh Market Co., Ltd.", O("新鲜榴莲", 1000, 120, "免税销售"));
        Odoo(gl, "purchase", D(10, 12), "Krungthep Media Co., Ltd.", O("广告服务", 1, 50000, "进项 VAT 7%", "预扣税 2% 广告（PND53）"));
        Odoo(gl, "purchase", D(10, 14), "Speedy Logistics Co., Ltd.", O("运输服务", 1, 20000, "进项 VAT 7%", "预扣税 1% 运输（PND53）"));
        Odoo(gl, "purchase", D(10, 16), "Sukhumvit Restaurant Co., Ltd.", O("商务招待", 1, 15000, "进项 VAT 7%（招待，不可抵扣）"));
        Odoo(gl, "purchase", D(10, 18), "Nok Srisuk（自由译者）", O("翻译服务", 1, 10000, "预扣税 3% 个人服务（PND3）"));
        Odoo(gl, "purchase", D(10, 20), "CloudSoft Pte. Ltd.", O("软件许可", 1, 100000, "进项 VAT 7%", "预扣税 15% 境外（PND54）"));
        Odoo(gl, "sale", D(10, 22), "Bangkok Retail Co., Ltd.", O("咨询服务", 1, 80000, "销项 VAT 7%", "被客户代扣 3%"));
    }
}
