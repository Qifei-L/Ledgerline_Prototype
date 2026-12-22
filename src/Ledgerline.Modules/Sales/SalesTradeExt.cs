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

namespace Ledgerline.Modules.Sales;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SalesBlanketStatus
{
    Open = 0,
    Released = 1,
    Closed = 2
}

/// <summary>Long-term Sales Blanket Order (framework agreement) supporting partial call-off releases.</summary>
public sealed class SalesBlanketOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public int CustomerId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public SalesBlanketStatus Status { get; set; } = SalesBlanketStatus.Open;
    public string Description { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }
    public List<SalesBlanketOrderLine> Lines { get; set; } = [];
}

public sealed class SalesBlanketOrderLine
{
    public int Id { get; set; }
    public int BlanketOrderId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal QtyReleased { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal RemainingQty => Qty - QtyReleased;
    public SalesBlanketOrder? BlanketOrder { get; set; }
}

public static class SalesTradeExtDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<SalesBlanketOrder> SalesBlanketOrders => db.Set<SalesBlanketOrder>();
        public DbSet<SalesBlanketOrderLine> SalesBlanketOrderLines => db.Set<SalesBlanketOrderLine>();
    }
}

public sealed class SalesTradeExtDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SalesBlanketOrder>(b =>
        {
            b.ToTable("sales_blanket_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(16).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesBlanketOrderLine>(b =>
        {
            b.ToTable("sales_blanket_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.QtyReleased).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.DiscountPct).HasPrecision(10, 4);
            b.Ignore(x => x.RemainingQty);
            b.HasIndex(x => new { x.BlanketOrderId, x.LineNo }).IsUnique();
            b.HasOne(x => x.BlanketOrder).WithMany(h => h.Lines).HasForeignKey(x => x.BlanketOrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record SalesBlanketLineInput(int? ItemId, string Description, decimal Qty, decimal UnitPrice, decimal DiscountPct = 0m);

public sealed record CreateSalesBlanketOrderRequest(
    int CustomerId,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    IReadOnlyList<SalesBlanketLineInput> Lines,
    string CurrencyCode = "",
    string Description = "");

public sealed record SalesBlanketReleaseLineInput(int LineNo, decimal Qty);

public sealed record ReleaseSalesBlanketRequest(
    DateOnly OrderDate,
    IReadOnlyList<SalesBlanketReleaseLineInput>? Lines = null);

public sealed class SalesTradeExtService(IBookContextFactory factory)
{
    public Task<List<SalesBlanketOrder>> ListBlanketOrdersAsync(CallerContext caller, SalesBlanketStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.SalesBlanketOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<SalesBlanketOrder> CreateBlanketOrderAsync(CallerContext caller, CreateSalesBlanketOrderRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0) throw new ValidationDomainException("Blanket order requires at least one line.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "SBO", req.ValidFrom, ct);
            var order = new SalesBlanketOrder
            {
                OrderNo = no,
                CustomerId = req.CustomerId,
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
                order.Lines.Add(new SalesBlanketOrderLine
                {
                    LineNo = lineNo,
                    ItemId = l.ItemId,
                    Description = l.Description.Trim(),
                    Qty = l.Qty,
                    UnitPrice = l.UnitPrice,
                    DiscountPct = l.DiscountPct
                });
                lineNo += 10;
            }
            db.SalesBlanketOrders.Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<SalesBlanketOrder> ReleaseCallOffAsync(CallerContext caller, int id, ReleaseSalesBlanketRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var bo = await db.SalesBlanketOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Sales blanket order #{id} not found.");
            if (bo.Status == SalesBlanketStatus.Closed)
                throw new ConflictDomainException($"Sales blanket order '{bo.OrderNo}' is Closed.");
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

            if (!anyReleased) throw new ValidationDomainException("No quantities to release on blanket order.");
            bo.Status = bo.Lines.All(l => l.RemainingQty <= 0m) ? SalesBlanketStatus.Closed : SalesBlanketStatus.Released;
            bo.Version++;
            await db.SaveChangesAsync(ct);
            return bo;
        }, ct);
    }
}

public static class SalesTradeExtEndpoints
{
    public static RouteGroupBuilder MapSalesTradeExtEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/sales/blanket-orders").WithTags("Sales");

        grp.MapGet("", async (HttpContext ctx, string bookSlug, SalesBlanketStatus? status, SalesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBlanketOrdersAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));

        grp.MapPost("", async (HttpContext ctx, string bookSlug, CreateSalesBlanketOrderRequest req, SalesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateBlanketOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/{id:int}/release", async (HttpContext ctx, string bookSlug, int id, ReleaseSalesBlanketRequest req, SalesTradeExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReleaseCallOffAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        return bookGroup;
    }
}
