using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Purchases;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpecialOrderStatus { Linked = 0, Fulfilled = 1, Cancelled = 2 }

public sealed class PurchaseInvoiceDiscount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal MinimumAmount { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal ServiceCharge { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class RecurringPurchaseLine : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int? DefaultVendorId { get; set; }
    public int Version { get; set; } = 1;
    public List<RecurringPurchaseLineItem> Items { get; set; } = [];
}

public sealed class RecurringPurchaseLineItem
{
    public int Id { get; set; }
    public int RecurringPurchaseLineId { get; set; }
    public int LineNo { get; set; }
    public int? ItemId { get; set; }
    public int? GlAccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1m;
    public decimal DirectUnitCost { get; set; }
    public RecurringPurchaseLine? RecurringPurchaseLine { get; set; }
}

public sealed class SpecialOrderLink : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public string SalesOrderNo { get; set; } = "";
    public SpecialOrderStatus Status { get; set; } = SpecialOrderStatus.Linked;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public static class PurchasesPartnerAndApDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<PurchaseInvoiceDiscount> PurchaseInvoiceDiscounts => db.Set<PurchaseInvoiceDiscount>();
        public DbSet<RecurringPurchaseLine> RecurringPurchaseLines => db.Set<RecurringPurchaseLine>();
        public DbSet<RecurringPurchaseLineItem> RecurringPurchaseLineItems => db.Set<RecurringPurchaseLineItem>();
        public DbSet<SpecialOrderLink> SpecialOrderLinks => db.Set<SpecialOrderLink>();
    }
}

public sealed class PurchasesPartnerAndApDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PurchaseInvoiceDiscount>(b =>
        {
            b.ToTable("purch_invoice_discount");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10);
            b.Property(x => x.MinimumAmount).HasPrecision(18, 2);
            b.Property(x => x.DiscountPct).HasPrecision(9, 4);
            b.Property(x => x.ServiceCharge).HasPrecision(18, 2);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.Code, x.CurrencyCode, x.MinimumAmount }).IsUnique();
        });

        modelBuilder.Entity<RecurringPurchaseLine>(b =>
        {
            b.ToTable("purch_recurring_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Items).WithOne(i => i.RecurringPurchaseLine).HasForeignKey(i => i.RecurringPurchaseLineId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecurringPurchaseLineItem>(b =>
        {
            b.ToTable("purch_recurring_line_item");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(240);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.DirectUnitCost).HasPrecision(18, 4);
        });

        modelBuilder.Entity<SpecialOrderLink>(b =>
        {
            b.ToTable("purch_special_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.SalesOrderNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}

public sealed record UpsertPurchaseInvoiceDiscountRequest(string Code, string CurrencyCode, decimal MinimumAmount, decimal DiscountPct, decimal ServiceCharge = 0m);
public sealed record RecurringPurchaseItemInput(int? ItemId, int? GlAccountId, string Description, decimal Quantity, decimal DirectUnitCost);
public sealed record UpsertRecurringPurchaseLineRequest(string Code, string Description, int? DefaultVendorId = null, List<RecurringPurchaseItemInput>? Items = null);
public sealed record CreateSpecialOrderRequest(int PurchaseOrderId, string SalesOrderNo);
public sealed record VendorStatementLine(DateOnly PostingDate, string DocumentType, string DocumentNo, string VendorInvoiceNo, string Description, decimal Amount, decimal RemainingAmount, decimal RunningBalance);
public sealed record VendorStatementReport(int VendorId, string VendorNo, string VendorName, DateOnly FromDate, DateOnly ToDate, decimal OpeningBalance, decimal ClosingBalance, List<VendorStatementLine> Lines);
public sealed record RemittanceAdviceItem(int InvoiceEntryNo, string DocumentNo, string VendorInvoiceNo, DateOnly PostingDate, decimal AppliedAmount);
public sealed record RemittanceAdviceReport(int VendorId, string VendorNo, string VendorName, int PaymentEntryNo, string PaymentDocNo, DateOnly PaymentDate, decimal PaymentAmount, List<RemittanceAdviceItem> AppliedInvoices);

public sealed class PurchasesPartnerAndApService(IBookContextFactory factory)
{
    public Task<List<PurchaseInvoiceDiscount>> ListInvoiceDiscountsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.PurchaseInvoiceDiscounts.AsNoTracking().OrderBy(x => x.Code).ThenBy(x => x.MinimumAmount).ToListAsync(ct), ct);

    public Task<PurchaseInvoiceDiscount> UpsertInvoiceDiscountAsync(CallerContext caller, UpsertPurchaseInvoiceDiscountRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "inv_disc_code");
        var ccy = string.IsNullOrWhiteSpace(req.CurrencyCode) ? "" : req.CurrencyCode.Trim().ToUpperInvariant();
        var minAmt = Math.Round(req.MinimumAmount, 2, MidpointRounding.ToEven);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.PurchaseInvoiceDiscounts.FirstOrDefaultAsync(x => x.Code == code && x.CurrencyCode == ccy && x.MinimumAmount == minAmt, ct);
            if (row == null) { row = new PurchaseInvoiceDiscount { Code = code, CurrencyCode = ccy, MinimumAmount = minAmt }; db.PurchaseInvoiceDiscounts.Add(row); }
            row.DiscountPct = req.DiscountPct;
            row.ServiceCharge = Math.Round(req.ServiceCharge, 2, MidpointRounding.ToEven);
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteInvoiceDiscountAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.PurchaseInvoiceDiscounts.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Purchase invoice discount #{id} not found.");
            db.PurchaseInvoiceDiscounts.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<RecurringPurchaseLine>> ListRecurringLinesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.RecurringPurchaseLines.AsNoTracking().Include(x => x.Items.OrderBy(i => i.LineNo)).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<RecurringPurchaseLine> UpsertRecurringLineAsync(CallerContext caller, UpsertRecurringPurchaseLineRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "recurring_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.RecurringPurchaseLines.Include(x => x.Items).FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new RecurringPurchaseLine { Code = code }; db.RecurringPurchaseLines.Add(row); }
            else { db.RecurringPurchaseLineItems.RemoveRange(row.Items); row.Items.Clear(); }
            row.Description = req.Description.Trim();
            row.DefaultVendorId = req.DefaultVendorId;
            row.Version++;
            var ln = 10;
            foreach (var it in req.Items ?? [])
            {
                row.Items.Add(new RecurringPurchaseLineItem
                {
                    LineNo = ln,
                    ItemId = it.ItemId,
                    GlAccountId = it.GlAccountId,
                    Description = it.Description.Trim(),
                    Quantity = it.Quantity,
                    DirectUnitCost = it.DirectUnitCost
                });
                ln += 10;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteRecurringLineAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "recurring_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.RecurringPurchaseLines.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Recurring purchase line '{code}' not found.");
            db.RecurringPurchaseLines.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<SpecialOrderLink>> ListSpecialOrdersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.SpecialOrderLinks.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<SpecialOrderLink> CreateSpecialOrderAsync(CallerContext caller, CreateSpecialOrderRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.SalesOrderNo)) throw new ValidationDomainException("SalesOrderNo is required.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (!await db.PurchaseDocuments.AnyAsync(d => d.Id == req.PurchaseOrderId, ct))
                throw new NotFoundDomainException($"Purchase order #{req.PurchaseOrderId} not found.");
            var link = new SpecialOrderLink
            {
                PurchaseOrderId = req.PurchaseOrderId,
                SalesOrderNo = req.SalesOrderNo.Trim(),
                Status = SpecialOrderStatus.Linked,
                CreatedBy = caller.Email
            };
            db.SpecialOrderLinks.Add(link);
            await db.SaveChangesAsync(ct);
            return link;
        }, ct);
    }

    public Task<SpecialOrderLink> FulfillSpecialOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var link = await db.SpecialOrderLinks.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Special order link #{id} not found.");
            link.Status = SpecialOrderStatus.Fulfilled;
            link.Version++;
            await db.SaveChangesAsync(ct);
            return link;
        }, ct);
    }

    public Task<VendorStatementReport> GetVendorStatementAsync(CallerContext caller, int vendorId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(v => v.Id == vendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{vendorId} not found.");
            var opening = await db.VendLedgerEntries.AsNoTracking()
                .Where(e => e.VendorId == vendorId && !e.Reversed && e.PostingDate < fromDate)
                .SumAsync(e => e.Amount, ct);
            var period = await db.VendLedgerEntries.AsNoTracking()
                .Where(e => e.VendorId == vendorId && !e.Reversed && e.PostingDate >= fromDate && e.PostingDate <= toDate)
                .OrderBy(e => e.PostingDate).ThenBy(e => e.EntryNo)
                .ToListAsync(ct);

            var running = opening;
            var lines = new List<VendorStatementLine>(period.Count);
            foreach (var e in period)
            {
                running += e.Amount;
                lines.Add(new VendorStatementLine(e.PostingDate, e.DocumentType.ToString(), e.DocumentNo, e.VendorInvoiceNo, e.Description, e.Amount, e.RemainingAmount, running));
            }
            return new VendorStatementReport(vend.Id, vend.VendorNo, vend.Name, fromDate, toDate, opening, running, lines);
        }, ct);

    public Task<RemittanceAdviceReport> GetRemittanceAdviceAsync(CallerContext caller, int vendorId, int paymentEntryNo, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var vend = await db.Vendors.AsNoTracking().FirstOrDefaultAsync(v => v.Id == vendorId, ct)
                ?? throw new NotFoundDomainException($"Vendor #{vendorId} not found.");
            var pay = await db.VendLedgerEntries.AsNoTracking()
                .FirstOrDefaultAsync(e => e.VendorId == vendorId && e.EntryNo == paymentEntryNo && !e.Reversed, ct)
                ?? throw new NotFoundDomainException($"Vendor payment entry #{paymentEntryNo} not found.");

            var apps = await db.VendApplicationEntries.AsNoTracking()
                .Where(a => !a.Unapplied && a.PaymentEntryId == pay.Id)
                .ToListAsync(ct);

            var invIds = apps.Select(a => a.InvoiceEntryId).Distinct().ToList();
            var invs = await db.VendLedgerEntries.AsNoTracking()
                .Where(e => invIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, ct);

            var items = new List<RemittanceAdviceItem>();
            foreach (var a in apps)
            {
                if (invs.TryGetValue(a.InvoiceEntryId, out var inv))
                    items.Add(new RemittanceAdviceItem(inv.EntryNo, inv.DocumentNo, inv.VendorInvoiceNo, inv.PostingDate, a.AppliedAmount));
            }
            return new RemittanceAdviceReport(vend.Id, vend.VendorNo, vend.Name, pay.EntryNo, pay.DocumentNo, pay.PostingDate, Math.Abs(pay.Amount), items);
        }, ct);
}

