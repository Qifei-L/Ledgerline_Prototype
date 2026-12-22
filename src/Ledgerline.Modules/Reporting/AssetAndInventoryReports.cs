using Dapper;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Inventory;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record AssetRegisterRow(
    int FixedAssetId,
    string AssetNo,
    string Description,
    string BookCode,
    FaStatus Status,
    decimal AcquisitionCost,
    decimal AccumDepreciation,
    decimal NetBookValue);

public sealed record AssetRollforwardRow(
    int FixedAssetId,
    string AssetNo,
    string Description,
    string BookCode,
    decimal OpeningCost,
    decimal OpeningAccumReduction,
    decimal OpeningNbv,
    decimal Additions,
    decimal Appreciation,
    decimal Reclassifications,
    decimal PeriodDepreciation,
    decimal PeriodWriteDown,
    decimal ClosingCost,
    decimal ClosingAccumReduction,
    decimal ClosingNbv);

public sealed record InventoryMovementRow(
    int ItemId,
    string ItemNo,
    string LocationCode,
    decimal OpeningQty,
    decimal OpeningValue,
    decimal InboundQty,
    decimal InboundValue,
    decimal OutboundQty,
    decimal OutboundValue,
    decimal CostAdjustments,
    decimal ClosingQty,
    decimal ClosingValueActual,
    decimal ClosingValueExpected);

