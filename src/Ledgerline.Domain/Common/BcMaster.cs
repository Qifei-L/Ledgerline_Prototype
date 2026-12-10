using System.Text.Json.Serialization;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Per-book / per-currency rounding helper (half away from zero).
/// Uses an AsyncLocal scope instead of a process-wide mutable static so concurrent books never overwrite each other.
public static class Money
{
    static readonly AsyncLocal<int?> _scopedDecimals = new();

    public static int Decimals
    {
        get => _scopedDecimals.Value ?? 2;
        set => _scopedDecimals.Value = Math.Clamp(value, 0, 6);
    }

    public static IDisposable Scope(int decimals)
    {
        var prev = _scopedDecimals.Value;
        _scopedDecimals.Value = Math.Clamp(decimals, 0, 6);
        return new DecimalScope(prev);
    }

    public static decimal Round(decimal v) => Math.Round(v, Decimals, MidpointRounding.AwayFromZero);

    static readonly AsyncLocal<Ledgerline.Domain.BcConfig.VatRoundingType?> _vatType = new();

    /// 增值税舍入方式 (总账设置) for the taxes computed inside the scope; outside one, VAT rounds like any amount.
    public static IDisposable VatScope(Ledgerline.Domain.BcConfig.VatRoundingType t)
    {
        var prev = _vatType.Value;
        _vatType.Value = t;
        return new ActionScope(() => _vatType.Value = prev);
    }

    public static bool VatNearest => (_vatType.Value ?? Ledgerline.Domain.BcConfig.VatRoundingType.Nearest) == Ledgerline.Domain.BcConfig.VatRoundingType.Nearest;

    /// A VAT amount rounded to the current decimals: 四舍五入 (half away from zero), or 向上 / 向下 on the absolute amount.
    public static decimal VatRound(decimal v) =>
        VatNearest ? Round(v) : Ledgerline.Domain.BcConfig.RoundingTypeText.RoundTo(_vatType.Value!.Value, v, 1m / (decimal)Math.Pow(10, Decimals));

    sealed class ActionScope(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
    /// The same rounding to another precision (a book's LCY decimals or a foreign currency's decimals).
    public static decimal Round(decimal v, int decimals) => Math.Round(v, Math.Clamp(decimals, 0, 6), MidpointRounding.AwayFromZero);

    sealed class DecimalScope(int? prev) : IDisposable
    {
        public void Dispose() => _scopedDecimals.Value = prev;
    }
}

/// 公司信息 (Company Information) plus the 总账设置 fields that differ per country.
public class CompanyInfo
{
    public string Code { get; set; } = "DEMO";
    public string Name { get; set; } = L.T("Demo Company (China)");
    /// Two-letter country code.
    public string Country { get; set; } = "CN";
    /// 本位币 (LCY Code).
    public string Currency { get; set; } = "CNY";
    /// 金额小数位: amounts round to this many decimals.
    public int AmountDecimals { get; set; } = 2;
    /// 增值税申报截止日: day of the month after the period.
    public int VatDueDay { get; set; } = 15;
}

/// An account (or VAT setup) with where it came from: which setup table and which row.
public record Cell(int Id, string Source);

[JsonConverter(typeof(CodeEnumJsonConverter<CostingMethod>))]
public enum CostingMethod
{
    [JsonStringEnumMemberName("average"), CodeAlias(""), CodeAliasText("Moving average")] Average,
    [JsonStringEnumMemberName("fifo"), CodeAliasText("First in, first out")] Fifo,
    [JsonStringEnumMemberName("standard"), CodeAliasText("Standard")] Standard,
    [JsonStringEnumMemberName("specific"), CodeAliasText("Specific identification (alias)")] Specific
}

public static class CostingMethodText
{
    public static string Text(this CostingMethod m) => m switch
    {
        CostingMethod.Fifo => L.T("First in, first out (FIFO)"), CostingMethod.Standard => L.T("Standard cost"), CostingMethod.Specific => L.T("Specific identification"),
        _ => L.T("Average cost")
    };
}

/// 类型: only 库存 items keep stock (item ledger, value entries, COGS).
[JsonConverter(typeof(CodeEnumJsonConverter<ItemType>))]
public enum ItemType
{
    [JsonStringEnumMemberName("inventory"), CodeAliasText("Inventory item")] Inventory,
    [JsonStringEnumMemberName("service"), CodeAliasText("Service")] Service,
    [JsonStringEnumMemberName("non-inventory"), CodeAlias("noninventory"), CodeAliasText("Non-inventory item")] NonInventory
}

/// 追踪代码: what each item ledger entry must carry.
[JsonConverter(typeof(CodeEnumJsonConverter<TrackingCode>))]
public enum TrackingCode
{
    [JsonStringEnumMemberName("none"), CodeAliasText("None")] None,
    [JsonStringEnumMemberName("lot"), CodeAliasText("Lot no.")] Lot,
    [JsonStringEnumMemberName("serial"), CodeAliasText("Serial no.")] Serial,
    [JsonStringEnumMemberName("lot-expiry"), CodeAliasText("Lot no. + expiry date")] LotExpiry
}

/// 价格/利润计算: which of price and profit % is derived from the other.
[JsonConverter(typeof(CodeEnumJsonConverter<PriceProfitCalc>))]
public enum PriceProfitCalc
{
    [JsonStringEnumMemberName("profit=price-cost"), CodeAliasText("Profit = price − cost", "Profit = price - cost")] ProfitFromPrice,
    [JsonStringEnumMemberName("price=cost+profit"), CodeAliasText("Price = cost + profit")] PriceFromProfit,
    [JsonStringEnumMemberName("none"), CodeAliasText("Do not calculate")] None
}

public static class ItemEnumText
{
    public static string Text(this TrackingCode t) => t switch
    {
        TrackingCode.Lot => L.T("Lot no."), TrackingCode.Serial => L.T("Serial no."), TrackingCode.LotExpiry => L.T("Lot no. + expiry date"), _ => L.T("None")
    };
    public static bool UsesLot(this TrackingCode t) => t is TrackingCode.Lot or TrackingCode.LotExpiry;

    public static string Text(this ItemType t) => t switch { ItemType.Service => L.T("Service"), ItemType.NonInventory => L.T("Non-inventory item"), _ => L.T("Inventory item") };
    public static string Text(this PriceProfitCalc c) => c switch
    {
        PriceProfitCalc.ProfitFromPrice => L.T("Profit = price − cost"), PriceProfitCalc.PriceFromProfit => L.T("Price = cost + profit"), _ => L.T("Do not calculate")
    };
}

public class Account : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Label => $"{Code} {Name}";
}

/// A posting group / lookup code (一般业务/一般产品/存货/增值税业务/增值税产品过账组、来源代码、原因代码等).
public class GroupCode : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}

/// 商品类别 (Item Category): classification only, hierarchical; it posts nothing.
public class ItemCategory : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int? ParentId { get; set; }
    public string? Parent { get; set; }
}

