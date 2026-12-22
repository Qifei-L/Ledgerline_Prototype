using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Tax;

public sealed record UpdateTaxSetupRequest(
    decimal MaxVatDifference,
    string VatRoundingMode,
    VatReportingPeriod ReportingPeriod,
    bool ReportingEnabled,
    bool PmtDiscExclVat,
    bool AdjustForPaymentDiscount,
    bool UseForItemCost,
    bool UnrealizedVat,
    DefaultVatDate DefaultVatDate,
    DateOnly? AllowVatFrom,
    DateOnly? AllowVatTo);

public sealed record UpsertTaxGroupRequest(string Code, string Description = "", bool Blocked = false);

public sealed record TaxAllocationInput(
    TaxDirection Direction,
    decimal Pct,
    TaxAccountSource AccountSource = TaxAccountSource.Fixed,
    int? AccountId = null,
    int? UnrealizedAccountId = null);

public sealed record UpsertTaxTypeRequest(
    string Code,
    string Description,
    TaxKind Kind,
    decimal RatePct,
    TaxCalcType CalcType = TaxCalcType.Normal,
    bool Unrealized = false,
    bool InRegister = true,
    bool Blocked = false,
    IReadOnlyList<TaxAllocationInput>? Allocations = null);

public sealed record VatPostingSetupTaxInput(string TaxTypeCode, bool AffectsSubsequentBase = false);

public sealed record UpsertVatPostingSetupRequest(
    string BusCode,
    string ProdCode,
    string Description = "",
    bool Blocked = false,
    string? VatIdentifier = null,
    string? VatClauseCode = null,
    bool AdjustForPaymentDiscount = false,
    IReadOnlyList<VatPostingSetupTaxInput>? Taxes = null);

public sealed record CalculateTaxRequest(
    string BusCode,
    string ProdCode,
    decimal Amount,
    bool PricesIncludeTax = false,
    TaxDirection Direction = TaxDirection.Sales);

public sealed record PostVatSettlementRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    DateOnly PostingDate,
    int SettlementAccountId,
    string? DocumentNo = null);

public sealed record PostWhtSettlementRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    DateOnly PostingDate,
    int SettlementAccountId,
    TaxEntryType EntryType = TaxEntryType.Purchase,
    string? DocumentNo = null);

public sealed record ReverseTaxSettlementRequest(
    DateOnly? ReversalDate = null,
    string? ReasonCode = null);

