using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Wms;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BinZoneType
{
    Receiving = 0,
    Storage = 1,
    Picking = 2,
    Shipping = 3,
    Staging = 4,
    QualityHold = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WmsActivityType
{
    PutAway = 0,
    Pick = 1,
    Movement = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WmsActivityStatus
{
    Open = 0,
    Registered = 1,
    Cancelled = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TransferOrderStatus
{
    Open = 0,
    Shipped = 1,
    PartiallyReceived = 2,
    Received = 3,
    Cancelled = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PhysCountStatus
{
    Open,
    Posted
}

/// <summary>Warehouse bin/shelf inside a Location (operational layer, separate from Inventory accounting).</summary>
public sealed class Bin : IHasSystemId
{
    public Guid SystemId { get; set; }
    public string LocationCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string ZoneCode { get; set; } = "";
    public BinZoneType ZoneType { get; set; } = BinZoneType.Storage;
    /// <summary>Maximum quantity capacity (0 = unlimited).</summary>
    public decimal CapacityQty { get; set; }
    public bool Blocked { get; set; }
    public int Version { get; set; }
}

/// <summary>Live quantity balance for an item (and optional lot) inside a warehouse bin.</summary>
public sealed class BinContent
{
    public int Id { get; set; }
    public string LocationCode { get; set; } = "";
    public string BinCode { get; set; } = "";
    public int ItemId { get; set; }
    public string LotNo { get; set; } = "";
    public decimal Qty { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Warehouse Put-away, Pick, or Movement activity document.</summary>
public sealed class WarehouseActivity : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ActivityNo { get; set; } = "";
    public WmsActivityType Type { get; set; }
    public string LocationCode { get; set; } = "";
    public WmsActivityStatus Status { get; set; } = WmsActivityStatus.Open;
    public string SourceDocNo { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? RegisteredBy { get; set; }
    public DateTimeOffset? RegisteredAt { get; set; }
    public int Version { get; set; }
    public List<WarehouseActivityLine> Lines { get; set; } = [];
}

public sealed class WarehouseActivityLine
{
    public int Id { get; set; }
    public int WarehouseActivityId { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public string LotNo { get; set; } = "";
    public string SourceBinCode { get; set; } = "";
    public string DestBinCode { get; set; } = "";
    public decimal Qty { get; set; }
    public WarehouseActivity? Activity { get; set; }
}

/// <summary>Two-step multi-line warehouse Transfer Order with an explicit In-Transit location.</summary>
public sealed class TransferOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public string FromLocationCode { get; set; } = "";
    public string InTransitLocationCode { get; set; } = "";
    public string ToLocationCode { get; set; } = "";
    public DateOnly ShipmentDate { get; set; }
    public DateOnly ReceiptDate { get; set; }
    public TransferOrderStatus Status { get; set; } = TransferOrderStatus.Open;
    public string Memo { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<TransferOrderLine> Lines { get; set; } = [];
}

public sealed class TransferOrderLine
{
    public int Id { get; set; }
    public int TransferOrderId { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal QtyShipped { get; set; }
    public decimal QtyReceived { get; set; }
    public string? ShippedDocNo { get; set; }
    public string? ReceivedDocNo { get; set; }
    public decimal OutstandingQty => Qty - QtyShipped;
    public decimal QtyInTransit => QtyShipped - QtyReceived;
    public TransferOrder? TransferOrder { get; set; }
}

/// <summary>Posted Inventory Revaluation record adjusting unit cost and posting a balanced G/L variance voucher.</summary>
public sealed class InventoryRevaluation : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string RevalNo { get; set; } = "";
    public DateOnly PostingDate { get; set; }
    public int ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public decimal QtyOnHand { get; set; }
    public decimal OldUnitCost { get; set; }
    public decimal NewUnitCost { get; set; }
    public decimal RevalAmount { get; set; }
    public string GlDocNo { get; set; } = "";
    public string Reason { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Physical stock count worksheet owned by Warehouse operations (posts variances via Inventory).</summary>
public sealed class PhysCount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string CountNo { get; set; } = "";
    public string LocationCode { get; set; } = "";
    public DateOnly CountDate { get; set; }
    public PhysCountStatus Status { get; set; } = PhysCountStatus.Open;
    public string Notes { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public int Version { get; set; }

    public List<PhysCountLine> Lines { get; set; } = [];
}

public sealed class PhysCountLine
{
    public int Id { get; set; }
    public int PhysCountId { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal QtyExpected { get; set; }
    public decimal QtyCounted { get; set; }
    public decimal QtyVariance => QtyCounted - QtyExpected;

    public PhysCount? PhysCount { get; set; }
}
