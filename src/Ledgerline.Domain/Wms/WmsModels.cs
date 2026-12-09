using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Domain.Wms;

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

/// Warehouse bin master record inside a location (BC Table 7354).
/// Immutable system Id primary key; Code is the normalized bin code unique per (BookId, LocationCode).
public sealed class WarehouseBin : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string LocationCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public BinZoneType ZoneType { get; set; } = BinZoneType.Storage;
    /// Maximum quantity capacity of the bin (0 = unlimited).
    public decimal CapacityQty { get; set; }
    public bool Blocked { get; set; }

    public WarehouseBin Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        LocationCode = LocationCode,
        Code = Code,
        Name = Name,
        ZoneType = ZoneType,
        CapacityQty = CapacityQty,
        Blocked = Blocked
    };
}

/// Live quantity balance for an item (and optional lot) inside a warehouse bin (BC Table 7302 / Warehouse Entry balance).
public sealed class BinContent
{
    public int BookId { get; set; }
    public string LocationCode { get; set; } = "";
    public string BinCode { get; set; } = "";
    public string ItemCode { get; set; } = "";
    public string? LotNo { get; set; }
    public decimal Qty { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public BinContent Clone() => new()
    {
        BookId = BookId,
        LocationCode = LocationCode,
        BinCode = BinCode,
        ItemCode = ItemCode,
        LotNo = LotNo,
        Qty = Qty,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// One movement line inside a <see cref="WarehouseActivity"/> (BC Table 5767 paired Take/Place leg).
public sealed class WarehouseActivityLine
{
    public int LineNo { get; set; }
    public string ItemCode { get; set; } = "";
    public string? LotNo { get; set; }
    public string SourceBinCode { get; set; } = "";
    public string DestBinCode { get; set; } = "";
    public decimal Qty { get; set; }

    public WarehouseActivityLine Clone() => new()
    {
        LineNo = LineNo,
        ItemCode = ItemCode,
        LotNo = LotNo,
        SourceBinCode = SourceBinCode,
        DestBinCode = DestBinCode,
        Qty = Qty
    };
}

/// Warehouse Put-away, Pick, or Movement activity document (BC Table 5766).
public sealed class WarehouseActivity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public WmsActivityType Type { get; set; }
    public string LocationCode { get; set; } = "";
    public WmsActivityStatus Status { get; set; } = WmsActivityStatus.Open;
    public string SourceDocNo { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RegisteredAtUtc { get; set; }
    public List<WarehouseActivityLine> Lines { get; set; } = [];

    public WarehouseActivity Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        Type = Type,
        LocationCode = LocationCode,
        Status = Status,
        SourceDocNo = SourceDocNo,
        CreatedAtUtc = CreatedAtUtc,
        RegisteredAtUtc = RegisteredAtUtc,
        Lines = Lines.Select(l => l.Clone()).ToList()
    };
}

/// One item line on a two-step <see cref="TransferOrder"/> (BC Table 5741).
public sealed class TransferOrderLine
{
    public int LineNo { get; set; }
    public string ItemCode { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal QtyShipped { get; set; }
    public decimal QtyReceived { get; set; }
    public string? ShippedDocNo { get; set; }
    public string? ReceivedDocNo { get; set; }

    public decimal OutstandingQty => Qty - QtyShipped;
    public decimal QtyInTransit => QtyShipped - QtyReceived;

    public TransferOrderLine Clone() => new()
    {
        LineNo = LineNo,
        ItemCode = ItemCode,
        Qty = Qty,
        QtyShipped = QtyShipped,
        QtyReceived = QtyReceived,
        ShippedDocNo = ShippedDocNo,
        ReceivedDocNo = ReceivedDocNo
    };
}

/// Two-step multi-line warehouse Transfer Order with an explicit In-Transit location (BC Table 5740).
public sealed class TransferOrder
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public string FromLocationCode { get; set; } = "";
    public string InTransitLocationCode { get; set; } = "";
    public string ToLocationCode { get; set; } = "";
    public DateTime ShipmentDate { get; set; }
    public DateTime ReceiptDate { get; set; }
    public TransferOrderStatus Status { get; set; } = TransferOrderStatus.Open;
    public string Memo { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<TransferOrderLine> Lines { get; set; } = [];

    public TransferOrder Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        FromLocationCode = FromLocationCode,
        InTransitLocationCode = InTransitLocationCode,
        ToLocationCode = ToLocationCode,
        ShipmentDate = ShipmentDate,
        ReceiptDate = ReceiptDate,
        Status = Status,
        Memo = Memo,
        CreatedAtUtc = CreatedAtUtc,
        Lines = Lines.Select(l => l.Clone()).ToList()
    };
}

/// Posted Inventory Revaluation record adjusting unit cost and posting a balanced G/L variance voucher (BC Report 5899).
public sealed class InventoryRevaluation
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public DateTime PostingDate { get; set; }
    public string ItemCode { get; set; } = "";
    public decimal QtyOnHand { get; set; }
    public decimal OldUnitCost { get; set; }
    public decimal NewUnitCost { get; set; }
    public decimal RevalAmount { get; set; }
    public string GlDocNo { get; set; } = "";
    public string Reason { get; set; } = "";
    public int CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public InventoryRevaluation Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        PostingDate = PostingDate,
        ItemCode = ItemCode,
        QtyOnHand = QtyOnHand,
        OldUnitCost = OldUnitCost,
        NewUnitCost = NewUnitCost,
        RevalAmount = RevalAmount,
        GlDocNo = GlDocNo,
        Reason = Reason,
        CreatedByUserId = CreatedByUserId,
        CreatedAtUtc = CreatedAtUtc
    };
}
