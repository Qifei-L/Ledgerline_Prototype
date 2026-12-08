using Ledgerline.Prototypes.GeneralLedger;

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

public sealed record PhysCountView(int Id, string No, string Date, string Location, string Status, string? PostedDocument, IReadOnlyList<PhysCountLineView> Lines);
public sealed record PhysCountLineView(int LineNo, string Item, string? Lot, string? Serial, decimal QtyCalculated, decimal QtyCounted, decimal Difference);
public sealed record InvDocView(int Id, string No, string Kind, string Date, string Location, string? GenBusPostingGroup, string? ReasonCode,
    string Memo, string Status, string? PostedDocument, IReadOnlyList<InvDocLineView> Lines);
public sealed record InvDocLineView(int LineNo, int ItemId, string Item, decimal Qty, decimal? UnitCost, string? Lot, string? Serial, string? Expiry);
public sealed record TransferView(int Id, string No, string ShipmentDate, string? ReceiptDate, string From, string To, string? InTransit,
    string Memo, string Status, string? ShipDocument, string? ReceiveDocument, IReadOnlyList<TransferLineView> Lines);
public sealed record TransferLineView(int LineNo, int ItemId, string Item, decimal Qty, string? Lot, string? Serial);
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
