using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Inventory;

// The read-only data that the inventory application layer hands to the UI and the API: copied out of the ledger while the lock is held, without the original objects of the ledger.
// Field names are the JSON field names of the API (camelCase); renaming them changes the API.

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
/// The G/L account row of the inventory report pages (read-only for the UI): system id, code / name (null when the account is not found), display text, balance as of the date.
public sealed record InvAccountRow(int Id, string? Code, string? Name, string Label, decimal Balance);
/// One row of the inventory valuation - cost specification (read-only for the UI): item, stock quantity, invoiced quantity, direct / indirect cost, revaluation, rounding, variance, warehouse (0 when not by warehouse).
public sealed record CostSpecRow(Item Item, decimal Qty, decimal Invoiced, decimal Direct, decimal Indirect, decimal Revaluation,
    decimal Rounding, decimal Variance, int Loc = 0)
{
    public decimal InventoryTotal => Direct + Indirect + Revaluation + Rounding;
}
/// The item card page (read-only for the UI): the item and the numbers and names shown on the card (see InventoryApp.ItemCard).
public sealed record ItemCardData(Item Item, bool Adjusted, decimal Qty, decimal Value, decimal UnitCost,
    List<(string Name, decimal Qty)> LocQty, List<(string Account, decimal Amount)> ValueByAccount,
    decimal LastDirectCost, decimal ShownProfitPercent, decimal EffectivePrice, string SalesTax, string PurchaseTax,
    List<PriceLine> Prices, IReadOnlyDictionary<int, string?> ContactNames, string? BomText, List<string> UsedIn,
    ItemPlanning? Plan, string? PlanVendor, ItemStats ThisYear, ItemStats All,
    List<(string? No, string Loc, decimal Qty, DateTime? Expiry)> OnHand, decimal OnPo, decimal OnSo,
    List<(DateTime Date, string Loc, int DocId, string DocNo, decimal Qty)> Moves);
/// The item charge allocation details page (read-only for the UI): value entries, items (by system id), the details of each entry (by value entry number), additional fee descriptions (by number).
public sealed record ChargeSpecData(List<ValueEntry> Rows, IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<int, ChargeSpecDetail> Details,
    IReadOnlyDictionary<string, string> Descriptions);
/// The details of one item-charge value entry: charge document system id (null when the document is not found), vendor name, target receipt system id and number, allocation method text, allocation base text.
public sealed record ChargeSpecDetail(int? DocId, string? Vendor, int TargetDocId, string TargetDocNo, string Method, string BaseText);
/// The inventory valuation report page (read-only for the UI): valuation rows, inventory accounts, interim accounts, expected cost already posted to the G/L, rows split by warehouse (null when not by warehouse).
public sealed record InvValPageData(List<ValuationRow> Rows, List<InvAccountRow> Inventory, List<InvAccountRow> Interim, decimal ExpectedPostedToGl,
    List<(string Key, List<ValuationRow> Rows)>? LocGroups);
/// The received-not-invoiced details page (read-only for the UI): rows, the interim inventory account, accrual accounts, the system ids of the accrual accounts used by receipts, whether expected cost is posted to the G/L, items, vendor names.
public sealed record RniPageData(List<RniRow> Rows, List<InvAccountRow> Interim, List<InvAccountRow> Accruals, List<int> ReceiptAccrualIds,
    bool ExpectedToGl, IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<int, string> Vendors);
/// The inventory valuation - cost specification page (read-only for the UI): rows, inventory accounts, warehouse names (by system id).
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

// Physical count, assembly, replenishment

