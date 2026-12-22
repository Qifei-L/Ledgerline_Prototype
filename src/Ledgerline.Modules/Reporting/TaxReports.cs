using Dapper;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record VatReturnRow(
    string TaxTypeCode,
    string BusCode,
    string ProdCode,
    decimal SalesBase,
    decimal OutputVat,
    decimal PurchaseBase,
    decimal InputVat,
    decimal NetVat);

public sealed record VatReturnReport(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalSalesBase,
    decimal TotalOutputVat,
    decimal TotalPurchaseBase,
    decimal TotalInputVat,
    decimal NetPayable,
    List<VatReturnRow> Breakdown);

public sealed record WhtSummaryRow(
    string TaxTypeCode,
    string Direction,
    decimal TotalBase,
    decimal TotalWithheld,
    int EntryCount);

internal static class TaxReports
{
    public static async Task<VatReturnReport> GetVatReturnAsync(
        NpgsqlConnection conn,
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                "TaxTypeCode",
                "BusCode",
                "ProdCode",
                COALESCE(SUM("BaseAmount") FILTER (WHERE "Type" = 'Sale'), 0)     AS SalesBase,
                COALESCE(SUM("VatAmount")  FILTER (WHERE "Type" = 'Sale'), 0)     AS OutputVat,
                COALESCE(SUM("BaseAmount") FILTER (WHERE "Type" = 'Purchase'), 0) AS PurchaseBase,
                COALESCE(SUM("VatAmount")  FILTER (WHERE "Type" = 'Purchase'), 0) AS InputVat,
                COALESCE(SUM("VatAmount")  FILTER (WHERE "Type" = 'Sale'), 0)
                  - COALESCE(SUM("VatAmount") FILTER (WHERE "Type" = 'Purchase'), 0) AS NetVat
            FROM tax_vat_entry
            WHERE NOT "Unrealized"
              AND "PostingDate" >= @from
              AND "PostingDate" <= @to
            GROUP BY "TaxTypeCode", "BusCode", "ProdCode"
            ORDER BY "TaxTypeCode", "BusCode", "ProdCode";
            """;

        var rows = (await conn.QueryAsync<VatReturnRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
        var tsb = rows.Sum(x => x.SalesBase);
        var tov = rows.Sum(x => x.OutputVat);
        var tpb = rows.Sum(x => x.PurchaseBase);
        var tiv = rows.Sum(x => x.InputVat);
        return new VatReturnReport(from, to, tsb, tov, tpb, tiv, tov - tiv, rows);
    }

    public static async Task<List<WhtSummaryRow>> GetWhtSummaryAsync(
        NpgsqlConnection conn,
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                "TaxTypeCode",
                "Type" AS Direction,
                COALESCE(SUM("BaseAmount"), 0) AS TotalBase,
                COALESCE(SUM("WhtAmount"), 0)  AS TotalWithheld,
                COUNT(*)::INT                  AS EntryCount
            FROM tax_wht_entry
            WHERE "PostingDate" >= @from
              AND "PostingDate" <= @to
            GROUP BY "TaxTypeCode", "Type"
            ORDER BY "TaxTypeCode", "Type";
            """;

        return (await conn.QueryAsync<WhtSummaryRow>(new CommandDefinition(sql, new { from, to }, cancellationToken: ct))).AsList();
    }
}
