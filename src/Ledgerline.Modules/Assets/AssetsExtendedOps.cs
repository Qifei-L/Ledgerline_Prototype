using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Assets;

public sealed class FaLocation : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class FaDeprTable : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; } = 1;
    public List<FaDeprTablePeriod> Periods { get; set; } = [];
}

public sealed class FaDeprTablePeriod
{
    public int Id { get; set; }
    public int FaDeprTableId { get; set; }
    public int PeriodNo { get; set; }
    public decimal Pct { get; set; }
    public FaDeprTable? FaDeprTable { get; set; }
}

public static class AssetsExtendedDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<FaLocation> FaLocations => db.Set<FaLocation>();
        public DbSet<FaDeprTable> FaDeprTables => db.Set<FaDeprTable>();
        public DbSet<FaDeprTablePeriod> FaDeprTablePeriods => db.Set<FaDeprTablePeriod>();
    }
}

public sealed class AssetsExtendedDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FaLocation>(b =>
        {
            b.ToTable("fa_location");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Address).HasMaxLength(250);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<FaDeprTable>(b =>
        {
            b.ToTable("fa_depr_table");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Periods).WithOne(p => p.FaDeprTable).HasForeignKey(p => p.FaDeprTableId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FaDeprTablePeriod>(b =>
        {
            b.ToTable("fa_depr_table_period");
            b.HasKey(x => x.Id);
            b.Property(x => x.Pct).HasPrecision(9, 4);
        });
    }
}

public sealed record UpsertFaLocationRequest(string Code, string Name, string Address = "");
public sealed record FaDeprTablePeriodInput(int PeriodNo, decimal Pct);
public sealed record UpsertFaDeprTableRequest(string Code, string Description, List<FaDeprTablePeriodInput> Periods);
public sealed record CopyDeprBookRequest(string SourceBookCode, string TargetBookCode, bool OverwriteExisting = false);
public sealed record IndexAssetsRequest(string BookCode, decimal IndexPct, DateOnly PostingDate, string? FaClassCode = null, string? DocumentNo = null);
public sealed record FaOpeningBalanceLine(int FixedAssetId, string BookCode, decimal OpeningAcquisitionCost, decimal OpeningAccumDepreciation, DateOnly AsOfDate);
public sealed record ImportFaOpeningBalancesRequest(int OffsetAccountId, List<FaOpeningBalanceLine> Lines, string? DocumentNo = null);

public sealed class AssetsExtendedService(IBookContextFactory factory)
{
    // ── FA Locations ─────────────────────────────────────────────────────────
    public Task<List<FaLocation>> ListLocationsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.FaLocations.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FaLocation> UpsertLocationAsync(CallerContext caller, UpsertFaLocationRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "fa_location_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaLocations.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new FaLocation { Code = code };
                db.FaLocations.Add(row);
            }
            row.Name = req.Name.Trim();
            row.Address = req.Address.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteLocationAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "fa_location_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaLocations.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"FA location '{code}' not found.");
            db.FaLocations.Remove(row);
            return true;
        }, ct);
    }

    // ── Custom Depreciation Tables ───────────────────────────────────────────
    public Task<List<FaDeprTable>> ListDeprTablesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.FaDeprTables.AsNoTracking().Include(x => x.Periods.OrderBy(p => p.PeriodNo)).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FaDeprTable> UpsertDeprTableAsync(CallerContext caller, UpsertFaDeprTableRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "depr_table_code");
        if (req.Periods == null || req.Periods.Count == 0)
            throw new ValidationDomainException("At least one depreciation table period is required.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaDeprTables.Include(x => x.Periods).FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new FaDeprTable { Code = code };
                db.FaDeprTables.Add(row);
            }
            else
            {
                db.FaDeprTablePeriods.RemoveRange(row.Periods);
                row.Periods.Clear();
            }
            row.Description = req.Description.Trim();
            row.Version++;
            foreach (var p in req.Periods.OrderBy(x => x.PeriodNo))
                row.Periods.Add(new FaDeprTablePeriod { PeriodNo = p.PeriodNo, Pct = p.Pct });
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteDeprTableAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "depr_table_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaDeprTables.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Depreciation table '{code}' not found.");
            db.FaDeprTables.Remove(row);
            return true;
        }, ct);
    }

    // ── Depreciation Book Copy ───────────────────────────────────────────────
    public Task<int> CopyDeprBookAsync(CallerContext caller, CopyDeprBookRequest req, CancellationToken ct = default)
    {
        var srcBook = CodeNormalizer.NormalizeCode(req.SourceBookCode, "source_book_code");
        var dstBook = CodeNormalizer.NormalizeCode(req.TargetBookCode, "target_book_code");
        if (srcBook == dstBook) throw new ValidationDomainException("Source and target depreciation books must differ.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            if (!await db.DepreciationBooks.AnyAsync(b => b.Code == dstBook, ct))
                throw new NotFoundDomainException($"Target depreciation book '{dstBook}' not found.");

            var assets = await db.FixedAssets.Include(a => a.Books).ToListAsync(ct);
            var copied = 0;
            foreach (var a in assets)
            {
                var src = a.Books.FirstOrDefault(b => b.BookCode == srcBook);
                if (src == null) continue;
                var dst = a.Books.FirstOrDefault(b => b.BookCode == dstBook);
                if (dst != null && !req.OverwriteExisting) continue;
                if (dst == null)
                {
                    dst = new FaDepreciationBookSetup { FixedAssetId = a.Id, BookCode = dstBook };
                    a.Books.Add(dst);
                }
                dst.PostingGroupCode = src.PostingGroupCode;
                dst.Method = src.Method;
                dst.DeprStartingDate = src.DeprStartingDate;
                dst.UsefulLifeMonths = src.UsefulLifeMonths;
                dst.SalvageValue = src.SalvageValue;
                dst.DecliningBalancePct = src.DecliningBalancePct;
                dst.Version++;
                copied++;
            }
            await db.SaveChangesAsync(ct);
            return copied;
        }, ct);
    }

    // ── Asset Indexation / Revaluation Run ───────────────────────────────────
    public Task<int> IndexAssetsAsync(CallerContext caller, IndexAssetsRequest req, CancellationToken ct = default)
    {
        if (req.IndexPct == 0m) throw new ValidationDomainException("IndexPct cannot be zero.");
        var bookCode = CodeNormalizer.NormalizeCode(req.BookCode, "book_code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var book = await db.DepreciationBooks.AsNoTracking().FirstOrDefaultAsync(b => b.Code == bookCode, ct)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not found.");
            var q = db.FixedAssets.Include(a => a.Books).Where(a => !a.Blocked && a.Status == FaStatus.Active);
            if (!string.IsNullOrWhiteSpace(req.FaClassCode))
            {
                var cls = CodeNormalizer.NormalizeCode(req.FaClassCode, "fa_class_code");
                q = q.Where(a => a.FaClassCode == cls);
            }
            var assets = await q.ToListAsync(ct);
            var groups = await db.FaPostingGroups.AsNoTracking().ToDictionaryAsync(g => g.Code, StringComparer.Ordinal, ct);
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo) ? $"FAIDX-{req.PostingDate:yyyyMMdd}" : req.DocumentNo.Trim();
            var indexedCount = 0;

            foreach (var a in assets)
            {
                var b = a.Books.FirstOrDefault(x => x.BookCode == bookCode && !x.Disposed);
                if (b == null) continue;
                var nbv = await db.FaLedgerEntries.AsNoTracking()
                    .Where(e => e.FixedAssetId == a.Id && e.BookCode == bookCode && !e.Reversed)
                    .SumAsync(e => e.Amount, ct);
                var delta = Math.Round(nbv * (req.IndexPct / 100m), 2, MidpointRounding.ToEven);
                if (delta == 0m) continue;

                int txNo = 0;
                if (book.IntegrationWithGl && groups.TryGetValue(b.PostingGroupCode, out var pg))
                {
                    var offsetAcct = delta > 0m
                        ? (pg.AppreciationAccountId ?? pg.AcquisitionAccountId)
                        : (pg.WriteDownExpenseAccountId ?? pg.DeprExpenseAccountId);
                    var posted = await GlPostingEngine.PostEntriesAsync(db, caller, [
                        new(10, pg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, delta, $"FA Indexation {a.AssetNo} ({req.IndexPct}%)", SourceCode: "FAJNL", SystemCreated: true),
                        new(20, offsetAcct, req.PostingDate, req.PostingDate, docNo, -delta, $"FA Indexation {a.AssetNo} ({req.IndexPct}%)", SourceCode: "FAJNL", SystemCreated: true)
                    ], ct);
                    txNo = posted.TransactionNo;
                }

                db.FaLedgerEntries.Add(new FaLedgerEntry
                {
                    FixedAssetId = a.Id,
                    BookCode = bookCode,
                    PostingDate = req.PostingDate,
                    DocumentNo = docNo,
                    PostingType = delta > 0m ? FaPostingType.Appreciation : FaPostingType.WriteDown,
                    Amount = delta,
                    Description = $"Indexation {req.IndexPct}%",
                    TransactionNo = txNo,
                    CreatedBy = caller.Email
                });
                indexedCount++;
            }
            await db.SaveChangesAsync(ct);
            return indexedCount;
        }, ct);
    }

    // ── FA Opening Balances Import ───────────────────────────────────────────
    public Task<int> ImportOpeningBalancesAsync(CallerContext caller, ImportFaOpeningBalancesRequest req, CancellationToken ct = default)
    {
        if (req.Lines == null || req.Lines.Count == 0) throw new ValidationDomainException("Opening balance lines are required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var groups = await db.FaPostingGroups.AsNoTracking().ToDictionaryAsync(g => g.Code, StringComparer.Ordinal, ct);
            var count = 0;
            foreach (var line in req.Lines)
            {
                var bookCode = CodeNormalizer.NormalizeCode(line.BookCode, "book_code");
                var asset = await db.FixedAssets.Include(a => a.Books).FirstOrDefaultAsync(a => a.Id == line.FixedAssetId, ct)
                    ?? throw new NotFoundDomainException($"Fixed asset #{line.FixedAssetId} not found.");
                var bookSetup = asset.Books.FirstOrDefault(b => b.BookCode == bookCode)
                    ?? throw new NotFoundDomainException($"Asset '{asset.AssetNo}' has no book '{bookCode}'.");
                var pg = groups.GetValueOrDefault(bookSetup.PostingGroupCode)
                    ?? throw new NotFoundDomainException($"FA posting group '{bookSetup.PostingGroupCode}' not found.");
                var docNo = string.IsNullOrWhiteSpace(req.DocumentNo) ? $"FAOB-{line.AsOfDate:yyyyMMdd}" : req.DocumentNo.Trim();

                var cost = Math.Round(line.OpeningAcquisitionCost, 2, MidpointRounding.ToEven);
                var accum = Math.Round(Math.Abs(line.OpeningAccumDepreciation), 2, MidpointRounding.ToEven);
                var glLines = new List<PostingLineInput>();
                var ln = 10;
                if (cost != 0m)
                {
                    glLines.Add(new(ln, pg.AcquisitionAccountId, line.AsOfDate, line.AsOfDate, docNo, cost, $"FA Opening Cost {asset.AssetNo}", SourceCode: "FAJNL", SystemCreated: true));
                    ln += 10;
                }
                if (accum != 0m)
                {
                    glLines.Add(new(ln, pg.AccumDeprAccountId, line.AsOfDate, line.AsOfDate, docNo, -accum, $"FA Opening Accum Depr {asset.AssetNo}", SourceCode: "FAJNL", SystemCreated: true));
                    ln += 10;
                }
                var net = cost - accum;
                if (net != 0m)
                    glLines.Add(new(ln, req.OffsetAccountId, line.AsOfDate, line.AsOfDate, docNo, -net, $"FA Opening Offset {asset.AssetNo}", SourceCode: "FAJNL", SystemCreated: true));

                var txNo = 0;
                if (glLines.Count >= 2)
                {
                    var posted = await GlPostingEngine.PostEntriesAsync(db, caller, glLines, ct);
                    txNo = posted.TransactionNo;
                }

                if (cost != 0m)
                {
                    db.FaLedgerEntries.Add(new FaLedgerEntry
                    {
                        FixedAssetId = asset.Id,
                        BookCode = bookCode,
                        PostingDate = line.AsOfDate,
                        DocumentNo = docNo,
                        PostingType = FaPostingType.AcquisitionCost,
                        Amount = cost,
                        Description = "Opening acquisition cost",
                        TransactionNo = txNo,
                        CreatedBy = caller.Email
                    });
                }
                if (accum != 0m)
                {
                    db.FaLedgerEntries.Add(new FaLedgerEntry
                    {
                        FixedAssetId = asset.Id,
                        BookCode = bookCode,
                        PostingDate = line.AsOfDate,
                        DocumentNo = docNo,
                        PostingType = FaPostingType.Depreciation,
                        Amount = -accum,
                        Description = "Opening accumulated depreciation",
                        TransactionNo = txNo,
                        CreatedBy = caller.Email
                    });
                }
                asset.Status = FaStatus.Active;
                bookSetup.LastDepreciationDate = line.AsOfDate;
                count++;
            }
            await db.SaveChangesAsync(ct);
            return count;
        }, ct);
    }
}

