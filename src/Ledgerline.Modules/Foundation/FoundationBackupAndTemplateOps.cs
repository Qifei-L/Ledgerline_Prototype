using System.Text.Json;
using System.Text.RegularExpressions;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ledgerline.Modules.Foundation;

public sealed class DocumentTemplate : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DocumentType { get; set; } = "SalesInvoice";
    public string Format { get; set; } = "HTML";
    public string BodyTemplate { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool Active { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class UomCategory : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BaseUomCode { get; set; } = string.Empty;
    public bool Active { get; set; } = true;
}

public sealed class UomConversionRule : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string CategoryCode { get; set; } = string.Empty;
    public string UomCode { get; set; } = string.Empty;
    public decimal RatioToBase { get; set; } = 1m;
}

public sealed class BookBackupRecord : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int TableCount { get; set; }
    public byte[] SnapshotJson { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

internal static class FoundationParityDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<DocumentTemplate> DocumentTemplates => db.Set<DocumentTemplate>();
        internal DbSet<UomCategory> UomCategories => db.Set<UomCategory>();
        internal DbSet<UomConversionRule> UomConversionRules => db.Set<UomConversionRule>();
        internal DbSet<BookBackupRecord> BookBackups => db.Set<BookBackupRecord>();
    }
}

public sealed class FoundationParityDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DocumentTemplate>(b =>
        {
            b.ToTable("fnd_doc_template");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(64).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.DocumentType).HasMaxLength(64).IsRequired();
            b.Property(x => x.Format).HasMaxLength(20).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<UomCategory>(b =>
        {
            b.ToTable("fnd_uom_category");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(120).IsRequired();
            b.Property(x => x.BaseUomCode).HasMaxLength(20).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<UomConversionRule>(b =>
        {
            b.ToTable("fnd_uom_conversion_rule");
            b.HasKey(x => x.Id);
            b.Property(x => x.CategoryCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.UomCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.RatioToBase).HasPrecision(18, 6);
            b.HasIndex(x => new { x.CategoryCode, x.UomCode }).IsUnique();
        });

        modelBuilder.Entity<BookBackupRecord>(b =>
        {
            b.ToTable("fnd_book_backup");
            b.HasKey(x => x.Id);
            b.Property(x => x.Label).HasMaxLength(160).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
        });
    }
}

public sealed record UpsertTemplateRequest(string Code, string Name, string DocumentType, string Format, string BodyTemplate, bool IsDefault = false, bool Active = true);
public sealed record PreviewTemplateRequest(string BodyTemplate, Dictionary<string, object?>? SampleData = null);
public sealed record CloneTemplateRequest(string NewCode, string? NewName = null);
public sealed record UpsertUomCategoryRequest(string Code, string Name, string BaseUomCode, List<UomConversionInput>? Rules = null);
public sealed record UomConversionInput(string UomCode, decimal RatioToBase);
public sealed record ConvertUomRequest(string FromUom, string ToUom, decimal Quantity);
public sealed record CreateBackupRequest(string? Label = null);
public sealed record BackupSummaryDto(int Id, string Label, string CreatedBy, long SizeBytes, int TableCount, DateTime CreatedAt);

public sealed class FoundationParityService(IBookContextFactory factory, PersistenceOptions pgOptions)
{
    public IReadOnlyList<object> GetTemplateDataContracts() =>
    [
        new { documentType = "SalesInvoice", fields = new[] { "documentNo", "customerName", "postingDate", "dueDate", "currencyCode", "subtotal", "taxTotal", "grandTotal", "lines" } },
        new { documentType = "PurchaseOrder", fields = new[] { "documentNo", "vendorName", "postingDate", "currencyCode", "subtotal", "taxTotal", "grandTotal", "lines" } },
        new { documentType = "JournalVoucher", fields = new[] { "voucherNo", "postingDate", "description", "totalDebit", "totalCredit", "lines" } },
        new { documentType = "WhtCertificate", fields = new[] { "certificateNo", "vendorName", "taxId", "period", "grossAmount", "whtRate", "whtAmount" } }
    ];

    public Task<List<DocumentTemplate>> ListTemplatesAsync(CallerContext caller, string? docType = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.DocumentTemplates.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(docType))
                q = q.Where(t => t.DocumentType == docType.Trim());
            return await q.OrderBy(t => t.Code).ToListAsync(ct);
        }, ct);

    public Task<DocumentTemplate> GetTemplateAsync(CallerContext caller, string code, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Code == code.Trim().ToUpperInvariant(), ct)
            ?? throw new NotFoundDomainException($"Template '{code}' not found."), ct);

    public Task<DocumentTemplate> UpsertTemplateAsync(CallerContext caller, UpsertTemplateRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var code = req.Code.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(code)) throw new ValidationDomainException("Template code is required.");
            var row = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Code == code, ct);
            if (row == null)
            {
                row = new DocumentTemplate { Code = code };
                db.DocumentTemplates.Add(row);
            }
            row.Name = req.Name.Trim();
            row.DocumentType = req.DocumentType.Trim();
            row.Format = string.IsNullOrWhiteSpace(req.Format) ? "HTML" : req.Format.Trim().ToUpperInvariant();
            row.BodyTemplate = req.BodyTemplate;
            row.IsDefault = req.IsDefault;
            row.Active = req.Active;
            row.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);

    public Task<DocumentTemplate> CloneTemplateAsync(CallerContext caller, string code, CloneTemplateRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var src = await db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Code == code.Trim().ToUpperInvariant(), ct)
                ?? throw new NotFoundDomainException($"Template '{code}' not found.");
            var newCode = req.NewCode.Trim().ToUpperInvariant();
            if (await db.DocumentTemplates.AnyAsync(t => t.Code == newCode, ct))
                throw new ConflictDomainException($"Template '{newCode}' already exists.");
            var clone = new DocumentTemplate
            {
                Code = newCode,
                Name = string.IsNullOrWhiteSpace(req.NewName) ? $"{src.Name} (Copy)" : req.NewName.Trim(),
                DocumentType = src.DocumentType,
                Format = src.Format,
                BodyTemplate = src.BodyTemplate,
                IsDefault = false,
                Active = true,
                UpdatedAt = DateTime.UtcNow
            };
            db.DocumentTemplates.Add(clone);
            await db.SaveChangesAsync(ct);
            return clone;
        }, ct);

    public Task DeleteTemplateAsync(CallerContext caller, string code, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Code == code.Trim().ToUpperInvariant(), ct)
                ?? throw new NotFoundDomainException($"Template '{code}' not found.");
            db.DocumentTemplates.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<int> SeedDefaultTemplatesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var defaults = new (string Code, string Name, string DocType, string Body)[]
            {
                ("INV-STD", "Standard Tax Invoice", "SalesInvoice", "<h1>Invoice {{documentNo}}</h1><p>Customer: {{customerName}}</p><p>Total: {{currencyCode}} {{grandTotal}}</p>"),
                ("PO-STD", "Standard Purchase Order", "PurchaseOrder", "<h1>Purchase Order {{documentNo}}</h1><p>Vendor: {{vendorName}}</p><p>Total: {{currencyCode}} {{grandTotal}}</p>"),
                ("JV-STD", "Standard Journal Voucher", "JournalVoucher", "<h1>Voucher {{voucherNo}}</h1><p>{{description}}</p><p>Dr {{totalDebit}} / Cr {{totalCredit}}</p>")
            };
            var added = 0;
            foreach (var d in defaults)
            {
                if (!await db.DocumentTemplates.AnyAsync(t => t.Code == d.Code, ct))
                {
                    db.DocumentTemplates.Add(new DocumentTemplate
                    {
                        Code = d.Code, Name = d.Name, DocumentType = d.DocType, Format = "HTML",
                        BodyTemplate = d.Body, IsDefault = true, Active = true
                    });
                    added++;
                }
            }
            await db.SaveChangesAsync(ct);
            return added;
        }, ct);

    public object PreviewTemplateDraft(PreviewTemplateRequest req)
    {
        var data = req.SampleData ?? new Dictionary<string, object?>
        {
            ["documentNo"] = "INV-2026-0001",
            ["customerName"] = "Sample Customer Co., Ltd.",
            ["currencyCode"] = "USD",
            ["grandTotal"] = "1,100.00"
        };
        var rendered = Regex.Replace(req.BodyTemplate ?? string.Empty, @"\{\{\s*([A-Za-z0-9_]+)\s*\}\}", m =>
        {
            var key = m.Groups[1].Value;
            return data.TryGetValue(key, out var val) && val != null ? val.ToString()! : m.Value;
        });
        return new { rendered, length = rendered.Length };
    }

    public Task<List<UomCategory>> ListUomCategoriesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.UomCategories.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<UomCategory> UpsertUomCategoryAsync(CallerContext caller, UpsertUomCategoryRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var code = req.Code.Trim().ToUpperInvariant();
            var baseUom = req.BaseUomCode.Trim().ToUpperInvariant();
            var cat = await db.UomCategories.FirstOrDefaultAsync(c => c.Code == code, ct);
            if (cat == null)
            {
                cat = new UomCategory { Code = code };
                db.UomCategories.Add(cat);
            }
            cat.Name = req.Name.Trim();
            cat.BaseUomCode = baseUom;
            cat.Active = true;

            if (req.Rules != null)
            {
                var existing = await db.UomConversionRules.Where(r => r.CategoryCode == code).ToListAsync(ct);
                db.UomConversionRules.RemoveRange(existing);
                foreach (var r in req.Rules)
                {
                    if (r.RatioToBase <= 0m) throw new ValidationDomainException("RatioToBase must be > 0.");
                    db.UomConversionRules.Add(new UomConversionRule
                    {
                        CategoryCode = code,
                        UomCode = r.UomCode.Trim().ToUpperInvariant(),
                        RatioToBase = r.RatioToBase
                    });
                }
            }
            await db.SaveChangesAsync(ct);
            return cat;
        }, ct);

    public Task DeleteUomCategoryAsync(CallerContext caller, string code, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var norm = code.Trim().ToUpperInvariant();
            var cat = await db.UomCategories.FirstOrDefaultAsync(c => c.Code == norm, ct)
                ?? throw new NotFoundDomainException($"UoM category '{code}' not found.");
            var rules = await db.UomConversionRules.Where(r => r.CategoryCode == norm).ToListAsync(ct);
            db.UomConversionRules.RemoveRange(rules);
            db.UomCategories.Remove(cat);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<object> SeedStandardUomsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var seeds = new (string Cat, string Name, string Base, (string Uom, decimal Ratio)[] Rules)[]
            {
                ("COUNT", "Count / Units", "PCS", [("PCS", 1m), ("DOZ", 12m), ("BOX", 24m), ("CTN", 100m)]),
                ("WEIGHT", "Weight / Mass", "KG", [("G", 0.001m), ("KG", 1m), ("TON", 1000m)]),
                ("VOLUME", "Volume", "L", [("ML", 0.001m), ("L", 1m)]),
                ("TIME", "Time", "HR", [("MIN", 0.016667m), ("HR", 1m), ("DAY", 8m)])
            };
            var addedCats = 0;
            foreach (var s in seeds)
            {
                if (!await db.UomCategories.AnyAsync(c => c.Code == s.Cat, ct))
                {
                    db.UomCategories.Add(new UomCategory { Code = s.Cat, Name = s.Name, BaseUomCode = s.Base, Active = true });
                    addedCats++;
                }
                foreach (var (u, ratio) in s.Rules)
                {
                    if (!await db.UomConversionRules.AnyAsync(r => r.CategoryCode == s.Cat && r.UomCode == u, ct))
                        db.UomConversionRules.Add(new UomConversionRule { CategoryCode = s.Cat, UomCode = u, RatioToBase = ratio });
                    if (!await db.UnitsOfMeasure.AnyAsync(x => x.Code == u, ct))
                        db.UnitsOfMeasure.Add(new UnitOfMeasure { Code = u, Description = u, IsoCode = u, Active = true });
                }
            }
            await db.SaveChangesAsync(ct);
            return (object)new { categoriesAdded = addedCats };
        }, ct);

    public Task<object> ConvertUomAsync(CallerContext caller, ConvertUomRequest req, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var from = req.FromUom.Trim().ToUpperInvariant();
            var to = req.ToUom.Trim().ToUpperInvariant();
            if (from == to)
                return (object)new { fromUom = from, toUom = to, inputQuantity = req.Quantity, convertedQuantity = req.Quantity, factor = 1m };

            var fromRules = await db.UomConversionRules.AsNoTracking().Where(r => r.UomCode == from).ToListAsync(ct);
            var toRules = await db.UomConversionRules.AsNoTracking().Where(r => r.UomCode == to).ToListAsync(ct);
            var shared = fromRules.Join(toRules, f => f.CategoryCode, t => t.CategoryCode, (f, t) => new { f.CategoryCode, FromRatio = f.RatioToBase, ToRatio = t.RatioToBase }).FirstOrDefault()
                ?? throw new ValidationDomainException($"Cannot convert between '{from}' and '{to}': no shared UoM category.");

            var factor = shared.FromRatio / shared.ToRatio;
            var converted = Math.Round(req.Quantity * factor, 6, MidpointRounding.ToEven);
            return (object)new { categoryCode = shared.CategoryCode, fromUom = from, toUom = to, inputQuantity = req.Quantity, convertedQuantity = converted, factor };
        }, ct);

    public Task<List<BackupSummaryDto>> ListBackupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.BookBackups.AsNoTracking()
            .OrderByDescending(b => b.Id)
            .Select(b => new BackupSummaryDto(b.Id, b.Label, b.CreatedBy, b.SizeBytes, b.TableCount, b.CreatedAt))
            .ToListAsync(ct), ct);

    public async Task<BackupSummaryDto> CreateBackupAsync(CallerContext caller, CreateBackupRequest? req, CancellationToken ct = default)
    {
        var schema = caller.BookSchema;
        var tables = new Dictionary<string, List<Dictionary<string, object?>>>();

        await using (var conn = new NpgsqlConnection(pgOptions.ConnectionString))
        {
            await conn.OpenAsync(ct);
            var tableNames = new List<string>();
            await using (var cmd = new NpgsqlCommand(
                "SELECT table_name FROM information_schema.tables WHERE table_schema = @s AND table_type = 'BASE TABLE' AND table_name <> 'fnd_book_backup' ORDER BY table_name", conn))
            {
                cmd.Parameters.AddWithValue("s", schema);
                await using var rdr = await cmd.ExecuteReaderAsync(ct);
                while (await rdr.ReadAsync(ct)) tableNames.Add(rdr.GetString(0));
            }

            foreach (var tbl in tableNames)
            {
                var rows = new List<Dictionary<string, object?>>();
                await using var cmd = new NpgsqlCommand($"SELECT * FROM \"{schema}\".\"{tbl}\"", conn);
                await using var rdr = await cmd.ExecuteReaderAsync(ct);
                while (await rdr.ReadAsync(ct))
                {
                    var dict = new Dictionary<string, object?>();
                    for (var i = 0; i < rdr.FieldCount; i++)
                    {
                        var val = rdr.IsDBNull(i) ? null : rdr.GetValue(i);
                        dict[rdr.GetName(i)] = val is byte[] bytes ? Convert.ToBase64String(bytes) : val;
                    }
                    rows.Add(dict);
                }
                tables[tbl] = rows;
            }
        }

        var payload = new
        {
            bookSlug = caller.BookSlug,
            schema,
            createdAtUtc = DateTime.UtcNow,
            tableCount = tables.Count,
            tables
        };
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var label = string.IsNullOrWhiteSpace(req?.Label)
            ? $"Backup {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC"
            : req.Label.Trim();

        var rec = await factory.WriteBookAsync(caller, false, async db =>
        {
            var b = new BookBackupRecord
            {
                Label = label,
                CreatedBy = caller.Email,
                SizeBytes = jsonBytes.LongLength,
                TableCount = tables.Count,
                SnapshotJson = jsonBytes
            };
            db.BookBackups.Add(b);
            await db.SaveChangesAsync(ct);
            return b;
        }, ct);

        return new BackupSummaryDto(rec.Id, rec.Label, rec.CreatedBy, rec.SizeBytes, rec.TableCount, rec.CreatedAt);
    }

    public Task<BookBackupRecord> GetBackupAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.BookBackups.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct)
            ?? throw new NotFoundDomainException($"Backup #{id} not found."), ct);

    public async Task<object> VerifyBackupRestoreAsync(CallerContext caller, byte[] jsonBytes, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(jsonBytes);
        if (!doc.RootElement.TryGetProperty("tables", out var tablesEl) || tablesEl.ValueKind != JsonValueKind.Object)
            throw new ValidationDomainException("Invalid backup archive: missing 'tables' object.");

        var archiveTables = new Dictionary<string, List<HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
        var rowCount = 0;
        foreach (var prop in tablesEl.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Array)
                throw new ValidationDomainException($"Invalid backup archive: table '{prop.Name}' must be a JSON array.");
            var rowKeys = new List<HashSet<string>>();
            foreach (var rowEl in prop.Value.EnumerateArray())
            {
                if (rowEl.ValueKind != JsonValueKind.Object)
                    throw new ValidationDomainException($"Invalid backup archive: row in '{prop.Name}' must be a JSON object.");
                rowKeys.Add(rowEl.EnumerateObject().Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
                rowCount++;
            }
            archiveTables[prop.Name] = rowKeys;
        }

        var (missingTables, invalidColumnRefs, verifiedTables) = await factory.ReadSqlAsync(caller.BookSchema, async (conn, safeSchema) =>
        {
            var schemaCols = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            await using var cmd = new NpgsqlCommand(
                "SELECT table_name, column_name FROM information_schema.columns WHERE table_schema = @schema", conn);
            cmd.Parameters.AddWithValue("schema", safeSchema);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var t = rdr.GetString(0);
                var c = rdr.GetString(1);
                if (!schemaCols.TryGetValue(t, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    schemaCols[t] = set;
                }
                set.Add(c);
            }

            var missing = new List<string>();
            var invalidCols = 0;
            var okTables = 0;
            foreach (var (tbl, rows) in archiveTables)
            {
                if (!schemaCols.TryGetValue(tbl, out var dbCols))
                {
                    missing.Add(tbl);
                    continue;
                }
                foreach (var rk in rows)
                {
                    foreach (var col in rk)
                    {
                        if (!dbCols.Contains(col))
                            invalidCols++;
                    }
                }
                okTables++;
            }
            return (missing, invalidCols, okTables);
        }, ct);

        var verified = missingTables.Count == 0 && invalidColumnRefs == 0;
        return new
        {
            verified,
            bookSlug = caller.BookSlug,
            tableCount = archiveTables.Count,
            verifiedTables,
            rowCount,
            missingTables,
            invalidColumnRefs
        };
    }

    public Task DeleteBackupAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var rec = await db.BookBackups.FirstOrDefaultAsync(b => b.Id == id, ct)
                ?? throw new NotFoundDomainException($"Backup #{id} not found.");
            db.BookBackups.Remove(rec);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<object> GetUnreadNotificationCountAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var count = await db.Set<UserNotification>().AsNoTracking()
                .CountAsync(n => !n.IsRead && (string.IsNullOrEmpty(n.RecipientEmail) || n.RecipientEmail == caller.Email), ct);
            return (object)new { userId = caller.UserId, unreadCount = count };
        }, ct);
}

