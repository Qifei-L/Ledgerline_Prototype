using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Gl;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DimensionCombinationRule
{
    Open = 0,
    Blocked = 1,
    Limited = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DimensionCorrectionStatus
{
    Draft = 0,
    Completed = 1,
    Failed = 2
}

public sealed class GlAccountCategory : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public AccountCategory AccountCategory { get; set; } = AccountCategory.Assets;
    public int? ParentCategoryId { get; set; }
    public int SortOrder { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class StatisticalAccount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string UnitOfMeasure { get; set; } = "UNIT";
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class StatisticalEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int StatisticalAccountId { get; set; }
    public DateOnly PostingDate { get; set; }
    public string DocumentNo { get; set; } = "";
    public decimal Quantity { get; set; }
    public string Description { get; set; } = "";
    public int? DimensionSetId { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AllocationAccount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool VariableByStatAccount { get; set; }
    public int? StatAccountId { get; set; }
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
    public List<AllocationAccountLine> Lines { get; set; } = [];
}

public sealed class AllocationAccountLine
{
    public int Id { get; set; }
    public int AllocationAccountId { get; set; }
    public int LineNo { get; set; }
    public int TargetAccountId { get; set; }
    public decimal SharePct { get; set; }
    public int? DimensionSetId { get; set; }
    public AllocationAccount? AllocationAccount { get; set; }
}

public sealed class DimensionCombination : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Dimension1Code { get; set; } = "";
    public string Dimension2Code { get; set; } = "";
    public DimensionCombinationRule Rule { get; set; } = DimensionCombinationRule.Open;
    public string? Value1Code { get; set; }
    public string? Value2Code { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class DimensionCorrection : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Description { get; set; } = "";
    public int? FilterTransactionNo { get; set; }
    public int? FilterAccountId { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string TargetDimensionCode { get; set; } = "";
    public string TargetDimensionValueCode { get; set; } = "";
    public DimensionCorrectionStatus Status { get; set; } = DimensionCorrectionStatus.Draft;
    public int AffectedEntries { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class VoucherTemplate : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string SourceCode { get; set; } = "GENJNL";
    public int Version { get; set; } = 1;
    public List<VoucherTemplateLine> Lines { get; set; } = [];
}

public sealed class VoucherTemplateLine
{
    public int Id { get; set; }
    public int VoucherTemplateId { get; set; }
    public int LineNo { get; set; }
    public int AccountId { get; set; }
    public decimal DefaultDebit { get; set; }
    public decimal DefaultCredit { get; set; }
    public string Description { get; set; } = "";
    public VoucherTemplate? VoucherTemplate { get; set; }
}

public static class GlExtendedDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<GlAccountCategory> GlAccountCategories => db.Set<GlAccountCategory>();
        public DbSet<StatisticalAccount> StatisticalAccounts => db.Set<StatisticalAccount>();
        public DbSet<StatisticalEntry> StatisticalEntries => db.Set<StatisticalEntry>();
        public DbSet<AllocationAccount> AllocationAccounts => db.Set<AllocationAccount>();
        public DbSet<AllocationAccountLine> AllocationAccountLines => db.Set<AllocationAccountLine>();
        public DbSet<DimensionCombination> DimensionCombinations => db.Set<DimensionCombination>();
        public DbSet<DimensionCorrection> DimensionCorrections => db.Set<DimensionCorrection>();
        public DbSet<VoucherTemplate> VoucherTemplates => db.Set<VoucherTemplate>();
        public DbSet<VoucherTemplateLine> VoucherTemplateLines => db.Set<VoucherTemplateLine>();
    }
}

public sealed class GlExtendedDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GlAccountCategory>(b =>
        {
            b.ToTable("gl_account_category");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.AccountCategory).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<StatisticalAccount>(b =>
        {
            b.ToTable("gl_statistical_account");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.UnitOfMeasure).HasMaxLength(24);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<StatisticalEntry>(b =>
        {
            b.ToTable("gl_statistical_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.Description).HasMaxLength(250);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.HasIndex(x => new { x.StatisticalAccountId, x.PostingDate });
        });

        modelBuilder.Entity<AllocationAccount>(b =>
        {
            b.ToTable("gl_allocation_account");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Lines).WithOne(l => l.AllocationAccount).HasForeignKey(l => l.AllocationAccountId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AllocationAccountLine>(b =>
        {
            b.ToTable("gl_allocation_account_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.SharePct).HasPrecision(9, 4);
        });

        modelBuilder.Entity<DimensionCombination>(b =>
        {
            b.ToTable("gl_dimension_combination");
            b.HasKey(x => x.Id);
            b.Property(x => x.Dimension1Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Dimension2Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Value1Code).HasMaxLength(32);
            b.Property(x => x.Value2Code).HasMaxLength(32);
            b.Property(x => x.Rule).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.Dimension1Code, x.Dimension2Code, x.Value1Code, x.Value2Code });
        });

        modelBuilder.Entity<DimensionCorrection>(b =>
        {
            b.ToTable("gl_dimension_correction");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(250).IsRequired();
            b.Property(x => x.TargetDimensionCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.TargetDimensionValueCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
        });

        modelBuilder.Entity<VoucherTemplate>(b =>
        {
            b.ToTable("gl_voucher_template");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(250);
            b.Property(x => x.SourceCode).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Lines).WithOne(l => l.VoucherTemplate).HasForeignKey(l => l.VoucherTemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VoucherTemplateLine>(b =>
        {
            b.ToTable("gl_voucher_template_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.DefaultDebit).HasPrecision(18, 2);
            b.Property(x => x.DefaultCredit).HasPrecision(18, 2);
            b.Property(x => x.Description).HasMaxLength(250);
        });
    }
}

public sealed record UpsertGlCategoryRequest(string Code, string Name, AccountCategory AccountCategory, int? ParentCategoryId = null, int SortOrder = 0);
public sealed record UpsertStatAccountRequest(string Code, string Name, string UnitOfMeasure = "UNIT", bool Blocked = false);
public sealed record PostStatEntryRequest(int StatisticalAccountId, DateOnly PostingDate, string DocumentNo, decimal Quantity, string Description = "", Dictionary<string, string>? Dimensions = null);
public sealed record AllocationLineInput(int TargetAccountId, decimal SharePct, Dictionary<string, string>? Dimensions = null);
public sealed record UpsertAllocationAccountRequest(string Code, string Name, bool VariableByStatAccount = false, int? StatAccountId = null, bool Blocked = false, List<AllocationLineInput>? Lines = null);
public sealed record AllocationPreviewRow(int TargetAccountId, decimal SharePct, decimal AllocatedAmount, int? DimensionSetId);
public sealed record UpsertDimensionCombinationRequest(string Dimension1Code, string Dimension2Code, DimensionCombinationRule Rule, string? Value1Code = null, string? Value2Code = null);
public sealed record CreateDimensionCorrectionRequest(string Description, string TargetDimensionCode, string TargetDimensionValueCode, int? FilterTransactionNo = null, int? FilterAccountId = null, DateOnly? FromDate = null, DateOnly? ToDate = null);
public sealed record VoucherTemplateLineInput(int AccountId, decimal DefaultDebit, decimal DefaultCredit, string Description = "");
public sealed record UpsertVoucherTemplateRequest(string Code, string Name, string Description = "", string SourceCode = "GENJNL", List<VoucherTemplateLineInput>? Lines = null);
public sealed record FindEntriesHit(string TableName, int Count, List<int> SampleIds);
public sealed record FindEntriesResult(string DocumentNo, DateOnly? PostingDate, int TotalEntries, List<FindEntriesHit> Hits);

public sealed class GlExtendedService(IBookContextFactory factory)
{
    // ── Account Categories ───────────────────────────────────────────────────
    public Task<List<GlAccountCategory>> ListCategoriesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.GlAccountCategories.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Code).ToListAsync(ct), ct);

    public Task<GlAccountCategory> UpsertCategoryAsync(CallerContext caller, UpsertGlCategoryRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "category_code");
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Category name is required.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.GlAccountCategories.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new GlAccountCategory { Code = code };
                db.GlAccountCategories.Add(row);
            }
            row.Name = req.Name.Trim();
            row.AccountCategory = req.AccountCategory;
            row.ParentCategoryId = req.ParentCategoryId;
            row.SortOrder = req.SortOrder;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteCategoryAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "category_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.GlAccountCategories.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"GL account category '{code}' not found.");
            db.GlAccountCategories.Remove(row);
            return true;
        }, ct);
    }

    // ── Statistical Accounts & Journal ───────────────────────────────────────
    public Task<List<StatisticalAccount>> ListStatAccountsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.StatisticalAccounts.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<StatisticalAccount> UpsertStatAccountAsync(CallerContext caller, UpsertStatAccountRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "stat_account_code");
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Statistical account name is required.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.StatisticalAccounts.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new StatisticalAccount { Code = code };
                db.StatisticalAccounts.Add(row);
            }
            row.Name = req.Name.Trim();
            row.UnitOfMeasure = string.IsNullOrWhiteSpace(req.UnitOfMeasure) ? "UNIT" : req.UnitOfMeasure.Trim().ToUpperInvariant();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteStatAccountAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.StatisticalAccounts.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Statistical account #{id} not found.");
            if (await db.StatisticalEntries.AnyAsync(e => e.StatisticalAccountId == id, ct))
                throw new ConflictDomainException("Cannot delete a statistical account that has posted entries.");
            db.StatisticalAccounts.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<StatisticalEntry>> ListStatEntriesAsync(CallerContext caller, int? statAccountId = null, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.StatisticalEntries.AsNoTracking().AsQueryable();
            if (statAccountId.HasValue) q = q.Where(x => x.StatisticalAccountId == statAccountId.Value);
            if (from.HasValue) q = q.Where(x => x.PostingDate >= from.Value);
            if (to.HasValue) q = q.Where(x => x.PostingDate <= to.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(500).ToListAsync(ct);
        }, ct);

    public Task<StatisticalEntry> PostStatEntryAsync(CallerContext caller, PostStatEntryRequest req, CancellationToken ct = default)
    {
        if (req.Quantity == 0m) throw new ValidationDomainException("Statistical quantity cannot be zero.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var acct = await db.StatisticalAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.StatisticalAccountId, ct)
                ?? throw new NotFoundDomainException($"Statistical account #{req.StatisticalAccountId} not found.");
            if (acct.Blocked) throw new ValidationDomainException($"Statistical account '{acct.Code}' is blocked.");
            var dimSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, req.Dimensions, ct);
            var entry = new StatisticalEntry
            {
                StatisticalAccountId = acct.Id,
                PostingDate = req.PostingDate,
                DocumentNo = string.IsNullOrWhiteSpace(req.DocumentNo) ? $"STAT-{req.PostingDate:yyyyMMdd}" : req.DocumentNo.Trim(),
                Quantity = req.Quantity,
                Description = req.Description.Trim(),
                DimensionSetId = dimSetId,
                CreatedBy = caller.Email
            };
            db.StatisticalEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    // ── Allocation Accounts ──────────────────────────────────────────────────
    public Task<List<AllocationAccount>> ListAllocationAccountsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.AllocationAccounts.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<AllocationAccount> UpsertAllocationAccountAsync(CallerContext caller, UpsertAllocationAccountRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "allocation_code");
        var lines = req.Lines ?? [];
        if (lines.Count == 0) throw new ValidationDomainException("Allocation account requires at least one target line.");
        var totalPct = lines.Sum(l => l.SharePct);
        if (!req.VariableByStatAccount && Math.Abs(totalPct - 100m) > 0.01m)
            throw new ValidationDomainException($"Fixed allocation shares must sum to 100% (got {totalPct}%).");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.AllocationAccounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new AllocationAccount { Code = code };
                db.AllocationAccounts.Add(row);
            }
            else
            {
                db.AllocationAccountLines.RemoveRange(row.Lines);
                row.Lines.Clear();
            }
            row.Name = req.Name.Trim();
            row.VariableByStatAccount = req.VariableByStatAccount;
            row.StatAccountId = req.StatAccountId;
            row.Blocked = req.Blocked;
            row.Version++;

            var ln = 10;
            foreach (var l in lines)
            {
                var dimSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, l.Dimensions, ct);
                row.Lines.Add(new AllocationAccountLine
                {
                    LineNo = ln,
                    TargetAccountId = l.TargetAccountId,
                    SharePct = l.SharePct,
                    DimensionSetId = dimSetId
                });
                ln += 10;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteAllocationAccountAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "allocation_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.AllocationAccounts.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Allocation account '{code}' not found.");
            db.AllocationAccounts.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<AllocationPreviewRow>> PreviewAllocationAsync(CallerContext caller, string codeRaw, decimal totalAmount, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var code = CodeNormalizer.NormalizeCode(codeRaw, "allocation_code");
            var alloc = await db.AllocationAccounts.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo))
                .FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Allocation account '{code}' not found.");

            var totalShare = alloc.Lines.Sum(l => l.SharePct);
            if (totalShare <= 0m) throw new ValidationDomainException("Allocation shares sum to zero.");

            var result = new List<AllocationPreviewRow>(alloc.Lines.Count);
            decimal distributed = 0m;
            for (int i = 0; i < alloc.Lines.Count; i++)
            {
                var l = alloc.Lines[i];
                var amt = i == alloc.Lines.Count - 1
                    ? Math.Round(totalAmount - distributed, 2, MidpointRounding.ToEven)
                    : Math.Round(totalAmount * (l.SharePct / totalShare), 2, MidpointRounding.ToEven);
                distributed += amt;
                result.Add(new AllocationPreviewRow(l.TargetAccountId, l.SharePct, amt, l.DimensionSetId));
            }
            return result;
        }, ct);

    // ── Dimension Combinations & Corrections ─────────────────────────────────
    public Task<List<DimensionCombination>> ListDimensionCombinationsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.DimensionCombinations.AsNoTracking().OrderBy(x => x.Dimension1Code).ThenBy(x => x.Dimension2Code).ToListAsync(ct), ct);

    public Task<DimensionCombination> UpsertDimensionCombinationAsync(CallerContext caller, UpsertDimensionCombinationRequest req, CancellationToken ct = default)
    {
        var d1 = CodeNormalizer.NormalizeCode(req.Dimension1Code, "dimension1_code");
        var d2 = CodeNormalizer.NormalizeCode(req.Dimension2Code, "dimension2_code");
        if (d1 == d2) throw new ValidationDomainException("Dimension combination requires two distinct dimensions.");
        var v1 = string.IsNullOrWhiteSpace(req.Value1Code) ? null : CodeNormalizer.NormalizeCode(req.Value1Code, "value1_code");
        var v2 = string.IsNullOrWhiteSpace(req.Value2Code) ? null : CodeNormalizer.NormalizeCode(req.Value2Code, "value2_code");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.DimensionCombinations.FirstOrDefaultAsync(
                x => x.Dimension1Code == d1 && x.Dimension2Code == d2 && x.Value1Code == v1 && x.Value2Code == v2, ct);
            if (row == null)
            {
                row = new DimensionCombination { Dimension1Code = d1, Dimension2Code = d2, Value1Code = v1, Value2Code = v2 };
                db.DimensionCombinations.Add(row);
            }
            row.Rule = req.Rule;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteDimensionCombinationAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.DimensionCombinations.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Dimension combination #{id} not found.");
            db.DimensionCombinations.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<DimensionCorrection>> ListDimensionCorrectionsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.DimensionCorrections.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<DimensionCorrection> CreateDimensionCorrectionAsync(CallerContext caller, CreateDimensionCorrectionRequest req, CancellationToken ct = default)
    {
        var dimCode = CodeNormalizer.NormalizeCode(req.TargetDimensionCode, "dimension_code");
        var valCode = CodeNormalizer.NormalizeCode(req.TargetDimensionValueCode, "dimension_value_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var corr = new DimensionCorrection
            {
                Description = string.IsNullOrWhiteSpace(req.Description) ? $"Correct {dimCode}={valCode}" : req.Description.Trim(),
                FilterTransactionNo = req.FilterTransactionNo,
                FilterAccountId = req.FilterAccountId,
                FromDate = req.FromDate,
                ToDate = req.ToDate,
                TargetDimensionCode = dimCode,
                TargetDimensionValueCode = valCode,
                Status = DimensionCorrectionStatus.Draft,
                CreatedBy = caller.Email
            };
            db.DimensionCorrections.Add(corr);
            await db.SaveChangesAsync(ct);
            return corr;
        }, ct);
    }

    public Task<DimensionCorrection> RunDimensionCorrectionAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var corr = await db.DimensionCorrections.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Dimension correction #{id} not found.");
            if (corr.Status == DimensionCorrectionStatus.Completed)
                throw new ConflictDomainException($"Dimension correction #{id} is already completed.");

            var q = db.GlEntries.AsQueryable();
            if (corr.FilterTransactionNo.HasValue) q = q.Where(e => e.TransactionNo == corr.FilterTransactionNo.Value);
            if (corr.FilterAccountId.HasValue) q = q.Where(e => e.AccountId == corr.FilterAccountId.Value);
            if (corr.FromDate.HasValue) q = q.Where(e => e.PostingDate >= corr.FromDate.Value);
            if (corr.ToDate.HasValue) q = q.Where(e => e.PostingDate <= corr.ToDate.Value);
            var entries = await q.ToListAsync(ct);

            var existingSetIds = entries.Where(e => e.DimensionSetId.HasValue).Select(e => e.DimensionSetId!.Value).Distinct().ToList();
            var setEntries = existingSetIds.Count == 0
                ? new Dictionary<int, Dictionary<string, string>>()
                : (await db.DimensionSetEntries.AsNoTracking().Where(s => existingSetIds.Contains(s.DimensionSetId)).ToListAsync(ct))
                    .GroupBy(s => s.DimensionSetId)
                    .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.DimensionCode, x => x.DimensionValueCode, StringComparer.OrdinalIgnoreCase));

            foreach (var e in entries)
            {
                var pairs = e.DimensionSetId.HasValue && setEntries.TryGetValue(e.DimensionSetId.Value, out var cur)
                    ? new Dictionary<string, string>(cur, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                pairs[corr.TargetDimensionCode] = corr.TargetDimensionValueCode;
                e.DimensionSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, pairs, ct);
            }

            corr.AffectedEntries = entries.Count;
            corr.Status = DimensionCorrectionStatus.Completed;
            corr.CompletedAt = DateTimeOffset.UtcNow;
            FoundationService.RecordChange(db, "gl_dimension_correction", corr.Id.ToString(), "Execute", corr.TargetDimensionCode, "", $"{corr.TargetDimensionValueCode} ({entries.Count} entries)", caller.Email);
            await db.SaveChangesAsync(ct);
            return corr;
        }, ct);
    }

    // ── Voucher Templates ────────────────────────────────────────────────────
    public Task<List<VoucherTemplate>> ListVoucherTemplatesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.VoucherTemplates.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<VoucherTemplate> UpsertVoucherTemplateAsync(CallerContext caller, UpsertVoucherTemplateRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "template_code");
        var lines = req.Lines ?? [];
        if (lines.Count < 2) throw new ValidationDomainException("Voucher template requires at least 2 lines.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VoucherTemplates.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new VoucherTemplate { Code = code };
                db.VoucherTemplates.Add(row);
            }
            else
            {
                db.VoucherTemplateLines.RemoveRange(row.Lines);
                row.Lines.Clear();
            }
            row.Name = req.Name.Trim();
            row.Description = req.Description.Trim();
            row.SourceCode = string.IsNullOrWhiteSpace(req.SourceCode) ? "GENJNL" : req.SourceCode.Trim().ToUpperInvariant();
            row.Version++;
            var ln = 10;
            foreach (var l in lines)
            {
                row.Lines.Add(new VoucherTemplateLine
                {
                    LineNo = ln,
                    AccountId = l.AccountId,
                    DefaultDebit = Math.Round(l.DefaultDebit, 2, MidpointRounding.ToEven),
                    DefaultCredit = Math.Round(l.DefaultCredit, 2, MidpointRounding.ToEven),
                    Description = l.Description.Trim()
                });
                ln += 10;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteVoucherTemplateAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "template_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VoucherTemplates.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Voucher template '{code}' not found.");
            db.VoucherTemplates.Remove(row);
            return true;
        }, ct);
    }

    // ── Find Entries (BC Navigate) ───────────────────────────────────────────
    public Task<FindEntriesResult> FindEntriesAsync(CallerContext caller, string documentNo, DateOnly? postingDate = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var doc = (documentNo ?? "").Trim();
            if (string.IsNullOrEmpty(doc)) throw new ValidationDomainException("documentNo is required.");

            var glQ = db.GlEntries.AsNoTracking().Where(x => x.DocumentNo == doc);
            if (postingDate.HasValue) glQ = glQ.Where(x => x.PostingDate == postingDate.Value);
            var glIds = await glQ.Select(x => x.EntryNo).Take(200).ToListAsync(ct);

            var statQ = db.StatisticalEntries.AsNoTracking().Where(x => x.DocumentNo == doc);
            if (postingDate.HasValue) statQ = statQ.Where(x => x.PostingDate == postingDate.Value);
            var statIds = await statQ.Select(x => x.Id).Take(200).ToListAsync(ct);

            var defIds = await db.DeferralSchedules.AsNoTracking()
                .Where(x => x.SourceDocNo == doc)
                .Select(x => x.Id).Take(50).ToListAsync(ct);

            var hits = new List<FindEntriesHit>();
            if (glIds.Count > 0) hits.Add(new FindEntriesHit("gl_entry", glIds.Count, glIds.Take(20).ToList()));
            if (statIds.Count > 0) hits.Add(new FindEntriesHit("gl_statistical_entry", statIds.Count, statIds.Take(20).ToList()));
            if (defIds.Count > 0) hits.Add(new FindEntriesHit("gl_deferral_schedule", defIds.Count, defIds.Take(20).ToList()));

            return new FindEntriesResult(doc, postingDate, hits.Sum(h => h.Count), hits);
        }, ct);
}

