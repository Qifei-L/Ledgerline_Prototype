using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Purchases;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PurchaseBlanketStatus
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

/// <summary>Long-term Purchase Blanket Order (vendor framework agreement) supporting partial call-off releases.</summary>
public sealed class PurchaseBlanketOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public int VendorId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public PurchaseBlanketStatus Status { get; set; } = PurchaseBlanketStatus.Open;
    public string Description { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<PurchaseBlanketOrderLine> Lines { get; set; } = [];
}

public sealed class PurchaseBlanketOrderLine
{
    public int Id { get; set; }
    public int BlanketOrderId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal QtyReleased { get; set; }
    public decimal UnitCost { get; set; }
    public decimal RemainingQty => Qty - QtyReleased;
    public PurchaseBlanketOrder? BlanketOrder { get; set; }
}

/// <summary>Internal Purchase Requisition supporting submit, approve/reject, and conversion to Purchase Order.</summary>
public sealed class PurchaseRequisition : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string RequisitionNo { get; set; } = "";
    public string RequestedBy { get; set; } = "";
    public DateOnly NeededByDate { get; set; }
    public string Department { get; set; } = "";
    public RequisitionStatus Status { get; set; } = RequisitionStatus.Draft;
    public string Notes { get; set; } = "";
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<PurchaseRequisitionLine> Lines { get; set; } = [];
}

public sealed class PurchaseRequisitionLine
{
    public int Id { get; set; }
    public int RequisitionId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public int? PreferredVendorId { get; set; }
    public decimal EstimatedUnitCost { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string? ConvertedPoNo { get; set; }
    public PurchaseRequisition? Requisition { get; set; }
}

public static class PurchasesTradeExtDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<PurchaseBlanketOrder> PurchaseBlanketOrders => db.Set<PurchaseBlanketOrder>();
        public DbSet<PurchaseBlanketOrderLine> PurchaseBlanketOrderLines => db.Set<PurchaseBlanketOrderLine>();
        public DbSet<PurchaseRequisition> PurchaseRequisitions => db.Set<PurchaseRequisition>();
        public DbSet<PurchaseRequisitionLine> PurchaseRequisitionLines => db.Set<PurchaseRequisitionLine>();
    }
}

