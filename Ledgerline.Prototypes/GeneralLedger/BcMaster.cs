namespace Ledgerline.Prototypes.GeneralLedger;

/// The only rounding helper: half away from zero, to the open company's amount decimals
/// (BC: 总账设置 · 金额舍入精度; 2 for CNY/THB/USD, 0 for VND). Set when a company is opened.
public static class Money
{
    public static int Decimals { get; set; } = 2;
    public static decimal Round(decimal v) => Math.Round(v, Decimals, MidpointRounding.AwayFromZero);
}

/// 公司信息 (Company Information) plus the 总账设置 fields that differ per country.
public class CompanyInfo
{
    public string Code { get; set; } = "DEMO";
    public string Name { get; set; } = "演示公司（中国）";
    /// Two-letter country code.
    public string Country { get; set; } = "CN";
    /// 本位币 (LCY Code).
    public string Currency { get; set; } = "CNY";
    /// 金额小数位: amounts round to this many decimals.
    public int AmountDecimals { get; set; } = 2;
    /// 增值税申报截止日: day of the month after the period.
    public int VatDueDay { get; set; } = 15;
    /// 申报币种 (the currency the tax return is filed in, if not the LCY) — shown only; the prototype does not convert.
    public string ReturnCurrency { get; set; } = "";
}

/// An account (or VAT setup) with where it came from: which setup table and which row.
public record Cell(int Id, string Source);

public enum CostingMethod { Average, Fifo, Standard, Specific }

public static class CostingMethodText
{
    public static string Text(this CostingMethod m) => m switch
    {
        CostingMethod.Fifo => "先进先出 (FIFO)", CostingMethod.Standard => "标准 (Standard)", CostingMethod.Specific => "个别计价 (Specific)",
        _ => "移动平均 (Average)"
    };
}

/// 类型: only 库存 items keep stock (item ledger, value entries, COGS).
public enum ItemType { Inventory, Service, NonInventory }

/// 追踪代码: what each item ledger entry must carry.
public enum TrackingCode { None, Lot, Serial, LotExpiry }

/// 价格/利润计算: which of price and profit % is derived from the other.
public enum PriceProfitCalc { ProfitFromPrice, PriceFromProfit, None }

public static class ItemEnumText
{
    public static string Text(this TrackingCode t) => t switch
    {
        TrackingCode.Lot => "批号", TrackingCode.Serial => "序列号", TrackingCode.LotExpiry => "批号+到期日", _ => "无"
    };
    public static bool UsesLot(this TrackingCode t) => t is TrackingCode.Lot or TrackingCode.LotExpiry;

    public static string Text(this ItemType t) => t switch { ItemType.Service => "服务", ItemType.NonInventory => "非库存", _ => "库存" };
    public static string Text(this PriceProfitCalc c) => c switch
    {
        PriceProfitCalc.ProfitFromPrice => "利润=价格−成本", PriceProfitCalc.PriceFromProfit => "价格=成本+利润", _ => "不计算"
    };
}

public class Account
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Label => $"{Code} {Name}";
}

/// A posting group code (一般业务/一般产品/存货/增值税业务/增值税产品过账组).
public class GroupCode
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}

/// 商品类别 (Item Category): classification only, hierarchical; it posts nothing.
public class ItemCategory
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Parent { get; set; }
}

