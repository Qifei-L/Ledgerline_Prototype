using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Core.Primitives;
using Npgsql;

namespace Ledgerline.Modules.Reporting;

public sealed record DatasetColumn(
    string Field,
    string Label,
    string DataType = "string",
    bool Filterable = true,
    bool Groupable = false,
    bool Summable = false,
    string Align = "left");

public sealed record DatasetFilter(
    string Field,
    string Op = "eq",
    JsonElement? Value = null);

public sealed record DatasetQuery(
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    List<DatasetFilter>? Filters = null,
    List<string>? GroupBy = null,
    string? SortBy = null,
    string SortDir = "asc",
    int Page = 1,
    int PageSize = 50,
    string? Search = null);

public sealed record DatasetSchemaInfo(
    string Code,
    string Name,
    string Module,
    string Description,
    List<DatasetColumn> Columns);

public sealed record DatasetPageResult(
    string Code,
    List<DatasetColumn> Columns,
    List<Dictionary<string, object?>> Items,
    Dictionary<string, decimal> Summary,
    long Total,
    int Page,
    int PageSize,
    bool HasMore);

internal sealed record DatasetSpec(
    string Code,
    string Name,
    string Module,
    string Description,
    string FromClause,
    string? DateField,
    string DefaultSortField,
    string DefaultSortDir,
    List<DatasetColumn> Columns,
    Dictionary<string, string> SqlExprs);

/// <summary>
/// Pure PostgreSQL read-only dataset query engine mirroring Python's dataset_query.py + reporting/datasets.py.
/// Every column expression is strictly whitelisted at registration time; all filter values are Npgsql-parameterized.
/// </summary>
public static class SqlDatasetEngine
{
    public const int MaxPageSize = 200;

    private static readonly Dictionary<string, DatasetSpec> Registry = BuildRegistry();

    public static List<DatasetSchemaInfo> ListDatasets() =>
        Registry.Values
            .OrderBy(x => x.Module, StringComparer.Ordinal)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .Select(x => new DatasetSchemaInfo(x.Code, x.Name, x.Module, x.Description, x.Columns))
            .ToList();

    public static async Task<DatasetPageResult> QueryAsync(
        NpgsqlConnection conn,
        string code,
        DatasetQuery query,
        CancellationToken ct = default)
    {
        var key = (code ?? "").Trim().ToLowerInvariant();
        if (!Registry.TryGetValue(key, out var spec))
            throw new NotFoundDomainException($"Read-only dataset '{code}' is not registered.");

        if (query.FromDate.HasValue && query.ToDate.HasValue && query.FromDate.Value > query.ToDate.Value)
            throw new ValidationDomainException($"FromDate ({query.FromDate}) cannot be later than ToDate ({query.ToDate}).");

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? 50 : query.PageSize, 1, MaxPageSize);
        var colMap = spec.Columns.ToDictionary(c => c.Field, StringComparer.Ordinal);

        var whereParts = new List<string>();
        var parameters = new List<NpgsqlParameter>();
        int paramIdx = 0;

        string AddParam(object? val)
        {
            var name = $"@p{paramIdx++}";
            parameters.Add(new NpgsqlParameter(name, val ?? DBNull.Value));
            return name;
        }

        if (!string.IsNullOrEmpty(spec.DateField) && spec.SqlExprs.TryGetValue(spec.DateField, out var dateExpr))
        {
            if (query.FromDate.HasValue)
                whereParts.Add($"{dateExpr} >= {AddParam(query.FromDate.Value)}");
            if (query.ToDate.HasValue)
                whereParts.Add($"{dateExpr} <= {AddParam(query.ToDate.Value)}");
        }