public sealed class PurchasesTradeExtDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PurchaseBlanketOrder>(b =>
        {
            b.ToTable("purch_blanket_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseBlanketOrderLine>(b =>
        {
            b.ToTable("purch_blanket_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.QtyReleased).HasPrecision(20, 6);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.Ignore(x => x.RemainingQty);
            b.HasIndex(x => new { x.BlanketOrderId, x.LineNo }).IsUnique();
            b.HasOne(x => x.BlanketOrder).WithMany(h => h.Lines).HasForeignKey(x => x.BlanketOrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseRequisition>(b =>
        {
            b.ToTable("purch_requisition");
            b.HasKey(x => x.Id);
            b.Property(x => x.RequisitionNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.RequestedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Notes).HasMaxLength(400).IsRequired();
            b.Property(x => x.ApprovedBy).HasMaxLength(160);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.RequisitionNo).IsUnique();
        });

        modelBuilder.Entity<PurchaseRequisitionLine>(b =>
        {
            b.ToTable("purch_requisition_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.EstimatedUnitCost).HasPrecision(20, 6);
            b.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
            b.Property(x => x.ConvertedPoNo).HasMaxLength(64);
            b.HasIndex(x => new { x.RequisitionId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Requisition).WithMany(r => r.Lines).HasForeignKey(x => x.RequisitionId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.PreferredVendorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record PurchaseBlanketLineInput(int? ItemId, string Description, decimal Qty, decimal UnitCost);

public sealed record CreatePurchaseBlanketOrderRequest(
    int VendorId,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    IReadOnlyList<PurchaseBlanketLineInput> Lines,
    string CurrencyCode = "",
    string Description = "");

public sealed record PurchaseBlanketReleaseLineInput(int LineNo, decimal Qty);

public sealed record ReleasePurchaseBlanketRequest(
    DateOnly OrderDate,
    IReadOnlyList<PurchaseBlanketReleaseLineInput>? Lines = null);

public sealed record RequisitionLineInput(int? ItemId, string Description, decimal Qty, int? PreferredVendorId, decimal EstimatedUnitCost, string CurrencyCode = "");

public sealed record CreateRequisitionRequest(
    DateOnly NeededByDate,
    IReadOnlyList<RequisitionLineInput> Lines,
    string Department = "",
    string Notes = "");

public sealed class PurchasesTradeExtService(IBookContextFactory factory)
{
    public Task<List<PurchaseBlanketOrder>> ListBlanketOrdersAsync(CallerContext caller, PurchaseBlanketStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.PurchaseBlanketOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<PurchaseBlanketOrder> CreateBlanketOrderAsync(CallerContext caller, CreatePurchaseBlanketOrderRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0) throw new ValidationDomainException("Purchase blanket order requires at least one line.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "PBO", req.ValidFrom, ct);
            var order = new PurchaseBlanketOrder
            {
                OrderNo = no,
                VendorId = req.VendorId,
                CurrencyCode = req.CurrencyCode.Trim().ToUpperInvariant(),
                ValidFrom = req.ValidFrom,
                ValidTo = req.ValidTo,
                Description = req.Description.Trim(),
                CreatedBy = caller.Email
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Qty <= 0m) throw new ValidationDomainException("Blanket line quantity must be positive.");
                order.Lines.Add(new PurchaseBlanketOrderLine
                {
                    LineNo = lineNo,
                    ItemId = l.ItemId,
                    Description = l.Description.Trim(),
                    Qty = l.Qty,
                    UnitCost = l.UnitCost
                });
                lineNo += 10;
            }
            db.PurchaseBlanketOrders.Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<PurchaseBlanketOrder> ReleaseCallOffAsync(CallerContext caller, int id, ReleasePurchaseBlanketRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var bo = await db.PurchaseBlanketOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase blanket order #{id} not found.");
            if (bo.Status == PurchaseBlanketStatus.Closed)
                throw new ConflictDomainException($"Purchase blanket order '{bo.OrderNo}' is Closed.");
            if (bo.ValidTo.HasValue && req.OrderDate > bo.ValidTo.Value)
                throw new ValidationDomainException($"Release date {req.OrderDate:yyyy-MM-dd} is past blanket validity {bo.ValidTo:yyyy-MM-dd}.");

            var map = req.Lines?.ToDictionary(x => x.LineNo, x => x.Qty);
            bool anyReleased = false;
            foreach (var l in bo.Lines)
            {
                var qty = map != null ? map.GetValueOrDefault(l.LineNo, 0m) : l.RemainingQty;
                if (qty <= 0m) continue;
                if (qty > l.RemainingQty)
                    throw new ValidationDomainException($"Line {l.LineNo} call-off ({qty}) exceeds remaining ({l.RemainingQty}).");
                l.QtyReleased += qty;
                anyReleased = true;
            }

            if (!anyReleased) throw new ValidationDomainException("No quantities to release on purchase blanket order.");
            bo.Status = bo.Lines.All(l => l.RemainingQty <= 0m) ? PurchaseBlanketStatus.Closed : PurchaseBlanketStatus.Released;
            bo.Version++;
            await db.SaveChangesAsync(ct);
            return bo;
        }, ct);
    }

    // ── Purchase Requisitions ─────────────────────────────────────────────────

    public Task<List<PurchaseRequisition>> ListRequisitionsAsync(CallerContext caller, RequisitionStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.PurchaseRequisitions.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<PurchaseRequisition> CreateRequisitionAsync(CallerContext caller, CreateRequisitionRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0) throw new ValidationDomainException("Requisition requires at least one line.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "REQ", req.NeededByDate, ct);
            var r = new PurchaseRequisition
            {
                RequisitionNo = no,
                RequestedBy = caller.Email,
                NeededByDate = req.NeededByDate,
                Department = req.Department.Trim(),
                Notes = req.Notes.Trim()
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Qty <= 0m) throw new ValidationDomainException("Requisition line quantity must be positive.");
                r.Lines.Add(new PurchaseRequisitionLine
                {
                    LineNo = lineNo,
                    ItemId = l.ItemId,
                    Description = l.Description.Trim(),
                    Qty = l.Qty,
                    PreferredVendorId = l.PreferredVendorId,
                    EstimatedUnitCost = l.EstimatedUnitCost,
                    CurrencyCode = l.CurrencyCode.Trim().ToUpperInvariant()
                });
                lineNo += 10;
            }
            db.PurchaseRequisitions.Add(r);
            await db.SaveChangesAsync(ct);
            return r;
        }, ct);
    }

    public Task<PurchaseRequisition> SubmitRequisitionAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        TransitionRequisitionAsync(caller, id, RequisitionStatus.Draft, RequisitionStatus.Submitted, null, ct);

    public Task<PurchaseRequisition> ApproveRequisitionAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        TransitionRequisitionAsync(caller, id, RequisitionStatus.Submitted, RequisitionStatus.Approved, null, ct);

    public Task<PurchaseRequisition> RejectRequisitionAsync(CallerContext caller, int id, string reason, CancellationToken ct = default) =>
        TransitionRequisitionAsync(caller, id, RequisitionStatus.Submitted, RequisitionStatus.Rejected, reason, ct);

    public Task<PurchaseRequisition> ConvertRequisitionAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        TransitionRequisitionAsync(caller, id, RequisitionStatus.Approved, RequisitionStatus.Converted, null, ct);

    private Task<PurchaseRequisition> TransitionRequisitionAsync(CallerContext caller, int id, RequisitionStatus expected, RequisitionStatus next, string? reason, CancellationToken ct)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var r = await db.PurchaseRequisitions.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase requisition #{id} not found.");
            if (r.Status != expected)
                throw new ConflictDomainException($"Requisition '{r.RequisitionNo}' must be {expected} to transition to {next} (current: {r.Status}).");

            r.Status = next;
            if (next == RequisitionStatus.Approved)
            {
                r.ApprovedBy = caller.Email;
                r.ApprovedAt = DateTimeOffset.UtcNow;
            }
            else if (next == RequisitionStatus.Rejected)
            {
                r.RejectionReason = (reason ?? "").Trim();
            }
            else if (next == RequisitionStatus.Converted)
            {
                var poRef = await FoundationService.AllocateNextNoAsync(db, "PO-REQ", DateOnly.FromDateTime(DateTime.UtcNow), ct);
                foreach (var l in r.Lines) l.ConvertedPoNo = poRef;
            }
            r.Version++;
            await db.SaveChangesAsync(ct);
            return r;
        }, ct);
    }
}

public static class PurchasesTradeExtEndpoints
{
    public static RouteGroupBuilder MapPurchasesTradeExtEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var bo = bookGroup.MapGroup("/purchases/blanket-orders").WithTags("Purchases");
        bo.MapGet("", async (HttpContext ctx, string bookSlug, PurchaseBlanketStatus? status, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBlanketOrdersAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));
        bo.MapPost("", async (HttpContext ctx, string bookSlug, CreatePurchaseBlanketOrderRequest req, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateBlanketOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        bo.MapPost("/{id:int}/release", async (HttpContext ctx, string bookSlug, int id, ReleasePurchaseBlanketRequest req, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReleaseCallOffAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        var reqs = bookGroup.MapGroup("/purchases/requisitions").WithTags("Purchases");
        reqs.MapGet("", async (HttpContext ctx, string bookSlug, RequisitionStatus? status, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRequisitionsAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));
        reqs.MapPost("", async (HttpContext ctx, string bookSlug, CreateRequisitionRequest req, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateRequisitionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        reqs.MapPost("/{id:int}/submit", async (HttpContext ctx, string bookSlug, int id, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.SubmitRequisitionAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        reqs.MapPost("/{id:int}/approve", async (HttpContext ctx, string bookSlug, int id, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApproveRequisitionAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        reqs.MapPost("/{id:int}/reject", async (HttpContext ctx, string bookSlug, int id, string? reason, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.RejectRequisitionAsync(await resolveCaller(ctx, bookSlug, ct), id, reason ?? "", ct)));
        reqs.MapPost("/{id:int}/convert", async (HttpContext ctx, string bookSlug, int id, PurchasesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ConvertRequisitionAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        return bookGroup;
    }
}