public static class AssetsExtendedEndpoints
{
    public static RouteGroupBuilder MapAssetsExtendedEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var fa = bookGroup.MapGroup("/assets").WithTags("Fixed Assets");

        fa.MapGet("/locations", async (HttpContext ctx, string bookSlug, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLocationsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        fa.MapPost("/locations", async (HttpContext ctx, string bookSlug, UpsertFaLocationRequest req, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertLocationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        fa.MapDelete("/locations/{code}", async (HttpContext ctx, string bookSlug, string code, AssetsExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteLocationAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        fa.MapGet("/depr-tables", async (HttpContext ctx, string bookSlug, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDeprTablesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        fa.MapPost("/depr-tables", async (HttpContext ctx, string bookSlug, UpsertFaDeprTableRequest req, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDeprTableAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        fa.MapDelete("/depr-tables/{code}", async (HttpContext ctx, string bookSlug, string code, AssetsExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteDeprTableAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        fa.MapPost("/depr-book-copies", async (HttpContext ctx, string bookSlug, CopyDeprBookRequest req, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(new { copied = await svc.CopyDeprBookAsync(await resolveCaller(ctx, bookSlug, ct), req, ct) }));

        fa.MapPost("/index", async (HttpContext ctx, string bookSlug, IndexAssetsRequest req, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(new { indexed = await svc.IndexAssetsAsync(await resolveCaller(ctx, bookSlug, ct), req, ct) }));

        fa.MapPost("/opening-balances", async (HttpContext ctx, string bookSlug, ImportFaOpeningBalancesRequest req, AssetsExtendedService svc, CancellationToken ct) =>
            Results.Ok(new { imported = await svc.ImportOpeningBalancesAsync(await resolveCaller(ctx, bookSlug, ct), req, ct) }));

        return bookGroup;
    }
}
