using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Tax;

public sealed class TaxRateSchedule : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string TaxTypeCode { get; set; } = string.Empty;
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal RatePct { get; set; }
    public string Description { get; set; } = string.Empty;
}

internal static class TaxParityDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<TaxRateSchedule> TaxRateSchedules => db.Set<TaxRateSchedule>();
    }
}

public sealed class TaxParityDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaxRateSchedule>(b =>
        {
            b.ToTable("tax_rate_schedule");
            b.HasKey(x => x.Id);
            b.Property(x => x.TaxTypeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.RatePct).HasPrecision(9, 4);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.HasIndex(x => new { x.TaxTypeCode, x.EffectiveFrom });
        });
    }
}

public sealed record CreateTaxRateRequest(DateOnly EffectiveFrom, decimal RatePct, DateOnly? EffectiveTo = null, string Description = "");

public sealed record DirectVatEntryPostRequest(
    DateOnly PostingDate,
    string DocumentNo,
    TaxEntryType EntryType,
    string TaxTypeCode,
    string BusCode,
    string ProdCode,
    decimal BaseAmount,
    int OffsetAccountId,
    string Description = "",
    decimal? ManualVatAmount = null);

public sealed record DirectWhtEntryPostRequest(
    DateOnly PostingDate,
    string DocumentNo,
    TaxEntryType EntryType,
    string TaxTypeCode,
    string BusCode,
    string ProdCode,
    decimal BaseAmount,
    int OffsetAccountId,
    string Description = "");

public sealed class TaxParityService(IBookContextFactory factory)
{
    public Task<List<TaxRateSchedule>> ListRatesAsync(CallerContext caller, string taxTypeCode, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.TaxRateSchedules.AsNoTracking()
            .Where(r => r.TaxTypeCode == taxTypeCode.Trim().ToUpperInvariant())
            .OrderByDescending(r => r.EffectiveFrom)
            .ToListAsync(ct), ct);

    public Task<TaxRateSchedule> AddRateAsync(CallerContext caller, string taxTypeCode, CreateTaxRateRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var code = taxTypeCode.Trim().ToUpperInvariant();
            if (!await db.Set<TaxType>().AnyAsync(t => t.Code == code, ct))
                throw new NotFoundDomainException($"TaxType '{code}' not found.");
            if (req.RatePct < 0m || req.RatePct > 100m)
                throw new ValidationDomainException("RatePct must be between 0 and 100.");
            var row = new TaxRateSchedule
            {
                TaxTypeCode = code,
                EffectiveFrom = req.EffectiveFrom,
                EffectiveTo = req.EffectiveTo,
                RatePct = req.RatePct,
                Description = req.Description?.Trim() ?? string.Empty
            };
            db.TaxRateSchedules.Add(row);
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);

