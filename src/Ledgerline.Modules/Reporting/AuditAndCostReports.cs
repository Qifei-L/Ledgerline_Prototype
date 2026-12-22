using Dapper;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Security;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record SubledgerGlReconRow(
    string GroupCode,
    string GroupName,
    int GlAccountId,
    string GlAccountCode,
    string GlAccountName,
    decimal SubledgerBalance,
    decimal GlBalance,
    decimal Variance);

public sealed record SubledgerGlReconReport(
    string Subledger,
    DateOnly AsOfDate,
    decimal TotalSubledger,
    decimal TotalGl,
    decimal Variance,
    bool IsBalanced,
    List<SubledgerGlReconRow> Rows);

public sealed record TradeAccrualCutoffRow(
    int EntryNo,
    DateOnly PostingDate,
    string DocumentNo,
    string ItemNo,
    string ItemDescription,
    string LocationCode,
    decimal Quantity,
    decimal ExpectedCostAmount,
    decimal ExpectedSalesAmount);

public sealed record SubledgerTrialBalanceRow(
    int PartyId,
    string PartyNo,
    string PartyName,
    decimal OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal ClosingBalance);

public sealed record VatStatementRow(
    string TaxTypeCode,
    string Direction,
    string BusCode,
    string ProdCode,
    int EntryCount,
    decimal BaseAmount,
    decimal VatAmount);

public sealed record FaProjectedValueRow(
    int FixedAssetId,
    string AssetNo,
    string Description,
    string BookCode,
    decimal AcquisitionCost,
    decimal CurrentAccumDepr,
    decimal CurrentNbv,
    decimal ProjectedDepr,
    decimal ProjectedNbv);

public sealed record ProductionCostVarianceRow(
    int ProductionOrderId,
    string OrderNo,
    string ItemNo,
    string Status,
    decimal PlannedQuantity,
    decimal FinishedQuantity,
    decimal StandardCost,
    decimal ActualCost,
    decimal CostVariance,
    decimal VariancePct);

public sealed record DimensionBudgetVarianceRow(
    string DimensionCode,
    string DimensionValueCode,
    string AccountCode,
    string AccountName,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal Variance,
    decimal VariancePct);

public sealed record GrossMarginAnalysisRow(
    string DimensionKey,
    string DimensionLabel,
    decimal Revenue,
    decimal Cogs,
    decimal GrossMargin,
    decimal GrossMarginPct);

public sealed record HistoricalOpenItemRow(
    string Subledger,
    int EntryNo,
    string PartyNo,
    string PartyName,
    DateOnly PostingDate,
    DateOnly? DueDate,
    string DocumentType,
    string DocumentNo,
    string CurrencyCode,
    decimal OriginalAmount,
    decimal OpenAmountAsOf);

public sealed record CompactDocumentJournalRow(
    int TransactionNo,
    DateOnly PostingDate,
    string DocumentNo,
    string SourceCode,
    int LineCount,
    decimal TotalDebit,
    decimal TotalCredit,
    string Description);

public sealed record StockRollforwardRow(
    int ItemId,
    string ItemNo,
    string Description,
    decimal OpeningQty,
    decimal OpeningValue,
    decimal ReceiptQty,
    decimal ReceiptValue,
    decimal IssueQty,
    decimal IssueValue,
    decimal ClosingQty,
    decimal ClosingValue);

public sealed record FxRevaluationAuditRow(
    int TransactionNo,
    DateOnly PostingDate,
    string DocumentNo,
    string AccountCode,
    string AccountName,
    string CurrencyCode,
    decimal GainLossLcy,
    string Description);

internal sealed class DapperDateOnlyTypeHandler : SqlMapper.TypeHandler<DateOnly>
{
    public override void SetValue(System.Data.IDbDataParameter parameter, DateOnly value)
    {
        parameter.DbType = System.Data.DbType.Date;
        parameter.Value = value;
    }

