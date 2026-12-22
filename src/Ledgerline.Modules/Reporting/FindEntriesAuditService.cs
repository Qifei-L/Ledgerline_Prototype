using Dapper;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Reporting;

public sealed record FindEntriesAuditRow(
    int EntryNo,
    int? TransactionNo,
    DateOnly PostingDate,
    string DocumentNo,
    string AccountCode,
    string AccountName,
    string SubType,
    string Description,
    string CurrencyCode,
    decimal Debit,
    decimal Credit,
    decimal Amount,
    string Status,
    bool IsReversed,
    bool IsCorrection);

public sealed record FindEntriesAuditTable(
    string TableKey,
    string TableLabel,
    string ModuleName,
    int Count,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetAmount,
    string DrilldownHref,
    List<FindEntriesAuditRow> Rows);

public sealed record FindEntriesAuditResult(
    int? TransactionNo,
    string DocumentNo,
    DateOnly? PostingDate,
    string SourceCode,
    int TotalEntries,
    decimal TotalGlDebit,
    decimal TotalGlCredit,
    string? SourceDocumentHref,
    string? SourceDocumentLabel,
    List<FindEntriesAuditTable> Tables);

/// <summary>
/// Business Central–style Find Entries (Navigate) cross-subledger read-only audit service.
/// Powered exclusively by pure parameterized PostgreSQL Dapper SQL via ReadSqlAsync.
/// </summary>
public sealed class FindEntriesAuditService(IBookContextFactory factory)
{
    public Task<FindEntriesAuditResult> FindAsync(
        CallerContext caller,
        int? transactionNo = null,
        string? documentNo = null,
        DateOnly? postingDate = null,
        CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var doc = (documentNo ?? "").Trim();
            if (!transactionNo.HasValue && string.IsNullOrEmpty(doc))
                throw new ValidationDomainException("Provide either transactionNo or documentNo.");

            // 1. Resolve G/L entries first to unify txNo <-> docNo <-> postingDate
            const string glSql = """
                SELECT
                    e."EntryNo",
                    e."TransactionNo",
                    e."PostingDate",
                    e."DocumentNo",
                    COALESCE(a."Code", e."AccountCode") AS AccountCode,
                    COALESCE(a."Name", '')              AS AccountName,
                    e."SourceCode"                      AS SubType,
                    e."Description",
                    @baseCurrency                       AS CurrencyCode,
                    e."DebitAmount"                     AS Debit,
                    e."CreditAmount"                    AS Credit,
                    e."Amount",
                    CASE
                        WHEN e."Reversed" THEN 'Reversed'
                        WHEN e."ReversedEntryNo" IS NOT NULL THEN 'Reversal'
                        WHEN e."Correction" THEN 'Correction'
                        WHEN e."IsClosingEntry" THEN 'Closing'
                        ELSE 'Posted'
                    END                                 AS Status,
                    e."Reversed"                        AS IsReversed,
                    e."Correction"                      AS IsCorrection
                FROM gl_entry e
                LEFT JOIN gl_account a ON a."Id" = e."AccountId"
                WHERE (@txNo IS NULL OR e."TransactionNo" = @txNo)
                  AND (@doc = '' OR e."DocumentNo" = @doc)
                  AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                ORDER BY e."EntryNo"
                LIMIT 500;
                """;

            var glRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(
                glSql,
                new { txNo = transactionNo, doc, postingDate, baseCurrency = caller.BaseCurrency },
                cancellationToken: ct))).AsList();

            var resolvedTxNos = glRows
                .Where(x => x.TransactionNo.HasValue)
                .Select(x => x.TransactionNo!.Value)
                .Distinct()
                .ToArray();
            if (transactionNo.HasValue && !resolvedTxNos.Contains(transactionNo.Value))
                resolvedTxNos = [.. resolvedTxNos, transactionNo.Value];

            var resolvedDoc = !string.IsNullOrEmpty(doc)
                ? doc
                : glRows.FirstOrDefault()?.DocumentNo ?? "";
            var resolvedDate = postingDate ?? glRows.FirstOrDefault()?.PostingDate;
            var resolvedSource = glRows.FirstOrDefault()?.SubType ?? "";
            var primaryTx = transactionNo ?? (resolvedTxNos.Length == 1 ? resolvedTxNos[0] : (int?)null);

            var tables = new List<FindEntriesAuditTable>();

            if (glRows.Count > 0)
            {
                tables.Add(new FindEntriesAuditTable(
                    "gl_entry", "G/L Entries", "General Ledger",
                    glRows.Count,
                    glRows.Sum(r => r.Debit),
                    glRows.Sum(r => r.Credit),
                    glRows.Sum(r => r.Amount),
                    primaryTx.HasValue ? $"/gl/entries?txNo={primaryTx}" : $"/gl/entries?docNo={Uri.EscapeDataString(resolvedDoc)}",
                    glRows));
            }

            var hasTx = resolvedTxNos.Length > 0;
            var hasDoc = !string.IsNullOrEmpty(resolvedDoc);
            var subParams = new { txNos = resolvedTxNos, hasTx, doc = resolvedDoc, hasDoc, postingDate, baseCurrency = caller.BaseCurrency };

            if (hasTx || hasDoc)
            {
                // 2. Bank Account Ledger Entries
                const string bankSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        COALESCE(b."Code", '#' || e."BankAccountId"::text) AS AccountCode,
                        COALESCE(b."Name", '')                              AS AccountName,
                        e."DocumentType"::text                              AS SubType,
                        e."Description",
                        e."CurrencyCode",
                        CASE WHEN e."AmountLcy" > 0 THEN e."AmountLcy" ELSE 0 END   AS Debit,
                        CASE WHEN e."AmountLcy" < 0 THEN -e."AmountLcy" ELSE 0 END  AS Credit,
                        e."AmountLcy"                                               AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' WHEN e."Open" THEN 'Open' ELSE 'Closed' END AS Status,
                        e."Reversed"                                                AS IsReversed,
                        FALSE                                                       AS IsCorrection
                    FROM bank_ledger_entry e
                    LEFT JOIN bank_account b ON b."Id" = e."BankAccountId"
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var bankRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(bankSql, subParams, cancellationToken: ct))).AsList();
                if (bankRows.Count > 0)
                    tables.Add(BuildTable("bank_ledger_entry", "Bank Account Ledger Entries", "Finance", "/finance/bank/ledger", bankRows));

                // 3. Customer Ledger Entries
                const string custSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        COALESCE(c."CustomerNo", '#' || e."CustomerId"::text) AS AccountCode,
                        COALESCE(c."Name", '')                                 AS AccountName,
                        e."DocumentType"::text                                 AS SubType,
                        e."Description",
                        e."CurrencyCode",
                        CASE WHEN e."Amount" > 0 THEN e."Amount" ELSE 0 END    AS Debit,
                        CASE WHEN e."Amount" < 0 THEN -e."Amount" ELSE 0 END   AS Credit,
                        e."Amount"                                             AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' WHEN e."Open" THEN 'Open' ELSE 'Closed' END AS Status,
                        e."Reversed"                                           AS IsReversed,
                        FALSE                                                  AS IsCorrection
                    FROM sales_cust_ledger_entry e
                    LEFT JOIN sales_customer c ON c."Id" = e."CustomerId"
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var custRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(custSql, subParams, cancellationToken: ct))).AsList();
                if (custRows.Count > 0)
                    tables.Add(BuildTable("cust_ledger_entry", "Customer Ledger Entries", "Sales", "/trade/sales/ledger", custRows));

                // 4. Vendor Ledger Entries
                const string vendSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        COALESCE(v."VendorNo", '#' || e."VendorId"::text) AS AccountCode,
                        COALESCE(v."Name", '')                             AS AccountName,
                        e."DocumentType"::text                             AS SubType,
                        e."Description",
                        e."CurrencyCode",
                        CASE WHEN e."Amount" > 0 THEN e."Amount" ELSE 0 END  AS Debit,
                        CASE WHEN e."Amount" < 0 THEN -e."Amount" ELSE 0 END AS Credit,
                        e."Amount"                                           AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' WHEN e."Open" THEN 'Open' ELSE 'Closed' END AS Status,
                        e."Reversed"                                         AS IsReversed,
                        FALSE                                                AS IsCorrection
                    FROM purch_vend_ledger_entry e
                    LEFT JOIN purch_vendor v ON v."Id" = e."VendorId"
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var vendRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(vendSql, subParams, cancellationToken: ct))).AsList();
                if (vendRows.Count > 0)
                    tables.Add(BuildTable("vend_ledger_entry", "Vendor Ledger Entries", "Purchases", "/trade/purchases/ledger", vendRows));

                // 5. Fixed Asset Ledger Entries
                const string faSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        COALESCE(a."AssetNo", '#' || e."FixedAssetId"::text) AS AccountCode,
                        COALESCE(a."Description", '')                         AS AccountName,
                        e."PostingType"::text || ' (' || e."BookCode" || ')'  AS SubType,
                        e."Description",
                        @baseCurrency                                         AS CurrencyCode,
                        CASE WHEN e."Amount" > 0 THEN e."Amount" ELSE 0 END   AS Debit,
                        CASE WHEN e."Amount" < 0 THEN -e."Amount" ELSE 0 END  AS Credit,
                        e."Amount"                                            AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' ELSE 'Posted' END AS Status,
                        e."Reversed"                                          AS IsReversed,
                        FALSE                                                 AS IsCorrection
                    FROM fa_ledger_entry e
                    LEFT JOIN fa_fixed_asset a ON a."Id" = e."FixedAssetId"
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var faRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(faSql, subParams, cancellationToken: ct))).AsList();
                if (faRows.Count > 0)
                    tables.Add(BuildTable("fa_ledger_entry", "Fixed Asset Ledger Entries", "Finance", "/finance/assets/ledger", faRows));

                // 6. VAT Entries
                const string vatSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        e."TaxTypeCode"                                        AS AccountCode,
                        e."BusCode" || ' / ' || e."ProdCode"                   AS AccountName,
                        e."Type"::text                                         AS SubType,
                        'Base ' || TO_CHAR(e."BaseAmount", 'FM999,999,990.00') AS Description,
                        @baseCurrency                                          AS CurrencyCode,
                        CASE WHEN e."VatAmount" > 0 THEN e."VatAmount" ELSE 0 END   AS Debit,
                        CASE WHEN e."VatAmount" < 0 THEN -e."VatAmount" ELSE 0 END  AS Credit,
                        e."VatAmount"                                               AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' ELSE 'Posted' END    AS Status,
                        e."Reversed"                                                AS IsReversed,
                        FALSE                                                       AS IsCorrection
                    FROM tax_vat_entry e
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var vatRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(vatSql, subParams, cancellationToken: ct))).AsList();
                if (vatRows.Count > 0)
                    tables.Add(BuildTable("vat_entry", "VAT Entries", "Finance", "/finance/tax/vat-entries", vatRows));

                // 7. WHT Entries
                const string whtSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        e."TaxTypeCode"                                        AS AccountCode,
                        e."BusCode" || ' / ' || e."ProdCode"                   AS AccountName,
                        e."Type"::text                                         AS SubType,
                        'Base ' || TO_CHAR(e."BaseAmount", 'FM999,999,990.00') AS Description,
                        @baseCurrency                                          AS CurrencyCode,
                        CASE WHEN e."WhtAmount" > 0 THEN e."WhtAmount" ELSE 0 END   AS Debit,
                        CASE WHEN e."WhtAmount" < 0 THEN -e."WhtAmount" ELSE 0 END  AS Credit,
                        e."WhtAmount"                                               AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' ELSE 'Posted' END    AS Status,
                        e."Reversed"                                                AS IsReversed,
                        FALSE                                                       AS IsCorrection
                    FROM tax_wht_entry e
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var whtRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(whtSql, subParams, cancellationToken: ct))).AsList();
                if (whtRows.Count > 0)
                    tables.Add(BuildTable("wht_entry", "WHT Entries", "Finance", "/finance/tax/wht-entries", whtRows));

                // 8. Item Ledger Entries
                const string itemSql = """
                    SELECT
                        e."EntryNo",
                        e."TransactionNo",
                        e."PostingDate",
                        e."DocumentNo",
                        COALESCE(i."ItemNo", '#' || e."ItemId"::text)                   AS AccountCode,
                        COALESCE(i."Name", '')                                           AS AccountName,
                        e."EntryType"::text || ' · Qty ' || TO_CHAR(e."Quantity", 'FM999,999,990.00') AS SubType,
                        e."Description",
                        @baseCurrency                                                    AS CurrencyCode,
                        CASE WHEN (e."Quantity" * e."UnitCost") > 0 THEN (e."Quantity" * e."UnitCost") ELSE 0 END  AS Debit,
                        CASE WHEN (e."Quantity" * e."UnitCost") < 0 THEN -(e."Quantity" * e."UnitCost") ELSE 0 END AS Credit,
                        (e."Quantity" * e."UnitCost")                                                              AS Amount,
                        CASE WHEN e."Reversed" THEN 'Reversed' WHEN e."Open" THEN 'Open' ELSE 'Closed' END         AS Status,
                        e."Reversed"                                                     AS IsReversed,
                        FALSE                                                            AS IsCorrection
                    FROM inv_item_ledger_entry e
                    LEFT JOIN inv_item i ON i."Id" = e."ItemId"
                    WHERE ((@hasTx AND e."TransactionNo" = ANY(@txNos)) OR (NOT @hasTx AND @hasDoc AND e."DocumentNo" = @doc))
                      AND (@postingDate IS NULL OR e."PostingDate" = @postingDate)
                    ORDER BY e."EntryNo"
                    LIMIT 200;
                    """;
                var itemRows = (await conn.QueryAsync<FindEntriesAuditRow>(new CommandDefinition(itemSql, subParams, cancellationToken: ct))).AsList();
                if (itemRows.Count > 0)
                    tables.Add(BuildTable("item_ledger_entry", "Item Ledger Entries", "Inventory", "/supply-chain/inventory/ledger", itemRows));
            }

            // Resolve clickable Source Document link if possible (Sales / Purchases / Bank)
            string? srcHref = null;
            string? srcLabel = null;
            if (!string.IsNullOrEmpty(resolvedDoc))
            {
                const string srcSql = """
                    SELECT 'sales' AS Kind, "Id", "DocumentNo", "DocumentType"::text AS DocType
                    FROM sales_document WHERE "DocumentNo" = @doc
                    UNION ALL
                    SELECT 'purch' AS Kind, "Id", "DocumentNo", "DocumentType"::text AS DocType
                    FROM purch_document WHERE "DocumentNo" = @doc
                    UNION ALL
                    SELECT 'bank'  AS Kind, "Id", "DocumentNo", "DocumentType"::text AS DocType
                    FROM bank_document  WHERE "DocumentNo" = @doc
                    LIMIT 1;
                    """;
                var src = await conn.QueryFirstOrDefaultAsync<(string Kind, int Id, string DocumentNo, string DocType)>(
                    new CommandDefinition(srcSql, new { doc = resolvedDoc }, cancellationToken: ct));
                if (!string.IsNullOrEmpty(src.Kind))
                {
                    (srcHref, srcLabel) = src.Kind switch
                    {
                        "sales" => ($"/trade/sales/documents/{src.Id}", $"Sales {src.DocType} {src.DocumentNo}"),
                        "purch" => ($"/trade/purchases/documents/{src.Id}", $"Purchase {src.DocType} {src.DocumentNo}"),
                        _ => ($"/finance/bank/documents/{src.Id}", $"Bank {src.DocType} {src.DocumentNo}")
                    };
                }
            }

            return new FindEntriesAuditResult(
                primaryTx,
                resolvedDoc,
                resolvedDate,
                resolvedSource,
                tables.Sum(t => t.Count),
                glRows.Sum(e => e.Debit),
                glRows.Sum(e => e.Credit),
                srcHref,
                srcLabel,
                tables);
        }, ct);

    private static FindEntriesAuditTable BuildTable(
        string key,
        string label,
        string module,
        string href,
        List<FindEntriesAuditRow> rows) =>
        new(
            key,
            label,
            module,
            rows.Count,
            rows.Sum(r => r.Debit),
            rows.Sum(r => r.Credit),
            rows.Sum(r => r.Amount),
            href,
            rows);
}
