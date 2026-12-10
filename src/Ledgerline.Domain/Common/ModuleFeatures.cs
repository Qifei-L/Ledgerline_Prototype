using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Module feature switches: parts of G/L, tax, manufacturing, service, warehouse, fixed assets, projects and approval that a book can leave off (inventory and party and trade have
/// their own groups). Off = new use is refused; data already there stays. A feature that data still uses can't be turned off.
/// A feature of a module that is off is not reachable anyway; its switch only matters once the module is on.
public enum ModuleFeature
{
    Budget, Allocation, ParallelCurrency, DimensionRules,
    Withholding, TaxMapping, ReverseCharge, VatReturns,
    Assembly, Routings, Mrp, Subcontracting,
    ServiceContracts, Loaners, Warranty,
    Bins, WarehouseActivities,
    MultiDepBooks, Insurance, WriteDown,
    Resources, Wip,
    ApprovalDelegates
}

public static class ModuleFeatureText
{
    public static string Text(this ModuleFeature f) => f switch
    {
        ModuleFeature.Budget => L.T("Budget"),
        ModuleFeature.Allocation => L.T("Allocations"),
        ModuleFeature.ParallelCurrency => L.T("Parallel currency"),
        ModuleFeature.DimensionRules => L.T("Dimension rules"),
        ModuleFeature.Withholding => L.T("Withholding tax"),
        ModuleFeature.TaxMapping => L.T("Tax mapping rules"),
        ModuleFeature.ReverseCharge => L.T("Reverse charge"),
        ModuleFeature.VatReturns => L.T("VAT returns"),
        ModuleFeature.Assembly => L.T("Assembly"),
        ModuleFeature.Routings => L.T("Routings and work centers"),
        ModuleFeature.Mrp => L.T("MRP run"),
        ModuleFeature.Subcontracting => L.T("Subcontracting"),
        ModuleFeature.ServiceContracts => L.T("Service contracts"),
        ModuleFeature.Loaners => L.T("Loaner equipment"),
        ModuleFeature.Warranty => L.T("Warranty"),
        ModuleFeature.Bins => L.T("Bins"),
        ModuleFeature.WarehouseActivities => L.T("Warehouse operations"),
        ModuleFeature.MultiDepBooks => L.T("Multiple depreciation books"),
        ModuleFeature.Insurance => L.T("Insurance"),
        ModuleFeature.WriteDown => L.T("Impairment and appreciation"),
        ModuleFeature.Resources => L.T("Resources"),
        ModuleFeature.Wip => L.T("Work in process (WIP)"),
        _ => L.T("Delegate approvers")
    };

    /// The module a feature belongs to, for showing the switches in groups.
    public static string Module(this ModuleFeature f) => f switch
    {
        <= ModuleFeature.DimensionRules => L.T("General ledger"),
        <= ModuleFeature.VatReturns => L.T("Tax"),
        <= ModuleFeature.Subcontracting => L.T("Manufacturing"),
        <= ModuleFeature.Warranty => L.T("Service"),
        <= ModuleFeature.WarehouseActivities => L.T("Warehousing"),
        <= ModuleFeature.WriteDown => L.T("Fixed assets"),
        <= ModuleFeature.Wip => L.T("Project"),
        _ => L.T("Approvals")
    };

    public static ModuleFeature ParseFeature(string s) => FeatureSwitches.Parse<ModuleFeature>(s, Text, L.T("Module"));

    /// The features a level turns on. Simple: none. Standard: budgets, dimension rules, withholding tax, tax mapping rules, VAT returns, assembly, service contracts, warranty, bins,
    /// impairment and appreciation, resources, approval delegates. Full: all.
    public static HashSet<ModuleFeature> On(FeatureLevel l) => l switch
    {
        FeatureLevel.Simple => [],
        FeatureLevel.Standard => [ModuleFeature.Budget, ModuleFeature.DimensionRules, ModuleFeature.Withholding, ModuleFeature.TaxMapping,
            ModuleFeature.VatReturns, ModuleFeature.Assembly, ModuleFeature.ServiceContracts, ModuleFeature.Warranty, ModuleFeature.Bins,
            ModuleFeature.WriteDown, ModuleFeature.Resources, ModuleFeature.ApprovalDelegates],
        _ => Enum.GetValues<ModuleFeature>().ToHashSet()
    };
}

public partial class BcMaster
{
    /// Module feature switches: the features turned off in this book (none listed = all on).
    public List<ModuleFeature> ModuleFeaturesOff { get; set; } = new();
    public bool ModuleFeatureOn(ModuleFeature f) => !ModuleFeaturesOff.Contains(f);

    /// Refuses when the feature is off.
    public void RequireModuleFeature(ModuleFeature f, string? what = null)
    {
        if (!ModuleFeatureOn(f))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                L.T("Feature \"{0} · {1}\" is not turned on{2} (turn it on under Settings · Module feature switches)", f.Module(), f.Text(), (what == null ? "" : L.T(": {0}", what))));
    }

    public FeatureLevel CurrentModuleLevel => FeatureSwitches.LevelOf<ModuleFeature>(ModuleFeaturesOff, ModuleFeatureText.On);

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteModuleLevel(FeatureLevel l) => ModuleFeaturesOff = FeatureSwitches.OffAt<ModuleFeature>(l, ModuleFeatureText.On);
}

