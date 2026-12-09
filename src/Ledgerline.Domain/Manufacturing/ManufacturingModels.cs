using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Domain.Manufacturing;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BomStatus
{
    New = 0,
    Certified = 1,
    Closed = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProductionOrderStatus
{
    Planned = 0,
    FirmPlanned = 1,
    Released = 2,
    Finished = 3,
    Cancelled = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MrpAction
{
    Purchase = 0,
    Produce = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SubcontractOrderStatus
{
    Open = 0,
    Sent = 1,
    Received = 2,
    Settled = 3,
    Cancelled = 4
}

/// Component line inside a multi-version Production BOM.
public sealed class ProductionBomLine
{
    public string ComponentItemCode { get; set; } = "";
    public decimal QtyPer { get; set; }
    public decimal ScrapPct { get; set; }

    public ProductionBomLine Clone() => new()
    {
        ComponentItemCode = ComponentItemCode,
        QtyPer = QtyPer,
        ScrapPct = ScrapPct
    };
}

/// Multi-version, effective-dated Production Bill of Materials (BOM).
public sealed class ProductionBom
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Version { get; set; } = "V1";
    public string ParentItemCode { get; set; } = "";
    public BomStatus Status { get; set; } = BomStatus.New;
    public DateTime EffectiveFrom { get; set; }
    public List<ProductionBomLine> Lines { get; set; } = [];

    public ProductionBom Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Version = Version,
        ParentItemCode = ParentItemCode,
        Status = Status,
        EffectiveFrom = EffectiveFrom,
        Lines = Lines.Select(l => l.Clone()).ToList()
    };
}

/// Manufacturing Work Center master record with daily capacity and standard direct/overhead costing rates.
public sealed class WorkCenter : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal CapacityMinutesPerDay { get; set; } = 480m;
    public decimal DirectCostPerMinute { get; set; }
    public decimal OverheadRatePct { get; set; }
    public bool Blocked { get; set; }

    public WorkCenter Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        CapacityMinutesPerDay = CapacityMinutesPerDay,
        DirectCostPerMinute = DirectCostPerMinute,
        OverheadRatePct = OverheadRatePct,
        Blocked = Blocked
    };
}

/// Single operation step inside a Manufacturing Routing.
public sealed class RoutingOperation
{
    public int OpNo { get; set; }
    public string WorkCenterCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal SetupMinutes { get; set; }
    public decimal RunMinutesPerUnit { get; set; }
    public bool IsSubcontracted { get; set; }
    public decimal SubcontractUnitFee { get; set; }

    public RoutingOperation Clone() => new()
    {
        OpNo = OpNo,
        WorkCenterCode = WorkCenterCode,
        Description = Description,
        SetupMinutes = SetupMinutes,
        RunMinutesPerUnit = RunMinutesPerUnit,
        IsSubcontracted = IsSubcontracted,
        SubcontractUnitFee = SubcontractUnitFee
    };
}

/// Versioned Manufacturing Routing header containing ordered operations.
public sealed class Routing
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Version { get; set; } = "V1";
    public BomStatus Status { get; set; } = BomStatus.New;
    public List<RoutingOperation> Operations { get; set; } = [];

    public Routing Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Version = Version,
        Status = Status,
        Operations = Operations.Select(o => o.Clone()).ToList()
    };
}

/// Production Order tracking lifecycle, shopfloor actuals, standard cost, variance, and G/L finish voucher.
public sealed class ProductionOrder
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public ProductionOrderStatus Status { get; set; } = ProductionOrderStatus.Planned;
    public string ItemCode { get; set; } = "";
    public string BomCode { get; set; } = "";
    public string? RoutingCode { get; set; }
    public string LocationCode { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal QtyCompleted { get; set; }
    public decimal QtyScrapped { get; set; }
    public DateTime DueDate { get; set; }
    public decimal StandardUnitCost { get; set; }
    public decimal ActualMaterialCost { get; set; }
    public decimal ActualCapacityCost { get; set; }
    public decimal SubcontractCost { get; set; }
    public decimal TotalVariance { get; set; }
    public List<int> ConsumedIleNos { get; set; } = [];
    public List<string> ConsumptionDocNos { get; set; } = [];
    public string? OutputDocNo { get; set; }
    public string? FinishedGlDocNo { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ProductionOrder Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        Status = Status,
        ItemCode = ItemCode,
        BomCode = BomCode,
        RoutingCode = RoutingCode,
        LocationCode = LocationCode,
        Quantity = Quantity,
        QtyCompleted = QtyCompleted,
        QtyScrapped = QtyScrapped,
        DueDate = DueDate,
        StandardUnitCost = StandardUnitCost,
        ActualMaterialCost = ActualMaterialCost,
        ActualCapacityCost = ActualCapacityCost,
        SubcontractCost = SubcontractCost,
        TotalVariance = TotalVariance,
        ConsumedIleNos = ConsumedIleNos.ToList(),
        ConsumptionDocNos = ConsumptionDocNos.ToList(),
        OutputDocNo = OutputDocNo,
        FinishedGlDocNo = FinishedGlDocNo,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Actionable net material shortage suggestion produced by the multi-level MRP engine.
public sealed class MrpSuggestion
{
    public string ItemCode { get; set; } = "";
    public decimal OnHandQty { get; set; }
    public decimal GrossDemandQty { get; set; }
    public decimal ScheduledSupplyQty { get; set; }
    public decimal ScheduledReceiptQty { get; set; }
    public decimal SafetyStockQty { get; set; }
    public decimal NetShortageQty { get; set; }
    public MrpAction Action { get; set; } = MrpAction.Purchase;
    public decimal SuggestedQty { get; set; }
    public DateTime DueDate { get; set; }
    public int LeadTimeDays { get; set; }
    public DateTime? ReleaseDate { get; set; }
}

/// External subcontracting order linked to a production order operation and vendor settlement voucher.
public sealed class SubcontractOrder
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public int ProductionOrderId { get; set; }
    public string VendorCode { get; set; } = "";
    public int OperationNo { get; set; }
    public decimal QtySent { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal UnitFee { get; set; }
    public decimal TotalFee { get; set; }
    public string? SettledGlDocNo { get; set; }
    public SubcontractOrderStatus Status { get; set; } = SubcontractOrderStatus.Open;

    public SubcontractOrder Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        ProductionOrderId = ProductionOrderId,
        VendorCode = VendorCode,
        OperationNo = OperationNo,
        QtySent = QtySent,
        QtyReceived = QtyReceived,
        UnitFee = UnitFee,
        TotalFee = TotalFee,
        SettledGlDocNo = SettledGlDocNo,
        Status = Status
    };
}