public class Location : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    // ---------- 常规 (General), as on the BC location card ----------
    public string Name2 { get; set; } = "";
    public string Address { get; set; } = "";
    public string Address2 { get; set; } = "";
    public string City { get; set; } = "";
    public string PostCode { get; set; } = "";
    /// 省/州 (County / State).
    public string County { get; set; } = "";
    /// 国家/地区 (Country/Region Code): one of BcMaster.Countries.
    public string Country { get; set; } = "";
    /// 联系人 (Contact): a name, free text.
    public string Contact { get; set; } = "";
    // ---------- 通信 (Communication) ----------
    public string Phone { get; set; } = "";
    public string Fax { get; set; } = "";
    public string Email { get; set; } = "";
    public string HomePage { get; set; } = "";
}

/// 商品卡片 (Item Card): immutable system Id primary key; No is the user-facing business code.
public class Item : IMasterEntity
{
    public int Id { get; set; }
    /// 编号 (No.): user-editable business code (10001, 10002, ...).
    public string No { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Code { get => No; set => No = value; }
    public string Name { get; set; } = "";
    public string Unit { get; set; } = L.T("Piece");
    public int? CategoryId { get; set; }
    public string? Category { get; set; }
    public CostingMethod Costing { get; set; }
    public string GenProd { get; set; } = "";
    public string InvGroup { get; set; } = "";
    /// Default sales / purchase taxes on this item (immutable Tax.Id list; supports multi-tax e.g. VAT + WHT or compound tax).
    public List<int> SalesTaxIds { get; set; } = new();
    public List<int> PurchaseTaxIds { get; set; } = new();
    public ItemType Type { get; set; }
    // 成本
    public decimal StandardCost { get; set; }
    /// 间接成本 %: a purchase puts this % of its direct cost into inventory as an 间接成本 value entry, against
    /// 一般过账设置 · 已分摊间接费用 (Standard items: into the purchase variance instead).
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
    /// 毛重 / 净重 (kg) and 单位体积 (m³) per base unit: 按重量 / 按体积 item charge assignment reads them (BC: Gross Weight, Net Weight, Unit Volume).
    public decimal GrossWeight { get; set; }
    public decimal NetWeight { get; set; }
    public decimal UnitVolume { get; set; }
    /// 条码 (BC: GTIN): EAN / UPC printed on the goods; blank = none. Unique across items, so a scan finds one item.
    public string Barcode { get; set; } = "";
}

/// 商品附加费 (Item Charge): freight, insurance, customs duty ... added to the cost of items already received.
/// Its general product posting group picks the purchase / direct cost applied accounts, its VAT product posting group the VAT.
public class ItemCharge : IMasterEntity
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Code { get => No; set => No = value; }
    public string Description { get; set; } = "";
    public string GenProd { get; set; } = "";
    public List<int> TaxIds { get; set; } = new();
}

/// 平均成本计算类型 (BC: Average Cost Calc. Type): per (Item, Location) by default, or company-wide per Item.
[JsonConverter(typeof(CodeEnumJsonConverter<AverageCostCalcType>))]
public enum AverageCostCalcType
{
    [JsonStringEnumMemberName("item-location"), CodeAlias("item_location", "itemlocation", "location"), CodeAliasText("By warehouse")] ItemLocation,
    [JsonStringEnumMemberName("item"), CodeAlias("company"), CodeAliasText("Whole company")] Item
}

/// 存货设置 (Inventory Setup), the fields this prototype uses.
public class InventorySettings
{
    /// 预期成本过账到总账 (Expected Cost Posting to G/L): receipts/shipments not yet invoiced post their expected cost to the interim accounts.
    public bool ExpectedCostPostingToGl { get; set; }
    /// 默认仓库 Id: required when a document omits an explicit warehouse; 0 = none (throws explicit validation error, never silently picks first location).
    public int DefaultLocationId { get; set; }
    /// 平均成本核算维度: 默认按商品+仓库独立核算，防止跨仓串池拉偏单位成本.
    public AverageCostCalcType AverageCostCalcType { get; set; } = AverageCostCalcType.ItemLocation;
    /// 必须指定仓库 (Location Mandatory): every stock line names its warehouse; the default warehouse is not used.
    public bool LocationMandatory { get; set; }
    /// 禁止负库存 (Prevent Negative Inventory): an outbound line can't take an item's stock at a warehouse below 0.
    public bool PreventNegativeInventory { get; set; }
    /// 默认成本核算方法 (Default Costing Method): for a new item that doesn't say.
    public CostingMethod DefaultCostingMethod { get; set; } = CostingMethod.Average;
    /// 有变体必须选变体 (Variant Mandatory if Exists).
    public bool VariantMandatoryIfExists { get; set; }
    /// 调拨步数: 1 = 调拨单直接过账（调出 → 调入）；2 = 先发货到在途仓库，再收货（BC: Transfer Order with In-Transit Code）.
    public int TransferSteps { get; set; } = 1;
    /// 在途仓库 Id for two-step transfers; 0 = none chosen.
    public int InTransitLocationId { get; set; }
}

/// 商品模板 (Item Template): pre-fills a new item's fields.
public class ItemTemplate : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public int? CategoryId { get; set; }
    public string? Category { get; set; }
    public CostingMethod Costing { get; set; }
    public string GenProd { get; set; } = "";
    public string InvGroup { get; set; } = "";
    public List<int> SalesTaxIds { get; set; } = new();
    public List<int> PurchaseTaxIds { get; set; } = new();
}

