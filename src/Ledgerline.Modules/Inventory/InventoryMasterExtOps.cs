using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Inventory;

public sealed class ItemDiscountGroup : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Active { get; set; } = true;
}

public sealed class OverReceiptCodeDef : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal TolerancePct { get; set; }
    public bool DefaultCode { get; set; }
    public bool ApprovalRequired { get; set; }
}

public sealed class CountingPeriodDef : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int CountFrequencyPerYear { get; set; } = 1;
}

internal static class InventoryMasterExtDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<ItemDiscountGroup> ItemDiscountGroups => db.Set<ItemDiscountGroup>();
        internal DbSet<OverReceiptCodeDef> OverReceiptCodes => db.Set<OverReceiptCodeDef>();
        internal DbSet<CountingPeriodDef> CountingPeriods => db.Set<CountingPeriodDef>();
    }
}

public sealed class InventoryMasterExtDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder mb)
    {
        mb.Entity<ItemDiscountGroup>(e =>
        {
            e.ToTable("inv_item_disc_group");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Description).HasMaxLength(200);
        });

        mb.Entity<OverReceiptCodeDef>(e =>
        {
            e.ToTable("inv_over_receipt_code");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.TolerancePct).HasPrecision(10, 4);
        });

        mb.Entity<CountingPeriodDef>(e =>
        {
            e.ToTable("inv_counting_period");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Description).HasMaxLength(200);
        });
    }
}

public sealed record UpsertItemDiscountGroupRequest(string Code, string Description = "", bool Active = true);
public sealed record UpsertOverReceiptCodeRequest(string Code, string Description = "", decimal TolerancePct = 0m, bool DefaultCode = false, bool ApprovalRequired = false);
public sealed record UpsertCountingPeriodRequest(string Code, string Description = "", int CountFrequencyPerYear = 1);

public sealed class InventoryMasterExtService(IBookContextFactory factory)
{
    public Task<List<ItemDiscountGroup>> ListDiscountGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ItemDiscountGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ItemDiscountGroup> UpsertDiscountGroupAsync(CallerContext caller, UpsertItemDiscountGroupRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "item_disc_group");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.ItemDiscountGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ItemDiscountGroup { Code = code }; db.ItemDiscountGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.Active = req.Active;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<OverReceiptCodeDef>> ListOverReceiptCodesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.OverReceiptCodes.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<OverReceiptCodeDef> UpsertOverReceiptCodeAsync(CallerContext caller, UpsertOverReceiptCodeRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "over_receipt_code");
        if (req.TolerancePct < 0m || req.TolerancePct > 100m)
            throw new ValidationDomainException("TolerancePct must be between 0 and 100.");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.OverReceiptCodes.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new OverReceiptCodeDef { Code = code }; db.OverReceiptCodes.Add(row); }
            row.Description = req.Description.Trim();
            row.TolerancePct = req.TolerancePct;
            row.DefaultCode = req.DefaultCode;
            row.ApprovalRequired = req.ApprovalRequired;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<CountingPeriodDef>> ListCountingPeriodsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.CountingPeriods.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<CountingPeriodDef> UpsertCountingPeriodAsync(CallerContext caller, UpsertCountingPeriodRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "counting_period");
        if (req.CountFrequencyPerYear <= 0)
            throw new ValidationDomainException("CountFrequencyPerYear must be > 0.");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.CountingPeriods.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new CountingPeriodDef { Code = code }; db.CountingPeriods.Add(row); }
            row.Description = req.Description.Trim();
            row.CountFrequencyPerYear = req.CountFrequencyPerYear;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }
}

public static class InventoryMasterExtEndpoints
{
    public static RouteGroupBuilder MapInventoryMasterExtEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var g = bookGroup.MapGroup("/inventory").WithTags("Inventory Master Extensions");

        g.MapGet("/discount-groups", async (HttpContext ctx, string bookSlug, InventoryMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDiscountGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        g.MapPost("/discount-groups", async (HttpContext ctx, string bookSlug, UpsertItemDiscountGroupRequest req, InventoryMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDiscountGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/over-receipt-codes", async (HttpContext ctx, string bookSlug, InventoryMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListOverReceiptCodesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        g.MapPost("/over-receipt-codes", async (HttpContext ctx, string bookSlug, UpsertOverReceiptCodeRequest req, InventoryMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertOverReceiptCodeAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/counting-periods", async (HttpContext ctx, string bookSlug, InventoryMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCountingPeriodsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        g.MapPost("/counting-periods", async (HttpContext ctx, string bookSlug, UpsertCountingPeriodRequest req, InventoryMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertCountingPeriodAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
