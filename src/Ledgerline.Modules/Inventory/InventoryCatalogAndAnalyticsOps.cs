using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Inventory;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ItemReferenceType { Barcode = 0, Customer = 1, Vendor = 2 }

public sealed class ItemCategory : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string? ParentCategoryCode { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ItemVariant : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ItemId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class ItemAttribute : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string DataType { get; set; } = "Text";
    public string UnitOfMeasure { get; set; } = "";
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ItemAttributeValue : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int AttributeId { get; set; }
    public string Value { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class ItemReference : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ItemId { get; set; }
    public ItemReferenceType ReferenceType { get; set; } = ItemReferenceType.Barcode;
    public string ReferenceTypeNo { get; set; } = "";
    public string ReferenceNo { get; set; } = "";
    public string UnitOfMeasure { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class ItemSubstitution : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int SubstituteItemId { get; set; }
    public bool Interchangeable { get; set; } = true;
    public string Condition { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class ItemChargeType : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int? DefaultGlAccountId { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class LotInfo : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ItemId { get; set; }
    public string LotNo { get; set; } = "";
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string CertificateNo { get; set; } = "";
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
}

public static class InventoryCatalogDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ItemCategory> ItemCategories => db.Set<ItemCategory>();
        public DbSet<ItemVariant> ItemVariants => db.Set<ItemVariant>();
        public DbSet<ItemAttribute> ItemAttributes => db.Set<ItemAttribute>();
        public DbSet<ItemAttributeValue> ItemAttributeValues => db.Set<ItemAttributeValue>();
        public DbSet<ItemReference> ItemReferences => db.Set<ItemReference>();
        public DbSet<ItemSubstitution> ItemSubstitutions => db.Set<ItemSubstitution>();
        public DbSet<ItemChargeType> ItemChargeTypes => db.Set<ItemChargeType>();
        public DbSet<LotInfo> LotInfos => db.Set<LotInfo>();
    }
}

public sealed class InventoryCatalogDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ItemCategory>(b =>
        {
            b.ToTable("inv_item_category");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.ParentCategoryCode).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ItemVariant>(b =>
        {
            b.ToTable("inv_item_variant");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.ItemId, x.Code }).IsUnique();
        });

        modelBuilder.Entity<ItemAttribute>(b =>
        {
            b.ToTable("inv_item_attribute");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(120).IsRequired();
            b.Property(x => x.DataType).HasMaxLength(32);
            b.Property(x => x.UnitOfMeasure).HasMaxLength(24);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<ItemAttributeValue>(b =>
        {
            b.ToTable("inv_item_attribute_value");
            b.HasKey(x => x.Id);
            b.Property(x => x.Value).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.ItemId, x.AttributeId }).IsUnique();
        });

        modelBuilder.Entity<ItemReference>(b =>
        {
            b.ToTable("inv_item_reference");
            b.HasKey(x => x.Id);
            b.Property(x => x.ReferenceType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.ReferenceTypeNo).HasMaxLength(64);
            b.Property(x => x.ReferenceNo).HasMaxLength(120).IsRequired();
            b.Property(x => x.UnitOfMeasure).HasMaxLength(24);
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.ReferenceType, x.ReferenceNo });
        });

        modelBuilder.Entity<ItemSubstitution>(b =>
        {
            b.ToTable("inv_item_substitution");
            b.HasKey(x => x.Id);
            b.Property(x => x.Condition).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.ItemId, x.SubstituteItemId }).IsUnique();
        });

        modelBuilder.Entity<ItemChargeType>(b =>
        {
            b.ToTable("inv_item_charge_type");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<LotInfo>(b =>
        {
            b.ToTable("inv_lot_info");
            b.HasKey(x => x.Id);
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.CertificateNo).HasMaxLength(80);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.ItemId, x.LotNo }).IsUnique();
        });
    }
}