public static class PurchasesPartnerAndApEndpoints
{
    public static RouteGroupBuilder MapPurchasesPartnerAndApEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/purchases").WithTags("Purchases & AP");

        grp.MapGet("/invoice-discounts", async (HttpContext ctx, string bookSlug, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListInvoiceDiscountsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/invoice-discounts", async (HttpContext ctx, string bookSlug, UpsertPurchaseInvoiceDiscountRequest req, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertInvoiceDiscountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/invoice-discounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, PurchasesPartnerAndApService svc, CancellationToken ct) =>
        {
            await svc.DeleteInvoiceDiscountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/recurring-lines", async (HttpContext ctx, string bookSlug, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRecurringLinesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/recurring-lines", async (HttpContext ctx, string bookSlug, UpsertRecurringPurchaseLineRequest req, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertRecurringLineAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/recurring-lines/{code}", async (HttpContext ctx, string bookSlug, string code, PurchasesPartnerAndApService svc, CancellationToken ct) =>
        {
            await svc.DeleteRecurringLineAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/special-orders", async (HttpContext ctx, string bookSlug, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSpecialOrdersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/special-orders", async (HttpContext ctx, string bookSlug, CreateSpecialOrderRequest req, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateSpecialOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapPost("/special-orders/{id:int}/fulfill", async (HttpContext ctx, string bookSlug, int id, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.FulfillSpecialOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapGet("/vendors/{vendorId:int}/statement", async (HttpContext ctx, string bookSlug, int vendorId, DateOnly fromDate, DateOnly toDate, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVendorStatementAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, fromDate, toDate, ct)));

        grp.MapGet("/vendors/{vendorId:int}/remittance-advice", async (HttpContext ctx, string bookSlug, int vendorId, int paymentEntryNo, PurchasesPartnerAndApService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetRemittanceAdviceAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, paymentEntryNo, ct)));

        return bookGroup;
    }
}
