using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Tax;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WhtCertificateStatus { Issued = 0, Voided = 1 }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxFilingStatus { Draft = 0, Submitted = 1, Amended = 2 }

/// <summary>Formal Withholding Tax (WHT) certificate issued for a period — strictly non-carry-forward.</summary>
public sealed class WhtCertificate : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string CertificateNo { get; set; } = "";
    public string CounterpartyName { get; set; } = "";
    public string CounterpartyTin { get; set; } = "";
    public string TaxTypeCode { get; set; } = "";
    public DateOnly IssueDate { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal WhtAmount { get; set; }
    public int? WhtEntryId { get; set; }
    public WhtCertificateStatus Status { get; set; } = WhtCertificateStatus.Issued;
    public string Notes { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class TaxStatementTemplate : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public TaxSettlementKind Kind { get; set; } = TaxSettlementKind.Vat;
    public string RowsJson { get; set; } = "[]";
    public int Version { get; set; } = 1;
}

public sealed class TaxFiling : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string FilingNo { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public TaxSettlementKind Kind { get; set; } = TaxSettlementKind.Vat;
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public decimal OutputTax { get; set; }
    public decimal InputTax { get; set; }
    public decimal NetPayable { get; set; }
    public TaxFilingStatus Status { get; set; } = TaxFilingStatus.Draft;
    public string? AuthorityRefNo { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public static class TaxExtendedDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<WhtCertificate> WhtCertificates => db.Set<WhtCertificate>();
        public DbSet<TaxStatementTemplate> TaxStatementTemplates => db.Set<TaxStatementTemplate>();
        public DbSet<TaxFiling> TaxFilings => db.Set<TaxFiling>();
    }
}

public sealed class TaxExtendedDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WhtCertificate>(b =>
        {
            b.ToTable("tax_wht_certificate");
            b.HasKey(x => x.Id);
            b.Property(x => x.CertificateNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.CounterpartyName).HasMaxLength(200).IsRequired();
            b.Property(x => x.CounterpartyTin).HasMaxLength(64);
            b.Property(x => x.TaxTypeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BaseAmount).HasPrecision(18, 2);
            b.Property(x => x.WhtAmount).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Notes).HasMaxLength(400);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.CertificateNo).IsUnique();
        });

        modelBuilder.Entity<TaxStatementTemplate>(b =>
        {
            b.ToTable("tax_statement_template");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.RowsJson).HasColumnType("jsonb");
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<TaxFiling>(b =>
        {
            b.ToTable("tax_filing");
            b.HasKey(x => x.Id);
            b.Property(x => x.FilingNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.TemplateCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.OutputTax).HasPrecision(18, 2);
            b.Property(x => x.InputTax).HasPrecision(18, 2);
            b.Property(x => x.NetPayable).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.AuthorityRefNo).HasMaxLength(80);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.FilingNo).IsUnique();
        });
    }
}

public sealed record IssueWhtCertificateRequest(
    string CounterpartyName,
    string CounterpartyTin,
    string TaxTypeCode,
    DateOnly IssueDate,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    decimal BaseAmount,
    decimal WhtAmount,
    int? WhtEntryId = null,
    string Notes = "",
    string? CertificateNo = null);

public sealed record UpsertTaxStatementTemplateRequest(string Code, string Name, TaxSettlementKind Kind = TaxSettlementKind.Vat, string RowsJson = "[]");
public sealed record CreateTaxFilingRequest(string TemplateCode, TaxSettlementKind Kind, DateOnly PeriodFrom, DateOnly PeriodTo, string? FilingNo = null);
public sealed record SubmitTaxFilingRequest(string? AuthorityRefNo = null);
public sealed record RealizeUnrealizedVatRequest(int VatEntryId, DateOnly PostingDate, string? DocumentNo = null);

