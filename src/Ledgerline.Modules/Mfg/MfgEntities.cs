using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Mfg;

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

/// <summary>Multi-version, effective-dated Production Bill of Materials (BOM).</summary>
public sealed class ProductionBom : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string VersionCode { get; set; } = "V1";
    public int ParentItemId { get; set; }
    public BomStatus Status { get; set; } = BomStatus.New;
    public DateOnly EffectiveFrom { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<ProductionBomLine> Lines { get; set; } = [];
}

public sealed class ProductionBomLine
{
    public int Id { get; set; }
    public int ProductionBomId { get; set; }
    public int LineNo { get; set; }
    public int ComponentItemId { get; set; }
    public decimal QtyPer { get; set; }
    public decimal ScrapPct { get; set; }
    public ProductionBom? Bom { get; set; }
}

/// <summary>Manufacturing Work Center master record with daily capacity and direct/overhead costing rates.</summary>
public sealed class WorkCenter : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal CapacityMinutesPerDay { get; set; } = 480m;
    public decimal DirectCostPerMinute { get; set; }
    public decimal OverheadRatePct { get; set; }
    public int? AppliedOverheadAccountId { get; set; }
    public bool Blocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

/// <summary>Versioned Manufacturing Routing header containing ordered operations.</summary>
public sealed class Routing : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string VersionCode { get; set; } = "V1";
    public BomStatus Status { get; set; } = BomStatus.New;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<RoutingOperation> Operations { get; set; } = [];
}

public sealed class RoutingOperation
{
    public int Id { get; set; }
    public int RoutingId { get; set; }
    public int OpNo { get; set; }
    public string WorkCenterCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal SetupMinutes { get; set; }
    public decimal RunMinutesPerUnit { get; set; }
    public bool IsSubcontracted { get; set; }
    public decimal SubcontractUnitFee { get; set; }
    public Routing? Routing { get; set; }
}

/// <summary>Production Order tracking lifecycle, shopfloor actuals, standard cost, variance, and G/L finish voucher.</summary>
public sealed class ProductionOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public ProductionOrderStatus Status { get; set; } = ProductionOrderStatus.Planned;
    public int ItemId { get; set; }
    public int? BomId { get; set; }
    public int? RoutingId { get; set; }
    public string LocationCode { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal QtyCompleted { get; set; }
    public decimal QtyScrapped { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal StandardUnitCost { get; set; }
    public decimal ActualMaterialCost { get; set; }
    public decimal ActualCapacityCost { get; set; }
    public decimal SubcontractCost { get; set; }
    public decimal TotalVariance { get; set; }
    public string? OutputDocNo { get; set; }
    public string? FinishedGlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

/// <summary>External subcontracting order linked to a production order operation and vendor settlement.</summary>
public sealed class SubcontractOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public int ProductionOrderId { get; set; }
    public int VendorId { get; set; }
    public int OperationNo { get; set; }
    public decimal QtySent { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal UnitFee { get; set; }
    public decimal TotalFee { get; set; }
    public string? SettledGlDocNo { get; set; }
    public SubcontractOrderStatus Status { get; set; } = SubcontractOrderStatus.Open;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

/// <summary>Actionable net material shortage suggestion produced by the MRP engine.</summary>
public sealed record MrpSuggestion(
    int ItemId,
    string ItemNo,
    decimal OnHandQty,
    decimal GrossDemandQty,
    decimal ScheduledSupplyQty,
    decimal NetShortageQty,
    MrpAction Action,
    decimal SuggestedQty,
    DateOnly DueDate);
