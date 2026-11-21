namespace Ledgerline.Prototypes.GeneralLedger;

/// The only rounding helper: half away from zero, to the open company's amount decimals
/// (BC: 总账设置 · 金额舍入精度; 2 for CNY/THB/USD, 0 for VND). Set when a company is opened.
public static class Money
{
    public static int Decimals { get; set; } = 2;
    public static decimal Round(decimal v) => Math.Round(v, Decimals, MidpointRounding.AwayFromZero);
    /// The same rounding to another precision (a foreign currency's amount decimals).
    public static decimal Round(decimal v, int decimals) => Math.Round(v, decimals, MidpointRounding.AwayFromZero);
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
    /// 申报币种 (the currency the tax return is filed in, if not the LCY), its decimals, and where its rate comes from:
    /// the rate dated the period's last day (or the last one before it) from that source, kept in 申报汇率.
    public string ReturnCurrency { get; set; } = "";
    public int ReturnCurrencyDecimals { get; set; } = 2;
    public string ReturnRateSource { get; set; } = "";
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
    /// 用作在途 (Use As In-Transit): the virtual location a transfer order's goods sit at between shipment and receipt.
    public bool UseAsInTransit { get; set; }
    /// 库位强制 (Bin Mandatory, Warehouse.cs): every inbound / outbound at this location names a bin and writes warehouse entries.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BinMandatory { get; set; }
    /// 默认库位 (Default Bin Code): a line's bin when the item has no default bin content here.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultBin { get; set; }
}

/// 商品卡片 (Item Card): the posting groups are fields on the item itself.
public partial class Item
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
    /// 毛重 / 净重 (kg) and 单位体积 (m³) per base unit: 按重量 / 按体积 item charge assignment reads them (BC: Gross Weight, Net Weight, Unit Volume).
    public decimal GrossWeight { get; set; }
    public decimal NetWeight { get; set; }
    public decimal UnitVolume { get; set; }
    /// 商品计量单位 (Item Units of Measure, ItemUoms.cs): the base unit (每单位数量 1) and any others; 采购 / 销售计量单位
    /// (Purch. / Sales Unit of Measure) are the defaults of purchase / sales lines ("" = the base unit).
    public List<ItemUom> Uoms { get; set; } = new();
    public string PurchUom { get; set; } = "";
    public string SalesUom { get; set; } = "";
    /// 补货 / 计划 (Replenishment / Planning FastTabs, Planning.cs): null = never set (not planned; older books save as before).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanningParams? Planning { get; set; }
    /// 组装物料清单 (Assembly BOM, Assembly.cs): the components one base unit of this item is assembled from; null = none (older books).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<BomComponent>? AssemblyBom { get; set; }
    /// 商品变体 (Item Variants, PurchPricing.cs); null = none (older books).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<ItemVariant>? Variants { get; set; }
}

/// 商品附加费 (Item Charge): freight, insurance, customs duty ... added to the cost of items already received.
/// Its general product posting group picks the purchase / direct cost applied accounts, its VAT product posting group the VAT.
public class ItemCharge
{
    public string No { get; set; } = "";
    public string Description { get; set; } = "";
    public string GenProd { get; set; } = "";
    public string VatProd { get; set; } = "";
}

/// 存货设置 (Inventory Setup), the fields this prototype uses.
public class InventorySettings
{
    /// 预期成本过账到总账 (Expected Cost Posting to G/L): receipts not yet invoiced post their expected cost to the interim accounts.
    public bool ExpectedCostPostingToGl { get; set; }
    /// 自动成本过账 (Automatic Cost Posting, InventoryPosting.cs): null = 是 (every book before this field, and the demo); false = item postings
    /// write value entries without G/L entries, and 过账存货成本到总账 (Post Inventory Cost to G/L, report 1002) posts them later.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutomaticCostPosting { get; set; }
    /// 自动调整成本 (Automatic Cost Adjustment): null = 从不 (Never), what every book did before this field.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AutoCostAdjustment? AutomaticCostAdjustment { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool AutoCostPosting => AutomaticCostPosting ?? true;
    [System.Text.Json.Serialization.JsonIgnore] public AutoCostAdjustment AutoAdjust => AutomaticCostAdjustment ?? AutoCostAdjustment.Never;
}

