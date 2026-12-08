using Ledgerline.Api.Endpoints;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Builder;

namespace Ledgerline.Api;

public static class ApiEndpoints
{
    /// Maps all Ledgerline Minimal API endpoint groups onto the ASP.NET Core application.
    public static WebApplication MapLedgerlineApi(this WebApplication app)
    {
        app.Use(ModuleGuard.Check);
        app.MapPlatformApi();
        app.MapGovernanceApi();
        app.MapBankingExtApi();
        app.MapFixedAssetsApi();
        app.MapFilesAndReportsApi();
        app.MapLocalizationAndRatesApi();
        app.MapPlatformExtApi();
        app.MapSearchAndTableApi();
        app.MapAiAndMcpApi();
        app.MapTradeExtApi();
        app.MapWmsApi();
        app.MapProjectsAndResourcesApi();
        app.MapMfgAndServiceApi();
        app.MapInfraRuntimeApi();
        app.MapInfraIoAndTemplatesApi();
        app.MapInfraGovernanceApi();
        app.MapGlApi();
        app.MapInventoryCostApi();
        app.MapFeatureSwitchApi();
        app.MapFinanceApi();
        app.MapPartyCardApi();
        app.MapFinReportApi();
        app.MapOpsApi();
        app.MapNotesAndReturnsApi();
        app.MapBcConfigApi();
        return app;
    }
}
