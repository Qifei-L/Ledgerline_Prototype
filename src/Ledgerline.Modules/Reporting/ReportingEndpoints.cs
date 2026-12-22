using System.Text.Json;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Reporting;

public static class ReportingEndpoints
{
    private static readonly JsonSerializerOptions FilterJsonOptions = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapReportingEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var rep = bookGroup.MapGroup("/reporting").WithTags("Reporting");

        // Generic read-only SQL datasets: supports both V4 React GET query-string contract and structured POST JSON.
        rep.MapGet("/datasets", (ReportingService svc) =>
            Results.Ok(svc.ListDatasets()));

        rep.MapGet("/datasets/{code}", async (
            HttpContext ctx,
            string bookSlug,
            string code,
            [FromQuery(Name = "from_date")] DateOnly? fromDate,
            [FromQuery(Name = "to_date")] DateOnly? toDate,
            [FromQuery(Name = "filters")] string? filtersJson,
            [FromQuery(Name = "group_by")] string? groupByCsv,
            [FromQuery(Name = "sort_by")] string? sortBy,
            [FromQuery(Name = "sort_dir")] string? sortDir,
            [FromQuery(Name = "page")] int? page,
            [FromQuery(Name = "page_size")] int? pageSize,
            ReportingService svc,
            CancellationToken ct) =>
        {
            var query = new DatasetQuery(
                FromDate: fromDate,
                ToDate: toDate,
                Filters: ParseFiltersQuery(filtersJson),
                GroupBy: string.IsNullOrWhiteSpace(groupByCsv)
                    ? null
                    : groupByCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                SortBy: sortBy,
                SortDir: string.IsNullOrWhiteSpace(sortDir) ? "asc" : sortDir,
                Page: page ?? 1,
                PageSize: pageSize ?? 50);

            return Results.Ok(await svc.QueryDatasetAsync(await resolveCaller(ctx, bookSlug, ct), code, query, ct));
        });

        rep.MapPost("/datasets/{code}/query", async (HttpContext ctx, string bookSlug, string code, DatasetQuery query, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.QueryDatasetAsync(await resolveCaller(ctx, bookSlug, ct), code, query, ct)));

        // Domain SQL reports
        rep.MapGet("/cash-flow", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCashFlowStatementAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/comparative-pnl", async (HttpContext ctx, string bookSlug, DateOnly p1From, DateOnly p1To, DateOnly p2From, DateOnly p2To, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetComparativePnlAsync(await resolveCaller(ctx, bookSlug, ct), p1From, p1To, p2From, p2To, ct)));

        rep.MapGet("/vat-return", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVatReturnReportAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/wht-summary", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetWhtSummaryReportAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/ar-aging", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetArAgingAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/ap-aging", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetApAgingAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/bank-position", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBankPositionAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/asset-register", async (HttpContext ctx, string bookSlug, DateOnly? asOf, string? bookCode, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAssetRegisterAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), bookCode ?? "COMPANY", ct)));

        rep.MapGet("/asset-rollforward", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, string? bookCode, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAssetRollforwardAsync(await resolveCaller(ctx, bookSlug, ct), from, to, bookCode ?? "COMPANY", ct)));

        rep.MapGet("/inventory-valuation", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetInventoryValuationAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/inventory-movements", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, int? itemId, string? locationCode, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetInventoryMovementsAsync(await resolveCaller(ctx, bookSlug, ct), from, to, itemId, locationCode, ct)));

        rep.MapGet("/find-entries", async (HttpContext ctx, string bookSlug, int? txNo, string? docNo, DateOnly? postingDate, FindEntriesAuditService svc, CancellationToken ct) =>
            Results.Ok(await svc.FindAsync(await resolveCaller(ctx, bookSlug, ct), txNo, docNo, postingDate, ct)));

        // ── BC & SAP Audit, Reconciliation, Historical Cutoff & Cost Endpoints ──
        rep.MapGet("/ar-gl-reconciliation", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetArGlReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/ap-gl-reconciliation", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetApGlReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/fa-gl-reconciliation", async (HttpContext ctx, string bookSlug, DateOnly? asOf, string? bookCode, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetFaGlReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), bookCode ?? "COMPANY", ct)));

        rep.MapGet("/shipped-not-invoiced", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetShippedNotInvoicedAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/received-not-invoiced", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetReceivedNotInvoicedAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/customer-trial-balance", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCustomerTrialBalanceAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/vendor-trial-balance", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVendorTrialBalanceAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/vat-statement", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVatStatementAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/projected-value", async (HttpContext ctx, string bookSlug, DateOnly? asOf, DateOnly? projectTo, string? bookCode, ReportingService svc, CancellationToken ct) =>
        {
            var baseDate = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var endDate = projectTo ?? baseDate.AddYears(1);
            return Results.Ok(await svc.GetProjectedValueAsync(await resolveCaller(ctx, bookSlug, ct), baseDate, endDate, bookCode ?? "COMPANY", ct));
        });

        rep.MapGet("/production-cost-variance", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetProductionCostVarianceAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/dimension-budget-variance", async (HttpContext ctx, string bookSlug, string budgetName, string dimensionCode, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDimensionBudgetVarianceAsync(await resolveCaller(ctx, bookSlug, ct), budgetName, dimensionCode, from, to, ct)));

        rep.MapGet("/gross-margin", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetGrossMarginAnalysisAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/profitability-analysis", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetGrossMarginAnalysisAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/open-items-as-of", async (HttpContext ctx, string bookSlug, string? subledger, DateOnly? asOf, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetOpenItemsAsOfAsync(await resolveCaller(ctx, bookSlug, ct), subledger ?? "AR", asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/document-journal", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDocumentJournalAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/stock-rollforward", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetStockRollforwardAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/fx-revaluation-report", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetFxRevaluationReportAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        return bookGroup;
    }

    private static List<DatasetFilter>? ParseFiltersQuery(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                return JsonSerializer.Deserialize<List<DatasetFilter>>(raw, FilterJsonOptions);

            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var list = new List<DatasetFilter>();
                foreach (var prop in doc.RootElement.EnumerateObject())
                    list.Add(new DatasetFilter(prop.Name, "eq", prop.Value.Clone()));
                return list;
            }
            throw new ValidationDomainException("Query parameter 'filters' must be a JSON array or object.");
        }
        catch (JsonException ex)
        {
            throw new ValidationDomainException($"Invalid JSON in 'filters' parameter: {ex.Message}");
        }
    }
}