/// 自动调整成本 (Automatic Cost Adjustment) options, in BC's order.
public enum AutoCostAdjustment { Never, Day, Week, Month, Quarter, Year, Always }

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
    /// 国家 (two-letter code).
    public string Country { get; set; } = "";
    /// 预扣税业务过账组 (WHT Business Posting Group, BC APAC localization).
    public string WhtBus { get; set; } = "";
    /// 币种 (Currency Code): blank = LCY. Documents and journal lines for this customer / vendor default to it.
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
    public string GenBus { get; set; } = "";
    public string GenProd { get; set; } = "";
    public int SalesAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int PurchaseAccountId { get; set; }
    public int InvAdjAccountId { get; set; }
    /// 直接成本应用科目 (Direct Cost Applied Account): the other side of the inventory debit for item charges.
    public int DirectCostAppliedAccountId { get; set; }
    /// 存货应计科目（暂估）(Invt. Accrual Acc. (Interim)): the credit side of a receipt's expected cost.
    public int InvtAccrualInterimAccountId { get; set; }
    /// 采购预付款科目 (Purch. Prepayments Account): a purchase order's prepayment invoice debits it; the final invoice credits it back.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PurchPrepaymentsAccountId { get; set; }
    /// 采购发票折扣科目 / 采购行折扣科目 (Purch. Inv. Disc. Account / Purch. Line Disc. Account, PurchPricing.cs): where discounts post
    /// when 采购和应付设置 · 折扣过账 separates them.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PurchInvDiscAccountId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PurchLineDiscAccountId { get; set; }
}

/// 存货过账设置 row: location × inventory posting group → inventory account.
public class InventorySetup
{
    public string Location { get; set; } = "";
    public string InvGroup { get; set; } = "";
    public int InventoryAccountId { get; set; }
    /// 存货科目（暂估）(Inventory Account (Interim)): the debit side of a receipt's expected cost.
    public int InterimAccountId { get; set; }
    /// 采购差异科目 (Purchase Variance Account): standard cost items' difference between standard and actual direct cost.
    public int PurchVarianceAccountId { get; set; }
    /// 材料差异科目 (Material Variance Account): a standard cost item assembled (Assembly.cs) — standard cost vs what the components cost.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int MaterialVarianceAccountId { get; set; }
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

/// 增值税过账设置 row: VAT bus × VAT prod → VAT %, calculation type and the repartition lines (where the tax goes, with tags).
public class VatSetup
{
    public int Id { get; set; }
    public string VatBus { get; set; } = "";
    public string VatProd { get; set; } = "";
    /// 增值税标识: groups rows with the same meaning on reports (VAT13, EXP0, ...).
    public string Identifier { get; set; } = "";
    public decimal Rate { get; set; }
    public VatCalcType CalcType { get; set; }
    /// 价格含税: the line amount includes the tax (the tax is peeled off); 倒算 (division): tax = amount × rate.
    public bool PriceIncluded { get; set; }
    public bool Division { get; set; }
    /// 分配行: sales / purchase × invoice / credit memo lines, each a % of the tax → account, with report tags.
    public List<TaxRep> Repartition { get; set; } = new();
    /// 未实现增值税类型 and the accounts the tax waits on until it is realized.
    public UnrealizedType Unrealized { get; set; }
    public int UnrealizedSalesAccountId { get; set; }
    public int UnrealizedPurchAccountId { get; set; }
    /// 缴税单据 (e.g. PP36): the tax-payment document that realizes a 缴税时实现 row.
    public string TaxPaymentForm { get; set; } = "";
    /// 增值税条款: the legal text printed on documents (e.g. why 0%).
    public string Clause { get; set; } = "";
    public bool Blocked { get; set; }
    public string Code => $"{(VatBus == "" ? "（空）" : VatBus)} × {(VatProd == "" ? "（空）" : VatProd)} {Rate:P0}";

    /// The repartition lines for a document: its own lines, else the invoice lines (a credit memo's amounts carry the opposite sign).
    public List<TaxRep> Reps(TaxUse use, TaxDoc doc)
    {
        var own = Repartition.Where(r => r.Use == use && r.Doc == doc).ToList();
        return own.Count > 0 || doc == TaxDoc.Invoice ? own : Repartition.Where(r => r.Use == use && r.Doc == TaxDoc.Invoice).ToList();
    }

