using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.FixedAssets;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.FixedAssets;

// ---------- Request & Response DTOs ----------

public sealed record CreateFixedAssetReq(
    string? Code,
    string Name,
    string? ClassCode = null,
    string? SubclassCode = null,
    string? LocationCode = null,
    string? SerialNo = null,
    string? ResponsibleEmployee = null,
    bool Blocked = false,
    string? Notes = null);

public sealed record UpdateFixedAssetReq(
    string? Name = null,
    string? ClassCode = null,
    string? SubclassCode = null,
    string? LocationCode = null,
    string? SerialNo = null,
    string? ResponsibleEmployee = null,
    bool? Blocked = null,
    string? Status = null,
    string? Notes = null);

public sealed record RenameAssetCodeReq(string Code);

public sealed record AssignAssetBookReq(
    DateTime? AcquisitionDate = null,
    DateTime? DepreciationStartDate = null,
    int UsefulLifeMonths = 60,
    decimal SalvageValue = 0m,
    decimal AnnualDecliningPct = 0m,
    string? Method = null,
    string? CostAccountCode = null,
    string? AccumDepAccountCode = null,
    string? DepExpenseAccountCode = null,
    string? GainLossAccountCode = null);

public sealed record FaAcquireReq(
    DateTime PostingDate,
    decimal Amount,
    string? BookCode = null,
    string? OffsetAccountCode = null,
    string? Description = null,
    DateTime? DepreciationStartDate = null,
    int? UsefulLifeMonths = null,
    decimal? SalvageValue = null,
    decimal? AnnualDecliningPct = null,
    string? Method = null,
    string? CostAccountCode = null,
    string? AccumDepAccountCode = null,
    string? DepExpenseAccountCode = null,
    string? GainLossAccountCode = null,
    string? Dept = null,
    string? Project = null,
    string? VendorCode = null,
    List<string>? Taxes = null,
    bool AmountsIncludeTax = false,
    string? CurrencyCode = null,
    string? ExternalDocNo = null);

