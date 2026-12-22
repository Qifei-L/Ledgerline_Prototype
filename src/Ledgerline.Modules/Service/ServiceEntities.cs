using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Service;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServicePriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceOrderStatus
{
    Open = 0,
    Dispatched = 1,
    InProgress = 2,
    Resolved = 3,
    Invoiced = 4,
    Cancelled = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceContractStatus
{
    Quote = 0,
    Signed = 1,
    Expired = 2,
    Cancelled = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceItemStatus
{
    Installed = 0,
    TemporarilyInstalled = 1,
    Defective = 2,
    Own = 3,
    Loaned = 4,
    Retired = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LoanerStatus
{
    Available = 0,
    Lent = 1,
    Maintenance = 2,
    Retired = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceOrderLineKind
{
    Labor = 0,
    Part = 1,
    Fee = 2
}

/// <summary>Installed customer equipment / service item master card with parts & labor warranty windows.</summary>
public sealed class ServiceItem : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public int? ItemId { get; set; }
    public int CustomerId { get; set; }
    public DateOnly InstallDate { get; set; }
    public DateOnly? WarrantyPartsUntil { get; set; }
    public DateOnly? WarrantyLaborUntil { get; set; }
    public ServiceItemStatus Status { get; set; } = ServiceItemStatus.Installed;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

/// <summary>Loaner equipment master record lent to customers while equipment is serviced.</summary>
public sealed class LoanerItem : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public int? CurrentlyLentToOrderId { get; set; }
    public LoanerStatus Status { get; set; } = LoanerStatus.Available;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
}

/// <summary>Recurring maintenance / SLA Service Contract with monthly unearned revenue deferral schedule.</summary>
public sealed class ServiceContract : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ContractNo { get; set; } = "";
    public int CustomerId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public decimal AnnualAmount { get; set; }
    public int BillingMonths { get; set; } = 12;
    public int? DeferredRevenueAccountId { get; set; }
    public int? ServiceRevenueAccountId { get; set; }
    public ServiceContractStatus Status { get; set; } = ServiceContractStatus.Quote;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<ServiceDeferralEntry> Deferrals { get; set; } = [];
}

public sealed class ServiceDeferralEntry
{
    public int Id { get; set; }
    public int ServiceContractId { get; set; }
    public int InstallmentNo { get; set; }
    public DateOnly PeriodDate { get; set; }
    public decimal Amount { get; set; }
    public bool Recognized { get; set; }
    public string? GlDocNo { get; set; }
    public ServiceContract? Contract { get; set; }
}

/// <summary>After-sales field Service Order tracking SLA targets, dispatch, loaners, warranty coverage, and invoicing.</summary>
public sealed class ServiceOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public int CustomerId { get; set; }
    public int? ServiceItemId { get; set; }
    public ServicePriority Priority { get; set; } = ServicePriority.Normal;
    public decimal SlaResponseHours { get; set; } = 24m;
    public decimal SlaResolveHours { get; set; } = 72m;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RespondedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? AssignedTechnician { get; set; }
    public int? LoanerItemId { get; set; }
    public ServiceOrderStatus Status { get; set; } = ServiceOrderStatus.Open;
    public string? InvoicedGlDocNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public int Version { get; set; }
    public List<ServiceOrderLine> Lines { get; set; } = [];
}

public sealed class ServiceOrderLine
{
    public int Id { get; set; }
    public int ServiceOrderId { get; set; }
    public int LineNo { get; set; }
    public ServiceOrderLineKind Kind { get; set; } = ServiceOrderLineKind.Labor;
    public string Description { get; set; } = "";
    public decimal Qty { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public bool CoveredByWarranty { get; set; }
    public ServiceOrder? ServiceOrder { get; set; }
}
