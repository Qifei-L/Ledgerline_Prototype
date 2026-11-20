using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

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

    /// Move the allowed posting period the way an accountant would (logged in the change log).
    static void Period(GlBook gl, DateTime? from, DateTime? to, DateTime when)
    {
        gl.M.Clock = when.AddHours(9);
        GlOps.SetPeriod(gl, new(from, to));
    }

    static JournalLineReq JL(DateTime d, string type, string no, decimal amount, string desc, string? balType = null, string? bal = null,
        string? docType = null, string? dept = null, string? reason = null, string? postingType = null, string? vatBus = null, string? vatProd = null) =>
        new(d, docType, null, null, type, no, desc, amount, balType, bal, dept, null, reason, postingType, vatBus, vatProd);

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
        GlOps.Post(gl, new("purchase", D(2025, 12, 1), "上海钢材供应", "主仓库", null, [T("白银锭", 1000, 6.5m, "AG202512", D(2028, 12, 1))]));
        for (var m = 1; m <= 12; m++) VatMonth(gl, 2025, m);
        gl.CloseYear(2025, gl.RetainedEarningsId);
        Period(gl, D(2026, 1, 1), null, D(2026, 1, 5));

        // A 2025 invoice found in 2026: refused, because 2025 is outside the allowed posting period.
        try { GlOps.Post(gl, new("purchase", D(2025, 12, 28), "上海钢材供应", "主仓库", null, [L("精密轴承", 10, 80)])); }
        catch (ArgumentException e) { gl.Notes.Add($"2026 年补录一张 2025-12-28 的采购发票：被拒绝（{e.Message}）。"); }

        // Adjust Cost now: the 2025-12-05 sale's difference lands on the first allowed date, 2026-01-01.
        var before = gl.Values.Count;
        gl.AdjustCost();
        var adj = gl.Values.Skip(before).FirstOrDefault(v => v.ValuationDate.Year == 2025);
        if (adj != null) gl.Notes.Add($"2025-12-05 那笔白银销售的成本差额 {adj.Amount:N2}，2026 年调整成本时记在 {adj.Date:yyyy-MM-dd}（2025 年已关账）。");

        // ---------- 2026 ----------
        for (var m = 1; m <= 10; m++) gl.RunRecurring(D(2026, m, 1));
        Year2026(gl);
        for (var m = 1; m <= 10; m++) VatMonth(gl, 2026, m);
        Period(gl, D(2026, 11, 1), D(2026, 12, 31), D(2026, 11, 2));
        // November is the open VAT period: a return with suggested lines, not released yet.
        gl.M.Clock = D(2026, 11, 20).AddHours(17);
        gl.SuggestReturnLines(gl.CreateVatReturn("2026-11").No);

        // An open "计提" batch: a balanced accrual, a line with a balancing account, and one unbalanced document.
        var nov = D(2026, 11, 30);
        gl.AddJournalLine("计提", JL(nov, "gl", "6601", 8000, "11 月销售人员工资计提", dept: "销售部", reason: "ACCRUAL"));
        gl.AddJournalLine("计提", JL(nov, "gl", "6602", 6000, "11 月管理人员工资计提", dept: "管理部", reason: "ACCRUAL"));
        gl.AddJournalLine("计提", JL(nov, "gl", "2211", -14000, "11 月工资计提", reason: "ACCRUAL"));
        gl.AddJournalLine("计提", JL(nov, "gl", "6602", 1200, "11 月审计费预提", "gl", "2241", dept: "管理部", reason: "ACCRUAL"));
        gl.AddJournalLine("计提", JL(nov, "gl", "6602", 1000, "11 月水费预提", dept: "管理部"));
        gl.AddJournalLine("计提", JL(nov, "gl", "2241", -900, "11 月水费预提"));
        gl.Batch("期初", create: true);

        // Silver is blocked for sales: a new sale is refused.
        gl.M.Clock = D(2026, 11, 19).AddHours(16);
        GlOps.SetItem(gl.M, GlOps.FindItem(gl.M, "白银锭"), new("白银锭", SalesBlocked: true));
        try { GlOps.Post(gl, new("sale", D(2026, 11, 20), "Pacific Trading", "主仓库", null, [L("白银锭", 100, 7.2m)])); }
        catch (ArgumentException e) { gl.Notes.Add($"白银锭设了销售冻结，再开销售发票被拒绝：{e.Message}"); }
        gl.Notes.Add("精密仪器按序列号追踪、个别计价：三台进价 12,000 / 12,500 / 13,000，2026-11-21 卖出 SN-002，销售成本正好 12,500。白银锭按批号+到期日追踪，销售时没写批号就按到期日最早的批号出（FEFO）。");
        gl.Notes.Add("2026-11-18 的销售发票 SI 里有一行安装服务（服务）和一行精密轴承（库存）：服务只有收入和税，没有存货和销售成本；单价都是从商品卡片带过来的。");
        gl.Notes.Add("增值税：2024-01 到 2026-10 每月都已申报（已提交）并过账增值税结算，期间已关；2026-11 是开着的期间，申报已建议行、还没发布。");
        gl.Notes.Add("2026-11 的增值税特例：11-07 境外软件服务（反向征收，同时记销项和进项）、11-09 员工福利品（进项税 100% 不可抵扣，计入管理费用）、11-15 日记账里的设备维护费（含 6% 税，过账时拆出进项税）、11-16 海关进口增值税（全额税）。");

        gl.M.Clock = null;
        gl.Notes.Add("2024、2025 年已结转损益（C 日期 12-31），2026 年还没结。允许过账期间 2026-11-01 ~ 2026-12-31。");
        gl.Notes.Add("一般日记账批「计提」里有 3 张没过账的单据，最后一张借贷差 100.00，所以整批过不了账。");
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

        // General posting setup: gen. bus × gen. prod (blank bus = item journals such as adjustments)
        foreach (var (bus, sales) in new[] { ("国内", (string?)null), ("出口", "600102"), ("", null) })
        {
            GlOps.PutGeneralSetup(m, new(bus, "钢材", sales ?? (bus == "" ? null : "600103"), "640103", "1401", "1901"));
            GlOps.PutGeneralSetup(m, new(bus, "贵金属", sales ?? (bus == "" ? null : "600101"), "640101", "1401", "1901"));
            GlOps.PutGeneralSetup(m, new(bus, "成品", sales ?? (bus == "" ? null : "600101"), "640101", "1401", "1901"));
        }

        // Inventory posting setup: location × inventory posting group (blank location is its own row)
        foreach (var loc in new[] { "", "主仓库" })
        {
            GlOps.PutInventorySetup(m, new(loc, "原材料", "1403"));
            GlOps.PutInventorySetup(m, new(loc, "库存商品", "1405"));
        }
        GlOps.PutInventorySetup(m, new("寄售仓", "原材料", "1406"));
        GlOps.PutInventorySetup(m, new("寄售仓", "库存商品", "1406"));

        // VAT posting setup: VAT bus × VAT prod → VAT % and accounts
        GlOps.PutVatSetup(m, new("国内一般", "13%", 13, "222101", "222102", VatIdentifier: "VAT13"));
        GlOps.PutVatSetup(m, new("出口", "13%", 0, "222101", "222102", VatIdentifier: "EXP0", VatClause: "出口货物适用增值税零税率"));
        // Reverse charge (foreign vendor), non-deductible (staff welfare), full VAT (import VAT paid to customs)
        GlOps.PutVatSetup(m, new("境外", "6%", 6, "222101", "222102", VatIdentifier: "RC6", CalcType: "reverse-charge", ReverseChargeVat: "222104",
            VatClause: "境外单位提供的服务，由购买方代扣代缴增值税"));
        GlOps.PutVatSetup(m, new("国内一般", "不可抵扣13%", 13, "222101", "222102", VatIdentifier: "VAT13ND", NonDeductiblePercent: 100,
            VatClause: "用于集体福利的购进货物，进项税额不得抵扣"));
        GlOps.PutVatSetup(m, new("海关", "全额", 13, "222101", "222102", VatIdentifier: "IMPVAT", CalcType: "full"));
        foreach (var (kind, code, desc) in new[]
        {
            ("vat-bus", "国内一般", "境内一般纳税人"), ("vat-bus", "出口", "出口（零税率）"), ("vat-bus", "境外", "境外供应商（反向征收）"), ("vat-bus", "海关", "海关进口环节"),
            ("vat-prod", "13%", "一般货物 13%"), ("vat-prod", "6%", "现代服务 6%"), ("vat-prod", "不可抵扣13%", "集体福利用货物（进项不可抵扣）"), ("vat-prod", "全额", "整笔金额都是增值税"),
        })
            GlOps.PutGroup(m, new(kind, code, desc));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));
        VatStatement(m);

        // Item categories (classification only) and item templates
        GlOps.AddCategory(m, new("原材料", null, "生产用原材料"));
        GlOps.AddCategory(m, new("钢材", "原材料", "板材、型材等钢材"));
        GlOps.AddCategory(m, new("贵金属", "原材料", "金、银等贵金属"));
        GlOps.AddCategory(m, new("成品", null, "可直接销售的成品"));
        GlOps.PutTemplate(m, new("钢材", "钢材", "average", "钢材", "原材料", "13%"));
        GlOps.PutTemplate(m, new("贵金属", "贵金属", "fifo", "贵金属", "原材料", "13%"));
        GlOps.PutTemplate(m, new("成品", "成品", "average", "成品", "库存商品", "13%"));

        // Customers and a vendor
        GlOps.AddContact(m, new("华东机械", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", CustomerPostingGroup: "国内客户", VatRegistrationNo: "91310115DEMO00001X"));
        GlOps.AddContact(m, new("Pacific Trading", GenBusPostingGroup: "出口", VatBusPostingGroup: "出口", CustomerPostingGroup: "国外客户", VatRegistrationNo: "SG-DEMO-0002"));
        GlOps.AddContact(m, new("上海钢材供应", GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", VendorPostingGroup: "国内供应商", VatRegistrationNo: "91310112DEMO00003Y"));
        GlOps.AddContact(m, new("Global Soft Ltd", GenBusPostingGroup: "境外", VatBusPostingGroup: "境外", VendorPostingGroup: "国外供应商", VatRegistrationNo: "GB-DEMO-0004"));
        GlOps.SetDefaultDims(gl, new("contact", "华东机械", "销售部", "项目A"));
        GlOps.SetDefaultDims(gl, new("contact", "Pacific Trading", "销售部", "项目B"));
        GlOps.SetDefaultDims(gl, new("contact", "上海钢材供应", "采购部", null));

        // Items, created from templates
        GlOps.AddItem(m, new("热轧钢板", "吨", Template: "钢材"));
        GlOps.AddItem(m, new("白银锭", "克", Template: "贵金属"));
        GlOps.AddItem(m, new("精密轴承", "件", Template: "成品"));
        // Price and cost fields on the item cards
        GlOps.SetItem(m, GlOps.FindItem(m, "热轧钢板"), new("热轧钢板", PriceProfitCalc: "price=cost+profit", ProfitPercent: 15, IndirectCostPercent: 2));
        GlOps.SetItem(m, GlOps.FindItem(m, "白银锭"), new("白银锭", UnitPrice: 7.2m, ProfitPercent: 20, PriceProfitCalc: "none", TrackingCode: "lot-expiry"));
        // Serial-tracked, specific costing: each unit keeps its own cost
        GlOps.AddItem(m, new("精密仪器", "台", Template: "成品", CostingMethod: "specific", TrackingCode: "serial", UnitPrice: 18000, PriceProfitCalc: "none"));
        GlOps.SetItem(m, GlOps.FindItem(m, "精密轴承"), new("精密轴承", UnitPrice: 150, PriceProfitCalc: "profit=price-cost", StandardCost: 80));

        // A service and a non-inventory item: they post straight to the general posting setup accounts, without stock or COGS
        GlOps.PutGeneralSetup(m, new("国内", "服务", "600104", null, "6601", null));
        GlOps.PutGeneralSetup(m, new("出口", "服务", "600104", null, "6601", null));
        GlOps.PutGeneralSetup(m, new("国内", "辅料", "600101", null, "6601", null));
        GlOps.PutVatSetup(m, new("国内一般", "6%", 6, "222101", "222102"));
        GlOps.PutVatSetup(m, new("出口", "6%", 0, "222101", "222102"));
        GlOps.AddItem(m, new("安装服务", "次", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "6%", UnitPrice: 2000, PriceProfitCalc: "none"));
        GlOps.AddItem(m, new("包装材料", "箱", Type: "non-inventory", GenProdPostingGroup: "辅料", VatProdPostingGroup: "13%"));
        // A foreign service (reverse charge) and staff-welfare goods (VAT not deductible)
        GlOps.PutGeneralSetup(m, new("境外", "服务", "600104", null, "6602", null));
        GlOps.PutGeneralSetup(m, new("国内", "福利", "600101", null, "6602", null));
        GlOps.AddItem(m, new("境外软件服务", "年", Type: "service", GenProdPostingGroup: "服务", VatProdPostingGroup: "6%"));
        GlOps.AddItem(m, new("员工福利品", "箱", Type: "non-inventory", GenProdPostingGroup: "福利", VatProdPostingGroup: "不可抵扣13%"));
        GlOps.SetDefaultDims(gl, new("item", "热轧钢板", null, "项目A"));
        GlOps.SetDefaultDims(gl, new("account", "6602", "管理部", null));

        // Monthly office rent, allocated 60% 销售部 / 40% 管理部
        GlOps.AddRecurring(gl, new("办公室租金", "6602", "2241", 1500, Allocations: [new("6602", 60, "销售部", null), new("6602", 40, "管理部", null)]));
        // Two more VAT posting setup rows that show the repartition lines (nothing is posted on them, so the returns don't change;
        // try them on 税务 › 税额试算): purchase VAT 60% creditable / 40% into the cost, and sales VAT realized when the customer pays.
        GlOps.PutGroup(m, new("vat-prod", "13%部分抵扣", "13%，进项 60% 可抵扣、40% 计入成本"));
        GlOps.PutGroup(m, new("vat-prod", "13%收款时", "13%，销项税收款时实现（收付实现制）"));
        GlOps.PutVatSetup(m, new("国内一般", "13%部分抵扣", 13, VatIdentifier: "VAT13P",
            Repartition: [new("sale", 100, "222101"), new("purchase", 60, "222102"), new("purchase", 40, null, NonDeductible: true)],
            VatClause: "兼用于免税项目的购进，进项税按 60% 抵扣"));
        GlOps.PutVatSetup(m, new("国内一般", "13%收款时", 13, VatIdentifier: "VAT13C",
            Repartition: [new("sale", 100, "222101", Unrealized: true), new("purchase", 100, "222102")],
            Unrealized: "payment", UnrealizedSalesAccount: "222105", VatClause: "销项税在收款时实现"));
    }

    /// A W1-style VAT statement: sales base and VAT by rate, export, reverse charge on both sides, purchase VAT, non-deductible VAT,
    /// net VAT payable, and a check against the VAT accounts in the G/L.
    static void VatStatement(BcMaster m)
    {
        VatStmtLineReq V(string row, string desc, string type, string? bus, string? prod, string amount, bool opp, string box) =>
            new(row, desc, "vat-entry", PostingType: type, VatBusPostingGroup: bus, VatProdPostingGroup: prod, AmountType: amount, CalcOppositeSign: opp, BoxNo: box);
        VatStmtLineReq Row(string row, string desc, string totaling, string box = "", bool opp = false, bool print = true) =>
            new(row, desc, "row", RowTotaling: totaling, CalcOppositeSign: opp, Print: print, BoxNo: box);
        VatStmtLineReq Text(string desc) => new(null, desc, "description");
        GlOps.PutVatStatement(m, "VAT", "DEFAULT", new("标准增值税报表（按月）",
        [
            Text("一、销项"),
            V("10", "销售额 — 国内 13%", "sale", "国内一般", "13%", "base", true, "1"),
            V("20", "销售额 — 国内 6%", "sale", "国内一般", "6%", "base", true, "2"),
            V("30", "出口销售额（零税率）", "sale", "出口", null, "base", true, "3"),
            V("40", "销项税额 13%", "sale", "国内一般", "13%", "amount", true, "4"),
            V("50", "销项税额 6%", "sale", "国内一般", "6%", "amount", true, "5"),
            V("60", "反向征收应交税额（境外服务）", "sale", "境外", null, "amount", true, "6"),
            Row("70", "应交税额合计", "40..60", "7"),
            Text("二、进项"),
            V("80", "采购额（税基）", "purchase", null, null, "base", false, "8"),
            V("90", "进项税额 13%", "purchase", "国内一般", "13%", "amount", false, "9"),
            V("100", "进项税额 6%", "purchase", "国内一般", "6%", "amount", false, "10"),
            V("110", "反向征收可抵扣进项", "purchase", "境外", null, "amount", false, "11"),
            V("120", "海关进口增值税", "purchase", "海关", null, "amount", false, "12"),
            Row("130", "可抵扣进项合计", "90..120", "13"),
            V("140", "不可抵扣进项税额（计入成本）", "purchase", null, null, "non-deductible", false, "14"),
            Text("三、应纳税额"),
            Row("150", "可抵扣进项（取负数，供下一行相加）", "130", opp: true, print: false),
            Row("160", "应纳税额（应交 − 可抵扣）", "70|150", "15"),
            new("170", "核对：总账应交税费科目（222101..222104）净额", "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
        ]));
    }

    /// A small, ordinary year: about 25 documents. Prices move a little each year.
    static void Year(GlBook gl, int y, decimal up)
    {
        for (var m = 1; m <= 12; m++) gl.RunRecurring(D(y, m, 1));
        GlOps.Post(gl, new("purchase", D(y, 1, 10), "上海钢材供应", "主仓库", null, [L("热轧钢板", 20, 4000 + up)]));
        GlOps.Post(gl, new("purchase", D(y, 1, 12), "上海钢材供应", "主仓库", null, [L("精密轴承", 200, 78)]));
        GlOps.Post(gl, new("purchase", D(y, 1, 15), "上海钢材供应", "主仓库", null, [T("白银锭", 3000, 5.5m + up / 1000, $"AG{y}01", D(y + 3, 1, 15))]));
        GlOps.Post(gl, new("sale", D(y, 3, 20), "华东机械", "主仓库", null, [L("热轧钢板", 8, 5600 + up)]));
        GlOps.Post(gl, new("sale", D(y, 4, 15), "华东机械", "主仓库", null, [L("精密轴承", 60, 140)]));
        GlOps.Post(gl, new("sale", D(y, 5, 10), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7m)]));
        GlOps.Post(gl, new("adjustment", D(y, 6, 30), null, "主仓库", null, [L("精密轴承", -2)]));
        GlOps.Post(gl, new("purchase", D(y, 7, 5), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4100 + up)]));
        GlOps.Post(gl, new("sale", D(y, 8, 20), "Pacific Trading", "主仓库", null, [L("热轧钢板", 10, 5800 + up)]));
        GlOps.Post(gl, new("transfer", D(y, 9, 10), null, "主仓库", "寄售仓", [L("精密轴承", 20)]));
        GlOps.Post(gl, new("sale", D(y, 10, 15), "华东机械", "寄售仓", null, [L("精密轴承", 15, 145)]));
        GlOps.Post(gl, new("manual", D(y, 11, 10), null, null, null,
        [
            J("6602", 3600, 0, "电费", [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            J("1002", 0, 3600, "电费")
        ]));
        var dup = GlOps.Post(gl, new("manual", D(y, 11, 20), null, null, null, [J("6602", 450, 0, "重复录入的快递费"), J("1002", 0, 450, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No, reason: "CORRECT");

        // General journal, batch "默认": receipts and payments through the bank, a bank fee
        var mid = D(y, 6, 30);
        gl.AddJournalLine("默认", JL(mid, "customer", "华东机械", -40000, "收华东机械货款", "bank", "工行", "付款"));
        gl.AddJournalLine("默认", JL(mid, "vendor", "上海钢材供应", 60000, "付上海钢材供应货款", "bank", "工行", "付款"));
        gl.AddJournalLine("默认", JL(mid, "gl", "6602", 200, "银行手续费", dept: "管理部"));
        gl.AddJournalLine("默认", JL(mid, "bank", "工行", -200, "银行手续费"));
        gl.PostJournal("默认");
        // Batch "计提": year-end wage accrual
        var end = D(y, 12, 28);
        gl.AddJournalLine("计提", JL(end, "gl", "6601", 7000, "年末销售人员工资计提", dept: "销售部", reason: "ACCRUAL"));
        gl.AddJournalLine("计提", JL(end, "gl", "6602", 5000, "年末管理人员工资计提", dept: "管理部", reason: "ACCRUAL"));
        gl.AddJournalLine("计提", JL(end, "gl", "2211", -12000, "年末工资计提", reason: "ACCRUAL"));
        gl.PostJournal("计提");
    }

    /// 2026 so far: the November story (backdated bill, wrong invoice, transfers, silver sold before bought, reversals, budget).
    static void Year2026(GlBook gl)
    {
        // January to October: a monthly installation service and packaging purchase (so every VAT return has something)
        for (var m = 1; m <= 10; m++)
        {
            GlOps.Post(gl, new("purchase", D(2026, m, 6), "上海钢材供应", "主仓库", null, [L("包装材料", 20 + m * 5, 5)]));
            GlOps.Post(gl, new("sale", D(2026, m, 25), "华东机械", "主仓库", null, [L("安装服务", 1 + m % 3)]));
        }
        // November VAT cases: reverse charge, non-deductible, a journal with VAT, import VAT (full VAT)
        GlOps.Post(gl, new("purchase", D(2026, 11, 7), "Global Soft Ltd", "主仓库", null, [L("境外软件服务", 1, 30000)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 9), "上海钢材供应", "主仓库", null, [L("员工福利品", 50, 200)]));
        gl.AddJournalLine("增值税", JL(D(2026, 11, 15), "gl", "6602", 1060, "设备维护服务费（含 6% 增值税）", "bank", "工行", "发票", "管理部",
            postingType: "purchase", vatBus: "国内一般", vatProd: "6%"));
        gl.AddJournalLine("增值税", JL(D(2026, 11, 16), "gl", "222102", 13000, "海关进口增值税专用缴款书", "bank", "工行", "付款",
            postingType: "purchase", vatBus: "海关", vatProd: "全额"));
        gl.PostJournal("增值税");
        GlOps.Post(gl, new("purchase", D(2026, 11, 2), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4200)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 1), "上海钢材供应", "主仓库", null, [L("精密轴承", 100, 80)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 20), "华东机械", "主仓库", null, [L("热轧钢板", 5, 5000)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 8), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4500)]));   // entered late, dated early
        gl.AdjustCost();
        GlOps.Post(gl, new("transfer", D(2026, 11, 9), null, "主仓库", "寄售仓", [L("精密轴承", 10)]));
        var wrong = GlOps.Post(gl, new("sale", D(2026, 11, 12), "华东机械", "主仓库", null, [L("精密轴承", 50, 160)]));
        GlOps.Reverse(gl, wrong.No, new(D(2026, 11, 14)));
        GlOps.Post(gl, new("sale", D(2026, 11, 14), "华东机械", "主仓库", null, [L("精密轴承", 50, 150)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 5), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7.2m)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 3), "上海钢材供应", "主仓库", null, [T("白银锭", 2000, 5.8m, "AG202611", D(2029, 11, 3))]));   // left for Adjust Cost
        // Three serial numbers bought at different prices; selling SN-002 costs exactly its own 12,500.
        GlOps.Post(gl, new("purchase", D(2026, 11, 4), "上海钢材供应", "主仓库", null,
            [T("精密仪器", 1, 12000, serial: "SN-001"), T("精密仪器", 1, 12500, serial: "SN-002"), T("精密仪器", 1, 13000, serial: "SN-003")]));
        GlOps.Post(gl, new("sale", D(2026, 11, 21), "华东机械", "主仓库", null, [T("精密仪器", 1, 18000, serial: "SN-002")]));
        gl.RunRecurring(D(2026, 11, 1));
        // Non-inventory purchase and a service sale: compare their entries with a stock item's (no inventory, no COGS)
        GlOps.Post(gl, new("purchase", D(2026, 11, 6), "上海钢材供应", "主仓库", null, [L("包装材料", 100, 5)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 18), "华东机械", "主仓库", null, [L("安装服务", 1), L("精密轴承", 2)]));   // prices from the item cards
        GlOps.Post(gl, new("manual", D(2026, 11, 10), null, null, null,
        [
            J("6602", 3000, 0, "电费", [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            J("1002", 0, 3000, "电费")
        ]));
        // Two reversals to compare turnover: opposite side (credit 500) and red ink (debit −800).
        var dup = GlOps.Post(gl, new("manual", D(2026, 11, 12), null, null, null, [J("6602", 500, 0, "重复录入的快递费"), J("1002", 0, 500, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No, correction: false, reason: "CORRECT");
        var batch = GlOps.Post(gl, new("manual", D(2026, 11, 13), null, null, null, [J("6602", 800, 0, "错误的批次"), J("2241", 0, 800, "错误的批次")]));
        gl.ReverseRegister(batch.RegisterNo, correction: true, reason: "CORRECT");
        // 2026 mid-year journals (receipts, payments) like the earlier years
        var mid = D(2026, 6, 30);
        gl.AddJournalLine("默认", JL(mid, "customer", "华东机械", -30000, "收华东机械货款", "bank", "工行", "付款"));
        gl.AddJournalLine("默认", JL(mid, "vendor", "上海钢材供应", 50000, "付上海钢材供应货款", "bank", "工行", "付款"));
        gl.PostJournal("默认");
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
