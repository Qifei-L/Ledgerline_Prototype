using Ledgerline.Api;
using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Api.Endpoints;

/// Local API for the party and trade feature switches and the module feature switches (one feature, or a level Simple / Standard / Full for all of them):
/// only forwards to FeatureSwitchApp.
public static class FeatureSwitchApi
{
    public static void MapFeatureSwitchApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/setup/trade-features", (HttpContext http, FeatureSwitchApp fs) => ApiExecutor.App(http, c => fs.TradeFeatures(c)));
        api.MapPut("/setup/trade-features", (HttpContext http, FeaturesReq r, FeatureSwitchApp fs) => ApiExecutor.App(http, c => fs.SetTradeFeatures(c, r)));
        api.MapGet("/setup/module-features", (HttpContext http, FeatureSwitchApp fs) => ApiExecutor.App(http, c => fs.ModuleFeatures(c)));
        api.MapPut("/setup/module-features", (HttpContext http, FeaturesReq r, FeatureSwitchApp fs) => ApiExecutor.App(http, c => fs.SetModuleFeatures(c, r)));
    }
}