        if (query.Filters != null)
        {
            foreach (var flt in query.Filters)
            {
                if (!colMap.TryGetValue(flt.Field, out var meta) || !meta.Filterable)
                    throw new ValidationDomainException($"Field '{flt.Field}' is not filterable in dataset '{spec.Code}'.");
                var expr = spec.SqlExprs[flt.Field];
                var op = (flt.Op ?? "eq").Trim().ToLowerInvariant();

                if (op == "in")
                {
                    if (flt.Value is not { ValueKind: JsonValueKind.Array } arr || arr.GetArrayLength() == 0)
                        throw new ValidationDomainException($"Filter '{flt.Field}' with op 'in' requires a non-empty JSON array.");
                    var placeholders = new List<string>();
                    foreach (var elem in arr.EnumerateArray())
                        placeholders.Add(AddParam(CoerceValue(elem, meta.DataType)));
                    whereParts.Add($"{expr} IN ({string.Join(", ", placeholders)})");
                }
                else
                {
                    var val = CoerceValue(flt.Value, meta.DataType);
                    switch (op)
                    {
                        case "eq": whereParts.Add($"{expr} = {AddParam(val)}"); break;
                        case "neq": whereParts.Add($"{expr} <> {AddParam(val)}"); break;
                        case "gte": whereParts.Add($"{expr} >= {AddParam(val)}"); break;
                        case "lte": whereParts.Add($"{expr} <= {AddParam(val)}"); break;
                        case "contains": whereParts.Add($"CAST({expr} AS TEXT) ILIKE {AddParam($"%{val}%")}"); break;
                        default: throw new ValidationDomainException($"Unsupported filter operator '{flt.Op}'.");
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = $"%{query.Search.Trim()}%";
            var searchCols = spec.Columns
                .Where(c => c.Filterable && c.DataType is "string" or "int" or "date")
                .Select(c => $"CAST({spec.SqlExprs[c.Field]} AS TEXT) ILIKE {AddParam(term)}")
                .ToList();
            if (searchCols.Count > 0)
                whereParts.Add($"({string.Join(" OR ", searchCols)})");
        }

        var whereSql = whereParts.Count > 0 ? $" WHERE {string.Join(" AND ", whereParts)}" : "";
        var groupByFields = (query.GroupBy ?? [])
            .Select(x => x.Trim())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var gf in groupByFields)
        {
            if (!colMap.TryGetValue(gf, out var gm) || !gm.Groupable)
                throw new ValidationDomainException($"Field '{gf}' is not groupable in dataset '{spec.Code}'.");
        }

        bool isGrouped = groupByFields.Count > 0;
        var activeColumns = isGrouped
            ? spec.Columns.Where(c => groupByFields.Contains(c.Field) || c.Summable).ToList()
            : spec.Columns;
        if (isGrouped && activeColumns.All(c => c.Field != "row_count"))
        {
            activeColumns.Add(new DatasetColumn("row_count", "Entries", "int", false, false, false));
        }

        var selectParts = new List<string>(activeColumns.Count);
        var orderExprs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var col in activeColumns)
        {
            if (isGrouped && col.Field == "row_count")
            {
                selectParts.Add("COUNT(*)::bigint AS \"row_count\"");
                orderExprs["row_count"] = "COUNT(*)";
                continue;
            }
            var rawExpr = spec.SqlExprs[col.Field];
            if (isGrouped && col.Summable)
            {
                var agg = $"COALESCE(SUM({rawExpr}), 0)";
                selectParts.Add($"{agg} AS \"{col.Field}\"");
                orderExprs[col.Field] = agg;
            }
            else
            {
                selectParts.Add($"{rawExpr} AS \"{col.Field}\"");
                orderExprs[col.Field] = rawExpr;
            }
        }

        var groupSql = isGrouped
            ? $" GROUP BY {string.Join(", ", groupByFields.Select(f => spec.SqlExprs[f]))}"
            : "";

        var sortField = !string.IsNullOrWhiteSpace(query.SortBy) && orderExprs.ContainsKey(query.SortBy.Trim())
            ? query.SortBy.Trim()
            : (orderExprs.ContainsKey(spec.DefaultSortField) ? spec.DefaultSortField : activeColumns[0].Field);
        var sortDir = string.Equals(query.SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        if (string.IsNullOrWhiteSpace(query.SortBy))
            sortDir = spec.DefaultSortDir;

        // 1. Total count + grand summary totals in one SQL round-trip
        var summableCols = spec.Columns.Where(c => c.Summable).ToList();
        var summarySelect = new StringBuilder();
        if (isGrouped)
        {
            summarySelect.Append($"SELECT COUNT(*) FROM (SELECT 1 FROM {spec.FromClause}{whereSql}{groupSql}) _g");
        }
        else
        {
            summarySelect.Append("SELECT COUNT(*)");
            foreach (var sc in summableCols)
                summarySelect.Append($", COALESCE(SUM({spec.SqlExprs[sc.Field]}), 0)");
            summarySelect.Append($" FROM {spec.FromClause}{whereSql}");
        }

        long total;
        var summary = new Dictionary<string, decimal>(StringComparer.Ordinal);
        await using (var countCmd = CloneCommand(conn, summarySelect.ToString(), parameters))
        await using (var rdr = await countCmd.ExecuteReaderAsync(ct))
        {
            await rdr.ReadAsync(ct);
            total = rdr.GetInt64(0);
            if (!isGrouped)
            {
                for (int i = 0; i < summableCols.Count; i++)
                    summary[summableCols[i].Field] = rdr.GetDecimal(i + 1);
            }
        }

        if (isGrouped && summableCols.Count > 0)
        {
            var sumSql = $"SELECT {string.Join(", ", summableCols.Select(sc => $"COALESCE(SUM({spec.SqlExprs[sc.Field]}), 0)"))} FROM {spec.FromClause}{whereSql}";
            await using var sumCmd = CloneCommand(conn, sumSql, parameters);
            await using var rdr = await sumCmd.ExecuteReaderAsync(ct);
            if (await rdr.ReadAsync(ct))
            {
                for (int i = 0; i < summableCols.Count; i++)
                    summary[summableCols[i].Field] = rdr.GetDecimal(i);
            }
        }

        // 2. Paginated data rows
        var offset = (page - 1) * pageSize;
        var dataSql = $"SELECT {string.Join(", ", selectParts)} FROM {spec.FromClause}{whereSql}{groupSql} ORDER BY {orderExprs[sortField]} {sortDir} LIMIT {pageSize} OFFSET {offset}";

        var items = new List<Dictionary<string, object?>>();
        await using (var dataCmd = CloneCommand(conn, dataSql, parameters))
        await using (var rdr = await dataCmd.ExecuteReaderAsync(ct))
        {
            while (await rdr.ReadAsync(ct))
            {
                var row = new Dictionary<string, object?>(activeColumns.Count, StringComparer.Ordinal);
                for (int i = 0; i < activeColumns.Count; i++)
                {
                    var val = rdr.IsDBNull(i) ? null : rdr.GetValue(i);
                    row[activeColumns[i].Field] = val;
                }
                items.Add(row);
            }
        }

        return new DatasetPageResult(spec.Code, activeColumns, items, summary, total, page, pageSize, offset + items.Count < total);
    }

    private static NpgsqlCommand CloneCommand(NpgsqlConnection conn, string sql, List<NpgsqlParameter> parameters)
    {
        var cmd = new NpgsqlCommand(sql, conn);
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.ParameterName, p.Value ?? DBNull.Value);
        return cmd;
    }

