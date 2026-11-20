using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// Vietnam (VND, no decimals): VAT 10%, the temporary 8% (Resolution 204/2025/QH15, Decree 174/2025, to 31 Dec 2026),
/// 5%, 0% export, not subject; a cash purchase ≥ 5 million whose input VAT can't be deducted; a foreign contractor (FCT VAT + CIT);
/// PIT withheld from an individual. October 2026 posted.
public static class VietnamBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1001", "库存现金（Tiền mặt）"), ("1002", "银行存款（Tiền gửi ngân hàng）"), ("1122", "应收账款（Phải thu khách hàng）"),
        ("1401", "商品采购"), ("1405", "库存商品（Hàng hóa）"),
        ("2202", "应付账款（Phải trả người bán）"), ("2241", "其他应付款"),
        ("222101", "销项税（Thuế GTGT đầu ra）"), ("222102", "进项税（Thuế GTGT được khấu trừ）"), ("222103", "应交增值税（结算）"),
        ("222121", "应交外国承包商增值税（Thuế GTGT nhà thầu）"), ("222122", "应交外国承包商企业所得税（Thuế TNDN nhà thầu）"),
        ("222123", "应交个人所得税—代扣（Thuế TNCN）"),
        ("4104", "未分配利润"),
        ("600101", "商品销售收入"), ("600102", "商品销售收入—出口"), ("600104", "服务收入（培训）"),
        ("640101", "销售成本"), ("6602", "管理费用"), ("660203", "管理费用—专业服务费"), ("660204", "管理费用—境外咨询费"), ("660205", "管理费用—办公用品"),
    ], "Vietcombank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        gl.CreateVatPeriods(2026);
        Months(gl);
        OpenReturn(gl, "2026-10");
        gl.M.Clock = null;
        gl.Notes.Add("越南公司（VND，金额没有小数，舍入到整数越盾，半数远离零）。一套税：增值税过账设置决定用哪个税，分配行决定科目和标签，01/GTGT 按标签和公式汇总。");
        gl.Notes.Add("01/GTGT 看 税务 › 增值税报表（01-GTGT）或增值税申报 VATR-2026-10；[22] 取上期申报的 [43]；附表 Nghị định 174 的减税额 = 减按 8% 的销售额 × 2%。外国承包商税和个人所得税看增值税报表「FCT-PIT」或 税务 › 预扣税分录。");
        gl.Notes.Add("10-16 办公用品 6,123,457 越盾用现金付（≥ 500 万），这一行把增值税产品过账组改成「8%-ND」，进项税不可抵扣、计入费用。10-20 外国承包商合同价 100,000,000（含税）：增值税过账设置「境外 × FCT」价格含税、倒算 5% = 5,000,000，+100% 进项、−100% 应交外国承包商增值税；付款时按 95,000,000 扣 5% 企业所得税。");
        gl.Notes.Add("待定：[23] 里外国承包商这笔按 95,000,000（不含增值税）计；所有者还没定是 95,000,000 还是 100,000,000。");
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        FinanceOps.PutBankGroup(m, new("现金", "1001"));
        FinanceOps.PutBank(gl, "现金", new("库存现金", PostingGroup: "现金"));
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
            foreach (var (prod, acc) in new[] { ("服务", "660203"), ("办公用品", "660205"), ("境外服务", "660204") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }

        // Expected cost (receipt before invoice): interim accounts in the chart and the posting setup, posted to G/L (starter data).
        InventoryCostOps.StarterInterim(gl, ("1409", "存货（暂估）"), ("220202", "应付账款—暂估"));

        // VAT. Tags: S10 = [32]/[33] (10% and the reduced 8%), S8 = the 8% sales (Decree 174 appendix), S5 = [30]/[31], S0 = [29],
        // KCT = [26], P = [23]/[24] (purchases with creditable input VAT), ND = not creditable, FCT-VAT = foreign contractor VAT owed.
        Groups(m, "vat-bus", ("国内", "越南境内往来方"), ("出口", "境外客户（出口 0%）"), ("境外", "外国承包商（直接法，付款方代扣）"), ("个人", "个人（不开增值税发票）"));
        Groups(m, "vat-prod", ("10%", "一般 10%（金属制品等不减税的）"), ("8%", "减按 8%（Nghị định 174/2025，至 2026-12-31）"), ("5%", "5%（医疗器械等）"),
            ("KCT", "不征增值税（Không chịu thuế，如职业培训）"), ("8%-ND", "8% 但进项不可抵扣（≥ 500 万未用非现金支付）"), ("DV", "购进服务"),
            ("FCT", "外国承包商服务（增值税 5%，合同价含税）"));
        GlOps.PutVatSetup(m, new("国内", "10%", 10, VatIdentifier: "VAT10", Repartition: [Sale("222101", "S10"), Buy(100, "222102", "P")]));
        GlOps.PutVatSetup(m, new("国内", "8%", 8, VatIdentifier: "VAT8", Repartition: [Sale("222101", "S10", "S8"), Buy(100, "222102", "P")],
            VatClause: "减按 8%（Nghị quyết 204/2025/QH15、Nghị định 174/2025/NĐ-CP，2025-07-01 至 2026-12-31）"));
        GlOps.PutVatSetup(m, new("国内", "5%", 5, VatIdentifier: "VAT5", Repartition: [Sale("222101", "S5"), Buy(100, "222102", "P")]));
        GlOps.PutVatSetup(m, new("国内", "KCT", 0, VatIdentifier: "KCT", Repartition: [Sale("222101", "KCT"), Buy(100, "222102")],
            VatClause: "不征增值税（Luật Thuế GTGT 48/2024/QH15 第 5 条）"));
        GlOps.PutVatSetup(m, new("国内", "8%-ND", 8, VatIdentifier: "VAT8ND", Repartition: [Sale("222101", "S10", "S8"), Buy(100, null, "ND")],
            VatClause: "单张发票含税 ≥ 500 万越盾而没有非现金支付凭证，进项税不得抵扣（Nghị định 181/2025/NĐ-CP）"));
        foreach (var prod in new[] { "10%", "8%", "5%" })
            GlOps.PutVatSetup(m, new("出口", prod, 0, VatIdentifier: "VAT0", Repartition: [Sale("222101", "S0")], VatClause: "出口货物 0%"));
        // Foreign contractor, gross contract: VAT = 5% of the contract price (price-included, division), credited as input VAT and owed at once.
        GlOps.PutVatSetup(m, new("境外", "FCT", 5, VatIdentifier: "FCTVAT", CalcType: "reverse-charge", PriceIncluded: true, Division: true,
            Repartition: [Sale("222101"), Buy(100, "222102", "P"), Buy(-100, "222121", "FCT-VAT")],
            VatClause: "外国承包商增值税（服务 5% × 含税合同价），付款方代缴后作为进项抵扣"));
        GlOps.PutVatSetup(m, new("个人", "DV", 0, VatIdentifier: "NOVAT", Repartition: [Buy(100, "222102")]));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        // Withholding: foreign contractor CIT and PIT, at payment. Domestic companies don't withhold from each other.
        Groups(m, "wht-bus", ("外国承包商", "外国承包商（Nhà thầu nước ngoài）"), ("个人", "没有劳动合同的个人"));
        Groups(m, "wht-prod", ("FCT-CIT", "外国承包商企业所得税"), ("PIT", "个人劳务所得"));
        GlOps.PutWhtSetup(m, new("外国承包商", "FCT-CIT", 5, "222122", null, "企业所得税 5%（服务）", "FCT", PayableTags: ["FCT-CIT"]));
        GlOps.PutWhtSetup(m, new("个人", "PIT", 10, "222123", null, "个人劳务所得 10%（单次 ≥ 500 万越盾）", "PIT", PayableTags: ["PIT"]));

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
        GlOps.AddItem(m, new("境外咨询服务", "次", Type: "service", GenProdPostingGroup: "境外服务", VatProdPostingGroup: "FCT", WhtProdPostingGroup: "FCT-CIT"));
        GlOps.AddItem(m, new("翻译服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "DV", WhtProdPostingGroup: "PIT"));

        Statement(m);
    }

    /// 01/GTGT (Circular 89/2026 layout; the indicator numbers are the ones on the form), and the FCT / PIT withheld.
    static void Statement(BcMaster m)
    {
        GlOps.PutVatStatement(m, "VAT", "01-GTGT", new("Tờ khai thuế GTGT 01/GTGT（抵扣法）",
        [
            Carry("22", "[22] 上期留抵的进项税额（上期申报的 [43]）", "[43]", "[22]"),
            Text("一、进项"),
            Tag("23", "[23] 购进货物和服务的价值（待定：外国承包商按 95,000,000 计）", "P", "base", "purchase", "[23]"),
            Tag("24", "[24] 购进的进项税额", "P", "amount", "purchase", "[24]"),
            F("25", "[25] 本期可抵扣的进项税额", "[24]", "[25]"),
            Text("二、销项"),
            Tag("26", "[26] 不征增值税的销售额", "KCT", "base", "sale", "[26]"),
            F("27", "[27] 应税销售额 = [29] + [30] + [32]", "[29] + [30] + [32]", "[27]"),
            F("28", "[28] 销项税 = [31] + [33]", "[31] + [33]", "[28]"),
            Tag("29", "[29] 0% 销售额", "S0", "base", "sale", "[29]"),
            Tag("30", "[30] 5% 销售额", "S5", "base", "sale", "[30]"),
            Tag("31", "[31] 5% 销项税", "S5", "amount", "sale", "[31]"),
            Tag("32", "[32] 10% 销售额（含减按 8% 的）", "S10", "base", "sale", "[32]"),
            Tag("33", "[33] 10% 销项税（含按 8% 算的）", "S10", "amount", "sale", "[33]"),
            F("34", "[34] 销售额合计 = [26] + [27]", "[26] + [27]", "[34]"),
            F("35", "[35] 销项税合计 = [28]", "[28]", "[35]"),
            Text("三、应纳税额"),
            F("36", "[36] 本期产生的增值税 = [35] − [25]", "[35] - [25]", "[36]"),
            F("40a", "[40a] 应纳增值税 = [36] − [22]（正数）", "max(0, [36] - [22])", "[40a]"),
            F("40", "[40] 本期应缴增值税", "[40a]", "[40]"),
            F("41", "[41] 未抵完的增值税 = [22] − [36]（正数）", "max(0, [22] - [36])", "[41]"),
            F("43", "[43] 结转下期抵扣", "[41]", "[43]"),
            Text("附表 Nghị định 174：减按 8% 的销售额和减少的税额（= 销售额 × 10% × 20%）"),
            Tag("PL8", "减按 8% 的销售额", "S8", "base", "sale", "PL-174"),
            F("PL8R", "减少的增值税额", "[PL8] * 0.02", "PL-174R"),
            Tag("ND", "参考：不可抵扣的进项税（计入费用）", "ND", "non-deductible", "purchase"),
            new("95", "核对：总账 222101..222102 净额", "account", AccountTotaling: "222101..222102", CalcOppositeSign: true),
        ]));
        GlOps.PutVatStatement(m, "VAT", "FCT-PIT", new("外国承包商税（01/NTNN）和代扣个人所得税（05/KK-TNCN）",
        [
            Tag("FV", "外国承包商增值税", "FCT-VAT", "amount", "sale", "FCT-VAT"),
            Tag("FB", "外国承包商企业所得税的收入", "FCT-CIT", "base", null, "FCT-CIT-B"),
            Tag("FC", "外国承包商企业所得税", "FCT-CIT", "amount", null, "FCT-CIT"),
            Tag("PB", "个人劳务所得（代扣）", "PIT", "base", null, "PIT-B"),
            Tag("PT", "代扣个人所得税", "PIT", "amount", null, "PIT"),
        ]));
    }

    static void Months(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Bc(gl, "purchase", D(10, 2), "Công ty TNHH Điện tử Minh Long", L("笔记本电脑", 150, 11_000_000));
        Bc(gl, "purchase", D(10, 3), "Công ty CP Thép Hòa Bình", L("钢管", 250, 1_800_000));
        Bc(gl, "purchase", D(10, 4), "Công ty TNHH Thiết bị Y tế An Phát", L("医疗器械", 15, 22_000_013));
        Bc(gl, "sale", D(10, 6), "Công ty TNHH Phú Thịnh", L("笔记本电脑", 100, 16_000_000));
        Bc(gl, "sale", D(10, 8), "Công ty TNHH Phú Thịnh", L("钢管", 200, 3_000_000));
        Bc(gl, "sale", D(10, 10), "Phòng khám Tâm An", L("医疗器械", 10, 30_000_000));
        Bc(gl, "sale", D(10, 12), "Tokyo Denki K.K.", L("笔记本电脑", 50, 14_000_000));
        Bc(gl, "sale", D(10, 15), "Công ty TNHH Phú Thịnh", L("职业培训", 1, 40_000_000));
        var cash = Bc(gl, "purchase", D(10, 16), "Cửa hàng Văn phòng phẩm Hồng Hà", L("办公用品", 1, 6_123_457, vatProd: "8%-ND"));
        var fct = Bc(gl, "purchase", D(10, 20), "Lion Consulting Pte. Ltd.", L("境外咨询服务", 1, 100_000_000));
        var pit = Bc(gl, "purchase", D(10, 22), "Nguyễn Văn An（自由译者）", L("翻译服务", 1, 8_000_000));
        Pay(gl, cash, D(10, 16), "现金");
        Pay(gl, fct, D(10, 25));
        Pay(gl, pit, D(10, 25));
    }
}
