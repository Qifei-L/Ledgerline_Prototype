using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Mfg;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssemblyOrderStatus { Open = 0, Posted = 1, Cancelled = 2 }

public sealed class AssemblyBom : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ParentItemId { get; set; }
    public string Description { get; set; } = "";
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
    public List<AssemblyBomLine> Lines { get; set; } = [];
}

public sealed class AssemblyBomLine
{
    public int Id { get; set; }
    public int AssemblyBomId { get; set; }
    public int LineNo { get; set; }
    public int ComponentItemId { get; set; }
    public decimal QuantityPer { get; set; }
    public string UnitOfMeasure { get; set; } = "";
    public AssemblyBom? AssemblyBom { get; set; }
}

public sealed class AssemblyOrder : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string OrderNo { get; set; } = "";
    public int ItemId { get; set; }
    public string LocationCode { get; set; } = "";
    public decimal Quantity { get; set; }
    public DateOnly PostingDate { get; set; }
    public AssemblyOrderStatus Status { get; set; } = AssemblyOrderStatus.Open;
    public decimal TotalComponentCost { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
    public List<AssemblyOrderLine> Lines { get; set; } = [];
}

public sealed class AssemblyOrderLine
{
    public int Id { get; set; }
    public int AssemblyOrderId { get; set; }
    public int LineNo { get; set; }
    public int ComponentItemId { get; set; }
    public decimal QuantityToConsume { get; set; }
    public decimal UnitCost { get; set; }
    public AssemblyOrder? AssemblyOrder { get; set; }
}

public sealed class ShopCalendar : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int WorkDaysPerWeek { get; set; } = 5;
    public decimal HoursPerDay { get; set; } = 8m;
    public int Version { get; set; } = 1;
}

public static class MfgAssemblyDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<AssemblyBom> AssemblyBoms => db.Set<AssemblyBom>();
        public DbSet<AssemblyBomLine> AssemblyBomLines => db.Set<AssemblyBomLine>();
        public DbSet<AssemblyOrder> AssemblyOrders => db.Set<AssemblyOrder>();
        public DbSet<AssemblyOrderLine> AssemblyOrderLines => db.Set<AssemblyOrderLine>();
        public DbSet<ShopCalendar> ShopCalendars => db.Set<ShopCalendar>();
    }
}