    /// BC's 销项税科目 / 进项税科目 / 反向征收科目 / 不可抵扣 %, read off the invoice repartition lines (display only).
    public int SalesAccountId => Reps(TaxUse.Sale, TaxDoc.Invoice).FirstOrDefault(r => r.Percent > 0)?.AccountId ?? 0;
    public int PurchaseAccountId => Reps(TaxUse.Purchase, TaxDoc.Invoice).FirstOrDefault(r => r.Percent > 0 && !r.IsNonDeductible)?.AccountId ?? 0;
    public int ReverseChargeAccountId => Reps(TaxUse.Purchase, TaxDoc.Invoice).FirstOrDefault(r => r.Percent < 0)?.AccountId ?? 0;
    public decimal NonDeductiblePercent => Reps(TaxUse.Purchase, TaxDoc.Invoice).Where(r => r.IsNonDeductible).Sum(r => r.Percent);
}

/// 申报汇率 (rate for the return currency): 1 LCY = Rate units of the return currency on Date, from Source (e.g. NBC).
public class ReturnRate
{
    public string Currency { get; set; } = "";
    public DateTime Date { get; set; }
    public decimal Rate { get; set; }
    public string Source { get; set; } = "";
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
public enum VatStmtLineType { AccountTotaling, VatEntryTotaling, RowTotaling, Description, TagTotaling, Formula, CarryForward }
public enum VatAmountType { Base, Amount, NonDeductible }

public static class VatStmtText
{
    public static string Text(this VatStmtLineType t) => t switch
    {
        VatStmtLineType.AccountTotaling => "科目汇总", VatStmtLineType.VatEntryTotaling => "增值税分录汇总",
        VatStmtLineType.RowTotaling => "行合计", VatStmtLineType.TagTotaling => "标签汇总", VatStmtLineType.Formula => "公式",
        VatStmtLineType.CarryForward => "上期结转", _ => "说明"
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
public class PartyGroup
{
    public string Code { get; set; } = "";
    public int AccountId { get; set; }
    public int PmtDiscDebitAccId { get; set; }
    public int PmtDiscCreditAccId { get; set; }
    public int PmtTolDebitAccId { get; set; }
    public int PmtTolCreditAccId { get; set; }
    public int InterestAccId { get; set; }
    public int AddFeeAccId { get; set; }
    /// 币种核销舍入借方 / 贷方科目 (Debit / Credit Curr. Appln. Rndg. Acc.): where a 核销舍入 (Appln. Rounding) detailed entry posts.
    /// Absent in older books.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CurrApplnRndgDebitAccId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int CurrApplnRndgCreditAccId { get; set; }
    /// 服务费科目 (Service Charge Acc.), vendor posting groups: the G/L line 计算发票折扣 adds for a vendor invoice discount's service charge.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ServiceChargeAccId { get; set; }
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
public partial class BcMaster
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
    /// 计量单位 (Units of Measure): the codes item units of measure may use (description = what the code means).
    public List<GroupCode> UnitsOfMeasure { get; set; } = new();
    /// 商品附加费 (Item Charges) and 存货设置 (Inventory Setup).
    public List<ItemCharge> ItemCharges { get; set; } = new();
    public InventorySettings InvSetup { get; set; } = new();
    public List<ItemTemplate> Templates { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<GeneralSetup> GeneralSetups { get; set; } = new();
    public List<InventorySetup> InventorySetups { get; set; } = new();
    public List<VatSetup> VatSetups { get; set; } = new();
    public List<PartyGroup> CustomerGroups { get; set; } = new();
    public List<PartyGroup> VendorGroups { get; set; } = new();
    public List<BankAccount> BankAccounts { get; set; } = new();
    /// 银行账户过账组 (Bank Account Posting Groups): bank account → G/L account.
    public List<PartyGroup> BankGroups { get; set; } = new();
    /// 币种 (Currencies) and 货币汇率 (Currency Exchange Rates).
    public List<Currency> Currencies { get; set; } = new();
    public List<ExchRate> ExchRates { get; set; } = new();
    /// 付款条件 (Payment Terms), 催款条件 (Reminder Terms), 财务费用条件 (Finance Charge Terms).
    public List<PaymentTerms> PaymentTermsList { get; set; } = new();
    public List<ReminderTerms> ReminderTermsList { get; set; } = new();
    public List<FinChargeTerms> FinChargeTermsList { get; set; } = new();
    /// 总账设置 · 付款容差 % / 最大付款容差金额 (Payment Tolerance %, Max. Payment Tolerance Amount); 0 = none.
    public decimal PaymentTolerancePct { get; set; }
    public decimal MaxPaymentTolerance { get; set; }
    /// 总账设置 · 核销舍入精度 (Appln. Rounding Precision): applying an LCY payment to an entry in another currency, a difference up to
    /// this much is written off as 核销舍入. 总账设置 · 欧洲货币联盟货币 (EMU Currency): the LCY is an EMU currency. Absent in older books.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ApplnRoundingPrecision { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LcyEmuCurrency { get; set; }
    /// 销售和应收设置 / 采购和应付设置 · 币种间核销 (Appln. between Currencies). Absent in older books (= 无).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ApplnBetweenCurrencies SalesApplnBetweenCurrencies { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ApplnBetweenCurrencies PurchApplnBetweenCurrencies { get; set; }
    /// 总账设置 · 附加报告币种 (Additional Reporting Currency, ACY): set by the batch 调整附加报告币种 (AddCurrency.cs), which fills
    /// 附加币种金额 on the G/L entries posted before it. Blank = none (older books).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AddReportingCurrency { get; set; }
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
    /// 申报汇率: rates for a return filed in another currency (Cambodia: KHR at the NBC month-end rate).
    public List<ReturnRate> ReturnRates { get; set; } = new();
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
    /// 审批 (Approvals.cs): approval user setup, enabled purchase workflows, approval entries and comments.
    public ApprovalData Approvals { get; set; } = new();
    /// 采购价格和折扣、商品参考、商品供应商目录、采购和应付设置 (PurchPricing.cs); null in older books (= none).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PurchPricingData? Pricing { get; set; }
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
    public Cell DirectCostApplied(string genBus, string genProd) => GenCell(genBus, genProd, g => g.DirectCostAppliedAccountId, "直接成本应用");
    public Cell PurchPrepayments(string genBus, string genProd) => GenCell(genBus, genProd, g => g.PurchPrepaymentsAccountId, "采购预付款");
    public Cell InvtAccrualInterim(Item i, Contact? c) => GenCell(c?.GenBus ?? "", i.GenProd, g => g.InvtAccrualInterimAccountId, "存货应计（暂估）");

    public Cell InventoryInterim(Item i, int locationId)
    {
        var loc = LocName(locationId);
        var row = InventorySetups.FirstOrDefault(x => x.Location == loc && x.InvGroup == i.InvGroup)
            ?? throw new ArgumentException($"缺少存货过账设置：{B(loc)} × {B(i.InvGroup)}");
        if (row.InterimAccountId == 0) throw new ArgumentException($"存货过账设置 {B(loc)} × {B(i.InvGroup)} 没有填存货科目（暂估）");
        return new(row.InterimAccountId, $"存货过账设置 {B(loc)} × {B(i.InvGroup)} · 存货科目（暂估）");
    }

    public ItemCharge Charge(string no) => ItemCharges.FirstOrDefault(c => c.No.Equals(no, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"找不到商品附加费：{no}");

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
            ("222105", "应交税费—待转销项税额（收款时实现）"),
            ("2241", "其他应付款"), ("4104", "利润分配—未分配利润"),
            ("600101", "存货收入"), ("600102", "存货收入—出口"), ("600103", "钢材销售"), ("600104", "服务收入"),
            ("640101", "存货成本"), ("640103", "钢材成本"), ("6601", "销售费用"), ("6602", "管理费用"),
            ("6301", "营业外收入"), ("6403", "税金及附加"), ("6711", "营业外支出"), ("6801", "所得税费用"),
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
            ("CASHRECJNL", "收款日记账"), ("PAYMENTJNL", "付款日记账"), ("PURCHJNL", "采购日记账"), ("SALESJNL", "销售日记账"),
            ("SALESAPPL", "客户分录核销"), ("PURCHAPPL", "供应商分录核销"), ("UNAPPSALES", "撤销客户核销"), ("UNAPPPURCH", "撤销供应商核销"),
            ("REMINDER", "催款单"), ("FINVOICE", "财务费用通知单"), ("EXCHRATADJ", "汇率调整"), ("BANKREC", "银行对账"), ("PAYMTRECON", "付款对账日记账"),
            ("ITEMJNL", "商品日记账"), ("PHYSINVJNL", "实物库存日记账"), ("RECLASSJNL", "商品重分类日记账"),
        })
            m.SourceCodes.Add(new GroupCode { Code = code, Description = d });
        foreach (var (code, d) in new[] { ("CORRECT", "更正"), ("ACCRUAL", "计提"), ("RETURN", "退货"), ("WRITEOFF", "核销") })
            m.ReasonCodes.Add(new GroupCode { Code = code, Description = d });
        m.BankGroups.Add(new PartyGroup { Code = "银行存款", AccountId = m.AccByCode("1002") });
        m.BankAccounts.Add(new BankAccount { Code = bank, Name = bank, PostingGroup = "银行存款", AccountId = m.AccByCode("1002") });
        return m;
    }
}