/// 客户 / 供应商卡片: immutable system Id primary key; Code is the user-editable business code.
public class Contact : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsCustomer { get; set; }
    public bool IsVendor { get; set; }
    public string GenBus { get; set; } = "";
    /// 税务映射规则 (Fiscal Position): null = standard domestic taxes on item; set for export, foreign vendor, individual, customs, etc.
    public int? FiscalPositionId { get; set; }
    public string? CustomerGroup { get; set; }
    public string? VendorGroup { get; set; }

    /// 过账用的一份副本：换上单据上改的一般业务过账组、客户（sales）/ 供应商过账组；卡片本身不变。null = 用卡片上的。
    public Contact WithPostingGroups(string? genBus, string? partyGroup, bool sales)
    {
        var c = (Contact)MemberwiseClone();
        if (genBus != null) c.GenBus = genBus;
        if (partyGroup != null) { if (sales) c.CustomerGroup = partyGroup; else c.VendorGroup = partyGroup; }
        return c;
    }
    /// 增值税登记号 (纳税人识别号).
    public string VatRegNo { get; set; } = "";
    /// 国家 (two-letter code).
    public string Country { get; set; } = "";
    /// 币种 (Currency Code): blank = LCY. Documents for this customer / vendor default to it.
    public string Currency { get; set; } = "";
    /// 付款条件代码 (Payment Terms Code): due date, payment discount date and %.
    public string PaymentTerms { get; set; } = "";
    /// 催款条件代码 (Reminder Terms Code) and 财务费用条件代码 (Fin. Charge Terms Code); customers only.
    public string ReminderTerms { get; set; } = "";
    public string FinChargeTerms { get; set; } = "";
    /// 信用额度 (LCY) (Credit Limit (LCY)): shown on the card; 0 = no limit. Nothing is blocked by it (no internal control).
    public decimal CreditLimit { get; set; }
    /// 核销方法 (Application Method): false = 手动 (Manual), true = 核销到最早 (Apply to Oldest).
    public bool ApplyToOldest { get; set; }
    // ---------- the rest of the card (stored and shown; posting does not read them yet) ----------
    public string Name2 { get; set; } = "";
    /// 搜索名称 (Search Name): blank = the name.
    public string SearchName { get; set; } = "";
    public string Address { get; set; } = "";
    public string Address2 { get; set; } = "";
    public string City { get; set; } = "";
    public string PostCode { get; set; } = "";
    /// 省/州 (County / State).
    public string County { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string Email { get; set; } = "";
    public string Fax { get; set; } = "";
    public string HomePage { get; set; } = "";
    /// 语言代码 (Language Code) and 格式区域 (Format Region, e.g. zh-CN): the language and number / date format of printed documents.
    public string Language { get; set; } = "";
    public string FormatRegion { get; set; } = "";
    /// 主要联系人编号 (Primary Contact No.): one of People.
    public string PrimaryContactNo { get; set; } = "";
    /// EORI 号 (Economic Operators Registration and Identification) and GLN (Global Location Number).
    public string Eori { get; set; } = "";
    public string Gln { get; set; } = "";
    /// 隐私冻结 (Privacy Blocked).
    public bool PrivacyBlocked { get; set; }
    /// 上次修改日期 (Last Date Modified).
    public DateTime? LastModified { get; set; }
    /// 客户卡片 / 供应商卡片 fields of each side.
    public PartySide Cust { get; set; } = new();
    public PartySide Vend { get; set; } = new();
    /// 联系人 (contact persons) and the value posting rules of the default dimensions.
    public List<PartyPerson> People { get; set; } = new();
    public List<PartyDimRule> DimRules { get; set; } = new();
}

/// 一般过账设置 row: gen. bus × gen. prod → sales, COGS, purchase, inventory adjustment.
public class GeneralSetup
{
    public int Id { get; set; }
    public string GenBus { get; set; } = "";
    public string GenProd { get; set; } = "";
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int PurchaseAccountId { get; set; }
    public int InvAdjAccountId { get; set; }
    /// 直接成本应用科目 (Direct Cost Applied Account): the other side of the inventory debit for item charges.
    public int DirectCostAppliedAccountId { get; set; }
    /// 已分摊间接费用科目 (Overhead Applied Account): the credit side of the indirect cost (商品「间接成本 %」) put into
    /// inventory on a purchase; set against the real overhead expenses at period end by the accountant.
    public int OverheadAppliedAccountId { get; set; }
    /// 存货应计科目（暂估）(Invt. Accrual Acc. (Interim)): the credit side of a receipt's expected cost.
    public int InvtAccrualInterimAccountId { get; set; }
    /// 销售成本科目（暂估）(COGS Account (Interim)): expected cost side for uninvoiced sales shipments.
    public int CogsInterimAccountId { get; set; }
    /// 采购价格差异科目 (Purchase Variance Account): standard cost inbound purchase variance.
    public int PurchaseVarianceAccountId { get; set; }
    /// 存货/重估差异科目 (Inventory Variance Account): revaluation and standard cost adjustment variance.
    public int InventoryVarianceAccountId { get; set; }
    /// 生产成本差异科目 (Manufacturing Variance Account): production order standard vs actual variance.
    public int MfgVarianceAccountId { get; set; }
}

/// 存货过账设置 row: location × inventory posting group → inventory account.
public class InventorySetup
{
    public int Id { get; set; }
    public int LocationId { get; set; }
    public string Location { get; set; } = "";
    public string InvGroup { get; set; } = "";
    public int InventoryAccountId { get; set; }
    /// 存货科目（暂估）(Inventory Account (Interim)): the debit side of a receipt's expected cost.
    public int InterimAccountId { get; set; }
}

/// 模块 a book can turn off. 总账、税务、应收应付、银行 are the core and always on.
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum BookModule { Trade, Inventory, Manufacturing, Service, Warehouse, FixedAssets, Projects, Approvals, BankRec }

public static class BookModuleText
{
    public static string Text(this BookModule m) => m switch
    {
        BookModule.Trade => L.T("Sales and purchases"), BookModule.Inventory => L.T("Inventory"), BookModule.Manufacturing => L.T("Manufacturing"), BookModule.Service => L.T("Service"),
        BookModule.Warehouse => L.T("Warehousing"), BookModule.FixedAssets => L.T("Fixed assets"), BookModule.Projects => L.T("Project"), BookModule.BankRec => L.T("Bank reconciliation"),
        _ => L.T("Approvals")
    };

    public static BookModule Parse(string s)
    {
        foreach (var m in Enum.GetValues<BookModule>())
            if (m.ToString().Equals(s.Trim(), StringComparison.OrdinalIgnoreCase) || m.Text() == s.Trim()) return m;
        throw new ArgumentException(L.T("No such module: {0} (available: {1})", s, string.Join(" / ", Enum.GetValues<BookModule>().Select(x => x.Text()))));
    }
}

/// 用户过账时间登记 (BC User Time Register): per user and day, the first and last posting time and how many documents posted.
public class TimeRegisterEntry
{
    public string User { get; set; } = "";
    public DateTime Date { get; set; }
    public DateTime FirstAt { get; set; }
    public DateTime LastAt { get; set; }
    public int Postings { get; set; }
    /// Minutes between the first and the last posting of the day.
    public int Minutes => (int)(LastAt - FirstAt).TotalMinutes;
}

/// 总账设置里的增值税字段.
public class VatSettings
{
    /// 增值税舍入: always to 0.01, half away from zero (Money.Round); shown, not configurable.
    public string Rounding => L.T("0.01, round half away from zero");
    /// 最大增值税差额: how far a user may change a calculated VAT amount. This prototype doesn't let anyone change it.
    public decimal MaxVatDifference { get; set; }
    /// 使用增值税日期: documents may carry a VAT date different from the posting date.
    public bool UseVatDate { get; set; }
    /// 增值税结算科目: the net VAT payable / receivable after settlement.
    public int SettlementAccountId { get; set; }
}

/// 增值税报表模板 / 名称 / 行 (VAT Statement Template, Name, Line).
public enum VatStmtLineType { AccountTotaling, VatEntryTotaling, RowTotaling, Description, TagTotaling, Formula, CarryForward }
public enum VatAmountType { Base, Amount, NonDeductible }