public sealed record UpsertItemCategoryRequest(string Code, string Description, string? ParentCategoryCode = null);
public sealed record UpsertItemVariantRequest(int ItemId, string Code, string Description);
public sealed record UpsertItemAttributeRequest(string Name, string DataType = "Text", string UnitOfMeasure = "", bool Blocked = false);
public sealed record UpsertItemAttributeValueRequest(int ItemId, int AttributeId, string Value);
public sealed record UpsertItemReferenceRequest(int ItemId, ItemReferenceType ReferenceType, string ReferenceNo, string ReferenceTypeNo = "", string UnitOfMeasure = "", string Description = "");
public sealed record UpsertItemSubstitutionRequest(int ItemId, int SubstituteItemId, bool Interchangeable = true, string Condition = "");
public sealed record UpsertItemChargeTypeRequest(string Code, string Description, int? DefaultGlAccountId = null);
public sealed record UpsertLotInfoRequest(int ItemId, string LotNo, DateOnly? ManufactureDate = null, DateOnly? ExpirationDate = null, string CertificateNo = "", bool Blocked = false);
public sealed record StockCardLine(DateOnly PostingDate, int EntryNo, string EntryType, string DocumentNo, string LocationCode, decimal Quantity, decimal UnitCost, decimal RunningQty, decimal RunningValue);
public sealed record InventoryAgingRow(int ItemId, string ItemNo, string ItemName, decimal Bucket0To30, decimal Bucket31To60, decimal Bucket61To90, decimal BucketOver90, decimal TotalQty, decimal TotalValue);
public sealed record InventoryGlReconRow(string PostingGroupCode, int InventoryAccountId, decimal SubledgerValue, decimal GlBalance, decimal Variance);

