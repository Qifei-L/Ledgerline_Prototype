using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Inventory;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ItemType
{
    Inventory,
    Service,
    NonInventory
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CostingMethod
{
    Fifo,
    Average,
    Standard,
    Specific
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrackingPolicy
{
    None,
    Lot,
    Serial
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ItemLedgerEntryType
{
    Purchase,
    Sale,
    PositiveAdjmt,
    NegativeAdjmt,
    Transfer,
    Consumption,
    Output
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ValueEntryType
{
    DirectCost,
    Revaluation,
    Rounding,
    Variance
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LandedCostAllocationMethod
{
    Quantity,
    Amount,
    Equal
}

public sealed class Location
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public bool Blocked { get; set; }
    public int Version { get; set; }
}

public sealed class InventoryPostingGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; }
}

public sealed class InventoryPostingSetup
{
    public string LocationCode { get; set; } = "";
    public string InventoryPostingGroupCode { get; set; } = "";
    public int InventoryAccountId { get; set; }
    public int CogsAccountId { get; set; }
    public int AdjustmentAccountId { get; set; }
    public int? VarianceAccountId { get; set; }
    public int? ExpectedCostAccountId { get; set; }
    public int? ExpectedCostInterimAccountId { get; set; }
    public int? WipAccountId { get; set; }
    public int? MaterialVarianceAccountId { get; set; }
    public int Version { get; set; }
}

public sealed class Item : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ItemNo { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public ItemType Type { get; set; } = ItemType.Inventory;
    public CostingMethod CostingMethod { get; set; } = CostingMethod.Fifo;
    public TrackingPolicy TrackingPolicy { get; set; } = TrackingPolicy.None;
    public string BaseUnitOfMeasure { get; set; } = "PCS";
    public string SalesUomCode { get; set; } = "";
    public string PurchUomCode { get; set; } = "";
    public string PutAwayUomCode { get; set; } = "";
    public string InventoryPostingGroupCode { get; set; } = "";
    public string VatProdGroupCode { get; set; } = "";
    public string CategoryCode { get; set; } = "";
    public string ItemDiscGroupCode { get; set; } = "";
    public string OverReceiptCode { get; set; } = "";
    public string CountingPeriodCode { get; set; } = "";
    public decimal StandardCost { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LastDirectCost { get; set; }
    public decimal IndirectCostPct { get; set; }
    public decimal OverheadRate { get; set; }
    public bool CostIsAdjusted { get; set; } = true;
    public decimal UnitPrice { get; set; }
    public decimal ProfitPct { get; set; }
    public bool PriceIncludesVat { get; set; }
    public bool AllowInvoiceDisc { get; set; } = true;
    public decimal ReorderPoint { get; set; }
    public bool PreventNegativeInventory { get; set; } = true;
    public bool VariantMandatoryIfExists { get; set; }
    public decimal GrossWeight { get; set; }
    public decimal NetWeight { get; set; }
    public decimal UnitVolume { get; set; }
    public string ExpirationCalculation { get; set; } = "";
    public string WarrantyDateFormula { get; set; } = "";
    public bool Blocked { get; set; }
    public bool SalesBlocked { get; set; }
    public bool PurchasingBlocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }

    public List<ItemUnitOfMeasure> UnitsOfMeasure { get; set; } = [];
}

public sealed class ItemUnitOfMeasure
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public string Code { get; set; } = "";
    public decimal QtyPerUnit { get; set; } = 1m;

    public Item? Item { get; set; }
}

/// <summary>
/// Append-only physical inventory ledger entry (quantity movements & remaining open layer qty).
/// </summary>
public sealed class ItemLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; set; }
    public int? TransactionNo { get; set; }
    public int ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public DateOnly PostingDate { get; set; }
    public ItemLedgerEntryType EntryType { get; set; }
    public string DocumentNo { get; set; } = "";
    public string Description { get; set; } = "";
    public string LotNo { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal RemainingQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public bool Open { get; set; }
    public bool CompletelyInvoiced { get; set; } = true;
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Append-only inventory valuation entry linked to an ItemLedgerEntry and optional G/L transaction.
/// </summary>
public sealed class ItemValueEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; set; }
    public int ItemLedgerEntryId { get; set; }
    public int? TransactionNo { get; set; }
    public int ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public DateOnly PostingDate { get; set; }
    public ValueEntryType ValueEntryType { get; set; } = ValueEntryType.DirectCost;
    public string DocumentNo { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal ValuedQuantity { get; set; }
    public decimal CostAmountActual { get; set; }
    public decimal CostAmountExpected { get; set; }
    public decimal SalesAmountActual { get; set; }
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Tracks FIFO/Specific/Average/Standard cost layer application between inbound and outbound ItemLedgerEntries.
/// </summary>
public sealed class ItemApplicationEntry
{
    public int Id { get; set; }
    public int ItemLedgerEntryId { get; set; }
    public int InboundItemEntryId { get; set; }
    public int? OutboundItemEntryId { get; set; }
    public decimal Quantity { get; set; }
    public DateOnly PostingDate { get; set; }
}