public static class VatStmtText
{
    public static string Text(this VatStmtLineType t) => t switch
    {
        VatStmtLineType.AccountTotaling => L.T("Account totaling"), VatStmtLineType.VatEntryTotaling => L.T("VAT entry totaling"),
        VatStmtLineType.RowTotaling => L.T("Row totaling"), VatStmtLineType.TagTotaling => L.T("Tag totaling"), VatStmtLineType.Formula => L.T("Formula"),
        VatStmtLineType.CarryForward => L.T("Carry forward"), _ => L.T("Description")
    };
    public static string Text(this VatAmountType t) => t switch { VatAmountType.Base => L.T("Tax base"), VatAmountType.NonDeductible => L.T("Non-deductible tax amount"), _ => L.T("Tax amount") };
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
    /// 税务分录汇总: 过账类型 (销售 / 采购), 税码筛选 (e.g. VAT13|VAT13C, blank = any), 金额类型.
    public VatEntryType? PostingType { get; set; }
    public string TaxCodes { get; set; } = "";
    public VatAmountType AmountType { get; set; } = VatAmountType.Amount;
    /// 行合计: row filter (50|60|70, 10..40).
    public string RowTotaling { get; set; } = "";
    /// 标签汇总: tag filter (4|5): adds up the VAT entries (and WHT entries) carrying one of the tags.
    public string Tags { get; set; } = "";
    /// 公式: rows in brackets, numbers, + − × ÷, parentheses, max(a, b), min(a, b): "max(0, [50] - [70])", "[10] * 0.01".
    public string Formula { get; set; } = "";
    /// 上期结转: the amount of this box on the previous period's submitted return (e.g. excess credit carried forward).
    public string CarryBox { get; set; } = "";
    /// 按相反符号计算: entries carry the G/L sign (sales VAT is negative); flip it to show a positive amount.
    public bool CalcOpposite { get; set; }
    /// 打印: show the line on the statement.
    public bool Print { get; set; } = true;
    /// 栏号: the box on the VAT return this line fills.
    public string BoxNo { get; set; } = "";
}

/// 客户过账组 / 供应商过账组: the receivables or payables account, and the accounts applications, reminders and
/// finance charge memos post to (BC: 付款折扣借方/贷方科目, 付款容差借方/贷方科目, 利息科目, 附加费科目).
public class PartyGroup : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 备选组 (BC: Alt. Customer / Vendor Posting Groups): the groups a document of a party in this group may switch to; any
    /// number, other groups of the same kind. Empty = a document keeps the card's group.
    public List<string> Alternatives { get; set; } = new();
    public int AccountId { get; set; }
    public int PmtDiscDebitAccId { get; set; }
    public int PmtDiscCreditAccId { get; set; }
    public int PmtTolDebitAccId { get; set; }
    public int PmtTolCreditAccId { get; set; }
    public int InterestAccId { get; set; }
    public int AddFeeAccId { get; set; }
    /// 发票舍入科目 (Invoice Rounding Account): the difference when a sales document's total is rounded (Sales Setup 发票舍入).
    public int InvRoundingAccId { get; set; }
}

