using Dapper;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record CashFlowLine(string Section, string Label, decimal Amount);

public sealed record CashFlowStatementReport(
    DateOnly From,
    DateOnly To,
    decimal OpeningCash,
    decimal OperatingCashFlow,
    decimal InvestingCashFlow,
    decimal FinancingCashFlow,
    decimal NetChangeInCash,
    decimal ClosingCash,
    IReadOnlyList<CashFlowLine> Lines);

public sealed record ComparativePnlRow(
    string AccountCode,
    string AccountName,
    string Category,
    decimal Period1Amount,
    decimal Period2Amount,
    decimal Variance,
    decimal VariancePct);

public sealed record ComparativePnlReport(
    DateOnly Period1From,
    DateOnly Period1To,
    DateOnly Period2From,
    DateOnly Period2To,
    decimal Period1NetIncome,
    decimal Period2NetIncome,
    IReadOnlyList<ComparativePnlRow> Rows);

/// <summary>Pure PostgreSQL SQL + Dapper Cash Flow Statement (indirect method) and Comparative P&amp;L reports.</summary>
internal static class CashFlowAndComparativeReports
{
    public static async Task<CashFlowStatementReport> GetCashFlowStatementAsync(
        NpgsqlConnection conn, DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            WITH cash_accts AS (
                SELECT DISTINCT p."GlAccountId" AS account_id
                FROM bank_account b
                JOIN bank_posting_group p ON p."Code" = b."PostingGroupCode"
                UNION
                SELECT a."Id" AS account_id
                FROM gl_account a
                WHERE a."Category" = 'Assets' AND (LOWER(a."Name") LIKE '%cash%' OR LOWER(a."Name") LIKE '%bank%')
            ),
            opening_cash AS (
                SELECT COALESCE(SUM(e."Amount"), 0) AS amt
                FROM gl_entry e
                JOIN cash_accts c ON c.account_id = e."AccountId"
                WHERE NOT e."Reversed" AND e."PostingDate" < @from
            ),
            closing_cash AS (
                SELECT COALESCE(SUM(e."Amount"), 0) AS amt
                FROM gl_entry e
                JOIN cash_accts c ON c.account_id = e."AccountId"
                WHERE NOT e."Reversed" AND e."PostingDate" <= @to
            ),
            net_income AS (
                SELECT COALESCE(SUM(-e."Amount"), 0) AS amt
                FROM gl_entry e
                JOIN gl_account a ON a."Id" = e."AccountId"
                WHERE a."IncomeBalance" = 'IncomeStatement'
                  AND NOT e."Reversed"
                  AND e."PostingDate" BETWEEN @from AND @to
                  AND e."IsClosingEntry" = FALSE
            ),
            depr_addback AS (
                SELECT COALESCE(SUM(e."Amount"), 0) AS amt
                FROM gl_entry e
                JOIN gl_account a ON a."Id" = e."AccountId"
                WHERE a."IncomeBalance" = 'IncomeStatement'
                  AND NOT e."Reversed"
                  AND (LOWER(a."Name") LIKE '%depreciation%' OR LOWER(a."Name") LIKE '%amortization%')
                  AND e."PostingDate" BETWEEN @from AND @to
            ),
            wc_ar AS (
                SELECT COALESCE(SUM(-e."Amount"), 0) AS amt
                FROM gl_entry e
                WHERE NOT e."Reversed"
                  AND e."AccountId" IN (SELECT "ReceivablesAccountId" FROM sales_customer_posting_group)
                  AND e."PostingDate" BETWEEN @from AND @to
            ),
            wc_ap AS (
                SELECT COALESCE(SUM(-e."Amount"), 0) AS amt
                FROM gl_entry e
                WHERE NOT e."Reversed"
                  AND e."AccountId" IN (SELECT "PayablesAccountId" FROM purch_vendor_posting_group)
                  AND e."PostingDate" BETWEEN @from AND @to
            ),
            wc_inv AS (
                SELECT COALESCE(SUM(-e."Amount"), 0) AS amt
                FROM gl_entry e
                WHERE NOT e."Reversed"
                  AND e."AccountId" IN (SELECT "InventoryAccountId" FROM inv_posting_setup)
                  AND e."PostingDate" BETWEEN @from AND @to
            ),
            investing AS (
                SELECT COALESCE(SUM(-e."Amount"), 0) AS amt
                FROM gl_entry e
                WHERE NOT e."Reversed"
                  AND e."AccountId" IN (SELECT "AcquisitionAccountId" FROM fa_posting_group)
                  AND e."PostingDate" BETWEEN @from AND @to
            ),
            financing AS (
                SELECT COALESCE(SUM(-e."Amount"), 0) AS amt
                FROM gl_entry e
                JOIN gl_account a ON a."Id" = e."AccountId"
                WHERE a."Category" = 'Equity'
                  AND NOT e."Reversed"
                  AND e."PostingDate" BETWEEN @from AND @to
                  AND e."IsClosingEntry" = FALSE
            )
            SELECT
                (SELECT amt FROM opening_cash) AS OpeningCash,
                (SELECT amt FROM closing_cash) AS ClosingCash,
                (SELECT amt FROM net_income) AS NetIncome,
                (SELECT amt FROM depr_addback) AS DeprAddback,
                (SELECT amt FROM wc_ar) AS WcAr,
                (SELECT amt FROM wc_ap) AS WcAp,
                (SELECT amt FROM wc_inv) AS WcInv,
                (SELECT amt FROM investing) AS Investing,
                (SELECT amt FROM financing) AS Financing;
            """;

        var r = await conn.QuerySingleAsync<CfRaw>(
            new CommandDefinition(sql, new { from, to }, cancellationToken: ct));

        var opening = Math.Round(r.OpeningCash, 2, MidpointRounding.ToEven);
        var closing = Math.Round(r.ClosingCash, 2, MidpointRounding.ToEven);
        var netIncome = Math.Round(r.NetIncome, 2, MidpointRounding.ToEven);
        var depr = Math.Round(r.DeprAddback, 2, MidpointRounding.ToEven);
        var wcAr = Math.Round(r.WcAr, 2, MidpointRounding.ToEven);
        var wcAp = Math.Round(r.WcAp, 2, MidpointRounding.ToEven);
        var wcInv = Math.Round(r.WcInv, 2, MidpointRounding.ToEven);
        var operating = Math.Round(netIncome + depr + wcAr + wcAp + wcInv, 2, MidpointRounding.ToEven);
        var investing = Math.Round(r.Investing, 2, MidpointRounding.ToEven);
        var financing = Math.Round(r.Financing, 2, MidpointRounding.ToEven);
        var netChange = Math.Round(closing - opening, 2, MidpointRounding.ToEven);
        var unreconciledDiff = Math.Round(netChange - (operating + investing + financing), 2, MidpointRounding.ToEven);

        var lines = new List<CashFlowLine>
        {
            new("Operating", "Net Income", netIncome),
            new("Operating", "Depreciation & Amortization", depr),
            new("Operating", "Change in Accounts Receivable", wcAr),
            new("Operating", "Change in Inventory", wcInv),
            new("Operating", "Change in Accounts Payable", wcAp),
            new("Investing", "Capital Expenditures / Fixed Assets", investing),
            new("Financing", "Equity & Financing Activities", financing)
        };
        if (unreconciledDiff != 0m)
            lines.Add(new("Reconciliation", "Unreconciled Cash Flow Difference", unreconciledDiff));

        return new CashFlowStatementReport(from, to, opening, operating, investing, financing, netChange, closing, lines);
    }

    public static async Task<ComparativePnlReport> GetComparativePnlAsync(
        NpgsqlConnection conn, DateOnly p1From, DateOnly p1To, DateOnly p2From, DateOnly p2To, CancellationToken ct)
    {
        const string sql = """
            SELECT
                a."Code"     AS AccountCode,
                a."Name"     AS AccountName,
                a."Category" AS Category,
                COALESCE(SUM(CASE WHEN NOT e."Reversed" AND e."PostingDate" BETWEEN @p1From AND @p1To AND e."IsClosingEntry" = FALSE THEN -e."Amount" ELSE 0 END), 0) AS Period1Amount,
                COALESCE(SUM(CASE WHEN NOT e."Reversed" AND e."PostingDate" BETWEEN @p2From AND @p2To AND e."IsClosingEntry" = FALSE THEN -e."Amount" ELSE 0 END), 0) AS Period2Amount
            FROM gl_account a
            LEFT JOIN gl_entry e ON e."AccountId" = a."Id"
            WHERE a."IncomeBalance" = 'IncomeStatement'
            GROUP BY a."Code", a."Name", a."Category"
            HAVING COALESCE(SUM(CASE WHEN NOT e."Reversed" AND e."PostingDate" BETWEEN @p1From AND @p1To AND e."IsClosingEntry" = FALSE THEN ABS(e."Amount") ELSE 0 END), 0) <> 0
                OR COALESCE(SUM(CASE WHEN NOT e."Reversed" AND e."PostingDate" BETWEEN @p2From AND @p2To AND e."IsClosingEntry" = FALSE THEN ABS(e."Amount") ELSE 0 END), 0) <> 0
            ORDER BY a."Category" DESC, a."Code";
            """;

        var raw = (await conn.QueryAsync<CompRaw>(
            new CommandDefinition(sql, new { p1From, p1To, p2From, p2To }, cancellationToken: ct))).ToList();

        var rows = new List<ComparativePnlRow>(raw.Count);
        foreach (var x in raw)
        {
            var p1 = Math.Round(x.Period1Amount, 2, MidpointRounding.ToEven);
            var p2 = Math.Round(x.Period2Amount, 2, MidpointRounding.ToEven);
            var diff = Math.Round(p2 - p1, 2, MidpointRounding.ToEven);
            var pct = p1 != 0m ? Math.Round((diff / Math.Abs(p1)) * 100m, 2, MidpointRounding.ToEven) : 0m;
            rows.Add(new ComparativePnlRow(x.AccountCode, x.AccountName, x.Category, p1, p2, diff, pct));
        }

        var p1Net = Math.Round(rows.Sum(x => x.Period1Amount), 2, MidpointRounding.ToEven);
        var p2Net = Math.Round(rows.Sum(x => x.Period2Amount), 2, MidpointRounding.ToEven);
        return new ComparativePnlReport(p1From, p1To, p2From, p2To, p1Net, p2Net, rows);
    }

    private sealed class CfRaw
    {
        public decimal OpeningCash { get; set; }
        public decimal ClosingCash { get; set; }
        public decimal NetIncome { get; set; }
        public decimal DeprAddback { get; set; }
        public decimal WcAr { get; set; }
        public decimal WcAp { get; set; }
        public decimal WcInv { get; set; }
        public decimal Investing { get; set; }
        public decimal Financing { get; set; }
    }

    private sealed class CompRaw
    {
        public string AccountCode { get; set; } = "";
        public string AccountName { get; set; } = "";
        public string Category { get; set; } = "";
        public decimal Period1Amount { get; set; }
        public decimal Period2Amount { get; set; }
    }
}