public sealed class TaxExtendedService(IBookContextFactory factory)
{
    // ── WHT Certificates ─────────────────────────────────────────────────────
    public Task<List<WhtCertificate>> ListWhtCertificatesAsync(CallerContext caller, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.WhtCertificates.AsNoTracking().AsQueryable();
            if (from.HasValue) q = q.Where(x => x.IssueDate >= from.Value);
            if (to.HasValue) q = q.Where(x => x.IssueDate <= to.Value);
            return q.OrderByDescending(x => x.IssueDate).ThenByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<WhtCertificate> GetWhtCertificateAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.WhtCertificates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"WHT certificate #{id} not found."), ct);

    public Task<WhtCertificate> IssueWhtCertificateAsync(CallerContext caller, IssueWhtCertificateRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.CounterpartyName)) throw new ValidationDomainException("Counterparty name is required.");
        if (req.WhtAmount <= 0m) throw new ValidationDomainException("WHT amount must be positive.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var certNo = string.IsNullOrWhiteSpace(req.CertificateNo)
                ? $"WHTC-{req.IssueDate:yyyyMMdd}-{await db.WhtCertificates.CountAsync(ct) + 1:D4}"
                : req.CertificateNo.Trim();
            var cert = new WhtCertificate
            {
                CertificateNo = certNo,
                CounterpartyName = req.CounterpartyName.Trim(),
                CounterpartyTin = req.CounterpartyTin.Trim(),
                TaxTypeCode = CodeNormalizer.NormalizeCode(req.TaxTypeCode, "tax_type_code"),
                IssueDate = req.IssueDate,
                PeriodFrom = req.PeriodFrom,
                PeriodTo = req.PeriodTo,
                BaseAmount = Math.Round(req.BaseAmount, 2, MidpointRounding.ToEven),
                WhtAmount = Math.Round(req.WhtAmount, 2, MidpointRounding.ToEven),
                WhtEntryId = req.WhtEntryId,
                Status = WhtCertificateStatus.Issued,
                Notes = req.Notes.Trim(),
                CreatedBy = caller.Email
            };
            db.WhtCertificates.Add(cert);
            await db.SaveChangesAsync(ct);
            return cert;
        }, ct);
    }

    public Task<WhtCertificate> VoidWhtCertificateAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var cert = await db.WhtCertificates.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"WHT certificate #{id} not found.");
            if (cert.Status == WhtCertificateStatus.Voided)
                throw new ConflictDomainException($"WHT certificate '{cert.CertificateNo}' is already voided.");
            cert.Status = WhtCertificateStatus.Voided;
            cert.Version++;
            await db.SaveChangesAsync(ct);
            return cert;
        }, ct);
    }

    // ── Tax Statement Templates & Filings ────────────────────────────────────
    public Task<List<TaxStatementTemplate>> ListStatementTemplatesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.TaxStatementTemplates.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<TaxStatementTemplate> UpsertStatementTemplateAsync(CallerContext caller, UpsertTaxStatementTemplateRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "statement_template_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.TaxStatementTemplates.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new TaxStatementTemplate { Code = code };
                db.TaxStatementTemplates.Add(row);
            }
            row.Name = req.Name.Trim();
            row.Kind = req.Kind;
            row.RowsJson = string.IsNullOrWhiteSpace(req.RowsJson) ? "[]" : req.RowsJson.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteStatementTemplateAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "statement_template_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.TaxStatementTemplates.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Tax statement template '{code}' not found.");
            db.TaxStatementTemplates.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<TaxFiling>> ListFilingsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.TaxFilings.AsNoTracking().OrderByDescending(x => x.PeriodTo).ThenByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<TaxFiling> CreateFilingAsync(CallerContext caller, CreateTaxFilingRequest req, CancellationToken ct = default)
    {
        if (req.PeriodFrom > req.PeriodTo) throw new ValidationDomainException("PeriodFrom cannot be after PeriodTo.");
        var tplCode = CodeNormalizer.NormalizeCode(req.TemplateCode, "template_code");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            decimal outputTax = 0m, inputTax = 0m, netPayable = 0m;
            if (req.Kind == TaxSettlementKind.Vat)
            {
                var entries = await db.VatEntries.AsNoTracking()
                    .Where(x => !x.Reversed && !x.Unrealized && x.Type != TaxEntryType.Settlement
                        && x.VatDate >= req.PeriodFrom && x.VatDate <= req.PeriodTo)
                    .ToListAsync(ct);
                outputTax = Math.Round(entries.Where(x => x.Type == TaxEntryType.Sale).Sum(x => x.VatAmount), 2, MidpointRounding.ToEven);
                inputTax = Math.Round(entries.Where(x => x.Type == TaxEntryType.Purchase).Sum(x => x.VatAmount), 2, MidpointRounding.ToEven);
                netPayable = outputTax - inputTax;
            }
            else
            {
                // WHT strictly does not carry forward or net across periods.
                var entries = await db.WhtEntries.AsNoTracking()
                    .Where(x => !x.Reversed && x.Type == TaxEntryType.Purchase
                        && x.PostingDate >= req.PeriodFrom && x.PostingDate <= req.PeriodTo)
                    .ToListAsync(ct);
                outputTax = Math.Round(entries.Sum(x => x.WhtAmount), 2, MidpointRounding.ToEven);
                inputTax = 0m;
                netPayable = outputTax;
            }

            var filingNo = string.IsNullOrWhiteSpace(req.FilingNo)
                ? $"FIL-{req.Kind.ToString().ToUpperInvariant()}-{req.PeriodTo:yyyyMM}-{await db.TaxFilings.CountAsync(ct) + 1:D3}"
                : req.FilingNo.Trim();

            var filing = new TaxFiling
            {
                FilingNo = filingNo,
                TemplateCode = tplCode,
                Kind = req.Kind,
                PeriodFrom = req.PeriodFrom,
                PeriodTo = req.PeriodTo,
                OutputTax = outputTax,
                InputTax = inputTax,
                NetPayable = netPayable,
                Status = TaxFilingStatus.Draft,
                CreatedBy = caller.Email
            };
            db.TaxFilings.Add(filing);
            await db.SaveChangesAsync(ct);
            return filing;
        }, ct);
    }

    public Task<TaxFiling> SubmitFilingAsync(CallerContext caller, int id, SubmitTaxFilingRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var filing = await db.TaxFilings.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Tax filing #{id} not found.");
            if (filing.Status == TaxFilingStatus.Submitted)
                throw new ConflictDomainException($"Tax filing '{filing.FilingNo}' is already submitted.");
            filing.Status = TaxFilingStatus.Submitted;
            filing.AuthorityRefNo = req.AuthorityRefNo?.Trim();
            filing.SubmittedAt = DateTimeOffset.UtcNow;
            filing.Version++;
            await db.SaveChangesAsync(ct);
            return filing;
        }, ct);
    }

    public Task<TaxFiling> AmendFilingAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var filing = await db.TaxFilings.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Tax filing #{id} not found.");
            if (filing.Status != TaxFilingStatus.Submitted)
                throw new ConflictDomainException("Only Submitted filings can be marked as Amended.");
            filing.Status = TaxFilingStatus.Amended;
            filing.Version++;
            await db.SaveChangesAsync(ct);
            return filing;
        }, ct);
    }

    // ── Unrealized VAT Realization ───────────────────────────────────────────
    public Task<List<VatEntry>> ListUnrealizedVatAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.VatEntries.AsNoTracking()
                .Where(x => x.Unrealized && !x.Reversed && x.SettlementId == null)
                .OrderByDescending(x => x.VatDate).ThenByDescending(x => x.EntryNo)
                .ToListAsync(ct), ct);

    public Task<VatEntry> RealizeUnrealizedVatAsync(CallerContext caller, RealizeUnrealizedVatRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var entry = await db.VatEntries.FirstOrDefaultAsync(x => x.Id == req.VatEntryId, ct)
                ?? throw new NotFoundDomainException($"VAT entry #{req.VatEntryId} not found.");
            if (!entry.Unrealized || entry.Reversed)
                throw new ConflictDomainException("VAT entry is not an open unrealized VAT entry.");

            var tt = await db.TaxTypes.AsNoTracking().Include(t => t.Allocations)
                .FirstOrDefaultAsync(t => t.Code == entry.TaxTypeCode, ct)
                ?? throw new NotFoundDomainException($"Tax type '{entry.TaxTypeCode}' not found.");
            var dir = entry.Type == TaxEntryType.Sale ? TaxDirection.Sales : TaxDirection.Purchase;
            var alloc = tt.Allocations.FirstOrDefault(a => a.Direction == dir && a.AccountId.HasValue && a.UnrealizedAccountId.HasValue)
                ?? throw new ValidationDomainException($"Tax type '{tt.Code}' has no unrealized-to-realized G/L account pair configured for {dir}.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo) ? $"REAL-{entry.DocumentNo}" : req.DocumentNo.Trim();
            // Sale: Dr Unrealized Output VAT (+), Cr Realized Output VAT (-). Purchase: Dr Realized Input VAT (+), Cr Unrealized Input VAT (-).
            var lines = entry.Type == TaxEntryType.Sale
                ? new List<PostingLineInput>
                {
                    new(10, alloc.UnrealizedAccountId!.Value, req.PostingDate, req.PostingDate, docNo, entry.VatAmount, $"Realize VAT {entry.DocumentNo}", SourceCode: "VATSTL", SystemCreated: true),
                    new(20, alloc.AccountId!.Value, req.PostingDate, req.PostingDate, docNo, -entry.VatAmount, $"Realize VAT {entry.DocumentNo}", SourceCode: "VATSTL", SystemCreated: true)
                }
                : new List<PostingLineInput>
                {
                    new(10, alloc.AccountId!.Value, req.PostingDate, req.PostingDate, docNo, entry.VatAmount, $"Realize VAT {entry.DocumentNo}", SourceCode: "VATSTL", SystemCreated: true),
                    new(20, alloc.UnrealizedAccountId!.Value, req.PostingDate, req.PostingDate, docNo, -entry.VatAmount, $"Realize VAT {entry.DocumentNo}", SourceCode: "VATSTL", SystemCreated: true)
                };

            await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
            entry.Unrealized = false;
            entry.VatDate = req.PostingDate;
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }
}