/// 变更日志 row: one changed field of master data or setup, or one change of a draft document. Rows are only ever added.
public class ChangeLogEntry
{
    public int No { get; set; }
    /// 账本时钟上的时间（账套时区；演示数据生成时是补的历史时间）。实际发生的时刻看 AtUtc。
    public DateTime Time { get; set; }
    /// 实际发生的时刻（UTC）；早先的行没有。
    public DateTime? AtUtc { get; set; }
    /// 操作人：用户号和当时的名称；早先的行没有（页面显示「—」）。
    public int? UserId { get; set; }
    public string User { get; set; } = "";
    /// 从哪条路进来；早先的行没有。
    public ActorChannel? Channel { get; set; }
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
public partial class BcMaster
{
    public int NextIdValue { get; set; } = 1;
    public List<Account> Accounts { get; set; } = new();
    public List<GroupCode> GenBusGroups { get; set; } = new();
    public List<GroupCode> GenProdGroups { get; set; } = new();
    public List<GroupCode> InvGroups { get; set; } = new();
    public List<ItemCategory> Categories { get; set; } = new();
    public List<Location> Locations { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IItemTable Items { get; set; } = new Ledgerline.Domain.Tables.MemItemTable();
    /// 商品附加费 (Item Charges) and 存货设置 (Inventory Setup).
    public List<ItemCharge> ItemCharges { get; set; } = new();
    public InventorySettings InvSetup { get; set; } = new();
    public List<ItemTemplate> Templates { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IContactTable Contacts { get; set; } = new Ledgerline.Domain.Tables.MemContactTable();
    public List<GeneralSetup> GeneralSetups { get; set; } = new();
    public List<InventorySetup> InventorySetups { get; set; } = new();
    /// 纯配置化税种主数据 (Taxes) 与 税务映射规则 (Fiscal Positions).
    public List<Tax> Taxes { get; set; } = new();
    public List<FiscalPosition> FiscalPositions { get; set; } = new();
    public List<PartyGroup> CustomerGroups { get; set; } = new();
    public List<PartyGroup> VendorGroups { get; set; } = new();
    public List<BankAccount> BankAccounts { get; set; } = new();
    /// 银行账户过账组 (Bank Account Posting Groups): bank account → G/L account.
    public List<PartyGroup> BankGroups { get; set; } = new();
    /// 币种 (Currencies) and 货币汇率 (Currency Exchange Rates).
    public List<Currency> Currencies { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IExchRateTable ExchRates { get; set; } = new Ledgerline.Domain.Tables.MemExchRateTable();
    /// 付款条件 (Payment Terms), 催款条件 (Reminder Terms), 财务费用条件 (Finance Charge Terms).
    public List<PaymentTerms> PaymentTermsList { get; set; } = new();
    public List<ReminderTerms> ReminderTermsList { get; set; } = new();
    public List<FinChargeTerms> FinChargeTermsList { get; set; } = new();
    /// 总账设置 · 付款容差 % / 最大付款容差金额 (Payment Tolerance %, Max. Payment Tolerance Amount); 0 = none.
    public decimal PaymentTolerancePct { get; set; }
    public decimal MaxPaymentTolerance { get; set; }
    /// 来源代码 (Source Codes) and 原因代码 (Reason Codes).
    public List<GroupCode> SourceCodes { get; set; } = new();
    public List<GroupCode> ReasonCodes { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IChangeLogTable ChangeLog { get; set; } = new Ledgerline.Domain.Tables.MemChangeLogTable();
    /// 总账设置 / 销售与应收设置 / 采购与应付设置 (BC 表 98 / 311 / 312): the book's switches, written by the template when the book is made.
    public Ledgerline.Domain.BcConfig.GlSetup GlSetup { get; set; } = new();
    public Ledgerline.Domain.BcConfig.SalesReceivablesSetup SalesSetup { get; set; } = new();
    public Ledgerline.Domain.BcConfig.PurchasesPayablesSetup PurchaseSetup { get; set; } = new();
    /// 用户过账时间登记 (User Time Register), kept when 总账设置 or the user's setup turns 登记时间 on.
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.ITimeRegisterTable TimeRegister { get; set; } = new Ledgerline.Domain.Tables.MemTimeRegisterTable();
    /// The setups above have been written for this book (when it was made, or once for a book made before they lived here).
    public bool SetupsWritten { get; set; }
    /// 模块开关: the modules turned off in this book (none listed = all on). Their documents don't post and their API refuses.
    public List<BookModule> ModulesOff { get; set; } = new();
    public bool ModuleOn(BookModule m) => !ModulesOff.Contains(m);

    /// Refuses when the module is off.
    public void RequireModule(BookModule m)
    {
        if (!ModuleOn(m)) throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Module \"{0}\" is not enabled in this book (turn it on under Settings · Module switches)", m.Text()));
    }

    /// Turn a module on or off.
    public void SetModule(BookModule m, bool on)
    {
        if (ModuleOn(m) == on) return;
        Log(L.T("Module switches"), m.Text(), L.T("Enabled"), on ? L.T("No") : L.T("Yes"), on ? L.T("Yes") : L.T("No"));
        if (on) ModulesOff.Remove(m); else ModulesOff.Add(m);
    }

    /// The setup values that follow the book itself, written once: invoice rounding to the amount decimals, and unrealized VAT
    /// allowed when a VAT code is recognised later than the invoice. Everything else keeps BC's default until the template sets it.
    public void WriteSetupDefaults()
    {
        if (SetupsWritten) return;
        GlSetup.InvoiceRoundingPrecision = 1m / (decimal)Math.Pow(10, Math.Clamp(Company.AmountDecimals, 0, 6));
        GlSetup.UnrealizedVatEnabled = Taxes.Any(t => t.Category == TaxCategory.Vat && t.Trigger != TaxTrigger.Invoice);
        SetupsWritten = true;
    }
    public VatSettings Vat { get; set; } = new();
    public CompanyInfo Company { get; set; } = new();
    public List<GroupCode> VatStatementTemplates { get; set; } = new();
    public List<VatStatementName> VatStatementNames { get; set; } = new();
    public List<VatStatementLine> VatStatementLines { get; set; } = new();
    /// Lookup tables of the customer / vendor cards (starter data per company).
    public List<Salesperson> Salespeople { get; set; } = new();
    public List<PaymentMethod> PaymentMethods { get; set; } = new();
    public List<GroupCode> ShipmentMethods { get; set; } = new();
    public List<ShippingAgent> ShippingAgents { get; set; } = new();
    public List<GroupCode> CustomerPriceGroups { get; set; } = new();
    public List<GroupCode> CustomerDiscGroups { get; set; } = new();
    public List<GroupCode> ResponsibilityCenters { get; set; } = new();
    public List<GroupCode> Languages { get; set; } = new();
    public List<GroupCode> Countries { get; set; } = new();
    public List<GroupCode> ServiceZones { get; set; } = new();
    public List<GroupCode> DocSendingProfiles { get; set; } = new();
    public List<GroupCode> BaseCalendars { get; set; } = new();
    /// 财务报表 (Financial Reports): row definitions, column definitions and the reports that pair them.
    public List<FrRowDef> FinRowDefs { get; set; } = new();
    public List<FrColDef> FinColDefs { get; set; } = new();
    public List<FinancialReport> FinReports { get; set; } = new();
    /// Demo only: the time stamp to use for change log rows while seeding history.
    public DateTime? Clock { get; set; }
    /// 这次写入是谁在做：入口在写入期间设上，写完拿走（不存进账本）。没有时记录上的操作人留空。
    [System.Text.Json.Serialization.JsonIgnore] public BookActor? Actor { get; set; }
    /// Bulk generation: no row per field (one summary row is logged instead).
    [System.Text.Json.Serialization.JsonIgnore] public bool Quiet { get; set; }

    /// Log a changed field (nothing when the value didn't change). Posting entries are never logged.
    public void Log(string table, string record, string field, string? old, string? @new, string? type = null)
    {
        if (old == @new || Quiet) return;
        type ??= L.T("Changed");
        if (old == null && L.Norm(type) == "Changed") type = L.T("Created");
        AppendChange(table, record, field, old, @new, type);
    }

    /// 变更日志只追加：加一行，盖上时间和操作人（入口交来的 Actor）。不提供改行、删行的方法。
    public void AppendChange(string table, string record, string field, string? old, string? @new, string type)
    {
        ChangeLog.Add(new ChangeLogEntry
        {
            No = ChangeLog.NextNo(), Time = Clock ?? DateTime.UtcNow, AtUtc = DateTime.UtcNow,
            UserId = Actor?.UserId, User = Actor?.Name ?? "", Channel = Actor?.Channel,
            Table = table, Record = record, Field = field, Old = old, New = @new, Type = type
        });
    }

    public string? Code(int accountId) => accountId == 0 ? null : Acc(accountId)?.Code;

    public int NextId() => NextIdValue++;

    /// 重置账本（M 换成新的起始数据）时：旧 M 里的数据库表对象（直连模式）保留，内容换成新 M 的起始数据行；内存表照旧用新的。
    public void KeepDbTables(BcMaster? old)
    {
        if (old == null) return;
        foreach (var p in typeof(BcMaster).GetProperties())
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0) continue;
            if (p.GetValue(old) is Ledgerline.Domain.Tables.IDbBacked and Ledgerline.Domain.Tables.IRowReplace db
                && p.GetValue(this) is Ledgerline.Domain.Tables.IRowScan fresh)
            {
                db.ReplaceRows(fresh.ScanRows().ToList());
                p.SetValue(this, db);
            }
        }
    }

    // ---------- lookups ----------
    public Account? Acc(int id) => Accounts.FirstOrDefault(a => a.Id == id);
    public string AccLabel(int id) => Acc(id)?.Label ?? L.T("(not set)");
    public int AccByCode(string code) => Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? throw new ArgumentException(L.T("Account not found: {0}", code));
    // Item lookups by id and exact name live in the item table (cached there).
    public Item? ItemById(int id) => Items.ById(id);
    public Item? ItemByName(string name) => Items.ByName(name);
    /// After an item is removed or renamed: the lookups start over.
    public void ItemsChanged() => Items.Changed();
    /// Next free item no.: one past the highest numeric no. (10001 for the first), so a deleted item's no. is never reused.
    public string NextItemNo() => Items.NextNo();