public partial class GlBook
{
    /// What in this book still uses a feature (empty = nothing; it can be turned off). The module services (manufacturing, service, warehouse,
    /// fixed assets, projects, approval, dimension setup) keep their own data, so the caller adds what they hold.
    public List<string> ModuleFeatureUse(ModuleFeature f)
    {
        var m = M;
        var few = FeatureSwitches.Few;
        return f switch
        {
            ModuleFeature.Budget => Budget.Count > 0 ? [L.T("Already has {0} budgets", Budget.Count)] : [],
            ModuleFeature.ParallelCurrency => few(m.ParallelCurrencies.Select(p => L.T("Parallel currency {0}", p.Currency))),
            ModuleFeature.DimensionRules => few(Info.Where(x => x.Value.Dept != null || x.Value.Project != null).Select(x => L.T("Default dimensions of account {0}", m.Code(x.Key)))
                .Concat(ItemDims.ScanAll().Where(x => x.Value.Dept != null || x.Value.Project != null).Select(x => L.T("Default dimensions of item {0}", m.ItemById(x.Key)?.Name)))
                .Concat(ContactDims.ScanAll().Where(x => x.Value.Dept != null || x.Value.Project != null).Select(x => L.T("Default dimensions of customer/vendor {0}", m.ContactById(x.Key)?.Name)))
                .Concat(m.Contacts.ScanAll().Where(c => c.DimRules.Count > 0).Select(c => L.T("Dimension posting rules of customer/vendor {0}", c.Name)))),
            ModuleFeature.Withholding => few(m.Taxes.Where(t => t.IsWithholding && !t.Blocked).Select(t => L.T("Withholding tax code {0} (freeze it first)", t.Code))),
            ModuleFeature.TaxMapping => few(m.FiscalPositions.Select(p => L.T("Tax mapping rule {0}", p.Code))),
            ModuleFeature.ReverseCharge => few(m.Taxes.Where(t => t.IsReverseCharge && !t.Blocked).Select(t => L.T("Reverse charge tax code {0} (freeze it first)", t.Code))),
            ModuleFeature.VatReturns => few(VatReturns.NotSubmitted().Select(r => L.T("Unsubmitted VAT return {0}", r.No))),
            ModuleFeature.Assembly => m.Boms.Count > 0 ? [L.T("Already has {0} assembly bills of materials", m.Boms.Count)] : [],
            _ => []
        };
    }

    /// Turn features on or off together; other: what the module services know still uses a feature.
    public void SetModuleFeatures(IReadOnlyDictionary<ModuleFeature, bool> want, Func<ModuleFeature, List<string>>? other = null) =>
        FeatureSwitches.Set(M, M.ModuleFeaturesOff, want, f => [.. ModuleFeatureUse(f), .. other?.Invoke(f) ?? []], ModuleFeatureText.Text, L.T("Module feature switches"));
}
