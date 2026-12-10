using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Service;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Service;

// ---------- Request & Response DTOs ----------

public sealed record CreateServiceItemReq(
    string? Code,
    string Name,
    string ItemCode,
    string CustomerCode,
    string? SerialNo = null,
    DateTime? InstallDate = null,
    DateTime? WarrantyPartsUntil = null,
    DateTime? WarrantyLaborUntil = null,
    string? Status = null);

public sealed record UpdateServiceItemReq(
    string? Name = null,
    string? SerialNo = null,
    string? ItemCode = null,
    string? CustomerCode = null,
    DateTime? InstallDate = null,
    DateTime? WarrantyPartsUntil = null,
    DateTime? WarrantyLaborUntil = null,
    string? Status = null);

public sealed record WarrantyCheckResult(
    int ServiceItemId,
    string ServiceItemCode,
    DateTime AsOfDate,
    DateTime InstallDate,
    DateTime? WarrantyPartsUntil,
    DateTime? WarrantyLaborUntil,
    bool PartsCovered,
    bool LaborCovered,
    bool AnyWarrantyActive,
    int PartsDaysRemaining,
    int LaborDaysRemaining);

public sealed record CreateLoanerReq(
    string? Code,
    string Name,
    string? SerialNo = null,
    string? Status = null);

public sealed record UpdateLoanerReq(
    string? Name = null,
    string? SerialNo = null,
    string? Status = null);

public sealed record LendLoanerReq(int ServiceOrderId);

public sealed record CreateServiceContractReq(
    string CustomerCode,
    DateTime StartDate,
    DateTime EndDate,
    decimal AnnualAmount,
    int BillingMonths = 12,
    string? No = null);