public static class TaxExtendedEndpoints
{
    public static RouteGroupBuilder MapTaxExtendedEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var tax = bookGroup.MapGroup("/tax").WithTags("Tax");

        tax.MapGet("/wht-certificates", async (HttpContext ctx, string bookSlug, DateOnly? from, DateOnly? to, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListWhtCertificatesAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));
        tax.MapGet("/wht-certificates/{id:int}", async (HttpContext ctx, string bookSlug, int id, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetWhtCertificateAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        tax.MapPost("/wht-certificates", async (HttpContext ctx, string bookSlug, IssueWhtCertificateRequest req, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.IssueWhtCertificateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        tax.MapPost("/wht-certificates/{id:int}/void", async (HttpContext ctx, string bookSlug, int id, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.VoidWhtCertificateAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        tax.MapGet("/statement-templates", async (HttpContext ctx, string bookSlug, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListStatementTemplatesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        tax.MapPost("/statement-templates", async (HttpContext ctx, string bookSlug, UpsertTaxStatementTemplateRequest req, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertStatementTemplateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        tax.MapDelete("/statement-templates/{code}", async (HttpContext ctx, string bookSlug, string code, TaxExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteStatementTemplateAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        tax.MapGet("/filings", async (HttpContext ctx, string bookSlug, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListFilingsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        tax.MapPost("/filings", async (HttpContext ctx, string bookSlug, CreateTaxFilingRequest req, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateFilingAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        tax.MapPost("/filings/{id:int}/submit", async (HttpContext ctx, string bookSlug, int id, SubmitTaxFilingRequest? req, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.SubmitFilingAsync(await resolveCaller(ctx, bookSlug, ct), id, req ?? new SubmitTaxFilingRequest(), ct)));
        tax.MapPost("/filings/{id:int}/amend", async (HttpContext ctx, string bookSlug, int id, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.AmendFilingAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        tax.MapGet("/unrealized-vat", async (HttpContext ctx, string bookSlug, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListUnrealizedVatAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        tax.MapPost("/unrealized-vat/realize", async (HttpContext ctx, string bookSlug, RealizeUnrealizedVatRequest req, TaxExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.RealizeUnrealizedVatAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
