using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Inventory feature switches: parts of inventory a book can leave off, from simple use (one warehouse, moving average, quantity adjustments)
/// to the full set. Off = new use is refused; data already there stays. A feature that data still uses can't be turned off.
public enum InvFeature { MultiLocation, ItemTracking, Variants, MultiUom, ItemCharges, CostingMethods, Revaluation, PhysCount, Planning }

public static class InvFeatureText
{
    public static string Text(this InvFeature f) => f switch
    {
        InvFeature.MultiLocation => L.T("Multiple warehouses and transfers"),
        InvFeature.ItemTracking => L.T("Lot no. / serial no."),
        InvFeature.Variants => L.T("Variants"),
        InvFeature.MultiUom => L.T("Multiple units of measure"),
        InvFeature.ItemCharges => L.T("Item charges (landed cost)"),
        InvFeature.CostingMethods => L.T("Multiple costing methods"),
        InvFeature.Revaluation => L.T("Stock revaluation"),
        InvFeature.PhysCount => L.T("Physical count"),
        _ => L.T("Replenishment plans")
    };

    public static InvFeature ParseFeature(string s) => FeatureSwitches.Parse<InvFeature>(s, Text, L.T("Inventory"));

    /// The features a level turns on. Simple: none. Standard: multiple warehouses, multiple units of measure, additional fees, physical counts. Full: all.
    public static HashSet<InvFeature> On(FeatureLevel l) => l switch
    {
        FeatureLevel.Simple => [],
        FeatureLevel.Standard => [InvFeature.MultiLocation, InvFeature.MultiUom, InvFeature.ItemCharges, InvFeature.PhysCount],
        _ => Enum.GetValues<InvFeature>().ToHashSet()
    };
}

public partial class BcMaster
{
    /// Inventory feature switches: the features turned off in this book (none listed = all on).
    public List<InvFeature> InvFeaturesOff { get; set; } = new();
    public bool InvFeatureOn(InvFeature f) => !InvFeaturesOff.Contains(f);

    /// Refuses when the feature is off.
    public void RequireInvFeature(InvFeature f)
    {
        if (!InvFeatureOn(f))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Inventory setup does not have \"{0}\" on (turn it on under Inventory setup · Feature switches)", f.Text()));
    }

    /// The level the switches match, or Custom.
    public FeatureLevel CurrentInvLevel => FeatureSwitches.LevelOf<InvFeature>(InvFeaturesOff, InvFeatureText.On);

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteInvLevel(FeatureLevel l) => InvFeaturesOff = FeatureSwitches.OffAt<InvFeature>(l, InvFeatureText.On);

    /// Multiple warehouses off and the book has exactly one warehouse: that one, used when a document names none.
    public int SingleLocationId => !InvFeatureOn(InvFeature.MultiLocation) && Locations.Count == 1 ? Locations[0].Id : 0;

    /// Multiple costing methods off: only moving average.
    public void CheckCosting(CostingMethod c, string what)
    {
        if (c != CostingMethod.Average && !InvFeatureOn(InvFeature.CostingMethods))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                L.T("Inventory setup does not have \"{0}\" on: {1} can only use average cost, not {2}", InvFeature.CostingMethods.Text(), what, c.Text()));
    }

    /// Lot / serial numbers off: no tracking code.
    public void CheckTracking(TrackingCode t, string what)
    {
        if (t != TrackingCode.None && !InvFeatureOn(InvFeature.ItemTracking))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                L.T("Inventory setup does not have \"{0}\" on: {1} cannot have tracking code \"{2}\"", InvFeature.ItemTracking.Text(), what, t.Text()));
    }
}

public partial class GlBook
{
    /// What in this book still uses a feature (empty = nothing; it can be turned off). Variants and units of measure live in
    /// the setup service, so its caller adds those.
    public List<string> InvFeatureUse(InvFeature f)
    {
        var m = M;
        var few = FeatureSwitches.Few;
        return f switch
        {
            InvFeature.MultiLocation => m.Locations.Count > 1 ? [L.T("Already has {0} warehouses: {1}", m.Locations.Count, string.Join(L.T(" / "), few(m.Locations.Select(l => l.Name))))] : [],
            InvFeature.ItemTracking => few(m.Items.ScanAll().Where(i => i.Tracking != TrackingCode.None).Select(i => L.T("Item {0} ({1})", i.Name, i.Tracking.Text()))),
            InvFeature.Variants => few(Docs.Unposted().SelectMany(d => d.Lines).Where(l => !string.IsNullOrEmpty(l.VariantCode))
                .Select(l => L.T("Variant {0} on unposted document lines", l.VariantCode)).Distinct()),
            InvFeature.ItemCharges => Docs.ScanAll().Any(d => d.Lines.Any(l => l.ChargeNo != null)) ? [L.T("Item charges are used on existing documents")] : [],
            InvFeature.CostingMethods => few(m.Items.ScanAll().Where(i => i.Costing != CostingMethod.Average).Select(i => L.T("Item {0} ({1})", i.Name, i.Costing.Text()))
                .Concat(m.Templates.Where(t => t.Costing != CostingMethod.Average).Select(t => L.T("Item template {0} ({1})", t.Code, t.Costing.Text())))
                .Concat(m.InvSetup.DefaultCostingMethod != CostingMethod.Average ? [L.T("Inventory setup default costing method ({0})", m.InvSetup.DefaultCostingMethod.Text())] : [])),
            InvFeature.PhysCount => few(m.PhysCounts.ScanAll().Where(c => c.Status == PhysCountStatus.Open).Select(c => L.T("Unposted count sheet {0}", c.No))),
            _ => []
        };
    }

    /// Turn features on or off together; other: what the caller knows still uses a feature (variants, units of measure).
    public void SetInvFeatures(IReadOnlyDictionary<InvFeature, bool> want, Func<InvFeature, List<string>>? other = null) =>
        FeatureSwitches.Set(M, M.InvFeaturesOff, want, f => [.. InvFeatureUse(f), .. other?.Invoke(f) ?? []], InvFeatureText.Text, L.T("Inventory feature switches"));
}