public sealed class InventoryCatalogAndAnalyticsService(IBookContextFactory factory)
{
    public Task<List<ItemCategory>> ListCategoriesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ItemCategories.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ItemCategory> UpsertCategoryAsync(CallerContext caller, UpsertItemCategoryRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "item_category_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemCategories.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ItemCategory { Code = code }; db.ItemCategories.Add(row); }
            row.Description = (req.Description ?? "").Trim();
            row.ParentCategoryCode = string.IsNullOrWhiteSpace(req.ParentCategoryCode) ? null : CodeNormalizer.NormalizeCode(req.ParentCategoryCode, "parent_category_code");
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteCategoryAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "item_category_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemCategories.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Item category '{code}' not found.");
            db.ItemCategories.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ItemVariant>> ListVariantsAsync(CallerContext caller, int? itemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ItemVariants.AsNoTracking().AsQueryable();
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            return q.OrderBy(x => x.ItemId).ThenBy(x => x.Code).ToListAsync(ct);
        }, ct);

    public Task<ItemVariant> UpsertVariantAsync(CallerContext caller, UpsertItemVariantRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "variant_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemVariants.FirstOrDefaultAsync(x => x.ItemId == req.ItemId && x.Code == code, ct);
            if (row == null) { row = new ItemVariant { ItemId = req.ItemId, Code = code }; db.ItemVariants.Add(row); }
            row.Description = (req.Description ?? "").Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteVariantAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemVariants.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Item variant #{id} not found.");
            db.ItemVariants.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ItemAttribute>> ListAttributesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ItemAttributes.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct), ct);

    public Task<ItemAttribute> UpsertAttributeAsync(CallerContext caller, UpsertItemAttributeRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Attribute name is required.");
        var name = req.Name.Trim();
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemAttributes.FirstOrDefaultAsync(x => x.Name == name, ct);
            if (row == null) { row = new ItemAttribute { Name = name }; db.ItemAttributes.Add(row); }
            row.DataType = string.IsNullOrWhiteSpace(req.DataType) ? "Text" : req.DataType.Trim();
            row.UnitOfMeasure = req.UnitOfMeasure.Trim();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteAttributeAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemAttributes.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Item attribute #{id} not found.");
            db.ItemAttributes.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ItemAttributeValue>> ListAttributeValuesAsync(CallerContext caller, int itemId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ItemAttributeValues.AsNoTracking().Where(x => x.ItemId == itemId).OrderBy(x => x.AttributeId).ToListAsync(ct), ct);

    public Task<ItemAttributeValue> UpsertAttributeValueAsync(CallerContext caller, UpsertItemAttributeValueRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemAttributeValues.FirstOrDefaultAsync(x => x.ItemId == req.ItemId && x.AttributeId == req.AttributeId, ct);
            if (row == null) { row = new ItemAttributeValue { ItemId = req.ItemId, AttributeId = req.AttributeId }; db.ItemAttributeValues.Add(row); }
            row.Value = req.Value.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<ItemReference>> ListReferencesAsync(CallerContext caller, int? itemId = null, string? referenceNo = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ItemReferences.AsNoTracking().AsQueryable();
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            if (!string.IsNullOrWhiteSpace(referenceNo)) q = q.Where(x => x.ReferenceNo == referenceNo.Trim());
            return q.OrderBy(x => x.ItemId).ThenBy(x => x.ReferenceNo).ToListAsync(ct);
        }, ct);

    public Task<ItemReference> CreateReferenceAsync(CallerContext caller, UpsertItemReferenceRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.ReferenceNo)) throw new ValidationDomainException("ReferenceNo / barcode is required.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = new ItemReference
            {
                ItemId = req.ItemId,
                ReferenceType = req.ReferenceType,
                ReferenceTypeNo = req.ReferenceTypeNo.Trim(),
                ReferenceNo = req.ReferenceNo.Trim(),
                UnitOfMeasure = req.UnitOfMeasure.Trim().ToUpperInvariant(),
                Description = (req.Description ?? "").Trim()
            };
            db.ItemReferences.Add(row);
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteReferenceAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemReferences.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Item reference #{id} not found.");
            db.ItemReferences.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ItemSubstitution>> ListSubstitutionsAsync(CallerContext caller, int? itemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ItemSubstitutions.AsNoTracking().AsQueryable();
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            return q.OrderBy(x => x.ItemId).ThenBy(x => x.SubstituteItemId).ToListAsync(ct);
        }, ct);

    public Task<ItemSubstitution> UpsertSubstitutionAsync(CallerContext caller, UpsertItemSubstitutionRequest req, CancellationToken ct = default)
    {
        if (req.ItemId == req.SubstituteItemId) throw new ValidationDomainException("Substitute item must differ from source item.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemSubstitutions.FirstOrDefaultAsync(x => x.ItemId == req.ItemId && x.SubstituteItemId == req.SubstituteItemId, ct);
            if (row == null) { row = new ItemSubstitution { ItemId = req.ItemId, SubstituteItemId = req.SubstituteItemId }; db.ItemSubstitutions.Add(row); }
            row.Interchangeable = req.Interchangeable;
            row.Condition = req.Condition.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteSubstitutionAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemSubstitutions.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Item substitution #{id} not found.");
            db.ItemSubstitutions.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ItemChargeType>> ListChargeTypesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ItemChargeTypes.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ItemChargeType> UpsertChargeTypeAsync(CallerContext caller, UpsertItemChargeTypeRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "item_charge_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemChargeTypes.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ItemChargeType { Code = code }; db.ItemChargeTypes.Add(row); }
            row.Description = (req.Description ?? "").Trim();
            row.DefaultGlAccountId = req.DefaultGlAccountId;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteChargeTypeAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "item_charge_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ItemChargeTypes.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Item charge type '{code}' not found.");
            db.ItemChargeTypes.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<LotInfo>> ListLotInfosAsync(CallerContext caller, int? itemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.LotInfos.AsNoTracking().AsQueryable();
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            return q.OrderBy(x => x.ExpirationDate).ThenBy(x => x.LotNo).ToListAsync(ct);
        }, ct);

    public Task<LotInfo> UpsertLotInfoAsync(CallerContext caller, UpsertLotInfoRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.LotNo)) throw new ValidationDomainException("LotNo is required.");
        var lotNo = req.LotNo.Trim().ToUpperInvariant();
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.LotInfos.FirstOrDefaultAsync(x => x.ItemId == req.ItemId && x.LotNo == lotNo, ct);
            if (row == null) { row = new LotInfo { ItemId = req.ItemId, LotNo = lotNo }; db.LotInfos.Add(row); }
            row.ManufactureDate = req.ManufactureDate;
            row.ExpirationDate = req.ExpirationDate;
            row.CertificateNo = req.CertificateNo.Trim();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<LotInfo>> ListExpiringLotsAsync(CallerContext caller, int withinDays = 30, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var cutoff = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(Math.Clamp(withinDays, 0, 3650));
            return db.LotInfos.AsNoTracking()
                .Where(x => !x.Blocked && x.ExpirationDate.HasValue && x.ExpirationDate.Value <= cutoff)
                .OrderBy(x => x.ExpirationDate)
                .ToListAsync(ct);
        }, ct);

    // ── Inventory Analytics ──────────────────────────────────────────────────
    public Task<List<StockCardLine>> GetStockCardAsync(CallerContext caller, int itemId, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.ItemLedgerEntries.AsNoTracking().Where(x => x.ItemId == itemId && !x.Reversed);
            if (from.HasValue) q = q.Where(x => x.PostingDate >= from.Value);
            if (to.HasValue) q = q.Where(x => x.PostingDate <= to.Value);
            var entries = await q.OrderBy(x => x.PostingDate).ThenBy(x => x.EntryNo).ToListAsync(ct);

            decimal runQty = 0m, runVal = 0m;
            var lines = new List<StockCardLine>(entries.Count);
            foreach (var e in entries)
            {
                runQty += e.Quantity;
                runVal += Math.Round(e.Quantity * e.UnitCost, 2, MidpointRounding.ToEven);
                lines.Add(new StockCardLine(e.PostingDate, e.EntryNo, e.EntryType.ToString(), e.DocumentNo, e.LocationCode, e.Quantity, e.UnitCost, runQty, runVal));
            }
            return lines;
        }, ct);

    public Task<List<InventoryAgingRow>> GetInventoryAgingAsync(CallerContext caller, DateOnly? asOfDate = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var asOf = asOfDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var openEntries = await db.ItemLedgerEntries.AsNoTracking()
                .Where(x => x.Open && !x.Reversed && x.RemainingQuantity > 0m)
                .ToListAsync(ct);
            var items = await db.Items.AsNoTracking().ToDictionaryAsync(i => i.Id, ct);

            var rows = new List<InventoryAgingRow>();
            foreach (var g in openEntries.GroupBy(x => x.ItemId))
            {
                if (!items.TryGetValue(g.Key, out var item)) continue;
                decimal b30 = 0m, b60 = 0m, b90 = 0m, bOver = 0m, totQty = 0m, totVal = 0m;
                foreach (var e in g)
                {
                    var age = Math.Max(0, asOf.DayNumber - e.PostingDate.DayNumber);
                    var val = Math.Round(e.RemainingQuantity * e.UnitCost, 2, MidpointRounding.ToEven);
                    totQty += e.RemainingQuantity;
                    totVal += val;
                    if (age <= 30) b30 += val;
                    else if (age <= 60) b60 += val;
                    else if (age <= 90) b90 += val;
                    else bOver += val;
                }
                rows.Add(new InventoryAgingRow(item.Id, item.ItemNo, item.Description, b30, b60, b90, bOver, totQty, totVal));
            }
            return rows.OrderBy(r => r.ItemNo).ToList();
        }, ct);

    public Task<List<InventoryGlReconRow>> GetGlReconciliationAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var setups = await db.InventoryPostingSetups.AsNoTracking().ToListAsync(ct);
            var items = await db.Items.AsNoTracking().ToDictionaryAsync(i => i.Id, ct);
            var openEntries = await db.ItemLedgerEntries.AsNoTracking()
                .Where(x => x.Open && !x.Reversed && x.RemainingQuantity > 0m)
                .ToListAsync(ct);

            var subByGroup = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in openEntries)
            {
                if (!items.TryGetValue(e.ItemId, out var it)) continue;
                var val = Math.Round(e.RemainingQuantity * e.UnitCost, 2, MidpointRounding.ToEven);
                subByGroup[it.InventoryPostingGroupCode] = subByGroup.GetValueOrDefault(it.InventoryPostingGroupCode) + val;
            }

            var rows = new List<InventoryGlReconRow>();
            foreach (var g in setups.GroupBy(s => new { s.InventoryPostingGroupCode, s.InventoryAccountId }))
            {
                var subVal = subByGroup.GetValueOrDefault(g.Key.InventoryPostingGroupCode);
                var glBal = await db.GlEntries.AsNoTracking()
                    .Where(e => e.AccountId == g.Key.InventoryAccountId && !e.Reversed)
                    .SumAsync(e => e.Amount, ct);
                rows.Add(new InventoryGlReconRow(g.Key.InventoryPostingGroupCode, g.Key.InventoryAccountId, subVal, glBal, subVal - glBal));
            }
            return rows.OrderBy(r => r.PostingGroupCode).ToList();
        }, ct);
}

