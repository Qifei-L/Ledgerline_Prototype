using Dapper;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record AgingRow(
    int PartyId,
    string PartyNo,
    string PartyName,
    decimal Current,
    decimal Days1To30,
    decimal Days31To60,
    decimal Days61To90,
    decimal Over90,
    decimal Total);

public sealed record BankPositionRow(
    int BankAccountId,
    string Code,
    string Name,
    string CurrencyCode,
    decimal BookBalance,
    decimal ReconciledBalance,
    decimal UnreconciledDifference);

internal static class SubledgerReports
{
    public static async Task<List<AgingRow>> GetArAgingAsync(NpgsqlConnection conn, DateOnly asOf, CancellationToken ct)
    {
        const string sql = """
            WITH cutoff AS (
                SELECT
                    e."CustomerId",
                    COALESCE(e."DueDate", e."PostingDate") AS due_dt,
                    CASE
                        WHEN e."Open" AND NOT e."Reversed" THEN e."RemainingAmount"
                        WHEN e."Reversed" AND EXISTS (
                            SELECT 1 FROM sales_cust_ledger_entry r
                            WHERE r."TransactionNo" = e."ReversedByTransactionNo" AND r."PostingDate" > @asOf
                        ) THEN e."Amount"
                        ELSE 0
                    END AS open_amt
                FROM sales_cust_ledger_entry e
                WHERE e."PostingDate" <= @asOf
            )
            SELECT
                c."Id"         AS PartyId,
                c."CustomerNo" AS PartyNo,
                c."Name"       AS PartyName,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) <= 0), 0)              AS Current,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) BETWEEN 1 AND 30), 0)  AS Days1To30,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) BETWEEN 31 AND 60), 0) AS Days31To60,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) BETWEEN 61 AND 90), 0) AS Days61To90,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) > 90), 0)              AS Over90,
                COALESCE(SUM(x.open_amt), 0)                                                     AS Total
            FROM cutoff x
            JOIN sales_customer c ON c."Id" = x."CustomerId"
            WHERE x.open_amt <> 0
            GROUP BY c."Id", c."CustomerNo", c."Name"
            HAVING COALESCE(SUM(x.open_amt), 0) <> 0
            ORDER BY c."CustomerNo";
            """;

        return (await conn.QueryAsync<AgingRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<AgingRow>> GetApAgingAsync(NpgsqlConnection conn, DateOnly asOf, CancellationToken ct)
    {
        const string sql = """
            WITH cutoff AS (
                SELECT
                    e."VendorId",
                    COALESCE(e."DueDate", e."PostingDate") AS due_dt,
                    CASE
                        WHEN e."Open" AND NOT e."Reversed" THEN -e."RemainingAmount"
                        WHEN e."Reversed" AND EXISTS (
                            SELECT 1 FROM purch_vend_ledger_entry r
                            WHERE r."TransactionNo" = e."ReversedByTransactionNo" AND r."PostingDate" > @asOf
                        ) THEN -e."Amount"
                        ELSE 0
                    END AS open_amt
                FROM purch_vend_ledger_entry e
                WHERE e."PostingDate" <= @asOf
            )
            SELECT
                v."Id"       AS PartyId,
                v."VendorNo" AS PartyNo,
                v."Name"     AS PartyName,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) <= 0), 0)              AS Current,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) BETWEEN 1 AND 30), 0)  AS Days1To30,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) BETWEEN 31 AND 60), 0) AS Days31To60,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) BETWEEN 61 AND 90), 0) AS Days61To90,
                COALESCE(SUM(x.open_amt) FILTER (WHERE (@asOf - x.due_dt) > 90), 0)              AS Over90,
                COALESCE(SUM(x.open_amt), 0)                                                     AS Total
            FROM cutoff x
            JOIN purch_vendor v ON v."Id" = x."VendorId"
            WHERE x.open_amt <> 0
            GROUP BY v."Id", v."VendorNo", v."Name"
            HAVING COALESCE(SUM(x.open_amt), 0) <> 0
            ORDER BY v."VendorNo";
            """;

        return (await conn.QueryAsync<AgingRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<BankPositionRow>> GetBankPositionAsync(
        NpgsqlConnection conn,
        DateOnly asOf,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                b."Id"           AS BankAccountId,
                b."Code"         AS Code,
                b."Name"         AS Name,
                b."CurrencyCode" AS CurrencyCode,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."Id" IS NOT NULL), 0) AS BookBalance,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."ReconciliationId" IS NOT NULL), 0)     AS ReconciledBalance,
                COALESCE(SUM(e."Amount") FILTER (WHERE e."Id" IS NOT NULL), 0)
                  - COALESCE(SUM(e."Amount") FILTER (WHERE e."ReconciliationId" IS NOT NULL), 0) AS UnreconciledDifference
            FROM bank_account b
            LEFT JOIN bank_ledger_entry e
                   ON e."BankAccountId" = b."Id"
                  AND e."PostingDate" <= @asOf
            GROUP BY b."Id", b."Code", b."Name", b."CurrencyCode"
            ORDER BY b."Code";
            """;

        return (await conn.QueryAsync<BankPositionRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
    }
}
