using Ledgerline.Application.BcConfig;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Manufacturing;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Projects;
using Ledgerline.Application.Service;
using Ledgerline.Application.TradeExt;
using Ledgerline.Application.Wms;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public record FeaturesReq(string? Level = null, string? Feature = null, bool? On = null);

public sealed record TradeFeaturesView(string Level, string LevelName, IReadOnlyList<TradeFeatureView> Features);
public sealed record TradeFeatureView(string Feature, string Name, bool On, IReadOnlyList<string> InUse);
public sealed record ModuleFeaturesView(string Level, string LevelName, IReadOnlyList<ModuleFeatureView> Features);
public sealed record ModuleFeatureView(string Feature, string Module, string Name, bool On, IReadOnlyList<string> InUse);

/// Party and trade feature switches (receivables / payables + sales / purchases) and module feature switches: one feature, or one level (Simple / Standard / Full) to set them all at once.
/// Before turning off a feature, check what still uses it: what is in the ledger, plus what is in the module services (manufacturing, service, warehouse, fixed assets, projects, approval, BC setup).
public sealed class FeatureSwitchApp(
    BookCommandExecutor exec, TradeExtService ext, ManufacturingService mfg, ServiceManagementService svc, WmsService wms,
    FixedAssetService fa, ProjectAndResourceService proj, ApprovalService approvals, BcConfigService bc)
{
    // ---------- Party and trade ----------

    public TradeFeaturesView TradeFeatures(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Trade(gl, f => ext.TradeFeatureUse(c.BookId, f)));

    public TradeFeaturesView SetTradeFeatures(Caller c, FeaturesReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupTradeFeaturesChanged, gl =>
        {
            var want = FeatureSwitches.Want<TradeFeature>(r.Level, r.Feature, r.On, TradeFeatureText.On, TradeFeatureText.Text, L.T("Customers/vendors and sales/purchases"));
            gl.SetTradeFeatures(want, f => ext.TradeFeatureUse(c.BookId, f));
            return Trade(gl, f => ext.TradeFeatureUse(c.BookId, f));
        }, _ => r.Level ?? $"{r.Feature} {(r.On == true ? "on" : "off")}");

    static TradeFeaturesView Trade(GlBook gl, Func<TradeFeature, List<string>> other) => new(
        gl.M.CurrentTradeLevel.ToString(), gl.M.CurrentTradeLevel.Text(),
        Enum.GetValues<TradeFeature>().Select(f => new TradeFeatureView(f.ToString(), f.Text(), gl.M.TradeFeatureOn(f),
            gl.TradeFeatureUse(f).Concat(other(f)).ToList())).ToList());

    // ---------- Module features ----------

    public ModuleFeaturesView ModuleFeatures(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Modules(gl, f => ModuleUse(c.BookId, f)));

    public ModuleFeaturesView SetModuleFeatures(Caller c, FeaturesReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupModuleFeaturesChanged, gl =>
        {
            var want = FeatureSwitches.Want<ModuleFeature>(r.Level, r.Feature, r.On, ModuleFeatureText.On, ModuleFeatureText.Text, L.T("Module"));
            gl.SetModuleFeatures(want, f => ModuleUse(c.BookId, f));
            return Modules(gl, f => ModuleUse(c.BookId, f));
        }, _ => r.Level ?? $"{r.Feature} {(r.On == true ? "on" : "off")}");

    static ModuleFeaturesView Modules(GlBook gl, Func<ModuleFeature, List<string>> other) => new(
        gl.M.CurrentModuleLevel.ToString(), gl.M.CurrentModuleLevel.Text(),
        Enum.GetValues<ModuleFeature>().Select(f => new ModuleFeatureView(f.ToString(), f.Module(), f.Text(), gl.M.ModuleFeatureOn(f),
            gl.ModuleFeatureUse(f).Concat(other(f)).ToList())).ToList());

    /// What in the module services still uses this module feature (the data that is not in the ledger).
    List<string> ModuleUse(int bookId, ModuleFeature f)
    {
        var rows = mfg.ModuleFeatureUse(bookId, f)
            .Concat(svc.ModuleFeatureUse(bookId, f))
            .Concat(wms.ModuleFeatureUse(bookId, f))
            .Concat(fa.ModuleFeatureUse(bookId, f))
            .Concat(proj.ModuleFeatureUse(bookId, f))
            .Concat(bc.ModuleFeatureUse(bookId, f)).ToList();
        if (f == ModuleFeature.ApprovalDelegates)
        {
            var today = DateTime.UtcNow.Date;
            rows.AddRange(FeatureSwitches.Few(approvals.ListDelegates(bookId)
                .Where(d => d.Active && d.ToDate.Date >= today)
                .Select(d => L.T("Delegated approval (until {0:yyyy-MM-dd})", d.ToDate))));
        }
        return rows;
    }
}