public static class InventoryCatalogAndAnalyticsEndpoints
{
    public static RouteGroupBuilder MapInventoryCatalogAndAnalyticsEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var inv = bookGroup.MapGroup("/inventory").WithTags("Inventory");

        inv.MapGet("/categories", async (HttpContext ctx, string bookSlug, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCategoriesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        inv.MapPost("/categories", async (HttpContext ctx, string bookSlug, UpsertItemCategoryRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertCategoryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapDelete("/categories/{code}", async (HttpContext ctx, string bookSlug, string code, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
        {
            await svc.DeleteCategoryAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        inv.MapGet("/variants", async (HttpContext ctx, string bookSlug, int? itemId, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVariantsAsync(await resolveCaller(ctx, bookSlug, ct), itemId, ct)));
        inv.MapPost("/variants", async (HttpContext ctx, string bookSlug, UpsertItemVariantRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertVariantAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapDelete("/variants/{id:int}", async (HttpContext ctx, string bookSlug, int id, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
        {
            await svc.DeleteVariantAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        inv.MapGet("/attributes", async (HttpContext ctx, string bookSlug, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAttributesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        inv.MapPost("/attributes", async (HttpContext ctx, string bookSlug, UpsertItemAttributeRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAttributeAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapDelete("/attributes/{id:int}", async (HttpContext ctx, string bookSlug, int id, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
        {
            await svc.DeleteAttributeAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        inv.MapGet("/attribute-values", async (HttpContext ctx, string bookSlug, int itemId, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAttributeValuesAsync(await resolveCaller(ctx, bookSlug, ct), itemId, ct)));
        inv.MapPost("/attribute-values", async (HttpContext ctx, string bookSlug, UpsertItemAttributeValueRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAttributeValueAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapGet("/item-references", async (HttpContext ctx, string bookSlug, int? itemId, string? referenceNo, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReferencesAsync(await resolveCaller(ctx, bookSlug, ct), itemId, referenceNo, ct)));
        inv.MapPost("/item-references", async (HttpContext ctx, string bookSlug, UpsertItemReferenceRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateReferenceAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapDelete("/item-references/{id:int}", async (HttpContext ctx, string bookSlug, int id, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
        {
            await svc.DeleteReferenceAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        inv.MapGet("/substitutions", async (HttpContext ctx, string bookSlug, int? itemId, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSubstitutionsAsync(await resolveCaller(ctx, bookSlug, ct), itemId, ct)));
        inv.MapPost("/substitutions", async (HttpContext ctx, string bookSlug, UpsertItemSubstitutionRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertSubstitutionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapDelete("/substitutions/{id:int}", async (HttpContext ctx, string bookSlug, int id, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
        {
            await svc.DeleteSubstitutionAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        inv.MapGet("/charge-types", async (HttpContext ctx, string bookSlug, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListChargeTypesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        inv.MapPost("/charge-types", async (HttpContext ctx, string bookSlug, UpsertItemChargeTypeRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertChargeTypeAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapDelete("/charge-types/{code}", async (HttpContext ctx, string bookSlug, string code, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
        {
            await svc.DeleteChargeTypeAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        inv.MapGet("/lot-infos", async (HttpContext ctx, string bookSlug, int? itemId, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLotInfosAsync(await resolveCaller(ctx, bookSlug, ct), itemId, ct)));
        inv.MapPost("/lot-infos", async (HttpContext ctx, string bookSlug, UpsertLotInfoRequest req, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertLotInfoAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        inv.MapGet("/expiring-lots", async (HttpContext ctx, string bookSlug, int? withinDays, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListExpiringLotsAsync(await resolveCaller(ctx, bookSlug, ct), withinDays ?? 30, ct)));

        inv.MapGet("/stock-card/{itemId:int}", async (HttpContext ctx, string bookSlug, int itemId, DateOnly? from, DateOnly? to, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetStockCardAsync(await resolveCaller(ctx, bookSlug, ct), itemId, from, to, ct)));
        inv.MapGet("/aging", async (HttpContext ctx, string bookSlug, DateOnly? asOfDate, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetInventoryAgingAsync(await resolveCaller(ctx, bookSlug, ct), asOfDate, ct)));
        inv.MapGet("/gl-reconciliation", async (HttpContext ctx, string bookSlug, InventoryCatalogAndAnalyticsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetGlReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        return bookGroup;
    }
}
