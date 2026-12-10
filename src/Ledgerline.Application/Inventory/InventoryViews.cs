using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Inventory;

// 存货应用层交给界面和 API 的只读数据：在加锁时从账本抄出来，不带账本里的原对象。
// 字段名就是 API 的 JSON 字段名（驼峰），改名会改 API。

public sealed record ItemChargeView(int Id, string No, string Description, string GenProdPostingGroup, IReadOnlyList<string> Taxes);

public sealed record InventorySettingsView(bool ExpectedCostPostingToGl, int DefaultLocationId, string? DefaultLocation,
    AverageCostCalcType AverageCostCalcType, bool LocationMandatory, bool PreventNegativeInventory, CostingMethod DefaultCostingMethod, bool VariantMandatoryIfExists,
    int TransferSteps, string? InTransitLocation);

public sealed record InvFeaturesView(string Level, string LevelName, IReadOnlyList<InvFeatureView> Features);
public sealed record InvFeatureView(string Feature, string Name, bool On, IReadOnlyList<string> InUse);

public sealed record ValueEntryView(int No, string PostingDate, string ValuationDate, string Doc, IleNo ItemLedgerEntryNo, string? Item,
    decimal ItemLedgerEntryQuantity, decimal InvoicedQuantity, decimal CostAmountExpected, decimal CostAmountActual,
    decimal ExpectedCostPostedToGl, bool ExpectedCost, string EntryType, string? ItemChargeNo, bool Adjustment, string Account);

public sealed record ReceivedNotInvoicedView(string AsOf, IReadOnlyList<ReceivedNotInvoicedLine> Lines, decimal TotalExpectedCost,
    decimal GlInterimInventory, decimal GlInvtAccrualInterim);
public sealed record ReceivedNotInvoicedLine(string Receipt, string Date, string? Vendor, string? Item, IleNo ItemLedgerEntryNo,
    decimal Quantity, decimal InvoicedQuantity, decimal QuantityNotInvoiced, decimal ExpectedCost);

public sealed record InventoryValuationView(string AsOf, IReadOnlyList<InventoryValuationLine> Items, decimal TotalExpected, decimal TotalActual,
    decimal Total, decimal ExpectedPostedToGl, IReadOnlyList<AccountBalanceView> GlAccounts, decimal GlInventory, decimal GlInterim,
    decimal GlTotal, decimal Difference);
public sealed record InventoryValuationLine(string Item, string No, decimal Quantity, decimal InvoicedQuantity,
    decimal CostAmountExpected, decimal CostAmountActual, decimal Value);
public sealed record AccountBalanceView(string Account, decimal Balance);
/// 存货报表页（界面只读）的总账科目行：系统号、代码 / 名称（找不到科目时为 null）、显示文字、截至日余额。
public sealed record InvAccountRow(int Id, string? Code, string? Name, string Label, decimal Balance);
/// 存货估值—成本构成表的一行（界面只读）：商品、库存数量、已开票数量、直接 / 间接成本、重估、尾差、差异、仓库（不按仓库时为 0）。
public sealed record CostSpecRow(Item Item, decimal Qty, decimal Invoiced, decimal Direct, decimal Indirect, decimal Revaluation,
    decimal Rounding, decimal Variance, int Loc = 0)
{
    public decimal InventoryTotal => Direct + Indirect + Revaluation + Rounding;
}
/// 商品卡片页（界面只读）：商品和卡片上显示的数字、名称（见 InventoryApp.ItemCard）。
public sealed record ItemCardData(Item Item, bool Adjusted, decimal Qty, decimal Value, decimal UnitCost,
    List<(string Name, decimal Qty)> LocQty, List<(string Account, decimal Amount)> ValueByAccount,
    decimal LastDirectCost, decimal ShownProfitPercent, decimal EffectivePrice, string SalesTax, string PurchaseTax,
    List<PriceLine> Prices, IReadOnlyDictionary<int, string?> ContactNames, string? BomText, List<string> UsedIn,
    ItemPlanning? Plan, string? PlanVendor, ItemStats ThisYear, ItemStats All,
    List<(string? No, string Loc, decimal Qty, DateTime? Expiry)> OnHand, decimal OnPo, decimal OnSo,
    List<(DateTime Date, string Loc, int DocId, string DocNo, decimal Qty)> Moves);
