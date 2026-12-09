using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// 模块功能开关: parts of 总账, 税务, 生产, 服务, 仓储, 固定资产, 项目 and 审批 a book can leave off (存货 and 往来与购销 have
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
        ModuleFeature.Budget => "预算",
        ModuleFeature.Allocation => "分摊",
        ModuleFeature.ParallelCurrency => "平行币种",
        ModuleFeature.DimensionRules => "维度规则",
        ModuleFeature.Withholding => "预扣税",
        ModuleFeature.TaxMapping => "税务映射规则",
        ModuleFeature.ReverseCharge => "反向征税",
        ModuleFeature.VatReturns => "增值税申报",
        ModuleFeature.Assembly => "组装",
        ModuleFeature.Routings => "工艺路线与工作中心",
        ModuleFeature.Mrp => "MRP 运算",
        ModuleFeature.Subcontracting => "委外加工",
        ModuleFeature.ServiceContracts => "服务合同",
        ModuleFeature.Loaners => "借用机",
        ModuleFeature.Warranty => "保修",
        ModuleFeature.Bins => "库位",
        ModuleFeature.WarehouseActivities => "仓库作业",
        ModuleFeature.MultiDepBooks => "多折旧账簿",
        ModuleFeature.Insurance => "保险",
        ModuleFeature.WriteDown => "减值与增值",
        ModuleFeature.Resources => "资源",
        ModuleFeature.Wip => "在制（WIP）",
        _ => "代理审批人"
    };

    /// The module a feature belongs to, for showing the switches in groups.
    public static string Module(this ModuleFeature f) => f switch
    {
        <= ModuleFeature.DimensionRules => "总账",
        <= ModuleFeature.VatReturns => "税务",
        <= ModuleFeature.Subcontracting => "生产",
        <= ModuleFeature.Warranty => "服务",
        <= ModuleFeature.WarehouseActivities => "仓储",
        <= ModuleFeature.WriteDown => "固定资产",
        <= ModuleFeature.Wip => "项目",
        _ => "审批"
    };

    public static ModuleFeature ParseFeature(string s) => FeatureSwitches.Parse<ModuleFeature>(s, Text, "模块");

    /// The features a level turns on. 简单: none. 标准: 预算、维度规则、预扣税、税务映射规则、增值税申报、组装、服务合同、保修、库位、
    /// 减值与增值、资源、代理审批人. 完整: all.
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
    /// 模块功能开关: the features turned off in this book (none listed = all on).
    public List<ModuleFeature> ModuleFeaturesOff { get; set; } = new();
    public bool ModuleFeatureOn(ModuleFeature f) => !ModuleFeaturesOff.Contains(f);

    /// Refuses when the feature is off.
    public void RequireModuleFeature(ModuleFeature f, string? what = null)
    {
        if (!ModuleFeatureOn(f))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                $"没有开「{f.Module()} · {f.Text()}」{(what == null ? "" : $"：{what}")}（在设置 · 模块功能开关里打开）");
    }

    public FeatureLevel CurrentModuleLevel => FeatureSwitches.LevelOf<ModuleFeature>(ModuleFeaturesOff, ModuleFeatureText.On);

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteModuleLevel(FeatureLevel l) => ModuleFeaturesOff = FeatureSwitches.OffAt<ModuleFeature>(l, ModuleFeatureText.On);
}

public partial class GlBook
{
    /// What in this book still uses a feature (empty = nothing; it can be turned off). The module services (生产, 服务, 仓储,
    /// 固定资产, 项目, 审批, dimension setup) keep their own data, so the caller adds what they hold.
    public List<string> ModuleFeatureUse(ModuleFeature f)
    {
        var m = M;
        var few = FeatureSwitches.Few;
        return f switch
        {
            ModuleFeature.Budget => Budget.Count > 0 ? [$"已有 {Budget.Count} 条预算"] : [],
            ModuleFeature.ParallelCurrency => few(m.ParallelCurrencies.Select(p => $"平行币种 {p.Currency}")),
            ModuleFeature.DimensionRules => few(Info.Where(x => x.Value.Dept != null || x.Value.Project != null).Select(x => $"科目 {m.Code(x.Key)} 的默认维度")
                .Concat(ItemDims.Where(x => x.Value.Dept != null || x.Value.Project != null).Select(x => $"商品 {m.ItemById(x.Key)?.Name} 的默认维度"))
                .Concat(ContactDims.Where(x => x.Value.Dept != null || x.Value.Project != null).Select(x => $"往来方 {m.ContactById(x.Key)?.Name} 的默认维度"))
                .Concat(m.Contacts.Where(c => c.DimRules.Count > 0).Select(c => $"往来方 {c.Name} 的维度过账规则"))),
            ModuleFeature.Withholding => few(m.Taxes.Where(t => t.IsWithholding && !t.Blocked).Select(t => $"预扣税税码 {t.Code}（先冻结）")),
            ModuleFeature.TaxMapping => few(m.FiscalPositions.Select(p => $"税务映射规则 {p.Code}")),
            ModuleFeature.ReverseCharge => few(m.Taxes.Where(t => t.IsReverseCharge && !t.Blocked).Select(t => $"反向征税税码 {t.Code}（先冻结）")),
            ModuleFeature.VatReturns => few(VatReturns.Where(r => r.Status != VatReturnStatus.Submitted).Select(r => $"未提交的申报表 {r.No}")),
            ModuleFeature.Assembly => m.Boms.Count > 0 ? [$"已有 {m.Boms.Count} 个组装物料清单"] : [],
            _ => []
        };
    }

    /// Turn features on or off together; other: what the module services know still uses a feature.
    public void SetModuleFeatures(IReadOnlyDictionary<ModuleFeature, bool> want, Func<ModuleFeature, List<string>>? other = null) =>
        FeatureSwitches.Set(M, M.ModuleFeaturesOff, want, f => [.. ModuleFeatureUse(f), .. other?.Invoke(f) ?? []], ModuleFeatureText.Text, "模块功能开关");
}
