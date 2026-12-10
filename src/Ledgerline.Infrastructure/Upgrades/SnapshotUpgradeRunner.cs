using System.Text.Encodings.Web;
using System.Text.Json;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Infrastructure.Upgrades;

/// Built-in Format 1 -> 2 upgrade codeunit: initializes company defaults, posting period bounds, and UI view collections.
public sealed class SnapshotUpgradeStep1To2 : ISnapshotUpgradeStep
{
    public int FromFormat => 1;
    public int ToFormat => 2;
    public string Name => "CoreDefaultsAndViewsBackfill";
    public string Description => L.T("Fills in default company information, the posting period boundaries and the view/analysis configuration sets.");

    public void Apply(GlSnapshot snap)
    {
        snap.M ??= new BcMaster();
        snap.M.Company ??= new CompanyInfo();
        if (string.IsNullOrWhiteSpace(snap.M.Company.Code)) snap.M.Company.Code = "DEMO";
        if (string.IsNullOrWhiteSpace(snap.M.Company.Country)) snap.M.Company.Country = "CN";
        if (string.IsNullOrWhiteSpace(snap.M.Company.Currency)) snap.M.Company.Currency = "CNY";
        if (snap.M.Company.AmountDecimals is < 0 or > 4) snap.M.Company.AmountDecimals = 2;
        if (snap.M.Company.VatDueDay is < 1 or > 28) snap.M.Company.VatDueDay = 15;

        if (snap.AllowFrom == default) snap.AllowFrom = new DateTime(DateTime.UtcNow.Year, 1, 1);
        if (snap.AllowTo == default || snap.AllowTo < snap.AllowFrom)
            snap.AllowTo = new DateTime(snap.AllowFrom.Year, 12, 31);

        snap.Docs ??= [];
        snap.Entries ??= [];
        snap.Registers ??= [];
        snap.Iles ??= [];
        snap.Values ??= [];
        snap.Info ??= new();
        snap.Budget ??= [];
        snap.Notes ??= [];
        snap.Views ??= [];
        snap.Analyses ??= [];
        snap.ColumnPrefs ??= new();
    }
}

/// Built-in Format 2 -> 3 upgrade codeunit: backfills VAT/WHT subledger structures and normalizes document exchange rates.
public sealed class SnapshotUpgradeStep2To3 : ISnapshotUpgradeStep
{
    public int FromFormat => 2;
    public int ToFormat => 3;
    public string Name => "VatAndWhtSubledgerBackfill";
    public string Description => L.T("Initializes the VAT/WHT tax ledgers, filing periods and report templates, and fills the default document exchange rate (Rate = 1).");

    public void Apply(GlSnapshot snap)
    {
        snap.M ??= new BcMaster();
        snap.M.Vat ??= new VatSettings();
        snap.M.VatStatementTemplates ??= [];
        snap.M.VatStatementNames ??= [];
        snap.M.VatStatementLines ??= [];

        snap.VatEntries ??= [];
        snap.VatPeriods ??= [];
        snap.VatReturns ??= [];
        snap.WhtEntries ??= [];

        foreach (var doc in snap.Docs ?? [])
        {
            if (doc.Rate <= 0) doc.Rate = 1m;
            doc.Lines ??= [];
        }
    }
}

/// Built-in Format 3 -> 4 upgrade codeunit: backfills AR/AP/Bank subledgers, reminders, FX adjustment registers, and dimensions.
public sealed class SnapshotUpgradeStep3To4 : ISnapshotUpgradeStep
{
    public int FromFormat => 3;
    public int ToFormat => 4;
    public string Name => "SubledgerAndDimensionsBackfill";
    public string Description => L.T("Initializes the receivables/payables ledgers, bank statements, reminders/finance charge memos, the exchange rate adjustment register and the default dimension mappings of master data.");

    public void Apply(GlSnapshot snap)
    {
        snap.ItemDims ??= new();
        snap.ContactDims ??= new();
        snap.CvEntries ??= [];
        snap.DtlEntries ??= [];
        snap.BankEntries ??= [];
        snap.BankRecs ??= [];
        snap.Reminders ??= [];
        snap.FinChargeMemos ??= [];
        snap.ExchAdjRegisters ??= [];
    }
}

/// Built-in Format 4 -> 5 upgrade codeunit: backfills inventory valuation dates, item charges, templates, and financial report definitions.
public sealed class SnapshotUpgradeStep4To5 : ISnapshotUpgradeStep
{
    public int FromFormat => 4;
    public int ToFormat => 5;
    public string Name => "InventoryValuationAndReportsBackfill";
    public string Description => L.T("Fills the valuation date (ValuationDate) of value entries and the inventory setup, item charges, templates and financial report definition sets.");

    public void Apply(GlSnapshot snap)
    {
        snap.M ??= new BcMaster();
        snap.M.InvSetup ??= new InventorySettings();
        snap.M.ItemCharges ??= [];
        snap.M.Templates ??= [];
        snap.M.FinRowDefs ??= [];
        snap.M.FinColDefs ??= [];
        snap.M.FinReports ??= [];

        foreach (var v in snap.Values ?? [])
        {
            if (v.ValuationDate == default && v.Date != default)
                v.ValuationDate = v.Date;
        }
    }
}