/// 商品附加费分配明细表页（界面只读）：价值分录、商品（按系统号）、每笔分录的明细（按价值分录号）、附加费描述（按编号）。
public sealed record ChargeSpecData(List<ValueEntry> Rows, IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<int, ChargeSpecDetail> Details,
    IReadOnlyDictionary<string, string> Descriptions);
/// 一笔附加费价值分录的明细：费用单据系统号（找不到单据时为 null）、供应商名称、目标入库单系统号和单号、分摊方法文字、分摊基数文字。
public sealed record ChargeSpecDetail(int? DocId, string? Vendor, int TargetDocId, string TargetDocNo, string Method, string BaseText);
/// 存货估值报表页（界面只读）：估值行、存货科目、暂估科目、已过账到总账的预期成本、按仓库拆开的行（不按仓库时为 null）。
public sealed record InvValPageData(List<ValuationRow> Rows, List<InvAccountRow> Inventory, List<InvAccountRow> Interim, decimal ExpectedPostedToGl,
    List<(string Key, List<ValuationRow> Rows)>? LocGroups);
/// 收货未开票明细表页（界面只读）：行、暂估存货科目、应计科目、收货用到的应计科目系统号、是否预期成本过账到总账、商品、供应商名称。
public sealed record RniPageData(List<RniRow> Rows, List<InvAccountRow> Interim, List<InvAccountRow> Accruals, List<int> ReceiptAccrualIds,
    bool ExpectedToGl, IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<int, string> Vendors);
/// 存货估值—成本构成表页（界面只读）：行、存货科目、仓库名称（按系统号）。
public sealed record CostSpecData(List<CostSpecRow> Rows, List<InvAccountRow> InventoryAccounts, IReadOnlyDictionary<int, string> LocNames);

public sealed record LandedCostLine(string Doc, string Date, IleNo ItemLedgerEntryNo, string? Item, decimal Quantity, decimal Goods,
    decimal ExpectedPart, IReadOnlyDictionary<string, decimal> Charges, decimal Total, decimal UnitCost, decimal LaterAdjustments);

public sealed record ShippedNotInvoicedView(string? AsOf, IReadOnlyList<ShippedNotInvoicedLine> Lines, decimal TotalExpectedCogs);
public sealed record ShippedNotInvoicedLine(string Shipment, string Date, string? Customer, string? Item, IleNo ItemLedgerEntryNo,
    decimal QtyShipped, decimal QtyInvoiced, decimal QtyNotInvoiced, decimal ExpectedCogs);

public sealed record InventoryReconciliationView(string? AsOf, bool Balanced, decimal TotalDifference, IReadOnlyList<InventoryReconciliationLine> Accounts);
public sealed record InventoryReconciliationLine(string AccountCode, string AccountName, string Bucket, decimal SubledgerValue, decimal GlBalance, decimal Difference);

public sealed record ItemApplicationView(int No, IleNo InboundIleNo, string InboundDoc, IleNo OutboundIleNo, string OutboundDoc, string? Item,
    decimal Qty, decimal CostAllocated, bool FillsNegative);

// 实物盘点、组装、补货

