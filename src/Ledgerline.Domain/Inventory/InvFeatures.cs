using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// 存货功能开关: parts of 存货 a book can leave off, from simple use (one warehouse, moving average, quantity adjustments)
/// to the full set. Off = new use is refused; data already there stays. A feature that data still uses can't be turned off.
public enum InvFeature { MultiLocation, ItemTracking, Variants, MultiUom, ItemCharges, CostingMethods, Revaluation, PhysCount, Planning }

public static class InvFeatureText
{
    public static string Text(this InvFeature f) => f switch
    {
        InvFeature.MultiLocation => "多仓库与调拨",
        InvFeature.ItemTracking => "批号 / 序列号",
        InvFeature.Variants => "变体",
        InvFeature.MultiUom => "多计量单位",
        InvFeature.ItemCharges => "附加费（到岸成本）",
        InvFeature.CostingMethods => "多种成本方法",
        InvFeature.Revaluation => "库存重估",
        InvFeature.PhysCount => "实物盘点",
        _ => "补货计划"
    };

    public static InvFeature ParseFeature(string s) => FeatureSwitches.Parse<InvFeature>(s, Text, "存货");

    /// The features a level turns on. 简单: none. 标准: 多仓库、多计量单位、附加费、实物盘点. 完整: all.
    public static HashSet<InvFeature> On(FeatureLevel l) => l switch
    {
        FeatureLevel.Simple => [],
        FeatureLevel.Standard => [InvFeature.MultiLocation, InvFeature.MultiUom, InvFeature.ItemCharges, InvFeature.PhysCount],
        _ => Enum.GetValues<InvFeature>().ToHashSet()
    };
}

public partial class BcMaster
{
    /// 存货功能开关: the features turned off in this book (none listed = all on).
    public List<InvFeature> InvFeaturesOff { get; set; } = new();
    public bool InvFeatureOn(InvFeature f) => !InvFeaturesOff.Contains(f);

    /// Refuses when the feature is off.
    public void RequireInvFeature(InvFeature f)
    {
        if (!InvFeatureOn(f))
            throw new Ledgerline.Domain.Platform.ValidationDomainException($"存货设置没有开「{f.Text()}」（在存货设置 · 功能开关里打开）");
    }

    /// The level the switches match, or 自定义.
    public FeatureLevel CurrentInvLevel => FeatureSwitches.LevelOf<InvFeature>(InvFeaturesOff, InvFeatureText.On);

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteInvLevel(FeatureLevel l) => InvFeaturesOff = FeatureSwitches.OffAt<InvFeature>(l, InvFeatureText.On);

    /// 多仓库 off and the book has exactly one warehouse: that one, used when a document names none.
    public int SingleLocationId => !InvFeatureOn(InvFeature.MultiLocation) && Locations.Count == 1 ? Locations[0].Id : 0;

    /// 多种成本方法 off: only 移动平均.
    public void CheckCosting(CostingMethod c, string what)
    {
        if (c != CostingMethod.Average && !InvFeatureOn(InvFeature.CostingMethods))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                $"存货设置没有开「{InvFeature.CostingMethods.Text()}」：{what}只能用移动平均，不能用{c.Text()}");
    }

    /// 批号 / 序列号 off: no tracking code.
    public void CheckTracking(TrackingCode t, string what)
    {
        if (t != TrackingCode.None && !InvFeatureOn(InvFeature.ItemTracking))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                $"存货设置没有开「{InvFeature.ItemTracking.Text()}」：{what}不能设追踪代码「{t.Text()}」");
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
            InvFeature.MultiLocation => m.Locations.Count > 1 ? [$"已有 {m.Locations.Count} 个仓库：{string.Join("、", few(m.Locations.Select(l => l.Name)))}"] : [],
            InvFeature.ItemTracking => few(m.Items.ScanAll().Where(i => i.Tracking != TrackingCode.None).Select(i => $"商品 {i.Name}（{i.Tracking.Text()}）")),
            InvFeature.Variants => few(Docs.Unposted().SelectMany(d => d.Lines).Where(l => !string.IsNullOrEmpty(l.VariantCode))
                .Select(l => $"未过账单据行变体 {l.VariantCode}").Distinct()),
            InvFeature.ItemCharges => Docs.ScanAll().Any(d => d.Lines.Any(l => l.ChargeNo != null)) ? ["已有单据用了附加费"] : [],
            InvFeature.CostingMethods => few(m.Items.ScanAll().Where(i => i.Costing != CostingMethod.Average).Select(i => $"商品 {i.Name}（{i.Costing.Text()}）")
                .Concat(m.Templates.Where(t => t.Costing != CostingMethod.Average).Select(t => $"商品模板 {t.Code}（{t.Costing.Text()}）"))
                .Concat(m.InvSetup.DefaultCostingMethod != CostingMethod.Average ? [$"存货设置默认成本核算方法（{m.InvSetup.DefaultCostingMethod.Text()}）"] : [])),
            InvFeature.PhysCount => few(m.PhysCounts.ScanAll().Where(c => c.Status == PhysCountStatus.Open).Select(c => $"未过账的盘点单 {c.No}")),
            _ => []
        };
    }

    /// Turn features on or off together; other: what the caller knows still uses a feature (variants, units of measure).
    public void SetInvFeatures(IReadOnlyDictionary<InvFeature, bool> want, Func<InvFeature, List<string>>? other = null) =>
        FeatureSwitches.Set(M, M.InvFeaturesOff, want, f => [.. InvFeatureUse(f), .. other?.Invoke(f) ?? []], InvFeatureText.Text, "存货功能开关");
}
