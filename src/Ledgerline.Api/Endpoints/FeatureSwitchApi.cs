using Ledgerline.Api;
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Local API for the 往来与购销功能开关 (应收应付 + 销售采购): one feature, or a level (简单 / 标准 / 完整) for all of them.
public static class FeatureSwitchApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

    public record TradeFeaturesReq(string? Level = null, string? Feature = null, bool? On = null);

    static object TradeFeaturesOut(GlBook gl, Func<TradeFeature, List<string>> other) => new
    {
        level = gl.M.CurrentTradeLevel.ToString(),
        levelName = gl.M.CurrentTradeLevel.Text(),
        features = Enum.GetValues<TradeFeature>().Select(f => new
        {
            feature = f.ToString(), name = f.Text(), on = gl.M.TradeFeatureOn(f),
            inUse = gl.TradeFeatureUse(f).Concat(other(f)).ToList()
        }).ToList()
    };

    public static void MapFeatureSwitchApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/setup/trade-features", (HttpContext http, MultiBookManager books, TradeExtService ext) =>
        {
            var bookId = books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Record.Id;
            return Do(http, Permissions.SettingsRead, gl => TradeFeaturesOut(gl, f => ext.TradeFeatureUse(bookId, f)));
        });
        api.MapPut("/setup/trade-features", (HttpContext http, TradeFeaturesReq r, MultiBookManager books, TradeExtService ext) =>
        {
            var bookId = books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Record.Id;
            return WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
            {
                var want = FeatureSwitches.Want<TradeFeature>(r.Level, r.Feature, r.On, TradeFeatureText.On, TradeFeatureText.Text, "往来与购销");
                gl.SetTradeFeatures(want, f => ext.TradeFeatureUse(bookId, f));
                return TradeFeaturesOut(gl, f => ext.TradeFeatureUse(bookId, f));
            });
        });

        api.MapGet("/setup/module-features", (HttpContext http, MultiBookManager books, [AsParameters] ModuleServices s) =>
        {
            var bookId = books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Record.Id;
            return Do(http, Permissions.SettingsRead, gl => ModuleFeaturesOut(gl, f => s.Use(bookId, f)));
        });
        api.MapPut("/setup/module-features", (HttpContext http, TradeFeaturesReq r, MultiBookManager books, [AsParameters] ModuleServices s) =>
        {
            var bookId = books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Record.Id;
            return WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
            {
                var want = FeatureSwitches.Want<ModuleFeature>(r.Level, r.Feature, r.On, ModuleFeatureText.On, ModuleFeatureText.Text, "模块");
                gl.SetModuleFeatures(want, f => s.Use(bookId, f));
                return ModuleFeaturesOut(gl, f => s.Use(bookId, f));
            });
        });
    }

    static object ModuleFeaturesOut(GlBook gl, Func<ModuleFeature, List<string>> other) => new
    {
        level = gl.M.CurrentModuleLevel.ToString(),
        levelName = gl.M.CurrentModuleLevel.Text(),
        features = Enum.GetValues<ModuleFeature>().Select(f => new
        {
            feature = f.ToString(), module = f.Module(), name = f.Text(), on = gl.M.ModuleFeatureOn(f),
            inUse = gl.ModuleFeatureUse(f).Concat(other(f)).ToList()
        }).ToList()
    };

    /// The module services that keep data outside the book; each says what still uses a 模块功能.
    public sealed record ModuleServices(
        ManufacturingService Mfg, ServiceManagementService Svc, WmsService Wms, FixedAssetService Fa,
        ProjectAndResourceService Proj, ApprovalService Approvals, BcConfigService Bc)
    {
        public List<string> Use(int bookId, ModuleFeature f)
        {
            var rows = Mfg.ModuleFeatureUse(bookId, f)
                .Concat(Svc.ModuleFeatureUse(bookId, f))
                .Concat(Wms.ModuleFeatureUse(bookId, f))
                .Concat(Fa.ModuleFeatureUse(bookId, f))
                .Concat(Proj.ModuleFeatureUse(bookId, f))
                .Concat(Bc.ModuleFeatureUse(bookId, f)).ToList();
            if (f == ModuleFeature.ApprovalDelegates)
            {
                var today = DateTime.UtcNow.Date;
                rows.AddRange(FeatureSwitches.Few(Approvals.ListDelegates(bookId)
                    .Where(d => d.Active && d.ToDate.Date >= today)
                    .Select(d => $"代理审批（到 {d.ToDate:yyyy-MM-dd}）")));
            }
            return rows;
        }
    }
}
