using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Service;

public sealed record UpsertServiceItemRequest(
    string? Code,
    string Name,
    int CustomerId,
    string SerialNo = "",
    int? ItemId = null,
    DateOnly? InstallDate = null,
    DateOnly? WarrantyPartsUntil = null,
    DateOnly? WarrantyLaborUntil = null,
    ServiceItemStatus Status = ServiceItemStatus.Installed);

public sealed record UpsertLoanerRequest(
    string Code,
    string Name,
    string SerialNo = "",
    LoanerStatus Status = LoanerStatus.Available);

public sealed record CreateServiceContractRequest(
    int CustomerId,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal AnnualAmount,
    int BillingMonths = 12,
    int? DeferredRevenueAccountId = null,
    int? ServiceRevenueAccountId = null);

public sealed record ServiceOrderLineInput(
    ServiceOrderLineKind Kind,
    string Description,
    decimal Qty,
    decimal UnitPrice,
    bool? CoveredByWarrantyOverride = null);

public sealed record CreateServiceOrderRequest(
    int CustomerId,
    int? ServiceItemId = null,
    ServicePriority Priority = ServicePriority.Normal,
    decimal SlaResponseHours = 24m,
    decimal SlaResolveHours = 72m,
    IReadOnlyList<ServiceOrderLineInput>? Lines = null);

public sealed record InvoiceServiceOrderRequest(
    DateOnly PostingDate,
    int ReceivableAccountId,
    int ServiceRevenueAccountId);