public static class GlExtendedEndpoints
{
    public static RouteGroupBuilder MapGlExtendedEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var gl = bookGroup.MapGroup("/gl").WithTags("General Ledger");

        gl.MapGet("/categories", async (HttpContext ctx, string bookSlug, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCategoriesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        gl.MapPost("/categories", async (HttpContext ctx, string bookSlug, UpsertGlCategoryRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertCategoryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        gl.MapDelete("/categories/{code}", async (HttpContext ctx, string bookSlug, string code, GlExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteCategoryAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        gl.MapGet("/statistical-accounts", async (HttpContext ctx, string bookSlug, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListStatAccountsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        gl.MapPost("/statistical-accounts", async (HttpContext ctx, string bookSlug, UpsertStatAccountRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertStatAccountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        gl.MapDelete("/statistical-accounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, GlExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteStatAccountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        gl.MapGet("/statistical-journal", async (HttpContext ctx, string bookSlug, int? statAccountId, DateOnly? from, DateOnly? to, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListStatEntriesAsync(await resolveCaller(ctx, bookSlug, ct), statAccountId, from, to, ct)));
        gl.MapPost("/statistical-journal", async (HttpContext ctx, string bookSlug, PostStatEntryRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostStatEntryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapGet("/allocation-accounts", async (HttpContext ctx, string bookSlug, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAllocationAccountsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        gl.MapPost("/allocation-accounts", async (HttpContext ctx, string bookSlug, UpsertAllocationAccountRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAllocationAccountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        gl.MapDelete("/allocation-accounts/{code}", async (HttpContext ctx, string bookSlug, string code, GlExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteAllocationAccountAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });
        gl.MapPost("/allocation-accounts/{code}/preview", async (HttpContext ctx, string bookSlug, string code, decimal totalAmount, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewAllocationAsync(await resolveCaller(ctx, bookSlug, ct), code, totalAmount, ct)));

        gl.MapGet("/dimension-combinations", async (HttpContext ctx, string bookSlug, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDimensionCombinationsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        gl.MapPost("/dimension-combinations", async (HttpContext ctx, string bookSlug, UpsertDimensionCombinationRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDimensionCombinationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        gl.MapDelete("/dimension-combinations/{id:int}", async (HttpContext ctx, string bookSlug, int id, GlExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteDimensionCombinationAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        gl.MapGet("/dimension-corrections", async (HttpContext ctx, string bookSlug, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDimensionCorrectionsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        gl.MapPost("/dimension-corrections", async (HttpContext ctx, string bookSlug, CreateDimensionCorrectionRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDimensionCorrectionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        gl.MapPost("/dimension-corrections/{id:int}/run", async (HttpContext ctx, string bookSlug, int id, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.RunDimensionCorrectionAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        gl.MapGet("/voucher-templates", async (HttpContext ctx, string bookSlug, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVoucherTemplatesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        gl.MapPost("/voucher-templates", async (HttpContext ctx, string bookSlug, UpsertVoucherTemplateRequest req, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertVoucherTemplateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        gl.MapDelete("/voucher-templates/{code}", async (HttpContext ctx, string bookSlug, string code, GlExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteVoucherTemplateAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        gl.MapGet("/find-entries", async (HttpContext ctx, string bookSlug, string documentNo, DateOnly? postingDate, GlExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.FindEntriesAsync(await resolveCaller(ctx, bookSlug, ct), documentNo, postingDate, ct)));

        return bookGroup;
    }
}
