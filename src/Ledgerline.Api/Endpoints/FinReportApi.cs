using Ledgerline.Api;
using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Local API for financial reports (definitions are edited here only; the pages are read-only): only forwards to FinReportApp.
public static class FinReportApi
{
    public static void MapFinReportApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/financial-reports", (HttpContext http, FinReportApp fr) => ApiExecutor.App(http, c => fr.Reports(c)));
        api.MapGet("/financial-reports/{name}", (HttpContext http, string name, FinReportApp fr) => ApiExecutor.App(http, c => fr.Report(c, name)));
        api.MapPut("/financial-reports/{name}", (HttpContext http, string name, FrReportReq r, FinReportApp fr) => ApiExecutor.App(http, c => fr.PutReport(c, name, r)));
        api.MapPost("/financial-reports/{name}/copy", (HttpContext http, string name, FrCopyReq r, FinReportApp fr) => ApiExecutor.App(http, c => fr.CopyReport(c, name, r)));
        api.MapGet("/financial-reports/{name}/run", (HttpContext http, string name, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project, FinReportApp fr) =>
            ApiExecutor.App(http, c => fr.Run(c, name, from, to, closingDate, dept, project)));
        api.MapGet("/financial-reports/{name}/drill", (HttpContext http, string name, string row, string column, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project, FinReportApp fr) =>
            ApiExecutor.App(http, c => fr.Drill(c, name, row, column, from, to, closingDate, dept, project)));
        api.MapGet("/row-definitions", (HttpContext http, FinReportApp fr) => ApiExecutor.App(http, c => fr.RowDefinitions(c)));
        api.MapPut("/row-definitions/{name}", (HttpContext http, string name, FrRowDefReq r, FinReportApp fr) => ApiExecutor.App(http, c => fr.PutRowDefinition(c, name, r)));
        api.MapPost("/row-definitions/{name}/copy", (HttpContext http, string name, FrCopyReq r, FinReportApp fr) => ApiExecutor.App(http, c => fr.CopyRowDefinition(c, name, r)));
        api.MapGet("/column-definitions", (HttpContext http, FinReportApp fr) => ApiExecutor.App(http, c => fr.ColumnDefinitions(c)));
        api.MapPut("/column-definitions/{name}", (HttpContext http, string name, FrColDefReq r, FinReportApp fr) => ApiExecutor.App(http, c => fr.PutColumnDefinition(c, name, r)));
        api.MapPost("/column-definitions/{name}/copy", (HttpContext http, string name, FrCopyReq r, FinReportApp fr) => ApiExecutor.App(http, c => fr.CopyColumnDefinition(c, name, r)));
    }
}
