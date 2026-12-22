using Dapper;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record PeriodTrialBalanceRow(
    int AccountId,
    string AccountCode,
    string AccountName,
    string Category,
    decimal OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal NetChange,
    decimal ClosingBalance);

public sealed record GlAccountDetailRow(
    int EntryNo,
    DateOnly PostingDate,
    string DocumentNo,
    string Description,
    decimal DebitAmount,
    decimal CreditAmount,
    decimal Amount,
    decimal RunningBalance);

public sealed record SalesByCustomerRow(
    int CustomerId,
    string CustomerNo,
    string CustomerName,
    int DocumentCount,
    decimal TotalSales,
    decimal OpenBalance);

public sealed record SalesByItemRow(
    int ItemId,
    string ItemNo,
    string Description,
    decimal QuantitySold,
    decimal SalesAmount);

public sealed record PurchasesByVendorRow(
    int VendorId,
    string VendorNo,
    string VendorName,
    int DocumentCount,
    decimal TotalPurchases,
    decimal OpenPayables);

public sealed record ExecutiveKpiReport(
    DateOnly AsOf,
    decimal CashAndBankBalance,
    decimal AccountsReceivable,
    decimal AccountsPayable,
    decimal InventoryValue,
    decimal YtdRevenue,
    decimal YtdExpenses,
    decimal YtdNetIncome);

public sealed record BudgetVsActualRow(
    int AccountId,
    string AccountCode,
    string AccountName,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal Variance,
    decimal VariancePct);

public sealed record ProjectProfitabilityRow(
    int ProjectId,
    string ProjectNo,
    string Description,
    string Status,
    decimal TotalCost,
    decimal TotalRevenue,
    decimal GrossMargin,
    decimal GrossMarginPct);