public class Location
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// 商品卡片 (Item Card): the posting groups are fields on the item itself.
public class Item
{
    public int Id { get; set; }
    /// 编号 (No.): 10001, 10002, ... in the order items were created.
    public string No { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "件";
    public string? Category { get; set; }
    public CostingMethod Costing { get; set; }
    public string GenProd { get; set; } = "";
    public string InvGroup { get; set; } = "";
    public string VatProd { get; set; } = "";
    public ItemType Type { get; set; }
    // 成本
    public decimal StandardCost { get; set; }
    /// 间接成本 %: shown on the card only (not added to inventory value in this prototype).
    public decimal IndirectCostPercent { get; set; }
    // 价格
    public decimal UnitPrice { get; set; }
    public decimal ProfitPercent { get; set; }
    public PriceProfitCalc PriceCalc { get; set; }
    // 冻结
    public bool Blocked { get; set; }
    public bool SalesBlocked { get; set; }
    public bool PurchaseBlocked { get; set; }
    public TrackingCode Tracking { get; set; }
    /// 预扣税产品过账组 (WHT Product Posting Group, BC APAC localization).
    public string WhtProd { get; set; } = "";
}

/// 商品模板 (Item Template): pre-fills a new item's fields.
public class ItemTemplate
{
    public string Code { get; set; } = "";
    public string? Category { get; set; }
    public CostingMethod Costing { get; set; }
    public string GenProd { get; set; } = "";
    public string InvGroup { get; set; } = "";
    public string VatProd { get; set; } = "";
}

/// 客户 / 供应商卡片: business posting groups and the customer/vendor posting group.
public class Contact
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsCustomer { get; set; }
    public bool IsVendor { get; set; }
    public string GenBus { get; set; } = "";
    public string VatBus { get; set; } = "";
    public string? CustomerGroup { get; set; }
    public string? VendorGroup { get; set; }
    /// 增值税登记号 (纳税人识别号).
    public string VatRegNo { get; set; } = "";
    /// Odoo: 国家 (two-letter code) and 财政位置 (blank = picked automatically).
    public string Country { get; set; } = "";
    public string FiscalPosition { get; set; } = "";
    /// 预扣税业务过账组 (WHT Business Posting Group, BC APAC localization).
    public string WhtBus { get; set; } = "";
}

/// 一般过账设置 row: gen. bus × gen. prod → sales, COGS, purchase, inventory adjustment.
public class GeneralSetup
{
    public string GenBus { get; set; } = "";
    public string GenProd { get; set; } = "";
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int PurchaseAccountId { get; set; }
    public int InvAdjAccountId { get; set; }
}

/// 存货过账设置 row: location × inventory posting group → inventory account.
public class InventorySetup
{
    public string Location { get; set; } = "";
    public string InvGroup { get; set; } = "";
    public int InventoryAccountId { get; set; }
}

/// 计算类型 (VAT Calculation Type).
/// 普通: VAT on top of the line amount. 反向征收: the buyer accounts for the VAT (sales and purchase VAT at once).
/// 全额税: the whole line amount is VAT (e.g. import VAT paid to customs).
public enum VatCalcType { Normal, ReverseCharge, FullVat }

public static class VatCalcTypeText
{
    public static string Text(this VatCalcType t) => t switch
    {
        VatCalcType.ReverseCharge => "反向征收", VatCalcType.FullVat => "全额税", _ => "普通"
    };
}

/// 增值税过账设置 row: VAT bus × VAT prod → VAT % and accounts.
public class VatSetup
{
    public int Id { get; set; }
    public string VatBus { get; set; } = "";
    public string VatProd { get; set; } = "";
    /// 增值税标识: groups rows with the same meaning on reports (VAT13, EXP0, ...).
    public string Identifier { get; set; } = "";
    public decimal Rate { get; set; }
    public VatCalcType CalcType { get; set; }
    /// 销项税科目
    public int OutputAccountId { get; set; }
    /// 进项税科目
    public int InputAccountId { get; set; }
    /// 反向征收科目: the VAT the buyer owes on a reverse-charge purchase.
    public int ReverseChargeAccountId { get; set; }
    /// 不可抵扣 %: share of purchase VAT that can't be reclaimed; it goes to the cost (expense or inventory).
    public decimal NonDeductiblePercent { get; set; }
    /// 增值税条款: the legal text printed on documents (e.g. why 0%).
    public string Clause { get; set; } = "";
    public bool Blocked { get; set; }
    public string Code => $"{(VatBus == "" ? "（空）" : VatBus)} × {(VatProd == "" ? "（空）" : VatProd)} {Rate:P0}";
}

