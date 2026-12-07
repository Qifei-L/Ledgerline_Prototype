using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Builder;

namespace Ledgerline.Api;

public static class ApiEndpoints
{
    /// Maps all Ledgerline Minimal API endpoint groups onto the ASP.NET Core application.
    public static WebApplication MapLedgerlineApi(this WebApplication app)
    {
        app.MapGlApi();
        app.MapInventoryCostApi();
        app.MapFinanceApi();
        app.MapPartyCardApi();
        app.MapFinReportApi();
        app.MapOpsApi();
        return app;
    }
}
