using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Domain.Service;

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

/// Customer equipment / installed service item master card with separate parts and labor warranty windows.
public sealed class ServiceItem : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string ItemCode { get; set; } = "";
    public string CustomerCode { get; set; } = "";
    public DateTime InstallDate { get; set; } = DateTime.UtcNow.Date;
    public DateTime? WarrantyPartsUntil { get; set; }
    public DateTime? WarrantyLaborUntil { get; set; }
    public ServiceItemStatus Status { get; set; } = ServiceItemStatus.Installed;

    public ServiceItem Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        SerialNo = SerialNo,
        ItemCode = ItemCode,
        CustomerCode = CustomerCode,
        InstallDate = InstallDate,
        WarrantyPartsUntil = WarrantyPartsUntil,
        WarrantyLaborUntil = WarrantyLaborUntil,
        Status = Status
    };
}

/// Loaner equipment master record lent to customers while their equipment is being serviced.
public sealed class LoanerItem : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public int? CurrentlyLentToOrderId { get; set; }
    public LoanerStatus Status { get; set; } = LoanerStatus.Available;

    public LoanerItem Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        SerialNo = SerialNo,
        CurrentlyLentToOrderId = CurrentlyLentToOrderId,
        Status = Status
    };
}

/// One monthly unearned revenue deferral installment on a signed Service Contract.
public sealed class ServiceDeferralEntry
{
    public DateTime PeriodDate { get; set; }
    public decimal Amount { get; set; }
    public bool Recognized { get; set; }
    public string? GlDocNo { get; set; }

    public ServiceDeferralEntry Clone() => new()
    {
        PeriodDate = PeriodDate,
        Amount = Amount,
        Recognized = Recognized,
        GlDocNo = GlDocNo
    };
}

/// Recurring maintenance / SLA Service Contract with monthly revenue deferral schedule.
public sealed class ServiceContract
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public string CustomerCode { get; set; } = "";
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public decimal AnnualAmount { get; set; }
    public int BillingMonths { get; set; } = 12;
    public ServiceContractStatus Status { get; set; } = ServiceContractStatus.Quote;
    public List<ServiceDeferralEntry> Deferrals { get; set; } = [];

    public ServiceContract Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        CustomerCode = CustomerCode,
        StartDate = StartDate,
        EndDate = EndDate,
        AnnualAmount = AnnualAmount,
        BillingMonths = BillingMonths,
        Status = Status,
        Deferrals = Deferrals.Select(d => d.Clone()).ToList()
    };
}

/// Billable or warranty-covered line item on a field Service Order.
public sealed class ServiceOrderLine
{
    public ServiceOrderLineKind Kind { get; set; } = ServiceOrderLineKind.Labor;
    public string Description { get; set; } = "";
    public decimal Qty { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public bool CoveredByWarranty { get; set; }

    public ServiceOrderLine Clone() => new()
    {
        Kind = Kind,
        Description = Description,
        Qty = Qty,
        UnitPrice = UnitPrice,
        CoveredByWarranty = CoveredByWarranty
    };
}

/// After-sales field Service Order tracking SLA targets, dispatch, loaners, warranty coverage, and invoicing.
public sealed class ServiceOrder
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string No { get; set; } = "";
    public string CustomerCode { get; set; } = "";
    public int? ServiceItemId { get; set; }
    public ServicePriority Priority { get; set; } = ServicePriority.Normal;
    public decimal SlaResponseHours { get; set; } = 24m;
    public decimal SlaResolveHours { get; set; } = 72m;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RespondedAtUtc { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public string? AssignedTechnician { get; set; }
    public int? LoanerItemId { get; set; }
    public ServiceOrderStatus Status { get; set; } = ServiceOrderStatus.Open;
    public List<ServiceOrderLine> Lines { get; set; } = [];
    public string? InvoicedGlDocNo { get; set; }

    public ServiceOrder Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        No = No,
        CustomerCode = CustomerCode,
        ServiceItemId = ServiceItemId,
        Priority = Priority,
        SlaResponseHours = SlaResponseHours,
        SlaResolveHours = SlaResolveHours,
        CreatedAtUtc = CreatedAtUtc,
        RespondedAtUtc = RespondedAtUtc,
        ResolvedAtUtc = ResolvedAtUtc,
        AssignedTechnician = AssignedTechnician,
        LoanerItemId = LoanerItemId,
        Status = Status,
        Lines = Lines.Select(l => l.Clone()).ToList(),
        InvoicedGlDocNo = InvoicedGlDocNo
    };
}

/// Repository port for After-Sales Service Items, Loaners, Contracts, and Service Orders.
public interface IServiceManagementStore
{
    // Service Items
    IReadOnlyList<ServiceItem> ListServiceItems(int bookId, string? customerCode = null);
    ServiceItem? FindServiceItemById(int bookId, int id);
    ServiceItem? FindServiceItemByCode(int bookId, string code);
    bool ServiceItemCodeExists(int bookId, string code, int excludeId = 0);
    ServiceItem AddServiceItem(ServiceItem item);
    ServiceItem UpdateServiceItem(ServiceItem item);

    // Loaners
    IReadOnlyList<LoanerItem> ListLoaners(int bookId);
    LoanerItem? FindLoanerById(int bookId, int id);
    LoanerItem? FindLoanerByCode(int bookId, string code);
    bool LoanerCodeExists(int bookId, string code, int excludeId = 0);
    LoanerItem AddLoaner(LoanerItem loaner);
    LoanerItem UpdateLoaner(LoanerItem loaner);

    // Service Contracts
    IReadOnlyList<ServiceContract> ListContracts(int bookId, string? customerCode = null, ServiceContractStatus? status = null);
    ServiceContract? FindContractById(int bookId, int id);
    ServiceContract? FindContractByNo(int bookId, string no);
    ServiceContract AddContract(ServiceContract contract);
    ServiceContract UpdateContract(ServiceContract contract);

    // Service Orders
    IReadOnlyList<ServiceOrder> ListOrders(int bookId, string? customerCode = null, ServiceOrderStatus? status = null);
    ServiceOrder? FindOrderById(int bookId, int id);
    ServiceOrder? FindOrderByNo(int bookId, string no);
    ServiceOrder AddOrder(ServiceOrder order);
    ServiceOrder UpdateOrder(ServiceOrder order);
}
