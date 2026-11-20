using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// Cambodia (books in USD, return filed in KHR): VAT 10%, 0% export, non-taxable supplies, entertainment input VAT not creditable,
/// reverse charge on an imported service (Sub-Decree 49/2024), WHT 10% rent / 15% services to unregistered residents / 14% non-residents.
/// October 2026 posted in both tax models.
public static class CambodiaBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", "银行存款（ABA Bank）"), ("1122", "应收账款"), ("1401", "商品采购（Odoo 用）"), ("1405", "库存商品"),
        ("2202", "应付账款"), ("2241", "其他应付款"),
        ("222101", "销项税（Output VAT）"), ("222102", "进项税（Input VAT）"), ("222103", "应交增值税（结算）"), ("222104", "反向征收增值税（境外服务）"),
        ("222111", "销项税（Odoo）"), ("222112", "进项税（Odoo）"), ("222114", "反向征收增值税（Odoo）"),
        ("222121", "应交预扣税—居民"), ("222122", "应交预扣税—非居民"), ("222131", "应交预扣税—居民（Odoo）"), ("222132", "应交预扣税—非居民（Odoo）"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入"),
        ("640101", "销售成本"), ("6602", "管理费用"), ("660201", "管理费用—招待费"), ("660202", "管理费用—租金"),
        ("660203", "管理费用—专业服务费"), ("660204", "管理费用—境外 IT 服务"),
    ], "ABA Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        OdooSetup(gl.M);
        gl.CreateVatPeriods(2026);
        October(gl);
        OpenReturn(gl, "2026-10");
        gl.M.Clock = null;
        gl.Notes.Add("柬埔寨公司：账用美元（USD，两位小数）记，月度申报要换成瑞尔（KHR，用国家银行当月最后一天的汇率）——本原型不换算，报表金额是美元。2026 年 10 月的业务按 BC 和 Odoo 两种税务模型各过了一遍。");
        gl.Notes.Add("BC：增值税看 税务 › 增值税报表（月度申报）或增值税申报 VATR-2026-10；预扣税看 税务 › 预扣税分录（WHT-R 居民、WHT-NR 非居民）。Odoo：税务 › 税务报表（按标签），选 2026-10。");
        gl.Notes.Add("每月还要预缴 1% 的利润税（营业额 × 1%）：报表上有营业额一栏，1% 本原型算不出（报表行不能乘）。");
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

        Groups(m, "vat-bus", ("国内", "柬埔寨境内登记了增值税的往来方"), ("出口", "境外客户（0%）"), ("境外", "非居民供应商（反向征收）"), ("个人", "没有登记增值税的个人"));
        Groups(m, "vat-prod", ("VAT10", "一般 10%"), ("不征税", "不征增值税（未加工农产品等，《税法》第 63 条）"), ("招待10", "招待费（进项税不得抵扣）"));
        GlOps.PutVatSetup(m, new("国内", "VAT10", 10, "222101", "222102", VatIdentifier: "VAT10"));
        GlOps.PutVatSetup(m, new("国内", "不征税", 0, "222101", "222102", VatIdentifier: "NONTAX", VatClause: "不征增值税（2023 年《税法》第 63 条）"));
        GlOps.PutVatSetup(m, new("国内", "招待10", 10, "222101", "222102", VatIdentifier: "VAT10ND", NonDeductiblePercent: 100,
            VatClause: "招待、娱乐的进项税不得抵扣（《税法》第 70 条）"));
        GlOps.PutVatSetup(m, new("出口", "VAT10", 0, "222101", "222102", VatIdentifier: "ZERO", VatClause: "出口货物 0%"));
        GlOps.PutVatSetup(m, new("出口", "不征税", 0, "222101", "222102", VatIdentifier: "ZERO"));
        GlOps.PutVatSetup(m, new("境外", "VAT10", 10, "222101", "222102", VatIdentifier: "RC10", CalcType: "reverse-charge", ReverseChargeVat: "222104",
            VatClause: "非居民提供的服务由买方反向征收 10%（Sub-Decree 49/2024 第 23(3) 条）"));
        GlOps.PutVatSetup(m, new("个人", "VAT10", 0, "222101", "222102", VatIdentifier: "NOVAT", VatClause: "卖方没有登记增值税，发票不带税"));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        Groups(m, "wht-bus", ("居民个人", "没有登记、开不出税务发票的居民"), ("非居民", "非居民（所有柬埔寨来源收入 14%）"));
        Groups(m, "wht-prod", ("服务", "服务费"), ("租金", "动产、不动产租金"));
        GlOps.PutWhtSetup(m, new("居民个人", "服务", 15, "222121", null, "服务费 15%", "WHT-R"));
        GlOps.PutWhtSetup(m, new("居民个人", "租金", 10, "222121", null, "租金 10%", "WHT-R"));
        GlOps.PutWhtSetup(m, new("非居民", "服务", 14, "222122", null, "非居民 14%", "WHT-NR"));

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

        GlOps.AddItem(m, new("水泥", "吨", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "VAT10"));
        GlOps.AddItem(m, new("新鲜蔬菜", "公斤", GenProdPostingGroup: "农产品", InventoryPostingGroup: "商品", VatProdPostingGroup: "不征税"));
        GlOps.AddItem(m, new("安装服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT10"));
        GlOps.AddItem(m, new("商务招待", "次", Type: "service", GenProdPostingGroup: "招待", VatProdPostingGroup: "招待10"));
        GlOps.AddItem(m, new("仓库租金", "月", Type: "service", GenProdPostingGroup: "租金", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "租金"));
        GlOps.AddItem(m, new("咨询服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "服务"));
        GlOps.AddItem(m, new("IT 支持服务", "月", Type: "service", GenProdPostingGroup: "境外服务", VatProdPostingGroup: "VAT10", WhtProdPostingGroup: "服务"));

        GlOps.PutVatStatement(m, "VAT", "月度申报", new("月度申报（增值税部分，金额为美元）",
        [
            Text("预缴利润税：营业额 × 1%（报表行不能乘，只给营业额）"),
            Row("10", "营业额（不含增值税）", "20|30|40", "P1"),
            Text("增值税"),
            V("20", "应税销售额（10%）", "sale", "国内", "VAT10", "base", "V1"),
            V("25", "销项税额", "sale", "国内", "VAT10", "amount", "V2"),
            V("30", "零税率销售额（出口）", "sale", "出口", null, "base", "V3"),
            V("40", "不征税销售额", "sale", "国内", "不征税", "base", "V4"),
            V("45", "反向征收：非居民服务额", "sale", "境外", null, "base", "V5"),
            V("46", "反向征收：应缴增值税", "sale", "境外", null, "amount", "V6"),
            V("50", "本地采购额（可抵扣）", "purchase", "国内", "VAT10", "base", "V7"),
            V("55", "本地采购进项税", "purchase", "国内", "VAT10", "amount", "V8"),
            V("56", "反向征收进项税", "purchase", "境外", null, "amount", "V9"),
            Row("60", "可抵扣进项合计", "55|56", "V10"),
            Row("61", "进项（取负数）", "60", opp: true, print: false),
            Row("70", "本月应纳（正）/ 留抵（负），未减上月留抵", "25|46|61", "V11"),
            V("90", "参考：不可抵扣的进项税（招待，计入费用）", "purchase", "国内", "招待10", "non-deductible"),
            new("95", "核对：总账 222101..222104 净额", "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
        ]));
    }

    static void OdooSetup(BcMaster m)
    {
        var c = m.Odoo = new OdooConfig();
        string Out = "222111", In = "222112", Rc = "222114";
        c.TagNames = new()
        {
            ["V1"] = "应税销售额", ["V2"] = "销项税额", ["V3"] = "零税率销售额", ["V4"] = "不征税销售额", ["V5"] = "反向征收服务额", ["V6"] = "反向征收增值税",
            ["V7"] = "本地采购额", ["V8"] = "本地进项税", ["V9"] = "反向征收进项税", ["ND"] = "不可抵扣进项税",
            ["WRB"] = "居民预扣所得额", ["WRT"] = "居民预扣税", ["WNB"] = "非居民预扣所得额", ["WNT"] = "非居民预扣税",
        };
        Tax(c, "VAT 10%", OTaxUse.Sale, 10, "10%", [B("+V1"), T(m, Out, 100, "+V2")]);
        Tax(c, "VAT 0%（出口）", OTaxUse.Sale, 0, "0%", [B("+V3"), T(m, Out, 100)]);
        Tax(c, "不征税", OTaxUse.Sale, 0, "不征税", [B("+V4"), T(m, Out, 100)]);
        Tax(c, "进项 VAT 10%", OTaxUse.Purchase, 10, "10%", [B("+V7"), T(m, In, 100, "+V8")]);
        Tax(c, "进项 VAT 10%（招待，不可抵扣）", OTaxUse.Purchase, 10, "10%", [B(), T(m, null, 100, "+ND")]);
        Tax(c, "不征税采购", OTaxUse.Purchase, 0, "不征税", [B(), T(m, In, 100)]);
        Tax(c, "反向征收 VAT 10%", OTaxUse.Purchase, 10, "反向征收", [B("+V5"), T(m, In, 100, "+V9"), T(m, Rc, -100, "+V6")]);
        Tax(c, "预扣税 15% 服务（居民）", OTaxUse.Purchase, -15, "预扣税", [B("+WRB"), T(m, "222131", 100, "+WRT")]);
        Tax(c, "预扣税 10% 租金（居民）", OTaxUse.Purchase, -10, "预扣税", [B("+WRB"), T(m, "222131", 100, "+WRT")]);
        Tax(c, "预扣税 14%（非居民）", OTaxUse.Purchase, -14, "预扣税", [B("+WNB"), T(m, "222132", 100, "+WNT")]);
        c.FiscalPositions =
        [
            new OFiscalPosition { Name = "出口", TaxMap = [new("VAT 10%", "VAT 0%（出口）")] },
            new OFiscalPosition { Name = "非居民服务", TaxMap = [new("进项 VAT 10%", "反向征收 VAT 10%")] },
            new OFiscalPosition { Name = "没有登记增值税", TaxMap = [new("进项 VAT 10%", "")] },
        ];
        foreach (var (name, fp) in new[] { ("Bangkok Import Co., Ltd.", "出口"), ("Bangkok IT Services Co., Ltd.", "非居民服务"),
                     ("Dara Chan（仓库业主）", "没有登记增值税"), ("Sophea Lim（顾问）", "没有登记增值税") })
            m.Contacts.First(x => x.Name == name).FiscalPosition = fp;
        c.Report =
        [
            new() { Box = "V1", Name = "应税销售额（10%）", Tags = "V1" },
            new() { Box = "V2", Name = "销项税额", Tags = "V2" },
            new() { Box = "V3", Name = "零税率销售额（出口）", Tags = "V3" },
            new() { Box = "V4", Name = "不征税销售额", Tags = "V4" },
            new() { Box = "P1", Name = "营业额（预缴 1% 的基数）", Formula = "V1 + V3 + V4" },
            new() { Box = "V5", Name = "反向征收：非居民服务额", Tags = "V5" },
            new() { Box = "V6", Name = "反向征收：应缴增值税", Tags = "V6" },
            new() { Box = "V7", Name = "本地采购额（可抵扣）", Tags = "V7" },
            new() { Box = "V8", Name = "本地采购进项税", Tags = "V8" },
            new() { Box = "V9", Name = "反向征收进项税", Tags = "V9" },
            new() { Box = "V10", Name = "可抵扣进项合计", Formula = "V8 + V9" },
            new() { Box = "V11", Name = "本月应纳（正）/ 留抵（负），未减上月留抵", Formula = "V2 + V6 - V10" },
            new() { Box = "ND", Name = "参考：不可抵扣进项税（计入费用）", Tags = "ND" },
            new() { Box = "WRB", Name = "预扣税（居民）所得额", Tags = "WRB" },
            new() { Box = "WRT", Name = "预扣税（居民）税额", Tags = "WRT" },
            new() { Box = "WNB", Name = "预扣税（非居民）所得额", Tags = "WNB" },
            new() { Box = "WNT", Name = "预扣税（非居民）税额", Tags = "WNT" },
        ];
    }

    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        // ---- BC ----
        Bc(gl, "purchase", D(10, 2), "Golden Cement Co., Ltd.", L("水泥", 150, 160));
        Bc(gl, "purchase", D(10, 3), "Kampot Farm", L("新鲜蔬菜", 1000, 1.5m));
        var rent = Bc(gl, "purchase", D(10, 1), "Dara Chan（仓库业主）", L("仓库租金", 1, 1500));
        Bc(gl, "sale", D(10, 6), "Angkor Build Co., Ltd.", L("水泥", 100, 250));
        Bc(gl, "sale", D(10, 9), "Bangkok Import Co., Ltd.", L("水泥", 40, 240));
        Bc(gl, "sale", D(10, 11), "Phnom Penh Fresh Mart", L("新鲜蔬菜", 800, 2.5m));
        Bc(gl, "sale", D(10, 15), "Angkor Build Co., Ltd.", L("安装服务", 1, 3000));
        Bc(gl, "purchase", D(10, 16), "Riverside Restaurant", L("商务招待", 1, 812.35m));
        var advice = Bc(gl, "purchase", D(10, 18), "Sophea Lim（顾问）", L("咨询服务", 1, 1000));
        var it = Bc(gl, "purchase", D(10, 20), "Bangkok IT Services Co., Ltd.", L("IT 支持服务", 1, 5000));
        foreach (var inv in new[] { rent, advice, it }) Pay(gl, inv, D(10, 25));

        // ---- Odoo ----
        Odoo(gl, "purchase", D(10, 2), "Golden Cement Co., Ltd.", O("水泥", 150, 160, "进项 VAT 10%"));
        Odoo(gl, "purchase", D(10, 3), "Kampot Farm", O("新鲜蔬菜", 1000, 1.5m, "不征税采购"));
        Odoo(gl, "purchase", D(10, 1), "Dara Chan（仓库业主）", O("仓库租金", 1, 1500, "进项 VAT 10%", "预扣税 10% 租金（居民）"));
        Odoo(gl, "sale", D(10, 6), "Angkor Build Co., Ltd.", O("水泥", 100, 250, "VAT 10%"));
        Odoo(gl, "sale", D(10, 9), "Bangkok Import Co., Ltd.", O("水泥", 40, 240, "VAT 10%"));
        Odoo(gl, "sale", D(10, 11), "Phnom Penh Fresh Mart", O("新鲜蔬菜", 800, 2.5m, "不征税"));
        Odoo(gl, "sale", D(10, 15), "Angkor Build Co., Ltd.", O("安装服务", 1, 3000, "VAT 10%"));
        Odoo(gl, "purchase", D(10, 16), "Riverside Restaurant", O("商务招待", 1, 812.35m, "进项 VAT 10%（招待，不可抵扣）"));
        Odoo(gl, "purchase", D(10, 18), "Sophea Lim（顾问）", O("咨询服务", 1, 1000, "进项 VAT 10%", "预扣税 15% 服务（居民）"));
        Odoo(gl, "purchase", D(10, 20), "Bangkok IT Services Co., Ltd.", O("IT 支持服务", 1, 5000, "进项 VAT 10%", "预扣税 14%（非居民）"));
    }
}
