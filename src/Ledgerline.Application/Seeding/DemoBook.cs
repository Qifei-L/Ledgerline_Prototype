using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Seeding;

/// The demo book that POST /api/reset loads: three fiscal years (2024 and 2025 closed, 2026 open).
/// Change it freely; it only calls the same operations as the API.
public static class DemoBook
{
    static DateTime D(int y, int m, int d) => new(y, m, d);
    static LineReq L(string item, decimal qty, decimal price = 0) => new(item, qty, price, null, null, 0, 0, null);
    /// A line with item tracking: a lot (with expiry) or a serial.
    static LineReq T(string item, decimal qty, decimal price, string? lot = null, DateTime? expiry = null, string? serial = null) =>
        new(item, qty, price, null, null, 0, 0, null, Lot: lot, Serial: serial, Expiry: expiry);
    static LineReq J(string acc, decimal debit, decimal credit, string memo, List<AllocReq>? alloc = null) =>
        new(null, 0, 0, null, acc, debit, credit, memo, Allocations: alloc);

    /// A voucher line on the 工行 bank account: the bank ledger records it and posts its G/L account (1002 is a control account).
    static LineReq B(decimal debit, decimal credit, string memo) => new(null, 0, 0, null, null, debit, credit, memo, Bank: "工行");

    /// Move the allowed posting period the way an accountant would (logged in the change log).
    static void Period(GlBook gl, DateTime? from, DateTime? to, DateTime when)
    {
        gl.M.Clock = when.AddHours(9);
        GlOps.SetPeriod(gl, new(from, to));
    }

    /// Monthly office rent posted as a regular voucher with 60%/40% department allocation (using voucher template pattern instead of recurring journal).
    static void PostMonthlyRent(GlBook gl, DateTime date) => GlOps.Post(gl, new("manual", date, null, null, null,
    [
        J("6602", 1500, 0, "办公室租金", [new("6602", 60, "销售部", null), new("6602", 40, "管理部", null)]),
        J("2241", 0, 1500, "办公室租金")
    ]));

    /// One month of VAT: return created, lines suggested, released, submitted (simulated), then the settlement posted on the last day.
    static void VatMonth(GlBook gl, int y, int m)
    {
        var keep = gl.M.Clock;
        var p = gl.VatPeriod($"{y}-{m:00}");
        gl.M.Clock = p.End.AddDays(8).AddHours(10);
        var r = gl.CreateVatReturn(p.No);
        gl.SuggestReturnLines(r.No);
        gl.ReleaseReturn(r.No);
        gl.M.Clock = p.End.AddDays(10).AddHours(16);
        gl.SubmitReturn(r.No);
        if (gl.VatEntries.Any(v => !v.Closed && v.Type != VatEntryType.Settlement && v.VatDate >= p.Start && v.VatDate <= p.End))
            gl.SettleVat(p.Start, p.End, p.End, null, true);
        else p.Status = VatPeriodStatus.Closed;
        gl.M.Clock = keep;
    }

    public static void Load(GlBook gl)
    {
        gl.M.Clock = D(2024, 1, 2).AddHours(9);
        Master(gl);
        Period(gl, D(2024, 1, 1), D(2026, 12, 31), D(2024, 1, 2));
        foreach (var y in new[] { 2024, 2025, 2026 }) gl.CreateVatPeriods(y);

        // ---------- 2024 ----------
        Year(gl, 2024, 0m);
        gl.M.Clock = D(2024, 6, 15).AddHours(10);
        GlOps.RenameAccount(gl.M, "6602", "管理费用—综合");
        gl.AdjustCost();
        for (var m = 1; m <= 12; m++) VatMonth(gl, 2024, m);
        gl.CloseYear(2024, gl.RetainedEarningsId);
        Period(gl, D(2025, 1, 1), null, D(2025, 1, 10));

        // Setup changes during 2025 (they show in the change log; postings keep what they used)
        gl.M.Clock = D(2025, 3, 1).AddHours(14);
        GlOps.AddAccount(gl.M, new("1402", "在途物资"));
        GlOps.PutGeneralSetup(gl.M, new("国内", "钢材", Purchase: "1402"));
        gl.M.Clock = D(2025, 7, 1).AddHours(11);
        GlOps.SetItem(gl.M, GlOps.FindItem(gl.M, "白银锭"), new("白银锭", InventoryPostingGroup: "库存商品"));

        // ---------- 2025 ----------
        Year(gl, 2025, 100m);
        // Late in December: sell silver, then enter a purchase dated before the sale.
        // Adjust Cost is NOT run before the year is closed, so the sale's cost difference is still pending.
        GlOps.Post(gl, new("sale", D(2025, 12, 5), "华东机械", "主仓库", null, [L("白银锭", 800, 7.5m)]));
        GlOps.Post(gl, new("purchase", D(2025, 12, 1), "上海钢材供应", "主仓库", null, [T("白银锭", 1000, 6.5m, "AG202512", D(2028, 12, 1))], ExternalDocNo: "SG-251201"));
        for (var m = 1; m <= 12; m++) VatMonth(gl, 2025, m);
        gl.CloseYear(2025, gl.RetainedEarningsId);
        Period(gl, D(2026, 1, 1), null, D(2026, 1, 5));

        // A 2025 invoice found in 2026: refused, because 2025 is outside the allowed posting period.
        try { GlOps.Post(gl, new("purchase", D(2025, 12, 28), "上海钢材供应", "主仓库", null, [L("精密轴承", 10, 80)], ExternalDocNo: "SG-251228")); }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException) { gl.Notes.Add($"2026 年补录一张 2025-12-28 的采购发票：被拒绝（{e.Message}）。"); }

        // Adjust Cost now: the 2025-12-05 sale's difference lands on the first allowed date, 2026-01-01.
        var before = gl.Values.Count;
        gl.AdjustCost();
        var adj = gl.Values.Skip(before).FirstOrDefault(v => v.ValuationDate.Year == 2025);
        if (adj != null) gl.Notes.Add($"2025-12-05 那笔白银销售的成本差额 {adj.Amount:N2}，2026 年调整成本时记在 {adj.Date:yyyy-MM-dd}（2025 年已关账）。");

        // ---------- 2026 ----------
        for (var m = 1; m <= 10; m++) PostMonthlyRent(gl, D(2026, m, 1));
        Year2026(gl);
        InventoryCostDemo.October(gl);
        for (var m = 1; m <= 10; m++) VatMonth(gl, 2026, m);
        Period(gl, D(2026, 11, 1), D(2026, 12, 31), D(2026, 11, 2));
        InventoryCostDemo.NovemberDecember(gl);
        BankStatements(gl);
        // November is the open VAT period: a return with suggested lines, not released yet.
        gl.M.Clock = D(2026, 11, 20).AddHours(17);
        gl.SuggestReturnLines(gl.CreateVatReturn("2026-11").No);

