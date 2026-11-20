using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// Vietnam (VND, no decimals): VAT 10%, the temporary 8% (Resolution 204/2025/QH15, Decree 174/2025, to 31 Dec 2026),
/// 5%, 0% export, not subject; a cash purchase ≥ 5 million whose input VAT can't be deducted; a foreign contractor (FCT VAT + CIT);
/// PIT withheld from an individual. October 2026 posted in both tax models.
public static class VietnamBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1001", "库存现金（Tiền mặt）"), ("1002", "银行存款（Tiền gửi ngân hàng）"), ("1122", "应收账款（Phải thu khách hàng）"),
        ("1401", "商品采购（Odoo 用）"), ("1405", "库存商品（Hàng hóa）"),
        ("2202", "应付账款（Phải trả người bán）"), ("2241", "其他应付款"),
        ("222101", "销项税（Thuế GTGT đầu ra）"), ("222102", "进项税（Thuế GTGT được khấu trừ）"), ("222103", "应交增值税（结算）"),
        ("222111", "销项税（Odoo）"), ("222112", "进项税（Odoo）"),
        ("222121", "应交外国承包商增值税（Thuế GTGT nhà thầu）"), ("222122", "应交外国承包商企业所得税（Thuế TNDN nhà thầu）"),
        ("222123", "应交个人所得税—代扣（Thuế TNCN）"),
        ("222131", "应交外国承包商增值税（Odoo）"), ("222132", "应交外国承包商企业所得税（Odoo）"), ("222133", "应交个人所得税—代扣（Odoo）"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入（培训）"),
        ("640101", "销售成本"), ("6602", "管理费用"), ("660203", "管理费用—专业服务费"), ("660204", "管理费用—境外咨询费"), ("660205", "管理费用—办公用品"),
    ], "Vietcombank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        OdooSetup(gl.M);
        gl.CreateVatPeriods(2026);
        Months(gl);
        OpenReturn(gl, "2026-10");
        gl.M.Clock = null;
        gl.Notes.Add("越南公司（VND，金额没有小数，舍入到整数越盾，半数远离零）。2026 年 10 月的业务按 BC 和 Odoo 两种税务模型各过了一遍。");
        gl.Notes.Add("BC：01/GTGT 看 税务 › 增值税报表（01-GTGT）或增值税申报 VATR-2026-10；外国承包商税和个人所得税看 税务 › 预扣税分录。Odoo：税务 › 税务报表（按标签），选 2026-10。");
        gl.Notes.Add("10-16 办公用品 6,123,457 越盾用现金付（≥ 500 万），这一行把增值税产品过账组改成「8%-ND」，进项税不可抵扣、计入费用。10-20 外国承包商的账单分两行：服务 95,000,000 和承包商增值税 5,000,000（全额税），付款时扣外国承包商增值税和 5% 企业所得税。");
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        m.BankAccounts.Add(new BankAccount { Code = "现金", AccountId = m.AccByCode("1001") });
        GlOps.AddLocation(m, new("胡志明仓"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国内客户", "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国外客户", "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国内供应商", "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国外供应商", "2202"));
        foreach (var loc in new[] { "", "胡志明仓" }) GlOps.PutInventorySetup(m, new(loc, "商品", "1405"));
        foreach (var bus in new[] { "国内", "出口", "境外", "" })
        {
            GlOps.PutGeneralSetup(m, new(bus, "商品", bus == "出口" ? "600102" : bus == "" ? null : "600101", "640101", "1401", "640101"));
            if (bus == "") continue;
            foreach (var (prod, acc) in new[] { ("服务", "660203"), ("办公用品", "660205"), ("境外服务", "660204"), ("税金", "6602") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }

        // VAT
        Groups(m, "vat-bus", ("国内", "越南境内往来方"), ("出口", "境外客户（出口 0%）"), ("境外", "外国承包商（直接法，付款方代扣）"), ("个人", "个人（不开增值税发票）"));
        Groups(m, "vat-prod", ("10%", "一般 10%（金属制品等不减税的）"), ("8%", "减按 8%（Nghị định 174/2025，至 2026-12-31）"), ("5%", "5%（医疗器械等）"),
            ("KCT", "不征增值税（Không chịu thuế，如职业培训）"), ("8%-ND", "8% 但进项不可抵扣（≥ 500 万未用非现金支付）"), ("DV", "购进服务"),
            ("FCTVAT", "外国承包商增值税（整行都是税）"));
        GlOps.PutVatSetup(m, new("国内", "10%", 10, "222101", "222102", VatIdentifier: "VAT10"));
        GlOps.PutVatSetup(m, new("国内", "8%", 8, "222101", "222102", VatIdentifier: "VAT8",
            VatClause: "减按 8%（Nghị quyết 204/2025/QH15、Nghị định 174/2025/NĐ-CP，2025-07-01 至 2026-12-31）"));
        GlOps.PutVatSetup(m, new("国内", "5%", 5, "222101", "222102", VatIdentifier: "VAT5"));
        GlOps.PutVatSetup(m, new("国内", "KCT", 0, "222101", "222102", VatIdentifier: "KCT", VatClause: "不征增值税（Luật Thuế GTGT 48/2024/QH15 第 5 条）"));
        GlOps.PutVatSetup(m, new("国内", "8%-ND", 8, "222101", "222102", VatIdentifier: "VAT8ND", NonDeductiblePercent: 100,
            VatClause: "单张发票含税 ≥ 500 万越盾而没有非现金支付凭证，进项税不得抵扣（Nghị định 181/2025/NĐ-CP）"));
        foreach (var prod in new[] { "10%", "8%", "5%" })
            GlOps.PutVatSetup(m, new("出口", prod, 0, "222101", "222102", VatIdentifier: "VAT0", VatClause: "出口货物 0%"));
        GlOps.PutVatSetup(m, new("境外", "DV", 0, "222101", "222102", VatIdentifier: "FCTBASE", VatClause: "外国承包商服务：增值税在承包商增值税一行"));
        GlOps.PutVatSetup(m, new("境外", "FCTVAT", 5, "222101", "222102", VatIdentifier: "FCTVAT", CalcType: "full",
            VatClause: "外国承包商增值税（服务 5% × 含税收入），付款方代缴后作为进项抵扣"));
        GlOps.PutVatSetup(m, new("个人", "DV", 0, "222101", "222102", VatIdentifier: "NOVAT"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        // Withholding: foreign contractor tax and PIT. Domestic companies don't withhold from each other.
        Groups(m, "wht-bus", ("外国承包商", "外国承包商（Nhà thầu nước ngoài）"), ("个人", "没有劳动合同的个人"));
        Groups(m, "wht-prod", ("FCT-CIT", "外国承包商企业所得税"), ("FCT-VAT", "外国承包商增值税（账单上已算好）"), ("PIT", "个人劳务所得"));
        GlOps.PutWhtSetup(m, new("外国承包商", "FCT-CIT", 5, "222122", null, "企业所得税 5%（服务）", "FCT"));
        GlOps.PutWhtSetup(m, new("外国承包商", "FCT-VAT", 100, "222121", null, "增值税 5%（服务，账单上的税额全扣）", "FCT"));
        GlOps.PutWhtSetup(m, new("个人", "PIT", 10, "222123", null, "个人劳务所得 10%（单次 ≥ 500 万越盾）", "PIT"));

        GlOps.AddContact(m, new("Công ty TNHH Phú Thịnh", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "0301234567", Country: "VN"));
        GlOps.AddContact(m, new("Phòng khám Tâm An", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "0302345678", Country: "VN"));
        GlOps.AddContact(m, new("Tokyo Denki K.K.", GenBusPostingGroup: "出口", VatBusPostingGroup: "出口", CustomerPostingGroup: "国外客户", VatRegistrationNo: "JP-T1234567890123", Country: "JP"));
        GlOps.AddContact(m, new("Công ty TNHH Điện tử Minh Long", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0303456789", Country: "VN"));
        GlOps.AddContact(m, new("Công ty CP Thép Hòa Bình", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0304567890", Country: "VN"));
        GlOps.AddContact(m, new("Công ty TNHH Thiết bị Y tế An Phát", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0305678901", Country: "VN"));
        GlOps.AddContact(m, new("Cửa hàng Văn phòng phẩm Hồng Hà", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "0306789012", Country: "VN"));
        GlOps.AddContact(m, new("Lion Consulting Pte. Ltd.", GenBusPostingGroup: "境外", VatBusPostingGroup: "境外", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "SG201700002D", Country: "SG", WhtBusPostingGroup: "外国承包商"));
        GlOps.AddContact(m, new("Nguyễn Văn An（自由译者）", GenBusPostingGroup: "国内", VatBusPostingGroup: "个人", VendorPostingGroup: "国内供应商",
            VatRegistrationNo: "079012345678", Country: "VN", WhtBusPostingGroup: "个人"));

        GlOps.AddItem(m, new("笔记本电脑", "台", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "8%"));
        GlOps.AddItem(m, new("钢管", "根", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "10%"));
        GlOps.AddItem(m, new("医疗器械", "套", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "5%"));
        GlOps.AddItem(m, new("职业培训", "期", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "KCT"));
        GlOps.AddItem(m, new("办公用品", "批", Type: "non-inventory", GenProdPostingGroup: "办公用品", VatProdPostingGroup: "8%"));
        GlOps.AddItem(m, new("境外咨询服务", "次", Type: "service", GenProdPostingGroup: "境外服务", VatProdPostingGroup: "DV", WhtProdPostingGroup: "FCT-CIT"));
        GlOps.AddItem(m, new("外国承包商增值税", "次", Type: "service", GenProdPostingGroup: "税金", VatProdPostingGroup: "FCTVAT", WhtProdPostingGroup: "FCT-VAT"));
        GlOps.AddItem(m, new("翻译服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "DV", WhtProdPostingGroup: "PIT"));

        Statement(m);
    }

    /// 01/GTGT (Circular 89/2026 layout; the indicator numbers are the ones on the form).
    static void Statement(BcMaster m)
    {
        GlOps.PutVatStatement(m, "VAT", "01-GTGT", new("Tờ khai thuế GTGT 01/GTGT（抵扣法）",
        [
            Text("[22] 上期留抵：取上期申报的 [43]（本原型不带入，第一期为 0）"),
            Text("一、进项"),
            V("231", "购进 8%", "purchase", "国内", "8%", "base", print: false),
            V("232", "购进 10%", "purchase", "国内", "10%", "base", print: false),
            V("233", "购进 5%", "purchase", "国内", "5%", "base", print: false),
            V("234", "外国承包商服务", "purchase", "境外", "DV", "base", print: false),
            Row("23", "[23] 购进货物和服务的价值", "231..234", "[23]"),
            V("241", "进项税 8%", "purchase", "国内", "8%", "amount", print: false),
            V("242", "进项税 10%", "purchase", "国内", "10%", "amount", print: false),
            V("243", "进项税 5%", "purchase", "国内", "5%", "amount", print: false),
            V("244", "代缴的外国承包商增值税", "purchase", "境外", "FCTVAT", "amount", print: false),
            Row("24", "[24] 购进的进项税额", "241..244", "[24]"),
            Row("25", "[25] 本期可抵扣的进项税额", "24", "[25]"),
            Text("二、销项"),
            V("26", "[26] 不征增值税的销售额", "sale", "国内", "KCT", "base", "[26]"),
            V("29", "[29] 0% 销售额", "sale", "出口", null, "base", "[29]"),
            V("30", "[30] 5% 销售额", "sale", "国内", "5%", "base", "[30]"),
            V("31", "[31] 5% 销项税", "sale", "国内", "5%", "amount", "[31]"),
            V("321", "10% 销售额", "sale", "国内", "10%", "base", print: false),
            V("322", "8% 销售额（减税）", "sale", "国内", "8%", "base", print: false),
            Row("32", "[32] 10% 销售额（含减按 8% 的）", "321|322", "[32]"),
            V("331", "10% 销项税", "sale", "国内", "10%", "amount", print: false),
            V("332", "8% 销项税", "sale", "国内", "8%", "amount", print: false),
            Row("33", "[33] 10% 销项税（含按 8% 算的）", "331|332", "[33]"),
            Row("27", "[27] 应税销售额 = [29] + [30] + [32]", "29|30|32", "[27]"),
            Row("28", "[28] 销项税 = [31] + [33]", "31|33", "[28]"),
            Row("34", "[34] 销售额合计 = [26] + [27]", "26|27", "[34]"),
            Row("35", "[35] 销项税合计 = [28]", "28", "[35]"),
            Text("三、应纳税额"),
            Row("251", "可抵扣进项（取负数）", "25", opp: true, print: false),
            Row("36", "[36] 本期产生的增值税 = [35] − [25]", "35|251", "[36]"),
            Row("40", "[40a]/[41] 应纳（正）/ 留抵（负），未减 [22]", "36", "[40a]/[41]"),
            Text("附表（Nghị định 174）：减按 8% 的销售额；减少的税额 = 销售额 × 2%（报表行不能乘，见下一行的销售额）"),
            V("96", "减按 8% 的销售额", "sale", "国内", "8%", "base", "PL-174"),
            V("90", "参考：不可抵扣的进项税（计入费用）", "purchase", "国内", "8%-ND", "non-deductible"),
            new("95", "核对：总账 222101..222102 净额", "account", AccountTotaling: "222101..222102", CalcOppositeSign: true),
        ]));
    }

    static void OdooSetup(BcMaster m)
    {
        var c = m.Odoo = new OdooConfig();
        string Out = "222111", In = "222112";
        c.TagNames = new()
        {
            ["23"] = "购进价值", ["24"] = "进项税", ["26"] = "不征税销售额", ["29"] = "0% 销售额", ["30"] = "5% 销售额", ["31"] = "5% 销项税",
            ["32"] = "10%（含 8%）销售额", ["33"] = "10%（含 8%）销项税", ["PL8"] = "减按 8% 的销售额", ["ND"] = "不可抵扣进项税",
            ["FCTV"] = "外国承包商增值税", ["FCTB"] = "外国承包商企业所得税的收入", ["FCTC"] = "外国承包商企业所得税", ["PITB"] = "个人劳务所得", ["PIT"] = "代扣个人所得税",
        };
        Tax(c, "GTGT 10%", OTaxUse.Sale, 10, "10%", [B("+32"), T(m, Out, 100, "+33")]);
        Tax(c, "GTGT 8%（减税）", OTaxUse.Sale, 8, "8%", [B("+32", "+PL8"), T(m, Out, 100, "+33")]);
        Tax(c, "GTGT 5%", OTaxUse.Sale, 5, "5%", [B("+30"), T(m, Out, 100, "+31")]);
        Tax(c, "GTGT 0%（出口）", OTaxUse.Sale, 0, "0%", [B("+29"), T(m, Out, 100)]);
        Tax(c, "不征税（KCT）", OTaxUse.Sale, 0, "KCT", [B("+26"), T(m, Out, 100)]);
        foreach (var (name, pct) in new[] { ("进项 GTGT 10%", 10m), ("进项 GTGT 8%", 8m), ("进项 GTGT 5%", 5m) })
            Tax(c, name, OTaxUse.Purchase, pct, $"{pct}%", [B("+23"), T(m, In, 100, "+24")]);
        Tax(c, "进项 GTGT 8%（现金 ≥ 500 万，不可抵扣）", OTaxUse.Purchase, 8, "8%", [B(), T(m, null, 100, "+ND")]);
        // Foreign contractor, gross contract: the VAT is 5% of the contract price (price-included "division"), credited as input VAT
        // and owed at once; the CIT is 5% of the price less that VAT, kept back from the contractor (a negative tax).
        Tax(c, "外国承包商增值税 5%（含在合同价内）", OTaxUse.Purchase, 5, "FCT", [B("+23"), T(m, In, 100, "+24"), T(m, "222131", -100, "+FCTV")],
            OAmountType.Division, priceInclude: true);
        Tax(c, "外国承包商企业所得税 5%", OTaxUse.Purchase, -5, "FCT", [B("+FCTB"), T(m, "222132", 100, "+FCTC")]);
        Tax(c, "个人所得税 10%（代扣）", OTaxUse.Purchase, -10, "PIT", [B("+PITB"), T(m, "222133", 100, "+PIT")]);

        c.FiscalPositions = [new OFiscalPosition { Name = "出口", TaxMap = [new("GTGT 10%", "GTGT 0%（出口）"), new("GTGT 8%（减税）", "GTGT 0%（出口）"), new("GTGT 5%", "GTGT 0%（出口）")] }];
        m.Contacts.First(x => x.Name == "Tokyo Denki K.K.").FiscalPosition = "出口";
        c.Report =
        [
            new() { Box = "23", Name = "[23] 购进货物和服务的价值", Tags = "23" },
            new() { Box = "24", Name = "[24] 购进的进项税额", Tags = "24" },
            new() { Box = "25", Name = "[25] 本期可抵扣的进项税额", Formula = "B24" },
            new() { Box = "26", Name = "[26] 不征增值税的销售额", Tags = "26" },
            new() { Box = "29", Name = "[29] 0% 销售额", Tags = "29" },
            new() { Box = "30", Name = "[30] 5% 销售额", Tags = "30" },
            new() { Box = "31", Name = "[31] 5% 销项税", Tags = "31" },
            new() { Box = "32", Name = "[32] 10% 销售额（含减按 8% 的）", Tags = "32" },
            new() { Box = "33", Name = "[33] 10% 销项税（含按 8% 算的）", Tags = "33" },
            new() { Box = "27", Name = "[27] 应税销售额", Formula = "B29 + B30 + B32" },
            new() { Box = "28", Name = "[28] 销项税", Formula = "B31 + B33" },
            new() { Box = "34", Name = "[34] 销售额合计", Formula = "B26 + B27" },
            new() { Box = "35", Name = "[35] 销项税合计", Formula = "B28" },
            new() { Box = "36", Name = "[36] 本期产生的增值税 = [35] − [25]", Formula = "B35 - B25" },
            new() { Box = "40", Name = "[40a]/[41] 应纳（正）/ 留抵（负），未减 [22]", Formula = "B36" },
            new() { Box = "PL8", Name = "附表 Nghị định 174：减按 8% 的销售额", Tags = "PL8" },
            new() { Box = "ND", Name = "参考：不可抵扣进项税（计入费用）", Tags = "ND" },
            new() { Box = "FCTV", Name = "外国承包商增值税", Tags = "FCTV" },
            new() { Box = "FCTB", Name = "外国承包商企业所得税的收入", Tags = "FCTB" },
            new() { Box = "FCTC", Name = "外国承包商企业所得税", Tags = "FCTC" },
            new() { Box = "PITB", Name = "个人劳务所得（代扣）", Tags = "PITB" },
            new() { Box = "PIT", Name = "代扣个人所得税", Tags = "PIT" },
        ];
    }

    static void Months(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        // ---- BC ----
        Bc(gl, "purchase", D(10, 2), "Công ty TNHH Điện tử Minh Long", L("笔记本电脑", 150, 11_000_000));
        Bc(gl, "purchase", D(10, 3), "Công ty CP Thép Hòa Bình", L("钢管", 250, 1_800_000));
        Bc(gl, "purchase", D(10, 4), "Công ty TNHH Thiết bị Y tế An Phát", L("医疗器械", 15, 22_000_013));
        Bc(gl, "sale", D(10, 6), "Công ty TNHH Phú Thịnh", L("笔记本电脑", 100, 16_000_000));
        Bc(gl, "sale", D(10, 8), "Công ty TNHH Phú Thịnh", L("钢管", 200, 3_000_000));
        Bc(gl, "sale", D(10, 10), "Phòng khám Tâm An", L("医疗器械", 10, 30_000_000));
        Bc(gl, "sale", D(10, 12), "Tokyo Denki K.K.", L("笔记本电脑", 50, 14_000_000));
        Bc(gl, "sale", D(10, 15), "Công ty TNHH Phú Thịnh", L("职业培训", 1, 40_000_000));
        var cash = Bc(gl, "purchase", D(10, 16), "Cửa hàng Văn phòng phẩm Hồng Hà", L("办公用品", 1, 6_123_457, vatProd: "8%-ND"));
        var fct = Bc(gl, "purchase", D(10, 20), "Lion Consulting Pte. Ltd.", L("境外咨询服务", 1, 95_000_000), L("外国承包商增值税", 1, 5_000_000));
        var pit = Bc(gl, "purchase", D(10, 22), "Nguyễn Văn An（自由译者）", L("翻译服务", 1, 8_000_000));
        Pay(gl, cash, D(10, 16), "现金");
        Pay(gl, fct, D(10, 25));
        Pay(gl, pit, D(10, 25));

        // ---- Odoo ----
        Odoo(gl, "purchase", D(10, 2), "Công ty TNHH Điện tử Minh Long", O("笔记本电脑", 150, 11_000_000, "进项 GTGT 8%"));
        Odoo(gl, "purchase", D(10, 3), "Công ty CP Thép Hòa Bình", O("钢管", 250, 1_800_000, "进项 GTGT 10%"));
        Odoo(gl, "purchase", D(10, 4), "Công ty TNHH Thiết bị Y tế An Phát", O("医疗器械", 15, 22_000_013, "进项 GTGT 5%"));
        Odoo(gl, "sale", D(10, 6), "Công ty TNHH Phú Thịnh", O("笔记本电脑", 100, 16_000_000, "GTGT 8%（减税）"));
        Odoo(gl, "sale", D(10, 8), "Công ty TNHH Phú Thịnh", O("钢管", 200, 3_000_000, "GTGT 10%"));
        Odoo(gl, "sale", D(10, 10), "Phòng khám Tâm An", O("医疗器械", 10, 30_000_000, "GTGT 5%"));
        Odoo(gl, "sale", D(10, 12), "Tokyo Denki K.K.", O("笔记本电脑", 50, 14_000_000, "GTGT 8%（减税）"));
        Odoo(gl, "sale", D(10, 15), "Công ty TNHH Phú Thịnh", O("职业培训", 1, 40_000_000, "不征税（KCT）"));
        Odoo(gl, "purchase", D(10, 16), "Cửa hàng Văn phòng phẩm Hồng Hà", O("办公用品", 1, 6_123_457, "进项 GTGT 8%（现金 ≥ 500 万，不可抵扣）"));
        Odoo(gl, "purchase", D(10, 20), "Lion Consulting Pte. Ltd.", O("境外咨询服务", 1, 100_000_000, "外国承包商增值税 5%（含在合同价内）", "外国承包商企业所得税 5%"));
        Odoo(gl, "purchase", D(10, 22), "Nguyễn Văn An（自由译者）", O("翻译服务", 1, 8_000_000, "个人所得税 10%（代扣）"));
    }
}