/// 总账设置里的增值税字段.
public class VatSettings
{
    /// 增值税舍入: always to 0.01, half away from zero (Money.Round); shown, not configurable.
    public string Rounding => "0.01，四舍五入（半数远离零）";
    /// 最大增值税差额: how far a user may change a calculated VAT amount. This prototype doesn't let anyone change it.
    public decimal MaxVatDifference { get; set; }
    /// 使用增值税日期: documents may carry a VAT date different from the posting date.
    public bool UseVatDate { get; set; }
    /// 增值税结算科目: the net VAT payable / receivable after settlement.
    public int SettlementAccountId { get; set; }
}

/// 增值税报表模板 / 名称 / 行 (VAT Statement Template, Name, Line).
public enum VatStmtLineType { AccountTotaling, VatEntryTotaling, RowTotaling, Description }
public enum VatAmountType { Base, Amount, NonDeductible }

public static class VatStmtText
{
    public static string Text(this VatStmtLineType t) => t switch
    {
        VatStmtLineType.AccountTotaling => "科目汇总", VatStmtLineType.VatEntryTotaling => "增值税分录汇总",
        VatStmtLineType.RowTotaling => "行合计", _ => "说明"
    };
    public static string Text(this VatAmountType t) => t switch { VatAmountType.Base => "税基", VatAmountType.NonDeductible => "不可抵扣税额", _ => "税额" };
}

