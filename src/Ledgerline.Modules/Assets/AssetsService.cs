using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Assets;

public sealed record UpsertFaClassRequest(string Code, string Description);

public sealed record UpsertFaPostingGroupRequest(
    string Code,
    string Description,
    int AcquisitionAccountId,
    int AccumDeprAccountId,
    int DeprExpenseAccountId,
    int? DisposalGainLossAccountId = null,
    int? WriteDownExpenseAccountId = null,
    int? AppreciationAccountId = null,
    int? MaintenanceExpenseAccountId = null,
    int? WriteDownAccountId = null,
    int? AppreciationBalAccountId = null,
    int? DisposalGainAccountId = null,
    int? DisposalLossAccountId = null,
    int? Custom1AccountId = null,
    int? Custom2AccountId = null,
    int? AcqCostAccOnDisposalId = null,
    int? AccumDeprAccOnDisposalId = null,
    int? AcquisitionCostBalAccountId = null,
    int? MaintenanceBalAccountId = null,
    int? SalesBalAccountId = null,
    int? Custom1ExpenseAccountId = null,
    int? Custom2ExpenseAccountId = null,
    int? WriteDownAccOnDisposalId = null,
    int? AppreciationAccOnDisposalId = null,
    int? Custom1AccOnDisposalId = null,
    int? Custom2AccOnDisposalId = null);

public sealed record UpsertFaSubclassRequest(
    string Code,
    string Description,
    string FaClassCode,
    string PostingGroupCode,
    int DefaultUsefulLifeMonths = 60,
    DepreciationMethod DefaultMethod = DepreciationMethod.StraightLine);

public sealed record UpsertDepreciationBookRequest(string Code, string Description, bool IntegrationWithGl = true);

public sealed record CreateFixedAssetRequest(
    string Description,
    string FaClassCode,
    string FaSubclassCode,
    string? AssetNo = null,
    string SerialNo = "",
    string LocationNote = "",
    string ResponsiblePerson = "",
    string BookCode = "COMPANY",
    DepreciationMethod? Method = null,
    int? UsefulLifeMonths = null,
    decimal SalvageValue = 0m,
    DateOnly? DeprStartingDate = null,
    decimal DecliningBalancePct = 0m);

public sealed record UpdateFixedAssetRequest(
    string Description,
    string FaClassCode,
    string FaSubclassCode,
    string SerialNo = "",
    string LocationNote = "",
    string ResponsiblePerson = "",
    string BookCode = "COMPANY",
    DepreciationMethod? Method = null,
    int? UsefulLifeMonths = null,
    decimal SalvageValue = 0m);

public sealed record AcquireAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal Cost,
    int OffsetAccountId,
    string? DocumentNo = null,
    string Description = "");

public sealed record DepreciateAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal? ManualAmount = null,
    string? DocumentNo = null);

public sealed record BatchDepreciationRequest(
    string BookCode,
    DateOnly PostingDate,
    string? DocumentNoPrefix = null);

public sealed record BatchDepreciationPreview(
    string BookCode,
    DateOnly PostingDate,
    int EligibleCount,
    int SkippedCount,
    decimal TotalProposedAmount,
    List<DeprCalcResult> Lines);

public sealed record BatchDepreciationResult(
    string BookCode,
    DateOnly PostingDate,
    int PostedCount,
    int SkippedCount,
    decimal TotalPostedAmount,
    List<FaLedgerEntry> Entries);

public sealed record WriteDownAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal Amount,
    string? DocumentNo = null,
    string Description = "");

public sealed record AppreciateAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal Amount,
    string? DocumentNo = null,
    string Description = "");

public sealed record MaintenanceAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal Amount,
    int OffsetAccountId,
    string? DocumentNo = null,
    string Description = "");

public sealed record DisposeAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal ProceedsAmount,
    int ProceedsOffsetAccountId,
    string? DocumentNo = null);

public sealed record PartialDisposeAssetRequest(
    int FixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal DisposalPct,
    decimal ProceedsAmount,
    int ProceedsOffsetAccountId,
    string? DocumentNo = null);

public sealed record ReclassifyAssetRequest(
    int SourceFixedAssetId,
    int TargetFixedAssetId,
    string BookCode,
    DateOnly PostingDate,
    decimal ReclassifyPct = 100m,
    string? DocumentNo = null,
    string Description = "");

public sealed record ReverseFaTransactionRequest(
    int TransactionNo,
    DateOnly? ReversalDate = null,
    string? ReasonCode = null);

public sealed record UpsertFaInsurancePolicyRequest(
    string PolicyNo,
    int FixedAssetId,
    string Insurer,
    decimal CoverageAmount,
    decimal AnnualPremium,
    DateOnly EffectiveDate,
    DateOnly ExpiryDate,
    bool Active = true);

public sealed record FaInsuranceCoverageResult(
    int FixedAssetId,
    string AssetNo,
    string BookCode,
    DateOnly AsOfDate,
    decimal NetBookValue,
    decimal TotalActiveCoverage,
    decimal CoverageGap,
    bool IsUnderinsured,
    int ActivePolicyCount);