/// Built-in Format 5 -> 6 upgrade codeunit: pure-Tax engine schema normalization & immutable master ID backfill.
public sealed class SnapshotUpgradeStep5To6 : ISnapshotUpgradeStep
{
    public int FromFormat => 5;
    public int ToFormat => 6;
    public string Name => "PureTaxAndImmutableIdsBackfill";
    public string Description => L.T("Fills the immutable system IDs of all master data (EnsureIds) and the foreign key IDs, and normalizes configuration-only tax types (Tax/FiscalPosition) and document line TaxIds.");

    public void Apply(GlSnapshot snap)
    {
        snap.M ??= new BcMaster();
        snap.M.Taxes ??= [];
        snap.M.FiscalPositions ??= [];

        // Guarantee every master entity and setup row has a unique immutable non-zero Id
        snap.M.EnsureIds();

        // Normalize pure-Tax master rows
        foreach (var tax in snap.M.Taxes)
        {
            if (tax.Sequence <= 0) tax.Sequence = 10;
            tax.Repartition ??= [];
            foreach (var rep in tax.Repartition)
                rep.Tags ??= [];
        }

        // Normalize item & charge TaxIds (non-null, valid positive IDs, deduplicated)
        foreach (var item in snap.M.Items.ScanAll())
        {
            item.SalesTaxIds = NormalizeTaxIds(item.SalesTaxIds);
            item.PurchaseTaxIds = NormalizeTaxIds(item.PurchaseTaxIds);
        }

        foreach (var charge in snap.M.ItemCharges)
            charge.TaxIds = NormalizeTaxIds(charge.TaxIds);

        foreach (var tpl in snap.M.Templates)
        {
            tpl.SalesTaxIds = NormalizeTaxIds(tpl.SalesTaxIds);
            tpl.PurchaseTaxIds = NormalizeTaxIds(tpl.PurchaseTaxIds);
        }

        // Normalize document line TaxIds
        foreach (var doc in snap.Docs ?? [])
        {
            foreach (var line in doc.Lines ?? [])
                line.TaxIds = NormalizeTaxIds(line.TaxIds);
        }
    }

    static List<int> NormalizeTaxIds(List<int>? ids)
    {
        if (ids == null || ids.Count == 0) return [];
        return ids.Where(id => id > 0).Distinct().ToList();
    }
}

/// Ordered snapshot upgrade runner (BC Upgrade Codeunits pattern) supporting dry-run simulation and live migration.
public sealed class SnapshotUpgradeRunner : ISnapshotUpgradeRunner
{
    static readonly JsonSerializerOptions CloneJsonOpts = new()
    {
        IncludeFields = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    readonly IReadOnlyList<ISnapshotUpgradeStep> _steps;

    public SnapshotUpgradeRunner(IEnumerable<ISnapshotUpgradeStep>? additionalSteps = null)
    {
        var byEdge = new Dictionary<(int From, int To), ISnapshotUpgradeStep>();

        ISnapshotUpgradeStep[] builtIns =
        [
            new SnapshotUpgradeStep1To2(),
            new SnapshotUpgradeStep2To3(),
            new SnapshotUpgradeStep3To4(),
            new SnapshotUpgradeStep4To5(),
            new SnapshotUpgradeStep5To6()
        ];

        foreach (var step in builtIns)
            byEdge[(step.FromFormat, step.ToFormat)] = step;

        if (additionalSteps != null)
        {
            foreach (var step in additionalSteps)
            {
                if (step.ToFormat <= step.FromFormat)
                    throw new ArgumentException(L.T("The target version of upgrade step {0} must be greater than the source version ({1} -> {2})", step.Name, step.FromFormat, step.ToFormat));
                byEdge[(step.FromFormat, step.ToFormat)] = step;
            }
        }

        _steps = byEdge.Values
            .OrderBy(s => s.FromFormat)
            .ThenBy(s => s.ToFormat)
            .ToList();
    }

    public IReadOnlyList<UpgradeStepInfo> ListSteps() =>
        _steps.Select(s => new UpgradeStepInfo(s.FromFormat, s.ToFormat, s.Name, s.Description)).ToList();

    public UpgradeRunResult Upgrade(GlSnapshot snap, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(snap);

        var initialFormat = snap.Format;
        var current = initialFormat <= 0 ? 1 : initialFormat;
        var applied = new List<string>();

        if (current >= GlSnapshot.CurrentFormat)
            return new UpgradeRunResult(initialFormat, current, applied, Upgraded: false);

        // In dry-run mode, clone via JSON so the caller's snapshot is never mutated
        var target = dryRun ? CloneSnapshot(snap) : snap;
        if (target.Format <= 0)
            target.Format = 1;

        var guard = 0;
        while (current < GlSnapshot.CurrentFormat && guard++ < 64)
        {
            var step = _steps.FirstOrDefault(s => s.FromFormat == current);
            if (step == null) break;

            step.Apply(target);
            target.Format = step.ToFormat;
            current = step.ToFormat;
            applied.Add($"{step.FromFormat}->{step.ToFormat}: {step.Name}");
        }

        return new UpgradeRunResult(
            InitialFormat: initialFormat,
            FinalFormat: current,
            AppliedSteps: applied,
            Upgraded: applied.Count > 0);
    }

    static GlSnapshot CloneSnapshot(GlSnapshot snap)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snap, CloneJsonOpts);
        return JsonSerializer.Deserialize<GlSnapshot>(bytes, CloneJsonOpts)
            ?? throw new ArgumentException(L.T("The snapshot cannot be cloned for an upgrade dry run"));
    }
}