    private static object CoerceValue(JsonElement? raw, string dataType)
    {
        if (raw is not { } elem || elem.ValueKind == JsonValueKind.Null)
            throw new ValidationDomainException("Filter value cannot be null.");

        return dataType switch
        {
            "date" => DateOnly.Parse(elem.GetString() ?? throw new ValidationDomainException("Invalid date filter value.")),
            "decimal" => elem.ValueKind == JsonValueKind.Number ? elem.GetDecimal() : decimal.Parse(elem.GetString()!),
            "int" => elem.ValueKind == JsonValueKind.Number ? elem.GetInt32() : int.Parse(elem.GetString()!),
            "bool" => elem.ValueKind is JsonValueKind.True or JsonValueKind.False ? elem.GetBoolean() : bool.Parse(elem.GetString()!),
            _ => elem.ValueKind == JsonValueKind.String ? elem.GetString()! : elem.ToString()
        };
    }

    private static Dictionary<string, DatasetSpec> BuildRegistry()
    {
        var list = new List<DatasetSpec>
        {
            new(
                Code: "gl_entries",
                Name: "General Ledger Entries",
                Module: "gl",
                Description: "Posted G/L journal entries with account metadata, dynamic filtering, grouping, and SQL aggregation.",
                FromClause: "gl_entry e JOIN gl_account a ON a.\"Id\" = e.\"AccountId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("transaction_no", "Transaction No.", "int", Groupable: true, Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("account_code", "Account Code", "string", Groupable: true),
                    new("account_name", "Account Name", "string", Groupable: true),
                    new("source_code", "Source", "string", Groupable: true),
                    new("description", "Description", "string"),
                    new("debit_amount", "Debit", "decimal", Summable: true, Align: "right"),
                    new("credit_amount", "Credit", "decimal", Summable: true, Align: "right"),
                    new("amount", "Net Amount", "decimal", Summable: true, Align: "right"),
                    new("reversed", "Reversed", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["transaction_no"] = "e.\"TransactionNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["account_code"] = "a.\"Code\"",
                    ["account_name"] = "a.\"Name\"",
                    ["source_code"] = "e.\"SourceCode\"",
                    ["description"] = "e.\"Description\"",
                    ["debit_amount"] = "e.\"DebitAmount\"",
                    ["credit_amount"] = "e.\"CreditAmount\"",
                    ["amount"] = "e.\"Amount\"",
                    ["reversed"] = "e.\"Reversed\""
                }),

            new(
                Code: "ar_ledger",
                Name: "Customer AR Ledger",
                Module: "sales",
                Description: "Customer receivables ledger entries with open/remaining balances.",
                FromClause: "sales_cust_ledger_entry e JOIN sales_customer c ON c.\"Id\" = e.\"CustomerId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("due_date", "Due Date", "date", Groupable: true),
                    new("customer_no", "Customer No.", "string", Groupable: true),
                    new("customer_name", "Customer Name", "string", Groupable: true),
                    new("document_type", "Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("currency_code", "Currency", "string", Groupable: true),
                    new("amount", "Amount", "decimal", Summable: true, Align: "right"),
                    new("remaining_amount", "Remaining", "decimal", Summable: true, Align: "right"),
                    new("open", "Open", "bool", Groupable: true, Align: "center"),
                    new("reversed", "Reversed", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["due_date"] = "e.\"DueDate\"",
                    ["customer_no"] = "c.\"CustomerNo\"",
                    ["customer_name"] = "c.\"Name\"",
                    ["document_type"] = "e.\"DocumentType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["currency_code"] = "e.\"CurrencyCode\"",
                    ["amount"] = "e.\"Amount\"",
                    ["remaining_amount"] = "e.\"RemainingAmount\"",
                    ["open"] = "e.\"Open\"",
                    ["reversed"] = "e.\"Reversed\""
                }),

            new(
                Code: "ap_ledger",
                Name: "Vendor AP Ledger",
                Module: "purchases",
                Description: "Vendor payables ledger entries with open/remaining balances.",
                FromClause: "purch_vend_ledger_entry e JOIN purch_vendor v ON v.\"Id\" = e.\"VendorId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("due_date", "Due Date", "date", Groupable: true),
                    new("vendor_no", "Vendor No.", "string", Groupable: true),
                    new("vendor_name", "Vendor Name", "string", Groupable: true),
                    new("document_type", "Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("currency_code", "Currency", "string", Groupable: true),
                    new("amount", "Amount", "decimal", Summable: true, Align: "right"),
                    new("remaining_amount", "Remaining", "decimal", Summable: true, Align: "right"),
                    new("open", "Open", "bool", Groupable: true, Align: "center"),
                    new("reversed", "Reversed", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["due_date"] = "e.\"DueDate\"",
                    ["vendor_no"] = "v.\"VendorNo\"",
                    ["vendor_name"] = "v.\"Name\"",
                    ["document_type"] = "e.\"DocumentType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["currency_code"] = "e.\"CurrencyCode\"",
                    ["amount"] = "e.\"Amount\"",
                    ["remaining_amount"] = "e.\"RemainingAmount\"",
                    ["open"] = "e.\"Open\"",
                    ["reversed"] = "e.\"Reversed\""
                }),

            new(
                Code: "bank_ledger",
                Name: "Bank Ledger Entries",
                Module: "bank",
                Description: "Bank account receipts, payments, and reconciliation status.",
                FromClause: "bank_ledger_entry e JOIN bank_account b ON b.\"Id\" = e.\"BankAccountId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("bank_code", "Bank Code", "string", Groupable: true),
                    new("bank_name", "Bank Name", "string", Groupable: true),
                    new("document_type", "Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("currency_code", "Currency", "string", Groupable: true),
                    new("amount", "Amount", "decimal", Summable: true, Align: "right"),
                    new("amount_lcy", "Amount (LCY)", "decimal", Summable: true, Align: "right"),
                    new("reconciled", "Reconciled", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["bank_code"] = "b.\"Code\"",
                    ["bank_name"] = "b.\"Name\"",
                    ["document_type"] = "e.\"DocumentType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["currency_code"] = "e.\"CurrencyCode\"",
                    ["amount"] = "e.\"Amount\"",
                    ["amount_lcy"] = "e.\"AmountLcy\"",
                    ["reconciled"] = "(NOT e.\"Open\")"
                }),

            new(
                Code: "item_ledger",
                Name: "Item Ledger Entries",
                Module: "inventory",
                Description: "Physical inventory movements, open layers, and lot/serial tracking.",
                FromClause: "inv_item_ledger_entry e JOIN inv_item i ON i.\"Id\" = e.\"ItemId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("item_no", "Item No.", "string", Groupable: true),
                    new("item_description", "Item Description", "string", Groupable: true),
                    new("location_code", "Location", "string", Groupable: true),
                    new("entry_type", "Entry Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("lot_no", "Lot No.", "string", Groupable: true),
                    new("serial_no", "Serial No.", "string", Groupable: true),
                    new("quantity", "Quantity", "decimal", Summable: true, Align: "right"),
                    new("remaining_quantity", "Remaining Qty", "decimal", Summable: true, Align: "right"),
                    new("open", "Open", "bool", Groupable: true, Align: "center"),
                    new("completely_invoiced", "Invoiced", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["item_no"] = "i.\"ItemNo\"",
                    ["item_description"] = "i.\"Description\"",
                    ["location_code"] = "e.\"LocationCode\"",
                    ["entry_type"] = "e.\"EntryType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["lot_no"] = "e.\"LotNo\"",
                    ["serial_no"] = "e.\"SerialNo\"",
                    ["quantity"] = "e.\"Quantity\"",
                    ["remaining_quantity"] = "e.\"RemainingQuantity\"",
                    ["open"] = "e.\"Open\"",
                    ["completely_invoiced"] = "e.\"CompletelyInvoiced\""
                }),

            new(
                Code: "value_entries",
                Name: "Inventory Value Entries",
                Module: "inventory",
                Description: "Direct cost, expected cost, revaluation, landed cost, and variance valuation entries.",
                FromClause: "inv_value_entry e JOIN inv_item i ON i.\"Id\" = e.\"ItemId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("item_no", "Item No.", "string", Groupable: true),
                    new("location_code", "Location", "string", Groupable: true),
                    new("value_entry_type", "Value Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("valued_quantity", "Valued Qty", "decimal", Summable: true, Align: "right"),
                    new("cost_amount_actual", "Cost (Actual)", "decimal", Summable: true, Align: "right"),
                    new("cost_amount_expected", "Cost (Expected)", "decimal", Summable: true, Align: "right"),
                    new("sales_amount_actual", "Sales Amount", "decimal", Summable: true, Align: "right")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["item_no"] = "i.\"ItemNo\"",
                    ["location_code"] = "e.\"LocationCode\"",
                    ["value_entry_type"] = "e.\"ValueEntryType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["valued_quantity"] = "e.\"ValuedQuantity\"",
                    ["cost_amount_actual"] = "e.\"CostAmountActual\"",
                    ["cost_amount_expected"] = "e.\"CostAmountExpected\"",
                    ["sales_amount_actual"] = "e.\"SalesAmountActual\""
                }),

            new(
                Code: "fa_ledger",
                Name: "Fixed Asset Ledger Entries",
                Module: "assets",
                Description: "Fixed asset acquisitions, depreciation, write-downs, appreciation, reclassifications, and disposals.",
                FromClause: "fa_ledger_entry e JOIN fa_fixed_asset a ON a.\"Id\" = e.\"FixedAssetId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("asset_no", "Asset No.", "string", Groupable: true),
                    new("asset_description", "Asset Description", "string", Groupable: true),
                    new("book_code", "Book", "string", Groupable: true),
                    new("posting_type", "Posting Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("amount", "Amount", "decimal", Summable: true, Align: "right"),
                    new("reversed", "Reversed", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["asset_no"] = "a.\"AssetNo\"",
                    ["asset_description"] = "a.\"Description\"",
                    ["book_code"] = "e.\"BookCode\"",
                    ["posting_type"] = "e.\"PostingType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["amount"] = "e.\"Amount\"",
                    ["reversed"] = "e.\"Reversed\""
                }),

            new(
                Code: "vat_entries",
                Name: "VAT Register Entries",
                Module: "tax",
                Description: "Sales and purchase VAT register entries grouped by tax type, business group, and product group.",
                FromClause: "tax_vat_entry e",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("vat_date", "VAT Date", "date", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("type", "Direction", "string", Groupable: true),
                    new("tax_type_code", "Tax Type", "string", Groupable: true),
                    new("bus_code", "Bus. Group", "string", Groupable: true),
                    new("prod_code", "Prod. Group", "string", Groupable: true),
                    new("base_amount", "Tax Base", "decimal", Summable: true, Align: "right"),
                    new("vat_amount", "VAT Amount", "decimal", Summable: true, Align: "right"),
                    new("unrealized", "Unrealized", "bool", Groupable: true, Align: "center"),
                    new("reversed", "Reversed", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["vat_date"] = "e.\"VatDate\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["type"] = "e.\"Type\"",
                    ["tax_type_code"] = "e.\"TaxTypeCode\"",
                    ["bus_code"] = "e.\"BusCode\"",
                    ["prod_code"] = "e.\"ProdCode\"",
                    ["base_amount"] = "e.\"BaseAmount\"",
                    ["vat_amount"] = "e.\"VatAmount\"",
                    ["unrealized"] = "e.\"Unrealized\"",
                    ["reversed"] = "e.\"Reversed\""
                }),

            new(
                Code: "gl_registers",
                Name: "G/L Registers",
                Module: "gl",
                Description: "Immutable audit registers recording every posted G/L transaction entry range and source.",
                FromClause: "gl_register e",
                DateField: "posting_date",
                DefaultSortField: "register_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("register_no", "Register No.", "int", Align: "right"),
                    new("transaction_no", "Transaction No.", "int", Groupable: true, Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("source_code", "Source", "string", Groupable: true),
                    new("reason_code", "Reason", "string", Groupable: true),
                    new("from_entry_no", "From Entry", "int", Align: "right"),
                    new("to_entry_no", "To Entry", "int", Align: "right"),
                    new("entry_count", "Entry Count", "int", Filterable: false, Summable: true, Align: "right"),
                    new("user_id", "User", "string", Groupable: true)
                ],
                SqlExprs: new()
                {
                    ["register_no"] = "e.\"RegisterNo\"",
                    ["transaction_no"] = "e.\"TransactionNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["source_code"] = "e.\"SourceCode\"",
                    ["reason_code"] = "e.\"ReasonCode\"",
                    ["from_entry_no"] = "e.\"FromEntryNo\"",
                    ["to_entry_no"] = "e.\"ToEntryNo\"",
                    ["entry_count"] = "(e.\"ToEntryNo\" - e.\"FromEntryNo\" + 1)",
                    ["user_id"] = "e.\"UserId\""
                }),

            new(
                Code: "wht_entries",
                Name: "Withholding Tax Entries",
                Module: "tax",
                Description: "Posted withholding tax entries grouped by tax type, business group, and product group.",
                FromClause: "tax_wht_entry e",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("transaction_no", "Transaction No.", "int", Groupable: true, Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("type", "Direction", "string", Groupable: true),
                    new("tax_type_code", "Tax Type", "string", Groupable: true),
                    new("bus_code", "Bus. Group", "string", Groupable: true),
                    new("prod_code", "Prod. Group", "string", Groupable: true),
                    new("base_amount", "Tax Base", "decimal", Summable: true, Align: "right"),
                    new("wht_amount", "WHT Amount", "decimal", Summable: true, Align: "right"),
                    new("reversed", "Reversed", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["transaction_no"] = "e.\"TransactionNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["type"] = "e.\"Type\"",
                    ["tax_type_code"] = "e.\"TaxTypeCode\"",
                    ["bus_code"] = "e.\"BusCode\"",
                    ["prod_code"] = "e.\"ProdCode\"",
                    ["base_amount"] = "e.\"BaseAmount\"",
                    ["wht_amount"] = "e.\"WhtAmount\"",
                    ["reversed"] = "e.\"Reversed\""
                }),

            new(
                Code: "journal_vouchers",
                Name: "Journal Vouchers",
                Module: "gl",
                Description: "General journal vouchers across Draft, Posted, and Reversed states.",
                FromClause: "journal_voucher d",
                DateField: "posting_date",
                DefaultSortField: "id",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("id", "ID", "int", Align: "right"),
                    new("voucher_no", "Voucher No.", "string", Groupable: true),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("document_date", "Document Date", "date", Groupable: true),
                    new("source_code", "Source", "string", Groupable: true),
                    new("status", "Status", "string", Groupable: true),
                    new("description", "Description", "string"),
                    new("posted_transaction_no", "Tx No.", "int", Align: "right"),
                    new("line_count", "Lines", "int", Filterable: false, Summable: true, Align: "right"),
                    new("created_by", "Created By", "string", Groupable: true)
                ],
                SqlExprs: new()
                {
                    ["id"] = "d.\"Id\"",
                    ["voucher_no"] = "d.\"VoucherNo\"",
                    ["posting_date"] = "d.\"PostingDate\"",
                    ["document_date"] = "d.\"DocumentDate\"",
                    ["source_code"] = "d.\"SourceCode\"",
                    ["status"] = "d.\"Status\"",
                    ["description"] = "d.\"Description\"",
                    ["posted_transaction_no"] = "d.\"PostedTransactionNo\"",
                    ["line_count"] = "(SELECT COUNT(*) FROM journal_voucher_line jl WHERE jl.\"VoucherId\" = d.\"Id\")",
                    ["created_by"] = "d.\"CreatedBy\""
                }),

            new(
                Code: "sales_documents",
                Name: "Sales Documents",
                Module: "sales",
                Description: "Sales quotes, orders, invoices, and credit memos with customer and status filtering.",
                FromClause: "sales_document d JOIN sales_customer c ON c.\"Id\" = d.\"CustomerId\"",
                DateField: "posting_date",
                DefaultSortField: "id",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("id", "ID", "int", Align: "right"),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("document_type", "Type", "string", Groupable: true),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("due_date", "Due Date", "date", Groupable: true),
                    new("customer_no", "Customer No.", "string", Groupable: true),
                    new("customer_name", "Customer", "string", Groupable: true),
                    new("currency_code", "Currency", "string", Groupable: true),
                    new("net_amount", "Net Amount", "decimal", Summable: true, Align: "right"),
                    new("tax_amount", "Tax Amount", "decimal", Summable: true, Align: "right"),
                    new("gross_amount", "Gross Amount", "decimal", Summable: true, Align: "right"),
                    new("status", "Status", "string", Groupable: true),
                    new("transaction_no", "Tx No.", "int", Align: "right")
                ],
                SqlExprs: new()
                {
                    ["id"] = "d.\"Id\"",
                    ["document_no"] = "d.\"DocumentNo\"",
                    ["document_type"] = "d.\"DocumentType\"",
                    ["posting_date"] = "d.\"PostingDate\"",
                    ["due_date"] = "d.\"DueDate\"",
                    ["customer_no"] = "c.\"CustomerNo\"",
                    ["customer_name"] = "c.\"Name\"",
                    ["currency_code"] = "d.\"CurrencyCode\"",
                    ["net_amount"] = "d.\"NetAmount\"",
                    ["tax_amount"] = "d.\"TaxAmount\"",
                    ["gross_amount"] = "d.\"GrossAmount\"",
                    ["status"] = "d.\"Status\"",
                    ["transaction_no"] = "d.\"TransactionNo\""
                }),

            new(
                Code: "purchase_documents",
                Name: "Purchase Documents",
                Module: "purchases",
                Description: "Purchase quotes, orders, invoices, and credit memos with vendor and status filtering.",
                FromClause: "purch_document d JOIN purch_vendor v ON v.\"Id\" = d.\"VendorId\"",
                DateField: "posting_date",
                DefaultSortField: "id",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("id", "ID", "int", Align: "right"),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("document_type", "Type", "string", Groupable: true),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("due_date", "Due Date", "date", Groupable: true),
                    new("vendor_no", "Vendor No.", "string", Groupable: true),
                    new("vendor_name", "Vendor", "string", Groupable: true),
                    new("vendor_invoice_no", "Vendor Inv. No.", "string", Groupable: true),
                    new("currency_code", "Currency", "string", Groupable: true),
                    new("net_amount", "Net Amount", "decimal", Summable: true, Align: "right"),
                    new("tax_amount", "Tax Amount", "decimal", Summable: true, Align: "right"),
                    new("gross_amount", "Gross Amount", "decimal", Summable: true, Align: "right"),
                    new("status", "Status", "string", Groupable: true),
                    new("transaction_no", "Tx No.", "int", Align: "right")
                ],
                SqlExprs: new()
                {
                    ["id"] = "d.\"Id\"",
                    ["document_no"] = "d.\"DocumentNo\"",
                    ["document_type"] = "d.\"DocumentType\"",
                    ["posting_date"] = "d.\"PostingDate\"",
                    ["due_date"] = "d.\"DueDate\"",
                    ["vendor_no"] = "v.\"VendorNo\"",
                    ["vendor_name"] = "v.\"Name\"",
                    ["vendor_invoice_no"] = "d.\"VendorInvoiceNo\"",
                    ["currency_code"] = "d.\"CurrencyCode\"",
                    ["net_amount"] = "d.\"NetAmount\"",
                    ["tax_amount"] = "d.\"TaxAmount\"",
                    ["gross_amount"] = "d.\"GrossAmount\"",
                    ["status"] = "d.\"Status\"",
                    ["transaction_no"] = "d.\"TransactionNo\""
                }),

            new(
                Code: "bank_documents",
                Name: "Bank Documents",
                Module: "bank",
                Description: "Bank payments, receipts, transfers, charges, interest, and adjustment vouchers.",
                FromClause: "bank_document d JOIN bank_account b ON b.\"Id\" = d.\"BankAccountId\"",
                DateField: "posting_date",
                DefaultSortField: "id",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("id", "ID", "int", Align: "right"),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("document_type", "Type", "string", Groupable: true),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("bank_code", "Bank Code", "string", Groupable: true),
                    new("bank_name", "Bank Name", "string", Groupable: true),
                    new("currency_code", "Currency", "string", Groupable: true),
                    new("total_bank_amount", "Amount", "decimal", Summable: true, Align: "right"),
                    new("status", "Status", "string", Groupable: true),
                    new("description", "Description", "string"),
                    new("transaction_no", "Tx No.", "int", Align: "right")
                ],
                SqlExprs: new()
                {
                    ["id"] = "d.\"Id\"",
                    ["document_no"] = "d.\"DocumentNo\"",
                    ["document_type"] = "d.\"DocumentType\"",
                    ["posting_date"] = "d.\"PostingDate\"",
                    ["bank_code"] = "b.\"Code\"",
                    ["bank_name"] = "b.\"Name\"",
                    ["currency_code"] = "d.\"CurrencyCode\"",
                    ["total_bank_amount"] = "d.\"TotalBankAmount\"",
                    ["status"] = "d.\"Status\"",
                    ["description"] = "d.\"Description\"",
                    ["transaction_no"] = "d.\"TransactionNo\""
                }),

            new(
                Code: "change_log_entries",
                Name: "Change Log Entries",
                Module: "foundation",
                Description: "Immutable audit trail of field-level inserts, modifications, and deletions across master and setup tables.",
                FromClause: "fnd_change_log_entry e",
                DateField: "created_date",
                DefaultSortField: "id",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("id", "Log ID", "int", Align: "right"),
                    new("created_date", "Date", "date", Groupable: true),
                    new("table_name", "Table", "string", Groupable: true),
                    new("record_key", "Record Key", "string", Groupable: true),
                    new("change_type", "Change Type", "string", Groupable: true),
                    new("field_name", "Field", "string", Groupable: true),
                    new("old_value", "Old Value", "string"),
                    new("new_value", "New Value", "string"),
                    new("change_count", "Changes", "int", Filterable: false, Summable: true, Align: "right"),
                    new("actor", "Actor", "string", Groupable: true)
                ],
                SqlExprs: new()
                {
                    ["id"] = "e.\"Id\"",
                    ["created_date"] = "e.\"CreatedAt\"::date",
                    ["table_name"] = "e.\"TableName\"",
                    ["record_key"] = "e.\"RecordKey\"",
                    ["change_type"] = "e.\"ChangeType\"",
                    ["field_name"] = "e.\"FieldName\"",
                    ["old_value"] = "e.\"OldValue\"",
                    ["new_value"] = "e.\"NewValue\"",
                    ["change_count"] = "1",
                    ["actor"] = "e.\"Actor\""
                }),

            new(
                Code: "approval_entries",
                Name: "Approval Entries",
                Module: "operations",
                Description: "Workflow approval step entries linked to approval requests with status, approver, and document amounts.",
                FromClause: "approval_entry e JOIN approval_request r ON r.\"Id\" = e.\"RequestId\"",
                DateField: "created_date",
                DefaultSortField: "id",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("id", "Entry ID", "int", Align: "right"),
                    new("created_date", "Requested Date", "date", Groupable: true),
                    new("doc_type", "Doc Type", "string", Groupable: true),
                    new("doc_no", "Document No.", "string", Groupable: true),
                    new("step", "Step", "int", Align: "right"),
                    new("approver_user_id", "Approver ID", "int", Groupable: true, Align: "right"),
                    new("status", "Status", "string", Groupable: true),
                    new("currency", "Currency", "string", Groupable: true),
                    new("amount", "Amount", "decimal", Summable: true, Align: "right"),
                    new("comment", "Comment", "string")
                ],
                SqlExprs: new()
                {
                    ["id"] = "e.\"Id\"",
                    ["created_date"] = "r.\"CreatedAtUtc\"::date",
                    ["doc_type"] = "r.\"DocType\"",
                    ["doc_no"] = "r.\"DocNo\"",
                    ["step"] = "e.\"Step\"",
                    ["approver_user_id"] = "e.\"ApproverUserId\"",
                    ["status"] = "e.\"Status\"",
                    ["currency"] = "r.\"Currency\"",
                    ["amount"] = "r.\"Amount\"",
                    ["comment"] = "e.\"Comment\""
                }),

            new(
                Code: "project_ledger_entries",
                Name: "Project Ledger Entries",
                Module: "operations",
                Description: "Project (Job) usage, cost, and billing ledger entries across WBS tasks and WIP calculations.",
                FromClause: "prj_ledger_entry e JOIN prj_project p ON p.\"Id\" = e.\"ProjectId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("project_no", "Project No.", "string", Groupable: true),
                    new("project_name", "Project Name", "string", Groupable: true),
                    new("task_code", "Task Code", "string", Groupable: true),
                    new("entry_type", "Entry Type", "string", Groupable: true),
                    new("source_kind", "Source Kind", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("quantity", "Qty", "decimal", Summable: true, Align: "right"),
                    new("total_cost", "Total Cost", "decimal", Summable: true, Align: "right"),
                    new("total_price", "Total Price", "decimal", Summable: true, Align: "right"),
                    new("billable", "Billable", "bool", Groupable: true, Align: "center"),
                    new("invoiced", "Invoiced", "bool", Groupable: true, Align: "center")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["project_no"] = "p.\"ProjectNo\"",
                    ["project_name"] = "p.\"Name\"",
                    ["task_code"] = "e.\"TaskCode\"",
                    ["entry_type"] = "e.\"EntryType\"",
                    ["source_kind"] = "e.\"SourceKind\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["quantity"] = "e.\"Quantity\"",
                    ["total_cost"] = "e.\"TotalCost\"",
                    ["total_price"] = "e.\"TotalPrice\"",
                    ["billable"] = "e.\"Billable\"",
                    ["invoiced"] = "e.\"Invoiced\""
                }),

            new(
                Code: "resource_ledger_entries",
                Name: "Resource Ledger Entries",
                Module: "operations",
                Description: "Resource capacity, usage, cost, and sales ledger entries across staff and machine resources.",
                FromClause: "res_ledger_entry e JOIN res_resource r ON r.\"Id\" = e.\"ResourceId\"",
                DateField: "posting_date",
                DefaultSortField: "entry_no",
                DefaultSortDir: "DESC",
                Columns:
                [
                    new("entry_no", "Entry No.", "int", Align: "right"),
                    new("posting_date", "Posting Date", "date", Groupable: true),
                    new("resource_no", "Resource No.", "string", Groupable: true),
                    new("resource_name", "Resource Name", "string", Groupable: true),
                    new("entry_type", "Entry Type", "string", Groupable: true),
                    new("document_no", "Document No.", "string", Groupable: true),
                    new("description", "Description", "string"),
                    new("quantity", "Qty", "decimal", Summable: true, Align: "right"),
                    new("total_cost", "Total Cost", "decimal", Summable: true, Align: "right"),
                    new("total_price", "Total Price", "decimal", Summable: true, Align: "right")
                ],
                SqlExprs: new()
                {
                    ["entry_no"] = "e.\"EntryNo\"",
                    ["posting_date"] = "e.\"PostingDate\"",
                    ["resource_no"] = "r.\"ResourceNo\"",
                    ["resource_name"] = "r.\"Name\"",
                    ["entry_type"] = "e.\"EntryType\"",
                    ["document_no"] = "e.\"DocumentNo\"",
                    ["description"] = "e.\"Description\"",
                    ["quantity"] = "e.\"Quantity\"",
                    ["total_cost"] = "e.\"TotalCost\"",
                    ["total_price"] = "e.\"TotalPrice\""
                })
        };

        return list.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
    }
}