    /// Items directly in each category, and including everything below it.
    public (Dictionary<string, int> Direct, Dictionary<string, int> Total) CategoryCounts()
    {
        var direct = Items.ScanAll().Where(i => i.Category != null).GroupBy(i => i.Category!).ToDictionary(g => g.Key, g => g.Count());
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
    public Contact? ContactById(int id) => Contacts.ById(id);

    /// 过账一张单据时用的往来方：卡片，换上单据上改的过账组（GlDoc.GenBus / PartyGroup；没改 = 卡片本身）。
    public Contact? PostingContact(GlDoc d)
    {
        var c = ContactById(d.ContactId);
        if (c == null || d.GenBus == null && d.PartyGroup == null) return c;
        var sales = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote or GlKind.SalesShipment or GlKind.SalesReturnReceipt
            || GlBook.IsCustomerBill(d);
        return c.WithPostingGroups(d.GenBus, d.PartyGroup, sales);
    }
    public Location? LocationById(int id) => Locations.FirstOrDefault(l => l.Id == id);
    public string LocName(int id) => LocationById(id)?.Name ?? "";
    public BankAccount? BankById(int id) => BankAccounts.FirstOrDefault(b => b.Id == id);
    public ItemCategory? CategoryById(int id) => Categories.FirstOrDefault(c => c.Id == id);
    public Currency? CurrencyById(int id) => Currencies.FirstOrDefault(c => c.Id == id);

    // Strongly-typed ID lookups (compile-time prevention of mixing AccountId / ItemId / LocationId / ContactId / TaxId)
    public Account? Acc(AccountId id) => Acc(id.Value);
    public Item? Item(ItemId id) => ItemById(id.Value);
    public Contact? Contact(ContactId id) => ContactById(id.Value);
    public Location? Location(LocationId id) => LocationById(id.Value);
    public Tax? Tax(TaxId id) => Tax(id.Value);
    public FiscalPosition? FiscalPosition(FiscalPositionId id) => FiscalPositionById(id.IsNone ? null : id.Value);
    public BankAccount? Bank(BankAccountId id) => BankById(id.Value);

    /// Strict warehouse resolution: explicit location code/name, or configured DefaultLocationId; NEVER silently picks Locations.FirstOrDefault().
    public LocationId RequireLocationId(string? locationNameOrCode, string context)
    {
        if (!string.IsNullOrWhiteSpace(locationNameOrCode))
        {
            var key = locationNameOrCode.Trim();
            var found = Locations.FirstOrDefault(l =>
                    l.Name.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                    l.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? Locations.FirstOrDefault(l => l.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
                ?? throw new Ledgerline.Domain.Platform.NotFoundDomainException(L.T("Warehouse not found: {0}", key));
            return LocationId.From(found.Id);
        }
        if (InvSetup.LocationMandatory)
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Inventory setup requires a warehouse: specify one ({0})", context));
        if (InvSetup.DefaultLocationId != 0 && LocationById(InvSetup.DefaultLocationId) != null)
            return LocationId.From(InvSetup.DefaultLocationId);
        if (SingleLocationId != 0) return LocationId.From(SingleLocationId);
        throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("No warehouse specified and the book's inventory setup has no default warehouse ({0})", context));
    }

    /// The warehouse a new document starts with: the default one (or the only one, when 多仓库 is off),
    /// unless 存货设置 says 必须指定仓库 (then none).
    public int DefaultLocationForNew => InvSetup.LocationMandatory ? 0 : InvSetup.DefaultLocationId != 0 ? InvSetup.DefaultLocationId : SingleLocationId;
    public Tax? Tax(int id) => Taxes.FirstOrDefault(t => t.Id == id);
    public Tax TaxByCode(string code) => Taxes.FirstOrDefault(t => t.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException(L.T("Tax not found: {0}", code));
    public FiscalPosition? FiscalPositionById(int? id) => id is int i ? FiscalPositions.FirstOrDefault(f => f.Id == i) : null;
    public FiscalPosition FiscalPositionByCode(string code) => FiscalPositions.FirstOrDefault(f => f.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException(L.T("Tax mapping rule not found: {0}", code));
    public string TaxLabels(IEnumerable<int> ids) => string.Join(", ", ids.Select(Tax).Where(t => t != null).Select(t => t!.Code));

    /// Resolve effective taxes for an item/charge and contact (applying the contact's FiscalPosition if any).
    public List<Tax> ResolveTaxes(IEnumerable<int> defaultTaxIds, Contact? contact, TaxUse use)
    {
        var baseTaxes = defaultTaxIds.Select(Tax).Where(t => t != null).Cast<Tax>().ToList();
        var fp = FiscalPositionById(contact?.FiscalPositionId);
        var mapped = fp != null ? fp.MapTaxes(baseTaxes, this) : baseTaxes;
        var filtered = mapped.Where(t => t.Scope == TaxScope.Both || (use == TaxUse.Sale ? t.Scope == TaxScope.Sale : t.Scope == TaxScope.Purchase)).ToList();
        foreach (var t in filtered)
            if (t.Blocked) throw new ArgumentException(L.T("Tax {0} is frozen", t.Code));
        return filtered;
    }

    /// Guarantee every master record has a unique non-zero system Id and keep NextIdValue strictly above all existing Ids.
    public void EnsureIds()
    {
        IEnumerable<IMasterEntity> AllMasters() =>
            Accounts.Cast<IMasterEntity>()
                .Concat(GenBusGroups).Concat(GenProdGroups).Concat(InvGroups)
                .Concat(Taxes).Concat(FiscalPositions)
                .Concat(Categories).Concat(Locations).Concat(Items.ScanAll()).Concat(ItemCharges).Concat(Templates).Concat(Contacts.ScanAll())
                .Concat(CustomerGroups).Concat(VendorGroups).Concat(BankAccounts).Concat(BankGroups)
                .Concat(Currencies).Concat(PaymentTermsList).Concat(ReminderTermsList).Concat(FinChargeTermsList)
                .Concat(SourceCodes).Concat(ReasonCodes).Concat(VatStatementTemplates)
                .Concat(Salespeople).Concat(PaymentMethods).Concat(ShipmentMethods).Concat(ShippingAgents)
                .Concat(CustomerPriceGroups).Concat(CustomerDiscGroups).Concat(ResponsibilityCenters).Concat(Languages)
                .Concat(Countries).Concat(ServiceZones).Concat(DocSendingProfiles).Concat(BaseCalendars);

        var max = Math.Max(NextIdValue - 1, 0);
        foreach (var e in AllMasters()) if (e.Id > max) max = e.Id;
        foreach (var s in GeneralSetups) if (s.Id > max) max = s.Id;
        foreach (var s in InventorySetups) if (s.Id > max) max = s.Id;
        if (NextIdValue <= max) NextIdValue = max + 1;

        foreach (var e in AllMasters()) if (e.Id == 0) e.Id = NextId();
        foreach (var s in GeneralSetups) if (s.Id == 0) s.Id = NextId();
        foreach (var s in InventorySetups)
        {
            if (s.Id == 0) s.Id = NextId();
            if (s.LocationId == 0 && s.Location != "") s.LocationId = Locations.FirstOrDefault(l => l.Name == s.Location || l.Code == s.Location)?.Id ?? 0;
        }
        foreach (var l in Locations) if (l.Code == "") l.Code = l.Name;
        foreach (var c in Contacts.ScanAll()) if (c.Code == "") c.Code = c.Cust.No != "" ? c.Cust.No : c.Vend.No != "" ? c.Vend.No : $"P{c.Id:00000}";
        foreach (var cat in Categories) if (cat.ParentId == null && cat.Parent != null) cat.ParentId = Categories.FirstOrDefault(x => x.Code == cat.Parent)?.Id;
        foreach (var it in Items.ScanAll()) if (it.CategoryId == null && it.Category != null) it.CategoryId = Categories.FirstOrDefault(x => x.Code == it.Category)?.Id;
        foreach (var t in Templates) if (t.CategoryId == null && t.Category != null) t.CategoryId = Categories.FirstOrDefault(x => x.Code == t.Category)?.Id;
        foreach (var b in BankAccounts)
        {
            if (b.PostingGroupId == 0 && b.PostingGroup != "") b.PostingGroupId = BankGroups.FirstOrDefault(g => g.Code == b.PostingGroup)?.Id ?? 0;
            if (b.CurrencyId == null && b.Currency != "") b.CurrencyId = Currencies.FirstOrDefault(c => c.Code == b.Currency)?.Id;
        }
        foreach (var r in ExchRates.ScanAll()) if (r.CurrencyId == 0 && r.Currency != "") r.CurrencyId = Currencies.FirstOrDefault(c => c.Code == r.Currency)?.Id ?? 0;
    }

    static string B(string s) => s == "" ? L.T("(empty)") : s;

    // ---------- posting setup (exact match, no fallback) ----------
    public GeneralSetup GeneralRow(string genBus, string genProd) =>
        GeneralSetups.FirstOrDefault(g => g.GenBus == genBus && g.GenProd == genProd)
        ?? throw new ArgumentException(L.T("General posting setup missing: {0} × {1}", B(genBus), B(genProd)));

    Cell GenCell(string bus, string prod, Func<GeneralSetup, int> f, string what)
    {
        var id = f(GeneralRow(bus, prod));
        if (id == 0) throw new ArgumentException(L.T("General posting setup {0} × {1} has no {2} account", B(bus), B(prod), what));
        return new(id, L.T("General posting setup {0} × {1} · {2}", B(bus), B(prod), what));
    }

    public Cell Sales(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.SalesAccountId, L.T("Sales"));
    public Cell Cogs(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.CogsAccountId, L.T("Cost of sales"));
    public Cell Purchase(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.PurchaseAccountId, L.T("Purchases"));
    public Cell InvAdj(Item i) => GenCell("", i.GenProd, g => g.InvAdjAccountId, L.T("Inventory adjustment"));
    public Cell DirectCostApplied(string genBus, string genProd) => GenCell(genBus, genProd, g => g.DirectCostAppliedAccountId, L.T("Direct cost applied"));
    public Cell OverheadApplied(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.OverheadAppliedAccountId, L.T("Overhead applied"));
    public Cell InvtAccrualInterim(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.InvtAccrualInterimAccountId, L.T("Inventory accrual (provisional)"));

    /// Expected COGS interim account for uninvoiced sales shipments (uses CogsInterimAccountId, else falls back to 1406 / CogsAccountId).
    public Cell CogsInterim(Item i, Contact? c)
    {
        var row = GeneralRow(c?.GenBus ?? "", i.GenProd);
        if (row.CogsInterimAccountId != 0)
            return new(row.CogsInterimAccountId, L.T("General posting setup {0} × {1} · Goods shipped / cost to be carried forward (provisional)", B(row.GenBus), B(row.GenProd)));
        var shippedAcc = Accounts.FirstOrDefault(a => a.Code == "1406");
        if (shippedAcc != null)
            return new(shippedAcc.Id, L.T("Goods shipped account 1406 (provisional cost of sales)"));
        if (row.CogsAccountId != 0)
            return new(row.CogsAccountId, L.T("General posting setup {0} × {1} · Cost of sales (provisional)", B(row.GenBus), B(row.GenProd)));
        throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("General posting setup {0} × {1} has no cost of sales (provisional) account", B(row.GenBus), B(row.GenProd)));
    }

    /// Standard cost purchase price variance account (PurchaseVariance -> InventoryVariance -> InvAdj -> Cogs).
    public Cell PurchaseVariance(Item i, Contact? c)
    {
        var row = GeneralSetups.FirstOrDefault(g => g.GenBus == (c?.GenBus ?? "") && g.GenProd == i.GenProd);
        if (row is { PurchaseVarianceAccountId: not 0 })
            return new(row.PurchaseVarianceAccountId, L.T("General posting setup {0} × {1} · Purchase price variance", B(row.GenBus), B(row.GenProd)));
        if (row is { InventoryVarianceAccountId: not 0 })
            return new(row.InventoryVarianceAccountId, L.T("General posting setup {0} × {1} · Inventory variance", B(row.GenBus), B(row.GenProd)));
        var blankRow = GeneralSetups.FirstOrDefault(g => g.GenBus == "" && g.GenProd == i.GenProd);
        if (blankRow is { InventoryVarianceAccountId: not 0 })
            return new(blankRow.InventoryVarianceAccountId, L.T("General posting setup (empty) × {0} · Inventory variance", B(i.GenProd)));
        if (blankRow is { InvAdjAccountId: not 0 })
            return new(blankRow.InvAdjAccountId, L.T("General posting setup (empty) × {0} · Inventory adjustment (standard cost variance)", B(i.GenProd)));
        if (row is { CogsAccountId: not 0 })
            return new(row.CogsAccountId, L.T("General posting setup {0} × {1} · Cost of sales (purchase price variance)", B(row.GenBus), B(row.GenProd)));
        throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Standard cost purchase price variance account missing: {0} × {1}", B(c?.GenBus ?? ""), B(i.GenProd)));
    }

    /// Inventory revaluation / standard cost adjustment variance account (InventoryVariance -> InvAdj).
    public Cell InventoryVariance(Item i)
    {
        var blankRow = GeneralSetups.FirstOrDefault(g => g.GenBus == "" && g.GenProd == i.GenProd);
        if (blankRow is { InventoryVarianceAccountId: not 0 })
            return new(blankRow.InventoryVarianceAccountId, L.T("General posting setup (empty) × {0} · Inventory revaluation variance", B(i.GenProd)));
        if (blankRow is { InvAdjAccountId: not 0 })
            return new(blankRow.InvAdjAccountId, L.T("General posting setup (empty) × {0} · Inventory adjustment (revaluation variance)", B(i.GenProd)));
        throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Inventory revaluation variance account missing: (empty) × {0}", B(i.GenProd)));
    }

    /// Manufacturing variance account (MfgVariance -> InventoryVariance -> InvAdj -> Cogs).
    public Cell MfgVariance(Item i)
    {
        var blankRow = GeneralSetups.FirstOrDefault(g => g.GenBus == "" && g.GenProd == i.GenProd);
        if (blankRow is { MfgVarianceAccountId: not 0 })
            return new(blankRow.MfgVarianceAccountId, L.T("General posting setup (empty) × {0} · Production cost variance", B(i.GenProd)));
        if (blankRow is { InventoryVarianceAccountId: not 0 })
            return new(blankRow.InventoryVarianceAccountId, L.T("General posting setup (empty) × {0} · Inventory variance", B(i.GenProd)));
        if (blankRow is { InvAdjAccountId: not 0 })
            return new(blankRow.InvAdjAccountId, L.T("General posting setup (empty) × {0} · Inventory adjustment (production variance)", B(i.GenProd)));
        var anyRow = GeneralSetups.FirstOrDefault(g => g.GenProd == i.GenProd && g.CogsAccountId != 0);
        if (anyRow != null)
            return new(anyRow.CogsAccountId, L.T("General posting setup {0} × {1} · Cost of sales (production variance)", B(anyRow.GenBus), B(i.GenProd)));
        throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Production cost variance account missing: {0}", B(i.GenProd)));
    }

    public Cell InventoryInterim(Item i, int locationId)
    {
        var loc = LocName(locationId);
        var row = InventorySetups.FirstOrDefault(x => (x.LocationId != 0 ? x.LocationId == locationId : x.Location == loc) && x.InvGroup == i.InvGroup)
            ?? throw new ArgumentException(L.T("Inventory posting setup missing: {0} × {1}", B(loc), B(i.InvGroup)));
        if (row.InterimAccountId == 0) throw new ArgumentException(L.T("Inventory posting setup {0} × {1} has no inventory account (provisional)", B(loc), B(i.InvGroup)));
        return new(row.InterimAccountId, L.T("Inventory posting setup {0} × {1} · Inventory account (provisional)", B(loc), B(i.InvGroup)));
    }

    public ItemCharge Charge(string no) => ItemCharges.FirstOrDefault(c => c.No.Equals(no, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException(L.T("Item charge not found: {0}", no));

    public Cell Inventory(Item i, int locationId)
    {
        var loc = LocName(locationId);
        var row = InventorySetups.FirstOrDefault(x => (x.LocationId != 0 ? x.LocationId == locationId : x.Location == loc) && x.InvGroup == i.InvGroup)
            ?? throw new ArgumentException(L.T("Inventory posting setup missing: {0} × {1}", B(loc), B(i.InvGroup)));
        return new(row.InventoryAccountId, L.T("Inventory posting setup {0} × {1}", B(loc), B(i.InvGroup)));
    }

    public Cell Receivables(Contact c)
    {
        var g = CustomerGroups.FirstOrDefault(x => x.Code == c.CustomerGroup) ?? throw new ArgumentException(L.T("{0} has no customer posting group", c.Name));
        return new(g.AccountId, L.T("Customer posting group {0}", g.Code));
    }

    public Cell Payables(Contact c)
    {
        var g = VendorGroups.FirstOrDefault(x => x.Code == c.VendorGroup) ?? throw new ArgumentException(L.T("{0} has no vendor posting group", c.Name));
        return new(g.AccountId, L.T("Vendor posting group {0}", g.Code));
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
            ("1002", L.T("Bank deposits")), ("1122", L.T("Accounts receivable")), ("1401", L.T("Materials purchases")), ("1403", L.T("Raw materials")), ("1405", L.T("Merchandise")), ("1406", L.T("Goods shipped (consignment)")),
            ("1901", L.T("Pending property gains and losses")), ("2202", L.T("Accounts payable")), ("2211", L.T("Employee compensation payable")), ("222101", L.T("Taxes payable - output tax")), ("222102", L.T("Taxes payable - input tax")),
            ("222103", L.T("Taxes payable - VAT unpaid")), ("222104", L.T("Taxes payable - VAT withheld and paid on behalf")),
            ("222105", L.T("Taxes payable - output tax to be recognized (realized on receipt)")),
            ("2241", L.T("Other payables")), ("4104", L.T("Profit distribution - undistributed profit")),
            ("600101", L.T("Inventory revenue")), ("600102", L.T("Inventory revenue - export")), ("600103", L.T("Steel sales")), ("600104", L.T("Service revenue")),
            ("640101", L.T("Inventory cost")), ("640103", L.T("Steel cost")), ("6601", L.T("Selling expenses")), ("6602", L.T("Administrative expenses")),
            ("6301", L.T("Non-operating income")), ("6403", L.T("Taxes and surcharges")), ("6711", L.T("Non-operating expenses")), ("6801", L.T("Income tax expense")),
        }, L.T("ICBC"));

    /// A chart of accounts plus the source codes, reason codes and one bank account every company starts with.
    public static BcMaster Basic(List<(string Code, string Name)> chart, string bank)
    {
        var m = new BcMaster();
        foreach (var (code, name) in chart)
            m.Accounts.Add(new Account { Id = m.NextId(), Code = code, Name = name });
        foreach (var (code, d) in new[]
        {
            ("SALES", L.T("Sales")), ("PURCHASES", L.T("Purchases")), ("VOUCHER", L.T("Ordinary voucher")), ("RECEIPT", L.T("Receipt document")), ("PAYMENT", L.T("Payment document")), ("ADJCOST", L.T("Adjust cost")),
            ("REVERSAL", L.T("Reversal")), ("CLOSEINC", L.T("Close profit and loss")), ("TRANSFER", L.T("Transfer")), ("INVTADJ", L.T("Stock adjustment")), ("VATSTMT", L.T("VAT settlement")),
            ("SALESAPPL", L.T("Customer entry application")), ("PURCHAPPL", L.T("Vendor entry application")), ("UNAPPSALES", L.T("Customer entry unapplication")), ("UNAPPPURCH", L.T("Vendor entry unapplication")),
            ("REMINDER", L.T("Reminder")), ("FINVOICE", L.T("Finance charge memo")), ("EXCHRATADJ", L.T("Currency revaluation")), ("BANKREC", L.T("Bank reconciliation")), ("PAYMTRECON", L.T("Payment reconciliation")),
        })
            m.SourceCodes.Add(new GroupCode { Id = m.NextId(), Code = code, Description = d });
        foreach (var (code, d) in new[] { ("CORRECT", L.T("Correction")), ("ACCRUAL", L.T("Accrual")), ("RETURN", L.T("Goods return")), ("WRITEOFF", L.T("Application")) })
            m.ReasonCodes.Add(new GroupCode { Id = m.NextId(), Code = code, Description = d });
        var bg = new PartyGroup { Id = m.NextId(), Code = L.T("Bank deposits"), AccountId = m.AccByCode("1002") };
        m.BankGroups.Add(bg);
        m.BankAccounts.Add(new BankAccount { Id = m.NextId(), Code = bank, Name = bank, PostingGroupId = bg.Id, PostingGroup = bg.Code, AccountId = m.AccByCode("1002") });
        return m;
    }
}