public sealed record PhysCountView(int Id, string No, string Date, string Location, string Status, string? PostedDocument, IReadOnlyList<PhysCountLineView> Lines,
    string? ReasonCode = null, string? Dept = null, string? Project = null, string? OffsetAccount = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
public sealed record PhysCountLineView(int LineNo, string Item, string? Lot, string? Serial, decimal QtyCalculated, decimal QtyCounted, decimal Difference,
    decimal? UnitCost = null);
public sealed record InvDocView(int Id, string No, string Kind, string Date, string Location, string? GenBusPostingGroup, string? ReasonCode,
    string Memo, string Status, string? PostedDocument, IReadOnlyList<InvDocLineView> Lines, string? Dept = null, string? Project = null,
    string? DocumentDate = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
public sealed record InvDocLineView(int LineNo, int ItemId, string Item, decimal Qty, decimal? UnitCost, string? Lot, string? Serial, string? Expiry,
    string? Dept = null, string? Project = null);
public sealed record TransferView(int Id, string No, string ShipmentDate, string? ReceiptDate, string From, string To, string? InTransit,
    string Memo, string Status, string? ShipDocument, string? ReceiveDocument, IReadOnlyList<TransferLineView> Lines,
    string? ReasonCode = null, string? Dept = null, string? Project = null, string? DocumentDate = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
public sealed record TransferLineView(int LineNo, int ItemId, string Item, decimal Qty, string? Lot, string? Serial, string? Dept = null, string? Project = null);
public sealed record BomView(int Id, string Item, IReadOnlyList<BomLineView> Lines);
public sealed record BomLineView(string Item, decimal QtyPer);
public sealed record AssemblyView(int Id, string No, string Date, string Item, decimal Qty, string Location, string ConsumptionDocument, string OutputDocument, decimal Cost);
public sealed record PlanningView(string Item, string Policy, decimal ReorderPoint, decimal ReorderQty, decimal MaxInventory, string? Vendor);
public sealed record PlanningSuggestionView(string Item, string? Vendor, decimal OnHand, decimal OnPurchaseOrder, decimal OnSalesOrder,
    decimal ProjectedAvailable, decimal ReorderPoint, decimal SuggestedQty);

// ---------- 仓库、商品类别、商品 ----------

public sealed record LocationView(int Id, string Code, string Name, string Name2, string Address, string Address2, string City,
    string PostCode, string County, string Country, string Contact, string Phone, string Fax, string Email, string HomePage);
public sealed record LocationCodeView(int Id, string Code, string Name);
public sealed record CategoryView(int Id, string Code, string Description, int? ParentId, string? Parent, int Level, int Items, int ItemsIncludingChildren);

public sealed record ItemView(int Id, string No, string Item, ItemType Type, string BaseUnit, int? CategoryId, string? Category, CostingMethod CostingMethod,
    string GenProdPostingGroup, string InventoryPostingGroup, IReadOnlyList<string> SalesTaxes, IReadOnlyList<string> PurchaseTaxes,
    decimal UnitCost, decimal LastDirectCost, decimal StandardCost, decimal IndirectCostPercent, bool CostIsAdjusted,
    decimal UnitPrice, decimal ProfitPercent, PriceProfitCalc PriceProfitCalc, decimal PriceForSales,
    bool Blocked, bool SalesBlocked, bool PurchaseBlocked, TrackingCode TrackingCode, IReadOnlyList<TrackingView> Tracking,
    decimal Inventory, decimal Value, decimal GrossWeight, decimal NetWeight, decimal UnitVolume, string Barcode);
public sealed record ItemRefView(int Id, string No, string Name, string Barcode);
/// 仓库页（界面只读）：仓库、每个仓库每个商品不为零的结存数量、国家/地区、名称表、按商品系统号的单位。
public sealed record LocationListData(List<Location> Locations, List<(int LocationId, int ItemId, decimal Qty)> Qty, List<GroupCode> Countries,
    Ledgerline.Application.Ledger.NamesView Names, IReadOnlyDictionary<int, string> Units);
/// 商品分类账列表（界面只读）：分录、分析模式的字段、按分录号的成本合计 / 预期成本 / 已开票数量 / 剩余数量、名称表。
public sealed record IleListData(List<Ile> Rows, AnaSet Analysis, Dictionary<int, decimal> Cost, Dictionary<int, decimal> Expected,
    Dictionary<int, decimal> Invoiced, Dictionary<int, decimal> Remaining, Ledgerline.Application.Ledger.NamesView Names);
/// 价值分录列表（界面只读）：分录、分析模式的字段（已算好）、按分录号看时的那条商品分类账分录、商品名、它的全部价值分录。
public sealed record ValueListData(List<ValueEntry> Rows, AnaSet Analysis, Ile? Ile, string? IleItem, List<ValueEntry> IleValues);
/// 商品列表页（界面只读）：商品、分析字段、按商品系统号的库存价值 / 数量 / 单位成本 /（销售税种, 采购税种）、采购在途、销售待发、
/// 按（商品, 仓库）的库存、再订货点、仓库（系统号, 名称）、类别树、含下级的商品数、没有类别的商品数、过账组和税种代码、保存的视图（名称, 筛选）。
public sealed record ItemListData(List<Item> Rows, AnaSet Analysis, IReadOnlyDictionary<int, decimal> Values, IReadOnlyDictionary<int, decimal> Qty,
    IReadOnlyDictionary<int, decimal> UnitCosts, IReadOnlyDictionary<int, (string Sales, string Purchase)> TaxLabels,
    Dictionary<int, decimal> OnPo, Dictionary<int, decimal> OnSo, Dictionary<(int Item, int Loc), decimal> LocQty,
    IReadOnlyDictionary<int, decimal> ReorderPoints, List<(int Id, string Name)> Locations, List<(ItemCategory Cat, int Depth)> CategoryTree,
    Dictionary<string, int> CategoryTotals, int NoCategory, string[] GenProdCodes, string[] InvGroupCodes, string[] TaxCodes,
    List<(string Name, Dictionary<string, string> Filters)> Views);
/// 新建 / 编辑商品页（界面只读）：商品、补货参数、补货供应商名、模板、类别树、一般产品 / 存货过账组、税种、供应商名称、补货计划开关、默认成本核算方法。
public sealed record ItemEditFormData(Item? Item, ItemPlanning? Planning, string? PlanningVendor, List<ItemTemplate> Templates,
    List<(ItemCategory Cat, int Depth)> CategoryTree, List<GroupCode> GenProdGroups, List<GroupCode> InvGroups, List<Tax> Taxes,
    List<string> Vendors, bool PlanningOn, CostingMethod DefaultCosting);
/// 实物盘点页（界面只读）：盘点单、仓库名称、默认仓库、类别树、按类别代码的路径、商品、按商品系统号的当前单位成本、
/// 已过账盘点单按（单号, 商品系统号）的调整金额、有没有批号行、有没有序列号行、名称表。
public sealed record PhysCountPageData(List<PhysCount> Counts, List<string> Locations, string? DefaultLocation,
    List<(ItemCategory Cat, int Depth)> CategoryTree, IReadOnlyDictionary<string, List<string>> CategoryPaths, IReadOnlyDictionary<int, Item> Items,
    IReadOnlyDictionary<int, decimal> UnitCosts, IReadOnlyDictionary<(string No, int ItemId), decimal> PostedAmounts, bool AnyLot, bool AnySerial,
    Ledgerline.Application.Ledger.NamesView Names);
/// 库存调整单列表的一行（界面只读）：单据、仓库名、来源和来源链接、增加 / 减少金额、冲销文字。
public sealed record AdjustmentListRow(GlDoc Doc, string Location, string Source, string? SourceHref, decimal In, decimal Out, string Corr);
/// 库存调整单页（界面只读）：列表行、仓库名称、原因代码、默认仓库、按仓库名（"" = 全部）再按商品系统号的现有数量、按商品系统号的存货单位成本。
public sealed record AdjustmentPageData(List<AdjustmentListRow> Rows, List<string> Locations, List<GroupCode> ReasonCodes, string? DefaultLocation,
    IReadOnlyDictionary<string, IReadOnlyDictionary<int, decimal>> Stock, IReadOnlyDictionary<int, decimal> UnitCosts);
/// 库存收货单 / 发货单页（界面只读）：仓库名称、一般业务过账组、原因代码、默认仓库、按商品系统号的「编号 名称」。
public sealed record InvDocPageData(List<string> Locations, List<GroupCode> GenBusGroups, List<GroupCode> ReasonCodes, string? DefaultLocation,
    IReadOnlyDictionary<int, string> Items);
/// 调拨单页（界面只读）：多仓库功能开没开、调拨步数、在途仓库、仓库名称、默认仓库、按商品系统号的「编号 名称」。
public sealed record TransferPageData(bool MultiLocation, int TransferSteps, string? InTransitLocation, List<string> Locations, string? DefaultLocation,
    IReadOnlyDictionary<int, string> Items);
/// 物料清单与组装页（界面只读）：物料清单、组装记录、仓库名称、默认仓库、按仓库名（"" = 全部）再按商品系统号的现有数量、商品、名称表。
public sealed record AssemblyPageData(List<Bom> Boms, List<AssemblyRecord> Assemblies, List<string> Locations, string? DefaultLocation,
    IReadOnlyDictionary<string, IReadOnlyDictionary<int, decimal>> Stock, IReadOnlyDictionary<int, Item> Items, Ledgerline.Application.Ledger.NamesView Names);
/// 补货计划页（界面只读）：建议、参数、供应商名称、仓库名称、默认收货仓库、商品（按系统号）、往来方名称（按系统号）。
public sealed record PlanningPageData(List<PlanningSuggestion> Suggestions, List<ItemPlanning> Plannings, List<string> Vendors, List<string> Locations,
    string? DefaultLocation, IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<int, string> Contacts);
/// 调整成本页的一行：待调整的差额（待调整）或已过账的调整价值分录（已过账）。
public sealed record AdjustRow(string Status, DateTime Date, string Doc, string? DocHref, int ItemId, string Reason, int InvAcc, int OffsetAcc, decimal Amount, int IleNo);
/// 调整成本页（界面只读）：行、只看的那个商品的编号和名称、名称表。
public sealed record AdjustListData(List<AdjustRow> Rows, string? ItemNo, string? ItemName, Ledgerline.Application.Ledger.NamesView Names);
/// 商品类别页（界面只读）：全部类别、类别树、本级 / 含下级商品数、按类别代码的路径（自己和上级）、商品总数、没有类别的商品数。
public sealed record CategoryPageData(List<ItemCategory> Categories, List<(ItemCategory Cat, int Depth)> Tree, Dictionary<string, int> Direct, Dictionary<string, int> Total,
    IReadOnlyDictionary<string, List<string>> Paths, int ItemCount, int NoCategory);
/// 商品模板页（界面只读）：模板、类别树、一般产品 / 存货过账组、税种、按模板代码的（销售税种, 采购税种）文字、默认成本核算方法。
public sealed record TemplatePageData(List<ItemTemplate> Templates, List<(ItemCategory Cat, int Depth)> CategoryTree, List<GroupCode> GenProdGroups,
    List<GroupCode> InvGroups, List<Tax> Taxes, IReadOnlyDictionary<string, (string Sales, string Purchase)> TaxLabels, CostingMethod DefaultCosting);
/// 新建重估页的选项（界面只读）：仓库、原因代码、科目、商品类别、存货商品。
public sealed record RevaluationFormData(List<Location> Locations, List<GroupCode> ReasonCodes, List<Account> Accounts, List<string> Categories, List<Item> InventoryItems);
/// 商品附加费页（界面只读）：附加费、一般产品过账组、税种、按编号的已分配金额和税种文字。
public sealed record ItemChargeListData(List<ItemCharge> Charges, List<GroupCode> GenProdGroups, List<Tax> Taxes,
    IReadOnlyDictionary<string, decimal> Posted, IReadOnlyDictionary<string, string> TaxLabels);
/// 存货重估列表的一行（界面只读）：存货重估的编号（不是从存货重估过账的重估单据为 null）、排序用的系统号、过账日期、状态、
/// 是否未过账、仓库、原因代码、商品文字和商品系统号、行数、重估金额（未过账为 null）、差异科目、过账单据。
public sealed record RevalListRow(string? No, int Id, DateTime Date, string Status, bool Open, string Location, string Reason,
    string Items, IReadOnlyList<int> ItemIds, int Lines, decimal? Amount, string Variance, IReadOnlyList<string> PostedDocuments);
/// 存货重估（草稿）：过账日期、仓库（null = 全部）、原因代码、重估差异科目代码（null = 按商品过账设置）、状态、过账单据、行。
public sealed record RevalDraftView(int Id, string No, string Date, string? Location, string? ReasonCode, string? VarianceAccount, string Status,
    IReadOnlyList<string> PostedDocuments, IReadOnlyList<RevalDraftLineView> Lines,
    string? Reason = null, string? Dept = null, string? Project = null, bool UpdateStandardCost = false)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
/// 存货重估的一行：商品、新单位成本；过账后它生成的重估单据和重估金额。
public sealed record RevalDraftLineView(int LineNo, int ItemId, string Item, decimal NewUnitCost, string? PostedDocument, decimal? Amount,
    int? ApplyToIleNo = null);
/// 存货明细账（界面只读）：存货商品、选中（或有数据）商品的明细账。
public sealed record StockCardsData(List<Item> Items, List<(Item Item, (decimal OpenQty, decimal OpenValue, List<StockCardLine> Lines) Card)> Cards);
/// 库龄分析表（界面只读）：截至日期、库龄行。
public sealed record InventoryAgingData(DateTime AsOf, List<StockAgingRow> Rows);
/// 批号/序列号列表的一行（界面只读）：商品、在库批号 / 序列号个数、在库数量、最近到期日。
public sealed record TrackingItemRow(Item Item, int Keys, decimal Qty, DateTime? NextExpiry);
/// 批号/序列号页的一批在库：批号或序列号、仓库系统号、剩余数量、到期日、成本。
/// 系统设置页的存货部分（界面只读）：存货设置、全部仓库、全部商品。
public sealed record SettingsInventoryData(InventorySettingsView Settings, IReadOnlyList<Location> Locations, IReadOnlyList<Item> Items);
public sealed record TrackingLot(string Key, int Location, decimal Qty, DateTime? Expiry, decimal Cost);
/// 批号/序列号页（界面只读）：商品、在库批、追踪分录、按分录号的成本、按仓库系统号的仓库名。
public sealed record TrackingData(Item Item, IReadOnlyList<TrackingLot> Lots, IReadOnlyList<Ile> Entries, IReadOnlyDictionary<int, decimal> Cost,
    IReadOnlyDictionary<int, string> Locations);
/// 盘点表打印页（界面只读）：盘点单、按商品系统号的商品、仓库名。
public sealed record PhysCountPrintData(PhysCount Count, IReadOnlyDictionary<int, Item> Items, string Location);
/// 存货过账设置页（界面只读）：设置行、存货过账组、按科目系统号的科目名。
public sealed record InventorySetupListData(IReadOnlyList<InventorySetup> Rows, List<GroupCode> InvGroups, IReadOnlyDictionary<int, string> Accounts);
public sealed record TrackingView(string? Lot, string? Serial, string Location, decimal Qty, string? Expiry);
public sealed record ItemSavedView(ItemView Item, string Note);

public sealed record ItemListView(int Total, int Page, int PageSize, Dictionary<string, string> Filters, long Ms, IReadOnlyList<ItemListRow> Items);
public sealed record ItemListRow(string No, string Item, ItemType Type, string? Category, string BaseUnit, CostingMethod CostingMethod,
    string GenProdPostingGroup, string InventoryPostingGroup, IReadOnlyList<string> SalesTaxes, IReadOnlyList<string> PurchaseTaxes,
    decimal UnitPrice, string Blocked, TrackingCode TrackingCode, decimal Inventory, decimal Value);

public sealed record ItemLedgerView(string Item, decimal Qty, decimal Value, Dictionary<string, decimal> ValueByAccount, IReadOnlyList<ItemLedgerEntryView> Entries);
public sealed record ItemLedgerEntryView(int No, string Date, string Doc, string Location, decimal Qty, string? LotNo, string? SerialNo, string? Expiry,
    string Account, decimal InvoicedQuantity, decimal CostAmountExpected, decimal CostAmountActual, IReadOnlyList<ValueEntryView> Values);

public sealed record AdjustCostView(long Ms, int ValueEntriesAppended, int GlEntriesAppended, int? Register);
public sealed record StockCheckView(string Item, string Location, decimal OnHand, decimal Qty, decimal ShortQty, bool Warn, bool BlockedByNegativeStock);