public sealed record FaDepCalcReq(
    DateTime PostingDate,
    string? BookCode = null,
    int? AssetId = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record FaAdjustReq(
    DateTime PostingDate,
    string EntryType,
    decimal Amount,
    string? BookCode = null,
    string? OffsetAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record FaReclassifyReq(
    int SourceAssetId,
    int TargetAssetId,
    DateTime PostingDate,
    string? BookCode = null,
    decimal? Percentage = null,
    decimal? FixedCostAmount = null,
    bool ReclassifyDepreciation = true,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record FaDisposeReq(
    DateTime DisposalDate,
    decimal Proceeds = 0m,
    string? BookCode = null,
    string? ProceedsAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null,
    string? CustomerCode = null,
    List<string>? Taxes = null,
    bool AmountsIncludeTax = false,
    string? CurrencyCode = null,
    string? ExternalDocNo = null,
    decimal DisposalPercent = 100m);

public sealed record CreateInsuranceReq(
    string PolicyNo,
    string Insurer,
    List<int> AssetIds,
    decimal CoverageAmount,
    decimal AnnualPremium,
    DateTime EffectiveDate,
    DateTime ExpiryDate,
    bool Active = true);

public sealed record FaAssetBookBalanceView(
    FaAssetBook Book,
    bool GlIntegrated,
    decimal AcquisitionCost,
    decimal AccumulatedDepreciation,
    decimal WriteDown,
    decimal Appreciation,
    decimal NetBookValue);

public sealed record FaAssetDetailView(
    FixedAsset Asset,
    IReadOnlyList<FaAssetBookBalanceView> Books);

public sealed record FaAcquireResult(
    FixedAsset Asset,
    FaAssetBook AssetBook,
    FaLedgerEntry Entry,
    string? GlDocNo);

public sealed record FaDepCalcLine(
    int AssetId,
    string AssetCode,
    string AssetName,
    string BookCode,
    DateTime FromDate,
    DateTime ToDate,
    int Days,
    DepreciationMethod Method,
    decimal OpeningBookValue,
    decimal Amount,
    decimal EndingBookValue,
    string? DepExpenseAccountCode,
    string? AccumDepAccountCode,
    int? EntryId = null);

public sealed record FaDepSkippedAsset(
    int AssetId,
    string AssetCode,
    string AssetName,
    string Reason);

public sealed record FaDepCalcResult(
    string BookCode,
    bool GlIntegrated,
    DateTime PostingDate,
    decimal TotalDepreciation,
    string? GlDocNo,
    IReadOnlyList<FaDepCalcLine> Lines,
    IReadOnlyList<FaDepSkippedAsset> Skipped);

public sealed record FaAdjustResult(
    FixedAsset Asset,
    FaLedgerEntry Entry,
    decimal NetBookValue,
    string? GlDocNo);

public sealed record FaReclassifyResult(
    int SourceAssetId,
    int TargetAssetId,
    string BookCode,
    decimal CostMoved,
    decimal AccumulatedDepreciationMoved,
    decimal WriteDownMoved,
    decimal AppreciationMoved,
    bool FullReclassification,
    string? GlDocNo,
    IReadOnlyList<FaLedgerEntry> Entries);

public sealed record FaDisposeResult(
    FixedAsset Asset,
    string BookCode,
    DateTime DisposalDate,
    decimal AcquisitionCost,
    decimal AccumulatedDepreciation,
    decimal WriteDown,
    decimal Appreciation,
    decimal NetBookValue,
    decimal Proceeds,
    decimal GainOrLoss,
    string? GlDocNo,
    FaLedgerEntry Entry,
    string? SalesInvoiceDocNo = null,
    decimal DisposalPercent = 100m);

public sealed record FaRegisterRow(
    int AssetId,
    string AssetCode,
    string AssetName,
    string ClassCode,
    string SubclassCode,
    string LocationCode,
    string BookCode,
    FaStatus Status,
    DateTime? AcquisitionDate,
    DateTime? LastDepreciatedTo,
    decimal AcquisitionCost,
    decimal AccumulatedDepreciation,
    decimal WriteDown,
    decimal Appreciation,
    decimal NetBookValue);

public sealed record FaRegisterTotals(
    decimal AcquisitionCost,
    decimal AccumulatedDepreciation,
    decimal WriteDown,
    decimal Appreciation,
    decimal NetBookValue);

public sealed record FaRegisterReport(
    int BookId,
    string BookCode,
    DateTime AsOfDate,
    int AssetCount,
    IReadOnlyList<FaRegisterRow> Rows,
    FaRegisterTotals Totals);

public sealed record FaSchedulePeriod(
    int PeriodNo,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    int Days,
    decimal OpeningBookValue,
    decimal DepreciationAmount,
    decimal AccumulatedDepreciation,
    decimal EndingBookValue);

public sealed record FaDepreciationSchedule(
    int AssetId,
    string AssetCode,
    string AssetName,
    string BookCode,
    DepreciationMethod Method,
    decimal AcquisitionCost,
    decimal SalvageValue,
    decimal CurrentAccumulatedDepreciation,
    decimal CurrentNetBookValue,
    IReadOnlyList<FaSchedulePeriod> Periods);

public sealed record FaInsurancePolicyView(
    FaInsurancePolicy Policy,
    decimal TotalCoveredBookValue,
    decimal CoverageVariance,
    bool IsUnderinsured,
    bool IsCurrentlyActive);

// ---------- Application Service ----------

/// Multi-book Fixed Assets application service: cards, depreciation books (COMPANY/TAX),
/// 30/360 & pure-Decimal depreciation engine (StraightLine, DB1, DB2), write-down/appreciation,
/// reclassification, disposal, insurance coverage, register & schedule reports, and G/L posting bridge.
/// Every method goes through BookCommandExecutor (permissions, this book's lock, saving, audit); what is returned is a copy.
public sealed class FixedAssetService(
    IFixedAssetStore store,
    BookCommandExecutor exec)
{
    public const string DefaultCompanyBookCode = "COMPANY";
    public const string DefaultTaxBookCode = "TAX";

    readonly object _opLock = new();

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes fixed asset cards, depreciation book settings or insurance policies only; nothing is posted")));
    static ApprovalRequirement FaPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Fixed asset acquisition, depreciation, adjustment, reclassification and disposal vouchers keep the original no-approval behavior")));

    // ---------- Book Definitions (Lazy Defaults) ----------

    void EnsureDefaultBooks(GlBook gl, int bookId)
    {
        var precision = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);

        if (store.FindBookDefinition(bookId, DefaultCompanyBookCode) == null)
        {
            store.UpsertBookDefinition(new FaBookDefinition
            {
                BookId = bookId,
                Code = DefaultCompanyBookCode,
                Name = L.T("Company depreciation book (COMPANY)"),
                GlIntegrated = true,
                DefaultMethod = DepreciationMethod.StraightLine,
                RoundingPrecision = precision
            });
        }

        if (store.FindBookDefinition(bookId, DefaultTaxBookCode) == null)
        {
            store.UpsertBookDefinition(new FaBookDefinition
            {
                BookId = bookId,
                Code = DefaultTaxBookCode,
                Name = L.T("Tax depreciation book (TAX)"),
                GlIntegrated = false,
                DefaultMethod = DepreciationMethod.StraightLine,
                RoundingPrecision = precision
            });
        }
    }

    FaBookDefinition ResolveBookDefinition(GlBook gl, int bookId, string? bookCode)
    {
        EnsureDefaultBooks(gl, bookId);
        var code = NormalizeBookCode(bookCode);
        return store.FindBookDefinition(bookId, code)
            ?? throw new NotFoundDomainException(L.T("Depreciation book does not exist: {0} (default books: COMPANY / TAX)", code));
    }

    // ---------- Asset Master CRUD ----------

    public IReadOnlyList<FixedAsset> ListAssets(
        Caller caller,
        string? status = null,
        string? classCode = null,
        string? locationCode = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);
        IEnumerable<FixedAsset> q = store.ListAssets(bookId);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var parsed = ParseStatus(status);
            q = q.Where(a => a.Status == parsed);
        }
        if (!string.IsNullOrWhiteSpace(classCode))
        {
            var cls = classCode.Trim();
            q = q.Where(a => a.ClassCode.Equals(cls, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(locationCode))
        {
            var loc = locationCode.Trim();
            q = q.Where(a => a.LocationCode.Equals(loc, StringComparison.OrdinalIgnoreCase));
        }
        return Snapshot.CopyAll(q);
    });

    public FaAssetDetailView GetAssetDetail(Caller caller, int assetId) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);
        var asset = store.FindAssetById(bookId, assetId)
            ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
        var defs = store.ListBookDefinitions(bookId).ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);
        var assetBooks = store.ListAssetBooks(bookId, assetId: assetId);
        var entries = store.ListLedgerEntries(bookId, assetId: assetId);

        var views = assetBooks.Select(ab =>
        {
            var bal = ComputeBalances(entries.Where(e => e.BookCode.Equals(ab.BookCode, StringComparison.OrdinalIgnoreCase)), asset.Status == FaStatus.Disposed);
            var glInt = defs.TryGetValue(ab.BookCode, out var def) && def.GlIntegrated;
            return new FaAssetBookBalanceView(
                ab,
                glInt,
                bal.AcquisitionCost,
                bal.AccumulatedDepreciation,
                bal.WriteDown,
                bal.Appreciation,
                bal.NetBookValue);
        }).ToList();

        return Snapshot.Copy(new FaAssetDetailView(asset, views));
    });

    public FixedAsset CreateAsset(Caller caller, CreateFixedAssetReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.FaCreated, gl =>
    {
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);

        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Fixed asset name"));
        FixedAsset created;
        lock (_opLock)
        {
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextAssetCode(bookId)
                : NormalizeCode(req.Code, L.T("Fixed asset no."));

            if (store.AssetCodeExists(bookId, code))
                throw new ConflictDomainException(L.T("Fixed asset no. already exists: {0}", code));

            created = store.AddAsset(new FixedAsset
            {
                BookId = bookId,
                Code = code,
                Name = name,
                ClassCode = req.ClassCode?.Trim().ToUpperInvariant() ?? "",
                SubclassCode = req.SubclassCode?.Trim().ToUpperInvariant() ?? "",
                LocationCode = req.LocationCode?.Trim().ToUpperInvariant() ?? "",
                SerialNo = req.SerialNo?.Trim() ?? "",
                ResponsibleEmployee = req.ResponsibleEmployee?.Trim() ?? "",
                Status = FaStatus.Draft,
                Blocked = req.Blocked,
                Notes = req.Notes?.Trim() ?? "",
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        return Snapshot.Copy(created);
    }, r => r.Code);

    public FixedAsset UpdateAsset(Caller caller, int assetId, UpdateFixedAssetReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.FaUpdated, gl =>
    {
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);

        FixedAsset saved;
        lock (_opLock)
        {
            var asset = store.FindAssetById(bookId, assetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));

            if (req.Name != null) asset.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Fixed asset name"));
            if (req.ClassCode != null) asset.ClassCode = req.ClassCode.Trim().ToUpperInvariant();
            if (req.SubclassCode != null) asset.SubclassCode = req.SubclassCode.Trim().ToUpperInvariant();
            if (req.LocationCode != null) asset.LocationCode = req.LocationCode.Trim().ToUpperInvariant();
            if (req.SerialNo != null) asset.SerialNo = req.SerialNo.Trim();
            if (req.ResponsibleEmployee != null) asset.ResponsibleEmployee = req.ResponsibleEmployee.Trim();
            if (req.Blocked is bool blk) asset.Blocked = blk;
            if (req.Notes != null) asset.Notes = req.Notes.Trim();
            if (req.Status != null)
            {
                var next = ParseStatus(req.Status);
                if (asset.Status == FaStatus.Disposed && next != FaStatus.Disposed)
                    throw new ArgumentException(L.T("The status of a disposed fixed asset cannot be changed directly"));
                if (next == FaStatus.Disposed && asset.Status != FaStatus.Disposed)
                    throw new ArgumentException(L.T("Dispose of the asset through the asset disposal interface; the status cannot be set to Disposed directly"));
                asset.Status = next;
            }

            saved = store.UpdateAsset(asset);
        }

        return Snapshot.Copy(saved);
    }, r => r.Code);

    /// Safely renames the user-facing business Code while preserving the immutable system Id and all ledger history.
    public FixedAsset RenameAssetCode(Caller caller, int assetId, string newCode) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.FaRenamed, gl =>
    {
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);

        var code = NormalizeCode(newCode, L.T("Fixed asset no."));
        FixedAsset renamed;
        string oldCode;
        lock (_opLock)
        {
            var existing = store.FindAssetById(bookId, assetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
            oldCode = existing.Code;
            renamed = store.RenameAssetCode(bookId, assetId, code);
        }

        return (Asset: Snapshot.Copy(renamed), OldCode: oldCode);
    }, r => $"{r.OldCode} → {r.Asset.Code}").Asset;

    public FaAssetBook AssignDepreciationBook(Caller caller, int assetId, string depBookCode, AssignAssetBookReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.FaBookAssigned, gl =>
    {
        var bookId = caller.BookId;
        var bookDef = ResolveBookDefinition(gl, bookId, depBookCode);
        // Multiple depreciation books off: only the company book.
        if (!bookDef.Code.Equals(DefaultCompanyBookCode, StringComparison.OrdinalIgnoreCase))
            gl.M.RequireModuleFeature(ModuleFeature.MultiDepBooks, L.T("Only the company depreciation book {0} can be used, not {1}", DefaultCompanyBookCode, bookDef.Code));

        FaAssetBook saved;
        string assetCode;
        lock (_opLock)
        {
            var asset = store.FindAssetById(bookId, assetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
            assetCode = asset.Code;

            var existing = store.FindAssetBook(assetId, bookDef.Code);
            var method = string.IsNullOrWhiteSpace(req.Method)
                ? existing?.Method ?? bookDef.DefaultMethod
                : ParseMethod(req.Method);

            if (RequiresUsefulLife(method) && req.UsefulLifeMonths <= 0)
                throw new ArgumentException(L.T("The useful life (UsefulLifeMonths) for straight-line and declining-balance-to-straight-line depreciation must be greater than 0"));
            if (req.UsefulLifeMonths < 0)
                throw new ArgumentException(L.T("The useful life (UsefulLifeMonths) cannot be negative"));
            if (req.SalvageValue < 0m)
                throw new ArgumentException(L.T("The salvage value (SalvageValue) cannot be negative"));

            var annualPct = req.AnnualDecliningPct;
            if (UsesDecliningRate(method))
            {
                if (annualPct <= 0m && req.UsefulLifeMonths > 0)
                    annualPct = Round(Math.Min(100m, 200m * 12m / req.UsefulLifeMonths), 4);
                if (annualPct <= 0m || annualPct > 100m)
                    throw new ArgumentException(L.T("The annual declining-balance rate (AnnualDecliningPct) must be in (0, 100]"));
            }

            var costAcc = ResolveCostAccount(gl, req.CostAccountCode ?? existing?.CostAccountCode, bookDef.GlIntegrated);
            var accumAcc = ResolveAccumDepAccount(gl, req.AccumDepAccountCode ?? existing?.AccumDepAccountCode, bookDef.GlIntegrated);
            var depExpAcc = ResolveDepExpenseAccount(gl, req.DepExpenseAccountCode ?? existing?.DepExpenseAccountCode, bookDef.GlIntegrated);
            var gainLossAcc = ResolveGainLossAccount(gl, req.GainLossAccountCode ?? existing?.GainLossAccountCode, bookDef.GlIntegrated);

            var startDate = (req.DepreciationStartDate ?? req.AcquisitionDate ?? existing?.DepreciationStartDate ?? exec.TodayInBook(bookId)).Date;
            var ab = new FaAssetBook
            {
                AssetId = assetId,
                BookCode = bookDef.Code,
                AcquisitionDate = req.AcquisitionDate?.Date ?? existing?.AcquisitionDate,
                DepreciationStartDate = startDate,
                UsefulLifeMonths = req.UsefulLifeMonths,
                SalvageValue = Round(req.SalvageValue, bookDef.RoundingPrecision),
                AnnualDecliningPct = annualPct,
                Method = method,
                CostAccountCode = costAcc,
                AccumDepAccountCode = accumAcc,
                DepExpenseAccountCode = depExpAcc,
                GainLossAccountCode = gainLossAcc,
                LastDepreciatedTo = existing?.LastDepreciatedTo,
                DisposedPct = existing?.DisposedPct ?? 0m
            };

            saved = store.UpsertAssetBook(ab);
        }

        return (Book: Snapshot.Copy(saved), AssetCode: assetCode);
    }, r => $"{r.AssetCode}:{r.Book.BookCode}").Book;

    // ---------- Acquisition ----------

    public FaAcquireResult PostAcquisition(Caller caller, int assetId, FaAcquireReq req) =>
        exec.Write(caller, Permissions.GlPost, FaPosting, AuditAction.FaAcquired, gl =>
    {
        var bookId = caller.BookId;
        var bookDef = ResolveBookDefinition(gl, bookId, req.BookCode);
        if (req.Amount <= 0m)
            throw new ArgumentException(L.T("The acquisition cost (Amount) must be greater than 0"));

        var amount = Round(req.Amount, bookDef.RoundingPrecision);
        if (amount <= 0m)
            throw new ArgumentException(L.T("The acquisition cost after rounding must be greater than 0"));

        var postingDate = req.PostingDate.Date;

        lock (_opLock)
        {
            var asset = store.FindAssetById(bookId, assetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
            EnsureAssetOperable(asset);

            var assetBook = store.FindAssetBook(assetId, bookDef.Code);

            {
                string costAcc;
                if (assetBook == null)
                {
                    var method = string.IsNullOrWhiteSpace(req.Method)
                        ? bookDef.DefaultMethod
                        : ParseMethod(req.Method);
                    var life = req.UsefulLifeMonths ?? 60;
                    if (RequiresUsefulLife(method) && life <= 0)
                        throw new ArgumentException(L.T("The useful life (UsefulLifeMonths) for straight-line and declining-balance-to-straight-line depreciation must be greater than 0"));
                    var salvage = Round(req.SalvageValue ?? 0m, bookDef.RoundingPrecision);
                    if (salvage < 0m) throw new ArgumentException(L.T("The salvage value cannot be negative"));
                    var pct = req.AnnualDecliningPct ?? 0m;
                    if (UsesDecliningRate(method))
                    {
                        if (pct <= 0m && life > 0) pct = Round(Math.Min(100m, 200m * 12m / life), 4);
                        if (pct <= 0m || pct > 100m)
                            throw new ArgumentException(L.T("The annual declining-balance rate must be in (0, 100]"));
                    }

                    costAcc = ResolveCostAccount(gl, req.CostAccountCode, bookDef.GlIntegrated);
                    var accumAcc = ResolveAccumDepAccount(gl, req.AccumDepAccountCode, bookDef.GlIntegrated);
                    var depExpAcc = ResolveDepExpenseAccount(gl, req.DepExpenseAccountCode, bookDef.GlIntegrated);
                    var gainLossAcc = ResolveGainLossAccount(gl, req.GainLossAccountCode, bookDef.GlIntegrated);

                    assetBook = new FaAssetBook
                    {
                        AssetId = assetId,
                        BookCode = bookDef.Code,
                        AcquisitionDate = postingDate,
                        DepreciationStartDate = (req.DepreciationStartDate ?? postingDate).Date,
                        UsefulLifeMonths = life,
                        SalvageValue = salvage,
                        AnnualDecliningPct = pct,
                        Method = method,
                        CostAccountCode = costAcc,
                        AccumDepAccountCode = accumAcc,
                        DepExpenseAccountCode = depExpAcc,
                        GainLossAccountCode = gainLossAcc
                    };
                }
                else
                {
                    costAcc = ResolveCostAccount(gl, req.CostAccountCode ?? assetBook.CostAccountCode, bookDef.GlIntegrated);
                    assetBook.CostAccountCode = costAcc;
                    assetBook.AcquisitionDate ??= postingDate;
                    if (assetBook.DepreciationStartDate == default)
                        assetBook.DepreciationStartDate = (req.DepreciationStartDate ?? postingDate).Date;
                }

                var existingEntries = store.ListLedgerEntries(bookId, assetId: assetId, bookCode: bookDef.Code);
                var existingBal = ComputeBalances(existingEntries, false);

                var memo = string.IsNullOrWhiteSpace(req.Description)
                    ? L.T("Fixed asset acquisition: {0} {1} ({2})", asset.Code, asset.Name, bookDef.Code)
                    : req.Description.Trim();

                var hasVendor = !string.IsNullOrWhiteSpace(req.VendorCode);
                Contact? vendor = hasVendor ? ResolveContact(gl, req.VendorCode!, requireVendor: true) : null;

                decimal capitalizedAmount = amount;
                string? glDocNo = null;
                if (bookDef.GlIntegrated)
                {
                    ValidatePostingAccount(gl, costAcc, L.T("Fixed asset cost"));
                    if (vendor != null)
                    {
                        ValidateNonFullTax(gl, req.Taxes);
                        (capitalizedAmount, glDocNo) = gl.Atomic(() =>
                        {
                            var billDoc = gl.PostBill(new BillReq(
                                "vendor",
                                vendor.Name,
                                postingDate,
                                [new BillLineReq(costAcc, req.Amount, req.Taxes, memo, req.Dept, req.Project)],
                                AmountsIncludeTax: req.AmountsIncludeTax,
                                CurrencyCode: req.CurrencyCode,
                                ExternalDocNo: req.ExternalDocNo,
                                Description: memo,
                                Dept: req.Dept,
                                Project: req.Project));
                            var costAccId = gl.M.AccByCode(costAcc);
                            var postedCost = gl.Entries.OfDoc(billDoc.Id)
                                .Where(e => e.AccountId == costAccId)
                                .Sum(e => e.Debit - e.Credit);
                            if (postedCost <= 0m)
                                throw new ArgumentException(L.T("Vendor purchase invoice {0} did not post an effective debit amount to the fixed asset cost account {1}", billDoc.No, costAcc));
                            if (assetBook.SalvageValue > existingBal.AcquisitionCost + postedCost)
                                throw new ArgumentException(L.T("The salvage value {0} cannot exceed the asset cost {1}", assetBook.SalvageValue, existingBal.AcquisitionCost + postedCost));
                            return (postedCost, billDoc.No);
                        });
                    }
                    else
                    {
                        if (assetBook.SalvageValue > existingBal.AcquisitionCost + capitalizedAmount)
                            throw new ArgumentException(L.T("The salvage value {0} cannot exceed the asset cost {1}", assetBook.SalvageValue, existingBal.AcquisitionCost + capitalizedAmount));
                        var offsetAcc = ResolveOffsetAccount(gl, req.OffsetAccountCode, L.T("Acquisition offset account"), "1002", "2202", "2241");
                        var doc = PostGlVoucher(gl, postingDate,
                        [
                            JLine(costAcc, capitalizedAmount, 0m, memo, req.Dept, req.Project),
                            JLine(offsetAcc, 0m, capitalizedAmount, memo, req.Dept, req.Project)
                        ], req.Dept, req.Project);
                        glDocNo = doc.No;
                    }
                }
                else
                {
                    if (assetBook.SalvageValue > existingBal.AcquisitionCost + capitalizedAmount)
                        throw new ArgumentException(L.T("The salvage value {0} cannot exceed the asset cost {1}", assetBook.SalvageValue, existingBal.AcquisitionCost + capitalizedAmount));
                }

                var savedBook = store.UpsertAssetBook(assetBook);
                if (asset.Status is FaStatus.Draft or FaStatus.Inactive)
                {
                    asset.Status = FaStatus.Active;
                    asset = store.UpdateAsset(asset);
                }

                var entry = store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = assetId,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.AcquisitionCost,
                    Amount = capitalizedAmount,
                    GlDocNo = glDocNo,
                    Description = memo,
                    Reversed = false
                });

                return Snapshot.Copy(new FaAcquireResult(asset, savedBook, entry, glDocNo));
            }
        }
    }, r => $"{r.Asset.Code}:{r.AssetBook.BookCode} → {r.GlDocNo ?? L.T("No voucher")}");

    // ---------- Depreciation Preview & Posting ----------

    public FaDepCalcResult CalculateDepreciation(Caller caller, FaDepCalcReq req) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(CalculateDepreciation(gl, caller.BookId, req)));

    /// For the background task "depreciation preview": keeps the permissions from when it was queued (reads the book), read-only and no writes.
    public FaDepCalcResult CalculateDepreciationForJob(int actorUserId, int bookId, FaDepCalcReq req) =>
        exec.Read(actorUserId, bookId, Permissions.BooksRead, gl => Snapshot.Copy(CalculateDepreciation(gl, bookId, req)));

    FaDepCalcResult CalculateDepreciation(GlBook gl, int bookId, FaDepCalcReq req)
    {
        var bookDef = ResolveBookDefinition(gl, bookId, req.BookCode);
        var plan = BuildDepreciationPlan(bookId, bookDef, req);
        return new FaDepCalcResult(
            bookDef.Code,
            bookDef.GlIntegrated,
            req.PostingDate.Date,
            plan.Lines.Sum(l => l.Amount),
            null,
            plan.Lines,
            plan.Skipped);
    }

    public FaDepCalcResult PostDepreciation(Caller caller, FaDepCalcReq req) =>
        exec.Write(caller, Permissions.GlPost, FaPosting, AuditAction.FaDepreciationPosted, gl =>
    {
        var bookId = caller.BookId;
        var bookDef = ResolveBookDefinition(gl, bookId, req.BookCode);
        var postingDate = req.PostingDate.Date;

        lock (_opLock)
        {
            var plan = BuildDepreciationPlan(bookId, bookDef, req);
            if (plan.Lines.Count == 0)
            {
                return new FaDepCalcResult(
                    bookDef.Code,
                    bookDef.GlIntegrated,
                    postingDate,
                    0m,
                    null,
                    [],
                    plan.Skipped);
            }

            string? glDocNo = null;
            if (bookDef.GlIntegrated)
            {
                {
                    var glLines = new List<LineReq>(plan.Lines.Count * 2);
                    foreach (var item in plan.Lines)
                    {
                        var expAcc = ResolveDepExpenseAccount(gl, item.DepExpenseAccountCode, glRequired: true);
                        var accumAcc = ResolveAccumDepAccount(gl, item.AccumDepAccountCode, glRequired: true);
                        var lineMemo = string.IsNullOrWhiteSpace(req.Description)
                            ? L.T("Depreciation: {0} {1} ({2} {3:yyyy-MM-dd}~{4:yyyy-MM-dd})", item.AssetCode, item.AssetName, bookDef.Code, item.FromDate, item.ToDate)
                            : $"{req.Description.Trim()} · {item.AssetCode}";

                        glLines.Add(JLine(expAcc, item.Amount, 0m, lineMemo, req.Dept, req.Project));
                        glLines.Add(JLine(accumAcc, 0m, item.Amount, lineMemo, req.Dept, req.Project));
                    }

                    var doc = PostGlVoucher(gl, postingDate, glLines, req.Dept, req.Project);
                    glDocNo = doc.No;
                }
            }

            var postedLines = new List<FaDepCalcLine>(plan.Lines.Count);
            foreach (var item in plan.Lines)
            {
                var ab = store.FindAssetBook(item.AssetId, bookDef.Code);
                if (ab != null)
                {
                    ab.LastDepreciatedTo = postingDate;
                    store.UpsertAssetBook(ab);
                }

                var memo = string.IsNullOrWhiteSpace(req.Description)
                    ? L.T("Depreciation: {0} ({1} {2:yyyy-MM-dd}~{3:yyyy-MM-dd}, {4} days)", item.AssetCode, bookDef.Code, item.FromDate, item.ToDate, item.Days)
                    : $"{req.Description.Trim()} · {item.AssetCode}";

                var entry = store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = item.AssetId,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Depreciation,
                    Amount = item.Amount,
                    GlDocNo = glDocNo,
                    Description = memo,
                    Reversed = false
                });

                postedLines.Add(item with { EntryId = entry.Id });
            }

            var total = postedLines.Sum(l => l.Amount);

            return Snapshot.Copy(new FaDepCalcResult(
                bookDef.Code,
                bookDef.GlIntegrated,
                postingDate,
                total,
                glDocNo,
                postedLines,
                plan.Skipped));
        }
    }, r => L.T("{0} {1} items → {2}", r.BookCode, r.Lines.Count, r.GlDocNo ?? L.T("No voucher")));

    // ---------- Write-Down / Appreciation / Maintenance Adjustment ----------

    public FaAdjustResult PostWriteDownOrAppreciation(Caller caller, int assetId, FaAdjustReq req) =>
        exec.Write(caller, Permissions.GlPost, FaPosting, AuditAction.FaAdjusted, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.WriteDown);
        var bookId = caller.BookId;

        var bookDef = ResolveBookDefinition(gl, bookId, req.BookCode);
        var entryType = ParseAdjustmentType(req.EntryType);
        if (req.Amount <= 0m)
            throw new ArgumentException(L.T("The adjustment amount (Amount) must be greater than 0"));

        var amount = Round(req.Amount, bookDef.RoundingPrecision);
        if (amount <= 0m)
            throw new ArgumentException(L.T("The adjustment amount after rounding must be greater than 0"));

        var postingDate = req.PostingDate.Date;

        lock (_opLock)
        {
            var asset = store.FindAssetById(bookId, assetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
            EnsureAssetOperable(asset);

            var assetBook = store.FindAssetBook(assetId, bookDef.Code)
                ?? throw new ArgumentException(L.T("Fixed asset {0} has no depreciation book {1} set up yet", asset.Code, bookDef.Code));

            var entries = store.ListLedgerEntries(bookId, assetId: assetId, bookCode: bookDef.Code);
            var bal = ComputeBalances(entries, false);
            if (bal.AcquisitionCost <= 0m)
                throw new ArgumentException(L.T("Fixed asset {0} has not been acquired in book {1}", asset.Code, bookDef.Code));

            decimal nextNbv;
            if (entryType == FaEntryType.WriteDown)
            {
                nextNbv = bal.NetBookValue - amount;
                if (nextNbv < 0m)
                    throw new ArgumentException(L.T("The impairment amount {0:N2} exceeds the current net book value {1:N2}", amount, bal.NetBookValue));
            }
            else if (entryType == FaEntryType.Appreciation)
            {
                nextNbv = bal.NetBookValue + amount;
            }
            else
            {
                nextNbv = bal.NetBookValue;
            }

            var memo = string.IsNullOrWhiteSpace(req.Description)
                ? L.T("{0}: {1} {2} ({3})", AdjustmentLabel(entryType), asset.Code, asset.Name, bookDef.Code)
                : req.Description.Trim();

            string? glDocNo = null;
            if (bookDef.GlIntegrated)
            {
                {
                    List<LineReq> glLines;
                    if (entryType == FaEntryType.WriteDown)
                    {
                        var expenseAcc = ResolveOffsetAccount(gl, req.OffsetAccountCode, L.T("Impairment loss account"), "6711", assetBook.DepExpenseAccountCode, "6602");
                        var contraAcc = ResolveAccumDepAccount(gl, assetBook.AccumDepAccountCode, glRequired: true);
                        glLines =
                        [
                            JLine(expenseAcc, amount, 0m, memo, req.Dept, req.Project),
                            JLine(contraAcc, 0m, amount, memo, req.Dept, req.Project)
                        ];
                    }
                    else if (entryType == FaEntryType.Appreciation)
                    {
                        var costAcc = ResolveCostAccount(gl, assetBook.CostAccountCode, glRequired: true);
                        var surplusAcc = ResolveOffsetAccount(gl, req.OffsetAccountCode, L.T("Appreciation offset account"), "6301", assetBook.GainLossAccountCode, "4104");
                        glLines =
                        [
                            JLine(costAcc, amount, 0m, memo, req.Dept, req.Project),
                            JLine(surplusAcc, 0m, amount, memo, req.Dept, req.Project)
                        ];
                    }
                    else
                    {
                        var maintExpAcc = ResolveDepExpenseAccount(gl, assetBook.DepExpenseAccountCode, glRequired: true);
                        var offsetAcc = ResolveOffsetAccount(gl, req.OffsetAccountCode, L.T("Maintenance offset account"), "1002", "2202", "2241");
                        glLines =
                        [
                            JLine(maintExpAcc, amount, 0m, memo, req.Dept, req.Project),
                            JLine(offsetAcc, 0m, amount, memo, req.Dept, req.Project)
                        ];
                    }

                    var doc = PostGlVoucher(gl, postingDate, glLines, req.Dept, req.Project);
                    glDocNo = doc.No;
                }
            }

            var entry = store.AddLedgerEntry(new FaLedgerEntry
            {
                BookId = bookId,
                AssetId = assetId,
                BookCode = bookDef.Code,
                PostingDate = postingDate,
                EntryType = entryType,
                Amount = amount,
                GlDocNo = glDocNo,
                Description = memo,
                Reversed = false
            });

            return (Result: Snapshot.Copy(new FaAdjustResult(asset, entry, nextNbv, glDocNo)), BookCode: bookDef.Code);
        }
    }, r => $"{r.Result.Asset.Code}:{r.BookCode} → {r.Result.GlDocNo ?? L.T("No voucher")}").Result;

    // ---------- Reclassification / Split ----------

    public FaReclassifyResult ReclassifyAsset(Caller caller, FaReclassifyReq req) =>
        exec.Write(caller, Permissions.GlPost, FaPosting, AuditAction.FaReclassified, gl =>
    {
        var bookId = caller.BookId;
        if (req.SourceAssetId == req.TargetAssetId)
            throw new ArgumentException(L.T("The asset transferred out and the asset transferred in cannot be the same asset"));

        var bookDef = ResolveBookDefinition(gl, bookId, req.BookCode);
        var postingDate = req.PostingDate.Date;

        lock (_opLock)
        {
            var source = store.FindAssetById(bookId, req.SourceAssetId)
                ?? throw new NotFoundDomainException(L.T("The fixed asset transferred out does not exist: #{0}", req.SourceAssetId));
            var target = store.FindAssetById(bookId, req.TargetAssetId)
                ?? throw new NotFoundDomainException(L.T("The fixed asset transferred in does not exist: #{0}", req.TargetAssetId));
            EnsureAssetOperable(source);
            EnsureAssetOperable(target);

            var sourceBook = store.FindAssetBook(source.Id, bookDef.Code)
                ?? throw new ArgumentException(L.T("Asset transferred out {0} has no depreciation book {1} set up", source.Code, bookDef.Code));

            var sourceEntries = store.ListLedgerEntries(bookId, assetId: source.Id, bookCode: bookDef.Code);
            var sourceBal = ComputeBalances(sourceEntries, false);
            if (sourceBal.AcquisitionCost <= 0m)
                throw new ArgumentException(L.T("Asset transferred out {0} has no usable cost in book {1}", source.Code, bookDef.Code));

            bool isFull;
            decimal costMoved, accumMoved, wdMoved, appMoved;
            if (req.FixedCostAmount is decimal fixedCost)
            {
                if (fixedCost <= 0m) throw new ArgumentException(L.T("The fixed amount to reclassify must be greater than 0"));
                fixedCost = Round(fixedCost, bookDef.RoundingPrecision);
                if (fixedCost > sourceBal.AcquisitionCost)
                    throw new ArgumentException(L.T("The reclassification amount {0:N2} exceeds the cost of the source asset {1:N2}", fixedCost, sourceBal.AcquisitionCost));
                isFull = fixedCost == sourceBal.AcquisitionCost;
                if (isFull)
                {
                    costMoved = sourceBal.AcquisitionCost;
                    accumMoved = req.ReclassifyDepreciation ? sourceBal.AccumulatedDepreciation : 0m;
                    wdMoved = sourceBal.WriteDown;
                    appMoved = sourceBal.Appreciation;
                }
                else
                {
                    var ratio = fixedCost / sourceBal.AcquisitionCost;
                    costMoved = fixedCost;
                    accumMoved = req.ReclassifyDepreciation ? Round(sourceBal.AccumulatedDepreciation * ratio, bookDef.RoundingPrecision) : 0m;
                    wdMoved = Round(sourceBal.WriteDown * ratio, bookDef.RoundingPrecision);
                    appMoved = Round(sourceBal.Appreciation * ratio, bookDef.RoundingPrecision);
                }
            }
            else
            {
                var pct = req.Percentage ?? 100m;
                if (pct <= 0m || pct > 100m)
                    throw new ArgumentException(L.T("The reclassification percentage must be in (0, 100]"));
                isFull = pct == 100m;
                if (isFull)
                {
                    costMoved = sourceBal.AcquisitionCost;
                    accumMoved = req.ReclassifyDepreciation ? sourceBal.AccumulatedDepreciation : 0m;
                    wdMoved = sourceBal.WriteDown;
                    appMoved = sourceBal.Appreciation;
                }
                else
                {
                    var ratio = pct / 100m;
                    costMoved = Round(sourceBal.AcquisitionCost * ratio, bookDef.RoundingPrecision);
                    accumMoved = req.ReclassifyDepreciation ? Round(sourceBal.AccumulatedDepreciation * ratio, bookDef.RoundingPrecision) : 0m;
                    wdMoved = Round(sourceBal.WriteDown * ratio, bookDef.RoundingPrecision);
                    appMoved = Round(sourceBal.Appreciation * ratio, bookDef.RoundingPrecision);
                }
            }

            if (costMoved <= 0m)
                throw new ArgumentException(L.T("The calculated reclassification cost must be greater than 0"));

            var remSourceNbv = (sourceBal.AcquisitionCost - costMoved)
                + (sourceBal.Appreciation - appMoved)
                - (sourceBal.WriteDown - wdMoved)
                - (sourceBal.AccumulatedDepreciation - accumMoved);
            if (remSourceNbv < 0m)
                throw new ArgumentException(L.T("After reclassification the net book value of the source asset would be negative ({0:N2}); transfer accumulated depreciation too or reduce the amount transferred out", remSourceNbv));

            var targetBook = store.FindAssetBook(target.Id, bookDef.Code);
            var createdTargetBook = false;
            if (targetBook == null)
            {
                targetBook = new FaAssetBook
                {
                    AssetId = target.Id,
                    BookCode = bookDef.Code,
                    AcquisitionDate = postingDate,
                    DepreciationStartDate = sourceBook.DepreciationStartDate,
                    UsefulLifeMonths = sourceBook.UsefulLifeMonths,
                    SalvageValue = 0m,
                    AnnualDecliningPct = sourceBook.AnnualDecliningPct,
                    Method = sourceBook.Method,
                    CostAccountCode = sourceBook.CostAccountCode,
                    AccumDepAccountCode = sourceBook.AccumDepAccountCode,
                    DepExpenseAccountCode = sourceBook.DepExpenseAccountCode,
                    GainLossAccountCode = sourceBook.GainLossAccountCode,
                    LastDepreciatedTo = accumMoved > 0m ? sourceBook.LastDepreciatedTo : null
                };
                createdTargetBook = true;
            }

            var memo = string.IsNullOrWhiteSpace(req.Description)
                ? L.T("Fixed asset reclassification: {0} → {1} ({2})", source.Code, target.Code, bookDef.Code)
                : req.Description.Trim();

            string? glDocNo = null;
            if (bookDef.GlIntegrated)
            {
                {
                    var srcCostAcc = ResolveCostAccount(gl, sourceBook.CostAccountCode, glRequired: true);
                    var dstCostAcc = ResolveCostAccount(gl, targetBook.CostAccountCode, glRequired: true);
                    var srcAccumAcc = ResolveAccumDepAccount(gl, sourceBook.AccumDepAccountCode, glRequired: true);
                    var dstAccumAcc = ResolveAccumDepAccount(gl, targetBook.AccumDepAccountCode, glRequired: true);

                    var glLines = new List<LineReq>();
                    var grossCostMoved = costMoved + appMoved;
                    if (grossCostMoved > 0m && !srcCostAcc.Equals(dstCostAcc, StringComparison.OrdinalIgnoreCase))
                    {
                        glLines.Add(JLine(dstCostAcc, grossCostMoved, 0m, memo, req.Dept, req.Project));
                        glLines.Add(JLine(srcCostAcc, 0m, grossCostMoved, memo, req.Dept, req.Project));
                    }

                    var contraMoved = accumMoved + wdMoved;
                    if (contraMoved > 0m && !srcAccumAcc.Equals(dstAccumAcc, StringComparison.OrdinalIgnoreCase))
                    {
                        glLines.Add(JLine(srcAccumAcc, contraMoved, 0m, memo, req.Dept, req.Project));
                        glLines.Add(JLine(dstAccumAcc, 0m, contraMoved, memo, req.Dept, req.Project));
                    }

                    if (glLines.Count > 0)
                    {
                        var doc = PostGlVoucher(gl, postingDate, glLines, req.Dept, req.Project);
                        glDocNo = doc.No;
                    }
                }
            }

            if (createdTargetBook)
            {
                store.UpsertAssetBook(targetBook);
            }
            else
            {
                targetBook.AcquisitionDate ??= postingDate;
                if (accumMoved > 0m && sourceBook.LastDepreciatedTo is DateTime srcLast &&
                    (targetBook.LastDepreciatedTo == null || srcLast > targetBook.LastDepreciatedTo))
                {
                    targetBook.LastDepreciatedTo = srcLast;
                }
                store.UpsertAssetBook(targetBook);
            }

            var addedEntries = new List<FaLedgerEntry>
            {
                store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = source.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Reclassification,
                    Amount = -costMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (cost transferred out)", memo),
                    Reversed = false
                }),
                store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = target.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Reclassification,
                    Amount = costMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (cost transferred in)", memo),
                    Reversed = false
                })
            };

            if (accumMoved > 0m)
            {
                addedEntries.Add(store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = source.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Depreciation,
                    Amount = -accumMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (accumulated depreciation transferred out)", memo),
                    Reversed = false
                }));
                addedEntries.Add(store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = target.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Depreciation,
                    Amount = accumMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (accumulated depreciation transferred in)", memo),
                    Reversed = false
                }));
            }

            if (wdMoved > 0m)
            {
                addedEntries.Add(store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = source.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.WriteDown,
                    Amount = -wdMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (impairment transferred out)", memo),
                    Reversed = false
                }));
                addedEntries.Add(store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = target.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.WriteDown,
                    Amount = wdMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (impairment transferred in)", memo),
                    Reversed = false
                }));
            }

            if (appMoved > 0m)
            {
                addedEntries.Add(store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = source.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Appreciation,
                    Amount = -appMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (appreciation transferred out)", memo),
                    Reversed = false
                }));
                addedEntries.Add(store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = target.Id,
                    BookCode = bookDef.Code,
                    PostingDate = postingDate,
                    EntryType = FaEntryType.Appreciation,
                    Amount = appMoved,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (appreciation transferred in)", memo),
                    Reversed = false
                }));
            }

            if (isFull)
            {
                source.Status = FaStatus.Inactive;
                store.UpdateAsset(source);
            }
            if (target.Status is FaStatus.Draft or FaStatus.Inactive)
            {
                target.Status = FaStatus.Active;
                store.UpdateAsset(target);
            }

            return (Result: Snapshot.Copy(new FaReclassifyResult(
                source.Id,
                target.Id,
                bookDef.Code,
                costMoved,
                accumMoved,
                wdMoved,
                appMoved,
                isFull,
                glDocNo,
                addedEntries)), Codes: $"{source.Code}->{target.Code}");
        }
    }, r => $"{r.Codes} → {r.Result.GlDocNo ?? L.T("No voucher")}").Result;

    // ---------- Disposal ----------

    public FaDisposeResult DisposeAsset(Caller caller, int assetId, FaDisposeReq req) =>
        exec.Write(caller, Permissions.GlPost, FaPosting, AuditAction.FaDisposed, gl =>
    {
        var bookId = caller.BookId;
        var bookDef = ResolveBookDefinition(gl, bookId, req.BookCode);
        if (req.Proceeds < 0m)
            throw new ArgumentException(L.T("The disposal proceeds (Proceeds) cannot be negative"));
        if (req.DisposalPercent <= 0m || req.DisposalPercent > 100m)
            throw new ArgumentException(L.T("The disposal percentage (DisposalPercent) must be in (0, 100]"));

        var precision = Math.Clamp(bookDef.RoundingPrecision, 0, 4);
        var proceeds = Round(req.Proceeds, precision);
        var disposalPct = req.DisposalPercent;
        var disposalDate = req.DisposalDate.Date;

        lock (_opLock)
        {
            var asset = store.FindAssetById(bookId, assetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
            if (asset.Status == FaStatus.Disposed)
                throw new ArgumentException(L.T("Fixed asset {0} has already been disposed of", asset.Code));
            if (asset.Blocked)
                throw new ArgumentException(L.T("Fixed asset {0} is blocked", asset.Code));

            var assetBook = store.FindAssetBook(assetId, bookDef.Code)
                ?? throw new ArgumentException(L.T("Fixed asset {0} has no depreciation book {1} set up yet", asset.Code, bookDef.Code));

            if (assetBook.DisposedPct + disposalPct > 100m)
                throw new ArgumentException(L.T("The cumulative disposal percentage exceeds 100% (already disposed {0:0.####}%, this time {1:0.####}%, remaining {2:0.####}%)", assetBook.DisposedPct, disposalPct, 100m - assetBook.DisposedPct));

            if (assetBook.LastDepreciatedTo is DateTime lastDep && disposalDate < lastDep.Date)
                throw new ArgumentException(L.T("The disposal date {0:yyyy-MM-dd} cannot be earlier than the last depreciation date {1:yyyy-MM-dd}", disposalDate, lastDep));
            if (assetBook.AcquisitionDate is DateTime acqDate && disposalDate < acqDate.Date)
                throw new ArgumentException(L.T("The disposal date {0:yyyy-MM-dd} cannot be earlier than the acquisition date {1:yyyy-MM-dd}", disposalDate, acqDate));

            var entries = store.ListLedgerEntries(bookId, assetId: assetId, bookCode: bookDef.Code);
            var bal = ComputeBalances(entries, false);
            if (bal.AcquisitionCost <= 0m)
                throw new ArgumentException(L.T("Fixed asset {0} has not been acquired in book {1}", asset.Code, bookDef.Code));

            var remainingPct = 100m - assetBook.DisposedPct;
            var isFinalDisposal = assetBook.DisposedPct + disposalPct >= 100m;
            var sliceOfRemaining = isFinalDisposal ? 1m : disposalPct / remainingPct;

            var disposedCost = isFinalDisposal ? bal.AcquisitionCost : Round(bal.AcquisitionCost * sliceOfRemaining, precision);
            var disposedAccumDep = isFinalDisposal ? bal.AccumulatedDepreciation : Round(bal.AccumulatedDepreciation * sliceOfRemaining, precision);
            var disposedWriteDown = isFinalDisposal ? bal.WriteDown : Round(bal.WriteDown * sliceOfRemaining, precision);
            var disposedAppreciation = isFinalDisposal ? bal.Appreciation : Round(bal.Appreciation * sliceOfRemaining, precision);
            var disposedGrossCost = disposedCost + disposedAppreciation;
            var disposedTotalContra = disposedAccumDep + disposedWriteDown;
            var disposedNbv = disposedGrossCost - disposedTotalContra;

            var effectiveProceeds = proceeds;
            var gainOrLoss = effectiveProceeds - disposedNbv;
            string? glDocNo = null;
            string? salesInvoiceDocNo = null;

            {
                var hasCustomer = !string.IsNullOrWhiteSpace(req.CustomerCode);
                Contact? customer = hasCustomer ? ResolveContact(gl, req.CustomerCode!, requireVendor: false) : null;

                if (bookDef.GlIntegrated)
                {
                    var costAcc = ResolveCostAccount(gl, assetBook.CostAccountCode, glRequired: true);
                    var accumAcc = ResolveAccumDepAccount(gl, assetBook.AccumDepAccountCode, glRequired: true);

                    if (customer != null && req.Proceeds > 0m)
                    {
                        ValidateNonFullTax(gl, req.Taxes);
                        var gainLossAcc = ResolveDisposalGainOrLossAccount(gl, assetBook.GainLossAccountCode, isGain: proceeds >= disposedNbv);
                        var invoiceMemo = string.IsNullOrWhiteSpace(req.Description)
                            ? L.T("Fixed asset disposal invoicing: {0} {1} ({2}, percentage {3:0.##}%)", asset.Code, asset.Name, bookDef.Code, disposalPct)
                            : req.Description.Trim();

                        (salesInvoiceDocNo, effectiveProceeds, gainOrLoss, glDocNo) = gl.Atomic(() =>
                        {
                            var salesDoc = gl.PostBill(new BillReq(
                                "customer",
                                customer.Name,
                                disposalDate,
                                [new BillLineReq(gainLossAcc, req.Proceeds, req.Taxes, invoiceMemo, req.Dept, req.Project)],
                                AmountsIncludeTax: req.AmountsIncludeTax,
                                CurrencyCode: req.CurrencyCode,
                                ExternalDocNo: req.ExternalDocNo,
                                Description: invoiceMemo,
                                Dept: req.Dept,
                                Project: req.Project));

                            var gainLossAccId = gl.M.AccByCode(gainLossAcc);
                            var netProceedsLcy = gl.Entries.OfDoc(salesDoc.Id)
                                .Where(e => e.AccountId == gainLossAccId)
                                .Sum(e => e.Credit - e.Debit);
                            var netGainOrLoss = netProceedsLcy - disposedNbv;

                            var retireMemo = string.IsNullOrWhiteSpace(req.Description)
                                ? L.T("Fixed asset disposal carry-forward: {0} {1} ({2}, percentage {3:0.##}%, net book value {4:N2}, net proceeds {5:N2}, gain/loss {6:N2})", asset.Code, asset.Name, bookDef.Code, disposalPct, disposedNbv, netProceedsLcy, netGainOrLoss)
                                : L.T("{0} (asset carry-forward)", req.Description.Trim());

                            var retireLines = new List<LineReq>();
                            if (disposedTotalContra > 0m)
                                retireLines.Add(JLine(accumAcc, disposedTotalContra, 0m, retireMemo, req.Dept, req.Project));
                            if (disposedNbv > 0m)
                                retireLines.Add(JLine(gainLossAcc, disposedNbv, 0m, retireMemo, req.Dept, req.Project));
                            else if (disposedNbv < 0m)
                                retireLines.Add(JLine(gainLossAcc, 0m, -disposedNbv, retireMemo, req.Dept, req.Project));
                            if (disposedGrossCost > 0m)
                                retireLines.Add(JLine(costAcc, 0m, disposedGrossCost, retireMemo, req.Dept, req.Project));

                            string retireDocNo;
                            if (retireLines.Count > 0)
                            {
                                var retireDoc = PostGlVoucher(gl, disposalDate, retireLines, req.Dept, req.Project);
                                retireDocNo = retireDoc.No;
                            }
                            else
                            {
                                retireDocNo = salesDoc.No;
                            }

                            return (salesDoc.No, netProceedsLcy, netGainOrLoss, retireDocNo);
                        });
                    }
                    else
                    {
                        var voucherMemo = string.IsNullOrWhiteSpace(req.Description)
                            ? L.T("Fixed asset disposal: {0} {1} ({2}, percentage {3:0.##}%, net book value {4:N2}, proceeds {5:N2}, gain/loss {6:N2})", asset.Code, asset.Name, bookDef.Code, disposalPct, disposedNbv, effectiveProceeds, gainOrLoss)
                            : req.Description.Trim();

                        var glLines = new List<LineReq>();
                        if (effectiveProceeds > 0m)
                        {
                            var proceedsAcc = ResolveOffsetAccount(gl, req.ProceedsAccountCode, L.T("Disposal receipt account"), "1002", "1122");
                            glLines.Add(JLine(proceedsAcc, effectiveProceeds, 0m, voucherMemo, req.Dept, req.Project));
                        }

                        if (disposedTotalContra > 0m)
                            glLines.Add(JLine(accumAcc, disposedTotalContra, 0m, voucherMemo, req.Dept, req.Project));

                        if (disposedGrossCost > 0m)
                            glLines.Add(JLine(costAcc, 0m, disposedGrossCost, voucherMemo, req.Dept, req.Project));

                        if (gainOrLoss > 0m)
                        {
                            var gainAcc = ResolveDisposalGainOrLossAccount(gl, assetBook.GainLossAccountCode, isGain: true);
                            glLines.Add(JLine(gainAcc, 0m, gainOrLoss, voucherMemo, req.Dept, req.Project));
                        }
                        else if (gainOrLoss < 0m)
                        {
                            var lossAcc = ResolveDisposalGainOrLossAccount(gl, assetBook.GainLossAccountCode, isGain: false);
                            glLines.Add(JLine(lossAcc, -gainOrLoss, 0m, voucherMemo, req.Dept, req.Project));
                        }

                        if (glLines.Count > 0)
                        {
                            var doc = PostGlVoucher(gl, disposalDate, glLines, req.Dept, req.Project);
                            glDocNo = doc.No;
                        }
                    }
                }
            }

            var memo = string.IsNullOrWhiteSpace(req.Description)
                ? L.T("Fixed asset disposal: {0} {1} ({2}, percentage {3:0.##}%, net book value {4:N2}, proceeds {5:N2}, gain/loss {6:N2})", asset.Code, asset.Name, bookDef.Code, disposalPct, disposedNbv, effectiveProceeds, gainOrLoss)
                : req.Description.Trim();

            var disposedSalvage = isFinalDisposal
                ? assetBook.SalvageValue
                : Round(assetBook.SalvageValue * sliceOfRemaining, precision);
            assetBook.SalvageValue = Math.Max(0m, assetBook.SalvageValue - disposedSalvage);
            assetBook.DisposedPct = Math.Min(100m, assetBook.DisposedPct + disposalPct);
            store.UpsertAssetBook(assetBook);

            var savedAsset = asset;
            if (assetBook.DisposedPct >= 100m)
            {
                asset.Status = FaStatus.Disposed;
                savedAsset = store.UpdateAsset(asset);
            }

            if (disposedCost != 0m)
            {
                store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = assetId,
                    BookCode = bookDef.Code,
                    PostingDate = disposalDate,
                    EntryType = FaEntryType.AcquisitionCost,
                    Amount = -disposedCost,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (cost reduced)", memo),
                    Reversed = false
                });
            }

            if (disposedAccumDep != 0m)
            {
                store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = assetId,
                    BookCode = bookDef.Code,
                    PostingDate = disposalDate,
                    EntryType = FaEntryType.Depreciation,
                    Amount = -disposedAccumDep,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (accumulated depreciation reduced)", memo),
                    Reversed = false
                });
            }

            if (disposedWriteDown != 0m)
            {
                store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = assetId,
                    BookCode = bookDef.Code,
                    PostingDate = disposalDate,
                    EntryType = FaEntryType.WriteDown,
                    Amount = -disposedWriteDown,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (impairment reduced)", memo),
                    Reversed = false
                });
            }

            if (disposedAppreciation != 0m)
            {
                store.AddLedgerEntry(new FaLedgerEntry
                {
                    BookId = bookId,
                    AssetId = assetId,
                    BookCode = bookDef.Code,
                    PostingDate = disposalDate,
                    EntryType = FaEntryType.Appreciation,
                    Amount = -disposedAppreciation,
                    GlDocNo = glDocNo,
                    Description = L.T("{0} (appreciation reduced)", memo),
                    Reversed = false
                });
            }

            var entry = store.AddLedgerEntry(new FaLedgerEntry
            {
                BookId = bookId,
                AssetId = assetId,
                BookCode = bookDef.Code,
                PostingDate = disposalDate,
                EntryType = FaEntryType.Disposal,
                Amount = effectiveProceeds,
                GlDocNo = salesInvoiceDocNo ?? glDocNo,
                Description = memo,
                Reversed = false
            });

            return Snapshot.Copy(new FaDisposeResult(
                savedAsset,
                bookDef.Code,
                disposalDate,
                disposedCost,
                disposedAccumDep,
                disposedWriteDown,
                disposedAppreciation,
                disposedNbv,
                effectiveProceeds,
                gainOrLoss,
                glDocNo,
                entry,
                salesInvoiceDocNo,
                disposalPct));
        }
    }, r => $"{r.Asset.Code}:{r.BookCode} → {r.SalesInvoiceDocNo ?? r.GlDocNo ?? L.T("No voucher")}");

    // ---------- Insurance Policies ----------

    public FaInsurancePolicy CreateInsurance(Caller caller, CreateInsuranceReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.FaInsuranceCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Insurance);
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);

        var policyNo = NormalizeCode(req.PolicyNo, L.T("Insurance policy no."));
        var insurer = AccessControlService.NormalizeRequired(req.Insurer, L.T("Insurance company"));
        if (req.CoverageAmount <= 0m) throw new ArgumentException(L.T("The coverage amount (CoverageAmount) must be greater than 0"));
        if (req.AnnualPremium < 0m) throw new ArgumentException(L.T("The annual premium (AnnualPremium) cannot be negative"));
        if (req.ExpiryDate.Date < req.EffectiveDate.Date)
            throw new ArgumentException(L.T("The insurance expiry date cannot be earlier than the effective date"));

        var distinctAssets = (req.AssetIds ?? []).Distinct().ToList();
        FaInsurancePolicy created;
        lock (_opLock)
        {
            if (store.InsurancePolicyNoExists(bookId, policyNo))
                throw new ConflictDomainException(L.T("Insurance policy no. already exists: {0}", policyNo));

            foreach (var aid in distinctAssets)
            {
                if (store.FindAssetById(bookId, aid) == null)
                    throw new NotFoundDomainException(L.T("The insured fixed asset does not exist: #{0}", aid));
            }

            created = store.AddInsurancePolicy(new FaInsurancePolicy
            {
                BookId = bookId,
                PolicyNo = policyNo,
                Insurer = insurer,
                AssetIds = distinctAssets,
                CoverageAmount = Round(req.CoverageAmount, 2),
                AnnualPremium = Round(req.AnnualPremium, 2),
                EffectiveDate = req.EffectiveDate.Date,
                ExpiryDate = req.ExpiryDate.Date,
                Active = req.Active
            });
        }

        return Snapshot.Copy(created);
    }, r => r.PolicyNo);

    public IReadOnlyList<FaInsurancePolicyView> ListInsurance(Caller caller, DateTime? asOfDate = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        var bookId = caller.BookId;
        EnsureDefaultBooks(gl, bookId);
        var checkDate = (asOfDate ?? exec.TodayInBook(bookId)).Date;
        var policies = store.ListInsurancePolicies(bookId);
        var assetsById = store.ListAssets(bookId).ToDictionary(a => a.Id);
        var allEntries = store.ListLedgerEntries(bookId, bookCode: DefaultCompanyBookCode);

        var result = new List<FaInsurancePolicyView>(policies.Count);
        foreach (var pol in policies)
        {
            decimal coveredNbv = 0m;
            foreach (var aid in pol.AssetIds)
            {
                if (!assetsById.TryGetValue(aid, out var asset) || asset.Status == FaStatus.Disposed)
                    continue;
                var bal = ComputeBalances(allEntries.Where(e => e.AssetId == aid), false);
                coveredNbv += bal.NetBookValue;
            }

            var variance = pol.CoverageAmount - coveredNbv;
            var isCurrentlyActive = pol.Active && checkDate >= pol.EffectiveDate.Date && checkDate <= pol.ExpiryDate.Date;
            var isUnderinsured = coveredNbv > 0m && pol.CoverageAmount < coveredNbv;
            result.Add(new FaInsurancePolicyView(pol, coveredNbv, variance, isUnderinsured, isCurrentlyActive));
        }
        return Snapshot.Copy(result);
    });

    // ---------- Ledger, Register Report & Projected Depreciation Schedule ----------

    public IReadOnlyList<FaLedgerEntry> ListLedgerEntries(Caller caller, int? assetId = null, string? bookCode = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        EnsureDefaultBooks(gl, caller.BookId);
        var code = string.IsNullOrWhiteSpace(bookCode) ? null : NormalizeBookCode(bookCode);
        return Snapshot.CopyAll(store.ListLedgerEntries(caller.BookId, assetId, code));
    });

    public FaRegisterReport GetRegisterReport(
        Caller caller,
        string? bookCode = null,
        DateTime? asOfDate = null,
        bool includeDisposed = true) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        var bookId = caller.BookId;
        var bookDef = ResolveBookDefinition(gl, bookId, bookCode);
        var cutoff = (asOfDate ?? DateTime.MaxValue).Date;
        var assets = store.ListAssets(bookId);
        var assetBooks = store.ListAssetBooks(bookId, bookCode: bookDef.Code).ToDictionary(ab => ab.AssetId);
        var allEntries = store.ListLedgerEntries(bookId, bookCode: bookDef.Code)
            .Where(e => e.PostingDate.Date <= cutoff)
            .ToList();

        var rows = new List<FaRegisterRow>();
        foreach (var asset in assets)
        {
            if (!includeDisposed && asset.Status == FaStatus.Disposed) continue;
            assetBooks.TryGetValue(asset.Id, out var ab);
            var assetEntries = allEntries.Where(e => e.AssetId == asset.Id).ToList();
            var disposedAsOf = asOfDate == null && asset.Status == FaStatus.Disposed;
            var bal = ComputeBalances(assetEntries, disposedAsOf);

            rows.Add(new FaRegisterRow(
                asset.Id,
                asset.Code,
                asset.Name,
                asset.ClassCode,
                asset.SubclassCode,
                asset.LocationCode,
                bookDef.Code,
                asset.Status,
                ab?.AcquisitionDate,
                ab?.LastDepreciatedTo,
                bal.AcquisitionCost,
                bal.AccumulatedDepreciation,
                bal.WriteDown,
                bal.Appreciation,
                bal.NetBookValue));
        }

        var totals = new FaRegisterTotals(
            rows.Sum(r => r.AcquisitionCost),
            rows.Sum(r => r.AccumulatedDepreciation),
            rows.Sum(r => r.WriteDown),
            rows.Sum(r => r.Appreciation),
            rows.Sum(r => r.NetBookValue));

        return Snapshot.Copy(new FaRegisterReport(
            bookId,
            bookDef.Code,
            asOfDate?.Date ?? exec.TodayInBook(bookId),
            rows.Count,
            rows,
            totals));
    });

    public FaDepreciationSchedule GetDepreciationSchedule(Caller caller, int assetId, string? bookCode = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        var bookId = caller.BookId;
        var bookDef = ResolveBookDefinition(gl, bookId, bookCode);
        var asset = store.FindAssetById(bookId, assetId)
            ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));
        var ab = store.FindAssetBook(assetId, bookDef.Code)
            ?? throw new NotFoundDomainException(L.T("Fixed asset {0} has no depreciation book {1} set up", asset.Code, bookDef.Code));

        var entries = store.ListLedgerEntries(bookId, assetId: assetId, bookCode: bookDef.Code);
        var bal = ComputeBalances(entries, asset.Status == FaStatus.Disposed);

        var periods = new List<FaSchedulePeriod>();
        if (asset.Status != FaStatus.Disposed &&
            ab.Method != DepreciationMethod.Manual &&
            bal.AcquisitionCost > 0m)
        {
            var precision = Math.Clamp(bookDef.RoundingPrecision, 0, 4);
            var curAccum = bal.AccumulatedDepreciation;
            var curNbv = bal.NetBookValue;
            var startCursor = GetFirstDeprDate(ab);

            // Track fiscal-year depreciation for DecliningBalance1
            var currentFy = startCursor.Year;
            var fyDepr = DeprInFiscalYear(entries, ab.DepreciationStartDate.Date, currentFy, startCursor.AddDays(-1));

            var maxPeriods = Math.Clamp(ab.UsefulLifeMonths > 0 ? ab.UsefulLifeMonths + 24 : 240, 12, 600);
            for (var i = 1; i <= maxPeriods; i++)
            {
                var depRem = curNbv - ab.SalvageValue;
                if (depRem <= 0m) break;

                var periodStart = startCursor;
                var periodEnd = new DateTime(periodStart.Year, periodStart.Month, DateTime.DaysInMonth(periodStart.Year, periodStart.Month));
                if (periodStart.Year != currentFy)
                {
                    currentFy = periodStart.Year;
                    fyDepr = 0m;
                }

                var days = Days360(periodStart, periodEnd);
                if (days <= 0) break;

                var raw = ComputeRawDepreciation(
                    ab.Method,
                    ab.DepreciationStartDate.Date,
                    ab.UsefulLifeMonths,
                    ab.AnnualDecliningPct,
                    curNbv,
                    depRem,
                    fyDepr,
                    periodStart,
                    days);

                var rounded = Round(raw, precision);
                var amount = Math.Min(rounded, depRem);
                if (amount <= 0m) break;

                var nextAccum = curAccum + amount;
                var nextNbv = curNbv - amount;
                periods.Add(new FaSchedulePeriod(
                    i,
                    periodStart,
                    periodEnd,
                    days,
                    curNbv,
                    amount,
                    nextAccum,
                    nextNbv));

                curAccum = nextAccum;
                curNbv = nextNbv;
                fyDepr += amount;
                startCursor = periodEnd.AddDays(1);
            }
        }

        return Snapshot.Copy(new FaDepreciationSchedule(
            asset.Id,
            asset.Code,
            asset.Name,
            bookDef.Code,
            ab.Method,
            bal.AcquisitionCost,
            ab.SalvageValue,
            bal.AccumulatedDepreciation,
            bal.NetBookValue,
            periods));
    });

    // ---------- Internal Depreciation Engine (Ported from Rust calendar.rs & depreciation.rs) ----------

    sealed record DeprPlan(List<FaDepCalcLine> Lines, List<FaDepSkippedAsset> Skipped);

    DeprPlan BuildDepreciationPlan(int bookId, FaBookDefinition bookDef, FaDepCalcReq req)
    {
        var postingDate = req.PostingDate.Date;
        var precision = Math.Clamp(bookDef.RoundingPrecision, 0, 4);
        var assets = store.ListAssets(bookId);
        if (req.AssetId is int filterId)
            assets = assets.Where(a => a.Id == filterId).ToList();

        var allAssetBooks = store.ListAssetBooks(bookId, assetId: req.AssetId, bookCode: bookDef.Code)
            .ToDictionary(ab => ab.AssetId);
        var allEntries = store.ListLedgerEntries(bookId, assetId: req.AssetId, bookCode: bookDef.Code);

        var lines = new List<FaDepCalcLine>();
        var skipped = new List<FaDepSkippedAsset>();

        foreach (var asset in assets)
        {
            if (asset.Status == FaStatus.Disposed)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "Disposed"));
                continue;
            }
            if (asset.Blocked || asset.Status == FaStatus.Inactive)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "BlockedOrInactive"));
                continue;
            }
            if (asset.Status == FaStatus.Draft)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "NotAcquired"));
                continue;
            }
            if (!allAssetBooks.TryGetValue(asset.Id, out var ab))
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "BookNotAssigned"));
                continue;
            }
            if (ab.Method == DepreciationMethod.Manual)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "ManualMethod"));
                continue;
            }
            if (postingDate < ab.DepreciationStartDate.Date)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "BeforeStartDate"));
                continue;
            }

            var assetEntries = allEntries.Where(e => e.AssetId == asset.Id).ToList();
            var bal = ComputeBalances(assetEntries, false);
            if (bal.AcquisitionCost <= 0m)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "NotAcquired"));
                continue;
            }

            var depRem = bal.NetBookValue - ab.SalvageValue;
            if (depRem <= 0m)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "FullyDepreciated"));
                continue;
            }

            var from = GetFirstDeprDate(ab);
            if (from > postingDate)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "AlreadyDepreciated"));
                continue;
            }

            var days = Days360(from, postingDate);
            if (days <= 0)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "AlreadyDepreciated"));
                continue;
            }

            var fyDepr = DeprInFiscalYear(assetEntries, ab.DepreciationStartDate.Date, postingDate.Year, postingDate);
            var raw = ComputeRawDepreciation(
                ab.Method,
                ab.DepreciationStartDate.Date,
                ab.UsefulLifeMonths,
                ab.AnnualDecliningPct,
                bal.NetBookValue,
                depRem,
                fyDepr,
                from,
                days);

            var rounded = Round(raw, precision);
            var amount = Math.Min(rounded, depRem);
            if (amount <= 0m)
            {
                skipped.Add(new FaDepSkippedAsset(asset.Id, asset.Code, asset.Name, "ZeroAmount"));
                continue;
            }

            lines.Add(new FaDepCalcLine(
                asset.Id,
                asset.Code,
                asset.Name,
                bookDef.Code,
                from,
                postingDate,
                days,
                ab.Method,
                bal.NetBookValue,
                amount,
                bal.NetBookValue - amount,
                ab.DepExpenseAccountCode,
                ab.AccumDepAccountCode));
        }

        return new DeprPlan(lines, skipped);
    }

    static DateTime GetFirstDeprDate(FaAssetBook ab)
    {
        var start = ab.DepreciationStartDate.Date;
        if (ab.LastDepreciatedTo is DateTime last)
        {
            var next = Tomorrow360(last.Date);
            return next > start ? next : start;
        }
        return start;
    }

    /// BC 30/360 inclusive day count between <paramref name="from"/> and <paramref name="to"/> (Codeunit 5615).
    public static int Days360(DateTime from, DateTime to)
    {
        from = from.Date;
        to = to.Date;
        if (to < from) return 0;
        var y1 = from.Year;
        var m1 = from.Month;
        var d1 = Math.Min(from.Day, 30);
        var y2 = to.Year;
        var m2 = to.Month;
        var d2 = to.AddDays(1).Day == 1 ? 30 : to.Day;
        return Math.Max(0, (y2 - y1) * 360 + (m2 - m1) * 30 + (d2 - d1) + 1);
    }

    /// Yesterday in 30/360 convention (31st counts as 30th).
    public static DateTime Yesterday360(DateTime d)
    {
        d = d.Date;
        var baseDate = d.Day == 31 ? d.AddDays(-1) : d;
        return baseDate > DateTime.MinValue.AddDays(1) ? baseDate.AddDays(-1) : baseDate;
    }

    /// Tomorrow in 30/360 convention (skips the 31st).
    public static DateTime Tomorrow360(DateTime d)
    {
        var next = d.Date.AddDays(1);
        return next.Day == 31 ? next.AddDays(1) : next;
    }

    static decimal DeprInFiscalYear(IEnumerable<FaLedgerEntry> entries, DateTime startDate, int year, DateTime until)
    {
        var fyStart = new DateTime(year, 1, 1);
        var from = fyStart > startDate ? fyStart : startDate;
        var sum = entries
            .Where(e =>
                !e.Reversed &&
                e.PostingDate.Date >= from &&
                e.PostingDate.Date <= until.Date &&
                e.EntryType is FaEntryType.Depreciation or FaEntryType.WriteDown)
            .Sum(e => e.Amount);
        return Math.Max(0m, sum);
    }

    static decimal ComputeRawDepreciation(
        DepreciationMethod method,
        DateTime startDate,
        int usefulLifeMonths,
        decimal annualDecliningPct,
        decimal bookValue,
        decimal depRemaining,
        decimal fyDepr,
        DateTime from,
        int days)
    {
        decimal ComputeStraightLineRemaining()
        {
            if (usefulLifeMonths <= 0) return depRemaining;
            var totalDays = usefulLifeMonths * 30m;
            var elapsed = from <= startDate ? 0m : Days360(startDate, Yesterday360(from));
            var remDays = totalDays - elapsed;
            if (remDays < 1m || days >= remDays) return depRemaining;
            return depRemaining * days / remDays;
        }

        decimal ResolveRatePct() => annualDecliningPct > 0m
            ? annualDecliningPct
            : (usefulLifeMonths > 0 ? Math.Min(100m, 200m * 12m / usefulLifeMonths) : 20m);

        decimal ComputeDb1()
        {
            var ratePct = ResolveRatePct();
            var fyBv = bookValue + fyDepr;
            return fyBv * ratePct * days / 100m / 360m;
        }

        decimal ComputeDb2()
        {
            var ratePct = ResolveRatePct();
            var factor = Db2Factor(ratePct, days, 360);
            return bookValue * factor;
        }

        return method switch
        {
            DepreciationMethod.StraightLine => ComputeStraightLineRemaining(),
            DepreciationMethod.DecliningBalance1 => ComputeDb1(),
            DepreciationMethod.DecliningBalance2 => ComputeDb2(),
            DepreciationMethod.DecliningBalance1SwitchToStraightLine =>
                Math.Min(depRemaining, Math.Max(ComputeDb1(), ComputeStraightLineRemaining())),
            DepreciationMethod.DecliningBalance2SwitchToStraightLine =>
                Math.Min(depRemaining, Math.Max(ComputeDb2(), ComputeStraightLineRemaining())),
            _ => 0m
        };
    }

    // ---- Pure-Decimal ln / exp for Declining-Balance 2 (ZERO floats, ported from Rust depreciation.rs) ----

    static decimal DecimalLnUnit(decimal x)
    {
        const decimal half = 0.5m;
        const decimal ln2 = 0.6931471805599453m;
        var scaled = x;
        var shifts = 0;
        while (scaled < half)
        {
            scaled *= 2m;
            shifts++;
        }

        var u = Math.Round((1m - scaled) / (1m + scaled), 18, MidpointRounding.AwayFromZero);
        var u2 = Math.Round(u * u, 18, MidpointRounding.AwayFromZero);

        var term = u;
        var sum = 0m;
        for (var k = 0; k < 16; k++)
        {
            var denom = 2 * k + 1;
            sum += Math.Round(term / denom, 18, MidpointRounding.AwayFromZero);
            term = Math.Round(term * u2, 18, MidpointRounding.AwayFromZero);
        }

        var lnScaled = Math.Round(-2m * sum, 18, MidpointRounding.AwayFromZero);
        return lnScaled - ln2 * shifts;
    }

    static decimal DecimalExpNonPositive(decimal y)
    {
        if (y >= 0m) return 1m;
        if (y <= -40m) return 0m;

        const decimal half = 0.5m;
        var z = y;
        var halvings = 0;
        while (Math.Abs(z) > half)
        {
            z = Math.Round(z / 2m, 18, MidpointRounding.AwayFromZero);
            halvings++;
        }

        var term = 1m;
        var sum = 1m;
        for (var n = 1; n <= 18; n++)
        {
            term = Math.Round(term * z / n, 18, MidpointRounding.AwayFromZero);
            sum += term;
        }

        var result = Math.Round(sum, 18, MidpointRounding.AwayFromZero);
        for (var i = 0; i < halvings; i++)
            result = Math.Round(result * result, 18, MidpointRounding.AwayFromZero);

        return Math.Clamp(result, 0m, 1m);
    }

    static decimal Db2Factor(decimal annualRatePct, int days, int yearDays)
    {
        if (annualRatePct >= 100m) return 1m;
        var rate = annualRatePct / 100m;
        if (days == yearDays) return rate;
        var baseVal = 1m - rate;
        var t = Math.Round((decimal)days / yearDays, 18, MidpointRounding.AwayFromZero);
        var exponent = Math.Round(t * DecimalLnUnit(baseVal), 18, MidpointRounding.AwayFromZero);
        var remainingFactor = DecimalExpNonPositive(exponent);
        return 1m - remainingFactor;
    }

    // ---------- Balance Calculation ----------

    readonly record struct FaBalances(
        decimal AcquisitionCost,
        decimal AccumulatedDepreciation,
        decimal WriteDown,
        decimal Appreciation,
        decimal NetBookValue);

    static FaBalances ComputeBalances(IEnumerable<FaLedgerEntry> entries, bool isDisposed)
    {
        decimal cost = 0m, accum = 0m, wd = 0m, app = 0m;
        foreach (var e in entries)
        {
            if (e.Reversed) continue;
            switch (e.EntryType)
            {
                case FaEntryType.AcquisitionCost:
                case FaEntryType.Reclassification:
                    cost += e.Amount;
                    break;
                case FaEntryType.Depreciation:
                    accum += e.Amount;
                    break;
                case FaEntryType.WriteDown:
                    wd += e.Amount;
                    break;
                case FaEntryType.Appreciation:
                    app += e.Amount;
                    break;
            }
        }

        var nbv = isDisposed ? 0m : cost + app - wd - accum;
        return new FaBalances(cost, accum, wd, app, nbv);
    }

    // ---------- G/L Bridge & Account Validation Helpers ----------

    static LineReq JLine(string accountCode, decimal debit, decimal credit, string memo, string? dept = null, string? project = null) =>
        new(null, 0m, 0m, null, accountCode, debit, credit, memo, Dept: dept, Project: project);

    /// The module's own voucher: it posts to the fixed-asset control accounts, so Direct posting is not checked.
    static GlDoc PostGlVoucher(GlBook gl, DateTime postingDate, List<LineReq> lines, string? dept = null, string? project = null)
    {
        using var _ = gl.SystemPosting();
        return GlOps.Post(gl, new DocReq("manual", postingDate.Date, null, null, null, lines, Dept: dept, Project: project));
    }

    static string ValidatePostingAccount(GlBook gl, string code, string roleLabel)
    {
        var trimmed = code.Trim();
        if (trimmed == "")
            throw new ArgumentException(L.T("The {0} G/L account code is missing", roleLabel));
        var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(L.T("The {0} G/L account does not exist: {1} (create it in the chart of accounts first or give a valid posting account)", roleLabel, trimmed));
        if (gl.InfoOf(acc.Id).Type != AccType.Posting)
            throw new ArgumentException(L.T("The {0} G/L account {1} ({2}) is not a posting account", roleLabel, acc.Code, acc.Name));
        return acc.Code;
    }

    static string? TryFindPostingAccount(GlBook gl, params string[] candidates)
    {
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(c.Trim(), StringComparison.OrdinalIgnoreCase));
            if (acc != null && gl.InfoOf(acc.Id).Type == AccType.Posting)
                return acc.Code;
        }
        return null;
    }

    static string? TryFindFirstPostingByPrefix(GlBook gl, char prefix)
    {
        var acc = gl.M.Accounts
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .FirstOrDefault(a => a.Code.StartsWith(prefix) && gl.InfoOf(a.Id).Type == AccType.Posting);
        return acc?.Code;
    }

    static string ResolveCostAccount(GlBook gl, string? requested, bool glRequired)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return glRequired ? ValidatePostingAccount(gl, requested, L.T("Fixed asset cost")) : requested.Trim();
        var fallback = TryFindPostingAccount(gl, "1601", "1600", "1500", "1901", "1405")
            ?? TryFindFirstPostingByPrefix(gl, '1');
        if (fallback != null) return fallback;
        if (glRequired)
            throw new ArgumentException(L.T("No usable posting account for fixed asset cost was found (create one such as 1601 Fixed assets in the chart of accounts, or give CostAccountCode explicitly)"));
        return "";
    }

    static string ResolveAccumDepAccount(GlBook gl, string? requested, bool glRequired)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return glRequired ? ValidatePostingAccount(gl, requested, L.T("Accumulated depreciation")) : requested.Trim();
        var fallback = TryFindPostingAccount(gl, "1602", "1603", "1610", "1901", "2241")
            ?? TryFindFirstPostingByPrefix(gl, '1');
        if (fallback != null) return fallback;
        if (glRequired)
            throw new ArgumentException(L.T("No usable posting account for accumulated depreciation was found (create one such as 1602 Accumulated depreciation in the chart of accounts, or give AccumDepAccountCode explicitly)"));
        return "";
    }

    static string ResolveDepExpenseAccount(GlBook gl, string? requested, bool glRequired)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return glRequired ? ValidatePostingAccount(gl, requested, L.T("Depreciation expense")) : requested.Trim();
        var fallback = TryFindPostingAccount(gl, "6602", "6601", "640101", "6711")
            ?? TryFindFirstPostingByPrefix(gl, '6');
        if (fallback != null) return fallback;
        if (glRequired)
            throw new ArgumentException(L.T("No usable posting account for depreciation expense was found (create one such as 6602 Administrative expenses in the chart of accounts, or give DepExpenseAccountCode explicitly)"));
        return "";
    }

    static string ResolveGainLossAccount(GlBook gl, string? requested, bool glRequired)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return glRequired ? ValidatePostingAccount(gl, requested, L.T("Disposal gain/loss")) : requested.Trim();
        // Leave empty when not explicitly specified so disposal automatically routes gains to 6301 and losses to 6711.
        var fallback = TryFindPostingAccount(gl, "6711", "6301", "6602")
            ?? TryFindFirstPostingByPrefix(gl, '6');
        if (fallback == null && glRequired)
            throw new ArgumentException(L.T("No usable posting account for disposal gain/loss was found (give GainLossAccountCode explicitly)"));
        return "";
    }

    static string ResolveDisposalGainOrLossAccount(GlBook gl, string? configured, bool isGain)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            return ValidatePostingAccount(gl, configured, isGain ? L.T("Disposal gain") : L.T("Disposal loss"));

        var fallback = isGain
            ? TryFindPostingAccount(gl, "6301", "600101") ?? TryFindFirstPostingByPrefix(gl, '6')
            : TryFindPostingAccount(gl, "6711", "6602") ?? TryFindFirstPostingByPrefix(gl, '6');

        return fallback ?? throw new ArgumentException(L.T("No usable posting account for {0} was found", (isGain ? L.T("Disposal gain") : L.T("Disposal loss"))));
    }

    static string ResolveOffsetAccount(GlBook gl, string? requested, string roleLabel, params string[] fallbackCodes)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return ValidatePostingAccount(gl, requested, roleLabel);

        var fallback = TryFindPostingAccount(gl, fallbackCodes);
        if (fallback != null) return fallback;
        throw new ArgumentException(L.T("No usable posting account for {0} was found; give the offset account code explicitly", roleLabel));
    }

    // ---------- Validation & Parsing Helpers ----------

    string GenerateNextAssetCode(int bookId)
    {
        var count = store.ListAssets(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"FA-{i:0000}";
            if (!store.AssetCodeExists(bookId, candidate))
                return candidate;
        }
        return $"FA-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    static void EnsureAssetOperable(FixedAsset asset)
    {
        if (asset.Status == FaStatus.Disposed)
            throw new ArgumentException(L.T("Fixed asset {0} has been disposed of; no further action is possible", asset.Code));
        if (asset.Blocked)
            throw new ArgumentException(L.T("Fixed asset {0} is blocked; no further action is possible", asset.Code));
    }

    static string NormalizeBookCode(string? bookCode) =>
        string.IsNullOrWhiteSpace(bookCode) ? DefaultCompanyBookCode : bookCode.Trim().ToUpperInvariant();

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 32 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')))
            throw new ArgumentException(L.T("{0} only allows 1-32 letters, digits, hyphens, underscores or dots", label));
        return code;
    }

    static decimal Round(decimal value, int precision) =>
        Math.Round(value, Math.Clamp(precision, 0, 4), MidpointRounding.AwayFromZero);

    static Contact ResolveContact(GlBook gl, string codeOrName, bool requireVendor)
    {
        var key = codeOrName.Trim();
        var contact = gl.M.Contacts.ScanAll().FirstOrDefault(c =>
                c.Code.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                c.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(L.T("{0} not found: {1}", (requireVendor ? L.T("Vendor") : L.T("Customer")), key));
        if (requireVendor && !contact.IsVendor)
            throw new ArgumentException(L.T("{0} ({1}) is not a vendor", contact.Name, contact.Code));
        if (!requireVendor && !contact.IsCustomer)
            throw new ArgumentException(L.T("{0} ({1}) is not a customer", contact.Name, contact.Code));
        return contact;
    }

    static void ValidateNonFullTax(GlBook gl, List<string>? taxes)
    {
        if (taxes == null || taxes.Count == 0) return;
        foreach (var raw in taxes)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var tax = gl.M.TaxByCode(raw.Trim());
            if (tax.AmountType == TaxAmountType.FullTax)
                throw new ArgumentException(L.T("Fixed asset acquisition/disposal invoices do not support full-tax tax types: {0}", tax.Code));
        }
    }

    static bool RequiresUsefulLife(DepreciationMethod method) => method is
        DepreciationMethod.StraightLine or
        DepreciationMethod.DecliningBalance1SwitchToStraightLine or
        DepreciationMethod.DecliningBalance2SwitchToStraightLine;

    static bool UsesDecliningRate(DepreciationMethod method) => method is
        DepreciationMethod.DecliningBalance1 or
        DepreciationMethod.DecliningBalance2 or
        DepreciationMethod.DecliningBalance1SwitchToStraightLine or
        DepreciationMethod.DecliningBalance2SwitchToStraightLine;

    static DepreciationMethod ParseMethod(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "straightline" or "straight_line" or "straight-line" or "sl" or "Straight-line" => DepreciationMethod.StraightLine,
        "decliningbalance1" or "declining_balance1" or "declining_balance_1" or "db1" or "Declining balance 1" => DepreciationMethod.DecliningBalance1,
        "decliningbalance2" or "declining_balance2" or "declining_balance_2" or "db2" or "Declining balance 2" => DepreciationMethod.DecliningBalance2,
        "decliningbalance1switchtostraightline" or "declining_balance1_switch_to_straight_line" or "declining_balance_1_switch_to_straight_line" or "db1_sl" or "db1-sl" or "db1/sl" or "Declining balance 1 switching to straight-line" => DepreciationMethod.DecliningBalance1SwitchToStraightLine,
        "decliningbalance2switchtostraightline" or "declining_balance2_switch_to_straight_line" or "declining_balance_2_switch_to_straight_line" or "db2_sl" or "db2-sl" or "db2/sl" or "Declining balance 2 switching to straight-line" => DepreciationMethod.DecliningBalance2SwitchToStraightLine,
        "manual" or "Manual" => DepreciationMethod.Manual,
        _ => throw new ArgumentException(L.T("Unsupported depreciation method: {0} (available: StraightLine / DecliningBalance1 / DecliningBalance2 / DecliningBalance1SwitchToStraightLine / DecliningBalance2SwitchToStraightLine / Manual)", raw))
    };

    static FaStatus ParseStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "draft" or "Draft" => FaStatus.Draft,
        "active" or "In use" or "Enabled" => FaStatus.Active,
        "disposed" or "Disposed" => FaStatus.Disposed,
        "inactive" or "Inactive" => FaStatus.Inactive,
        _ => throw new ArgumentException(L.T("Unsupported fixed asset status: {0} (available: Draft / Active / Disposed / Inactive)", raw))
    };

    static FaEntryType ParseAdjustmentType(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "writedown" or "write_down" or "write-down" or "Write-down" => FaEntryType.WriteDown,
        "appreciation" or "revaluation" or "Revaluation gain" or "Appreciation" => FaEntryType.Appreciation,
        "maintenance" or "Maintenance" or "Repair" => FaEntryType.Maintenance,
        _ => throw new ArgumentException(L.T("Unsupported adjustment type: {0} (available: WriteDown / Appreciation / Maintenance)", raw))
    };

    static string AdjustmentLabel(FaEntryType type) => type switch
    {
        FaEntryType.WriteDown => L.T("Fixed asset impairment"),
        FaEntryType.Appreciation => L.T("Fixed asset appreciation"),
        FaEntryType.Maintenance => L.T("Fixed asset maintenance"),
        _ => type.ToString()
    };

    /// What this service holds that still uses a module feature: assets in a depreciation book other than the company one,
    /// insurance policies.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.MultiDepBooks => FeatureSwitches.Few(store.ListAssetBooks(bookId)
            .Where(b => !b.BookCode.Equals(DefaultCompanyBookCode, StringComparison.OrdinalIgnoreCase))
            .Select(b => L.T("Asset {0} in depreciation book {1}", store.FindAssetById(bookId, b.AssetId)?.Code ?? $"#{b.AssetId}", b.BookCode))),
        ModuleFeature.Insurance => FeatureSwitches.Few(store.ListInsurancePolicies(bookId).Select(p => L.T("Insurance policy {0}", p.PolicyNo))),
        _ => []
    };
}