public class VatStatementName
{
    public string Template { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class VatStatementLine
{
    public string Template { get; set; } = "";
    public string Statement { get; set; } = "";
    public int LineNo { get; set; }
    /// 行号: what 行合计 lines refer to.
    public string RowNo { get; set; } = "";
    public string Description { get; set; } = "";
    public VatStmtLineType Type { get; set; }
    /// 科目汇总: account filter (222101|222102, 222101..222104).
    public string AccountTotaling { get; set; } = "";
    /// 增值税分录汇总: 过账类型 (销售 / 采购), 业务组, 产品组 (blank = any), 金额类型.
    public VatEntryType? PostingType { get; set; }
    public string VatBus { get; set; } = "";
    public string VatProd { get; set; } = "";
    public VatAmountType AmountType { get; set; } = VatAmountType.Amount;
    /// 行合计: row filter (50|60|70, 10..40).
    public string RowTotaling { get; set; } = "";
    /// 按相反符号计算: entries carry the G/L sign (sales VAT is negative); flip it to show a positive amount.
    public bool CalcOpposite { get; set; }
    /// 打印: show the line on the statement.
    public bool Print { get; set; } = true;
    /// 栏号: the box on the VAT return this line fills.
    public string BoxNo { get; set; } = "";
}

/// 客户过账组 / 供应商过账组: the receivables or payables account.
public class PartyGroup
{
    public string Code { get; set; } = "";
    public int AccountId { get; set; }
}

/// 变更日志 row: one changed field of master data or setup.
public class ChangeLogEntry
{
    public int No { get; set; }
    public DateTime Time { get; set; }
    public string User { get; set; } = "演示用户";
    public string Table { get; set; } = "";
    public string Record { get; set; } = "";
    public string Field { get; set; } = "";
    public string? Old { get; set; }
    public string? New { get; set; }
    /// 新增 / 修改 / 删除
    public string Type { get; set; } = "";
}

/// Business Central master data and setup tables. Lookups are exact matches on the combination:
/// a blank group is its own row; a missing row is an error at posting.
public class BcMaster
{
    public int NextIdValue { get; set; } = 1;
    public List<Account> Accounts { get; set; } = new();
    public List<GroupCode> GenBusGroups { get; set; } = new();
    public List<GroupCode> GenProdGroups { get; set; } = new();
    public List<GroupCode> InvGroups { get; set; } = new();
    public List<GroupCode> VatBusGroups { get; set; } = new();
    public List<GroupCode> VatProdGroups { get; set; } = new();
    public List<ItemCategory> Categories { get; set; } = new();
    public List<Location> Locations { get; set; } = new();
    public List<Item> Items { get; set; } = new();
    public List<ItemTemplate> Templates { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<GeneralSetup> GeneralSetups { get; set; } = new();
    public List<InventorySetup> InventorySetups { get; set; } = new();
    public List<VatSetup> VatSetups { get; set; } = new();
    public List<PartyGroup> CustomerGroups { get; set; } = new();
    public List<PartyGroup> VendorGroups { get; set; } = new();
    public List<BankAccount> BankAccounts { get; set; } = new();
    /// 来源代码 (Source Codes) and 原因代码 (Reason Codes).
    public List<GroupCode> SourceCodes { get; set; } = new();
    public List<GroupCode> ReasonCodes { get; set; } = new();
    public List<ChangeLogEntry> ChangeLog { get; set; } = new();
    public VatSettings Vat { get; set; } = new();
    public CompanyInfo Company { get; set; } = new();
    /// 预扣税 (WHT): groups and posting setup (BC APAC localization style).
    public List<GroupCode> WhtBusGroups { get; set; } = new();
    public List<GroupCode> WhtProdGroups { get; set; } = new();
    public List<WhtSetup> WhtSetups { get; set; } = new();
    /// Odoo's tax configuration (compared with BC's VAT on the 税务 › Odoo 税 pages).
    public OdooConfig Odoo { get; set; } = new();
    public List<GroupCode> VatStatementTemplates { get; set; } = new();
    public List<VatStatementName> VatStatementNames { get; set; } = new();
    public List<VatStatementLine> VatStatementLines { get; set; } = new();
    /// Demo only: the time stamp to use for change log rows while seeding history.
    public DateTime? Clock { get; set; }
    /// Bulk generation: no row per field (one summary row is logged instead).
    [System.Text.Json.Serialization.JsonIgnore] public bool Quiet { get; set; }

    /// Log a changed field (nothing when the value didn't change). Posting entries are never logged.
    public void Log(string table, string record, string field, string? old, string? @new, string type = "修改")
    {
        if (old == @new || Quiet) return;
        if (old == null && type == "修改") type = "新增";
        ChangeLog.Add(new ChangeLogEntry
        {
            No = ChangeLog.Count + 1, Time = Clock ?? DateTime.Now, Table = table, Record = record, Field = field, Old = old, New = @new, Type = type
        });
    }

    public string? Code(int accountId) => accountId == 0 ? null : Acc(accountId)?.Code;

    public int NextId() => NextIdValue++;

    // ---------- lookups ----------
    public Account? Acc(int id) => Accounts.FirstOrDefault(a => a.Id == id);
    public string AccLabel(int id) => Acc(id)?.Label ?? "（未设）";
    public int AccByCode(string code) => Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? throw new ArgumentException($"找不到科目：{code}");
    // Item lookups by id and exact name; rebuilt when the item list grows (items are only ever added).
    Dictionary<int, Item>? _itemById;
    Dictionary<string, Item>? _itemByName;
    int _itemIdxCount = -1;
    void ItemIndex()
    {
        if (_itemIdxCount == Items.Count && _itemById != null) return;
        // Items are only appended: index just the new ones (a shorter list means a new book: start over).
        if (_itemById == null || _itemIdxCount > Items.Count) { _itemById = new(); _itemByName = new(); _itemIdxCount = 0; }
        for (var k = _itemIdxCount; k < Items.Count; k++) { _itemById[Items[k].Id] = Items[k]; _itemByName!.TryAdd(Items[k].Name, Items[k]); }
        _itemIdxCount = Items.Count;
    }
    public Item? ItemById(int id) { ItemIndex(); return _itemById!.GetValueOrDefault(id); }
    public Item? ItemByName(string name) { ItemIndex(); return _itemByName!.GetValueOrDefault(name); }
    public string NextItemNo() => (10001 + Items.Count).ToString();

    /// Items directly in each category, and including everything below it.
    public (Dictionary<string, int> Direct, Dictionary<string, int> Total) CategoryCounts()
    {
        var direct = Items.Where(i => i.Category != null).GroupBy(i => i.Category!).ToDictionary(g => g.Key, g => g.Count());
        var total = new Dictionary<string, int>();
        foreach (var (code, n) in direct)
            foreach (var c in CategoryPath(code)) total[c] = total.GetValueOrDefault(c) + n;
        return (direct, total);
    }

    /// A category and everything under it.
    public HashSet<string> CategoryAndBelow(string code)
    {
        var set = new HashSet<string> { code };
        var added = true;
        while (added)
        {
            added = false;
            foreach (var c in Categories)
                if (c.Parent != null && set.Contains(c.Parent) && set.Add(c.Code)) added = true;
        }
        return set;
    }

    /// Root-to-leaf path of a category ("原材料", "黑色金属", ...).
    public List<string> CategoryPath(string? code)
    {
        var path = new List<string>();
        var guard = 0;
        while (code != null && guard++ < 20)
        {
            path.Insert(0, code);
            code = Categories.FirstOrDefault(c => c.Code == code)?.Parent;
        }
        return path;
    }
    public Contact? ContactById(int id) => Contacts.FirstOrDefault(c => c.Id == id);
    public string LocName(int id) => Locations.FirstOrDefault(l => l.Id == id)?.Name ?? "";
    public VatSetup? Tax(int id) => VatSetups.FirstOrDefault(v => v.Id == id);

    static string B(string s) => s == "" ? "（空）" : s;

    // ---------- posting setup (exact match, no fallback) ----------
    public GeneralSetup GeneralRow(string genBus, string genProd) =>
        GeneralSetups.FirstOrDefault(g => g.GenBus == genBus && g.GenProd == genProd)
        ?? throw new ArgumentException($"缺少一般过账设置：{B(genBus)} × {B(genProd)}");

    Cell GenCell(string bus, string prod, Func<GeneralSetup, int> f, string what)
    {
        var id = f(GeneralRow(bus, prod));
        if (id == 0) throw new ArgumentException($"一般过账设置 {B(bus)} × {B(prod)} 没有填{what}科目");
        return new(id, $"一般过账设置 {B(bus)} × {B(prod)} · {what}");
    }

    public Cell Sales(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.SalesAccountId, "销售");
    public Cell Cogs(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.CogsAccountId, "销售成本");
    public Cell Purchase(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.PurchaseAccountId, "采购");
    public Cell InvAdj(Item i) => GenCell("", i.GenProd, g => g.InvAdjAccountId, "存货调整");

    public Cell Inventory(Item i, int locationId)
    {
        var loc = LocName(locationId);
        var row = InventorySetups.FirstOrDefault(x => x.Location == loc && x.InvGroup == i.InvGroup)
            ?? throw new ArgumentException($"缺少存货过账设置：{B(loc)} × {B(i.InvGroup)}");
        return new(row.InventoryAccountId, $"存货过账设置 {B(loc)} × {B(i.InvGroup)}");
    }

    public VatSetup VatRow(Item i, Contact? c) => VatRow(c?.VatBus ?? "", i.VatProd);

    public VatSetup VatRow(string bus, string prod)
    {
        var v = VatSetups.FirstOrDefault(v => v.VatBus == bus && v.VatProd == prod)
            ?? throw new ArgumentException($"缺少增值税过账设置：{B(bus)} × {B(prod)}");
        if (v.Blocked) throw new ArgumentException($"增值税过账设置 {B(bus)} × {B(prod)} 已冻结");
        return v;
    }

    public Cell Receivables(Contact c)
    {
        var g = CustomerGroups.FirstOrDefault(x => x.Code == c.CustomerGroup) ?? throw new ArgumentException($"{c.Name} 没有客户过账组");
        return new(g.AccountId, $"客户过账组 {g.Code}");
    }

    public Cell Payables(Contact c)
    {
        var g = VendorGroups.FirstOrDefault(x => x.Code == c.VendorGroup) ?? throw new ArgumentException($"{c.Name} 没有供应商过账组");
        return new(g.AccountId, $"供应商过账组 {g.Code}");
    }

    /// Receivables and payables accounts, for "customer / vendor entries".
    public HashSet<int> PartyAccounts() => CustomerGroups.Select(g => g.AccountId).Concat(VendorGroups.Select(g => g.AccountId)).ToHashSet();

    // ---------- category tree ----------
    public List<(ItemCategory Cat, int Depth)> CategoryTree()
    {
        var list = new List<(ItemCategory, int)>();
        void Walk(string? parent, int d)
        {
            foreach (var c in Categories.Where(x => x.Parent == parent).OrderBy(x => x.Code))
            {
                list.Add((c, d));
                Walk(c.Code, d + 1);
            }
        }
        Walk(null, 0);
        return list;
    }

    /// Basic setup: chart of accounts only (setup tables start empty).
    public static BcMaster Basic() => Basic(new()
        {
            ("1002", "银行存款"), ("1122", "应收账款"), ("1401", "材料采购"), ("1403", "原材料"), ("1405", "库存商品"), ("1406", "发出商品（寄售）"),
            ("1901", "待处理财产损溢"), ("2202", "应付账款"), ("2211", "应付职工薪酬"), ("222101", "应交税费—销项税额"), ("222102", "应交税费—进项税额"),
            ("222103", "应交税费—未交增值税"), ("222104", "应交税费—代扣代缴增值税"),
            ("222111", "应交税费—销项税额（Odoo）"), ("222112", "应交税费—进项税额（Odoo）"), ("222114", "应交税费—代扣代缴（Odoo）"),
            ("222115", "应交税费—待转销项税额（Odoo 收付实现制）"),
            ("2241", "其他应付款"), ("4104", "利润分配—未分配利润"),
            ("600101", "存货收入"), ("600102", "存货收入—出口"), ("600103", "钢材销售"), ("600104", "服务收入"),
            ("640101", "存货成本"), ("640103", "钢材成本"), ("6601", "销售费用"), ("6602", "管理费用"),
        }, "工行");

    /// A chart of accounts plus the source codes, reason codes and one bank account every company starts with.
    public static BcMaster Basic(List<(string Code, string Name)> chart, string bank)
    {
        var m = new BcMaster();
        foreach (var (code, name) in chart)
            m.Accounts.Add(new Account { Id = m.NextId(), Code = code, Name = name });
        foreach (var (code, d) in new[]
        {
            ("SALES", "销售"), ("PURCHASES", "采购"), ("GENJNL", "一般日记账"), ("RECURRING", "定期日记账"), ("ADJCOST", "调整成本"),
            ("REVERSAL", "冲销"), ("CLOSEINC", "结转损益"), ("TRANSFER", "调拨"), ("INVTADJ", "库存调整"), ("VATSTMT", "增值税结算"),
        })
            m.SourceCodes.Add(new GroupCode { Code = code, Description = d });
        foreach (var (code, d) in new[] { ("CORRECT", "更正"), ("ACCRUAL", "计提"), ("RETURN", "退货"), ("WRITEOFF", "核销") })
            m.ReasonCodes.Add(new GroupCode { Code = code, Description = d });
        m.BankAccounts.Add(new BankAccount { Code = bank, AccountId = m.AccByCode("1002") });
        return m;
    }
}