public sealed class ServiceManagementService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s)) throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    // ── Service Items & Loaners ───────────────────────────────────────────────

    public Task<List<ServiceItem>> ListServiceItemsAsync(CallerContext caller, int? customerId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ServiceItems.AsNoTracking().AsQueryable();
            if (customerId.HasValue) q = q.Where(x => x.CustomerId == customerId.Value);
            return q.OrderBy(x => x.Code).ToListAsync(ct);
        }, ct);

    public Task<ServiceItem> UpsertServiceItemAsync(CallerContext caller, int? id, UpsertServiceItemRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Service item name is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            ServiceItem row;
            if (id.HasValue)
            {
                row = await db.ServiceItems.FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                    ?? throw new NotFoundDomainException($"Service item #{id.Value} not found.");
            }
            else
            {
                var code = string.IsNullOrWhiteSpace(req.Code)
                    ? await FoundationService.AllocateNextNoAsync(db, "SRVI", DateOnly.FromDateTime(DateTime.UtcNow), ct)
                    : Norm(req.Code, "Service item code");
                row = new ServiceItem { Code = code, CreatedBy = caller.Email };
                db.ServiceItems.Add(row);
            }

            row.Name = req.Name.Trim();
            row.CustomerId = req.CustomerId;
            row.SerialNo = req.SerialNo.Trim();
            row.ItemId = req.ItemId;
            row.InstallDate = req.InstallDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            row.WarrantyPartsUntil = req.WarrantyPartsUntil;
            row.WarrantyLaborUntil = req.WarrantyLaborUntil;
            row.Status = req.Status;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<LoanerItem>> ListLoanersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.LoanerItems.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<LoanerItem> UpsertLoanerAsync(CallerContext caller, UpsertLoanerRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Loaner code");
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Loaner name is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.LoanerItems.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new LoanerItem { Code = code, CreatedBy = caller.Email }; db.LoanerItems.Add(row); }
            row.Name = req.Name.Trim();
            row.SerialNo = req.SerialNo.Trim();
            row.Status = req.Status;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ── Service Contracts & Revenue Deferral ──────────────────────────────────

    public Task<ServiceContract> GetContractAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.ServiceContracts.AsNoTracking().Include(x => x.Deferrals.OrderBy(d => d.InstallmentNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Service contract #{id} not found."), ct);

    public Task<List<ServiceContract>> ListContractsAsync(CallerContext caller, ServiceContractStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ServiceContracts.AsNoTracking().Include(x => x.Deferrals.OrderBy(d => d.InstallmentNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<ServiceContract> CreateContractAsync(CallerContext caller, CreateServiceContractRequest req, CancellationToken ct = default)
    {
        if (req.AnnualAmount <= 0m) throw new ValidationDomainException("Annual amount must be positive.");
        if (req.BillingMonths is < 1 or > 60) throw new ValidationDomainException("Billing months must be between 1 and 60.");
        if (req.EndDate < req.StartDate) throw new ValidationDomainException("End date must be on or after start date.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "SRVC", req.StartDate, ct);
            var contract = new ServiceContract
            {
                ContractNo = no,
                CustomerId = req.CustomerId,
                StartDate = req.StartDate,
                EndDate = req.EndDate,
                AnnualAmount = Math.Round(req.AnnualAmount, 2, MidpointRounding.ToEven),
                BillingMonths = req.BillingMonths,
                DeferredRevenueAccountId = req.DeferredRevenueAccountId,
                ServiceRevenueAccountId = req.ServiceRevenueAccountId,
                Status = ServiceContractStatus.Quote,
                CreatedBy = caller.Email
            };
            db.ServiceContracts.Add(contract);
            await db.SaveChangesAsync(ct);
            return contract;
        }, ct);
    }

    public Task<ServiceContract> SignContractAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var contract = await db.ServiceContracts.Include(x => x.Deferrals).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Service contract #{id} not found.");
            if (contract.Status != ServiceContractStatus.Quote)
                throw new ConflictDomainException($"Service contract '{contract.ContractNo}' is already {contract.Status}.");

            contract.Deferrals.Clear();
            var baseMonthly = Math.Round(contract.AnnualAmount / contract.BillingMonths, 2, MidpointRounding.ToEven);
            decimal allocated = 0m;
            for (int i = 0; i < contract.BillingMonths; i++)
            {
                var amt = (i == contract.BillingMonths - 1)
                    ? Math.Round(contract.AnnualAmount - allocated, 2, MidpointRounding.ToEven)
                    : baseMonthly;
                allocated += amt;
                contract.Deferrals.Add(new ServiceDeferralEntry
                {
                    InstallmentNo = i + 1,
                    PeriodDate = contract.StartDate.AddMonths(i),
                    Amount = amt,
                    Recognized = false
                });
            }

            contract.Status = ServiceContractStatus.Signed;
            contract.Version++;
            await db.SaveChangesAsync(ct);
            return contract;
        }, ct);
    }

    public Task<int> RecognizeDueDeferralsAsync(CallerContext caller, DateOnly throughDate, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var contracts = await db.ServiceContracts
                .Include(x => x.Deferrals)
                .Where(x => x.Status == ServiceContractStatus.Signed)
                .ToListAsync(ct);

            int recognizedCount = 0;
            foreach (var c in contracts)
            {
                if (!c.DeferredRevenueAccountId.HasValue || !c.ServiceRevenueAccountId.HasValue) continue;
                foreach (var d in c.Deferrals.Where(x => !x.Recognized && x.PeriodDate <= throughDate && x.Amount > 0m))
                {
                    var docNo = $"{c.ContractNo}-DEF-{d.InstallmentNo:D2}";
                    var desc = $"Service contract deferral recognition {c.ContractNo} (#{d.InstallmentNo})";
                    await GlPostingEngine.PostEntriesAsync(db, caller,
                    [
                        new PostingLineInput(10, c.DeferredRevenueAccountId.Value, d.PeriodDate, d.PeriodDate, docNo, d.Amount, desc, SourceCode: "SRVDEF"),
                        new PostingLineInput(20, c.ServiceRevenueAccountId.Value, d.PeriodDate, d.PeriodDate, docNo, -d.Amount, desc, SourceCode: "SRVDEF")
                    ], ct);
                    d.Recognized = true;
                    d.GlDocNo = docNo;
                    recognizedCount++;
                }
            }
            await db.SaveChangesAsync(ct);
            return recognizedCount;
        }, ct);
    }

    // ── Field Service Orders ──────────────────────────────────────────────────

    public Task<ServiceOrder> GetOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.ServiceOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Service order #{id} not found."), ct);

    public Task<ServiceOrder> CancelOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var order = await db.ServiceOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Service order #{id} not found.");
            if (order.Status is ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ConflictDomainException($"Cannot cancel a {order.Status} service order.");
            order.Status = ServiceOrderStatus.Cancelled;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<List<ServiceOrder>> ListOrdersAsync(CallerContext caller, ServiceOrderStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ServiceOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<ServiceOrder> CreateOrderAsync(CallerContext caller, CreateServiceOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            ServiceItem? srvItem = null;
            if (req.ServiceItemId.HasValue)
            {
                srvItem = await db.ServiceItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.ServiceItemId.Value, ct)
                    ?? throw new NotFoundDomainException($"Service item #{req.ServiceItemId.Value} not found.");
            }

            var no = await FoundationService.AllocateNextNoAsync(db, "SRVO", today, ct);
            var order = new ServiceOrder
            {
                OrderNo = no,
                CustomerId = req.CustomerId,
                ServiceItemId = req.ServiceItemId,
                Priority = req.Priority,
                SlaResponseHours = req.SlaResponseHours,
                SlaResolveHours = req.SlaResolveHours,
                CreatedBy = caller.Email
            };

            if (req.Lines != null)
            {
                var lineNo = 10;
                foreach (var l in req.Lines)
                {
                    var underWarranty = l.CoveredByWarrantyOverride ?? (srvItem != null && l.Kind switch
                    {
                        ServiceOrderLineKind.Part => srvItem.WarrantyPartsUntil.HasValue && today <= srvItem.WarrantyPartsUntil.Value,
                        ServiceOrderLineKind.Labor => srvItem.WarrantyLaborUntil.HasValue && today <= srvItem.WarrantyLaborUntil.Value,
                        _ => false
                    });
                    order.Lines.Add(new ServiceOrderLine
                    {
                        LineNo = lineNo,
                        Kind = l.Kind,
                        Description = l.Description.Trim(),
                        Qty = l.Qty,
                        UnitPrice = l.UnitPrice,
                        CoveredByWarranty = underWarranty
                    });
                    lineNo += 10;
                }
            }

            db.ServiceOrders.Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<ServiceOrder> DispatchOrderAsync(CallerContext caller, int id, string technician, int? loanerItemId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(technician)) throw new ValidationDomainException("Technician name is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var order = await db.ServiceOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Service order #{id} not found.");
            if (order.Status != ServiceOrderStatus.Open)
                throw new ConflictDomainException($"Service order '{order.OrderNo}' cannot be dispatched in status {order.Status}.");

            if (loanerItemId.HasValue)
            {
                var loaner = await db.LoanerItems.FirstOrDefaultAsync(x => x.Id == loanerItemId.Value, ct)
                    ?? throw new NotFoundDomainException($"Loaner item #{loanerItemId.Value} not found.");
                if (loaner.Status != LoanerStatus.Available)
                    throw new ConflictDomainException($"Loaner '{loaner.Code}' is not available ({loaner.Status}).");
                loaner.Status = LoanerStatus.Lent;
                loaner.CurrentlyLentToOrderId = order.Id;
                loaner.Version++;
                order.LoanerItemId = loaner.Id;
            }

            order.AssignedTechnician = technician.Trim();
            order.RespondedAt ??= DateTimeOffset.UtcNow;
            order.Status = ServiceOrderStatus.Dispatched;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<ServiceOrder> ResolveOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var order = await db.ServiceOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Service order #{id} not found.");
            if (order.Status is not (ServiceOrderStatus.Dispatched or ServiceOrderStatus.InProgress or ServiceOrderStatus.Open))
                throw new ConflictDomainException($"Service order '{order.OrderNo}' cannot be resolved in status {order.Status}.");

            if (order.LoanerItemId.HasValue)
            {
                var loaner = await db.LoanerItems.FirstOrDefaultAsync(x => x.Id == order.LoanerItemId.Value, ct);
                if (loaner != null && loaner.CurrentlyLentToOrderId == order.Id)
                {
                    loaner.Status = LoanerStatus.Available;
                    loaner.CurrentlyLentToOrderId = null;
                    loaner.Version++;
                }
            }

            order.ResolvedAt = DateTimeOffset.UtcNow;
            order.Status = ServiceOrderStatus.Resolved;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<ServiceOrder> InvoiceOrderAsync(CallerContext caller, int id, InvoiceServiceOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var order = await db.ServiceOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Service order #{id} not found.");
            if (order.Status != ServiceOrderStatus.Resolved)
                throw new ConflictDomainException($"Service order '{order.OrderNo}' must be Resolved before invoicing.");

            var billableTotal = Math.Round(order.Lines.Where(l => !l.CoveredByWarranty).Sum(l => l.Qty * l.UnitPrice), 2, MidpointRounding.ToEven);
            if (billableTotal > 0m)
            {
                var docNo = $"{order.OrderNo}-INV";
                var desc = $"Field service invoice {order.OrderNo}";
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, req.ReceivableAccountId, req.PostingDate, req.PostingDate, docNo, billableTotal, desc, SourceCode: "SRVINV"),
                    new PostingLineInput(20, req.ServiceRevenueAccountId, req.PostingDate, req.PostingDate, docNo, -billableTotal, desc, SourceCode: "SRVINV")
                ], ct);
                order.InvoicedGlDocNo = docNo;
            }

            order.Status = ServiceOrderStatus.Invoiced;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }
}