public sealed class TaxService(IBookContextFactory factory)
{
    public static string NormalizeCode(string raw)
    {
        var trimmed = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(trimmed))
            throw new ValidationDomainException("Tax code is required.");
        return trimmed.Length > 32 ? trimmed[..32] : trimmed;
    }

    public Task<TaxSetup> GetSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var setup = await db.TaxSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
            return setup ?? new TaxSetup();
        }, ct);

    public Task<TaxSetup> UpdateSetupAsync(CallerContext caller, UpdateTaxSetupRequest req, CancellationToken ct = default)
    {
        if (req.MaxVatDifference < 0m)
            throw new ValidationDomainException("Max VAT difference cannot be negative.");
        if (req.AllowVatFrom.HasValue && req.AllowVatTo.HasValue && req.AllowVatFrom > req.AllowVatTo)
            throw new ValidationDomainException("Allow VAT From cannot be after Allow VAT To.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var setup = await db.TaxSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (setup == null)
            {
                setup = new TaxSetup { Id = 1 };
                db.TaxSetups.Add(setup);
            }
            setup.MaxVatDifference = req.MaxVatDifference;
            setup.VatRoundingMode = string.IsNullOrWhiteSpace(req.VatRoundingMode) ? "HalfEven" : req.VatRoundingMode.Trim();
            setup.ReportingPeriod = req.ReportingPeriod;
            setup.ReportingEnabled = req.ReportingEnabled;
            setup.PmtDiscExclVat = req.PmtDiscExclVat;
            setup.AdjustForPaymentDiscount = req.AdjustForPaymentDiscount;
            setup.UseForItemCost = req.UseForItemCost;
            setup.UnrealizedVat = req.UnrealizedVat;
            setup.DefaultVatDate = req.DefaultVatDate;
            setup.AllowVatFrom = req.AllowVatFrom;
            setup.AllowVatTo = req.AllowVatTo;
            setup.Version++;
            await db.SaveChangesAsync(ct);
            return setup;
        }, ct);
    }

    // ---- Level 1: Business & Product Posting Groups ----

    public Task<List<VatBusGroup>> ListBusGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.VatBusGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<VatBusGroup> UpsertBusGroupAsync(CallerContext caller, UpsertTaxGroupRequest req, CancellationToken ct = default)
    {
        var code = NormalizeCode(req.Code);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VatBusGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new VatBusGroup { Code = code };
                db.VatBusGroups.Add(row);
            }
            row.Description = req.Description.Trim();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteBusGroupAsync(CallerContext caller, string code, CancellationToken ct = default)
    {
        var norm = NormalizeCode(code);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VatBusGroups.FirstOrDefaultAsync(x => x.Code == norm, ct)
                ?? throw new NotFoundDomainException($"VAT business group '{norm}' not found.");
            db.VatBusGroups.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<List<VatProdGroup>> ListProdGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.VatProdGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<VatProdGroup> UpsertProdGroupAsync(CallerContext caller, UpsertTaxGroupRequest req, CancellationToken ct = default)
    {
        var code = NormalizeCode(req.Code);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VatProdGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new VatProdGroup { Code = code };
                db.VatProdGroups.Add(row);
            }
            row.Description = req.Description.Trim();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteProdGroupAsync(CallerContext caller, string code, CancellationToken ct = default)
    {
        var norm = NormalizeCode(code);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.VatProdGroups.FirstOrDefaultAsync(x => x.Code == norm, ct)
                ?? throw new NotFoundDomainException($"VAT product group '{norm}' not found.");
            db.VatProdGroups.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    // ---- Level 2: Atomic Tax Types & Allocations ----

    public Task<List<TaxType>> ListTaxTypesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.TaxTypes.AsNoTracking()
                .Include(x => x.Allocations.OrderBy(a => a.LineNo))
                .OrderBy(x => x.Code)
                .ToListAsync(ct), ct);

    public Task<TaxType> UpsertTaxTypeAsync(CallerContext caller, UpsertTaxTypeRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var code = NormalizeCode(req.Code);
        TaxEngine.ValidateRate(req.RatePct);
        if (req.CalcType == TaxCalcType.GrossUp && req.RatePct >= 100m)
            throw new ValidationDomainException("Gross-up tax rate must be strictly less than 100%.");

        var allocs = req.Allocations ?? [];
        foreach (var a in allocs)
        {
            if (a.Pct == 0m || a.Pct < -100m || a.Pct > 100m)
                throw new ValidationDomainException("Allocation percentage must be non-zero and between -100 and 100.");
            if (a.AccountSource == TaxAccountSource.LineAccount && a.AccountId.HasValue)
                throw new ValidationDomainException("LineAccount allocation must not specify a fixed AccountId.");
            if (a.AccountSource == TaxAccountSource.Fixed && !a.AccountId.HasValue)
                throw new ValidationDomainException("Fixed allocation requires an AccountId.");
        }

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var row = await db.TaxTypes
                .Include(x => x.Allocations)
                .FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new TaxType { Code = code };
                db.TaxTypes.Add(row);
            }
            else
            {
                db.TaxTypeAllocations.RemoveRange(row.Allocations);
                row.Allocations.Clear();
            }

            row.Description = req.Description.Trim();
            row.Kind = req.Kind;
            row.RatePct = req.RatePct;
            row.CalcType = req.CalcType;
            row.Unrealized = req.Unrealized;
            row.InRegister = req.InRegister;
            row.Blocked = req.Blocked;
            row.Version++;

            var lineNo = 10;
            foreach (var a in allocs)
            {
                row.Allocations.Add(new TaxTypeAllocation
                {
                    TaxTypeCode = code,
                    LineNo = lineNo,
                    Direction = a.Direction,
                    Pct = a.Pct,
                    AccountSource = a.AccountSource,
                    AccountId = a.AccountSource == TaxAccountSource.Fixed ? a.AccountId : null,
                    UnrealizedAccountId = a.UnrealizedAccountId
                });
                lineNo += 10;
            }

            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteTaxTypeAsync(CallerContext caller, string code, CancellationToken ct = default)
    {
        var norm = NormalizeCode(code);
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.TaxTypes.FirstOrDefaultAsync(x => x.Code == norm, ct)
                ?? throw new NotFoundDomainException($"Tax type '{norm}' not found.");
            db.TaxTypes.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    // ---- Level 3: VAT Posting Setup Matrix (Bus × Prod) ----

    public Task<List<VatPostingSetup>> ListPostingSetupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.VatPostingSetups.AsNoTracking()
                .Include(x => x.Taxes.OrderBy(t => t.Seq))
                .OrderBy(x => x.BusCode).ThenBy(x => x.ProdCode)
                .ToListAsync(ct), ct);

    public Task<VatPostingSetup> UpsertPostingSetupAsync(CallerContext caller, UpsertVatPostingSetupRequest req, CancellationToken ct = default)
    {
        var bus = NormalizeCode(req.BusCode);
        var prod = NormalizeCode(req.ProdCode);
        var taxInputs = req.Taxes ?? [];

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var row = await db.VatPostingSetups
                .Include(x => x.Taxes)
                .FirstOrDefaultAsync(x => x.BusCode == bus && x.ProdCode == prod, ct);
            if (row == null)
            {
                row = new VatPostingSetup { BusCode = bus, ProdCode = prod };
                db.VatPostingSetups.Add(row);
            }
            else
            {
                db.VatPostingSetupTaxes.RemoveRange(row.Taxes);
                row.Taxes.Clear();
            }

            row.Description = req.Description.Trim();
            row.Blocked = req.Blocked;
            row.VatIdentifier = string.IsNullOrWhiteSpace(req.VatIdentifier) ? prod : NormalizeCode(req.VatIdentifier);
            row.VatClauseCode = string.IsNullOrWhiteSpace(req.VatClauseCode) ? null : req.VatClauseCode.Trim();
            row.AdjustForPaymentDiscount = req.AdjustForPaymentDiscount;
            row.Version++;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var seq = 1;
            foreach (var t in taxInputs)
            {
                var tt = NormalizeCode(t.TaxTypeCode);
                if (!seen.Add(tt))
                    throw new ValidationDomainException($"Duplicate tax type '{tt}' in posting setup ({bus}, {prod}).");
                row.Taxes.Add(new VatPostingSetupTax
                {
                    BusCode = bus,
                    ProdCode = prod,
                    Seq = seq++,
                    TaxTypeCode = tt,
                    AffectsSubsequentBase = t.AffectsSubsequentBase
                });
            }

            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<TaxCalculationResult> CalculateAsync(CallerContext caller, CalculateTaxRequest req, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var bus = NormalizeCode(req.BusCode);
            var prod = NormalizeCode(req.ProdCode);
            var setup = await db.VatPostingSetups.AsNoTracking()
                .Include(x => x.Taxes.OrderBy(t => t.Seq))
                .FirstOrDefaultAsync(x => x.BusCode == bus && x.ProdCode == prod, ct)
                ?? throw new NotFoundDomainException($"VAT posting setup ({bus}, {prod}) not found.");

            if (setup.Blocked)
                throw new ValidationDomainException($"VAT posting setup ({bus}, {prod}) is blocked.");

            var codes = setup.Taxes.Select(x => x.TaxTypeCode).ToList();
            var taxTypes = await db.TaxTypes.AsNoTracking()
                .Include(x => x.Allocations.OrderBy(a => a.LineNo))
                .Where(x => codes.Contains(x.Code))
                .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);

            var ordered = new List<(TaxType, bool)>(setup.Taxes.Count);
            foreach (var link in setup.Taxes.OrderBy(x => x.Seq))
            {
                if (!taxTypes.TryGetValue(link.TaxTypeCode, out var tt))
                    throw new NotFoundDomainException($"Tax type '{link.TaxTypeCode}' not found.");
                if (tt.Blocked)
                    throw new ValidationDomainException($"Tax type '{tt.Code}' is blocked.");
                ordered.Add((tt, link.AffectsSubsequentBase));
            }

            return TaxEngine.Calculate(req.Amount, req.PricesIncludeTax, req.Direction, ordered);
        }, ct);

    // ---- Registers & Settlements (posting/reversal strictly originate in Tax module) ----

    public Task<List<VatEntry>> ListVatEntriesAsync(CallerContext caller, DateOnly? from, DateOnly? to, bool includeReversed = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.VatEntries.AsNoTracking().AsQueryable();
            if (from.HasValue) q = q.Where(x => x.VatDate >= from.Value);
            if (to.HasValue) q = q.Where(x => x.VatDate <= to.Value);
            if (!includeReversed) q = q.Where(x => !x.Reversed);
            return q.OrderByDescending(x => x.VatDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<List<WhtEntry>> ListWhtEntriesAsync(CallerContext caller, DateOnly? from, DateOnly? to, bool includeReversed = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.WhtEntries.AsNoTracking().AsQueryable();
            if (from.HasValue) q = q.Where(x => x.PostingDate >= from.Value);
            if (to.HasValue) q = q.Where(x => x.PostingDate <= to.Value);
            if (!includeReversed) q = q.Where(x => !x.Reversed);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<List<TaxSettlement>> ListSettlementsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.TaxSettlements.AsNoTracking().OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).ToListAsync(ct), ct);

    internal static async Task<VatModuleSetup> LoadRequiredVatSetupAsync(BookDbContext db, CancellationToken ct)
    {
        var sw = await db.ModuleSwitches.AsNoTracking().FirstOrDefaultAsync(x => x.ModuleKey == "Tax", ct)
            ?? throw new ConflictDomainException("Module switch 'Tax' is not initialized in database.");
        if (!sw.Enabled)
            throw new ConflictDomainException("Tax module is disabled in Module Switches.");

        return await db.VatModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new ConflictDomainException("VatModuleSetup (Id=1) is not initialized in database.");
    }

    internal static void ValidateVatDate(VatModuleSetup setup, DateOnly date)
    {
        if (setup.AllowVatFrom.HasValue && date < setup.AllowVatFrom.Value)
            throw new ValidationDomainException($"VAT date {date:yyyy-MM-dd} is before allowed VAT window start {setup.AllowVatFrom.Value:yyyy-MM-dd}.");
        if (setup.AllowVatTo.HasValue && date > setup.AllowVatTo.Value)
            throw new ValidationDomainException($"VAT date {date:yyyy-MM-dd} is after allowed VAT window end {setup.AllowVatTo.Value:yyyy-MM-dd}.");
    }

    internal static decimal RoundVatAmount(decimal raw, string roundingMode) => roundingMode.Trim().ToLowerInvariant() switch
    {
        "up" => raw >= 0m ? Math.Ceiling(raw * 100m) / 100m : Math.Floor(raw * 100m) / 100m,
        "down" => raw >= 0m ? Math.Floor(raw * 100m) / 100m : Math.Ceiling(raw * 100m) / 100m,
        _ => Math.Round(raw, 2, MidpointRounding.ToEven)
    };

    internal static decimal ResolveVatAmountWithTolerance(VatModuleSetup setup, decimal computedVat, decimal? manualVatAmount)
    {
        if (!manualVatAmount.HasValue) return computedVat;
        var diff = Math.Abs(manualVatAmount.Value - computedVat);
        if (diff > setup.MaxVatDifference)
            throw new ValidationDomainException($"Manual VAT difference {diff:0.00} exceeds MaxVatDifference {setup.MaxVatDifference:0.00} in VAT Setup.");
        return Math.Round(manualVatAmount.Value, 2, MidpointRounding.ToEven);
    }

    public Task<TaxSettlement> PostVatSettlementAsync(CallerContext caller, PostVatSettlementRequest req, CancellationToken ct = default)
    {
        if (req.FromDate > req.ToDate)
            throw new ValidationDomainException("FromDate cannot be after ToDate.");
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var vatSetup = await LoadRequiredVatSetupAsync(db, ct);
            ValidateVatDate(vatSetup, req.PostingDate);

            var openEntries = await db.VatEntries
                .Where(x => !x.Reversed && x.SettlementId == null && x.Type != TaxEntryType.Settlement
                    && !x.Unrealized
                    && x.VatDate >= req.FromDate && x.VatDate <= req.ToDate)
                .ToListAsync(ct);

            if (openEntries.Count == 0)
                throw new ValidationDomainException("No unsettled VAT entries found in the selected period.");

            var taxCodes = openEntries.Select(x => x.TaxTypeCode).Distinct().ToList();
            var taxTypes = await db.TaxTypes.AsNoTracking()
                .Include(x => x.Allocations)
                .Where(x => taxCodes.Contains(x.Code))
                .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "VATSTL", req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var postingLines = new List<PostingLineInput>();
            var lineNo = 10;
            var netPayable = 0m;

            var clearingByAccount = new Dictionary<int, decimal>();
            void AddClearing(int accountId, decimal delta)
            {
                if (delta == 0m) return;
                clearingByAccount[accountId] = clearingByAccount.GetValueOrDefault(accountId) + delta;
            }

            foreach (var entry in openEntries)
            {
                var tt = taxTypes.GetValueOrDefault(entry.TaxTypeCode)
                    ?? throw new NotFoundDomainException($"Tax type '{entry.TaxTypeCode}' not found.");

                if (entry.Type == TaxEntryType.Sale)
                {
                    var saleAlloc = tt.Allocations
                        .FirstOrDefault(a => a.Direction == TaxDirection.Sales && a.AccountSource == TaxAccountSource.Fixed && a.Pct > 0m && a.AccountId.HasValue)
                        ?? throw new ValidationDomainException($"Tax type '{tt.Code}' has no fixed Sales G/L account configured.");
                    // Output VAT carries a credit balance, so clearing it posts a debit (+).
                    AddClearing(saleAlloc.AccountId!.Value, entry.VatAmount);
                    netPayable += entry.VatAmount;
                }
                else
                {
                    var purchAlloc = tt.Allocations
                        .FirstOrDefault(a => a.Direction == TaxDirection.Purchase && a.AccountSource == TaxAccountSource.Fixed && a.Pct > 0m && a.AccountId.HasValue)
                        ?? throw new ValidationDomainException($"Tax type '{tt.Code}' has no fixed Purchase G/L account configured.");
                    // Input VAT carries a debit balance, so clearing it posts a credit (-).
                    AddClearing(purchAlloc.AccountId!.Value, -entry.VatAmount);
                    netPayable -= entry.VatAmount;

                    // Reverse-charge purchases also carry an output VAT credit leg (mirrors Rust settlement.rs).
                    if (tt.CalcType == TaxCalcType.ReverseCharge)
                    {
                        var rcOutput = entry.VatAmount + entry.NonDeductibleAmount;
                        var rcAlloc = tt.Allocations
                            .FirstOrDefault(a => a.Direction == TaxDirection.Purchase && a.AccountSource == TaxAccountSource.Fixed && a.Pct < 0m && a.AccountId.HasValue)
                            ?? tt.Allocations.FirstOrDefault(a => a.Direction == TaxDirection.Sales && a.AccountSource == TaxAccountSource.Fixed && a.Pct > 0m && a.AccountId.HasValue)
                            ?? throw new ValidationDomainException($"Reverse-charge tax type '{tt.Code}' has no output liability account configured.");
                        AddClearing(rcAlloc.AccountId!.Value, rcOutput);
                        netPayable += rcOutput;
                    }
                }
            }

            foreach (var (accountId, amount) in clearingByAccount.OrderBy(kv => kv.Key))
            {
                if (amount == 0m) continue;
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    accountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    amount,
                    $"VAT settlement ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: true));
                lineNo += 10;
            }

            if (netPayable != 0m)
            {
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    req.SettlementAccountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    -netPayable,
                    $"VAT settlement net payable ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: false));
            }

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            var settlement = new TaxSettlement
            {
                Kind = TaxSettlementKind.Vat,
                DocumentNo = docNo,
                FromDate = req.FromDate,
                ToDate = req.ToDate,
                PostingDate = req.PostingDate,
                NetPayable = netPayable,
                TransactionNo = posted.TransactionNo,
                SettlementAccountId = req.SettlementAccountId,
                CreatedBy = caller.Email
            };
            db.TaxSettlements.Add(settlement);
            await db.SaveChangesAsync(ct);

            foreach (var e in openEntries)
                e.SettlementId = settlement.Id;

            await db.SaveChangesAsync(ct);
            return settlement;
        }, ct);
    }

    /// <summary>
    /// Settles Withholding Tax (WHT) entries for a single period directly to the settlement/bank account.
    /// WHT never carries forward or nets across periods like VAT.
    /// </summary>
    public Task<TaxSettlement> PostWhtSettlementAsync(CallerContext caller, PostWhtSettlementRequest req, CancellationToken ct = default)
    {
        if (req.FromDate > req.ToDate)
            throw new ValidationDomainException("FromDate cannot be after ToDate.");
        if (req.EntryType == TaxEntryType.Settlement)
            throw new ValidationDomainException("EntryType must be Purchase or Sale.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var vatSetup = await LoadRequiredVatSetupAsync(db, ct);
            ValidateVatDate(vatSetup, req.PostingDate);

            var openEntries = await db.WhtEntries
                .Where(x => !x.Reversed && x.SettlementId == null && x.Type == req.EntryType
                    && x.PostingDate >= req.FromDate && x.PostingDate <= req.ToDate)
                .ToListAsync(ct);

            if (openEntries.Count == 0)
                throw new ValidationDomainException($"No unsettled {req.EntryType} WHT entries found in the selected period.");

            var taxCodes = openEntries.Select(x => x.TaxTypeCode).Distinct().ToList();
            var taxTypes = await db.TaxTypes.AsNoTracking()
                .Include(x => x.Allocations)
                .Where(x => taxCodes.Contains(x.Code))
                .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "VATSTL", req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var clearingByAccount = new Dictionary<int, decimal>();
            var netPayable = 0m;
            foreach (var entry in openEntries)
            {
                var tt = taxTypes.GetValueOrDefault(entry.TaxTypeCode)
                    ?? throw new NotFoundDomainException($"Tax type '{entry.TaxTypeCode}' not found.");
                var dir = req.EntryType == TaxEntryType.Purchase ? TaxDirection.Purchase : TaxDirection.Sales;
                var alloc = tt.Allocations
                    .FirstOrDefault(a => a.Direction == dir && a.AccountSource == TaxAccountSource.Fixed && a.AccountId.HasValue)
                    ?? tt.Allocations.FirstOrDefault(a => a.AccountSource == TaxAccountSource.Fixed && a.AccountId.HasValue)
                    ?? throw new ValidationDomainException($"WHT tax type '{tt.Code}' has no fixed G/L account configured.");

                // Purchase WHT liability carries a credit balance -> clear with Debit (+), Credit settlement account (-).
                // Sale WHT receivable carries a debit balance -> clear with Credit (-), Debit settlement account (+).
                var delta = req.EntryType == TaxEntryType.Purchase ? entry.WhtAmount : -entry.WhtAmount;
                clearingByAccount[alloc.AccountId!.Value] = clearingByAccount.GetValueOrDefault(alloc.AccountId!.Value) + delta;
                netPayable += delta;
            }

            var postingLines = new List<PostingLineInput>();
            var lineNo = 10;
            foreach (var (accountId, amount) in clearingByAccount.OrderBy(kv => kv.Key))
            {
                if (amount == 0m) continue;
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    accountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    amount,
                    $"WHT settlement ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: true));
                lineNo += 10;
            }

            if (netPayable != 0m)
            {
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    req.SettlementAccountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    -netPayable,
                    $"WHT remittance ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: false));
            }

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            var settlement = new TaxSettlement
            {
                Kind = TaxSettlementKind.Wht,
                DocumentNo = docNo,
                FromDate = req.FromDate,
                ToDate = req.ToDate,
                PostingDate = req.PostingDate,
                NetPayable = netPayable,
                TransactionNo = posted.TransactionNo,
                SettlementAccountId = req.SettlementAccountId,
                CreatedBy = caller.Email
            };
            db.TaxSettlements.Add(settlement);
            await db.SaveChangesAsync(ct);

            foreach (var e in openEntries)
                e.SettlementId = settlement.Id;

            await db.SaveChangesAsync(ct);
            return settlement;
        }, ct);
    }

    public Task<TaxSettlement> ReverseSettlementAsync(CallerContext caller, int settlementId, ReverseTaxSettlementRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var settlement = await db.TaxSettlements.FirstOrDefaultAsync(x => x.Id == settlementId, ct)
                ?? throw new NotFoundDomainException($"Tax settlement #{settlementId} not found.");
            if (settlement.Reversed)
                throw new ConflictDomainException($"Tax settlement '{settlement.DocumentNo}' is already reversed.");

            var rev = await GlReversalService.ReverseCoreAsync(db, caller, settlement.TransactionNo, req.ReversalDate, req.ReasonCode, ct);

            settlement.Reversed = true;
            settlement.ReversalTransactionNo = rev.TransactionNo;

            if (settlement.Kind == TaxSettlementKind.Vat)
            {
                var linked = await db.VatEntries.Where(x => x.SettlementId == settlement.Id).ToListAsync(ct);
                foreach (var e in linked) e.SettlementId = null;
            }
            else
            {
                var linked = await db.WhtEntries.Where(x => x.SettlementId == settlement.Id).ToListAsync(ct);
                foreach (var e in linked) e.SettlementId = null;
            }

            await db.SaveChangesAsync(ct);
            return settlement;
        }, ct);
    }
}