public sealed record SignServiceContractReq(
    bool PostPrepaidBilling = false,
    DateTime? PostingDate = null,
    string? ReceivablesAccountCode = null,
    string? DeferredRevenueAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record SignServiceContractResult(
    ServiceContract Contract,
    decimal TotalContractAmount,
    int DeferralPeriodsGenerated,
    string? PrepaidBillingGlDocNo);

public sealed record RecognizeDeferralReq(
    DateTime? UpToDate = null,
    DateTime? PostingDate = null,
    string? DeferredRevenueAccountCode = null,
    string? ServiceRevenueAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record RecognizeDeferralResult(
    ServiceContract Contract,
    DateTime UpToDate,
    int RecognizedPeriodsCount,
    decimal AmountRecognized,
    decimal RemainingDeferredAmount,
    string? GlDocNo);

public sealed record ServiceOrderLineReq(
    string Kind,
    string Description,
    decimal Qty = 1m,
    decimal UnitPrice = 0m,
    bool? CoveredByWarranty = null);

public sealed record CreateServiceOrderReq(
    string CustomerCode,
    int? ServiceItemId = null,
    string? Priority = null,
    decimal? SlaResponseHours = null,
    decimal? SlaResolveHours = null,
    List<ServiceOrderLineReq>? Lines = null,
    string? No = null,
    DateTime? CreatedAtUtc = null);

public sealed record DispatchServiceOrderReq(
    string AssignedTechnician,
    bool StartWork = false,
    DateTime? RespondedAtUtc = null);

public sealed record DispatchServiceOrderResult(
    ServiceOrder Order,
    decimal ResponseElapsedHours,
    bool ResponseSlaBreached);

public sealed record ResolveServiceOrderReq(
    DateTime? ResolvedAtUtc = null,
    List<ServiceOrderLineReq>? AdditionalLines = null);

public sealed record ResolveServiceOrderResult(
    ServiceOrder Order,
    decimal ResponseElapsedHours,
    decimal ResolveElapsedHours,
    bool ResponseSlaBreached,
    bool ResolveSlaBreached,
    bool SlaCompliant);

public sealed record InvoiceServiceOrderReq(
    DateTime? PostingDate = null,
    string? ReceivablesAccountCode = null,
    string? ServiceRevenueAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record InvoiceServiceOrderResult(
    ServiceOrder Order,
    decimal GrossAmount,
    decimal WarrantyDiscountAmount,
    decimal NetInvoicedAmount,
    string? InvoicedGlDocNo);

// ---------- Application Service ----------

/// After-Sales Service Management application service porting Service Items & Warranty checks,
/// Loaner equipment lending/return, Service Contracts with monthly revenue deferral schedules,
/// and Field Service Orders (warranty auto-application, dispatch, SLA compliance, and G/L invoicing).
/// Every method goes through BookCommandExecutor (permissions, this book's lock, saving, audit); what is returned is a copy.
public sealed class ServiceManagementService(
    IServiceManagementStore store,
    BookCommandExecutor exec)
{
    readonly object _opLock = new();

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes after-sales service records only; nothing is posted")));
    static ApprovalRequirement ServicePosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Service contract prepayment, deferred revenue recognition and service order invoicing vouchers keep the original no-approval behavior")));

    // ---------- Service Item CRUD & Warranty ----------

    public IReadOnlyList<ServiceItem> ListServiceItems(Caller caller, string? customerCode = null) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListServiceItems(caller.BookId, customerCode)));

    public ServiceItem GetServiceItem(Caller caller, int serviceItemId) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(store.FindServiceItemById(caller.BookId, serviceItemId)
            ?? throw new NotFoundDomainException(L.T("Service item does not exist: #{0}", serviceItemId))));

    public ServiceItem CreateServiceItem(Caller caller, CreateServiceItemReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceItemCreated, gl =>
    {
        var bookId = caller.BookId;
        if (req.WarrantyPartsUntil != null || req.WarrantyLaborUntil != null)
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, L.T("A service item cannot have a warranty period"));

        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Service item name"));
        var itemCode = AccessControlService.NormalizeRequired(req.ItemCode, L.T("Linked item code")).ToUpperInvariant();
        var customerCode = AccessControlService.NormalizeRequired(req.CustomerCode, L.T("Customer code"));
        var installDate = (req.InstallDate ?? exec.TodayInBook(bookId)).Date;
        var status = string.IsNullOrWhiteSpace(req.Status) ? ServiceItemStatus.Installed : ParseServiceItemStatus(req.Status);

        ValidateWarrantyDates(installDate, req.WarrantyPartsUntil, req.WarrantyLaborUntil);

        ServiceItem created;
        lock (_opLock)
        {
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextServiceItemCode(bookId)
                : NormalizeCode(req.Code, L.T("Service item no."));

            if (store.ServiceItemCodeExists(bookId, code))
                throw new ConflictDomainException(L.T("The service item no. already exists: {0}", code));

            created = store.AddServiceItem(new ServiceItem
            {
                BookId = bookId,
                Code = code,
                Name = name,
                SerialNo = req.SerialNo?.Trim() ?? "",
                ItemCode = itemCode,
                CustomerCode = customerCode,
                InstallDate = installDate,
                WarrantyPartsUntil = req.WarrantyPartsUntil?.Date,
                WarrantyLaborUntil = req.WarrantyLaborUntil?.Date,
                Status = status
            });
        }

        return Snapshot.Copy(created);
    }, r => r.Code);

    public ServiceItem UpdateServiceItem(Caller caller, int serviceItemId, UpdateServiceItemReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceItemUpdated, gl =>
    {
        if (req.WarrantyPartsUntil != null || req.WarrantyLaborUntil != null)
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, L.T("A service item cannot have a warranty period"));

        ServiceItem saved;
        lock (_opLock)
        {
            var item = store.FindServiceItemById(caller.BookId, serviceItemId)
                ?? throw new NotFoundDomainException(L.T("Service item does not exist: #{0}", serviceItemId));

            if (req.Name != null) item.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Service item name"));
            if (req.SerialNo != null) item.SerialNo = req.SerialNo.Trim();
            if (req.ItemCode != null) item.ItemCode = AccessControlService.NormalizeRequired(req.ItemCode, L.T("Linked item code")).ToUpperInvariant();
            if (req.CustomerCode != null) item.CustomerCode = AccessControlService.NormalizeRequired(req.CustomerCode, L.T("Customer code"));
            if (req.InstallDate is DateTime inst) item.InstallDate = inst.Date;
            if (req.WarrantyPartsUntil is DateTime wp) item.WarrantyPartsUntil = wp.Date;
            if (req.WarrantyLaborUntil is DateTime wl) item.WarrantyLaborUntil = wl.Date;
            if (req.Status != null) item.Status = ParseServiceItemStatus(req.Status);

            ValidateWarrantyDates(item.InstallDate, item.WarrantyPartsUntil, item.WarrantyLaborUntil);
            saved = store.UpdateServiceItem(item);
        }

        return Snapshot.Copy(saved);
    }, r => r.Code);

    public WarrantyCheckResult CheckWarranty(Caller caller, int serviceItemId, DateTime? asOfDate = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Warranty);
        var item = store.FindServiceItemById(caller.BookId, serviceItemId)
            ?? throw new NotFoundDomainException(L.T("Service item does not exist: #{0}", serviceItemId));

        var asOf = (asOfDate ?? exec.TodayInBook(caller.BookId)).Date;
        return EvaluateWarranty(item, asOf);
    });

    // ---------- Loaner CRUD & Lending / Return ----------

    public IReadOnlyList<LoanerItem> ListLoaners(Caller caller) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListLoaners(caller.BookId)));

    public LoanerItem CreateLoaner(Caller caller, CreateLoanerReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceLoanerCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Loaners);
        var bookId = caller.BookId;

        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Loaner name"));
        var status = string.IsNullOrWhiteSpace(req.Status) ? LoanerStatus.Available : ParseLoanerStatus(req.Status);
        if (status == LoanerStatus.Lent)
            throw new ArgumentException(L.T("A new loaner cannot be set to Lent directly; assign it to a service order through the lend interface"));

        LoanerItem created;
        lock (_opLock)
        {
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextLoanerCode(bookId)
                : NormalizeCode(req.Code, L.T("Loaner no."));

            if (store.LoanerCodeExists(bookId, code))
                throw new ConflictDomainException(L.T("The loaner no. already exists: {0}", code));

            created = store.AddLoaner(new LoanerItem
            {
                BookId = bookId,
                Code = code,
                Name = name,
                SerialNo = req.SerialNo?.Trim() ?? "",
                CurrentlyLentToOrderId = null,
                Status = status
            });
        }

        return Snapshot.Copy(created);
    }, r => r.Code);

    public LoanerItem UpdateLoaner(Caller caller, int loanerId, UpdateLoanerReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceLoanerUpdated, gl =>
    {
        LoanerItem saved;
        lock (_opLock)
        {
            var loaner = store.FindLoanerById(caller.BookId, loanerId)
                ?? throw new NotFoundDomainException(L.T("Loaner does not exist: #{0}", loanerId));

            if (req.Name != null) loaner.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Loaner name"));
            if (req.SerialNo != null) loaner.SerialNo = req.SerialNo.Trim();
            if (req.Status != null)
            {
                var next = ParseLoanerStatus(req.Status);
                if (loaner.CurrentlyLentToOrderId != null && next != LoanerStatus.Lent)
                    throw new ArgumentException(L.T("Loaner {0} is currently lent to service order #{1}; return it first", loaner.Code, loaner.CurrentlyLentToOrderId));
                if (next == LoanerStatus.Lent && loaner.CurrentlyLentToOrderId == null)
                    throw new ArgumentException(L.T("Assign the loaner to a service order through the lend interface"));
                loaner.Status = next;
            }

            saved = store.UpdateLoaner(loaner);
        }

        return Snapshot.Copy(saved);
    }, r => r.Code);

    public LoanerItem LendLoaner(Caller caller, int loanerId, LendLoanerReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceLoanerLent, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Loaners);
        var bookId = caller.BookId;

        LoanerItem savedLoaner;
        ServiceOrder linkedOrder;
        lock (_opLock)
        {
            var loaner = store.FindLoanerById(bookId, loanerId)
                ?? throw new NotFoundDomainException(L.T("Loaner does not exist: #{0}", loanerId));

            if (loaner.Status != LoanerStatus.Available || loaner.CurrentlyLentToOrderId != null)
                throw new ConflictDomainException(L.T("Loaner {0} cannot be lent right now (status: {1})", loaner.Code, loaner.Status));

            var order = store.FindOrderById(bookId, req.ServiceOrderId)
                ?? throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", req.ServiceOrderId));

            if (order.Status is ServiceOrderStatus.Resolved or ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ArgumentException(L.T("Service order {0} has status {1}; a loaner cannot be lent", order.No, order.Status));

            loaner.CurrentlyLentToOrderId = order.Id;
            loaner.Status = LoanerStatus.Lent;
            savedLoaner = store.UpdateLoaner(loaner);

            order.LoanerItemId = savedLoaner.Id;
            linkedOrder = store.UpdateOrder(order);
        }

        return (Loaner: Snapshot.Copy(savedLoaner), Order: linkedOrder.No);
    }, r => $"{r.Loaner.Code} → {r.Order}").Loaner;

    public LoanerItem ReturnLoaner(Caller caller, int loanerId) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceLoanerReturned, gl =>
    {
        LoanerItem savedLoaner;
        lock (_opLock)
        {
            var loaner = store.FindLoanerById(caller.BookId, loanerId)
                ?? throw new NotFoundDomainException(L.T("Loaner does not exist: #{0}", loanerId));

            if (loaner.Status != LoanerStatus.Lent || loaner.CurrentlyLentToOrderId == null)
                throw new ArgumentException(L.T("Loaner {0} is not lent; nothing to return", loaner.Code));

            loaner.CurrentlyLentToOrderId = null;
            loaner.Status = LoanerStatus.Available;
            savedLoaner = store.UpdateLoaner(loaner);
        }

        return Snapshot.Copy(savedLoaner);
    }, r => r.Code);

    // ---------- Service Contract CRUD, Sign & Revenue Deferral Recognition ----------

    public IReadOnlyList<ServiceContract> ListContracts(Caller caller, string? customerCode = null, string? status = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        ServiceContractStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseContractStatus(status);
        return Snapshot.CopyAll(store.ListContracts(caller.BookId, customerCode, parsed));
    });

    public ServiceContract GetContract(Caller caller, int contractId) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(store.FindContractById(caller.BookId, contractId)
            ?? throw new NotFoundDomainException(L.T("Service contract does not exist: #{0}", contractId))));

    public ServiceContract CreateContract(Caller caller, CreateServiceContractReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceContractCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.ServiceContracts);
        var bookId = caller.BookId;

        var customerCode = AccessControlService.NormalizeRequired(req.CustomerCode, L.T("Customer code"));
        if (req.EndDate.Date < req.StartDate.Date)
            throw new ArgumentException(L.T("The contract end date (EndDate) cannot be earlier than the start date (StartDate)"));
        if (req.AnnualAmount <= 0m)
            throw new ArgumentException(L.T("The annual contract amount (AnnualAmount) must be greater than 0"));
        if (req.BillingMonths <= 0 || req.BillingMonths > 120)
            throw new ArgumentException(L.T("The billing months (BillingMonths) must be between 1 and 120"));

        ServiceContract created;
        lock (_opLock)
        {
            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextContractNo(bookId)
                : NormalizeCode(req.No, L.T("Service contract no."));

            if (store.FindContractByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("The service contract no. already exists: {0}", no));

            created = store.AddContract(new ServiceContract
            {
                BookId = bookId,
                No = no,
                CustomerCode = customerCode,
                StartDate = req.StartDate.Date,
                EndDate = req.EndDate.Date,
                AnnualAmount = req.AnnualAmount,
                BillingMonths = req.BillingMonths,
                Status = ServiceContractStatus.Quote,
                Deferrals = []
            });
        }

        return Snapshot.Copy(created);
    }, r => r.No);

    /// Signs a Quote service contract and generates the monthly ServiceDeferralEntry schedule
    /// (absorbing exact rounding residual on the final month). Optionally posts prepaid billing to G/L.
    public SignServiceContractResult SignContract(Caller caller, int contractId, SignServiceContractReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, ServicePosting, AuditAction.ServiceContractSigned, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.ServiceContracts);
        var bookId = caller.BookId;

        lock (_opLock)
        {
            var contract = store.FindContractById(bookId, contractId)
                ?? throw new NotFoundDomainException(L.T("Service contract does not exist: #{0}", contractId));

            if (contract.Status != ServiceContractStatus.Quote)
                throw new ArgumentException(L.T("Service contract {0} has status {1}; only a Quote can be signed", contract.No, contract.Status));

            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                var months = contract.BillingMonths;
                var totalContractAmount = Round(contract.AnnualAmount * months / 12m, decimals);
                if (totalContractAmount <= 0m)
                    throw new ArgumentException(L.T("The total contract amount must be greater than 0"));

                var baseMonthly = Round(totalContractAmount / months, decimals);
                var deferrals = new List<ServiceDeferralEntry>(months);
                decimal allocated = 0m;

                for (var i = 0; i < months; i++)
                {
                    var isLast = i == months - 1;
                    var periodAmount = isLast ? Round(totalContractAmount - allocated, decimals) : baseMonthly;
                    allocated += periodAmount;
                    deferrals.Add(new ServiceDeferralEntry
                    {
                        PeriodDate = contract.StartDate.Date.AddMonths(i),
                        Amount = periodAmount,
                        Recognized = false,
                        GlDocNo = null
                    });
                }

                string? prepaidGlDocNo = null;
                if (req?.PostPrepaidBilling == true)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req.PostingDate);
                    var arAcc = ResolveAccount(gl, req.ReceivablesAccountCode, L.T("Accounts receivable"), ["1122", "1002"], '1');
                    var defAcc = ResolveAccount(gl, req.DeferredRevenueAccountCode, L.T("Deferred revenue/prepayments"), ["2205", "2203", "2241", "2202"], '2');
                    var memo = string.IsNullOrWhiteSpace(req.Description)
                        ? L.T("Service contract prepayment invoice: {0} (customer {1}, {2} months deferred)", contract.No, contract.CustomerCode, months)
                        : req.Description.Trim();

                    var doc = PostGlVoucher(gl, postingDate,
                    [
                        JLine(arAcc, totalContractAmount, 0m, memo, req.Dept, req.Project),
                        JLine(defAcc, 0m, totalContractAmount, memo, req.Dept, req.Project)
                    ], req.Dept, req.Project);
                    prepaidGlDocNo = doc.No;
                }

                contract.Status = ServiceContractStatus.Signed;
                contract.Deferrals = deferrals;
                var saved = store.UpdateContract(contract);

                return Snapshot.Copy(new SignServiceContractResult(saved, totalContractAmount, deferrals.Count, prepaidGlDocNo));
            }
        }
    }, r => r.Contract.No);

    /// Recognizes all unrecognized monthly deferral entries with PeriodDate <= upToDate and posts
    /// DR Deferred Revenue / CR Service Revenue via GlOps.Post. If the cut-off date is not filled in the book's today is used.
    public RecognizeDeferralResult RecognizeDeferral(Caller caller, int contractId, DateTime? upToDate, RecognizeDeferralReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, ServicePosting, AuditAction.ServiceDeferralRecognized, gl =>
    {
        var bookId = caller.BookId;
        var cutoff = (upToDate ?? exec.TodayInBook(bookId)).Date;

        lock (_opLock)
        {
            var contract = store.FindContractById(bookId, contractId)
                ?? throw new NotFoundDomainException(L.T("Service contract does not exist: #{0}", contractId));

            if (contract.Status != ServiceContractStatus.Signed)
                throw new ArgumentException(L.T("Service contract {0} has status {1}; deferred revenue can only be recognized when it is Signed", contract.No, contract.Status));

            var dueEntries = contract.Deferrals
                .Where(d => !d.Recognized && d.PeriodDate.Date <= cutoff)
                .OrderBy(d => d.PeriodDate)
                .ToList();

            if (dueEntries.Count == 0)
            {
                var remaining = contract.Deferrals.Where(d => !d.Recognized).Sum(d => d.Amount);
                return Snapshot.Copy(new RecognizeDeferralResult(contract, cutoff, 0, 0m, remaining, null));
            }

            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                var totalToRecognize = Round(dueEntries.Sum(d => d.Amount), decimals);
                if (totalToRecognize <= 0m)
                {
                    var remaining = contract.Deferrals.Where(d => !d.Recognized).Sum(d => d.Amount);
                    return Snapshot.Copy(new RecognizeDeferralResult(contract, cutoff, 0, 0m, remaining, null));
                }

                var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                var defAcc = ResolveAccount(gl, req?.DeferredRevenueAccountCode, L.T("Deferred revenue/prepayments"), ["2205", "2203", "2241", "2202"], '2');
                var revAcc = ResolveAccount(gl, req?.ServiceRevenueAccountCode, L.T("Service revenue"), ["600104", "600101"], '6');

                var memo = string.IsNullOrWhiteSpace(req?.Description)
                    ? L.T("Service contract deferred revenue recognition: {0} (customer {1}, {3} periods up to {2:yyyy-MM-dd})", contract.No, contract.CustomerCode, cutoff, dueEntries.Count)
                    : req.Description.Trim();

                var doc = PostGlVoucher(gl, postingDate,
                [
                    JLine(defAcc, totalToRecognize, 0m, memo, req?.Dept, req?.Project),
                    JLine(revAcc, 0m, totalToRecognize, memo, req?.Dept, req?.Project)
                ], req?.Dept, req?.Project);

                foreach (var entry in dueEntries)
                {
                    entry.Recognized = true;
                    entry.GlDocNo = doc.No;
                }

                var saved = store.UpdateContract(contract);
                var remainingAfter = Round(saved.Deferrals.Where(d => !d.Recognized).Sum(d => d.Amount), decimals);

                return Snapshot.Copy(new RecognizeDeferralResult(saved, cutoff, dueEntries.Count, totalToRecognize, remainingAfter, doc.No));
            }
        }
    }, r => $"{r.Contract.No} → {r.GlDocNo ?? L.T("No voucher")}");

    // ---------- Service Order Lifecycle (Create -> Dispatch -> Resolve -> Invoice) ----------

    public IReadOnlyList<ServiceOrder> ListOrders(Caller caller, string? customerCode = null, string? status = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        ServiceOrderStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseOrderStatus(status);
        return Snapshot.CopyAll(store.ListOrders(caller.BookId, customerCode, parsed));
    });

    public ServiceOrder GetOrder(Caller caller, int orderId) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(store.FindOrderById(caller.BookId, orderId)
            ?? throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", orderId))));

    /// Creates a new Service Order and automatically applies warranty coverage to Part/Labor lines
    /// when the linked ServiceItem has an active warranty window.
    public ServiceOrder CreateOrder(Caller caller, CreateServiceOrderReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceOrderCreated, gl =>
    {
        var bookId = caller.BookId;
        if (req.Lines?.Any(l => l.CoveredByWarranty == true) == true)
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, L.T("A service order line cannot be marked as warranty"));

        var customerCode = AccessControlService.NormalizeRequired(req.CustomerCode, L.T("Customer code"));
        var priority = string.IsNullOrWhiteSpace(req.Priority) ? ServicePriority.Normal : ParsePriority(req.Priority);
        var (defaultResp, defaultRes) = DefaultSlaHours(priority);
        var slaResponse = req.SlaResponseHours ?? defaultResp;
        var slaResolve = req.SlaResolveHours ?? defaultRes;

        if (slaResponse < 0m || slaResolve < 0m)
            throw new ArgumentException(L.T("The SLA response time and resolution time cannot be negative"));

        var createdAtUtc = req.CreatedAtUtc ?? DateTime.UtcNow;

        ServiceOrder created;
        lock (_opLock)
        {
            WarrantyCheckResult? warranty = null;
            if (req.ServiceItemId is int siId)
            {
                var si = store.FindServiceItemById(bookId, siId)
                    ?? throw new NotFoundDomainException(L.T("Service item does not exist: #{0}", siId));
                warranty = EvaluateWarranty(si, req.CreatedAtUtc?.Date ?? exec.TodayInBook(bookId));
            }

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextOrderNo(bookId)
                : NormalizeCode(req.No, L.T("Service order no."));

            if (store.FindOrderByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("The service order no. already exists: {0}", no));

            var lines = BuildOrderLines(req.Lines, warranty);

            created = store.AddOrder(new ServiceOrder
            {
                BookId = bookId,
                No = no,
                CustomerCode = customerCode,
                ServiceItemId = req.ServiceItemId,
                Priority = priority,
                SlaResponseHours = slaResponse,
                SlaResolveHours = slaResolve,
                CreatedAtUtc = createdAtUtc,
                RespondedAtUtc = null,
                ResolvedAtUtc = null,
                AssignedTechnician = null,
                LoanerItemId = null,
                Status = ServiceOrderStatus.Open,
                Lines = lines,
                InvoicedGlDocNo = null
            });
        }

        return Snapshot.Copy(created);
    }, r => r.No);

    public DispatchServiceOrderResult DispatchOrder(Caller caller, int orderId, DispatchServiceOrderReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceOrderDispatched, gl =>
    {
        var bookId = caller.BookId;
        var technician = AccessControlService.NormalizeRequired(req.AssignedTechnician, L.T("Assigned engineer"));

        ServiceOrder saved;
        decimal responseElapsedHours;
        bool responseBreached;

        lock (_opLock)
        {
            var order = store.FindOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", orderId));

            if (order.Status is ServiceOrderStatus.Resolved or ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ArgumentException(L.T("Service order {0} has status {1}; it cannot be dispatched", order.No, order.Status));

            var respondedAt = req.RespondedAtUtc ?? DateTime.UtcNow;
            if (respondedAt < order.CreatedAtUtc)
                throw new ArgumentException(L.T("The response time (RespondedAtUtc) cannot be earlier than the service order creation time"));

            order.AssignedTechnician = technician;
            order.RespondedAtUtc ??= respondedAt;
            order.Status = req.StartWork ? ServiceOrderStatus.InProgress : ServiceOrderStatus.Dispatched;

            saved = store.UpdateOrder(order);

            responseElapsedHours = Round((decimal)((saved.RespondedAtUtc ?? respondedAt) - saved.CreatedAtUtc).TotalHours, 2);
            responseBreached = saved.SlaResponseHours > 0m && responseElapsedHours > saved.SlaResponseHours;
        }

        return Snapshot.Copy(new DispatchServiceOrderResult(saved, responseElapsedHours, responseBreached));
    }, r => $"{r.Order.No} → {r.Order.AssignedTechnician}");

    public ResolveServiceOrderResult ResolveOrder(Caller caller, int orderId, ResolveServiceOrderReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceOrderResolved, gl =>
    {
        var bookId = caller.BookId;
        if (req?.AdditionalLines?.Any(l => l.CoveredByWarranty == true) == true)
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, L.T("A service order line cannot be marked as warranty"));

        ServiceOrder saved;
        decimal responseElapsedHours;
        decimal resolveElapsedHours;
        bool responseBreached;
        bool resolveBreached;

        lock (_opLock)
        {
            var order = store.FindOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", orderId));

            if (order.Status is ServiceOrderStatus.Resolved or ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ArgumentException(L.T("Service order {0} has status {1}; it cannot be resolved", order.No, order.Status));

            var resolvedAt = req?.ResolvedAtUtc ?? DateTime.UtcNow;
            if (resolvedAt < order.CreatedAtUtc)
                throw new ArgumentException(L.T("The resolution time (ResolvedAtUtc) cannot be earlier than the service order creation time"));

            if (req?.AdditionalLines is { Count: > 0 } extra)
            {
                WarrantyCheckResult? warranty = null;
                if (order.ServiceItemId is int siId)
                {
                    var si = store.FindServiceItemById(bookId, siId);
                    if (si != null) warranty = EvaluateWarranty(si, order.CreatedAtUtc.Date);
                }
                order.Lines.AddRange(BuildOrderLines(extra, warranty));
            }

            order.RespondedAtUtc ??= resolvedAt;
            order.ResolvedAtUtc = resolvedAt;
            order.Status = ServiceOrderStatus.Resolved;
            saved = store.UpdateOrder(order);

            responseElapsedHours = Round((decimal)((saved.RespondedAtUtc ?? resolvedAt) - saved.CreatedAtUtc).TotalHours, 2);
            resolveElapsedHours = Round((decimal)((saved.ResolvedAtUtc ?? resolvedAt) - saved.CreatedAtUtc).TotalHours, 2);
            responseBreached = saved.SlaResponseHours > 0m && responseElapsedHours > saved.SlaResponseHours;
            resolveBreached = saved.SlaResolveHours > 0m && resolveElapsedHours > saved.SlaResolveHours;
        }

        var compliant = !responseBreached && !resolveBreached;

        return Snapshot.Copy(new ResolveServiceOrderResult(
            saved,
            responseElapsedHours,
            resolveElapsedHours,
            responseBreached,
            resolveBreached,
            compliant));
    }, r => r.Order.No);

    /// Invoices a Resolved Service Order, applying 100% discount to warranty-covered lines and posting
    /// DR Accounts Receivable / CR Service Revenue via GlOps.Post for net billable amounts.
    public InvoiceServiceOrderResult InvoiceOrder(Caller caller, int orderId, InvoiceServiceOrderReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, ServicePosting, AuditAction.ServiceOrderInvoiced, gl =>
    {
        var bookId = caller.BookId;
        lock (_opLock)
        {
            var order = store.FindOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Service order does not exist: #{0}", orderId));

            if (order.Status != ServiceOrderStatus.Resolved)
                throw new ArgumentException(L.T("Service order {0} has status {1}; it can only be invoiced when it is Resolved", order.No, order.Status));

            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                decimal gross = 0m;
                decimal warrantyDiscount = 0m;
                decimal netBillable = 0m;

                foreach (var line in order.Lines)
                {
                    var ext = Round(line.Qty * line.UnitPrice, decimals);
                    gross += ext;
                    if (line.CoveredByWarranty)
                        warrantyDiscount += ext;
                    else
                        netBillable += ext;
                }

                gross = Round(gross, decimals);
                warrantyDiscount = Round(warrantyDiscount, decimals);
                netBillable = Round(netBillable, decimals);

                string? glDocNo = null;
                if (netBillable > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                    var arAcc = ResolveAccount(gl, req?.ReceivablesAccountCode, L.T("Accounts receivable"), ["1122", "1002"], '1');
                    var revAcc = ResolveAccount(gl, req?.ServiceRevenueAccountCode, L.T("Service revenue"), ["600104", "600101"], '6');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? L.T("After-sales service order invoice: {0} (customer {1}, list price {2:N2}, warranty reduction {3:N2}, receivable {4:N2})", order.No, order.CustomerCode, gross, warrantyDiscount, netBillable)
                        : req.Description.Trim();

                    var doc = PostGlVoucher(gl, postingDate,
                    [
                        JLine(arAcc, netBillable, 0m, memo, req?.Dept, req?.Project),
                        JLine(revAcc, 0m, netBillable, memo, req?.Dept, req?.Project)
                    ], req?.Dept, req?.Project);
                    glDocNo = doc.No;
                }

                order.InvoicedGlDocNo = glDocNo;
                order.Status = ServiceOrderStatus.Invoiced;
                var saved = store.UpdateOrder(order);

                return Snapshot.Copy(new InvoiceServiceOrderResult(saved, gross, warrantyDiscount, netBillable, glDocNo));
            }
        }
    }, r => $"{r.Order.No} → {r.InvoicedGlDocNo ?? L.T("No voucher")}");

    // ---------- Internal Helpers ----------

    static WarrantyCheckResult EvaluateWarranty(ServiceItem item, DateTime asOfDate)
    {
        var asOf = asOfDate.Date;
        var install = item.InstallDate.Date;

        var partsCovered = item.WarrantyPartsUntil.HasValue
            && asOf >= install
            && asOf <= item.WarrantyPartsUntil.Value.Date;
        var laborCovered = item.WarrantyLaborUntil.HasValue
            && asOf >= install
            && asOf <= item.WarrantyLaborUntil.Value.Date;

        var partsDays = partsCovered
            ? (item.WarrantyPartsUntil!.Value.Date - asOf).Days
            : 0;
        var laborDays = laborCovered
            ? (item.WarrantyLaborUntil!.Value.Date - asOf).Days
            : 0;

        return new WarrantyCheckResult(
            item.Id,
            item.Code,
            asOf,
            install,
            item.WarrantyPartsUntil,
            item.WarrantyLaborUntil,
            partsCovered,
            laborCovered,
            partsCovered || laborCovered,
            partsDays,
            laborDays);
    }

    static List<ServiceOrderLine> BuildOrderLines(List<ServiceOrderLineReq>? reqLines, WarrantyCheckResult? warranty)
    {
        if (reqLines == null || reqLines.Count == 0)
            return [];

        var result = new List<ServiceOrderLine>(reqLines.Count);
        foreach (var l in reqLines)
        {
            var kind = ParseLineKind(l.Kind);
            if (l.Qty <= 0m)
                throw new ArgumentException(L.T("The service order line quantity must be greater than 0 ({0})", l.Description));
            if (l.UnitPrice < 0m)
                throw new ArgumentException(L.T("The service order line unit price cannot be negative ({0})", l.Description));

            var autoCovered = warranty != null && kind switch
            {
                ServiceOrderLineKind.Part => warranty.PartsCovered,
                ServiceOrderLineKind.Labor => warranty.LaborCovered,
                _ => false
            };

            result.Add(new ServiceOrderLine
            {
                Kind = kind,
                Description = AccessControlService.NormalizeRequired(l.Description, L.T("Service order line description")),
                Qty = l.Qty,
                UnitPrice = l.UnitPrice,
                CoveredByWarranty = l.CoveredByWarranty ?? autoCovered
            });
        }
        return result;
    }

    static void ValidateWarrantyDates(DateTime installDate, DateTime? partsUntil, DateTime? laborUntil)
    {
        if (partsUntil is DateTime wp && wp.Date < installDate.Date)
            throw new ArgumentException(L.T("The parts warranty end date (WarrantyPartsUntil) cannot be earlier than the install date (InstallDate)"));
        if (laborUntil is DateTime wl && wl.Date < installDate.Date)
            throw new ArgumentException(L.T("The labor warranty end date (WarrantyLaborUntil) cannot be earlier than the install date (InstallDate)"));
    }

    static (decimal ResponseHours, decimal ResolveHours) DefaultSlaHours(ServicePriority priority) => priority switch
    {
        ServicePriority.Critical => (2m, 8m),
        ServicePriority.High => (4m, 24m),
        ServicePriority.Normal => (24m, 72m),
        ServicePriority.Low => (48m, 120m),
        _ => (24m, 72m)
    };

    string GenerateNextServiceItemCode(int bookId)
    {
        var count = store.ListServiceItems(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"SI-{i:0000}";
            if (!store.ServiceItemCodeExists(bookId, candidate))
                return candidate;
        }
        return $"SI-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    string GenerateNextLoanerCode(int bookId)
    {
        var count = store.ListLoaners(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"LN-{i:0000}";
            if (!store.LoanerCodeExists(bookId, candidate))
                return candidate;
        }
        return $"LN-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    string GenerateNextContractNo(int bookId)
    {
        var count = store.ListContracts(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"SC-{i:0000}";
            if (store.FindContractByNo(bookId, candidate) == null)
                return candidate;
        }
        return $"SC-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    string GenerateNextOrderNo(int bookId)
    {
        var count = store.ListOrders(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"SVO-{i:0000}";
            if (store.FindOrderByNo(bookId, candidate) == null)
                return candidate;
        }
        return $"SVO-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    // ---------- G/L Bridge Helpers ----------

    static LineReq JLine(string accountCode, decimal debit, decimal credit, string memo, string? dept = null, string? project = null) =>
        new(null, 0m, 0m, null, accountCode, debit, credit, memo, Dept: dept, Project: project);

    /// The module's own voucher: Direct posting is not checked, as for other system-created entries.
    static GlDoc PostGlVoucher(GlBook gl, DateTime postingDate, List<LineReq> lines, string? dept = null, string? project = null)
    {
        using var _ = gl.SystemPosting();
        return GlOps.Post(gl, new DocReq("manual", postingDate.Date, null, null, null, lines, Dept: dept, Project: project));
    }

    DateTime ResolvePostingDate(GlBook gl, int bookId, DateTime? requested)
    {
        if (requested is DateTime d) return d.Date;
        var today = exec.TodayInBook(bookId);
        if (gl.InRange(today)) return today;
        return today < gl.AllowFrom ? gl.AllowFrom.Date : gl.AllowTo.Date;
    }

    static string ResolveAccount(GlBook gl, string? requested, string roleLabel, string[] fallbackCodes, char fallbackPrefix)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var trimmed = requested.Trim();
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException(L.T("The {0} G/L account does not exist: {1}", roleLabel, trimmed));
            if (gl.InfoOf(acc.Id).Type != AccType.Posting)
                throw new ArgumentException(L.T("The {0} G/L account {1} ({2}) is not a posting account", roleLabel, acc.Code, acc.Name));
            return acc.Code;
        }

        foreach (var c in fallbackCodes)
        {
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(c, StringComparison.OrdinalIgnoreCase));
            if (acc != null && gl.InfoOf(acc.Id).Type == AccType.Posting)
                return acc.Code;
        }

        var byPrefix = gl.M.Accounts
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .FirstOrDefault(a => a.Code.StartsWith(fallbackPrefix) && gl.InfoOf(a.Id).Type == AccType.Posting);
        if (byPrefix != null)
            return byPrefix.Code;

        throw new ArgumentException(L.T("No usable posting account for {0} was found; give the account code explicitly", roleLabel));
    }

    // ---------- Normalization & Parsing Helpers ----------

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 32 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')))
            throw new ArgumentException(L.T("{0} only allows 1-32 letters, digits, hyphens, underscores or dots", label));
        return code;
    }

    static decimal Round(decimal value, int precision) =>
        Math.Round(value, Math.Clamp(precision, 0, 4), MidpointRounding.AwayFromZero);

    static ServicePriority ParsePriority(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "low" or "Low" => ServicePriority.Low,
        "normal" or "Medium" or "Regular" => ServicePriority.Normal,
        "high" or "High" => ServicePriority.High,
        "critical" or "Urgent" => ServicePriority.Critical,
        _ => throw new ArgumentException(L.T("Unsupported service priority: {0} (available: Low / Normal / High / Critical)", raw))
    };

    static ServiceOrderStatus ParseOrderStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "open" or "Pending" => ServiceOrderStatus.Open,
        "dispatched" or "Dispatched" => ServiceOrderStatus.Dispatched,
        "inprogress" or "in_progress" or "in-progress" or "Processing" => ServiceOrderStatus.InProgress,
        "resolved" or "Resolved" => ServiceOrderStatus.Resolved,
        "invoiced" or "Invoiced" => ServiceOrderStatus.Invoiced,
        "cancelled" or "canceled" or "Cancelled" => ServiceOrderStatus.Cancelled,
        _ => throw new ArgumentException(L.T("Unsupported service order status: {0} (available: Open / Dispatched / InProgress / Resolved / Invoiced / Cancelled)", raw))
    };

    static ServiceContractStatus ParseContractStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "quote" or "Quote" => ServiceContractStatus.Quote,
        "signed" or "Signed" or "Effective" => ServiceContractStatus.Signed,
        "expired" or "Expired" => ServiceContractStatus.Expired,
        "cancelled" or "canceled" or "Cancelled" => ServiceContractStatus.Cancelled,
        _ => throw new ArgumentException(L.T("Unsupported service contract status: {0} (available: Quote / Signed / Expired / Cancelled)", raw))
    };

    static ServiceItemStatus ParseServiceItemStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "installed" or "Installed" => ServiceItemStatus.Installed,
        "temporarilyinstalled" or "temporarily_installed" or "Temporarily installed" => ServiceItemStatus.TemporarilyInstalled,
        "defective" or "Faulty" => ServiceItemStatus.Defective,
        "own" or "Owned" => ServiceItemStatus.Own,
        "loaned" or "Lent out" => ServiceItemStatus.Loaned,
        "retired" or "Scrapped" => ServiceItemStatus.Retired,
        _ => throw new ArgumentException(L.T("Unsupported service item status: {0} (available: Installed / TemporarilyInstalled / Defective / Own / Loaned / Retired)", raw))
    };

    static LoanerStatus ParseLoanerStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "available" or "Available" => LoanerStatus.Available,
        "lent" or "Lent out" => LoanerStatus.Lent,
        "maintenance" or "Under maintenance" => LoanerStatus.Maintenance,
        "retired" or "Scrapped" => LoanerStatus.Retired,
        _ => throw new ArgumentException(L.T("Unsupported loaner status: {0} (available: Available / Lent / Maintenance / Retired)", raw))
    };

    static ServiceOrderLineKind ParseLineKind(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "labor" or "Hours" or "Labor" => ServiceOrderLineKind.Labor,
        "part" or "sparepart" or "spare_part" or "Accessories" or "Spare parts" => ServiceOrderLineKind.Part,
        "fee" or "Expense" => ServiceOrderLineKind.Fee,
        _ => throw new ArgumentException(L.T("Unsupported service order line type: {0} (available: Labor / Part / Fee)", raw))
    };

    /// What this service holds that still uses a module feature: contracts quoted or signed, loaners not retired,
    /// service items with a warranty period.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.ServiceContracts => FeatureSwitches.Few(store.ListContracts(bookId)
            .Where(c => c.Status is ServiceContractStatus.Quote or ServiceContractStatus.Signed).Select(c => L.T("Service contract {0}", c.No))),
        ModuleFeature.Loaners => FeatureSwitches.Few(store.ListLoaners(bookId)
            .Where(l => l.Status != LoanerStatus.Retired).Select(l => L.T("Loaner {0}", l.Code))),
        ModuleFeature.Warranty => FeatureSwitches.Few(store.ListServiceItems(bookId)
            .Where(i => i.WarrantyPartsUntil != null || i.WarrantyLaborUntil != null).Select(i => L.T("Warranty period of service item {0}", i.Code))),
        _ => []
    };
}