/// <summary>
/// Extended pure PostgreSQL SQL + Dapper analytical reports using ReadSqlAsync exclusively.
/// </summary>
public sealed class ExtendedSqlReportingService(IBookContextFactory factory)
{
    public Task<List<PeriodTrialBalanceRow>> GetTrialBalanceByPeriodAsync(
        CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    a."Id"       AS AccountId,
                    a."Code"     AS AccountCode,
                    a."Name"     AS AccountName,
                    a."Category"::text AS Category,
                    COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" < @from), 0) AS OpeningBalance,
                    COALESCE(SUM(e."DebitAmount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to), 0) AS PeriodDebit,
                    COALESCE(SUM(e."CreditAmount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to), 0) AS PeriodCredit,
                    COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to), 0) AS NetChange,
                    COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" <= @to), 0) AS ClosingBalance
                FROM gl_account a
                LEFT JOIN gl_entry e ON e."AccountId" = a."Id"
                GROUP BY a."Id", a."Code", a."Name", a."Category"
                HAVING COALESCE(SUM(ABS(e."Amount")) FILTER (WHERE e."PostingDate" <= @to), 0) <> 0
                ORDER BY a."Code";
                """;
            return (await conn.QueryAsync<PeriodTrialBalanceRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<List<GlAccountDetailRow>> GetGlDetailAsync(
        CallerContext caller, int accountId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                WITH opening AS (
                    SELECT COALESCE(SUM("Amount"), 0) AS bal
                    FROM gl_entry
                    WHERE "AccountId" = @accountId AND "PostingDate" < @from
                )
                SELECT
                    e."EntryNo"      AS EntryNo,
                    e."PostingDate"  AS PostingDate,
                    e."DocumentNo"   AS DocumentNo,
                    e."Description"  AS Description,
                    e."DebitAmount"  AS DebitAmount,
                    e."CreditAmount" AS CreditAmount,
                    e."Amount"       AS Amount,
                    (SELECT bal FROM opening) + SUM(e."Amount") OVER (ORDER BY e."PostingDate", e."EntryNo") AS RunningBalance
                FROM gl_entry e
                WHERE e."AccountId" = @accountId
                  AND e."PostingDate" BETWEEN @from AND @to
                ORDER BY e."PostingDate", e."EntryNo";
                """;
            return (await conn.QueryAsync<GlAccountDetailRow>(new CommandDefinition(sql, new { accountId, from, to }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<List<SalesByCustomerRow>> GetSalesByCustomerAsync(
        CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    c."Id"         AS CustomerId,
                    c."CustomerNo" AS CustomerNo,
                    c."Name"       AS CustomerName,
                    COUNT(e."Id")::int AS DocumentCount,
                    COALESCE(SUM(e."Amount") FILTER (WHERE e."Amount" > 0), 0) AS TotalSales,
                    COALESCE(SUM(e."RemainingAmount") FILTER (WHERE e."Open"), 0) AS OpenBalance
                FROM sales_customer c
                LEFT JOIN sales_cust_ledger_entry e
                       ON e."CustomerId" = c."Id"
                      AND NOT e."Reversed"
                      AND e."PostingDate" BETWEEN @from AND @to
                GROUP BY c."Id", c."CustomerNo", c."Name"
                HAVING COUNT(e."Id") > 0
                ORDER BY TotalSales DESC, c."CustomerNo";
                """;
            return (await conn.QueryAsync<SalesByCustomerRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<List<SalesByItemRow>> GetSalesByItemAsync(
        CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    i."Id"          AS ItemId,
                    i."ItemNo"      AS ItemNo,
                    i."Description" AS Description,
                    COALESCE(SUM(CASE WHEN d."DocumentType" = 'CreditMemo' THEN -l."Quantity" ELSE l."Quantity" END), 0)   AS QuantitySold,
                    COALESCE(SUM(CASE WHEN d."DocumentType" = 'CreditMemo' THEN -l."LineNetAmount" ELSE l."LineNetAmount" END), 0) AS SalesAmount
                FROM inv_item i
                JOIN sales_document_line l ON l."ItemId" = i."Id"
                JOIN sales_document d ON d."Id" = l."DocumentId"
                WHERE d."Status" = 'Posted'
                  AND d."DocumentType" IN ('Invoice', 'CreditMemo')
                  AND d."PostingDate" BETWEEN @from AND @to
                GROUP BY i."Id", i."ItemNo", i."Description"
                ORDER BY SalesAmount DESC, i."ItemNo";
                """;
            return (await conn.QueryAsync<SalesByItemRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<List<PurchasesByVendorRow>> GetPurchasesByVendorAsync(
        CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    v."Id"       AS VendorId,
                    v."VendorNo" AS VendorNo,
                    v."Name"     AS VendorName,
                    COUNT(e."Id")::int AS DocumentCount,
                    COALESCE(SUM(-e."Amount") FILTER (WHERE e."Amount" < 0), 0) AS TotalPurchases,
                    COALESCE(SUM(-e."RemainingAmount") FILTER (WHERE e."Open"), 0) AS OpenPayables
                FROM purch_vendor v
                LEFT JOIN purch_vend_ledger_entry e
                       ON e."VendorId" = v."Id"
                      AND NOT e."Reversed"
                      AND e."PostingDate" BETWEEN @from AND @to
                GROUP BY v."Id", v."VendorNo", v."Name"
                HAVING COUNT(e."Id") > 0
                ORDER BY TotalPurchases DESC, v."VendorNo";
                """;
            return (await conn.QueryAsync<PurchasesByVendorRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<ExecutiveKpiReport> GetExecutiveKpisAsync(
        CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var ytdStart = new DateOnly(asOf.Year, 1, 1);
            const string sql = """
                SELECT
                    COALESCE((SELECT SUM(b."Amount") FROM bank_ledger_entry b WHERE b."PostingDate" <= @asOf), 0) AS CashAndBankBalance,
                    COALESCE((SELECT SUM(CASE WHEN c."Open" AND NOT c."Reversed" THEN c."RemainingAmount" WHEN c."Reversed" AND EXISTS (SELECT 1 FROM sales_cust_ledger_entry r WHERE r."TransactionNo" = c."ReversedByTransactionNo" AND r."PostingDate" > @asOf) THEN c."Amount" ELSE 0 END) FROM sales_cust_ledger_entry c WHERE c."PostingDate" <= @asOf), 0) AS AccountsReceivable,
                    COALESCE((SELECT SUM(CASE WHEN v."Open" AND NOT v."Reversed" THEN -v."RemainingAmount" WHEN v."Reversed" AND EXISTS (SELECT 1 FROM purch_vend_ledger_entry r WHERE r."TransactionNo" = v."ReversedByTransactionNo" AND r."PostingDate" > @asOf) THEN -v."Amount" ELSE 0 END) FROM purch_vend_ledger_entry v WHERE v."PostingDate" <= @asOf), 0) AS AccountsPayable,
                    COALESCE((SELECT SUM(v."CostAmountActual") FROM inv_value_entry v WHERE v."PostingDate" <= @asOf), 0) AS InventoryValue,
                    COALESCE((SELECT SUM(-g."Amount") FROM gl_entry g JOIN gl_account a ON a."Id" = g."AccountId" WHERE a."Category" = 'Income' AND g."PostingDate" BETWEEN @ytdStart AND @asOf), 0) AS YtdRevenue,
                    COALESCE((SELECT SUM(g."Amount") FROM gl_entry g JOIN gl_account a ON a."Id" = g."AccountId" WHERE a."IncomeBalance" = 'IncomeStatement' AND a."Category" <> 'Income' AND g."PostingDate" BETWEEN @ytdStart AND @asOf), 0) AS YtdExpenses;
                """;
            var r = await conn.QuerySingleAsync<(decimal Cash, decimal Ar, decimal Ap, decimal Inv, decimal Rev, decimal Exp)>(
                new CommandDefinition(sql, new { asOf, ytdStart }, cancellationToken: ct));
            return new ExecutiveKpiReport(asOf, r.Cash, r.Ar, r.Ap, r.Inv, r.Rev, r.Exp, r.Rev - r.Exp);
        }, ct);

    public Task<List<BudgetVsActualRow>> GetBudgetVsActualAsync(
        CallerContext caller, string budgetName, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                WITH bgt AS (
                    SELECT be."AccountId", COALESCE(SUM(be."Amount"), 0) AS amt
                    FROM gl_budget_entry be
                    JOIN gl_budget b ON b."Id" = be."BudgetId"
                    WHERE UPPER(b."Name") = UPPER(@budgetName)
                      AND be."Date" BETWEEN @from AND @to
                    GROUP BY be."AccountId"
                ),
                act AS (
                    SELECT g."AccountId", COALESCE(SUM(g."Amount"), 0) AS amt
                    FROM gl_entry g
                    WHERE NOT g."Reversed"
                      AND g."PostingDate" BETWEEN @from AND @to
                    GROUP BY g."AccountId"
                )
                SELECT
                    a."Id"   AS AccountId,
                    a."Code" AS AccountCode,
                    a."Name" AS AccountName,
                    COALESCE(bgt.amt, 0) AS BudgetAmount,
                    COALESCE(act.amt, 0) AS ActualAmount,
                    COALESCE(act.amt, 0) - COALESCE(bgt.amt, 0) AS Variance,
                    CASE WHEN COALESCE(bgt.amt, 0) = 0 THEN 0
                         ELSE ROUND(((COALESCE(act.amt, 0) - COALESCE(bgt.amt, 0)) / bgt.amt) * 100, 2) END AS VariancePct
                FROM gl_account a
                LEFT JOIN bgt ON bgt."AccountId" = a."Id"
                LEFT JOIN act ON act."AccountId" = a."Id"
                WHERE bgt."AccountId" IS NOT NULL OR act."AccountId" IS NOT NULL
                ORDER BY a."Code";
                """;
            return (await conn.QueryAsync<BudgetVsActualRow>(new CommandDefinition(sql, new { budgetName, from, to }, cancellationToken: ct))).AsList();
        }, ct);

    public Task<List<ProjectProfitabilityRow>> GetProjectProfitabilityAsync(
        CallerContext caller, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    p."Id"          AS ProjectId,
                    p."ProjectNo"   AS ProjectNo,
                    p."Name" AS Description,
                    p."Status"::text AS Status,
                    COALESCE(SUM(e."TotalCost"), 0)  AS TotalCost,
                    COALESCE(SUM(e."TotalPrice"), 0) AS TotalRevenue,
                    COALESCE(SUM(e."TotalPrice"), 0) - COALESCE(SUM(e."TotalCost"), 0) AS GrossMargin,
                    CASE WHEN COALESCE(SUM(e."TotalPrice"), 0) = 0 THEN 0
                         ELSE ROUND(((COALESCE(SUM(e."TotalPrice"), 0) - COALESCE(SUM(e."TotalCost"), 0)) / SUM(e."TotalPrice")) * 100.0, 2)
                    END AS GrossMarginPct
                FROM prj_project p
                LEFT JOIN prj_ledger_entry e ON e."ProjectId" = p."Id"
                GROUP BY p."Id", p."ProjectNo", p."Name", p."Status"
                ORDER BY p."ProjectNo";
                """;
            return (await conn.QueryAsync<ProjectProfitabilityRow>(new CommandDefinition(sql, cancellationToken: ct))).AsList();
        }, ct);
}

public static class ExtendedSqlReportingEndpoints
{
    public static RouteGroupBuilder MapExtendedSqlReportingEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var rep = bookGroup.MapGroup("/reporting").WithTags("Reporting");

        rep.MapGet("/trial-balance-by-period", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTrialBalanceByPeriodAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/gl-detail", async (HttpContext ctx, string bookSlug, int accountId, DateOnly from, DateOnly to, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetGlDetailAsync(await resolveCaller(ctx, bookSlug, ct), accountId, from, to, ct)));

        rep.MapGet("/sales-by-customer", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSalesByCustomerAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/sales-by-item", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSalesByItemAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/purchases-by-vendor", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetPurchasesByVendorAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));

        rep.MapGet("/executive-kpis", async (HttpContext ctx, string bookSlug, DateOnly? asOf, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetExecutiveKpisAsync(await resolveCaller(ctx, bookSlug, ct), asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));

        rep.MapGet("/budget-vs-actual", async (HttpContext ctx, string bookSlug, string budgetName, DateOnly from, DateOnly to, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBudgetVsActualAsync(await resolveCaller(ctx, bookSlug, ct), budgetName, from, to, ct)));

        rep.MapGet("/project-profitability", async (HttpContext ctx, string bookSlug, ExtendedSqlReportingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetProjectProfitabilityAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        return bookGroup;
    }
}
