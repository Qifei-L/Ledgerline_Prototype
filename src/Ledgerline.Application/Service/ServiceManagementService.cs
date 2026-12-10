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
/// 每个方法都经过 BookCommandExecutor（权限、本账套锁、保存、审计）；返回的是副本。
public sealed class ServiceManagementService(
    IServiceManagementStore store,
    BookCommandExecutor exec)
{
    readonly object _opLock = new();

    static readonly ApprovalRequirement NoPosting = ApprovalRequirement.Exempt("只改售后服务记录，不过账");
    static readonly ApprovalRequirement ServicePosting = ApprovalRequirement.Exempt("服务合同预收、递延收入确认、服务单开票凭证，沿用原来不走审批");

    // ---------- Service Item CRUD & Warranty ----------

    public IReadOnlyList<ServiceItem> ListServiceItems(Caller caller, string? customerCode = null) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListServiceItems(caller.BookId, customerCode)));

    public ServiceItem GetServiceItem(Caller caller, int serviceItemId) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(store.FindServiceItemById(caller.BookId, serviceItemId)
            ?? throw new NotFoundDomainException($"服务设备不存在：#{serviceItemId}")));

    public ServiceItem CreateServiceItem(Caller caller, CreateServiceItemReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceItemCreated, gl =>
    {
        var bookId = caller.BookId;
        if (req.WarrantyPartsUntil != null || req.WarrantyLaborUntil != null)
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, "服务设备不能填保修期");

        var name = AccessControlService.NormalizeRequired(req.Name, "服务设备名称");
        var itemCode = AccessControlService.NormalizeRequired(req.ItemCode, "关联物料编码").ToUpperInvariant();
        var customerCode = AccessControlService.NormalizeRequired(req.CustomerCode, "客户编码");
        var installDate = (req.InstallDate ?? exec.TodayInBook(bookId)).Date;
        var status = string.IsNullOrWhiteSpace(req.Status) ? ServiceItemStatus.Installed : ParseServiceItemStatus(req.Status);

        ValidateWarrantyDates(installDate, req.WarrantyPartsUntil, req.WarrantyLaborUntil);

        ServiceItem created;
        lock (_opLock)
        {
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextServiceItemCode(bookId)
                : NormalizeCode(req.Code, "服务设备编号");

            if (store.ServiceItemCodeExists(bookId, code))
                throw new ConflictDomainException($"服务设备编号已存在：{code}");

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
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, "服务设备不能填保修期");

        ServiceItem saved;
        lock (_opLock)
        {
            var item = store.FindServiceItemById(caller.BookId, serviceItemId)
                ?? throw new NotFoundDomainException($"服务设备不存在：#{serviceItemId}");

            if (req.Name != null) item.Name = AccessControlService.NormalizeRequired(req.Name, "服务设备名称");
            if (req.SerialNo != null) item.SerialNo = req.SerialNo.Trim();
            if (req.ItemCode != null) item.ItemCode = AccessControlService.NormalizeRequired(req.ItemCode, "关联物料编码").ToUpperInvariant();
            if (req.CustomerCode != null) item.CustomerCode = AccessControlService.NormalizeRequired(req.CustomerCode, "客户编码");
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
            ?? throw new NotFoundDomainException($"服务设备不存在：#{serviceItemId}");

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

        var name = AccessControlService.NormalizeRequired(req.Name, "备用机名称");
        var status = string.IsNullOrWhiteSpace(req.Status) ? LoanerStatus.Available : ParseLoanerStatus(req.Status);
        if (status == LoanerStatus.Lent)
            throw new ArgumentException("新建备用机不能直接设为 Lent 状态，请通过借出接口分配到服务单");

        LoanerItem created;
        lock (_opLock)
        {
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextLoanerCode(bookId)
                : NormalizeCode(req.Code, "备用机编号");

            if (store.LoanerCodeExists(bookId, code))
                throw new ConflictDomainException($"备用机编号已存在：{code}");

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
                ?? throw new NotFoundDomainException($"备用机不存在：#{loanerId}");

            if (req.Name != null) loaner.Name = AccessControlService.NormalizeRequired(req.Name, "备用机名称");
            if (req.SerialNo != null) loaner.SerialNo = req.SerialNo.Trim();
            if (req.Status != null)
            {
                var next = ParseLoanerStatus(req.Status);
                if (loaner.CurrentlyLentToOrderId != null && next != LoanerStatus.Lent)
                    throw new ArgumentException($"备用机 {loaner.Code} 当前已借出至服务单 #{loaner.CurrentlyLentToOrderId}，请先办理归还");
                if (next == LoanerStatus.Lent && loaner.CurrentlyLentToOrderId == null)
                    throw new ArgumentException("请通过借出接口将备用机分配至服务单");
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
                ?? throw new NotFoundDomainException($"备用机不存在：#{loanerId}");

            if (loaner.Status != LoanerStatus.Available || loaner.CurrentlyLentToOrderId != null)
                throw new ConflictDomainException($"备用机 {loaner.Code} 当前不可借出（状态：{loaner.Status}）");

            var order = store.FindOrderById(bookId, req.ServiceOrderId)
                ?? throw new NotFoundDomainException($"服务单不存在：#{req.ServiceOrderId}");

            if (order.Status is ServiceOrderStatus.Resolved or ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ArgumentException($"服务单 {order.No} 状态为 {order.Status}，无法借出备用机");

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
                ?? throw new NotFoundDomainException($"备用机不存在：#{loanerId}");

            if (loaner.Status != LoanerStatus.Lent || loaner.CurrentlyLentToOrderId == null)
                throw new ArgumentException($"备用机 {loaner.Code} 当前未借出，无需归还");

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
            ?? throw new NotFoundDomainException($"服务合同不存在：#{contractId}")));

    public ServiceContract CreateContract(Caller caller, CreateServiceContractReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceContractCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.ServiceContracts);
        var bookId = caller.BookId;

        var customerCode = AccessControlService.NormalizeRequired(req.CustomerCode, "客户编码");
        if (req.EndDate.Date < req.StartDate.Date)
            throw new ArgumentException("合同结束日期（EndDate）不能早于开始日期（StartDate）");
        if (req.AnnualAmount <= 0m)
            throw new ArgumentException("合同年费（AnnualAmount）必须大于 0");
        if (req.BillingMonths <= 0 || req.BillingMonths > 120)
            throw new ArgumentException("计费月数（BillingMonths）必须在 1 ~ 120 之间");

        ServiceContract created;
        lock (_opLock)
        {
            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextContractNo(bookId)
                : NormalizeCode(req.No, "服务合同号");

            if (store.FindContractByNo(bookId, no) != null)
                throw new ConflictDomainException($"服务合同号已存在：{no}");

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
                ?? throw new NotFoundDomainException($"服务合同不存在：#{contractId}");

            if (contract.Status != ServiceContractStatus.Quote)
                throw new ArgumentException($"服务合同 {contract.No} 当前状态为 {contract.Status}，只有 Quote 状态才能签约");

            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                var months = contract.BillingMonths;
                var totalContractAmount = Round(contract.AnnualAmount * months / 12m, decimals);
                if (totalContractAmount <= 0m)
                    throw new ArgumentException("合同总金额必须大于 0");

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
                    var arAcc = ResolveAccount(gl, req.ReceivablesAccountCode, "应收账款", ["1122", "1002"], '1');
                    var defAcc = ResolveAccount(gl, req.DeferredRevenueAccountCode, "递延收益/预收账款", ["2205", "2203", "2241", "2202"], '2');
                    var memo = string.IsNullOrWhiteSpace(req.Description)
                        ? $"服务合同预收开票：{contract.No}（客户 {contract.CustomerCode}，{months} 个月递延）"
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
    /// DR Deferred Revenue / CR Service Revenue via GlOps.Post. 截止日不填就用账套今天。
    public RecognizeDeferralResult RecognizeDeferral(Caller caller, int contractId, DateTime? upToDate, RecognizeDeferralReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, ServicePosting, AuditAction.ServiceDeferralRecognized, gl =>
    {
        var bookId = caller.BookId;
        var cutoff = (upToDate ?? exec.TodayInBook(bookId)).Date;

        lock (_opLock)
        {
            var contract = store.FindContractById(bookId, contractId)
                ?? throw new NotFoundDomainException($"服务合同不存在：#{contractId}");

            if (contract.Status != ServiceContractStatus.Signed)
                throw new ArgumentException($"服务合同 {contract.No} 当前状态为 {contract.Status}，只有 Signed 状态才能确认递延收入");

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
                var defAcc = ResolveAccount(gl, req?.DeferredRevenueAccountCode, "递延收益/预收账款", ["2205", "2203", "2241", "2202"], '2');
                var revAcc = ResolveAccount(gl, req?.ServiceRevenueAccountCode, "服务收入", ["600104", "600101"], '6');

                var memo = string.IsNullOrWhiteSpace(req?.Description)
                    ? $"服务合同递延收入确认：{contract.No}（客户 {contract.CustomerCode}，截至 {cutoff:yyyy-MM-dd} 共 {dueEntries.Count} 期）"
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
    }, r => $"{r.Contract.No} → {r.GlDocNo ?? "无凭证"}");

    // ---------- Service Order Lifecycle (Create -> Dispatch -> Resolve -> Invoice) ----------

    public IReadOnlyList<ServiceOrder> ListOrders(Caller caller, string? customerCode = null, string? status = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        ServiceOrderStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseOrderStatus(status);
        return Snapshot.CopyAll(store.ListOrders(caller.BookId, customerCode, parsed));
    });

    public ServiceOrder GetOrder(Caller caller, int orderId) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(store.FindOrderById(caller.BookId, orderId)
            ?? throw new NotFoundDomainException($"服务单不存在：#{orderId}")));

    /// Creates a new Service Order and automatically applies warranty coverage to Part/Labor lines
    /// when the linked ServiceItem has an active warranty window.
    public ServiceOrder CreateOrder(Caller caller, CreateServiceOrderReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.ServiceOrderCreated, gl =>
    {
        var bookId = caller.BookId;
        if (req.Lines?.Any(l => l.CoveredByWarranty == true) == true)
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, "服务单明细不能标保修");

        var customerCode = AccessControlService.NormalizeRequired(req.CustomerCode, "客户编码");
        var priority = string.IsNullOrWhiteSpace(req.Priority) ? ServicePriority.Normal : ParsePriority(req.Priority);
        var (defaultResp, defaultRes) = DefaultSlaHours(priority);
        var slaResponse = req.SlaResponseHours ?? defaultResp;
        var slaResolve = req.SlaResolveHours ?? defaultRes;

        if (slaResponse < 0m || slaResolve < 0m)
            throw new ArgumentException("SLA 响应时间与解决时间不能为负数");

        var createdAtUtc = req.CreatedAtUtc ?? DateTime.UtcNow;

        ServiceOrder created;
        lock (_opLock)
        {
            WarrantyCheckResult? warranty = null;
            if (req.ServiceItemId is int siId)
            {
                var si = store.FindServiceItemById(bookId, siId)
                    ?? throw new NotFoundDomainException($"服务设备不存在：#{siId}");
                warranty = EvaluateWarranty(si, req.CreatedAtUtc?.Date ?? exec.TodayInBook(bookId));
            }

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextOrderNo(bookId)
                : NormalizeCode(req.No, "服务单号");

            if (store.FindOrderByNo(bookId, no) != null)
                throw new ConflictDomainException($"服务单号已存在：{no}");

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
        var technician = AccessControlService.NormalizeRequired(req.AssignedTechnician, "指派工程师");

        ServiceOrder saved;
        decimal responseElapsedHours;
        bool responseBreached;

        lock (_opLock)
        {
            var order = store.FindOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"服务单不存在：#{orderId}");

            if (order.Status is ServiceOrderStatus.Resolved or ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ArgumentException($"服务单 {order.No} 当前状态为 {order.Status}，无法派单");

            var respondedAt = req.RespondedAtUtc ?? DateTime.UtcNow;
            if (respondedAt < order.CreatedAtUtc)
                throw new ArgumentException("响应时间（RespondedAtUtc）不能早于服务单创建时间");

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
            gl.M.RequireModuleFeature(ModuleFeature.Warranty, "服务单明细不能标保修");

        ServiceOrder saved;
        decimal responseElapsedHours;
        decimal resolveElapsedHours;
        bool responseBreached;
        bool resolveBreached;

        lock (_opLock)
        {
            var order = store.FindOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"服务单不存在：#{orderId}");

            if (order.Status is ServiceOrderStatus.Resolved or ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ArgumentException($"服务单 {order.No} 当前状态为 {order.Status}，无法执行完工解决");

            var resolvedAt = req?.ResolvedAtUtc ?? DateTime.UtcNow;
            if (resolvedAt < order.CreatedAtUtc)
                throw new ArgumentException("解决时间（ResolvedAtUtc）不能早于服务单创建时间");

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
                ?? throw new NotFoundDomainException($"服务单不存在：#{orderId}");

            if (order.Status != ServiceOrderStatus.Resolved)
                throw new ArgumentException($"服务单 {order.No} 当前状态为 {order.Status}，只有 Resolved 状态才能开票入账");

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
                    var arAcc = ResolveAccount(gl, req?.ReceivablesAccountCode, "应收账款", ["1122", "1002"], '1');
                    var revAcc = ResolveAccount(gl, req?.ServiceRevenueAccountCode, "服务收入", ["600104", "600101"], '6');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? $"售后服务单开票：{order.No}（客户 {order.CustomerCode}，原价 {gross:N2}，质保减免 {warrantyDiscount:N2}，应收 {netBillable:N2}）"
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
    }, r => $"{r.Order.No} → {r.InvoicedGlDocNo ?? "无凭证"}");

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
                throw new ArgumentException($"服务单明细数量必须大于 0（{l.Description}）");
            if (l.UnitPrice < 0m)
                throw new ArgumentException($"服务单明细单价不能为负数（{l.Description}）");

            var autoCovered = warranty != null && kind switch
            {
                ServiceOrderLineKind.Part => warranty.PartsCovered,
                ServiceOrderLineKind.Labor => warranty.LaborCovered,
                _ => false
            };

            result.Add(new ServiceOrderLine
            {
                Kind = kind,
                Description = AccessControlService.NormalizeRequired(l.Description, "服务单明细说明"),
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
            throw new ArgumentException("配件质保截止日（WarrantyPartsUntil）不能早于安装日期（InstallDate）");
        if (laborUntil is DateTime wl && wl.Date < installDate.Date)
            throw new ArgumentException("人工质保截止日（WarrantyLaborUntil）不能早于安装日期（InstallDate）");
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

    /// The module's own voucher: 直接过账 is not checked, as for other system-created entries.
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
                ?? throw new ArgumentException($"{roleLabel} G/L 科目不存在：{trimmed}");
            if (gl.InfoOf(acc.Id).Type != AccType.Posting)
                throw new ArgumentException($"{roleLabel} G/L 科目 {acc.Code}（{acc.Name}）不是过账科目");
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

        throw new ArgumentException($"找不到可用的{roleLabel}过账科目，请显式指定科目代码");
    }

    // ---------- Normalization & Parsing Helpers ----------

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 32 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')))
            throw new ArgumentException($"{label}仅允许 1-32 位字母、数字、连字符、下划线或点号");
        return code;
    }

    static decimal Round(decimal value, int precision) =>
        Math.Round(value, Math.Clamp(precision, 0, 4), MidpointRounding.AwayFromZero);

    static ServicePriority ParsePriority(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "low" or "低" => ServicePriority.Low,
        "normal" or "中" or "普通" => ServicePriority.Normal,
        "high" or "高" => ServicePriority.High,
        "critical" or "紧急" => ServicePriority.Critical,
        _ => throw new ArgumentException($"不支持的服务优先级：{raw}（可选：Low / Normal / High / Critical）")
    };

    static ServiceOrderStatus ParseOrderStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "open" or "待处理" => ServiceOrderStatus.Open,
        "dispatched" or "已派工" => ServiceOrderStatus.Dispatched,
        "inprogress" or "in_progress" or "in-progress" or "处理中" => ServiceOrderStatus.InProgress,
        "resolved" or "已解决" => ServiceOrderStatus.Resolved,
        "invoiced" or "已开票" => ServiceOrderStatus.Invoiced,
        "cancelled" or "canceled" or "已取消" => ServiceOrderStatus.Cancelled,
        _ => throw new ArgumentException($"不支持的服务单状态：{raw}（可选：Open / Dispatched / InProgress / Resolved / Invoiced / Cancelled）")
    };

    static ServiceContractStatus ParseContractStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "quote" or "报价" => ServiceContractStatus.Quote,
        "signed" or "已签约" or "生效" => ServiceContractStatus.Signed,
        "expired" or "已过期" => ServiceContractStatus.Expired,
        "cancelled" or "canceled" or "已取消" => ServiceContractStatus.Cancelled,
        _ => throw new ArgumentException($"不支持的服务合同状态：{raw}（可选：Quote / Signed / Expired / Cancelled）")
    };

    static ServiceItemStatus ParseServiceItemStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "installed" or "已安装" => ServiceItemStatus.Installed,
        "temporarilyinstalled" or "temporarily_installed" or "临时安装" => ServiceItemStatus.TemporarilyInstalled,
        "defective" or "故障" => ServiceItemStatus.Defective,
        "own" or "自有" => ServiceItemStatus.Own,
        "loaned" or "已借出" => ServiceItemStatus.Loaned,
        "retired" or "已报废" => ServiceItemStatus.Retired,
        _ => throw new ArgumentException($"不支持的服务设备状态：{raw}（可选：Installed / TemporarilyInstalled / Defective / Own / Loaned / Retired）")
    };

    static LoanerStatus ParseLoanerStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "available" or "可用" => LoanerStatus.Available,
        "lent" or "已借出" => LoanerStatus.Lent,
        "maintenance" or "维护中" => LoanerStatus.Maintenance,
        "retired" or "已报废" => LoanerStatus.Retired,
        _ => throw new ArgumentException($"不支持的备用机状态：{raw}（可选：Available / Lent / Maintenance / Retired）")
    };

    static ServiceOrderLineKind ParseLineKind(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "labor" or "工时" or "人工" => ServiceOrderLineKind.Labor,
        "part" or "sparepart" or "spare_part" or "配件" or "备件" => ServiceOrderLineKind.Part,
        "fee" or "费用" => ServiceOrderLineKind.Fee,
        _ => throw new ArgumentException($"不支持的服务单行类型：{raw}（可选：Labor / Part / Fee）")
    };

    /// What this service holds that still uses a 模块功能: contracts quoted or signed, loaners not retired,
    /// service items with a warranty period.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.ServiceContracts => FeatureSwitches.Few(store.ListContracts(bookId)
            .Where(c => c.Status is ServiceContractStatus.Quote or ServiceContractStatus.Signed).Select(c => $"服务合同 {c.No}")),
        ModuleFeature.Loaners => FeatureSwitches.Few(store.ListLoaners(bookId)
            .Where(l => l.Status != LoanerStatus.Retired).Select(l => $"借用机 {l.Code}")),
        ModuleFeature.Warranty => FeatureSwitches.Few(store.ListServiceItems(bookId)
            .Where(i => i.WarrantyPartsUntil != null || i.WarrantyLaborUntil != null).Select(i => $"服务设备 {i.Code} 的保修期")),
        _ => []
    };
}
