using System.Text.Json.Serialization;

namespace Ledgerline.Domain.TradeExt;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TradeSide
{
    Sales = 0,
    Purchase = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlanketOrderStatus
{
    Open = 0,
    Released = 1,
    Closed = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequisitionStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    Converted = 3,
    Rejected = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DropShipmentStatus
{
    Linked = 0,
    Fulfilled = 1
}

/// Long-term Sales or Purchase framework agreement from which partial trade orders are released (call-offs).
public sealed class BlanketOrder
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public TradeSide Side { get; set; }
    public string No { get; set; } = "";
    public string ContactCode { get; set; } = "";
    public string Currency { get; set; } = "";
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public BlanketOrderStatus Status { get; set; } = BlanketOrderStatus.Open;
    public string Description { get; set; } = "";
    public List<BlanketOrderLine> Lines { get; set; } = [];
    public List<string> ReleasedOrderNos { get; set; } = [];
    public int CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public BlanketOrder Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Side = Side,
        No = No,
        ContactCode = ContactCode,
        Currency = Currency,
        ValidFrom = ValidFrom,
        ValidTo = ValidTo,
        Status = Status,
        Description = Description,
        Lines = Lines.Select(l => l.Clone()).ToList(),
        ReleasedOrderNos = [.. ReleasedOrderNos],
        CreatedByUserId = CreatedByUserId,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// One call-off line on a <see cref="BlanketOrder"/> tracking cumulative released quantity and target order numbers.
public sealed class BlanketOrderLine
{
    public int LineNo { get; set; }
    public string ItemCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal QtyReleased { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public List<string> ReleasedOrderNos { get; set; } = [];

    [JsonIgnore]
    public decimal RemainingQty => Qty - QtyReleased;

    public BlanketOrderLine Clone() => new()
    {
        LineNo = LineNo,
        ItemCode = ItemCode,
        Description = Description,
        Qty = Qty,
        QtyReleased = QtyReleased,
        UnitPrice = UnitPrice,
        DiscountPct = DiscountPct,
        ReleasedOrderNos = [.. ReleasedOrderNos]
    };
}

/// Internal procurement requisition supporting submission, approval/rejection, and carry-out to Purchase Orders.
public sealed class PurchaseRequisition
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public int RequesterUserId { get; set; }
    public DateTime NeededByDate { get; set; }
    public string Department { get; set; } = "";
    public RequisitionStatus Status { get; set; } = RequisitionStatus.Draft;
    public string Notes { get; set; } = "";
    public int? ApproverUserId { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public List<RequisitionLine> Lines { get; set; } = [];
    public List<string> ConvertedPoNos { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public PurchaseRequisition Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        RequesterUserId = RequesterUserId,
        NeededByDate = NeededByDate,
        Department = Department,
        Status = Status,
        Notes = Notes,
        ApproverUserId = ApproverUserId,
        ApprovedAtUtc = ApprovedAtUtc,
        RejectionReason = RejectionReason,
        Lines = Lines.Select(l => l.Clone()).ToList(),
        ConvertedPoNos = [.. ConvertedPoNos],
        CreatedAtUtc = CreatedAtUtc
    };
}

/// One replenishment line inside a <see cref="PurchaseRequisition"/>.
public sealed class RequisitionLine
{
    public int LineNo { get; set; }
    public string ItemCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public string PreferredVendorCode { get; set; } = "";
    public decimal EstimatedUnitCost { get; set; }
    public string Currency { get; set; } = "";
    public string? ConvertedPoNo { get; set; }

    public RequisitionLine Clone() => new()
    {
        LineNo = LineNo,
        ItemCode = ItemCode,
        Description = Description,
        Qty = Qty,
        PreferredVendorCode = PreferredVendorCode,
        EstimatedUnitCost = EstimatedUnitCost,
        Currency = Currency,
        ConvertedPoNo = ConvertedPoNo
    };
}

/// Direct SO <-> PO link for drop-shipment procurement and back-to-back fulfillment posting.
public sealed class DropShipmentLink
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string SalesOrderNo { get; set; } = "";
    public string PurchaseOrderNo { get; set; } = "";
    public string CustomerCode { get; set; } = "";
    public string VendorCode { get; set; } = "";
    public string ItemCode { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal UnitPrice { get; set; }
    public string Currency { get; set; } = "";
    public string? LocationCode { get; set; }
    public DropShipmentStatus Status { get; set; } = DropShipmentStatus.Linked;
    public string? PostedPurchaseDocNo { get; set; }
    public string? PostedSalesDocNo { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? FulfilledAtUtc { get; set; }

    public DropShipmentLink Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        SalesOrderNo = SalesOrderNo,
        PurchaseOrderNo = PurchaseOrderNo,
        CustomerCode = CustomerCode,
        VendorCode = VendorCode,
        ItemCode = ItemCode,
        Qty = Qty,
        UnitCost = UnitCost,
        UnitPrice = UnitPrice,
        Currency = Currency,
        LocationCode = LocationCode,
        Status = Status,
        PostedPurchaseDocNo = PostedPurchaseDocNo,
        PostedSalesDocNo = PostedSalesDocNo,
        CreatedByUserId = CreatedByUserId,
        CreatedAtUtc = CreatedAtUtc,
        FulfilledAtUtc = FulfilledAtUtc
    };
}

/// Quantity-tiered, date-ranged, currency- and party-scoped pricing & line discount rule.
public sealed class TieredPriceRule
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public TradeSide Side { get; set; }
    public string ItemCode { get; set; } = "";
    /// Null or blank applies to all customers/vendors on this side.
    public string? ContactCode { get; set; }
    public decimal MinQty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineDiscountPct { get; set; }
    /// Null or blank matches any currency / book LCY.
    public string? Currency { get; set; }
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public int Priority { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public TieredPriceRule Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Side = Side,
        ItemCode = ItemCode,
        ContactCode = ContactCode,
        MinQty = MinQty,
        UnitPrice = UnitPrice,
        LineDiscountPct = LineDiscountPct,
        Currency = Currency,
        ValidFrom = ValidFrom,
        ValidTo = ValidTo,
        Priority = Priority,
        Active = Active,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Resolved best-price quotation output across eligible <see cref="TieredPriceRule"/> entries and fallbacks.
public sealed record PriceQuoteResult(
    TradeSide Side,
    string ItemCode,
    string? ContactCode,
    decimal Qty,
    DateTime Date,
    string Currency,
    bool Matched,
    int? MatchedRuleId,
    decimal GrossUnitPrice,
    decimal LineDiscountPct,
    decimal EffectiveNetUnitPrice,
    decimal LineTotal,
    string Source);

/// Audit record of an undone uninvoiced order fulfillment movement.
public sealed class FulfillmentUndoRecord
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public TradeSide Side { get; set; }
    public string OrderNo { get; set; } = "";
    public int LineNo { get; set; }
    public string ItemCode { get; set; } = "";
    public decimal QtyUndone { get; set; }
    public string? CompensatingDocNo { get; set; }
    public string Reason { get; set; } = "";
    public DateTime UndoneAtUtc { get; set; } = DateTime.UtcNow;
    public int ActorUserId { get; set; }

    public FulfillmentUndoRecord Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Side = Side,
        OrderNo = OrderNo,
        LineNo = LineNo,
        ItemCode = ItemCode,
        QtyUndone = QtyUndone,
        CompensatingDocNo = CompensatingDocNo,
        Reason = Reason,
        UndoneAtUtc = UndoneAtUtc,
        ActorUserId = ActorUserId
    };
}

/// Book-scoped repository port for Advanced Trade & Procurement extensions.
public interface ITradeExtStore
{
    // Blanket orders
    IReadOnlyList<BlanketOrder> ListBlanketOrders(int bookId);
    BlanketOrder? FindBlanketOrder(int bookId, int id);
    BlanketOrder? FindBlanketOrderByNo(int bookId, string no);
    BlanketOrder AddBlanketOrder(BlanketOrder order);
    BlanketOrder UpdateBlanketOrder(BlanketOrder order);

    // Purchase requisitions
    IReadOnlyList<PurchaseRequisition> ListRequisitions(int bookId);
    PurchaseRequisition? FindRequisition(int bookId, int id);
    PurchaseRequisition? FindRequisitionByNo(int bookId, string no);
    PurchaseRequisition AddRequisition(PurchaseRequisition requisition);
    PurchaseRequisition UpdateRequisition(PurchaseRequisition requisition);

    // Drop shipment links
    IReadOnlyList<DropShipmentLink> ListDropShipments(int bookId);
    DropShipmentLink? FindDropShipment(int bookId, int id);
    DropShipmentLink AddDropShipment(DropShipmentLink link);
    DropShipmentLink UpdateDropShipment(DropShipmentLink link);

    // Tiered price rules
    IReadOnlyList<TieredPriceRule> ListPriceRules(int bookId);
    TieredPriceRule? FindPriceRule(int bookId, int id);
    TieredPriceRule AddPriceRule(TieredPriceRule rule);
    TieredPriceRule UpdatePriceRule(TieredPriceRule rule);
    bool DeletePriceRule(int bookId, int id);

    // Fulfillment undo records
    IReadOnlyList<FulfillmentUndoRecord> ListFulfillmentUndos(int bookId, string? orderNo = null);
    FulfillmentUndoRecord AddFulfillmentUndo(FulfillmentUndoRecord record);
}