internal static class AssetAndInventoryReports
{
    public static async Task<List<AssetRegisterRow>> GetAssetRegisterAsync(
        NpgsqlConnection conn,
        DateOnly asOf,
        string bookCode,
        CancellationToken ct)
    {
        var book = bookCode.Trim().ToUpperInvariant();
        const string sql = """
            WITH agg AS (
                SELECT
                    a."Id"          AS FixedAssetId,
                    a."AssetNo"     AS AssetNo,
                    a."Description" AS Description,
                    @book::TEXT     AS BookCode,
                    a."Status"      AS Status,
                    COALESCE(SUM(e."Amount")  FILTER (WHERE e."PostingType" IN ('AcquisitionCost','Appreciation','Reclassification')), 0) AS AcquisitionCost,
                    COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingType" IN ('Depreciation','WriteDown')), 0)                           AS AccumDepreciation
                FROM fa_fixed_asset a
                LEFT JOIN fa_ledger_entry e
                       ON e."FixedAssetId" = a."Id"
                      AND NOT e."Reversed"
                      AND e."BookCode" = @book
                      AND e."PostingDate" <= @asOf
                GROUP BY a."Id", a."AssetNo", a."Description", a."Status"
            )
            SELECT
                FixedAssetId, AssetNo, Description, BookCode, Status,
                AcquisitionCost, AccumDepreciation,
                (AcquisitionCost - AccumDepreciation) AS NetBookValue
            FROM agg
            ORDER BY AssetNo;
            """;

        return (await conn.QueryAsync<AssetRegisterRow>(new CommandDefinition(sql, new { book, asOf }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<AssetRollforwardRow>> GetAssetRollforwardAsync(
        NpgsqlConnection conn,
        DateOnly from,
        DateOnly to,
        string bookCode,
        CancellationToken ct)
    {
        var book = bookCode.Trim().ToUpperInvariant();
        const string sql = """
            WITH agg AS (
                SELECT
                    a."Id"          AS FixedAssetId,
                    a."AssetNo"     AS AssetNo,
                    a."Description" AS Description,
                    @book::TEXT     AS BookCode,
                    COALESCE(SUM(e."Amount")  FILTER (WHERE e."PostingDate" < @from AND e."PostingType" IN ('AcquisitionCost','Appreciation','Reclassification')), 0) AS OpeningCost,
                    COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" < @from AND e."PostingType" IN ('Depreciation','WriteDown')), 0)                          AS OpeningAccumReduction,
                    COALESCE(SUM(e."Amount")  FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."PostingType" = 'AcquisitionCost'), 0)                         AS Additions,
                    COALESCE(SUM(e."Amount")  FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."PostingType" = 'Appreciation'), 0)                            AS Appreciation,
                    COALESCE(SUM(e."Amount")  FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."PostingType" = 'Reclassification'), 0)                        AS Reclassifications,
                    COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."PostingType" = 'Depreciation'), 0)                            AS PeriodDepreciation,
                    COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingDate" BETWEEN @from AND @to AND e."PostingType" = 'WriteDown'), 0)                               AS PeriodWriteDown,
                    COALESCE(SUM(e."Amount")  FILTER (WHERE e."PostingType" IN ('AcquisitionCost','Appreciation','Reclassification')), 0)                               AS ClosingCost,
                    COALESCE(SUM(-e."Amount") FILTER (WHERE e."PostingType" IN ('Depreciation','WriteDown')), 0)                                                       AS ClosingAccumReduction
                FROM fa_fixed_asset a
                LEFT JOIN fa_ledger_entry e
                       ON e."FixedAssetId" = a."Id"
                      AND NOT e."Reversed"
                      AND e."BookCode" = @book
                      AND e."PostingDate" <= @to
                GROUP BY a."Id", a."AssetNo", a."Description"
            )
            SELECT
                FixedAssetId, AssetNo, Description, BookCode,
                OpeningCost, OpeningAccumReduction, (OpeningCost - OpeningAccumReduction) AS OpeningNbv,
                Additions, Appreciation, Reclassifications, PeriodDepreciation, PeriodWriteDown,
                ClosingCost, ClosingAccumReduction, (ClosingCost - ClosingAccumReduction) AS ClosingNbv
            FROM agg
            ORDER BY AssetNo;
            """;

        return (await conn.QueryAsync<AssetRollforwardRow>(new CommandDefinition(sql, new { book, from, to }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<ItemBalanceRow>> GetInventoryValuationAsync(
        NpgsqlConnection conn,
        DateOnly asOf,
        CancellationToken ct)
    {
        const string sql = """
            WITH agg AS (
                SELECT
                    v."ItemId"                               AS ItemId,
                    i."ItemNo"                               AS ItemNo,
                    v."LocationCode"                         AS LocationCode,
                    COALESCE(SUM(v."ValuedQuantity"), 0)     AS QuantityOnHand,
                    COALESCE(SUM(v."CostAmountActual"), 0)   AS InventoryValueActual,
                    COALESCE(SUM(v."CostAmountExpected"), 0) AS InventoryValueExpected
                FROM inv_value_entry v
                JOIN inv_item i ON i."Id" = v."ItemId"
                WHERE v."PostingDate" <= @asOf
                GROUP BY v."ItemId", i."ItemNo", v."LocationCode"
            )
            SELECT
                ItemId, ItemNo, LocationCode, QuantityOnHand, InventoryValueActual, InventoryValueExpected,
                CASE WHEN QuantityOnHand <> 0
                     THEN ROUND((InventoryValueActual + InventoryValueExpected) / QuantityOnHand, 6)
                     ELSE 0 END AS AverageUnitCost
            FROM agg
            ORDER BY ItemNo, LocationCode;
            """;

        return (await conn.QueryAsync<ItemBalanceRow>(new CommandDefinition(sql, new { asOf }, cancellationToken: ct))).AsList();
    }

    public static async Task<List<InventoryMovementRow>> GetInventoryMovementsAsync(
        NpgsqlConnection conn,
        DateOnly from,
        DateOnly to,
        int? itemId,
        string? locationCode,
        CancellationToken ct)
    {
        var loc = string.IsNullOrWhiteSpace(locationCode) ? null : locationCode.Trim().ToUpperInvariant();
        const string sql = """
            SELECT
                v."ItemId"       AS ItemId,
                i."ItemNo"       AS ItemNo,
                v."LocationCode" AS LocationCode,
                COALESCE(SUM(v."ValuedQuantity")                               FILTER (WHERE v."PostingDate" < @from), 0)                                     AS OpeningQty,
                COALESCE(SUM(v."CostAmountActual" + v."CostAmountExpected")    FILTER (WHERE v."PostingDate" < @from), 0)                                     AS OpeningValue,
                COALESCE(SUM(v."ValuedQuantity")                               FILTER (WHERE v."PostingDate" BETWEEN @from AND @to AND v."ValuedQuantity" > 0), 0) AS InboundQty,
                COALESCE(SUM(v."CostAmountActual" + v."CostAmountExpected")    FILTER (WHERE v."PostingDate" BETWEEN @from AND @to AND v."ValuedQuantity" > 0), 0) AS InboundValue,
                COALESCE(SUM(-v."ValuedQuantity")                              FILTER (WHERE v."PostingDate" BETWEEN @from AND @to AND v."ValuedQuantity" < 0), 0) AS OutboundQty,
                COALESCE(SUM(-(v."CostAmountActual" + v."CostAmountExpected")) FILTER (WHERE v."PostingDate" BETWEEN @from AND @to AND v."ValuedQuantity" < 0), 0) AS OutboundValue,
                COALESCE(SUM(v."CostAmountActual" + v."CostAmountExpected")    FILTER (WHERE v."PostingDate" BETWEEN @from AND @to AND v."ValuedQuantity" = 0), 0) AS CostAdjustments,
                COALESCE(SUM(v."ValuedQuantity"), 0)                                                                                                           AS ClosingQty,
                COALESCE(SUM(v."CostAmountActual"), 0)                                                                                                         AS ClosingValueActual,
                COALESCE(SUM(v."CostAmountExpected"), 0)                                                                                                       AS ClosingValueExpected
            FROM inv_value_entry v
            JOIN inv_item i ON i."Id" = v."ItemId"
            WHERE v."PostingDate" <= @to
              AND (@itemId IS NULL OR v."ItemId" = @itemId)
              AND (@loc IS NULL OR v."LocationCode" = @loc)
            GROUP BY v."ItemId", i."ItemNo", v."LocationCode"
            ORDER BY i."ItemNo", v."LocationCode";
            """;

        return (await conn.QueryAsync<InventoryMovementRow>(new CommandDefinition(sql, new { from, to, itemId, loc }, cancellationToken: ct))).AsList();
    }
}