    public override DateOnly Parse(object value) => value switch
    {
        DateOnly d => d,
        DateTime dt => DateOnly.FromDateTime(dt),
        string s => DateOnly.Parse(s),
        _ => DateOnly.FromDateTime(Convert.ToDateTime(value))
    };
}

internal static class AuditAndCostReports
{
    static AuditAndCostReports()
    {
        SqlMapper.AddTypeHandler(new DapperDateOnlyTypeHandler());
    }
    public static async Task<SubledgerGlReconReport> GetArGlReconciliationAsync(NpgsqlConnection conn, DateOnly asOf, CancellationToken ct)
    {
        const string sql = """
            WITH sub AS (
                SELECT c."PostingGroupCode" AS grp, COALESCE(SUM(e."Amount"), 0) AS bal
                FROM sales_cust_ledger_entry e
                JOIN sales_customer c ON c."Id" = e."CustomerId"
                WHERE e."PostingDate" <= @asOf
                GROUP BY c."PostingGroupCode"
            ),
            gl AS (
                SELECT e."AccountId", COALESCE(SUM(e."Amount"), 0) AS bal
                FROM gl_entry e
                WHERE e."PostingDate" <= @asOf
                GROUP BY e."AccountId"
            )
            SELECT
                pg."Code" AS GroupCode,
                pg."Description" AS GroupName,
                pg."ReceivablesAccountId" AS GlAccountId,
                a."Code" AS GlAccountCode,
                a."Name" AS GlAccountName,
                COALESCE(sub.bal, 0) AS SubledgerBalance,
                COALESCE(gl.bal, 0) AS GlBalance,
                COALESCE(sub.bal, 0) - COALESCE(gl.bal, 0) AS Variance
            FROM sales_customer_posting_group pg
            JOIN gl_account a ON a."Id" = pg."ReceivablesAccountId"
            LEFT JOIN sub ON UPPER(sub.grp) = UPPER(pg."Code")
            LEFT JOIN gl ON gl."AccountId" = pg."ReceivablesAccountId"
            ORDER BY pg."Code";
            """;
        var rows = (await conn.QueryAsync<SubledgerGlReconRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
        var subT = rows.Sum(r => r.SubledgerBalance);
        var glT = rows.Sum(r => r.GlBalance);
        return new SubledgerGlReconReport("AR", asOf, subT, glT, subT - glT, subT == glT, rows);
    }

    public static async Task<SubledgerGlReconReport> GetApGlReconciliationAsync(NpgsqlConnection conn, DateOnly asOf, CancellationToken ct)
    {
        const string sql = """
            WITH sub AS (
                SELECT v."PostingGroupCode" AS grp, COALESCE(SUM(e."Amount"), 0) AS bal
                FROM purch_vend_ledger_entry e
                JOIN purch_vendor v ON v."Id" = e."VendorId"
                WHERE e."PostingDate" <= @asOf
                GROUP BY v."PostingGroupCode"
            ),
            gl AS (
                SELECT e."AccountId", COALESCE(SUM(e."Amount"), 0) AS bal
                FROM gl_entry e
                WHERE e."PostingDate" <= @asOf
                GROUP BY e."AccountId"
            )
            SELECT
                pg."Code" AS GroupCode,
                pg."Description" AS GroupName,
                pg."PayablesAccountId" AS GlAccountId,
                a."Code" AS GlAccountCode,
                a."Name" AS GlAccountName,
                COALESCE(sub.bal, 0) AS SubledgerBalance,
                COALESCE(gl.bal, 0) AS GlBalance,
                COALESCE(sub.bal, 0) - COALESCE(gl.bal, 0) AS Variance
            FROM purch_vendor_posting_group pg
            JOIN gl_account a ON a."Id" = pg."PayablesAccountId"
            LEFT JOIN sub ON UPPER(sub.grp) = UPPER(pg."Code")
            LEFT JOIN gl ON gl."AccountId" = pg."PayablesAccountId"
            ORDER BY pg."Code";
            """;
        var rows = (await conn.QueryAsync<SubledgerGlReconRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
        var subT = rows.Sum(r => r.SubledgerBalance);
        var glT = rows.Sum(r => r.GlBalance);
        return new SubledgerGlReconReport("AP", asOf, subT, glT, subT - glT, subT == glT, rows);
    }

    public static async Task<SubledgerGlReconReport> GetFaGlReconciliationAsync(NpgsqlConnection conn, DateOnly asOf, string bookCode, CancellationToken ct)
    {
        const string sql = """
            WITH sub AS (
                SELECT b."PostingGroupCode" AS grp, COALESCE(SUM(e."Amount"), 0) AS bal
                FROM fa_ledger_entry e
                JOIN fa_asset_depr_book b ON b."FixedAssetId" = e."FixedAssetId" AND UPPER(b."BookCode") = UPPER(e."BookCode")
                WHERE UPPER(e."BookCode") = UPPER(@bookCode) AND e."PostingDate" <= @asOf
                GROUP BY b."PostingGroupCode"
            ),
            gl AS (
                SELECT e."AccountId", COALESCE(SUM(e."Amount"), 0) AS bal
                FROM gl_entry e
                WHERE e."PostingDate" <= @asOf
                GROUP BY e."AccountId"
            )
            SELECT
                pg."Code" AS GroupCode,
                pg."Description" AS GroupName,
                pg."AcquisitionAccountId" AS GlAccountId,
                a."Code" AS GlAccountCode,
                a."Name" AS GlAccountName,
                COALESCE(sub.bal, 0) AS SubledgerBalance,
                COALESCE(gl_acq.bal, 0) + COALESCE(gl_dep.bal, 0) AS GlBalance,
                COALESCE(sub.bal, 0) - (COALESCE(gl_acq.bal, 0) + COALESCE(gl_dep.bal, 0)) AS Variance
            FROM fa_posting_group pg
            JOIN gl_account a ON a."Id" = pg."AcquisitionAccountId"
            LEFT JOIN sub ON UPPER(sub.grp) = UPPER(pg."Code")
            LEFT JOIN gl gl_acq ON gl_acq."AccountId" = pg."AcquisitionAccountId"
            LEFT JOIN gl gl_dep ON gl_dep."AccountId" = pg."AccumDeprAccountId"
            ORDER BY pg."Code";
            """;
        var rows = (await conn.QueryAsync<SubledgerGlReconRow>(new CommandDefinition(sql, new { asOf, bookCode }, cancellationToken: ct))).AsList();
        var subT = rows.Sum(r => r.SubledgerBalance);
        var glT = rows.Sum(r => r.GlBalance);
        return new SubledgerGlReconReport("FA", asOf, subT, glT, subT - glT, subT == glT, rows);
    }

    public static async Task<List<TradeAccrualCutoffRow>> GetShippedNotInvoicedAsync(NpgsqlConnection conn, DateOnly asOf, CancellationToken ct)
    {
        const string sql = """
            SELECT
                e."EntryNo" AS EntryNo,
                e."PostingDate" AS PostingDate,
                e."DocumentNo" AS DocumentNo,
                i."ItemNo" AS ItemNo,
                i."Description" AS ItemDescription,
                e."LocationCode" AS LocationCode,
                ABS(e."Quantity") AS Quantity,
                COALESCE(SUM(v."CostAmountExpected"), 0) AS ExpectedCostAmount,
                0::numeric AS ExpectedSalesAmount
            FROM inv_item_ledger_entry e
            JOIN inv_item i ON i."Id" = e."ItemId"
            JOIN inv_value_entry v ON v."ItemLedgerEntryId" = e."Id"
            WHERE e."EntryType" = 'Sale'
              AND e."PostingDate" <= @asOf
              AND v."PostingDate" <= @asOf
            GROUP BY e."EntryNo", e."PostingDate", e."DocumentNo", i."ItemNo", i."Description", e."LocationCode", e."Quantity"
            HAVING COALESCE(SUM(v."CostAmountExpected"), 0) <> 0
            ORDER BY e."PostingDate", e."EntryNo";
            """;
        return (await conn.QueryAsync<TradeAccrualCutoffRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<TradeAccrualCutoffRow>> GetReceivedNotInvoicedAsync(NpgsqlConnection conn, DateOnly asOf, CancellationToken ct)
    {
        const string sql = """
            SELECT
                e."EntryNo" AS EntryNo,
                e."PostingDate" AS PostingDate,
                e."DocumentNo" AS DocumentNo,
                i."ItemNo" AS ItemNo,
                i."Description" AS ItemDescription,
                e."LocationCode" AS LocationCode,
                e."Quantity" AS Quantity,
                COALESCE(SUM(v."CostAmountExpected"), 0) AS ExpectedCostAmount,
                0::numeric AS ExpectedSalesAmount
            FROM inv_item_ledger_entry e
            JOIN inv_item i ON i."Id" = e."ItemId"
            JOIN inv_value_entry v ON v."ItemLedgerEntryId" = e."Id"
            WHERE e."EntryType" = 'Purchase'
              AND e."PostingDate" <= @asOf
              AND v."PostingDate" <= @asOf
            GROUP BY e."EntryNo", e."PostingDate", e."DocumentNo", i."ItemNo", i."Description", e."LocationCode", e."Quantity"
            HAVING COALESCE(SUM(v."CostAmountExpected"), 0) <> 0
            ORDER BY e."PostingDate", e."EntryNo";
            """;
        return (await conn.QueryAsync<TradeAccrualCutoffRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<SubledgerTrialBalanceRow>> GetCustomerTrialBalanceAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                c."Id" AS PartyId,
                c."CustomerNo" AS PartyNo,
                c."Name" AS PartyName,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" < @from), 0) AS OpeningBalance,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."Amount" > 0), 0) AS PeriodDebit,
                COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."Amount" < 0), 0) AS PeriodCredit,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" <= @to), 0) AS ClosingBalance
            FROM sales_customer c
            LEFT JOIN sales_cust_ledger_entry e ON e."CustomerId" = c."Id"
            GROUP BY c."Id", c."CustomerNo", c."Name"
            HAVING COALESCE(SUM(ABS(e."Amount")) FILTER (WHERE e."PostingDate" <= @to), 0) <> 0
            ORDER BY c."CustomerNo";
            """;
        return (await conn.QueryAsync<SubledgerTrialBalanceRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<SubledgerTrialBalanceRow>> GetVendorTrialBalanceAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                v."Id" AS PartyId,
                v."VendorNo" AS PartyNo,
                v."Name" AS PartyName,
                COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" < @from), 0) AS OpeningBalance,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."Amount" > 0), 0) AS PeriodDebit,
                COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."Amount" < 0), 0) AS PeriodCredit,
                COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" <= @to), 0) AS ClosingBalance
            FROM purch_vendor v
            LEFT JOIN purch_vend_ledger_entry e ON e."VendorId" = v."Id"
            GROUP BY v."Id", v."VendorNo", v."Name"
            HAVING COALESCE(SUM(ABS(e."Amount")) FILTER (WHERE e."PostingDate" <= @to), 0) <> 0
            ORDER BY v."VendorNo";
            """;
        return (await conn.QueryAsync<SubledgerTrialBalanceRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<VatStatementRow>> GetVatStatementAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                "TaxTypeCode" AS TaxTypeCode,
                "Type"::text AS Direction,
                "BusCode" AS BusCode,
                "ProdCode" AS ProdCode,
                COUNT(*)::int AS EntryCount,
                COALESCE(SUM("BaseAmount"), 0) AS BaseAmount,
                COALESCE(SUM("VatAmount"), 0) AS VatAmount
            FROM tax_vat_entry
            WHERE NOT "Unrealized"
              AND "PostingDate" BETWEEN @from AND @to
            GROUP BY "TaxTypeCode", "Type", "BusCode", "ProdCode"
            ORDER BY "TaxTypeCode", "Type", "BusCode", "ProdCode";
            """;
        return (await conn.QueryAsync<VatStatementRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<FaProjectedValueRow>> GetProjectedValueAsync(NpgsqlConnection conn, DateOnly asOf, DateOnly projectTo, string bookCode, CancellationToken ct)
    {
        var months = Math.Max(0, ((projectTo.Year - asOf.Year) * 12) + (projectTo.Month - asOf.Month));
        const string sql = """
            SELECT
                a."Id" AS FixedAssetId,
                a."AssetNo" AS AssetNo,
                a."Description" AS Description,
                b."BookCode" AS BookCode,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingType" = 'AcquisitionCost'), 0) AS AcquisitionCost,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingType" = 'Depreciation'), 0) AS CurrentAccumDepr,
                COALESCE(SUM(e."Amount"), 0) AS CurrentNbv,
                ROUND(LEAST(
                    GREATEST(COALESCE(SUM(e."Amount"), 0) - b."SalvageValue", 0),
                    CASE WHEN b."UsefulLifeMonths" > 0
                         THEN (GREATEST(COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingType" = 'AcquisitionCost'), 0) - b."SalvageValue", 0) / b."UsefulLifeMonths") * @months
                         ELSE 0 END
                ), 2) AS ProjectedDepr,
                GREATEST(COALESCE(SUM(e."Amount"), 0) - ROUND(LEAST(
                    GREATEST(COALESCE(SUM(e."Amount"), 0) - b."SalvageValue", 0),
                    CASE WHEN b."UsefulLifeMonths" > 0
                         THEN (GREATEST(COALESCE(SUM(e."Amount") FILTER (WHERE e."PostingType" = 'AcquisitionCost'), 0) - b."SalvageValue", 0) / b."UsefulLifeMonths") * @months
                         ELSE 0 END
                ), 2), b."SalvageValue") AS ProjectedNbv
            FROM fa_fixed_asset a
            JOIN fa_asset_depr_book b ON b."FixedAssetId" = a."Id" AND UPPER(b."BookCode") = UPPER(@bookCode)
            LEFT JOIN fa_ledger_entry e ON e."FixedAssetId" = a."Id" AND UPPER(e."BookCode") = UPPER(@bookCode) AND e."PostingDate" <= @asOf
            WHERE NOT b."Disposed"
            GROUP BY a."Id", a."AssetNo", a."Description", b."BookCode", b."SalvageValue", b."UsefulLifeMonths"
            ORDER BY a."AssetNo";
            """;
        return (await conn.QueryAsync<FaProjectedValueRow>(new CommandDefinition(sql, new { asOf, bookCode, months }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<ProductionCostVarianceRow>> GetProductionCostVarianceAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                po."Id" AS ProductionOrderId,
                po."OrderNo" AS OrderNo,
                i."ItemNo" AS ItemNo,
                po."Status"::text AS Status,
                po."Quantity" AS PlannedQuantity,
                po."QtyCompleted" AS FinishedQuantity,
                ROUND(po."QtyCompleted" * i."StandardCost", 2) AS StandardCost,
                COALESCE((
                    SELECT SUM(ABS(v."CostAmountActual"))
                    FROM inv_value_entry v
                    WHERE v."DocumentNo" = po."OrderNo" AND v."PostingDate" BETWEEN @from AND @to
                ), 0) AS ActualCost,
                COALESCE((
                    SELECT SUM(ABS(v."CostAmountActual"))
                    FROM inv_value_entry v
                    WHERE v."DocumentNo" = po."OrderNo" AND v."PostingDate" BETWEEN @from AND @to
                ), 0) - ROUND(po."QtyCompleted" * i."StandardCost", 2) AS CostVariance,
                CASE WHEN ROUND(po."QtyCompleted" * i."StandardCost", 2) = 0 THEN 0
                     ELSE ROUND(((COALESCE((
                        SELECT SUM(ABS(v."CostAmountActual"))
                        FROM inv_value_entry v
                        WHERE v."DocumentNo" = po."OrderNo" AND v."PostingDate" BETWEEN @from AND @to
                     ), 0) - ROUND(po."QtyCompleted" * i."StandardCost", 2)) / ROUND(po."QtyCompleted" * i."StandardCost", 2)) * 100, 2)
                END AS VariancePct
            FROM mfg_prod_order po
            JOIN inv_item i ON i."Id" = po."ItemId"
            ORDER BY po."OrderNo";
            """;
        return (await conn.QueryAsync<ProductionCostVarianceRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<DimensionBudgetVarianceRow>> GetDimensionBudgetVarianceAsync(NpgsqlConnection conn, string budgetName, string dimensionCode, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            WITH bgt AS (
                SELECT COALESCE(dse."DimensionValueCode", 'UNASSIGNED') AS dim_val, be."AccountId", COALESCE(SUM(be."Amount"), 0) AS amt
                FROM gl_budget_entry be
                JOIN gl_budget b ON b."Id" = be."BudgetId"
                LEFT JOIN dimension_set_entry dse ON dse."DimensionSetId" = be."DimensionSetId" AND UPPER(dse."DimensionCode") = UPPER(@dimensionCode)
                WHERE (UPPER(b."Name") = UPPER(@budgetName) OR UPPER(b."Code") = UPPER(@budgetName)) AND be."Date" BETWEEN @from AND @to
                GROUP BY COALESCE(dse."DimensionValueCode", 'UNASSIGNED'), be."AccountId"
            ),
            act AS (
                SELECT COALESCE(dse."DimensionValueCode", 'UNASSIGNED') AS dim_val, e."AccountId", COALESCE(SUM(e."Amount"), 0) AS amt
                FROM gl_entry e
                LEFT JOIN dimension_set_entry dse ON dse."DimensionSetId" = e."DimensionSetId" AND UPPER(dse."DimensionCode") = UPPER(@dimensionCode)
                WHERE e."PostingDate" BETWEEN @from AND @to AND e."IsClosingEntry" = FALSE
                GROUP BY COALESCE(dse."DimensionValueCode", 'UNASSIGNED'), e."AccountId"
            )
            SELECT
                @dimensionCode AS DimensionCode,
                COALESCE(bgt.dim_val, act.dim_val) AS DimensionValueCode,
                a."Code" AS AccountCode,
                a."Name" AS AccountName,
                COALESCE(bgt.amt, 0) AS BudgetAmount,
                COALESCE(act.amt, 0) AS ActualAmount,
                COALESCE(act.amt, 0) - COALESCE(bgt.amt, 0) AS Variance,
                CASE WHEN COALESCE(bgt.amt, 0) = 0 THEN 0
                     ELSE ROUND(((COALESCE(act.amt, 0) - COALESCE(bgt.amt, 0)) / bgt.amt) * 100, 2)
                END AS VariancePct
            FROM gl_account a
            LEFT JOIN bgt ON bgt."AccountId" = a."Id"
            LEFT JOIN act ON act."AccountId" = a."Id" AND (bgt.dim_val IS NULL OR act.dim_val = bgt.dim_val)
            WHERE bgt."AccountId" IS NOT NULL OR act."AccountId" IS NOT NULL
            ORDER BY DimensionValueCode, a."Code";
            """;
        return (await conn.QueryAsync<DimensionBudgetVarianceRow>(new CommandDefinition(sql, new { budgetName, dimensionCode, from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<GrossMarginAnalysisRow>> GetGrossMarginAnalysisAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                COALESCE(NULLIF(dse."DimensionValueCode", ''), 'UNASSIGNED') AS DimensionKey,
                COALESCE(NULLIF(dse."DimensionValueCode", ''), 'Unassigned') AS DimensionLabel,
                COALESCE(SUM(-e."Amount") FILTER (WHERE a."Category" = 'Income'), 0) AS Revenue,
                COALESCE(SUM(e."Amount") FILTER (WHERE a."Category" = 'CostOfGoodsSold'), 0) AS Cogs,
                COALESCE(SUM(-e."Amount") FILTER (WHERE a."Category" = 'Income'), 0)
                  - COALESCE(SUM(e."Amount") FILTER (WHERE a."Category" = 'CostOfGoodsSold'), 0) AS GrossMargin,
                CASE WHEN COALESCE(SUM(-e."Amount") FILTER (WHERE a."Category" = 'Income'), 0) = 0 THEN 0
                     ELSE ROUND((
                        (COALESCE(SUM(-e."Amount") FILTER (WHERE a."Category" = 'Income'), 0)
                         - COALESCE(SUM(e."Amount") FILTER (WHERE a."Category" = 'CostOfGoodsSold'), 0))
                        / COALESCE(SUM(-e."Amount") FILTER (WHERE a."Category" = 'Income'), 0)
                     ) * 100, 2)
                END AS GrossMarginPct
            FROM gl_entry e
            JOIN gl_account a ON a."Id" = e."AccountId"
            LEFT JOIN dimension_set_entry dse ON dse."DimensionSetId" = e."DimensionSetId"
            WHERE e."PostingDate" BETWEEN @from AND @to
              AND e."IsClosingEntry" = FALSE
              AND a."Category" IN ('Income', 'CostOfGoodsSold')
            GROUP BY COALESCE(NULLIF(dse."DimensionValueCode", ''), 'UNASSIGNED'), COALESCE(NULLIF(dse."DimensionValueCode", ''), 'Unassigned')
            ORDER BY Revenue DESC;
            """;
        return (await conn.QueryAsync<GrossMarginAnalysisRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<HistoricalOpenItemRow>> GetOpenItemsAsOfAsync(NpgsqlConnection conn, string subledger, DateOnly asOf, CancellationToken ct)
    {
        var isAp = string.Equals(subledger, "AP", StringComparison.OrdinalIgnoreCase);
        var sql = isAp
            ? """
                SELECT
                    'AP' AS Subledger,
                    e."EntryNo" AS EntryNo,
                    v."VendorNo" AS PartyNo,
                    v."Name" AS PartyName,
                    e."PostingDate" AS PostingDate,
                    e."DueDate" AS DueDate,
                    e."DocumentType"::text AS DocumentType,
                    e."DocumentNo" AS DocumentNo,
                    e."CurrencyCode" AS CurrencyCode,
                    -e."Amount" AS OriginalAmount,
                    CASE
                        WHEN e."Open" AND NOT e."Reversed" THEN -e."RemainingAmount"
                        WHEN e."Reversed" AND EXISTS (
                            SELECT 1 FROM purch_vend_ledger_entry r
                            WHERE r."TransactionNo" = e."ReversedByTransactionNo" AND r."PostingDate" > @asOf
                        ) THEN -e."Amount"
                        ELSE 0
                    END AS OpenAmountAsOf
                FROM purch_vend_ledger_entry e
                JOIN purch_vendor v ON v."Id" = e."VendorId"
                WHERE e."PostingDate" <= @asOf
                ORDER BY e."PostingDate", e."EntryNo";
              """
            : """
                SELECT
                    'AR' AS Subledger,
                    e."EntryNo" AS EntryNo,
                    c."CustomerNo" AS PartyNo,
                    c."Name" AS PartyName,
                    e."PostingDate" AS PostingDate,
                    e."DueDate" AS DueDate,
                    e."DocumentType"::text AS DocumentType,
                    e."DocumentNo" AS DocumentNo,
                    e."CurrencyCode" AS CurrencyCode,
                    e."Amount" AS OriginalAmount,
                    CASE
                        WHEN e."Open" AND NOT e."Reversed" THEN e."RemainingAmount"
                        WHEN e."Reversed" AND EXISTS (
                            SELECT 1 FROM sales_cust_ledger_entry r
                            WHERE r."TransactionNo" = e."ReversedByTransactionNo" AND r."PostingDate" > @asOf
                        ) THEN e."Amount"
                        ELSE 0
                    END AS OpenAmountAsOf
                FROM sales_cust_ledger_entry e
                JOIN sales_customer c ON c."Id" = e."CustomerId"
                WHERE e."PostingDate" <= @asOf
                ORDER BY e."PostingDate", e."EntryNo";
              """;
        var all = (await conn.QueryAsync<HistoricalOpenItemRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
        return all.Where(r => r.OpenAmountAsOf != 0m).ToList();
    }

    public static async Task<List<CompactDocumentJournalRow>> GetDocumentJournalAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                e."TransactionNo" AS TransactionNo,
                MIN(e."PostingDate") AS PostingDate,
                MIN(e."DocumentNo") AS DocumentNo,
                MIN(e."SourceCode") AS SourceCode,
                COUNT(*)::int AS LineCount,
                COALESCE(SUM(e."DebitAmount"), 0) AS TotalDebit,
                COALESCE(SUM(e."CreditAmount"), 0) AS TotalCredit,
                MIN(e."Description") AS Description
            FROM gl_entry e
            WHERE e."PostingDate" BETWEEN @from AND @to
            GROUP BY e."TransactionNo"
            ORDER BY MIN(e."PostingDate"), e."TransactionNo";
            """;
        return (await conn.QueryAsync<CompactDocumentJournalRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<StockRollforwardRow>> GetStockRollforwardAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                i."Id" AS ItemId,
                i."ItemNo" AS ItemNo,
                i."Description" AS Description,
                COALESCE(SUM(e."Quantity") FILTER (WHERE e."PostingDate" < @from), 0) AS OpeningQty,
                COALESCE((SELECT SUM(v."CostAmountActual") FROM inv_value_entry v WHERE v."ItemId" = i."Id" AND v."PostingDate" < @from), 0) AS OpeningValue,
                COALESCE(SUM(e."Quantity") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."Quantity" > 0), 0) AS ReceiptQty,
                COALESCE((SELECT SUM(v."CostAmountActual") FROM inv_value_entry v WHERE v."ItemId" = i."Id" AND v."PostingDate" BETWEEN @from AND @to AND v."CostAmountActual" > 0), 0) AS ReceiptValue,
                COALESCE(SUM(-e."Quantity") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."Quantity" < 0), 0) AS IssueQty,
                COALESCE((SELECT SUM(-v."CostAmountActual") FROM inv_value_entry v WHERE v."ItemId" = i."Id" AND v."PostingDate" BETWEEN @from AND @to AND v."CostAmountActual" < 0), 0) AS IssueValue,
                COALESCE(SUM(e."Quantity") FILTER (WHERE e."PostingDate" <= @to), 0) AS ClosingQty,
                COALESCE((SELECT SUM(v."CostAmountActual") FROM inv_value_entry v WHERE v."ItemId" = i."Id" AND v."PostingDate" <= @to), 0) AS ClosingValue
            FROM inv_item i
            LEFT JOIN inv_item_ledger_entry e ON e."ItemId" = i."Id"
            GROUP BY i."Id", i."ItemNo", i."Description"
            ORDER BY i."ItemNo";
            """;
        return (await conn.QueryAsync<StockRollforwardRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<FxRevaluationAuditRow>> GetFxRevaluationReportAsync(NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT
                e."TransactionNo" AS TransactionNo,
                e."PostingDate" AS PostingDate,
                e."DocumentNo" AS DocumentNo,
                a."Code" AS AccountCode,
                a."Name" AS AccountName,
                COALESCE(NULLIF(e."SourceCurrencyCode", ''), 'LCY') AS CurrencyCode,
                e."Amount" AS GainLossLcy,
                e."Description" AS Description
            FROM gl_entry e
            JOIN gl_account a ON a."Id" = e."AccountId"
            WHERE e."PostingDate" BETWEEN @from AND @to
              AND (UPPER(e."SourceCode") IN ('FXREVAL', 'EXCHADJ', 'FX') OR UPPER(e."Description") LIKE '%REVAL%' OR UPPER(e."Description") LIKE '%EXCHANGE%')
            ORDER BY e."PostingDate", e."EntryNo";
            """;
        return (await conn.QueryAsync<FxRevaluationAuditRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }
}
