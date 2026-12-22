using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Foundation;

// ─────────────────────────────────────────────────────────────────────────────
// Entities (Rust backend settings parity: ModuleSwitches, NoSeries Usages/Lines,
// SalesSetup, PurchasesSetup, InventorySetup, VatSetup, FaSetup + PostingTypeSetup)
// ─────────────────────────────────────────────────────────────────────────────

public sealed class ModuleSwitchConfig : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string ModuleKey { get; set; } = string.Empty; // ArAp, Bank, Tax, Inventory, Trade, Assets, Projects, Mfg, Service
    public bool Enabled { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class ModuleSwitchBlockedAccount
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string ModuleKey { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public sealed class NoSeriesUsageLink : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Usage { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
    public string AreaLabel { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string SeriesCode { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
}

public sealed class NoSeriesLineDef : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string NoSeriesCode { get; set; } = string.Empty;
    public int LineNo { get; set; } = 10000;
    public DateOnly? StartingDate { get; set; }
    public string StartingNo { get; set; } = string.Empty;
    public string EndingNo { get; set; } = string.Empty;
    public string WarningNo { get; set; } = string.Empty;
    public int IncrementBy { get; set; } = 1;
    public string LastNoUsed { get; set; } = string.Empty;
    public DateOnly? LastDateUsed { get; set; }
    public bool Open { get; set; } = true;
    public int Version { get; set; } = 1;
}

public sealed class SalesModuleSetup : IHasSystemId
{
    public int Id { get; set; } = 1;
    public Guid SystemId { get; set; }
    public bool AllowInvoiceDisc { get; set; } = true;
    public bool CalcInvDiscPerVatId { get; set; }
    public bool ExactCostReversingMandatory { get; set; }
    public string CreditWarnings { get; set; } = "BothWarnings";
    public string CreditLimitAction { get; set; } = "Warn";
    public bool StockoutWarning { get; set; } = true;
    public bool CheckPrepmtWhenPosting { get; set; }
    public string DefaultPostingDatePolicy { get; set; } = "WorkDate";
    public bool ShipmentOnInvoice { get; set; } = true;
    public bool ReturnReceiptOnCreditMemo { get; set; } = true;
    public bool ExtDocNoMandatory { get; set; }
    public bool AllowVatDifference { get; set; }
    public bool AutoPostNonInvtViaWhse { get; set; }
    public string DiscountPosting { get; set; } = "NoDiscounts";
    public bool InvoiceRounding { get; set; }
    public string InvoiceRoundingRulesJson { get; set; } = "{}";
    public string InvoiceRoundingVatProdGroup { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class PurchasesModuleSetup : IHasSystemId
{
    public int Id { get; set; } = 1;
    public Guid SystemId { get; set; }
    public bool AllowInvoiceDisc { get; set; } = true;
    public bool CalcInvDiscPerVatId { get; set; }
    public bool ExactCostReversingMandatory { get; set; }
    public bool CheckPrepmtWhenPosting { get; set; }
    public string DefaultPostingDatePolicy { get; set; } = "WorkDate";
    public bool ReceiptOnInvoice { get; set; } = true;
    public bool ReturnShipmentOnCreditMemo { get; set; } = true;
    public bool ExtDocNoMandatory { get; set; }
    public bool AllowVatDifference { get; set; }
    public bool AutoPostNonInvtViaWhse { get; set; }
    public string DiscountPosting { get; set; } = "NoDiscounts";
    public bool InvoiceRounding { get; set; }
    public string InvoiceRoundingRulesJson { get; set; } = "{}";
    public string InvoiceRoundingVatProdGroup { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class InventoryModuleSetup : IHasSystemId
{
    public int Id { get; set; } = 1;
    public Guid SystemId { get; set; }
    public bool AutomaticCostPosting { get; set; } = true;
    public bool ExpectedCostPosting { get; set; }
    public string AutomaticCostAdjustment { get; set; } = "Always";
    public string AverageCostCalcType { get; set; } = "Item";
    public string AverageCostPeriod { get; set; } = "Day";
    public string DefaultCostingMethod { get; set; } = "FIFO";
    public bool PreventNegativeInventory { get; set; } = true;
    public bool VariantMandatoryIfExists { get; set; }
    public bool DirectTransferPosting { get; set; }
    public bool LocationMandatory { get; set; }
    public string DefaultLocationCode { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class VatModuleSetup : IHasSystemId
{
    public int Id { get; set; } = 1;
    public Guid SystemId { get; set; }
    public decimal MaxVatDifference { get; set; } = 0.05m;
    public string VatRoundingMode { get; set; } = "Nearest";
    public string ReportingPeriod { get; set; } = "Monthly";
    public bool ReportingEnabled { get; set; } = true;
    public bool PmtDiscExclVat { get; set; }
    public bool AdjustForPaymentDiscount { get; set; }
    public bool UseForItemCost { get; set; }
    public string UnrealizedVat { get; set; } = "None";
    public string DefaultVatDate { get; set; } = "PostingDate";
    public DateOnly? AllowVatFrom { get; set; }
    public DateOnly? AllowVatTo { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class FaModuleSetup : IHasSystemId
{
    public int Id { get; set; } = 1;
    public Guid SystemId { get; set; }
    public bool AllowPostingToMainAssets { get; set; }
    public bool AutomaticInsurancePosting { get; set; }
    public int? InsuranceDeprBookId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class FaPostingTypeSetupRow : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string PostingType { get; set; } = string.Empty; // WriteDown, Appreciation, Custom1, Custom2
    public bool PartOfBookValue { get; set; } = true;
    public bool PartOfDepreciableBasis { get; set; } = true;
    public bool IncludeInDeprCalculation { get; set; }
    public bool IncludeInGainLossCalc { get; set; } = true;
    public bool ReverseBeforeDisposal { get; set; }
    public string DepreciationType { get; set; } = "Normal";
    public int Version { get; set; } = 1;
}

// ─────────────────────────────────────────────────────────────────────────────
// EF Core Configuration
// ─────────────────────────────────────────────────────────────────────────────

public static class RustSetupParityDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ModuleSwitchConfig> ModuleSwitches => db.Set<ModuleSwitchConfig>();
        public DbSet<ModuleSwitchBlockedAccount> ModuleSwitchBlockedAccounts => db.Set<ModuleSwitchBlockedAccount>();
        public DbSet<NoSeriesUsageLink> NoSeriesUsageLinks => db.Set<NoSeriesUsageLink>();
        public DbSet<NoSeriesLineDef> NoSeriesLineDefs => db.Set<NoSeriesLineDef>();
        public DbSet<SalesModuleSetup> SalesModuleSetups => db.Set<SalesModuleSetup>();
        public DbSet<PurchasesModuleSetup> PurchasesModuleSetups => db.Set<PurchasesModuleSetup>();
        public DbSet<InventoryModuleSetup> InventoryModuleSetups => db.Set<InventoryModuleSetup>();
        public DbSet<VatModuleSetup> VatModuleSetups => db.Set<VatModuleSetup>();
        public DbSet<FaModuleSetup> FaModuleSetups => db.Set<FaModuleSetup>();
        public DbSet<FaPostingTypeSetupRow> FaPostingTypeSetups => db.Set<FaPostingTypeSetupRow>();
    }
}

public sealed class RustSetupParityDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ModuleSwitchConfig>(b =>
        {
            b.ToTable("fnd_module_switch");
            b.HasKey(x => x.Id);
            b.Property(x => x.ModuleKey).HasMaxLength(32).IsRequired();
            b.HasIndex(x => x.ModuleKey).IsUnique();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<ModuleSwitchBlockedAccount>(b =>
        {
            b.ToTable("fnd_module_switch_blocked_account");
            b.HasKey(x => x.Id);
            b.Property(x => x.ModuleKey).HasMaxLength(32).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(200);
            b.HasIndex(x => new { x.AccountId, x.ModuleKey }).IsUnique();
        });

        modelBuilder.Entity<NoSeriesUsageLink>(b =>
        {
            b.ToTable("fnd_no_series_usage");
            b.HasKey(x => x.Id);
            b.Property(x => x.Usage).HasMaxLength(64).IsRequired();
            b.Property(x => x.Area).HasMaxLength(32).IsRequired();
            b.Property(x => x.AreaLabel).HasMaxLength(80).IsRequired();
            b.Property(x => x.Label).HasMaxLength(120).IsRequired();
            b.Property(x => x.SeriesCode).HasMaxLength(32).IsRequired();
            b.HasIndex(x => x.Usage).IsUnique();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<NoSeriesLineDef>(b =>
        {
            b.ToTable("fnd_no_series_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.NoSeriesCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.StartingNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.EndingNo).HasMaxLength(32);
            b.Property(x => x.WarningNo).HasMaxLength(32);
            b.Property(x => x.LastNoUsed).HasMaxLength(32);
            b.HasIndex(x => new { x.NoSeriesCode, x.LineNo }).IsUnique();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

    }
}


public sealed class RustSetupBookSeeder : IBookDataSeeder
{
    public int Order => 15;

    public async Task SeedAsync(BookDbContext db, BookSeedContext ctx, CancellationToken ct = default)
    {
        var existingSwitches = await db.ModuleSwitches.Select(x => x.ModuleKey).ToListAsync(ct);
        var switchSet = new HashSet<string>(existingSwitches, StringComparer.OrdinalIgnoreCase);
        foreach (var key in RustSetupParityService.CanonicalModuleKeys)
        {
            if (!switchSet.Contains(key))
                db.ModuleSwitches.Add(new ModuleSwitchConfig { ModuleKey = key, Enabled = true, UpdatedAt = DateTime.UtcNow });
        }

        if (db.Model.FindEntityType(typeof(SalesModuleSetup)) != null && !await db.SalesModuleSetups.AnyAsync(x => x.Id == 1, ct))
            db.SalesModuleSetups.Add(new SalesModuleSetup { Id = 1 });
        if (db.Model.FindEntityType(typeof(PurchasesModuleSetup)) != null && !await db.PurchasesModuleSetups.AnyAsync(x => x.Id == 1, ct))
            db.PurchasesModuleSetups.Add(new PurchasesModuleSetup { Id = 1 });
        if (db.Model.FindEntityType(typeof(InventoryModuleSetup)) != null && !await db.InventoryModuleSetups.AnyAsync(x => x.Id == 1, ct))
            db.InventoryModuleSetups.Add(new InventoryModuleSetup { Id = 1 });
        if (db.Model.FindEntityType(typeof(VatModuleSetup)) != null && !await db.VatModuleSetups.AnyAsync(x => x.Id == 1, ct))
            db.VatModuleSetups.Add(new VatModuleSetup { Id = 1 });
        if (db.Model.FindEntityType(typeof(FaModuleSetup)) != null && !await db.FaModuleSetups.AnyAsync(x => x.Id == 1, ct))
            db.FaModuleSetups.Add(new FaModuleSetup { Id = 1 });

        if (db.Model.FindEntityType(typeof(FaPostingTypeSetupRow)) != null)
        {
            var existingFaPts = await db.FaPostingTypeSetups.Select(x => x.PostingType).ToListAsync(ct);
            var faPtSet = new HashSet<string>(existingFaPts, StringComparer.OrdinalIgnoreCase);
            foreach (var pt in RustSetupParityService.CanonicalFaPostingTypes)
            {
                if (!faPtSet.Contains(pt))
                    db.FaPostingTypeSetups.Add(new FaPostingTypeSetupRow { PostingType = pt });
            }
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// DTOs
// ─────────────────────────────────────────────────────────────────────────────

public sealed record ModuleSwitchDto(string ModuleKey, bool Enabled, IReadOnlyList<string> Dependencies, DateTime UpdatedAt);
public sealed record ToggleModuleSwitchRequest(string ModuleKey, bool Enabled);
public sealed record UpsertNoSeriesUsageRequest(string Usage, string Area, string AreaLabel, string Label, string SeriesCode);
public sealed record UpsertNoSeriesLineRequest(
    string NoSeriesCode, int LineNo, DateOnly? StartingDate, string StartingNo,
    string EndingNo, string WarningNo, int IncrementBy, bool Open);

public sealed record UpsertSalesModuleSetupRequest(
    bool AllowInvoiceDisc, bool CalcInvDiscPerVatId, bool ExactCostReversingMandatory,
    string CreditWarnings, string CreditLimitAction, bool StockoutWarning,
    bool CheckPrepmtWhenPosting, string DefaultPostingDatePolicy, bool ShipmentOnInvoice,
    bool ReturnReceiptOnCreditMemo, bool ExtDocNoMandatory, bool AllowVatDifference,
    bool AutoPostNonInvtViaWhse, string DiscountPosting, bool InvoiceRounding,
    string InvoiceRoundingRulesJson, string InvoiceRoundingVatProdGroup);

public sealed record UpsertPurchasesModuleSetupRequest(
    bool AllowInvoiceDisc, bool CalcInvDiscPerVatId, bool ExactCostReversingMandatory,
    bool CheckPrepmtWhenPosting, string DefaultPostingDatePolicy, bool ReceiptOnInvoice,
    bool ReturnShipmentOnCreditMemo, bool ExtDocNoMandatory, bool AllowVatDifference,
    bool AutoPostNonInvtViaWhse, string DiscountPosting, bool InvoiceRounding,
    string InvoiceRoundingRulesJson, string InvoiceRoundingVatProdGroup);

public sealed record UpsertInventoryModuleSetupRequest(
    bool AutomaticCostPosting, bool ExpectedCostPosting, string AutomaticCostAdjustment,
    string AverageCostCalcType, string AverageCostPeriod, string DefaultCostingMethod,
    bool PreventNegativeInventory, bool VariantMandatoryIfExists, bool DirectTransferPosting,
    bool LocationMandatory, string DefaultLocationCode);

public sealed record UpsertVatModuleSetupRequest(
    decimal MaxVatDifference, string VatRoundingMode, string ReportingPeriod,
    bool ReportingEnabled, bool PmtDiscExclVat, bool AdjustForPaymentDiscount,
    bool UseForItemCost, string UnrealizedVat, string DefaultVatDate,
    DateOnly? AllowVatFrom, DateOnly? AllowVatTo);

public sealed record UpsertFaModuleSetupRequest(
    bool AllowPostingToMainAssets, bool AutomaticInsurancePosting, int? InsuranceDeprBookId);

public sealed record UpsertFaPostingTypeSetupRequest(
    string PostingType, bool PartOfBookValue, bool PartOfDepreciableBasis,
    bool IncludeInDeprCalculation, bool IncludeInGainLossCalc,
    bool ReverseBeforeDisposal, string DepreciationType);

// ─────────────────────────────────────────────────────────────────────────────
// Service
// ─────────────────────────────────────────────────────────────────────────────

public sealed class RustSetupParityService(IBookContextFactory factory)
{
    public static readonly IReadOnlyDictionary<string, string[]> ModuleDependencies =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["ArAp"] = [],
            ["Bank"] = [],
            ["Tax"] = [],
            ["Inventory"] = [],
            ["Trade"] = ["ArAp", "Tax"],
            ["Assets"] = [],
            ["Projects"] = [],
            ["Mfg"] = ["Inventory"],
            ["Service"] = ["Trade", "Inventory"]
        };

    public static readonly string[] CanonicalModuleKeys =
        ["ArAp", "Bank", "Tax", "Inventory", "Trade", "Assets", "Projects", "Mfg", "Service"];

    public static readonly string[] CanonicalFaPostingTypes =
        ["WriteDown", "Appreciation", "Custom1", "Custom2"];

    // ── Module Switches with Rust dependency DAG enforcement ──

    public Task<List<ModuleSwitchDto>> ListModuleSwitchesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var existing = await db.ModuleSwitches.AsNoTracking().ToListAsync(ct);
            var byKey = existing.ToDictionary(x => x.ModuleKey, StringComparer.OrdinalIgnoreCase);
            foreach (var key in CanonicalModuleKeys)
            {
                if (!byKey.ContainsKey(key))
                    byKey[key] = new ModuleSwitchConfig { ModuleKey = key, Enabled = true, UpdatedAt = DateTime.UtcNow };
            }

            return CanonicalModuleKeys.Select(k =>
            {
                var r = byKey[k];
                return new ModuleSwitchDto(r.ModuleKey, r.Enabled, ModuleDependencies[k], r.UpdatedAt);
            }).ToList();
        }, ct);

    public Task<ModuleSwitchDto> SetModuleSwitchAsync(CallerContext caller, ToggleModuleSwitchRequest req, CancellationToken ct = default)
    {
        var canonicalKey = CanonicalModuleKeys.FirstOrDefault(k => k.Equals(req.ModuleKey.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ValidationDomainException($"Unknown module key '{req.ModuleKey}'. Valid keys: {string.Join(", ", CanonicalModuleKeys)}");

        return factory.WriteBookAsync(caller, false, async db =>
        {
            var rows = await db.ModuleSwitches.ToListAsync(ct);
            var byKey = rows.ToDictionary(x => x.ModuleKey, StringComparer.OrdinalIgnoreCase);
            foreach (var key in CanonicalModuleKeys)
            {
                if (!byKey.ContainsKey(key))
                {
                    var created = new ModuleSwitchConfig { ModuleKey = key, Enabled = true, UpdatedAt = DateTime.UtcNow };
                    db.ModuleSwitches.Add(created);
                    byKey[key] = created;
                }
            }

            if (req.Enabled)
            {
                var missingDeps = ModuleDependencies[canonicalKey]
                    .Where(dep => !byKey[dep].Enabled)
                    .ToList();
                if (missingDeps.Count > 0)
                    throw new ConflictDomainException($"Cannot enable module '{canonicalKey}': required dependencies are disabled ({string.Join(", ", missingDeps)}).");
            }
            else
            {
                var activeDependents = CanonicalModuleKeys
                    .Where(other => byKey[other].Enabled && ModuleDependencies[other].Contains(canonicalKey, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                if (activeDependents.Count > 0)
                    throw new ConflictDomainException($"Cannot disable module '{canonicalKey}': enabled modules depend on it ({string.Join(", ", activeDependents)}).");
            }

            var target = byKey[canonicalKey];
            target.Enabled = req.Enabled;
            target.UpdatedAt = DateTime.UtcNow;
            target.Version++;
            await db.SaveChangesAsync(ct);

            return new ModuleSwitchDto(target.ModuleKey, target.Enabled, ModuleDependencies[canonicalKey], target.UpdatedAt);
        }, ct);
    }

    // ── No. Series Usages & Lines ──

    public Task<List<NoSeriesUsageLink>> ListNoSeriesUsagesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.NoSeriesUsageLinks.AsNoTracking().OrderBy(x => x.Area).ThenBy(x => x.Usage).ToListAsync(ct), ct);

    public Task<NoSeriesUsageLink> UpsertNoSeriesUsageAsync(CallerContext caller, UpsertNoSeriesUsageRequest req, CancellationToken ct = default)
    {
        var usage = req.Usage.Trim();
        if (string.IsNullOrWhiteSpace(usage)) throw new ValidationDomainException("Usage key is required.");

        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.NoSeriesUsageLinks.FirstOrDefaultAsync(x => x.Usage == usage, ct);
            if (row is null)
            {
                row = new NoSeriesUsageLink
                {
                    Usage = usage,
                    Area = req.Area.Trim(),
                    AreaLabel = req.AreaLabel.Trim(),
                    Label = req.Label.Trim(),
                    SeriesCode = req.SeriesCode.Trim().ToUpperInvariant()
                };
                db.NoSeriesUsageLinks.Add(row);
            }
            else
            {
                row.Area = req.Area.Trim();
                row.AreaLabel = req.AreaLabel.Trim();
                row.Label = req.Label.Trim();
                row.SeriesCode = req.SeriesCode.Trim().ToUpperInvariant();
                row.Version++;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<NoSeriesLineDef>> ListNoSeriesLinesAsync(CallerContext caller, string? noSeriesCode = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.NoSeriesLineDefs.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(noSeriesCode))
            {
                var code = noSeriesCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.NoSeriesCode == code);
            }
            return q.OrderBy(x => x.NoSeriesCode).ThenBy(x => x.LineNo).ToListAsync(ct);
        }, ct);

    public Task<NoSeriesLineDef> UpsertNoSeriesLineAsync(CallerContext caller, UpsertNoSeriesLineRequest req, CancellationToken ct = default)
    {
        var code = req.NoSeriesCode.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code)) throw new ValidationDomainException("NoSeriesCode is required.");
        if (req.IncrementBy <= 0) throw new ValidationDomainException("IncrementBy must be positive.");

        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.NoSeriesLineDefs.FirstOrDefaultAsync(x => x.NoSeriesCode == code && x.LineNo == req.LineNo, ct);
            if (row is null)
            {
                row = new NoSeriesLineDef
                {
                    NoSeriesCode = code,
                    LineNo = req.LineNo,
                    StartingDate = req.StartingDate,
                    StartingNo = req.StartingNo.Trim(),
                    EndingNo = req.EndingNo.Trim(),
                    WarningNo = req.WarningNo.Trim(),
                    IncrementBy = req.IncrementBy,
                    Open = req.Open
                };
                db.NoSeriesLineDefs.Add(row);
            }
            else
            {
                row.StartingDate = req.StartingDate;
                row.StartingNo = req.StartingNo.Trim();
                row.EndingNo = req.EndingNo.Trim();
                row.WarningNo = req.WarningNo.Trim();
                row.IncrementBy = req.IncrementBy;
                row.Open = req.Open;
                row.Version++;
            }
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ── Sales Module Setup ──

    public Task<SalesModuleSetup> GetSalesSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.SalesModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct) ?? new SalesModuleSetup { Id = 1 }, ct);

    public Task<SalesModuleSetup> UpdateSalesSetupAsync(CallerContext caller, UpsertSalesModuleSetupRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.SalesModuleSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (row is null)
            {
                row = new SalesModuleSetup { Id = 1 };
                db.SalesModuleSetups.Add(row);
            }
            row.AllowInvoiceDisc = req.AllowInvoiceDisc;
            row.CalcInvDiscPerVatId = req.CalcInvDiscPerVatId;
            row.ExactCostReversingMandatory = req.ExactCostReversingMandatory;
            row.CreditWarnings = req.CreditWarnings.Trim();
            row.CreditLimitAction = req.CreditLimitAction.Trim();
            row.StockoutWarning = req.StockoutWarning;
            row.CheckPrepmtWhenPosting = req.CheckPrepmtWhenPosting;
            row.DefaultPostingDatePolicy = req.DefaultPostingDatePolicy.Trim();
            row.ShipmentOnInvoice = req.ShipmentOnInvoice;
            row.ReturnReceiptOnCreditMemo = req.ReturnReceiptOnCreditMemo;
            row.ExtDocNoMandatory = req.ExtDocNoMandatory;
            row.AllowVatDifference = req.AllowVatDifference;
            row.AutoPostNonInvtViaWhse = req.AutoPostNonInvtViaWhse;
            row.DiscountPosting = req.DiscountPosting.Trim();
            row.InvoiceRounding = req.InvoiceRounding;
            row.InvoiceRoundingRulesJson = string.IsNullOrWhiteSpace(req.InvoiceRoundingRulesJson) ? "{}" : req.InvoiceRoundingRulesJson.Trim();
            row.InvoiceRoundingVatProdGroup = req.InvoiceRoundingVatProdGroup.Trim();
            row.UpdatedAt = DateTime.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ── Purchases Module Setup ──

    public Task<PurchasesModuleSetup> GetPurchasesSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.PurchasesModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct) ?? new PurchasesModuleSetup { Id = 1 }, ct);

    public Task<PurchasesModuleSetup> UpdatePurchasesSetupAsync(CallerContext caller, UpsertPurchasesModuleSetupRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.PurchasesModuleSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (row is null)
            {
                row = new PurchasesModuleSetup { Id = 1 };
                db.PurchasesModuleSetups.Add(row);
            }
            row.AllowInvoiceDisc = req.AllowInvoiceDisc;
            row.CalcInvDiscPerVatId = req.CalcInvDiscPerVatId;
            row.ExactCostReversingMandatory = req.ExactCostReversingMandatory;
            row.CheckPrepmtWhenPosting = req.CheckPrepmtWhenPosting;
            row.DefaultPostingDatePolicy = req.DefaultPostingDatePolicy.Trim();
            row.ReceiptOnInvoice = req.ReceiptOnInvoice;
            row.ReturnShipmentOnCreditMemo = req.ReturnShipmentOnCreditMemo;
            row.ExtDocNoMandatory = req.ExtDocNoMandatory;
            row.AllowVatDifference = req.AllowVatDifference;
            row.AutoPostNonInvtViaWhse = req.AutoPostNonInvtViaWhse;
            row.DiscountPosting = req.DiscountPosting.Trim();
            row.InvoiceRounding = req.InvoiceRounding;
            row.InvoiceRoundingRulesJson = string.IsNullOrWhiteSpace(req.InvoiceRoundingRulesJson) ? "{}" : req.InvoiceRoundingRulesJson.Trim();
            row.InvoiceRoundingVatProdGroup = req.InvoiceRoundingVatProdGroup.Trim();
            row.UpdatedAt = DateTime.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ── Inventory Module Setup ──

    public Task<InventoryModuleSetup> GetInventorySetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.InventoryModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct) ?? new InventoryModuleSetup { Id = 1 }, ct);

    public Task<InventoryModuleSetup> UpdateInventorySetupAsync(CallerContext caller, UpsertInventoryModuleSetupRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.InventoryModuleSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (row is null)
            {
                row = new InventoryModuleSetup { Id = 1 };
                db.InventoryModuleSetups.Add(row);
            }
            row.AutomaticCostPosting = req.AutomaticCostPosting;
            row.ExpectedCostPosting = req.ExpectedCostPosting;
            row.AutomaticCostAdjustment = req.AutomaticCostAdjustment.Trim();
            row.AverageCostCalcType = req.AverageCostCalcType.Trim();
            row.AverageCostPeriod = req.AverageCostPeriod.Trim();
            row.DefaultCostingMethod = req.DefaultCostingMethod.Trim();
            row.PreventNegativeInventory = req.PreventNegativeInventory;
            row.VariantMandatoryIfExists = req.VariantMandatoryIfExists;
            row.DirectTransferPosting = req.DirectTransferPosting;
            row.LocationMandatory = req.LocationMandatory;
            row.DefaultLocationCode = req.DefaultLocationCode.Trim();
            row.UpdatedAt = DateTime.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ── VAT Module Setup ──

    public Task<VatModuleSetup> GetVatSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.VatModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct) ?? new VatModuleSetup { Id = 1 }, ct);

    public Task<VatModuleSetup> UpdateVatSetupAsync(CallerContext caller, UpsertVatModuleSetupRequest req, CancellationToken ct = default)
    {
        if (req.MaxVatDifference < 0) throw new ValidationDomainException("MaxVatDifference cannot be negative.");
        if (req.AllowVatFrom.HasValue && req.AllowVatTo.HasValue && req.AllowVatFrom.Value > req.AllowVatTo.Value)
            throw new ValidationDomainException("AllowVatFrom cannot be later than AllowVatTo.");

        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.VatModuleSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (row is null)
            {
                row = new VatModuleSetup { Id = 1 };
                db.VatModuleSetups.Add(row);
            }
            row.MaxVatDifference = req.MaxVatDifference;
            row.VatRoundingMode = req.VatRoundingMode.Trim();
            row.ReportingPeriod = req.ReportingPeriod.Trim();
            row.ReportingEnabled = req.ReportingEnabled;
            row.PmtDiscExclVat = req.PmtDiscExclVat;
            row.AdjustForPaymentDiscount = req.AdjustForPaymentDiscount;
            row.UseForItemCost = req.UseForItemCost;
            row.UnrealizedVat = req.UnrealizedVat.Trim();
            row.DefaultVatDate = req.DefaultVatDate.Trim();
            row.AllowVatFrom = req.AllowVatFrom;
            row.AllowVatTo = req.AllowVatTo;
            row.UpdatedAt = DateTime.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ── FA Module Setup & FA Posting Type Setup ──

    public Task<FaModuleSetup> GetFaSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.FaModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct) ?? new FaModuleSetup { Id = 1 }, ct);

    public Task<FaModuleSetup> UpdateFaSetupAsync(CallerContext caller, UpsertFaModuleSetupRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.FaModuleSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (row is null)
            {
                row = new FaModuleSetup { Id = 1 };
                db.FaModuleSetups.Add(row);
            }
            row.AllowPostingToMainAssets = req.AllowPostingToMainAssets;
            row.AutomaticInsurancePosting = req.AutomaticInsurancePosting;
            row.InsuranceDeprBookId = req.InsuranceDeprBookId;
            row.UpdatedAt = DateTime.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<FaPostingTypeSetupRow>> ListFaPostingTypeSetupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var rows = await db.FaPostingTypeSetups.AsNoTracking().ToListAsync(ct);
            var byType = rows.ToDictionary(x => x.PostingType, StringComparer.OrdinalIgnoreCase);
            foreach (var pt in CanonicalFaPostingTypes)
            {
                if (!byType.ContainsKey(pt))
                    byType[pt] = new FaPostingTypeSetupRow { PostingType = pt };
            }
            return CanonicalFaPostingTypes.Select(pt => byType[pt]).ToList();
        }, ct);

    public Task<FaPostingTypeSetupRow> UpsertFaPostingTypeSetupAsync(CallerContext caller, UpsertFaPostingTypeSetupRequest req, CancellationToken ct = default)
    {
        var pt = CanonicalFaPostingTypes.FirstOrDefault(x => x.Equals(req.PostingType.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ValidationDomainException($"Unknown FA posting type '{req.PostingType}'.");

        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.FaPostingTypeSetups.FirstOrDefaultAsync(x => x.PostingType == pt, ct);
            if (row is null)
            {
                row = new FaPostingTypeSetupRow { PostingType = pt };
                db.FaPostingTypeSetups.Add(row);
            }
            row.PartOfBookValue = req.PartOfBookValue;
            row.PartOfDepreciableBasis = req.PartOfDepreciableBasis;
            row.IncludeInDeprCalculation = req.IncludeInDeprCalculation;
            row.IncludeInGainLossCalc = req.IncludeInGainLossCalc;
            row.ReverseBeforeDisposal = req.ReverseBeforeDisposal;
            row.DepreciationType = req.DepreciationType.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// Endpoints
// ─────────────────────────────────────────────────────────────────────────────

public static class RustSetupParityEndpoints
{
    public static RouteGroupBuilder MapRustSetupParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var g = bookGroup.MapGroup("/setup").WithTags("Module Setup & Switches");

        g.MapGet("/module-switches", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListModuleSwitchesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/module-switches", async (HttpContext ctx, string bookSlug, ToggleModuleSwitchRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.SetModuleSwitchAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/no-series-usages", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListNoSeriesUsagesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPost("/no-series-usages", async (HttpContext ctx, string bookSlug, UpsertNoSeriesUsageRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertNoSeriesUsageAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/no-series-lines", async (HttpContext ctx, string bookSlug, string? noSeriesCode, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListNoSeriesLinesAsync(await resolveCaller(ctx, bookSlug, ct), noSeriesCode, ct)));

        g.MapPost("/no-series-lines", async (HttpContext ctx, string bookSlug, UpsertNoSeriesLineRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertNoSeriesLineAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/sales", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSalesSetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/sales", async (HttpContext ctx, string bookSlug, UpsertSalesModuleSetupRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateSalesSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/purchases", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetPurchasesSetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/purchases", async (HttpContext ctx, string bookSlug, UpsertPurchasesModuleSetupRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdatePurchasesSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/inventory", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetInventorySetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/inventory", async (HttpContext ctx, string bookSlug, UpsertInventoryModuleSetupRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateInventorySetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/vat", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVatSetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/vat", async (HttpContext ctx, string bookSlug, UpsertVatModuleSetupRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateVatSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/fa", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetFaSetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/fa", async (HttpContext ctx, string bookSlug, UpsertFaModuleSetupRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateFaSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/fa-posting-types", async (HttpContext ctx, string bookSlug, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListFaPostingTypeSetupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        g.MapPut("/fa-posting-types", async (HttpContext ctx, string bookSlug, UpsertFaPostingTypeSetupRequest req, RustSetupParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertFaPostingTypeSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