    public Task DeleteRateAsync(CallerContext caller, string taxTypeCode, int rateId, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var code = taxTypeCode.Trim().ToUpperInvariant();
            var row = await db.TaxRateSchedules.FirstOrDefaultAsync(r => r.Id == rateId && r.TaxTypeCode == code, ct)
                ?? throw new NotFoundDomainException($"Tax rate #{rateId} not found for '{code}'.");
            db.TaxRateSchedules.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<VatEntry> PostDirectVatEntryAsync(CallerContext caller, DirectVatEntryPostRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var vatSetup = await TaxService.LoadRequiredVatSetupAsync(db, ct);
            TaxService.ValidateVatDate(vatSetup, req.PostingDate);
            if (req.BaseAmount <= 0m) throw new ValidationDomainException("BaseAmount must be > 0.");
            var code = req.TaxTypeCode.Trim().ToUpperInvariant();
            var taxType = await db.Set<TaxType>().Include(t => t.Allocations).FirstOrDefaultAsync(t => t.Code == code, ct)
                ?? throw new NotFoundDomainException($"TaxType '{code}' not found.");

            var scheduledRate = await db.TaxRateSchedules.AsNoTracking()
                .Where(r => r.TaxTypeCode == code && r.EffectiveFrom <= req.PostingDate && (r.EffectiveTo == null || r.EffectiveTo >= req.PostingDate))
                .OrderByDescending(r => r.EffectiveFrom)
                .FirstOrDefaultAsync(ct);
            var ratePct = scheduledRate?.RatePct ?? taxType.RatePct;
            var computedVat = TaxService.RoundVatAmount(req.BaseAmount * (ratePct / 100m), vatSetup.VatRoundingMode);
            var vatAmt = TaxService.ResolveVatAmountWithTolerance(vatSetup, computedVat, req.ManualVatAmount);
            if (vatAmt == 0m) throw new ValidationDomainException("Computed VAT amount is zero.");

            var vatAccId = taxType.Allocations.FirstOrDefault(a => a.AccountId.HasValue)?.AccountId
                ?? throw new ValidationDomainException($"TaxType '{code}' has no configured GL account.");

            var isSale = req.EntryType == TaxEntryType.Sale;
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Direct VAT {req.DocumentNo}" : req.Description.Trim();
            // L3 strict isolation: user-supplied OffsetAccountId uses SystemCreated: false
            var batch = await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, vatAccId, req.PostingDate, req.PostingDate, req.DocumentNo, isSale ? -vatAmt : vatAmt, desc, SourceCode: "TAX", SystemCreated: true),
                    new PostingLineInput(20, req.OffsetAccountId, req.PostingDate, req.PostingDate, req.DocumentNo, isSale ? vatAmt : -vatAmt, desc, SourceCode: "TAX", SystemCreated: false)
                ], ct);

            var nextNo = (await db.Set<VatEntry>().MaxAsync(e => (int?)e.EntryNo, ct) ?? 0) + 1;
            var entry = new VatEntry
            {
                EntryNo = nextNo,
                TransactionNo = batch.TransactionNo,
                PostingDate = req.PostingDate,
                VatDate = req.PostingDate,
                DocumentNo = req.DocumentNo,
                Type = req.EntryType,
                TaxTypeCode = code,
                BusCode = req.BusCode.Trim().ToUpperInvariant(),
                ProdCode = req.ProdCode.Trim().ToUpperInvariant(),
                BaseAmount = isSale ? -req.BaseAmount : req.BaseAmount,
                VatAmount = isSale ? -vatAmt : vatAmt,
                CreatedBy = caller.Email
            };
            db.Set<VatEntry>().Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);

    public Task<WhtEntry> PostDirectWhtEntryAsync(CallerContext caller, DirectWhtEntryPostRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, true, async db =>
        {
            var vatSetup = await TaxService.LoadRequiredVatSetupAsync(db, ct);
            TaxService.ValidateVatDate(vatSetup, req.PostingDate);
            if (req.BaseAmount <= 0m) throw new ValidationDomainException("BaseAmount must be > 0.");
            var code = req.TaxTypeCode.Trim().ToUpperInvariant();
            var taxType = await db.Set<TaxType>().Include(t => t.Allocations).FirstOrDefaultAsync(t => t.Code == code, ct)
                ?? throw new NotFoundDomainException($"TaxType '{code}' not found.");

            var scheduledRate = await db.TaxRateSchedules.AsNoTracking()
                .Where(r => r.TaxTypeCode == code && r.EffectiveFrom <= req.PostingDate && (r.EffectiveTo == null || r.EffectiveTo >= req.PostingDate))
                .OrderByDescending(r => r.EffectiveFrom)
                .FirstOrDefaultAsync(ct);
            var ratePct = scheduledRate?.RatePct ?? taxType.RatePct;
            var whtAmt = TaxService.RoundVatAmount(req.BaseAmount * (ratePct / 100m), vatSetup.VatRoundingMode);
            if (whtAmt == 0m) throw new ValidationDomainException("Computed WHT amount is zero.");

            var whtAccId = taxType.Allocations.FirstOrDefault(a => a.AccountId.HasValue)?.AccountId
                ?? throw new ValidationDomainException($"TaxType '{code}' has no configured GL account.");

            var isPurchase = req.EntryType == TaxEntryType.Purchase;
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Direct WHT {req.DocumentNo}" : req.Description.Trim();
            var batch = await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, whtAccId, req.PostingDate, req.PostingDate, req.DocumentNo, isPurchase ? -whtAmt : whtAmt, desc, SourceCode: "TAX", SystemCreated: true),
                    new PostingLineInput(20, req.OffsetAccountId, req.PostingDate, req.PostingDate, req.DocumentNo, isPurchase ? whtAmt : -whtAmt, desc, SourceCode: "TAX", SystemCreated: false)
                ], ct);

            var nextNo = (await db.Set<WhtEntry>().MaxAsync(e => (int?)e.EntryNo, ct) ?? 0) + 1;
            var entry = new WhtEntry
            {
                EntryNo = nextNo,
                TransactionNo = batch.TransactionNo,
                PostingDate = req.PostingDate,
                DocumentNo = req.DocumentNo,
                Type = req.EntryType,
                TaxTypeCode = code,
                BusCode = req.BusCode.Trim().ToUpperInvariant(),
                ProdCode = req.ProdCode.Trim().ToUpperInvariant(),
                BaseAmount = req.BaseAmount,
                WhtAmount = isPurchase ? whtAmt : -whtAmt,
                CreatedBy = caller.Email
            };
            db.Set<WhtEntry>().Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
}

public static class TaxParityEndpoints
{
    public static RouteGroupBuilder MapTaxParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var tax = bookGroup.MapGroup("/tax").WithTags("Tax Parity");

        tax.MapGet("/types/{code}/rates", async (HttpContext ctx, string bookSlug, string code, TaxParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRatesAsync(await resolveCaller(ctx, bookSlug, ct), code, ct)));

        tax.MapPost("/types/{code}/rates", async (HttpContext ctx, string bookSlug, string code, CreateTaxRateRequest req, TaxParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddRateAsync(await resolveCaller(ctx, bookSlug, ct), code, req, ct)));

        tax.MapDelete("/types/{code}/rates/{rateId:int}", async (HttpContext ctx, string bookSlug, string code, int rateId, TaxParityService svc, CancellationToken ct) =>
        {
            await svc.DeleteRateAsync(await resolveCaller(ctx, bookSlug, ct), code, rateId, ct);
            return Results.NoContent();
        });

        tax.MapPost("/vat-entries/post", async (HttpContext ctx, string bookSlug, DirectVatEntryPostRequest req, TaxParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDirectVatEntryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapPost("/wht-entries/post", async (HttpContext ctx, string bookSlug, DirectWhtEntryPostRequest req, TaxParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDirectWhtEntryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
