namespace Ledgerline.Prototypes.GeneralLedger;

/// 存货功能开关: parts of 存货 a book can leave off, from simple use (one warehouse, moving average, quantity adjustments)
/// to the full set. Off = new use is refused; data already there stays. A feature that data still uses can't be turned off.
public enum InvFeature { MultiLocation, ItemTracking, Variants, MultiUom, ItemCharges, CostingMethods, Revaluation, PhysCount, Planning }

/// 档位: one click for the switches above. 自定义 = the switches match no level.
public enum InvLevel { Simple, Standard, Full, Custom }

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

    public static string Text(this InvLevel l) => l switch
    {
        InvLevel.Simple => "简单", InvLevel.Standard => "标准", InvLevel.Full => "完整", _ => "自定义"
    };

    public static InvFeature ParseFeature(string s)
    {
        foreach (var f in Enum.GetValues<InvFeature>())
            if (f.ToString().Equals(s.Trim(), StringComparison.OrdinalIgnoreCase) || f.Text() == s.Trim()) return f;
        throw new ArgumentException($"没有存货功能：{s}（可选：{string.Join(" / ", Enum.GetValues<InvFeature>().Select(x => x.Text()))}）");
    }

    public static InvLevel ParseLevel(string s)
    {
        foreach (var l in new[] { InvLevel.Simple, InvLevel.Standard, InvLevel.Full })
            if (l.ToString().Equals(s.Trim(), StringComparison.OrdinalIgnoreCase) || l.Text() == s.Trim()) return l;
        throw new ArgumentException($"没有档位：{s}（可选：简单 / 标准 / 完整）");
    }

    /// The features a level turns on. 简单: none. 标准: 多仓库、多计量单位、附加费、实物盘点. 完整: all.
    public static HashSet<InvFeature> On(this InvLevel l) => l switch
    {
        InvLevel.Simple => [],
        InvLevel.Standard => [InvFeature.MultiLocation, InvFeature.MultiUom, InvFeature.ItemCharges, InvFeature.PhysCount],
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
    public InvLevel CurrentInvLevel
    {
        get
        {
            var on = Enum.GetValues<InvFeature>().Where(InvFeatureOn).ToHashSet();
            foreach (var l in new[] { InvLevel.Simple, InvLevel.Standard, InvLevel.Full })
                if (on.SetEquals(l.On())) return l;
            return InvLevel.Custom;
        }
    }

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteInvLevel(InvLevel l)
    {
        var on = l.On();
        InvFeaturesOff = Enum.GetValues<InvFeature>().Where(f => !on.Contains(f)).ToList();
    }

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
        static List<string> Names(IEnumerable<string> xs) { var l = xs.ToList(); return l.Count > 5 ? [.. l.Take(5), $"等 {l.Count} 个"] : l; }
        return f switch
        {
            InvFeature.MultiLocation => m.Locations.Count > 1 ? [$"已有 {m.Locations.Count} 个仓库：{string.Join("、", Names(m.Locations.Select(l => l.Name)))}"] : [],
            InvFeature.ItemTracking => Names(m.Items.Where(i => i.Tracking != TrackingCode.None).Select(i => $"商品 {i.Name}（{i.Tracking.Text()}）")),
            InvFeature.Variants => Names(Docs.Where(d => !d.Posted).SelectMany(d => d.Lines).Where(l => !string.IsNullOrEmpty(l.VariantCode))
                .Select(l => $"未过账单据行变体 {l.VariantCode}").Distinct()),
            InvFeature.ItemCharges => Docs.Any(d => d.Lines.Any(l => l.ChargeNo != null)) ? ["已有单据用了附加费"] : [],
            InvFeature.CostingMethods => Names(m.Items.Where(i => i.Costing != CostingMethod.Average).Select(i => $"商品 {i.Name}（{i.Costing.Text()}）")
                .Concat(m.Templates.Where(t => t.Costing != CostingMethod.Average).Select(t => $"商品模板 {t.Code}（{t.Costing.Text()}）"))
                .Concat(m.InvSetup.DefaultCostingMethod != CostingMethod.Average ? [$"存货设置默认成本核算方法（{m.InvSetup.DefaultCostingMethod.Text()}）"] : [])),
            InvFeature.PhysCount => Names(m.PhysCounts.Where(c => c.Status == PhysCountStatus.Open).Select(c => $"未过账的盘点单 {c.No}")),
            _ => []
        };
    }

    /// Turn features on or off together. Every one turned off is checked first (nothing changes if one is still in use);
    /// other: what the caller knows still uses a feature (variants, units of measure).
    public void SetInvFeatures(IReadOnlyDictionary<InvFeature, bool> want, Func<InvFeature, List<string>>? other = null)
    {
        var refused = new List<string>();
        foreach (var (f, on) in want)
        {
            if (on || !M.InvFeatureOn(f)) continue;
            var use = InvFeatureUse(f);
            if (other != null) use.AddRange(other(f));
            if (use.Count > 0) refused.Add($"「{f.Text()}」还在用：{string.Join("；", use)}");
        }
        if (refused.Count > 0) throw new Ledgerline.Domain.Platform.ValidationDomainException($"不能关：{string.Join("。", refused)}");
        foreach (var (f, on) in want)
        {
            if (M.InvFeatureOn(f) == on) continue;
            M.Log("存货功能开关", f.Text(), "启用", on ? "否" : "是", on ? "是" : "否");
            if (on) M.InvFeaturesOff.Remove(f); else M.InvFeaturesOff.Add(f);
        }
    }
}