public sealed class MfgAssemblyDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AssemblyBom>(b =>
        {
            b.ToTable("mfg_assembly_bom");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ParentItemId).IsUnique();
            b.HasMany(x => x.Lines).WithOne(l => l.AssemblyBom).HasForeignKey(l => l.AssemblyBomId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssemblyBomLine>(b =>
        {
            b.ToTable("mfg_assembly_bom_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.QuantityPer).HasPrecision(18, 4);
            b.Property(x => x.UnitOfMeasure).HasMaxLength(24);
        });

        modelBuilder.Entity<AssemblyOrder>(b =>
        {
            b.ToTable("mfg_assembly_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.TotalComponentCost).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasMany(x => x.Lines).WithOne(l => l.AssemblyOrder).HasForeignKey(l => l.AssemblyOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssemblyOrderLine>(b =>
        {
            b.ToTable("mfg_assembly_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.QuantityToConsume).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
        });

        modelBuilder.Entity<ShopCalendar>(b =>
        {
            b.ToTable("mfg_shop_calendar");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.HoursPerDay).HasPrecision(6, 2);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });
    }
}

public sealed record AssemblyBomLineInput(int ComponentItemId, decimal QuantityPer, string UnitOfMeasure = "");
public sealed record UpsertAssemblyBomRequest(int ParentItemId, string Description, bool Active = true, List<AssemblyBomLineInput>? Lines = null);
public sealed record CreateAssemblyOrderRequest(int ItemId, string LocationCode, decimal Quantity, DateOnly PostingDate, string? OrderNo = null);
public sealed record UpsertShopCalendarRequest(string Code, string Description, int WorkDaysPerWeek = 5, decimal HoursPerDay = 8m);

public sealed class MfgAssemblyService(IBookContextFactory factory)
{
    public Task<List<AssemblyBom>> ListAssemblyBomsAsync(CallerContext caller, int? parentItemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.AssemblyBoms.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (parentItemId.HasValue) q = q.Where(x => x.ParentItemId == parentItemId.Value);
            return q.OrderBy(x => x.ParentItemId).ToListAsync(ct);
        }, ct);

    public Task<AssemblyBom> UpsertAssemblyBomAsync(CallerContext caller, UpsertAssemblyBomRequest req, CancellationToken ct = default)
    {
        var lines = req.Lines ?? [];
        if (lines.Count == 0) throw new ValidationDomainException("Assembly BOM requires at least one component line.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.AssemblyBoms.Include(x => x.Lines).FirstOrDefaultAsync(x => x.ParentItemId == req.ParentItemId, ct);
            if (row == null) { row = new AssemblyBom { ParentItemId = req.ParentItemId }; db.AssemblyBoms.Add(row); }
            else { db.AssemblyBomLines.RemoveRange(row.Lines); row.Lines.Clear(); }
            row.Description = req.Description.Trim();
            row.Active = req.Active;
            row.Version++;
            var ln = 10;
            foreach (var l in lines)
            {
                if (l.ComponentItemId == req.ParentItemId)
                    throw new ValidationDomainException("Assembly BOM cannot reference itself.");
                row.Lines.Add(new AssemblyBomLine
                {
                    LineNo = ln,
                    ComponentItemId = l.ComponentItemId,
                    QuantityPer = l.QuantityPer,
                    UnitOfMeasure = l.UnitOfMeasure.Trim().ToUpperInvariant()
                });
                ln += 10;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteAssemblyBomAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.AssemblyBoms.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Assembly BOM #{id} not found.");
            db.AssemblyBoms.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<AssemblyOrder>> ListAssemblyOrdersAsync(CallerContext caller, AssemblyOrderStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.AssemblyOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<AssemblyOrder> GetAssemblyOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.AssemblyOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Assembly order #{id} not found."), ct);

    public Task<AssemblyOrder> CreateAssemblyOrderAsync(CallerContext caller, CreateAssemblyOrderRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m) throw new ValidationDomainException("Assembly quantity must be positive.");
        var loc = CodeNormalizer.NormalizeCode(req.LocationCode, "location_code");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var bom = await db.AssemblyBoms.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo))
                .FirstOrDefaultAsync(x => x.ParentItemId == req.ItemId && x.Active, ct)
                ?? throw new NotFoundDomainException($"Active assembly BOM for item #{req.ItemId} not found.");

            var compIds = bom.Lines.Select(l => l.ComponentItemId).Distinct().ToList();
            var items = await db.Items.AsNoTracking().Where(i => compIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);

            var orderNo = string.IsNullOrWhiteSpace(req.OrderNo)
                ? $"ASM-{req.PostingDate:yyyyMMdd}-{await db.AssemblyOrders.CountAsync(ct) + 1:D4}"
                : req.OrderNo.Trim();

            var order = new AssemblyOrder
            {
                OrderNo = orderNo,
                ItemId = req.ItemId,
                LocationCode = loc,
                Quantity = req.Quantity,
                PostingDate = req.PostingDate,
                Status = AssemblyOrderStatus.Open,
                CreatedBy = caller.Email
            };

            decimal totalCost = 0m;
            var ln = 10;
            foreach (var l in bom.Lines)
            {
                var qty = Math.Round(l.QuantityPer * req.Quantity, 4, MidpointRounding.ToEven);
                var unitCost = items.TryGetValue(l.ComponentItemId, out var it) ? it.StandardCost : 0m;
                totalCost += Math.Round(qty * unitCost, 2, MidpointRounding.ToEven);
                order.Lines.Add(new AssemblyOrderLine
                {
                    LineNo = ln,
                    ComponentItemId = l.ComponentItemId,
                    QuantityToConsume = qty,
                    UnitCost = unitCost
                });
                ln += 10;
            }
            order.TotalComponentCost = totalCost;
            db.AssemblyOrders.Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<AssemblyOrder> PostAssemblyOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var order = await db.AssemblyOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Assembly order #{id} not found.");
            if (order.Status != AssemblyOrderStatus.Open)
                throw new ConflictDomainException($"Assembly order '{order.OrderNo}' is already {order.Status}.");

            foreach (var l in order.Lines)
            {
                var entryNo = await GlPostingEngine.NextSequenceAsync(db, "item_ledger_entry", 1, ct);
                db.ItemLedgerEntries.Add(new ItemLedgerEntry
                {
                    EntryNo = entryNo,
                    ItemId = l.ComponentItemId,
                    LocationCode = order.LocationCode,
                    PostingDate = order.PostingDate,
                    EntryType = ItemLedgerEntryType.NegativeAdjmt,
                    DocumentNo = order.OrderNo,
                    Description = $"Assembly consumption ({order.OrderNo})",
                    Quantity = -l.QuantityToConsume,
                    RemainingQuantity = 0m,
                    UnitCost = l.UnitCost,
                    Open = false,
                    CreatedBy = caller.Email
                });
            }

            var outUnitCost = order.Quantity > 0m ? Math.Round(order.TotalComponentCost / order.Quantity, 4, MidpointRounding.ToEven) : 0m;
            var outEntryNo = await GlPostingEngine.NextSequenceAsync(db, "item_ledger_entry", 1, ct);
            db.ItemLedgerEntries.Add(new ItemLedgerEntry
            {
                EntryNo = outEntryNo,
                ItemId = order.ItemId,
                LocationCode = order.LocationCode,
                PostingDate = order.PostingDate,
                EntryType = ItemLedgerEntryType.PositiveAdjmt,
                DocumentNo = order.OrderNo,
                Description = $"Assembly output ({order.OrderNo})",
                Quantity = order.Quantity,
                RemainingQuantity = order.Quantity,
                UnitCost = outUnitCost,
                Open = true,
                CreatedBy = caller.Email
            });

            order.Status = AssemblyOrderStatus.Posted;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<AssemblyOrder> CancelAssemblyOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var order = await db.AssemblyOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Assembly order #{id} not found.");
            if (order.Status != AssemblyOrderStatus.Open)
                throw new ConflictDomainException($"Only Open assembly orders can be cancelled (current status: {order.Status}).");
            order.Status = AssemblyOrderStatus.Cancelled;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<List<ShopCalendar>> ListShopCalendarsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ShopCalendars.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ShopCalendar> UpsertShopCalendarAsync(CallerContext caller, UpsertShopCalendarRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "shop_calendar_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShopCalendars.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ShopCalendar { Code = code }; db.ShopCalendars.Add(row); }
            row.Description = req.Description.Trim();
            row.WorkDaysPerWeek = Math.Clamp(req.WorkDaysPerWeek, 1, 7);
            row.HoursPerDay = Math.Clamp(req.HoursPerDay, 1m, 24m);
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteShopCalendarAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "shop_calendar_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShopCalendars.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Shop calendar '{code}' not found.");
            db.ShopCalendars.Remove(row);
            return true;
        }, ct);
    }
}

public static class MfgAssemblyEndpoints
{
    public static RouteGroupBuilder MapMfgAssemblyEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/mfg").WithTags("Manufacturing");

        grp.MapGet("/assembly-boms", async (HttpContext ctx, string bookSlug, int? parentItemId, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAssemblyBomsAsync(await resolveCaller(ctx, bookSlug, ct), parentItemId, ct)));
        grp.MapPost("/assembly-boms", async (HttpContext ctx, string bookSlug, UpsertAssemblyBomRequest req, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAssemblyBomAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/assembly-boms/{id:int}", async (HttpContext ctx, string bookSlug, int id, MfgAssemblyService svc, CancellationToken ct) =>
        {
            await svc.DeleteAssemblyBomAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/assembly-orders", async (HttpContext ctx, string bookSlug, AssemblyOrderStatus? status, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAssemblyOrdersAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));
        grp.MapGet("/assembly-orders/{id:int}", async (HttpContext ctx, string bookSlug, int id, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAssemblyOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        grp.MapPost("/assembly-orders", async (HttpContext ctx, string bookSlug, CreateAssemblyOrderRequest req, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateAssemblyOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/assembly-orders/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostAssemblyOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        grp.MapPost("/assembly-orders/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelAssemblyOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapGet("/shop-calendars", async (HttpContext ctx, string bookSlug, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListShopCalendarsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/shop-calendars", async (HttpContext ctx, string bookSlug, UpsertShopCalendarRequest req, MfgAssemblyService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertShopCalendarAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/shop-calendars/{code}", async (HttpContext ctx, string bookSlug, string code, MfgAssemblyService svc, CancellationToken ct) =>
        {
            await svc.DeleteShopCalendarAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        return bookGroup;
    }
}