public sealed record PhysCountView(int Id, string No, string Date, string Location, string Status, string? PostedDocument, IReadOnlyList<PhysCountLineView> Lines,
    string? ReasonCode = null, string? Dept = null, string? Project = null, string? OffsetAccount = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
public sealed record PhysCountLineView(int LineNo, string Item, string? Lot, string? Serial, decimal QtyCalculated, decimal QtyCounted, decimal Difference,
    decimal? UnitCost = null);
public sealed record InvDocView(int Id, string No, string Kind, string Date, string Location, string? GenBusPostingGroup, string? ReasonCode,
    string Memo, string Status, string? PostedDocument, IReadOnlyList<InvDocLineView> Lines, string? Dept = null, string? Project = null,
    string? DocumentDate = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
public sealed record InvDocLineView(int LineNo, int ItemId, string Item, decimal Qty, decimal? UnitCost, string? Lot, string? Serial, string? Expiry,
    string? Dept = null, string? Project = null);
public sealed record TransferView(int Id, string No, string ShipmentDate, string? ReceiptDate, string From, string To, string? InTransit,
    string Memo, string Status, string? ShipDocument, string? ReceiveDocument, IReadOnlyList<TransferLineView> Lines,
    string? ReasonCode = null, string? Dept = null, string? Project = null, string? DocumentDate = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
public sealed record TransferLineView(int LineNo, int ItemId, string Item, decimal Qty, string? Lot, string? Serial, string? Dept = null, string? Project = null);
public sealed record BomView(int Id, string Item, IReadOnlyList<BomLineView> Lines);
public sealed record BomLineView(string Item, decimal QtyPer);
public sealed record AssemblyView(int Id, string No, string Date, string Item, decimal Qty, string Location, string ConsumptionDocument, string OutputDocument, decimal Cost);
public sealed record PlanningView(string Item, string Policy, decimal ReorderPoint, decimal ReorderQty, decimal MaxInventory, string? Vendor);
public sealed record PlanningSuggestionView(string Item, string? Vendor, decimal OnHand, decimal OnPurchaseOrder, decimal OnSalesOrder,
    decimal ProjectedAvailable, decimal ReorderPoint, decimal SuggestedQty);

// ---------- Warehouses, item categories, items ----------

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
/// The warehouse page (read-only for the UI): warehouses, the non-zero balance quantity of each item in each warehouse, countries / regions, the name table, units by item system id.
public sealed record LocationListData(List<Location> Locations, List<(int LocationId, int ItemId, decimal Qty)> Qty, List<GroupCode> Countries,
    Ledgerline.Application.Ledger.NamesView Names, IReadOnlyDictionary<int, string> Units);
/// The item register list (read-only for the UI): entries, the fields of analysis mode, total cost / expected cost / invoiced quantity / remaining quantity by entry number, the name table.
public sealed record IleListData(List<Ile> Rows, AnaSet Analysis, Dictionary<int, decimal> Cost, Dictionary<int, decimal> Expected,
    Dictionary<int, decimal> Invoiced, Dictionary<int, decimal> Remaining, Ledgerline.Application.Ledger.NamesView Names);
/// The value entry list (read-only for the UI): entries, the fields of analysis mode (already worked out), the item ledger entry when viewed by entry number, the item name, all its value entries.
public sealed record ValueListData(List<ValueEntry> Rows, AnaSet Analysis, Ile? Ile, string? IleItem, List<ValueEntry> IleValues);
/// The item list page (read-only for the UI): items, analysis fields, stock value / quantity / unit cost / (sales tax code, purchase tax code) by item system id, purchases in transit, sales waiting to ship,
/// stock by (item, warehouse), reorder point, warehouses (system id, name), category tree, item counts including sub-levels, the count of items without a category, posting groups and tax codes, saved views (name, filter).
public sealed record ItemListData(List<Item> Rows, AnaSet Analysis, IReadOnlyDictionary<int, decimal> Values, IReadOnlyDictionary<int, decimal> Qty,
    IReadOnlyDictionary<int, decimal> UnitCosts, IReadOnlyDictionary<int, (string Sales, string Purchase)> TaxLabels,
    Dictionary<int, decimal> OnPo, Dictionary<int, decimal> OnSo, Dictionary<(int Item, int Loc), decimal> LocQty,
    IReadOnlyDictionary<int, decimal> ReorderPoints, List<(int Id, string Name)> Locations, List<(ItemCategory Cat, int Depth)> CategoryTree,
    Dictionary<string, int> CategoryTotals, int NoCategory, string[] GenProdCodes, string[] InvGroupCodes, string[] TaxCodes,
    List<(string Name, Dictionary<string, string> Filters)> Views);
/// The new / edit item page (read-only for the UI): item, replenishment parameters, replenishment vendor name, templates, category tree, general product / inventory posting groups, tax codes, vendor names, replenishment plan switch, default costing method.
public sealed record ItemEditFormData(Item? Item, ItemPlanning? Planning, string? PlanningVendor, List<ItemTemplate> Templates,
    List<(ItemCategory Cat, int Depth)> CategoryTree, List<GroupCode> GenProdGroups, List<GroupCode> InvGroups, List<Tax> Taxes,
    List<string> Vendors, bool PlanningOn, CostingMethod DefaultCosting);
/// The physical count page (read-only for the UI): counts, warehouse names, default warehouse, category tree, paths by category code, items, current unit cost by item system id,
/// adjustment amounts of posted counts by (document number, item system id), whether there are lot rows, whether there are serial rows, the name table.
public sealed record PhysCountPageData(List<PhysCount> Counts, List<string> Locations, string? DefaultLocation,
    List<(ItemCategory Cat, int Depth)> CategoryTree, IReadOnlyDictionary<string, List<string>> CategoryPaths, IReadOnlyDictionary<int, Item> Items,
    IReadOnlyDictionary<int, decimal> UnitCosts, IReadOnlyDictionary<(string No, int ItemId), decimal> PostedAmounts, bool AnyLot, bool AnySerial,
    Ledgerline.Application.Ledger.NamesView Names);
/// One row of the inventory adjustment list (read-only for the UI): document, warehouse name, source and source link, increase / decrease amounts, reversal text.
public sealed record AdjustmentListRow(GlDoc Doc, string Location, string Source, string? SourceHref, decimal In, decimal Out, string Corr);
/// The inventory adjustment page (read-only for the UI): list rows, warehouse names, reason codes, default warehouse, existing quantity by warehouse name ("" = all) then by item system id, inventory unit cost by item system id.
public sealed record AdjustmentPageData(List<AdjustmentListRow> Rows, List<string> Locations, List<GroupCode> ReasonCodes, string? DefaultLocation,
    IReadOnlyDictionary<string, IReadOnlyDictionary<int, decimal>> Stock, IReadOnlyDictionary<int, decimal> UnitCosts);
/// The inventory receipt / shipment page (read-only for the UI): warehouse names, general business posting groups, reason codes, default warehouse, "number name" by item system id.
public sealed record InvDocPageData(List<string> Locations, List<GroupCode> GenBusGroups, List<GroupCode> ReasonCodes, string? DefaultLocation,
    IReadOnlyDictionary<int, string> Items);
/// The transfer order page (read-only for the UI): whether the multi-warehouse feature is on, transfer steps, in-transit warehouse, warehouse names, default warehouse, "number name" by item system id.
public sealed record TransferPageData(bool MultiLocation, int TransferSteps, string? InTransitLocation, List<string> Locations, string? DefaultLocation,
    IReadOnlyDictionary<int, string> Items);
/// The bill of materials and assembly page (read-only for the UI): bills of materials, assembly records, warehouse names, default warehouse, existing quantity by warehouse name ("" = all) then by item system id, items, the name table.
public sealed record AssemblyPageData(List<Bom> Boms, List<AssemblyRecord> Assemblies, List<string> Locations, string? DefaultLocation,
    IReadOnlyDictionary<string, IReadOnlyDictionary<int, decimal>> Stock, IReadOnlyDictionary<int, Item> Items, Ledgerline.Application.Ledger.NamesView Names);
/// The replenishment plan page (read-only for the UI): suggestions, parameters, vendor names, warehouse names, default receiving warehouse, items (by system id), party names (by system id).
public sealed record PlanningPageData(List<PlanningSuggestion> Suggestions, List<ItemPlanning> Plannings, List<string> Vendors, List<string> Locations,
    string? DefaultLocation, IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<int, string> Contacts);
/// One row of the adjust cost page: a difference to adjust (Pending) or a posted adjustment value entry (Posted).
public sealed record AdjustRow(string Status, DateTime Date, string Doc, string? DocHref, int ItemId, string Reason, int InvAcc, int OffsetAcc, decimal Amount, int IleNo);
/// The adjust cost page (read-only for the UI): rows, the number and name of the one item looked at, the name table.
public sealed record AdjustListData(List<AdjustRow> Rows, string? ItemNo, string? ItemName, Ledgerline.Application.Ledger.NamesView Names);
/// The item categories page (read-only for the UI): all categories, the category tree, item counts at this level / including sub-levels, paths by category code (itself and its parents), the total item count, the count of items without a category.
public sealed record CategoryPageData(List<ItemCategory> Categories, List<(ItemCategory Cat, int Depth)> Tree, Dictionary<string, int> Direct, Dictionary<string, int> Total,
    IReadOnlyDictionary<string, List<string>> Paths, int ItemCount, int NoCategory);
/// The item templates page (read-only for the UI): templates, category tree, general product / inventory posting groups, tax codes, the (sales tax code, purchase tax code) text by template code, default costing method.
public sealed record TemplatePageData(List<ItemTemplate> Templates, List<(ItemCategory Cat, int Depth)> CategoryTree, List<GroupCode> GenProdGroups,
    List<GroupCode> InvGroups, List<Tax> Taxes, IReadOnlyDictionary<string, (string Sales, string Purchase)> TaxLabels, CostingMethod DefaultCosting);
/// Options of the new revaluation page (read-only for the UI): warehouses, reason codes, accounts, item categories, inventory items.
public sealed record RevaluationFormData(List<Location> Locations, List<GroupCode> ReasonCodes, List<Account> Accounts, List<string> Categories, List<Item> InventoryItems);
/// The item charges page (read-only for the UI): additional fees, general product posting groups, tax codes, allocated amounts and tax code text by number.
public sealed record ItemChargeListData(List<ItemCharge> Charges, List<GroupCode> GenProdGroups, List<Tax> Taxes,
    IReadOnlyDictionary<string, decimal> Posted, IReadOnlyDictionary<string, string> TaxLabels);
/// One row of the inventory revaluation list (read-only for the UI): the number of the inventory revaluation (null for a revaluation document that was not posted from an inventory revaluation), the system id used for sorting, posting date, status,
/// whether unposted, warehouse, reason code, item text and item system id, number of lines, revaluation amount (null when unposted), difference account, posted documents.
public sealed record RevalListRow(string? No, int Id, DateTime Date, string Status, bool Open, string Location, string Reason,
    string Items, IReadOnlyList<int> ItemIds, int Lines, decimal? Amount, string Variance, IReadOnlyList<string> PostedDocuments);
/// Inventory revaluation (draft): posting date, warehouse (null = all), reason code, revaluation difference account code (null = per the item's posting setup), status, posted documents, lines.
public sealed record RevalDraftView(int Id, string No, string Date, string? Location, string? ReasonCode, string? VarianceAccount, string Status,
    IReadOnlyList<string> PostedDocuments, IReadOnlyList<RevalDraftLineView> Lines,
    string? Reason = null, string? Dept = null, string? Project = null, bool UpdateStandardCost = false)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
/// One line of an inventory revaluation: item, new unit cost; after posting, the revaluation document it generated and the revaluation amount.
public sealed record RevalDraftLineView(int LineNo, int ItemId, string Item, decimal NewUnitCost, string? PostedDocument, decimal? Amount,
    int? ApplyToIleNo = null);
/// The stock ledger (read-only for the UI): inventory items, the ledger of the selected (or having data) items.
public sealed record StockCardsData(List<Item> Items, List<(Item Item, (decimal OpenQty, decimal OpenValue, List<StockCardLine> Lines) Card)> Cards);
/// The inventory aging report (read-only for the UI): as-of date, aging rows.
public sealed record InventoryAgingData(DateTime AsOf, List<StockAgingRow> Rows);
/// One row of the lot / serial number list (read-only for the UI): item, count of lots / serial numbers in stock, quantity in stock, nearest expiry date.
public sealed record TrackingItemRow(Item Item, int Keys, decimal Qty, DateTime? NextExpiry);
/// One lot in stock on the lot / serial number page: lot or serial number, warehouse system id, remaining quantity, expiry date, cost.
/// The inventory part of the system settings page (read-only for the UI): inventory setup, all warehouses, all items.
public sealed record SettingsInventoryData(InventorySettingsView Settings, IReadOnlyList<Location> Locations, IReadOnlyList<Item> Items);
public sealed record TrackingLot(string Key, int Location, decimal Qty, DateTime? Expiry, decimal Cost);
/// The lot / serial number page (read-only for the UI): item, lots in stock, tracking entries, cost by entry number, warehouse name by warehouse system id.
public sealed record TrackingData(Item Item, IReadOnlyList<TrackingLot> Lots, IReadOnlyList<Ile> Entries, IReadOnlyDictionary<int, decimal> Cost,
    IReadOnlyDictionary<int, string> Locations);
/// The count sheet print page (read-only for the UI): count, items by item system id, warehouse names.
public sealed record PhysCountPrintData(PhysCount Count, IReadOnlyDictionary<int, Item> Items, string Location);
/// The inventory posting setup page (read-only for the UI): setup rows, inventory posting groups, account names by account system id.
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