public static class FoundationParityEndpoints
{
    public static RouteGroupBuilder MapFoundationParityEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var f = book.MapGroup("/foundation").WithTags("Foundation Parity");

        f.MapGet("/notifications/unread-count", async (string bookSlug, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetUnreadNotificationCountAsync(await resolve(ctx, bookSlug, ct), ct)));

        f.MapGet("/templates/data-contracts", (FoundationParityService svc) => Results.Ok(svc.GetTemplateDataContracts()));
        f.MapPost("/templates/seed-defaults", async (string bookSlug, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(new { added = await svc.SeedDefaultTemplatesAsync(await resolve(ctx, bookSlug, ct), ct) }));
        f.MapPost("/templates/preview-draft", (PreviewTemplateRequest req, FoundationParityService svc) =>
            Results.Ok(svc.PreviewTemplateDraft(req)));
        f.MapGet("/templates", async (string bookSlug, string? documentType, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListTemplatesAsync(await resolve(ctx, bookSlug, ct), documentType, ct)));
        f.MapGet("/templates/{code}", async (string bookSlug, string code, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTemplateAsync(await resolve(ctx, bookSlug, ct), code, ct)));
        f.MapPost("/templates", async (string bookSlug, UpsertTemplateRequest req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertTemplateAsync(await resolve(ctx, bookSlug, ct), req, ct)));
        f.MapPatch("/templates/{code}", async (string bookSlug, string code, UpsertTemplateRequest req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertTemplateAsync(await resolve(ctx, bookSlug, ct), req with { Code = code }, ct)));
        f.MapPost("/templates/{code}/clone", async (string bookSlug, string code, CloneTemplateRequest req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CloneTemplateAsync(await resolve(ctx, bookSlug, ct), code, req, ct)));
        f.MapDelete("/templates/{code}", async (string bookSlug, string code, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
        {
            await svc.DeleteTemplateAsync(await resolve(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        f.MapPost("/uoms/seed", async (string bookSlug, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.SeedStandardUomsAsync(await resolve(ctx, bookSlug, ct), ct)));
        f.MapPost("/uoms/convert", async (string bookSlug, ConvertUomRequest req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ConvertUomAsync(await resolve(ctx, bookSlug, ct), req, ct)));
        f.MapGet("/uom-categories", async (string bookSlug, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListUomCategoriesAsync(await resolve(ctx, bookSlug, ct), ct)));
        f.MapPost("/uom-categories", async (string bookSlug, UpsertUomCategoryRequest req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertUomCategoryAsync(await resolve(ctx, bookSlug, ct), req, ct)));
        f.MapPatch("/uom-categories/{code}", async (string bookSlug, string code, UpsertUomCategoryRequest req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertUomCategoryAsync(await resolve(ctx, bookSlug, ct), req with { Code = code }, ct)));
        f.MapDelete("/uom-categories/{code}", async (string bookSlug, string code, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
        {
            await svc.DeleteUomCategoryAsync(await resolve(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        f.MapGet("/backups", async (string bookSlug, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBackupsAsync(await resolve(ctx, bookSlug, ct), ct)));
        f.MapPost("/backups", async (string bookSlug, CreateBackupRequest? req, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateBackupAsync(await resolve(ctx, bookSlug, ct), req, ct)));
        f.MapGet("/backups/{id:int}/download", async (string bookSlug, int id, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
        {
            var rec = await svc.GetBackupAsync(await resolve(ctx, bookSlug, ct), id, ct);
            return Results.File(rec.SnapshotJson, "application/json", $"{bookSlug}-backup-{id}.json");
        });
        f.MapPost("/backups/{id:int}/restore", async (string bookSlug, int id, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
        {
            var caller = await resolve(ctx, bookSlug, ct);
            var rec = await svc.GetBackupAsync(caller, id, ct);
            return Results.Ok(await svc.VerifyBackupRestoreAsync(caller, rec.SnapshotJson, ct));
        });
        f.MapPost("/backups/restore-upload", async (string bookSlug, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
        {
            const long maxBytes = 25 * 1024 * 1024;
            var bytes = ctx.Request.ContentLength > maxBytes ? null : await ReadBoundedAsync(ctx.Request.Body, maxBytes, ct);
            return bytes is null ? Results.StatusCode(413) : Results.Ok(await svc.VerifyBackupRestoreAsync(await resolve(ctx, bookSlug, ct), bytes, ct));
        });
        f.MapDelete("/backups/{id:int}", async (string bookSlug, int id, HttpContext ctx, FoundationParityService svc, CancellationToken ct) =>
        {
            await svc.DeleteBackupAsync(await resolve(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        return book;
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream body, long maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
        {
            total += read;
            if (total > maxBytes) return null;
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }
}