        // Silver is blocked for sales: a new sale is refused.
        gl.M.Clock = D(2026, 11, 19).AddHours(16);
        GlOps.SetItem(gl.M, GlOps.FindItem(gl.M, "白银锭"), new("白银锭", SalesBlocked: true));
        try { GlOps.Post(gl, new("sale", D(2026, 11, 20), "Pacific Trading", "主仓库", null, [L("白银锭", 100, 7.2m)])); }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException) { gl.Notes.Add($"白银锭设了销售冻结，再开销售发票被拒绝：{e.Message}"); }
        gl.Notes.Add("精密仪器按序列号追踪、个别计价：三台进价 12,000 / 12,500 / 13,000，2026-11-21 卖出 SN-002，销售成本正好 12,500。白银锭按批号+到期日追踪，销售时没写批号就按到期日最早的批号出（FEFO）。");
        gl.Notes.Add("2026-11-18 的销售发票 SI 里有一行安装服务（服务）和一行精密轴承（库存）：服务只有收入和税，没有存货和销售成本；单价都是从商品卡片带过来的。");
        gl.Notes.Add("增值税：2024-01 到 2026-10 每月都已申报（已提交）并过账增值税结算，期间已关；2026-11 是开着的期间，申报已建议行、还没发布。");
        gl.Notes.Add("2026-11 的增值税特例：11-07 境外软件服务（反向征收，同时记销项和进项）、11-09 员工福利品（进项税 100% 不可抵扣，计入管理费用）、11-15 直接凭证里的设备维护费（含 6% 税，过账时拆出进项税）、11-16 海关进口增值税（全额税）。");

        // Warehouse setup for 组装 and 补货计划: galvanized pipe is made from hot-rolled plate; two items have reorder rules,
        // and 精密轴承 (274 in stock, reorder point 300) already shows a suggestion.
        gl.M.Clock = D(2026, 11, 25).AddHours(10);
        try
        {
            WarehouseOps.PutBom(gl.M, new("镀锌钢管", [new("热轧钢板", 1.05m)]));
            WarehouseOps.PutPlanning(gl.M, new("精密轴承", "fixed", 300, ReorderQty: 200, Vendor: "上海钢材供应", LeadTimeDays: 7, SafetyStock: 50));
            WarehouseOps.PutPlanning(gl.M, new("热轧钢板", "max", 30, MaxInventory: 80, Vendor: "上海钢材供应", LeadTimeDays: 10));
        }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException) { gl.Notes.Add($"组装 / 补货示例没有建：{e.Message}"); }

        gl.M.Clock = null;
        gl.Notes.Add("2024、2025 年已结转损益（C 日期 12-31），2026 年还没结。允许过账期间 2026-11-01 ~ 2026-12-31。");
        gl.Notes.Add("2026-11-12 的重复快递费按反方向冲销；2026-11-13 的错误批次按红字（更正）冲销。在科目表里比较 6602 的借方、贷方发生额。");
    }

    /// Business Central setup: posting groups, posting setup tables, categories, templates, parties, items.
    /// Public so the bulk loader builds the same structure.
    public static void Master(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new("主仓库"));
        GlOps.AddLocation(m, new("寄售仓"));

        // Customer / vendor posting groups → receivables / payables account
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国内客户", "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new("国外客户", "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国内供应商", "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new("国外供应商", "2202"));

        // General business posting groups: 国内 both ways, 出口 = foreign customers, 进口 = foreign vendors.
        Kit.Groups(m, "gen-bus", ("国内", "境内客户、供应商"), ("出口", "境外客户（出口销售）"), ("进口", "境外供应商（进口采购）"));
        Kit.Groups(m, "gen-prod", ("钢材", "板材、型材等钢材"), ("贵金属", "金、银等贵金属"), ("成品", "可直接销售的成品"),
            ("服务", "提供或购买的服务"), ("辅料", "包装等辅助材料（不入库）"), ("福利", "员工福利用品（进项不可抵扣）"));
        Kit.Groups(m, "inventory", ("原材料", "生产用原材料"), ("库存商品", "可直接销售的商品"));
        // General posting setup: gen. bus × gen. prod (blank bus = item journals such as adjustments)
        foreach (var (bus, sales) in new[] { ("国内", (string?)null), ("出口", "600102"), ("", null) })
        {
            GlOps.PutGeneralSetup(m, new(bus, "钢材", sales ?? (bus == "" ? null : "600103"), "640103", "1401", "1901"));
            GlOps.PutGeneralSetup(m, new(bus, "贵金属", sales ?? (bus == "" ? null : "600101"), "640101", "1401", "1901"));
            GlOps.PutGeneralSetup(m, new(bus, "成品", sales ?? (bus == "" ? null : "600101"), "640101", "1401", "1901"));
        }
        // 已分摊间接费用 (Overhead Applied): the credit side of 热轧钢板's 2% 间接成本 put into inventory on each purchase;
        // kept with the cost of sales accounts (as BC's CRONUS does) and set against the real overheads at period end.
        GlOps.AddAccount(m, new("640190", "已分摊间接费用"));
        foreach (var bus in new[] { "国内", "出口", "" })
            GlOps.PutGeneralSetup(m, new(bus, "钢材", OverheadApplied: "640190"));

        // Inventory posting setup: location × inventory posting group (blank location is its own row)
        foreach (var loc in new[] { "", "主仓库" })
        {
            GlOps.PutInventorySetup(m, new(loc, "原材料", "1403"));
            GlOps.PutInventorySetup(m, new(loc, "库存商品", "1405"));
        }
        GlOps.PutInventorySetup(m, new("寄售仓", "原材料", "1406"));
        GlOps.PutInventorySetup(m, new("寄售仓", "库存商品", "1406"));

        // Purely configurable Taxes + Fiscal Positions (replaces BC VAT Bus/Prod posting groups & 2D setup matrix)
        GlOps.PutTax(m, new("VAT13", "国内增值税 13%", 13, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S13"], PurchaseTags: ["P13"]));
        GlOps.PutTax(m, new("VAT6", "现代服务增值税 6%", 6, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S6"], PurchaseTags: ["P6"]));
        GlOps.PutTax(m, new("EXP0", "出口零税率 0%", 0, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S0"], Clause: "出口货物适用增值税零税率"));
        GlOps.PutTax(m, new("RC6", "境外服务反向征收 6%", 6, SalesAccount: "222101", PurchaseAccount: "222102", ReverseChargeAccount: "222104",
            PurchaseTags: ["RCIN"], ReverseChargeTags: ["RC"], Clause: "境外单位提供的服务，由购买方代扣代缴增值税"));
        GlOps.PutTax(m, new("VAT13ND", "集体福利 13%（不可抵扣）", 13, SalesAccount: "222101", PurchaseAccount: "222102", NonDeductiblePercent: 100,
            SalesTags: ["S13"], NonDeductibleTags: ["ND"], Clause: "用于集体福利的购进货物，进项税额不得抵扣"));
        GlOps.PutTax(m, new("IMPVAT", "海关进口增值税（全额税）", 13, AmountType: TaxAmountType.FullTax, SalesAccount: "222101", PurchaseAccount: "222102", PurchaseTags: ["IMP"]));
        GlOps.PutTax(m, new("VAT13P", "13% 部分抵扣（60% 抵扣 / 40% 进成本）", 13,
            Repartition: [new(TaxUse.Sale, 100, "222101", ["S13"]), new(TaxUse.Purchase, 60, "222102", ["P13"]), new(TaxUse.Purchase, 40, null, ["ND"], NonDeductible: true)],
            Clause: "兼用于免税项目的购进，进项税按 60% 抵扣"));
        GlOps.PutTax(m, new("VAT13C", "13% 收款时实现（收付实现制）", 13, Trigger: TaxTrigger.Payment, UnrealizedSalesAccount: "222105",
            Repartition: [new(TaxUse.Sale, 100, "222101", ["S13C"], Unrealized: true), new(TaxUse.Purchase, 100, "222102", ["P13"])],
            Clause: "销项税在收款时实现"));
        GlOps.PutTax(m, new("OUT0", "跨境应税服务免税 0%", 0, Repartition: [new(TaxUse.Sale, 100, "222101")], Clause: "跨境应税服务免征增值税"));

        GlOps.PutFiscalPosition(m, new("EXPORT", "出口客户（零税率）", "出口货物/服务自动适用 0% 零税率",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "EXP0")]));
        GlOps.PutFiscalPosition(m, new("FOREIGN-SVC", "境外服务供应商（反向征收）", "境外单位提供服务自动适用 6% 反向征收",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "RC6")]));
        GlOps.PutFiscalPosition(m, new("CROSS-BORDER", "境外客户（跨境免税）", "跨境应税服务免征增值税，不计入境内增值税表",
            [new(SourceCategory: TaxCategory.Vat, DestTax: "OUT0")]));

        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));
        VatStatement(m);

        // Item categories (classification only) and item templates
        GlOps.AddCategory(m, new("原材料", null, "生产用原材料"));
        GlOps.AddCategory(m, new("钢材", "原材料", "板材、型材等钢材"));
        GlOps.AddCategory(m, new("贵金属", "原材料", "金、银等贵金属"));
        GlOps.AddCategory(m, new("成品", null, "可直接销售的成品"));
        GlOps.PutTemplate(m, new("钢材", "钢材", CostingMethod.Average, "钢材", "原材料", Taxes: ["VAT13"]));
        GlOps.PutTemplate(m, new("贵金属", "贵金属", CostingMethod.Fifo, "贵金属", "原材料", Taxes: ["VAT13"]));
        GlOps.PutTemplate(m, new("成品", "成品", CostingMethod.Average, "成品", "库存商品", Taxes: ["VAT13"]));

        // Customers and vendors (domestic contacts need NO FiscalPosition at all!)
        GlOps.AddContact(m, new("华东机械", GenBusPostingGroup: "国内", CustomerPostingGroup: "国内客户", VatRegistrationNo: "91310115DEMO00001X"));
        GlOps.AddContact(m, new("Pacific Trading", GenBusPostingGroup: "出口", FiscalPosition: "EXPORT", CustomerPostingGroup: "国外客户", VatRegistrationNo: "SG-DEMO-0002"));
        GlOps.AddContact(m, new("上海钢材供应", GenBusPostingGroup: "国内", VendorPostingGroup: "国内供应商", VatRegistrationNo: "91310112DEMO00003Y"));
        GlOps.AddContact(m, new("Global Soft Ltd", GenBusPostingGroup: "进口", FiscalPosition: "FOREIGN-SVC", VendorPostingGroup: "国外供应商", VatRegistrationNo: "GB-DEMO-0004"));
        GlOps.SetDefaultDims(gl, new("contact", "华东机械", "销售部", "项目A"));
        GlOps.SetDefaultDims(gl, new("contact", "Pacific Trading", "销售部", "项目B"));
        GlOps.SetDefaultDims(gl, new("contact", "上海钢材供应", "采购部", null));

        // Items, created from templates
        GlOps.AddItem(m, new("热轧钢板", "吨", Template: "钢材"));
        GlOps.AddItem(m, new("白银锭", "克", Template: "贵金属"));
        GlOps.AddItem(m, new("精密轴承", "件", Template: "成品"));
        GlOps.SetItem(m, GlOps.FindItem(m, "热轧钢板"), new("热轧钢板", PriceProfitCalc: PriceProfitCalc.PriceFromProfit, ProfitPercent: 15, IndirectCostPercent: 2));
        GlOps.SetItem(m, GlOps.FindItem(m, "白银锭"), new("白银锭", UnitPrice: 7.2m, ProfitPercent: 20, PriceProfitCalc: PriceProfitCalc.None, TrackingCode: TrackingCode.LotExpiry));
        GlOps.AddItem(m, new("精密仪器", "台", Template: "成品", CostingMethod: CostingMethod.Specific, TrackingCode: TrackingCode.Serial, UnitPrice: 18000, PriceProfitCalc: PriceProfitCalc.None));
        GlOps.SetItem(m, GlOps.FindItem(m, "精密轴承"), new("精密轴承", UnitPrice: 150, PriceProfitCalc: PriceProfitCalc.ProfitFromPrice, StandardCost: 80));

        // Services and non-inventory items: assign their default Taxes directly!
        GlOps.PutGeneralSetup(m, new("国内", "服务", "600104", null, "6601", null));
        GlOps.PutGeneralSetup(m, new("出口", "服务", "600104", null, "6601", null));
        GlOps.PutGeneralSetup(m, new("国内", "辅料", "600101", null, "6601", null));
        GlOps.AddItem(m, new("安装服务", "次", Type: ItemType.Service, GenProdPostingGroup: "服务", Taxes: ["VAT6"], UnitPrice: 2000, PriceProfitCalc: PriceProfitCalc.None));
        GlOps.AddItem(m, new("包装材料", "箱", Type: ItemType.NonInventory, GenProdPostingGroup: "辅料", Taxes: ["VAT13"]));
        GlOps.PutGeneralSetup(m, new("进口", "服务", "600104", null, "6602", null));
        GlOps.PutGeneralSetup(m, new("国内", "福利", "600101", null, "6602", null));
        GlOps.AddItem(m, new("境外软件服务", "年", Type: ItemType.Service, GenProdPostingGroup: "服务", Taxes: ["VAT6"]));
        GlOps.AddItem(m, new("员工福利品", "箱", Type: ItemType.NonInventory, GenProdPostingGroup: "福利", Taxes: ["VAT13ND"]));
        GlOps.SetDefaultDims(gl, new("item", "热轧钢板", null, "项目A"));
        GlOps.SetDefaultDims(gl, new("account", "6602", "管理部", null));

        FinanceSetup(gl);
        InventoryCostDemo.Setup(gl);
    }

    // ---------- receivables, payables, bank, currencies ----------
    /// Starter data for receivables / payables / bank / currencies: accounts, posting group accounts, payment / reminder / finance
    /// charge terms, payment tolerance, the USD currency and a USD bank account, the customers' and vendors' finance fields.
    static void FinanceSetup(GlBook gl)
    {
        var m = gl.M;
        foreach (var (code, name) in new[]
        {
            ("100202", "银行存款—中行美元户"), ("6051", "其他业务收入—催款手续费"), ("660301", "财务费用—利息收支"),
            ("660302", "财务费用—汇兑损益（已实现）"), ("660303", "财务费用—汇兑损益（未实现）"), ("660304", "财务费用—现金折扣"),
            ("660305", "财务费用—银行手续费"), ("660306", "财务费用—付款容差"),
            ("112201", "应收账款—汇率重估"), ("220201", "应付账款—汇率重估"),
        })
            GlOps.AddGlAccount(gl, new(code, name));
        // Month-end FX valuation of open items goes next to receivables / payables (they take subledger lines only).
        GlOps.SetAccountSettings(gl, "1122", new(FxValuationAccount: "112201"));
        GlOps.SetAccountSettings(gl, "2202", new(FxValuationAccount: "220201"));
        foreach (var g in new[] { "国内客户", "国外客户" })
            FinanceOps.PutGroup(m, true, new(g, "1122", "660304", "660304", "660306", "660306", "660301", "6051"));
        foreach (var g in new[] { "国内供应商", "国外供应商" })
            FinanceOps.PutGroup(m, false, new(g, "2202", "660304", "660304", "660306", "660306"));
        FinanceOps.PutPaymentTerms(m, "COD", new("货到付款", "0D"));
        FinanceOps.PutPaymentTerms(m, "30天", new("30 天内付款", "30D"));
        FinanceOps.PutPaymentTerms(m, "60天", new("60 天内付款", "60D"));
        FinanceOps.PutPaymentTerms(m, "2%10天净30", new("10 天内付款折扣 2%，30 天内付清", "30D", "10D", 2));
        FinanceOps.PutReminderTerms(m, "标准", new("标准催款：三级", 3,
            [new("5D", "7D", 50), new("7D", "7D", 100), new("7D", "7D", 200)]));
        FinanceOps.PutFinChargeTerms(m, "1.5%月", new("逾期利息每 30 天 1.5%", 1.5m, 30, "5D", 0, 10, "15D"));
        FinanceOps.SetTolerance(m, new(0.5m, 10));
        FinanceOps.PutCurrency(m, "USD", new("美元", 2, "660303", "660302", "660303", "660302"));
        FinanceOps.PutBankGroup(m, new("美元户", "100202"));
        FinanceOps.PutBank(gl, "中行美元户", new("中国银行 美元账户", "4567-8901-USD", "USD", "美元户"));
        FinanceOps.PutBank(gl, "工行", new("工商银行 基本户", "1001-2026-0001"));
        FinanceOps.SetFinance(m, m.Contacts.First(c => c.Name == "华东机械"), new(PaymentTermsCode: "2%10天净30", ReminderTermsCode: "标准", FinChargeTermsCode: "1.5%月", CreditLimit: 200000));
        FinanceOps.SetFinance(m, m.Contacts.First(c => c.Name == "Pacific Trading"), new(PaymentTermsCode: "60天", ApplicationMethod: "apply-to-oldest"));
        FinanceOps.SetFinance(m, m.Contacts.First(c => c.Name == "上海钢材供应"), new(PaymentTermsCode: "60天"));
        FinanceOps.SetFinance(m, m.Contacts.First(c => c.Name == "Global Soft Ltd"), new(PaymentTermsCode: "COD"));
        // A USD customer (cross-border services: exempt 0%, not on the CN statement) and a USD vendor (freight).
        GlOps.AddContact(m, new("Lakeside Engineering Inc.", GenBusPostingGroup: "出口", FiscalPosition: "CROSS-BORDER", CustomerPostingGroup: "国外客户",
            VatRegistrationNo: "US-DEMO-0005", Country: "US", CurrencyCode: "USD", PaymentTermsCode: "30天"));
        GlOps.AddContact(m, new("Global Freight Inc.", GenBusPostingGroup: "进口", FiscalPosition: "FOREIGN-SVC", VendorPostingGroup: "国外供应商",
            VatRegistrationNo: "US-DEMO-0006", Country: "US", CurrencyCode: "USD", PaymentTermsCode: "30天"));
        GlOps.AddContact(m, new("杭州设计院", GenBusPostingGroup: "国内", CustomerPostingGroup: "国内客户",
            VatRegistrationNo: "91330100DEMO00007Z", Country: "CN", PaymentTermsCode: "30天"));
    }

    static List<int> OpenNos(GlBook gl, CvSide side, string name, DateTime upTo) =>
        gl.CvEntries.Where(e => e.Side == side && e.Open && e.Date <= upTo && gl.M.ContactById(e.ContactId)!.Name == name).Select(e => e.No).ToList();

    static CvEntry Entry(GlBook gl, CvSide side, string docNo) => gl.CvEntries.First(e => e.Side == side && e.DocNo == docNo);

    /// Year end: each customer pays, and each vendor is paid, what is open (direct receipt / payment voucher applied to all open entries).
    static void SettleYear(GlBook gl, int y)
    {
        var date = D(y, 12, 20);
        foreach (var (side, type) in new[] { (CvSide.Customer, "customer"), (CvSide.Vendor, "vendor") })
            foreach (var g in gl.CvEntries.Where(e => e.Side == side && e.Open && e.Date <= date).GroupBy(e => e.ContactId).ToList())
            {
                var net = g.Sum(e => e.Remaining);
                var payAmt = side == CvSide.Customer ? net : -net;
                if (payAmt <= 0) continue;
                var name = gl.M.ContactById(g.Key)!.Name;
                gl.PostDirectPayment(new(type, name, date, payAmt, "工行", $"{y} 年末结清 {name}",
                    AppliesToEntries: g.Select(e => e.No).ToList()));
            }
    }

    /// 2026: receivables, payables, bank and currency stories (before the VAT months are closed; none of it touches the CN VAT returns'
    /// boxes: payments carry no VAT, the USD customer's VAT bus. group is not on the statement, the USD vendor's bills come by journal).
    static void Finance2026(GlBook gl)
    {
        var m = gl.M;
        DateTime d(int mo, int dd) => D(2026, mo, dd);
        string Si(int mo, int dd, string who) => gl.Docs.First(x => x.Posted && x.Kind == GlKind.SalesInvoice && x.Date == d(mo, dd) && m.ContactById(x.ContactId)!.Name == who).No;
        string Pi(int mo, int dd, string who) => gl.Docs.First(x => x.Posted && x.Kind == GlKind.PurchaseInvoice && x.Date == d(mo, dd) && m.ContactById(x.ContactId)!.Name == who).No;

        // 1. USD rates (the rate on each date; the adjustment rate is the same).
        gl.M.Clock = d(8, 1).AddHours(9);
        FinanceOps.PutRates(m, "USD", [new(d(8, 1), 7.10m), new(d(9, 1), 7.15m), new(d(9, 30), 7.20m), new(d(10, 31), 7.05m), new(d(11, 1), 7.08m), new(d(11, 15), 7.12m)]);

        // 2. 华东机械: receipts applied to several invoices, a partial payment, a wrong application unapplied and applied again.
        var aug = Si(8, 25, "华东机械"); var sep = Si(9, 25, "华东机械"); var oct = Si(10, 25, "华东机械");
        // The June receipt paid December 2025 and January to April, and 6,260 of May; the rest of May, June and July paid on 08-10.
        gl.PostDirectPayment(new("customer", "华东机械", d(8, 10), 6460, "工行", "收华东机械 5-7 月服务费",
            AppliesToEntries: OpenNos(gl, CvSide.Customer, "华东机械", d(7, 31))));
        Receipt(gl, d(9, 15), "华东机械", 3000, "收华东机械 8 月服务费（部分）", aug);
        // 10-16: 2,120 meant for September was applied to August by mistake; unapplied the next day and applied to September.
        var wrong = Receipt(gl, d(10, 16), "华东机械", 2120, "收华东机械 9 月服务费", aug);
        var wrongEntry = gl.CvEntries.First(e => e.Side == CvSide.Customer && e.DocNo == wrong && e.DocType == CvDocType.Payment);
        gl.Unapply(CvSide.Customer, wrongEntry.No, new(d(10, 17)));
        gl.PostApplication(new("customer", wrongEntry.No, [new(Entry(gl, CvSide.Customer, sep).No)], d(10, 17)));

        // 3. Reminders (level 1 and 2, issued with fees) and a finance charge memo (interest) for the August invoice.
        gl.M.Clock = d(10, 5).AddHours(10);
        foreach (var r in gl.CreateReminders(new(d(10, 5), "华东机械"))) gl.Issue(r.No, null);
        gl.M.Clock = d(10, 20).AddHours(10);
        foreach (var r in gl.CreateReminders(new(d(10, 20), "华东机械"))) gl.Issue(r.No, null);
        gl.M.Clock = d(10, 31).AddHours(10);
        foreach (var r in gl.CreateFinChargeMemos(new(d(10, 31), "华东机械"))) gl.Issue(r.No, null);

        // 4. Payment discount taken: the October invoice (2% within 10 days) paid on 11-02.
        Receipt(gl, d(11, 2), "华东机械", gl.DueOn(Entry(gl, CvSide.Customer, oct), d(11, 2)), "收华东机械 10 月服务费（扣 2% 现金折扣）", oct);

        // 5. Payment tolerance: Pacific Trading pays the 11-05 export invoice 5 short (bank charge); 5 ≤ 0.5%, max 10 → written off.
        Receipt(gl, d(11, 19), "Pacific Trading", 7195, "收 Pacific Trading 白银货款（对方银行扣 5 元）", Si(11, 5, "Pacific Trading"));

        // 6. Unrealized VAT (收款时实现): 杭州设计院 pays half; half of the output VAT is realized on 11-19.
        var hz = GlOps.Post(gl, new("sale", d(11, 6), "杭州设计院", "主仓库", null, [new("安装服务", 3, 2000, "VAT13C", null, 0, 0, null)]));
        Receipt(gl, d(11, 19), "杭州设计院", 3390, "收杭州设计院设计费（一半）", hz.No);

        // 7. Vendor: the June payment's remainder (a prepayment) applied to November invoices; due invoices settled in October.
        var junePay = gl.CvEntries.First(e => e.Side == CvSide.Vendor && e.Date == d(6, 30) && e.DocType == CvDocType.Payment);
        var novInv = gl.CvEntries.Where(e => e.Side == CvSide.Vendor && e.Open && e.DocType == CvDocType.Invoice && e.Date >= d(11, 1) && e.Date <= d(11, 2)
            && m.ContactById(e.ContactId)!.Name == "上海钢材供应").Select(e => new ApplyEntryReq(e.No)).ToList();
        gl.PostApplication(new("vendor", junePay.No, novInv, d(11, 10)));
        foreach (var e in gl.CvEntries.Where(e => e.Side == CvSide.Vendor && e.Open && e.Remaining < 0 && e.Date <= d(10, 15) && e.DueDate <= d(10, 31)
                     && m.ContactById(e.ContactId)!.Name == "上海钢材供应").OrderBy(e => e.DueDate).ThenBy(e => e.No).ToList())
            gl.PostDirectPayment(new("vendor", "上海钢材供应", d(10, 15), gl.DueOn(e, d(10, 15)), "工行", $"付 {e.DocNo}", AppliesToEntries: [e.No]));

        // 8. USD: Lakeside invoices, Global Freight direct expense bill, receipts / payments through the USD bank, month-end adjustments.
        var l1 = GlOps.Post(gl, new("sale", d(8, 5), "Lakeside Engineering Inc.", "主仓库", null, [new("安装服务", 5, 2000, null, null, 0, 0, null)], ExternalDocNo: "PO-LK-0815"));
        var gfDoc = gl.PostDirectBill(new("vendor", "Global Freight Inc.", d(8, 20), "6601", 5000, "海运费 8 月（USD 5,000）", ExternalDocNo: "GF-8817"));
        Receipt(gl, d(9, 5), "Lakeside Engineering Inc.", 4000, "收 Lakeside 服务费 USD 4,000", l1.No, "中行美元户");
        gl.PostDirectPayment(new("vendor", "Global Freight Inc.", d(9, 20), 2000, "中行美元户", "付 Global Freight 运费 USD 2,000", AppliesToDocNo: gfDoc.No));
        GlOps.Post(gl, new("sale", d(10, 10), "Lakeside Engineering Inc.", "主仓库", null, [new("安装服务", 3, 1000, null, null, 0, 0, null)], ExternalDocNo: "PO-LK-1002"));
        gl.M.Clock = d(9, 30).AddHours(18);
        gl.AdjustExchRates(new(d(9, 30)));
        gl.M.Clock = d(10, 31).AddHours(18);
        gl.AdjustExchRates(new(d(10, 31)));

        // 9. Open payments: a vendor payment with no applies-to stays open as a prepayment; a payment larger than the invoice it is
        //    applied to closes the invoice and keeps the rest open. The same on the customer side.
        gl.PostDirectPayment(new("vendor", "上海钢材供应", d(11, 12), 10000, "工行", "预付上海钢材供应货款（未指定发票）"));
        gl.PostDirectPayment(new("vendor", "上海钢材供应", d(11, 16), 15000, "工行", "付上海钢材供应 11-03 白银锭发票（多付）", AppliesToDocNo: Pi(11, 3, "上海钢材供应")));
        gl.PostDirectPayment(new("customer", "华东机械", d(11, 17), 5000, "工行", "收华东机械预付款（未指定发票）"));
        Receipt(gl, d(11, 21), "华东机械", 9000, "收华东机械 11-14 发票（多付）", Si(11, 14, "华东机械"));

        gl.Notes.Add("应收（华东机械，付款条件 2%10天净30）：06-30 收款核销到 2025-12 至 5 月的发票；08-10 一笔收款结清 5-7 月三张；09-15 部分付款 3,000（8 月发票剩 3,360）；10-16 收的 2,120 误核销到 8 月发票，10-17 冲销核销（明细里两行都标「已冲销」）后过账核销到 9 月发票；10-05 / 10-20 两级催款单（附加费 50、100），10-31 财务费用通知单（利息 62.16）；11-02 10 月发票在折扣期内付款，拿了 2% 折扣 84.80。看 应收 › 客户 › 华东机械，点分录号看明细。");
        gl.Notes.Add("付款容差：Pacific Trading 11-19 付 7,195（发票 7,200，对方银行扣 5 元），5 ≤ 容差（0.5%，最多 10 元），差额记 660306 并结清发票。未实现增值税：杭州设计院 11-06 发票用「13%收款时」，11-19 收一半，实现一半销项税 390（增值税分录有一条「收付款」类型的实现分录），11 月申报第 1 栏、第 4 栏含这笔实现的税基 3,000 和税额 390（报表行 15、45），未实现的一半不进申报。");
        gl.Notes.Add("应付：上海钢材供应 06-30 的 50,000 付款单先核销到当时未付的发票，剩下的预付款 11-10 用「过账核销」核销到 11 月两张发票；10-15 直接付款结清 7、8 月到期发票。");
        gl.Notes.Add("未核销 / 多付的付款（付款分录剩余金额不为 0，留在未结清分录里，冲减余额和账龄）：上海钢材供应 11-12 付 10,000 没有指定核销对象，整笔留着；11-16 付 15,000 核销到 PI-026（13,108），发票结清，多付的 1,892 留在付款分录上。华东机械 11-17 收 5,000 没有指定核销对象；11-21 收 9,000 核销到 SI-024（8,475），在折扣期内拿了 2% 折扣 169.50，多收的 694.50 留在收款分录上。看 应付 › 供应商 › 上海钢材供应、应收 › 客户 › 华东机械 的「未结清分录」。");
        gl.Notes.Add("外币（USD，汇率 08-01 7.10 → 09-01 7.15 → 09-30 7.20 → 10-31 7.05 → 11-15 7.12）：Lakeside Engineering 08-05 发票 USD 10,000（71,000）；09-05 收 4,000（已实现收益 200）；09-30 调整剩余 6,000（未实现收益 600），10-31 再调（未实现损失 900）；11-15 收 6,000（冲回未实现 300，已实现收益 120）。Global Freight（费用账单 08-20 USD 5,000）同样走一遍，方向相反。中行美元户也按月调整。11-30 的调整没过账：在 总账 › 外币重估 里预览。");
        gl.M.Clock = null;
    }

    /// Direct customer receipt voucher applied to one document; returns its document no.
    static string Receipt(GlBook gl, DateTime date, string customer, decimal amount, string desc, string appliesTo, string bank = "工行") =>
        gl.PostDirectPayment(new("customer", customer, date, amount, bank, desc, AppliesToDocNo: appliesTo)).No;

    /// Bank statements: 工行 to September and October (imported, matched, posted), November imported with a bank fee and interest the
    /// books don't have yet (left open); the USD account's September statement, and November through the payment reconciliation journal.
    static void BankStatements(GlBook gl)
    {
        string Lines(string bank, DateTime from, DateTime to, params StmtLineReq[] extra) => System.Text.Json.JsonSerializer.Serialize(
            gl.BankEntries.Where(e => e.BankAccountId == gl.Bank(bank).Id && e.Open && !e.Reversed && e.Amount != 0 && e.Date >= from && e.Date <= to)
                .Select(e => new StmtLineReq(e.Date, e.Description, e.Amount, e.DocNo)).Concat(extra).OrderBy(x => x.Date).ToList(),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        void Statement(string bank, string no, DateTime from, DateTime to, bool post, params StmtLineReq[] extra)
        {
            var json = Lines(bank, from, to, extra);
            var total = System.Text.Json.JsonSerializer.Deserialize<List<StmtLineReq>>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.Sum(x => x.Amount);
            gl.NewRec(new(bank, no, to, gl.Bank(bank).BalanceLastStatement + total));
            gl.ImportStatement(bank, no, json);
            gl.MatchBankRec(bank, no, new(1));
            if (post) gl.PostRec(bank, no);
        }
        Statement("工行", "2026-09", D(2024, 1, 1), D(2026, 9, 30), true);
        Statement("工行", "2026-10", D(2026, 10, 1), D(2026, 10, 31), true);
        Statement("中行美元户", "2026-09", D(2026, 9, 1), D(2026, 9, 30), true);

        // USD, November: the bank file in CSV; the payment reconciliation journal matches Lakeside and Global Freight by name / doc. no.
        gl.NewRec(new("中行美元户", "2026-11", D(2026, 11, 30), gl.Bank("中行美元户").BalanceLastStatement + 6000 - 3000 - 15, "payment"));
        var si = gl.Docs.Where(x => x.Posted && x.Kind == GlKind.SalesInvoice && x.ContactId == gl.M.Contacts.First(c => c.Name == "Lakeside Engineering Inc.").Id).OrderBy(x => x.Date).First().No;
        gl.ImportStatement("中行美元户", "2026-11", $"""
            date,description,amount,reference,name
            2026-11-15,LAKESIDE ENGINEERING INC PAYMENT {si} BALANCE,6000.00,TT2611150012,Lakeside Engineering Inc.
            2026-11-16,OUTWARD TT GLOBAL FREIGHT INC GF-8817,-3000.00,TT2611160044,Global Freight Inc.
            2026-11-17,OUTWARD TT CHARGES,-15.00,CHG2611170001,
            """);
        gl.MatchPaymentRec("中行美元户", "2026-11");
        gl.MatchLine("中行美元户", "2026-11", 30000, new(AccountType: "gl", AccountNo: "660305"));
        gl.PostRec("中行美元户", "2026-11");

        gl.Notes.Add("银行对账：工行 2026-09（含以前全部）和 2026-10 的对账单已导入、自动匹配、过账；2026-11 的导入后多了两行（账户管理费 −25、结息 8.60）账上还没有，所以留着没过账。中行美元户 11 月用付款对账：按名称 / 单据号自动匹配到 Lakeside 和 Global Freight 的分录，手续费手动指定 660305，过账时生成付款并核销。看 银行 › 银行对账。");
        // 工行, November: imported and matched, not posted: the fee and the interest are still to be booked.
        Statement("工行", "2026-11", D(2026, 11, 1), D(2026, 11, 20), false,
            new StmtLineReq(D(2026, 11, 20), "账户管理费", -25, "FEE202611"), new StmtLineReq(D(2026, 11, 20), "结息", 8.6m, "INT202611"));
    }

    /// Pure tag-based VAT statement: every line pulls directly from TaxRep report tags.
    static void VatStatement(BcMaster m)
    {
        VatStmtLineReq Tag(string row, string desc, string type, string tags, string amount, bool opp, string box) =>
            new(row, desc, "tag", PostingType: type, Tags: tags, AmountType: amount, CalcOppositeSign: opp, BoxNo: box);
        VatStmtLineReq Row(string row, string desc, string totaling, string box = "", bool opp = false, bool print = true) =>
            new(row, desc, "row", RowTotaling: totaling, CalcOppositeSign: opp, Print: print, BoxNo: box);
        VatStmtLineReq Text(string desc) => new(null, desc, "description");
        GlOps.PutVatStatement(m, "VAT", "DEFAULT", new("标准增值税报表（按月）",
        [
            Text("一、销项"),
            Tag("10", "销售额 — 国内 13%（开票时实现）", "sale", "S13", "base", true, ""),
            Tag("15", "销售额 — 国内 13%（收款时实现）", "sale", "S13C", "base", true, ""),
            Row("18", "销售额 — 国内 13%", "10|15", "1"),
            Tag("20", "销售额 — 国内 6%", "sale", "S6", "base", true, "2"),
            Tag("30", "出口销售额（零税率）", "sale", "S0", "base", true, "3"),
            Tag("40", "销项税额 13%（开票时实现）", "sale", "S13", "amount", true, ""),
            Tag("45", "销项税额 13%（收款时实现）", "sale", "S13C", "amount", true, ""),
            Row("48", "销项税额 13%", "40|45", "4"),
            Tag("50", "销项税额 6%", "sale", "S6", "amount", true, "5"),
            Tag("60", "反向征收应交税额（境外服务）", "sale", "RC", "amount", true, "6"),
            Row("70", "应交税额合计", "48|50|60", "7"),
            Text("二、进项"),
            Tag("80", "采购额（税基）", "purchase", "P13|P6|RCIN|IMP|ND", "base", false, "8"),
            Tag("90", "进项税额 13%", "purchase", "P13", "amount", false, "9"),
            Tag("100", "进项税额 6%", "purchase", "P6", "amount", false, "10"),
            Tag("110", "反向征收可抵扣进项", "purchase", "RCIN", "amount", false, "11"),
            Tag("120", "海关进口增值税", "purchase", "IMP", "amount", false, "12"),
            Row("130", "可抵扣进项合计", "90..120", "13"),
            Tag("140", "不可抵扣进项税额（计入成本）", "purchase", "ND", "non-deductible", false, "14"),
            Text("三、应纳税额"),
            Row("150", "可抵扣进项（取负数，供下一行相加）", "130", opp: true, print: false),
            Row("160", "应纳税额（应交 − 可抵扣）", "70|150", "15"),
            new("170", "核对：总账应交税费科目（222101..222104）净额", "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
        ]));
    }

    /// A small, ordinary year: about 25 documents. Prices move a little each year.
    static void Year(GlBook gl, int y, decimal up)
    {
        for (var m = 1; m <= 12; m++) PostMonthlyRent(gl, D(y, m, 1));
        GlOps.Post(gl, new("purchase", D(y, 1, 10), "上海钢材供应", "主仓库", null, [L("热轧钢板", 20, 4000 + up)], ExternalDocNo: $"SG-{y % 100}0110"));
        GlOps.Post(gl, new("purchase", D(y, 1, 12), "上海钢材供应", "主仓库", null, [L("精密轴承", 200, 78)], ExternalDocNo: $"SG-{y % 100}0112"));
        GlOps.Post(gl, new("purchase", D(y, 1, 15), "上海钢材供应", "主仓库", null, [T("白银锭", 3000, 5.5m + up / 1000, $"AG{y}01", D(y + 3, 1, 15))], ExternalDocNo: $"SG-{y % 100}0115"));
        GlOps.Post(gl, new("sale", D(y, 3, 20), "华东机械", "主仓库", null, [L("热轧钢板", 8, 5600 + up)]));
        GlOps.Post(gl, new("sale", D(y, 4, 15), "华东机械", "主仓库", null, [L("精密轴承", 60, 140)]));
        GlOps.Post(gl, new("sale", D(y, 5, 10), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7m)]));
        GlOps.Post(gl, new("adjustment", D(y, 6, 30), null, "主仓库", null, [L("精密轴承", -2)]));
        GlOps.Post(gl, new("purchase", D(y, 7, 5), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4100 + up)], ExternalDocNo: $"SG-{y % 100}0705"));
        GlOps.Post(gl, new("sale", D(y, 8, 20), "Pacific Trading", "主仓库", null, [L("热轧钢板", 10, 5800 + up)]));
        GlOps.Post(gl, new("transfer", D(y, 9, 10), null, "主仓库", "寄售仓", [L("精密轴承", 20)]));
        GlOps.Post(gl, new("sale", D(y, 10, 15), "华东机械", "寄售仓", null, [L("精密轴承", 15, 145)]));
        GlOps.Post(gl, new("manual", D(y, 11, 10), null, null, null,
        [
            J("6602", 3600, 0, "电费", [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            B(0, 3600, "电费")
        ]));
        var dup = GlOps.Post(gl, new("manual", D(y, 11, 20), null, null, null, [J("6602", 450, 0, "重复录入的快递费"), B(0, 450, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No, reason: "CORRECT");

        // Direct mid-year receipts, payments, bank fee voucher, and year-end wage accrual voucher
        var mid = D(y, 6, 30);
        gl.PostDirectPayment(new("customer", "华东机械", mid, 40000, "工行", "收华东机械货款"));
        gl.PostDirectPayment(new("vendor", "上海钢材供应", mid, 60000, "工行", "付上海钢材供应货款"));
        GlOps.Post(gl, new("manual", mid, null, null, null,
        [
            new(null, 0, 0, null, "6602", 200, 0, "银行手续费", Dept: "管理部"),
            new(null, 0, 0, null, null, 0, 200, "银行手续费", Bank: "工行")
        ]));
        var end = D(y, 12, 28);
        GlOps.Post(gl, new("manual", end, null, null, null,
        [
            new(null, 0, 0, null, "6601", 7000, 0, "年末销售人员工资计提", Dept: "销售部"),
            new(null, 0, 0, null, "6602", 5000, 0, "年末管理人员工资计提", Dept: "管理部"),
            new(null, 0, 0, null, "2211", 0, 12000, "年末工资计提")
        ], ReasonCode: "ACCRUAL"));
        SettleYear(gl, y);
    }

    /// 2026 so far: the November story (backdated bill, wrong invoice, transfers, silver sold before bought, reversals, budget).
    static void Year2026(GlBook gl)
    {
        // January to October: a monthly installation service and packaging purchase (so every VAT return has something)
        for (var m = 1; m <= 10; m++)
        {
            GlOps.Post(gl, new("purchase", D(2026, m, 6), "上海钢材供应", "主仓库", null, [L("包装材料", 20 + m * 5, 5)], ExternalDocNo: $"SG-26{m:00}06"));
            GlOps.Post(gl, new("sale", D(2026, m, 25), "华东机械", "主仓库", null, [L("安装服务", 1 + m % 3)]));
        }
        // November VAT cases: reverse charge, non-deductible, direct VAT expense voucher, import VAT (full VAT)
        GlOps.Post(gl, new("purchase", D(2026, 11, 7), "Global Soft Ltd", "主仓库", null, [L("境外软件服务", 1, 30000)], ExternalDocNo: "GS-2026-1107"));
        GlOps.Post(gl, new("purchase", D(2026, 11, 9), "上海钢材供应", "主仓库", null, [L("员工福利品", 50, 200)], ExternalDocNo: "SG-261109"));
        GlOps.Post(gl, new("manual", D(2026, 11, 15), null, null, null,
        [
            new(null, 0, 0, "VAT6", "6602", 1060, 0, "设备维护服务费（含 6% 增值税）", Dept: "管理部", GenPostingType: "purchase"),
            new(null, 0, 0, null, null, 0, 1060, "设备维护服务费（含 6% 增值税）", Bank: "工行")
        ]));
        GlOps.Post(gl, new("manual", D(2026, 11, 16), null, null, null,
        [
            new(null, 0, 0, "IMPVAT", "222102", 13000, 0, "海关进口增值税专用缴款书", GenPostingType: "purchase"),
            new(null, 0, 0, null, null, 0, 13000, "海关进口增值税专用缴款书", Bank: "工行")
        ]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 2), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4200)], ExternalDocNo: "SG-261102"));
        GlOps.Post(gl, new("purchase", D(2026, 11, 1), "上海钢材供应", "主仓库", null, [L("精密轴承", 100, 80)], ExternalDocNo: "SG-261101"));
        GlOps.Post(gl, new("sale", D(2026, 11, 20), "华东机械", "主仓库", null, [L("热轧钢板", 5, 5000)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 8), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4500)], ExternalDocNo: "SG-261108"));   // entered late, dated early
        gl.AdjustCost();
        GlOps.Post(gl, new("transfer", D(2026, 11, 9), null, "主仓库", "寄售仓", [L("精密轴承", 10)]));
        var wrong = GlOps.Post(gl, new("sale", D(2026, 11, 12), "华东机械", "主仓库", null, [L("精密轴承", 50, 160)]));
        GlOps.Reverse(gl, wrong.No, new(D(2026, 11, 14)));
        GlOps.Post(gl, new("sale", D(2026, 11, 14), "华东机械", "主仓库", null, [L("精密轴承", 50, 150)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 5), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7.2m)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 3), "上海钢材供应", "主仓库", null, [T("白银锭", 2000, 5.8m, "AG202611", D(2029, 11, 3))], ExternalDocNo: "SG-261103"));   // left for Adjust Cost
        // Three serial numbers bought at different prices; selling SN-002 costs exactly its own 12,500.
        GlOps.Post(gl, new("purchase", D(2026, 11, 4), "上海钢材供应", "主仓库", null,
            [T("精密仪器", 1, 12000, serial: "SN-001"), T("精密仪器", 1, 12500, serial: "SN-002"), T("精密仪器", 1, 13000, serial: "SN-003")], ExternalDocNo: "SG-261104"));
        GlOps.Post(gl, new("sale", D(2026, 11, 21), "华东机械", "主仓库", null, [T("精密仪器", 1, 18000, serial: "SN-002")]));
        PostMonthlyRent(gl, D(2026, 11, 1));
        // Non-inventory purchase and a service sale: compare their entries with a stock item's (no inventory, no COGS)
        GlOps.Post(gl, new("purchase", D(2026, 11, 6), "上海钢材供应", "主仓库", null, [L("包装材料", 100, 5)], ExternalDocNo: "SG-261106"));
        GlOps.Post(gl, new("sale", D(2026, 11, 18), "华东机械", "主仓库", null, [L("安装服务", 1), L("精密轴承", 2)]));   // prices from the item cards
        GlOps.Post(gl, new("manual", D(2026, 11, 10), null, null, null,
        [
            J("6602", 3000, 0, "电费", [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            B(0, 3000, "电费")
        ]));
        // Two reversals to compare turnover: opposite side (credit 500) and red ink (debit −800).
        var dup = GlOps.Post(gl, new("manual", D(2026, 11, 12), null, null, null, [J("6602", 500, 0, "重复录入的快递费"), B(0, 500, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No, correction: false, reason: "CORRECT");
        var batch = GlOps.Post(gl, new("manual", D(2026, 11, 13), null, null, null, [J("6602", 800, 0, "错误的批次"), J("2241", 0, 800, "错误的批次")]));
        gl.ReverseRegister(batch.RegisterNo, correction: true, reason: "CORRECT");
        // 2026 mid-year receipts and payments (direct payment vouchers)
        var mid = D(2026, 6, 30);
        // Both applied to everything open up to the day (the vendor payment leaves a prepayment, applied in November).
        gl.PostDirectPayment(new("customer", "华东机械", mid, 30000, "工行", "收华东机械货款",
            AppliesToEntries: OpenNos(gl, CvSide.Customer, "华东机械", mid)));
        gl.PostDirectPayment(new("vendor", "上海钢材供应", mid, 50000, "工行", "付上海钢材供应货款",
            AppliesToEntries: OpenNos(gl, CvSide.Vendor, "上海钢材供应", mid)));
        Finance2026(gl);
        gl.M.Clock = D(2026, 1, 3).AddHours(9);
        foreach (var (acc, amt) in new[] { ("6602", 5000m), ("6601", 1000m), ("600101", 10000m), ("600103", 30000m), ("640103", 25000m), ("640101", 6000m) })
            for (var m = 1; m <= 12; m++)
                GlOps.SetBudget(gl, new(acc, $"2026-{m:00}", amt));
        // Budget by department for 6602 (so the balance/budget matrix can filter by 部门)
        for (var m = 1; m <= 12; m++)
        {
            GlOps.SetBudget(gl, new("6602", $"2026-{m:00}", 3000, "销售部"));
            GlOps.SetBudget(gl, new("6602", $"2026-{m:00}", 2000, "管理部"));
        }
    }
}