public sealed class AssetsService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
            throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    public Task<List<FaClass>> ListClassesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.FaClasses.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FaClass> UpsertClassAsync(CallerContext caller, UpsertFaClassRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "FA class code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaClasses.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new FaClass { Code = code }; db.FaClasses.Add(row); }
            row.Description = req.Description.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<FaPostingGroup>> ListPostingGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.FaPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FaPostingGroup> UpsertPostingGroupAsync(CallerContext caller, UpsertFaPostingGroupRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "FA posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaPostingGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new FaPostingGroup { Code = code }; db.FaPostingGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.AcquisitionAccountId = req.AcquisitionAccountId;
            row.AccumDeprAccountId = req.AccumDeprAccountId;
            row.DeprExpenseAccountId = req.DeprExpenseAccountId;
            row.DisposalGainLossAccountId = req.DisposalGainLossAccountId;
            row.WriteDownExpenseAccountId = req.WriteDownExpenseAccountId;
            row.AppreciationAccountId = req.AppreciationAccountId;
            row.MaintenanceExpenseAccountId = req.MaintenanceExpenseAccountId;
            row.WriteDownAccountId = req.WriteDownAccountId;
            row.AppreciationBalAccountId = req.AppreciationBalAccountId;
            row.DisposalGainAccountId = req.DisposalGainAccountId;
            row.DisposalLossAccountId = req.DisposalLossAccountId;
            row.Custom1AccountId = req.Custom1AccountId;
            row.Custom2AccountId = req.Custom2AccountId;
            row.AcqCostAccOnDisposalId = req.AcqCostAccOnDisposalId;
            row.AccumDeprAccOnDisposalId = req.AccumDeprAccOnDisposalId;
            row.AcquisitionCostBalAccountId = req.AcquisitionCostBalAccountId;
            row.MaintenanceBalAccountId = req.MaintenanceBalAccountId;
            row.SalesBalAccountId = req.SalesBalAccountId;
            row.Custom1ExpenseAccountId = req.Custom1ExpenseAccountId;
            row.Custom2ExpenseAccountId = req.Custom2ExpenseAccountId;
            row.WriteDownAccOnDisposalId = req.WriteDownAccOnDisposalId;
            row.AppreciationAccOnDisposalId = req.AppreciationAccOnDisposalId;
            row.Custom1AccOnDisposalId = req.Custom1AccOnDisposalId;
            row.Custom2AccOnDisposalId = req.Custom2AccOnDisposalId;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<FaSubclass>> ListSubclassesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.FaSubclasses.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FaSubclass> UpsertSubclassAsync(CallerContext caller, UpsertFaSubclassRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "FA subclass code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FaSubclasses.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new FaSubclass { Code = code }; db.FaSubclasses.Add(row); }
            row.Description = req.Description.Trim();
            row.FaClassCode = Norm(req.FaClassCode, "FA class code");
            row.PostingGroupCode = Norm(req.PostingGroupCode, "FA posting group code");
            row.DefaultUsefulLifeMonths = Math.Max(1, req.DefaultUsefulLifeMonths);
            row.DefaultMethod = req.DefaultMethod;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<DepreciationBook>> ListBooksAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.DepreciationBooks.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<DepreciationBook> UpsertBookAsync(CallerContext caller, UpsertDepreciationBookRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Depreciation book code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.DepreciationBooks.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new DepreciationBook { Code = code }; db.DepreciationBooks.Add(row); }
            row.Description = req.Description.Trim();
            row.IntegrationWithGl = req.IntegrationWithGl;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<FixedAsset> GetAssetAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.FixedAssets.AsNoTracking().Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Fixed asset #{id} not found."), ct);

    public Task<List<FixedAsset>> ListAssetsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.FixedAssets.AsNoTracking().Include(x => x.Books).OrderBy(x => x.AssetNo).ToListAsync(ct), ct);

    public Task<FixedAsset> CreateAssetAsync(CallerContext caller, CreateFixedAssetRequest req, CancellationToken ct = default)
    {
        var clsCode = Norm(req.FaClassCode, "FA class code");
        var subCode = Norm(req.FaSubclassCode, "FA subclass code");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var sub = await db.FaSubclasses.AsNoTracking().FirstOrDefaultAsync(x => x.Code == subCode, ct)
                ?? throw new NotFoundDomainException($"FA subclass '{subCode}' not found.");
            var assetNo = string.IsNullOrWhiteSpace(req.AssetNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA", DateOnly.FromDateTime(DateTime.UtcNow), ct)
                : req.AssetNo.Trim().ToUpperInvariant();

            var asset = new FixedAsset
            {
                AssetNo = assetNo,
                Description = req.Description.Trim(),
                FaClassCode = clsCode,
                FaSubclassCode = subCode,
                SerialNo = req.SerialNo.Trim(),
                LocationNote = req.LocationNote.Trim(),
                ResponsiblePerson = req.ResponsiblePerson.Trim(),
                Status = FaStatus.New,
                CreatedBy = caller.Email
            };
            asset.Books.Add(new FaDepreciationBookSetup
            {
                BookCode = bookCode,
                PostingGroupCode = sub.PostingGroupCode,
                Method = req.Method ?? sub.DefaultMethod,
                UsefulLifeMonths = Math.Max(1, req.UsefulLifeMonths ?? sub.DefaultUsefulLifeMonths),
                SalvageValue = req.SalvageValue,
                DecliningBalancePct = req.DecliningBalancePct,
                DeprStartingDate = req.DeprStartingDate
            });

            db.FixedAssets.Add(asset);
            await db.SaveChangesAsync(ct);
            return asset;
        }, ct);
    }

    public Task<FixedAsset> UpdateAssetAsync(CallerContext caller, int id, UpdateFixedAssetRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Description))
            throw new ValidationDomainException("Description is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{id} not found.");

            asset.Description = req.Description.Trim();
            asset.SerialNo = req.SerialNo.Trim();
            asset.LocationNote = req.LocationNote.Trim();
            asset.ResponsiblePerson = req.ResponsiblePerson.Trim();

            if (asset.Status == FaStatus.New)
            {
                var clsCode = Norm(req.FaClassCode, "FA class code");
                var subCode = Norm(req.FaSubclassCode, "FA subclass code");
                var sub = await db.FaSubclasses.AsNoTracking().FirstOrDefaultAsync(x => x.Code == subCode, ct)
                    ?? throw new NotFoundDomainException($"FA subclass '{subCode}' not found.");
                asset.FaClassCode = clsCode;
                asset.FaSubclassCode = subCode;

                var book = asset.Books.FirstOrDefault(b => b.BookCode == req.BookCode) ?? asset.Books.FirstOrDefault();
                if (book != null)
                {
                    book.PostingGroupCode = sub.PostingGroupCode;
                    if (req.Method.HasValue) book.Method = req.Method.Value;
                    if (req.UsefulLifeMonths.HasValue) book.UsefulLifeMonths = Math.Max(1, req.UsefulLifeMonths.Value);
                    book.SalvageValue = req.SalvageValue;
                }
            }

            asset.Version += 1;
            await db.SaveChangesAsync(ct);
            return asset;
        }, ct);
    }

    public Task<List<FaLedgerEntry>> ListEntriesAsync(CallerContext caller, int? fixedAssetId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.FaLedgerEntries.AsNoTracking().AsQueryable();
            if (fixedAssetId.HasValue) q = q.Where(x => x.FixedAssetId == fixedAssetId.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    private static async Task<FaModuleSetup> LoadRequiredFaSetupAsync(BookDbContext db, CancellationToken ct)
    {
        var sw = await db.ModuleSwitches.AsNoTracking().FirstOrDefaultAsync(x => x.ModuleKey == "Assets", ct)
            ?? throw new ConflictDomainException("Module switch 'Assets' is not initialized in database.");
        if (!sw.Enabled)
            throw new ConflictDomainException("Assets module is disabled in Module Switches.");

        return await db.FaModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new ConflictDomainException("FaModuleSetup (Id=1) is not initialized in database.");
    }

    private static async Task<FaPostingTypeSetupRow> LoadRequiredFaPostingTypeSetupAsync(BookDbContext db, string postingType, CancellationToken ct) =>
        await db.FaPostingTypeSetups.AsNoTracking().FirstOrDefaultAsync(x => x.PostingType == postingType, ct)
            ?? throw new ConflictDomainException($"FaPostingTypeSetup '{postingType}' is not initialized in database.");

    private static int ResolveDisposalGainLossAccount(FaPostingGroup pg, decimal gainLoss)
    {
        if (gainLoss > 0m)
            return pg.DisposalGainAccountId ?? pg.DisposalGainLossAccountId
                ?? throw new ValidationDomainException($"FA posting group '{pg.Code}' has no disposal gain account configured.");
        if (gainLoss < 0m)
            return pg.DisposalLossAccountId ?? pg.DisposalGainLossAccountId
                ?? throw new ValidationDomainException($"FA posting group '{pg.Code}' has no disposal loss account configured.");
        return pg.DisposalGainLossAccountId ?? pg.DisposalGainAccountId ?? pg.DisposalLossAccountId ?? 0;
    }

    public Task<FaLedgerEntry> AcquireAsync(CallerContext caller, AcquireAssetRequest req, CancellationToken ct = default)
    {
        if (req.Cost <= 0m)
            throw new ValidationDomainException("Acquisition cost must be positive.");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
            if (setup.Disposed)
                throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");

            var book = await db.DepreciationBooks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bookCode, ct)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not found.");
            var pg = await db.FaPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == setup.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"FA posting group '{setup.PostingGroupCode}' not found.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-ACQ", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Acquire {asset.AssetNo}" : req.Description.Trim();

            var glSetup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
            await GlPostingEngine.ValidatePostingDateAsync(db, glSetup, req.PostingDate, false, ct);

            int? txNo = null;
            if (book.IntegrationWithGl)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, pg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, req.Cost, desc, SourceCode: "FA", SystemCreated: true),
                    new PostingLineInput(20, req.OffsetAccountId, req.PostingDate, req.PostingDate, docNo, -req.Cost, desc, SourceCode: "FA", SystemCreated: false)
                ], ct);
                txNo = posted.TransactionNo;
            }

            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
            var entry = new FaLedgerEntry
            {
                EntryNo = entryNo,
                TransactionNo = txNo,
                FixedAssetId = asset.Id,
                BookCode = bookCode,
                PostingDate = req.PostingDate,
                DocumentDate = req.PostingDate,
                DocumentNo = docNo,
                PostingType = FaPostingType.AcquisitionCost,
                Amount = req.Cost,
                Description = desc,
                CreatedBy = caller.Email
            };
            db.FaLedgerEntries.Add(entry);

            setup.DeprStartingDate ??= req.PostingDate;
            asset.Status = FaStatus.Active;
            asset.Version++;
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    // =========================================================================
    // Phase A1: Multi-Method Single & Batch Depreciation (BC Codeunit 5616)
    // =========================================================================

    public Task<FaLedgerEntry> DepreciateAsync(CallerContext caller, DepreciateAssetRequest req, CancellationToken ct = default)
    {
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");

            var entries = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == asset.Id && x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct);
            var values = FaDepreciationEngine.ComputeBookValues(entries);
            var calc = FaDepreciationEngine.CalculateForPeriod(asset, setup, values, req.PostingDate, req.ManualAmount);

            if (calc.SkipReason != DeprSkipReason.None)
                throw new ValidationDomainException($"Cannot depreciate asset '{asset.AssetNo}': {calc.SkipReason}.");

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var pg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == setup.PostingGroupCode, ct);
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-DEP", req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var entry = await PostDepreciationEntryCoreAsync(db, caller, asset, setup, book, pg, req.PostingDate, docNo, calc.ProposedAmount, calc.ProjectedNbv, ct);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    public Task<BatchDepreciationPreview> PreviewBatchDepreciationAsync(CallerContext caller, BatchDepreciationRequest req, CancellationToken ct = default)
    {
        var bookCode = Norm(req.BookCode, "Book code");
        return factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var assets = await db.FixedAssets.AsNoTracking()
                .Include(x => x.Books)
                .OrderBy(x => x.AssetNo)
                .ToListAsync(ct);
            var entriesByAsset = (await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct))
                .GroupBy(x => x.FixedAssetId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var results = new List<DeprCalcResult>();
            foreach (var asset in assets)
            {
                var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode);
                if (setup == null) continue;
                var values = FaDepreciationEngine.ComputeBookValues(entriesByAsset.GetValueOrDefault(asset.Id, []));
                results.Add(FaDepreciationEngine.CalculateForPeriod(asset, setup, values, req.PostingDate));
            }

            var eligible = results.Where(x => x.SkipReason == DeprSkipReason.None).ToList();
            return new BatchDepreciationPreview(
                bookCode,
                req.PostingDate,
                eligible.Count,
                results.Count - eligible.Count,
                eligible.Sum(x => x.ProposedAmount),
                results);
        }, ct);
    }

    public Task<BatchDepreciationResult> PostBatchDepreciationAsync(CallerContext caller, BatchDepreciationRequest req, CancellationToken ct = default)
    {
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            var book = await db.DepreciationBooks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bookCode, ct)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not found.");
            var pgMap = await db.FaPostingGroups.AsNoTracking().ToDictionaryAsync(x => x.Code, ct);
            var assets = await db.FixedAssets.Include(x => x.Books).OrderBy(x => x.AssetNo).ToListAsync(ct);
            var entriesByAsset = (await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct))
                .GroupBy(x => x.FixedAssetId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var postedEntries = new List<FaLedgerEntry>();
            int skipped = 0;

            foreach (var asset in assets)
            {
                var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode);
                if (setup == null) continue;

                var values = FaDepreciationEngine.ComputeBookValues(entriesByAsset.GetValueOrDefault(asset.Id, []));
                var calc = FaDepreciationEngine.CalculateForPeriod(asset, setup, values, req.PostingDate);
                if (calc.SkipReason != DeprSkipReason.None)
                {
                    skipped++;
                    continue;
                }

                if (!pgMap.TryGetValue(setup.PostingGroupCode, out var pg))
                    throw new NotFoundDomainException($"FA posting group '{setup.PostingGroupCode}' not found.");

                var docNo = string.IsNullOrWhiteSpace(req.DocumentNoPrefix)
                    ? await FoundationService.AllocateNextNoAsync(db, "FA-DEP", req.PostingDate, ct)
                    : $"{req.DocumentNoPrefix.Trim()}-{asset.AssetNo}";

                var entry = await PostDepreciationEntryCoreAsync(db, caller, asset, setup, book, pg, req.PostingDate, docNo, calc.ProposedAmount, calc.ProjectedNbv, ct);
                postedEntries.Add(entry);
            }

            await db.SaveChangesAsync(ct);
            return new BatchDepreciationResult(
                bookCode,
                req.PostingDate,
                postedEntries.Count,
                skipped,
                postedEntries.Sum(x => -x.Amount),
                postedEntries);
        }, ct);
    }

    private static async Task<FaLedgerEntry> PostDepreciationEntryCoreAsync(
        BookDbContext db,
        CallerContext caller,
        FixedAsset asset,
        FaDepreciationBookSetup setup,
        DepreciationBook book,
        FaPostingGroup pg,
        DateOnly postingDate,
        string docNo,
        decimal amount,
        decimal projectedNbv,
        CancellationToken ct)
    {
        var glSetup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
        await GlPostingEngine.ValidatePostingDateAsync(db, glSetup, postingDate, false, ct);

        var desc = $"Depreciation {asset.AssetNo} ({postingDate:yyyy-MM})";
        int? txNo = null;
        if (book.IntegrationWithGl)
        {
            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, pg.DeprExpenseAccountId, postingDate, postingDate, docNo, amount, desc, SourceCode: "FA", SystemCreated: true),
                new PostingLineInput(20, pg.AccumDeprAccountId, postingDate, postingDate, docNo, -amount, desc, SourceCode: "FA", SystemCreated: true)
            ], ct);
            txNo = posted.TransactionNo;
        }

        var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
        var entry = new FaLedgerEntry
        {
            EntryNo = entryNo,
            TransactionNo = txNo,
            FixedAssetId = asset.Id,
            BookCode = setup.BookCode,
            PostingDate = postingDate,
            DocumentDate = postingDate,
            DocumentNo = docNo,
            PostingType = FaPostingType.Depreciation,
            Amount = -amount,
            Description = desc,
            CreatedBy = caller.Email
        };
        db.FaLedgerEntries.Add(entry);

        setup.LastDepreciationDate = postingDate;
        if (projectedNbv <= setup.SalvageValue)
            asset.Status = FaStatus.FullyDepreciated;
        asset.Version++;
        return entry;
    }

    // =========================================================================
    // Phase A2: Write-Down, Appreciation, Maintenance, Partial Disposal, Reclassify, Reversal
    // =========================================================================

    public Task<FaLedgerEntry> WriteDownAsync(CallerContext caller, WriteDownAssetRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m)
            throw new ValidationDomainException("Write-down amount must be positive.");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            await LoadRequiredFaPostingTypeSetupAsync(db, "WriteDown", ct);
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
            if (setup.Disposed)
                throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");

            var entries = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == asset.Id && x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct);
            var values = FaDepreciationEngine.ComputeBookValues(entries);
            if (req.Amount > values.NetBookValue)
                throw new ValidationDomainException($"Write-down ({req.Amount}) cannot exceed current net book value ({values.NetBookValue}).");

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var pg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == setup.PostingGroupCode, ct);
            var writeDownAcct = pg.WriteDownExpenseAccountId
                ?? throw new ValidationDomainException($"FA posting group '{pg.Code}' has no write-down expense account configured.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-WD", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Write-down {asset.AssetNo}" : req.Description.Trim();

            int? txNo = null;
            if (book.IntegrationWithGl)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, writeDownAcct, req.PostingDate, req.PostingDate, docNo, req.Amount, desc, SourceCode: "FA", SystemCreated: true),
                    new PostingLineInput(20, pg.AccumDeprAccountId, req.PostingDate, req.PostingDate, docNo, -req.Amount, desc, SourceCode: "FA", SystemCreated: true)
                ], ct);
                txNo = posted.TransactionNo;
            }

            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
            var entry = new FaLedgerEntry
            {
                EntryNo = entryNo,
                TransactionNo = txNo,
                FixedAssetId = asset.Id,
                BookCode = bookCode,
                PostingDate = req.PostingDate,
                DocumentDate = req.PostingDate,
                DocumentNo = docNo,
                PostingType = FaPostingType.WriteDown,
                Amount = -req.Amount,
                Description = desc,
                CreatedBy = caller.Email
            };
            db.FaLedgerEntries.Add(entry);
            if (values.NetBookValue - req.Amount <= setup.SalvageValue)
                asset.Status = FaStatus.FullyDepreciated;
            asset.Version++;
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    public Task<FaLedgerEntry> AppreciationAsync(CallerContext caller, AppreciateAssetRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m)
            throw new ValidationDomainException("Appreciation amount must be positive.");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            await LoadRequiredFaPostingTypeSetupAsync(db, "Appreciation", ct);
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
            if (setup.Disposed)
                throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var pg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == setup.PostingGroupCode, ct);
            var apprAcct = pg.AppreciationAccountId
                ?? throw new ValidationDomainException($"FA posting group '{pg.Code}' has no appreciation account configured.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-APP", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Appreciation {asset.AssetNo}" : req.Description.Trim();

            int? txNo = null;
            if (book.IntegrationWithGl)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, pg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, req.Amount, desc, SourceCode: "FA", SystemCreated: true),
                    new PostingLineInput(20, apprAcct, req.PostingDate, req.PostingDate, docNo, -req.Amount, desc, SourceCode: "FA", SystemCreated: true)
                ], ct);
                txNo = posted.TransactionNo;
            }

            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
            var entry = new FaLedgerEntry
            {
                EntryNo = entryNo,
                TransactionNo = txNo,
                FixedAssetId = asset.Id,
                BookCode = bookCode,
                PostingDate = req.PostingDate,
                DocumentDate = req.PostingDate,
                DocumentNo = docNo,
                PostingType = FaPostingType.Appreciation,
                Amount = req.Amount,
                Description = desc,
                CreatedBy = caller.Email
            };
            db.FaLedgerEntries.Add(entry);
            if (asset.Status == FaStatus.FullyDepreciated)
                asset.Status = FaStatus.Active;
            asset.Version++;
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    public Task<FaLedgerEntry> MaintenanceAsync(CallerContext caller, MaintenanceAssetRequest req, CancellationToken ct = default)
    {
        if (req.Amount <= 0m)
            throw new ValidationDomainException("Maintenance amount must be positive.");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
            if (setup.Disposed)
                throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var pg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == setup.PostingGroupCode, ct);
            var maintAcct = pg.MaintenanceExpenseAccountId
                ?? throw new ValidationDomainException($"FA posting group '{pg.Code}' has no maintenance expense account configured.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-MNT", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Maintenance {asset.AssetNo}" : req.Description.Trim();

            int? txNo = null;
            if (book.IntegrationWithGl)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, maintAcct, req.PostingDate, req.PostingDate, docNo, req.Amount, desc, SourceCode: "FA", SystemCreated: true),
                    new PostingLineInput(20, req.OffsetAccountId, req.PostingDate, req.PostingDate, docNo, -req.Amount, desc, SourceCode: "FA", SystemCreated: false)
                ], ct);
                txNo = posted.TransactionNo;
            }

            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
            var entry = new FaLedgerEntry
            {
                EntryNo = entryNo,
                TransactionNo = txNo,
                FixedAssetId = asset.Id,
                BookCode = bookCode,
                PostingDate = req.PostingDate,
                DocumentDate = req.PostingDate,
                DocumentNo = docNo,
                PostingType = FaPostingType.Maintenance,
                Amount = req.Amount,
                Description = desc,
                CreatedBy = caller.Email
            };
            db.FaLedgerEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    public Task<PostedBatchResult?> DisposeAsync(CallerContext caller, DisposeAssetRequest req, CancellationToken ct = default)
    {
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
            if (setup.Disposed)
                throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");

            var entries = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == asset.Id && x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct);
            var values = FaDepreciationEngine.ComputeBookValues(entries);
            var cost = values.GrossCost;
            var accumDepr = values.TotalAccumReduction;
            var nbv = values.NetBookValue;
            var gainLoss = req.ProceedsAmount - nbv;

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var pg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == setup.PostingGroupCode, ct);
            var glGainLossAcct = ResolveDisposalGainLossAccount(pg, gainLoss);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-DSP", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = $"Dispose {asset.AssetNo}";

            PostedBatchResult? posted = null;
            if (book.IntegrationWithGl)
            {
                var lines = new List<PostingLineInput>
                {
                    new(10, pg.AcqCostAccOnDisposalId ?? pg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, -cost, desc, SourceCode: "FA", SystemCreated: true)
                };
                if (accumDepr != 0m)
                    lines.Add(new(20, pg.AccumDeprAccOnDisposalId ?? pg.AccumDeprAccountId, req.PostingDate, req.PostingDate, docNo, accumDepr, desc, SourceCode: "FA", SystemCreated: true));
                if (req.ProceedsAmount != 0m)
                    lines.Add(new(30, req.ProceedsOffsetAccountId, req.PostingDate, req.PostingDate, docNo, req.ProceedsAmount, desc, SourceCode: "FA", SystemCreated: false));
                if (gainLoss != 0m)
                    lines.Add(new(40, glGainLossAcct, req.PostingDate, req.PostingDate, docNo, -gainLoss, desc, SourceCode: "FA", SystemCreated: true));

                posted = await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
            }

            var seq = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 2, ct);
            db.FaLedgerEntries.AddRange(
                new FaLedgerEntry
                {
                    EntryNo = seq, TransactionNo = posted?.TransactionNo, FixedAssetId = asset.Id, BookCode = bookCode,
                    PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                    PostingType = FaPostingType.DisposalProceeds, Amount = -req.ProceedsAmount, Description = desc, CreatedBy = caller.Email
                },
                new FaLedgerEntry
                {
                    EntryNo = seq + 1, TransactionNo = posted?.TransactionNo, FixedAssetId = asset.Id, BookCode = bookCode,
                    PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                    PostingType = FaPostingType.GainLoss, Amount = gainLoss, Description = desc, CreatedBy = caller.Email
                });

            setup.Disposed = true;
            setup.DisposalDate = req.PostingDate;
            asset.Status = FaStatus.Disposed;
            asset.Version++;
            await db.SaveChangesAsync(ct);
            return posted;
        }, ct);
    }

    public Task<PostedBatchResult?> PartialDisposeAsync(CallerContext caller, PartialDisposeAssetRequest req, CancellationToken ct = default)
    {
        if (req.DisposalPct <= 0m || req.DisposalPct >= 100m)
            throw new ValidationDomainException("Partial disposal percentage must be strictly between 0 and 100.");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.FixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
            if (setup.Disposed)
                throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");

            var entries = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == asset.Id && x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct);
            var values = FaDepreciationEngine.ComputeBookValues(entries);
            if (values.GrossCost <= 0m)
                throw new ValidationDomainException($"Asset '{asset.AssetNo}' has no acquisition cost to dispose.");

            var ratio = req.DisposalPct / 100m;
            var costPart = Math.Round(values.GrossCost * ratio, 2, MidpointRounding.ToEven);
            var accumPart = Math.Round(values.TotalAccumReduction * ratio, 2, MidpointRounding.ToEven);
            var nbvPart = costPart - accumPart;
            var gainLoss = req.ProceedsAmount - nbvPart;

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var pg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == setup.PostingGroupCode, ct);
            var glGainLossAcct = ResolveDisposalGainLossAccount(pg, gainLoss);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-PDSP", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = $"Partial dispose {asset.AssetNo} ({req.DisposalPct:0.##}%)";

            PostedBatchResult? posted = null;
            if (book.IntegrationWithGl)
            {
                var lines = new List<PostingLineInput>
                {
                    new(10, pg.AcqCostAccOnDisposalId ?? pg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, -costPart, desc, SourceCode: "FA", SystemCreated: true)
                };
                if (accumPart != 0m)
                    lines.Add(new(20, pg.AccumDeprAccOnDisposalId ?? pg.AccumDeprAccountId, req.PostingDate, req.PostingDate, docNo, accumPart, desc, SourceCode: "FA", SystemCreated: true));
                if (req.ProceedsAmount != 0m)
                    lines.Add(new(30, req.ProceedsOffsetAccountId, req.PostingDate, req.PostingDate, docNo, req.ProceedsAmount, desc, SourceCode: "FA", SystemCreated: false));
                if (gainLoss != 0m)
                    lines.Add(new(40, glGainLossAcct, req.PostingDate, req.PostingDate, docNo, -gainLoss, desc, SourceCode: "FA", SystemCreated: true));

                posted = await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
            }

            var entryCount = accumPart != 0m ? 4 : 3;
            var seq = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", entryCount, ct);
            var next = seq;
            db.FaLedgerEntries.Add(new FaLedgerEntry
            {
                EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = asset.Id, BookCode = bookCode,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                PostingType = FaPostingType.AcquisitionCost, Amount = -costPart, Description = desc, CreatedBy = caller.Email
            });
            if (accumPart != 0m)
            {
                db.FaLedgerEntries.Add(new FaLedgerEntry
                {
                    EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = asset.Id, BookCode = bookCode,
                    PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                    PostingType = FaPostingType.Depreciation, Amount = accumPart, Description = desc, CreatedBy = caller.Email
                });
            }
            db.FaLedgerEntries.Add(new FaLedgerEntry
            {
                EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = asset.Id, BookCode = bookCode,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                PostingType = FaPostingType.DisposalProceeds, Amount = -req.ProceedsAmount, Description = desc, CreatedBy = caller.Email
            });
            db.FaLedgerEntries.Add(new FaLedgerEntry
            {
                EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = asset.Id, BookCode = bookCode,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                PostingType = FaPostingType.GainLoss, Amount = gainLoss, Description = desc, CreatedBy = caller.Email
            });

            asset.Version++;
            await db.SaveChangesAsync(ct);
            return posted;
        }, ct);
    }

    public Task<PostedBatchResult?> ReclassifyAsync(CallerContext caller, ReclassifyAssetRequest req, CancellationToken ct = default)
    {
        if (req.SourceFixedAssetId == req.TargetFixedAssetId)
            throw new ValidationDomainException("Source and target fixed assets must be different.");
        if (req.ReclassifyPct <= 0m || req.ReclassifyPct > 100m)
            throw new ValidationDomainException("Reclassification percentage must be between 0 and 100.");
        var bookCode = Norm(req.BookCode, "Book code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await LoadRequiredFaSetupAsync(db, ct);
            var src = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.SourceFixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Source fixed asset #{req.SourceFixedAssetId} not found.");
            var dst = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == req.TargetFixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Target fixed asset #{req.TargetFixedAssetId} not found.");

            var srcSetup = src.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for source asset '{src.AssetNo}'.");
            var dstSetup = dst.Books.FirstOrDefault(x => x.BookCode == bookCode)
                ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for target asset '{dst.AssetNo}'.");
            if (srcSetup.Disposed)
                throw new ConflictDomainException($"Source asset '{src.AssetNo}' is already disposed.");
            if (dstSetup.Disposed)
                throw new ConflictDomainException($"Target asset '{dst.AssetNo}' is already disposed.");

            var srcEntries = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == src.Id && x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct);
            var values = FaDepreciationEngine.ComputeBookValues(srcEntries);
            if (values.GrossCost <= 0m)
                throw new ValidationDomainException($"Source asset '{src.AssetNo}' has no acquisition cost to reclassify.");

            var ratio = req.ReclassifyPct / 100m;
            var costMove = Math.Round(values.GrossCost * ratio, 2, MidpointRounding.ToEven);
            var accumMove = Math.Round(values.TotalAccumReduction * ratio, 2, MidpointRounding.ToEven);

            var book = await db.DepreciationBooks.AsNoTracking().FirstAsync(x => x.Code == bookCode, ct);
            var srcPg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == srcSetup.PostingGroupCode, ct);
            var dstPg = await db.FaPostingGroups.AsNoTracking().FirstAsync(x => x.Code == dstSetup.PostingGroupCode, ct);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "FA-RCL", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description)
                ? $"Reclassify {src.AssetNo} -> {dst.AssetNo} ({req.ReclassifyPct:0.##}%)"
                : req.Description.Trim();

            PostedBatchResult? posted = null;
            if (book.IntegrationWithGl && (srcPg.AcquisitionAccountId != dstPg.AcquisitionAccountId || (accumMove != 0m && srcPg.AccumDeprAccountId != dstPg.AccumDeprAccountId)))
            {
                var lines = new List<PostingLineInput>();
                int ln = 10;
                if (srcPg.AcquisitionAccountId != dstPg.AcquisitionAccountId)
                {
                    lines.Add(new(ln, dstPg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, costMove, desc, SourceCode: "FA", SystemCreated: true)); ln += 10;
                    lines.Add(new(ln, srcPg.AcquisitionAccountId, req.PostingDate, req.PostingDate, docNo, -costMove, desc, SourceCode: "FA", SystemCreated: true)); ln += 10;
                }
                if (accumMove != 0m && srcPg.AccumDeprAccountId != dstPg.AccumDeprAccountId)
                {
                    lines.Add(new(ln, srcPg.AccumDeprAccountId, req.PostingDate, req.PostingDate, docNo, accumMove, desc, SourceCode: "FA", SystemCreated: true)); ln += 10;
                    lines.Add(new(ln, dstPg.AccumDeprAccountId, req.PostingDate, req.PostingDate, docNo, -accumMove, desc, SourceCode: "FA", SystemCreated: true));
                }
                if (lines.Count > 0)
                    posted = await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
            }

            var entryCount = accumMove != 0m ? 4 : 2;
            var seq = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", entryCount, ct);
            var next = seq;
            db.FaLedgerEntries.Add(new FaLedgerEntry
            {
                EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = src.Id, BookCode = bookCode,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                PostingType = FaPostingType.Reclassification, Amount = -costMove, Description = desc, CreatedBy = caller.Email
            });
            db.FaLedgerEntries.Add(new FaLedgerEntry
            {
                EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = dst.Id, BookCode = bookCode,
                PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                PostingType = FaPostingType.Reclassification, Amount = costMove, Description = desc, CreatedBy = caller.Email
            });
            if (accumMove != 0m)
            {
                db.FaLedgerEntries.Add(new FaLedgerEntry
                {
                    EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = src.Id, BookCode = bookCode,
                    PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                    PostingType = FaPostingType.Depreciation, Amount = accumMove, Description = desc, CreatedBy = caller.Email
                });
                db.FaLedgerEntries.Add(new FaLedgerEntry
                {
                    EntryNo = next++, TransactionNo = posted?.TransactionNo, FixedAssetId = dst.Id, BookCode = bookCode,
                    PostingDate = req.PostingDate, DocumentDate = req.PostingDate, DocumentNo = docNo,
                    PostingType = FaPostingType.Depreciation, Amount = -accumMove, Description = desc, CreatedBy = caller.Email
                });
            }

            dstSetup.DeprStartingDate ??= req.PostingDate;
            if (dst.Status == FaStatus.New) dst.Status = FaStatus.Active;
            if (req.ReclassifyPct >= 100m)
                src.Status = FaStatus.Inactive;

            src.Version++;
            dst.Version++;
            await db.SaveChangesAsync(ct);
            return posted;
        }, ct);
    }

    public Task<PostedBatchResult> ReverseTransactionAsync(CallerContext caller, ReverseFaTransactionRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var originals = await db.FaLedgerEntries
                .Where(x => x.TransactionNo == req.TransactionNo && !x.Reversed)
                .OrderBy(x => x.EntryNo)
                .ToListAsync(ct);

            if (originals.Count == 0)
                throw new NotFoundDomainException($"No unreversed FA ledger entries found for transaction #{req.TransactionNo}.");

            var revResult = await GlReversalService.ReverseCoreAsync(db, caller, req.TransactionNo, req.ReversalDate, req.ReasonCode, ct);
            var revDate = req.ReversalDate ?? originals[0].PostingDate;

            var seq = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", originals.Count, ct);
            var next = seq;
            var affectedAssets = new HashSet<(int AssetId, string BookCode)>();

            foreach (var orig in originals)
            {
                orig.Reversed = true;
                orig.ReversedByTransactionNo = revResult.TransactionNo;
                affectedAssets.Add((orig.FixedAssetId, orig.BookCode));

                db.FaLedgerEntries.Add(new FaLedgerEntry
                {
                    EntryNo = next++,
                    TransactionNo = revResult.TransactionNo,
                    FixedAssetId = orig.FixedAssetId,
                    BookCode = orig.BookCode,
                    PostingDate = revDate,
                    DocumentDate = revDate,
                    DocumentNo = $"REV-{orig.DocumentNo}",
                    PostingType = orig.PostingType,
                    Amount = -orig.Amount,
                    Description = $"Reversal of {orig.DocumentNo}",
                    Reversed = true,
                    ReversedByTransactionNo = orig.TransactionNo,
                    CreatedBy = caller.Email
                });
            }

            await db.SaveChangesAsync(ct);

            // Recompute asset status, Disposed flag, and LastDepreciationDate from remaining unreversed entries.
            foreach (var (assetId, bookCode) in affectedAssets)
            {
                var asset = await db.FixedAssets.Include(x => x.Books).FirstAsync(x => x.Id == assetId, ct);
                var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode);
                if (setup == null) continue;

                var remaining = await db.FaLedgerEntries.AsNoTracking()
                    .Where(x => x.FixedAssetId == assetId && x.BookCode == bookCode && !x.Reversed)
                    .ToListAsync(ct);

                var stillDisposed = remaining.Any(x => x.PostingType is FaPostingType.DisposalProceeds or FaPostingType.GainLoss);
                setup.Disposed = stillDisposed;
                if (!stillDisposed) setup.DisposalDate = null;

                setup.LastDepreciationDate = remaining
                    .Where(x => x.PostingType == FaPostingType.Depreciation && x.Amount < 0m)
                    .Select(x => (DateOnly?)x.PostingDate)
                    .Max();

                var vals = FaDepreciationEngine.ComputeBookValues(remaining);
                if (stillDisposed)
                    asset.Status = FaStatus.Disposed;
                else if (vals.GrossCost <= 0m)
                    asset.Status = FaStatus.New;
                else if (vals.NetBookValue <= setup.SalvageValue)
                    asset.Status = FaStatus.FullyDepreciated;
                else
                    asset.Status = FaStatus.Active;

                asset.Version++;
            }

            await db.SaveChangesAsync(ct);
            return revResult;
        }, ct);
    }

    // =========================================================================
    // Phase A3: Insurance Policies & Coverage Check
    // =========================================================================

    public Task<List<FaInsurancePolicy>> ListInsurancePoliciesAsync(CallerContext caller, int? fixedAssetId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.FaInsurancePolicies.AsNoTracking().AsQueryable();
            if (fixedAssetId.HasValue) q = q.Where(x => x.FixedAssetId == fixedAssetId.Value);
            return q.OrderBy(x => x.PolicyNo).ToListAsync(ct);
        }, ct);

    public Task<FaInsurancePolicy> UpsertInsurancePolicyAsync(CallerContext caller, UpsertFaInsurancePolicyRequest req, CancellationToken ct = default)
    {
        var policyNo = Norm(req.PolicyNo, "Policy No.");
        if (req.CoverageAmount < 0m || req.AnnualPremium < 0m)
            throw new ValidationDomainException("Coverage amount and annual premium cannot be negative.");
        if (req.ExpiryDate < req.EffectiveDate)
            throw new ValidationDomainException("Expiry date cannot be earlier than effective date.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var exists = await db.FixedAssets.AsNoTracking().AnyAsync(x => x.Id == req.FixedAssetId, ct);
            if (!exists)
                throw new NotFoundDomainException($"Fixed asset #{req.FixedAssetId} not found.");

            var row = await db.FaInsurancePolicies.FirstOrDefaultAsync(x => x.PolicyNo == policyNo, ct);
            if (row == null)
            {
                row = new FaInsurancePolicy { PolicyNo = policyNo };
                db.FaInsurancePolicies.Add(row);
            }
            row.FixedAssetId = req.FixedAssetId;
            row.Insurer = req.Insurer.Trim();
            row.CoverageAmount = req.CoverageAmount;
            row.AnnualPremium = req.AnnualPremium;
            row.EffectiveDate = req.EffectiveDate;
            row.ExpiryDate = req.ExpiryDate;
            row.Active = req.Active;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<FaInsuranceCoverageResult> CheckInsuranceCoverageAsync(
        CallerContext caller,
        int fixedAssetId,
        string bookCode = "COMPANY",
        DateOnly? asOfDate = null,
        CancellationToken ct = default)
    {
        var bk = Norm(bookCode, "Book code");
        var checkDate = asOfDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var asset = await db.FixedAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fixedAssetId, ct)
                ?? throw new NotFoundDomainException($"Fixed asset #{fixedAssetId} not found.");
            var entries = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == fixedAssetId && x.BookCode == bk && !x.Reversed)
                .ToListAsync(ct);
            var nbv = FaDepreciationEngine.ComputeBookValues(entries).NetBookValue;

            var activePolicies = await db.FaInsurancePolicies.AsNoTracking()
                .Where(x => x.FixedAssetId == fixedAssetId && x.Active && x.EffectiveDate <= checkDate && x.ExpiryDate >= checkDate)
                .ToListAsync(ct);

            var totalCoverage = activePolicies.Sum(x => x.CoverageAmount);
            var gap = Math.Max(0m, nbv - totalCoverage);
            return new FaInsuranceCoverageResult(
                asset.Id,
                asset.AssetNo,
                bk,
                checkDate,
                nbv,
                totalCoverage,
                gap,
                gap > 0m,
                activePolicies.Count);
        }, ct);
    }

    // =========================================================================
    // Internal In-Transaction Helpers (used by L4 Purchases for atomic FA acquisition & reversal)
    // =========================================================================

    internal static async Task<(FixedAsset Asset, FaDepreciationBookSetup Setup, FaPostingGroup PostingGroup, DepreciationBook Book)> ResolveAssetForPostingInTxAsync(
        BookDbContext db,
        int fixedAssetId,
        string bookCode,
        CancellationToken ct)
    {
        var bk = string.IsNullOrWhiteSpace(bookCode) ? "COMPANY" : Norm(bookCode, "Book code");
        var asset = await db.FixedAssets.Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == fixedAssetId, ct)
            ?? throw new NotFoundDomainException($"Fixed asset #{fixedAssetId} not found.");
        var setup = asset.Books.FirstOrDefault(x => x.BookCode == bk)
            ?? throw new NotFoundDomainException($"Depreciation book '{bk}' not configured for asset '{asset.AssetNo}'.");
        if (setup.Disposed)
            throw new ConflictDomainException($"Asset '{asset.AssetNo}' is already disposed.");
        var book = await db.DepreciationBooks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bk, ct)
            ?? throw new NotFoundDomainException($"Depreciation book '{bk}' not found.");
        var pg = await db.FaPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == setup.PostingGroupCode, ct)
            ?? throw new NotFoundDomainException($"FA posting group '{setup.PostingGroupCode}' not found.");
        return (asset, setup, pg, book);
    }

    internal static async Task<FaLedgerEntry> RecordAcquisitionInTxAsync(
        BookDbContext db,
        CallerContext caller,
        FixedAsset asset,
        FaDepreciationBookSetup setup,
        DateOnly postingDate,
        DateOnly documentDate,
        string docNo,
        decimal signedAmount,
        string description,
        int transactionNo,
        CancellationToken ct)
    {
        var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
        var entry = new FaLedgerEntry
        {
            EntryNo = entryNo,
            TransactionNo = transactionNo,
            FixedAssetId = asset.Id,
            BookCode = setup.BookCode,
            PostingDate = postingDate,
            DocumentDate = documentDate,
            DocumentNo = docNo,
            PostingType = FaPostingType.AcquisitionCost,
            Amount = signedAmount,
            Description = description,
            CreatedBy = caller.Email
        };
        db.FaLedgerEntries.Add(entry);

        if (signedAmount > 0m)
        {
            setup.DeprStartingDate ??= postingDate;
            if (asset.Status == FaStatus.New)
                asset.Status = FaStatus.Active;
        }
        asset.Version++;
        return entry;
    }

    internal static async Task ReverseEntriesInTxAsync(
        BookDbContext db,
        CallerContext caller,
        int originalTransactionNo,
        int reversalTransactionNo,
        DateOnly revDate,
        CancellationToken ct)
    {
        var originals = await db.FaLedgerEntries
            .Where(x => x.TransactionNo == originalTransactionNo && !x.Reversed)
            .OrderBy(x => x.EntryNo)
            .ToListAsync(ct);
        if (originals.Count == 0) return;

        var seq = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", originals.Count, ct);
        var next = seq;
        var affected = new HashSet<(int AssetId, string BookCode)>();

        foreach (var orig in originals)
        {
            orig.Reversed = true;
            orig.ReversedByTransactionNo = reversalTransactionNo;
            affected.Add((orig.FixedAssetId, orig.BookCode));

            db.FaLedgerEntries.Add(new FaLedgerEntry
            {
                EntryNo = next++,
                TransactionNo = reversalTransactionNo,
                FixedAssetId = orig.FixedAssetId,
                BookCode = orig.BookCode,
                PostingDate = revDate,
                DocumentDate = revDate,
                DocumentNo = $"REV-{orig.DocumentNo}",
                PostingType = orig.PostingType,
                Amount = -orig.Amount,
                Description = $"Reversal of {orig.DocumentNo}",
                Reversed = true,
                ReversedByTransactionNo = orig.TransactionNo,
                CreatedBy = caller.Email
            });
        }

        await db.SaveChangesAsync(ct);

        foreach (var (assetId, bookCode) in affected)
        {
            var asset = await db.FixedAssets.Include(x => x.Books).FirstAsync(x => x.Id == assetId, ct);
            var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode);
            if (setup == null) continue;

            var remaining = await db.FaLedgerEntries.AsNoTracking()
                .Where(x => x.FixedAssetId == assetId && x.BookCode == bookCode && !x.Reversed)
                .ToListAsync(ct);

            var stillDisposed = remaining.Any(x => x.PostingType is FaPostingType.DisposalProceeds or FaPostingType.GainLoss);
            setup.Disposed = stillDisposed;
            if (!stillDisposed) setup.DisposalDate = null;

            setup.LastDepreciationDate = remaining
                .Where(x => x.PostingType == FaPostingType.Depreciation && x.Amount < 0m)
                .Select(x => (DateOnly?)x.PostingDate)
                .Max();

            var vals = FaDepreciationEngine.ComputeBookValues(remaining);
            if (stillDisposed) asset.Status = FaStatus.Disposed;
            else if (vals.GrossCost <= 0m) asset.Status = FaStatus.New;
            else if (vals.NetBookValue <= setup.SalvageValue) asset.Status = FaStatus.FullyDepreciated;
            else asset.Status = FaStatus.Active;

            asset.Version++;
        }
    }
}
