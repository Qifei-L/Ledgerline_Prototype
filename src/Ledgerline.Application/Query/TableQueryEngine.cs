using System.Collections;
using System.Globalization;
using System.Text.Json;
using Ledgerline.Application.Files;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Query;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Query;

/// Generic, strongly-typed in-memory query engine for the Unified Table Query Protocol.
/// Supports case-insensitive search across all values, typed filtering (decimal/int/DateTime/bool/string),
/// multi-column sorting, and clamped pagination (Page >= 1, PageSize 1..200).
public static class TableQueryEngine
{
    public const int MinPageSize = 1;
    public const int MaxPageSize = 200;

    public static TableQueryResult<Dictionary<string, object?>> Execute(
        IEnumerable<Dictionary<string, object?>> rows,
        TableQueryReq? req)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var query = req ?? new TableQueryReq();

        IEnumerable<Dictionary<string, object?>> pipeline = rows;

        // 1. Full-row case-insensitive search (supports multi-token whitespace queries)
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var tokens = query.Search
                .Trim()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (tokens.Length > 0)
            {
                pipeline = pipeline.Where(row => MatchesSearch(row, tokens));
            }
        }

        // 2. Typed field filters
        if (query.Filters is { Count: > 0 })
        {
            var activeFilters = query.Filters
                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.Field))
                .ToList();

            foreach (var filter in activeFilters)
            {
                var captured = filter;
                pipeline = pipeline.Where(row => MatchesFilter(row, captured));
            }
        }

        // 3. Multi-column typed sorting
        if (query.Sorts is { Count: > 0 })
        {
            IOrderedEnumerable<Dictionary<string, object?>>? ordered = null;
            foreach (var sort in query.Sorts)
            {
                if (sort == null || string.IsNullOrWhiteSpace(sort.Field)) continue;
                var field = sort.Field.Trim();

                if (ordered == null)
                {
                    ordered = sort.Desc
                        ? pipeline.OrderByDescending(row => GetFieldValue(row, field), TypedValueComparer.Instance)
                        : pipeline.OrderBy(row => GetFieldValue(row, field), TypedValueComparer.Instance);
                }
                else
                {
                    ordered = sort.Desc
                        ? ordered.ThenByDescending(row => GetFieldValue(row, field), TypedValueComparer.Instance)
                        : ordered.ThenBy(row => GetFieldValue(row, field), TypedValueComparer.Instance);
                }
            }

            if (ordered != null)
                pipeline = ordered;
        }

        // 4. Materialize & clamp pagination
        var matched = pipeline.ToList();
        var totalCount = matched.Count;
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, MinPageSize, MaxPageSize);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var items = matched
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new TableQueryResult<Dictionary<string, object?>>(
            items,
            totalCount,
            page,
            pageSize,
            totalPages);
    }

    static bool MatchesSearch(Dictionary<string, object?> row, string[] tokens)
    {
        if (row.Count == 0) return false;

        foreach (var token in tokens)
        {
            var tokenMatched = false;
            foreach (var val in row.Values)
            {
                if (val == null) continue;
                var text = FormatValue(val);
                if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    tokenMatched = true;
                    break;
                }
            }

            if (!tokenMatched) return false;
        }

        return true;
    }

    static bool MatchesFilter(Dictionary<string, object?> row, TableFilter filter)
    {
        var raw = GetFieldValue(row, filter.Field.Trim());
        var target = filter.Value ?? "";

        return filter.Op switch
        {
            TableFilterOp.Eq => EqualsTyped(raw, target),
            TableFilterOp.Neq => !EqualsTyped(raw, target),
            TableFilterOp.Contains => raw != null && FormatValue(raw).Contains(target, StringComparison.OrdinalIgnoreCase),
            TableFilterOp.StartsWith => raw != null && FormatValue(raw).StartsWith(target, StringComparison.OrdinalIgnoreCase),
            TableFilterOp.Gt => CompareTyped(raw, target, out var cmp) && cmp > 0,
            TableFilterOp.Gte => CompareTyped(raw, target, out var cmp) && cmp >= 0,
            TableFilterOp.Lt => CompareTyped(raw, target, out var cmp) && cmp < 0,
            TableFilterOp.Lte => CompareTyped(raw, target, out var cmp) && cmp <= 0,
            TableFilterOp.In => MatchesIn(raw, target),
            _ => false
        };
    }

    static bool MatchesIn(object? raw, string target)
    {
        if (string.IsNullOrEmpty(target))
            return raw == null || string.IsNullOrEmpty(FormatValue(raw));

        var parts = target.Split([',', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (EqualsTyped(raw, part))
                return true;
        }
        return false;
    }

    static object? GetFieldValue(Dictionary<string, object?> row, string field)
    {
        if (row.TryGetValue(field, out var exact))
            return UnwrapValue(exact);

        foreach (var kv in row)
        {
            if (kv.Key.Equals(field, StringComparison.OrdinalIgnoreCase))
                return UnwrapValue(kv.Value);
        }

        return null;
    }

    static object? UnwrapValue(object? val)
    {
        if (val is not JsonElement je) return val;

        return je.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => je.TryGetDecimal(out var dec) ? dec : je.GetDouble(),
            JsonValueKind.String => je.GetString(),
            _ => je.ToString()
        };
    }

    static bool EqualsTyped(object? raw, string target)
    {
        if (raw == null)
            return string.IsNullOrEmpty(target) || target.Equals("null", StringComparison.OrdinalIgnoreCase);

        if (raw is bool b)
            return TryParseBool(target, out var tb) && b == tb;

        if (TryAsDecimal(raw, out var leftDec))
            return decimal.TryParse(target.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rightDec)
                   && leftDec == rightDec;

        if (TryAsDateTime(raw, out var leftDt))
        {
            if (!TryParseDateTime(target, out var rightDt, out var dateOnly))
                return false;
            return dateOnly ? leftDt.Date == rightDt.Date : leftDt == rightDt;
        }

        return string.Equals(FormatValue(raw), target.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    static bool CompareTyped(object? raw, string target, out int result)
    {
        result = 0;
        if (raw == null) return false;

        if (raw is bool b)
        {
            if (!TryParseBool(target, out var tb)) return false;
            result = b.CompareTo(tb);
            return true;
        }

        if (TryAsDecimal(raw, out var leftDec))
        {
            if (!decimal.TryParse(target.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rightDec))
                return false;
            result = decimal.Compare(leftDec, rightDec);
            return true;
        }

        if (TryAsDateTime(raw, out var leftDt))
        {
            if (!TryParseDateTime(target, out var rightDt, out var dateOnly))
                return false;
            result = dateOnly
                ? DateTime.Compare(leftDt.Date, rightDt.Date)
                : DateTime.Compare(leftDt, rightDt);
            return true;
        }

        result = StringComparer.OrdinalIgnoreCase.Compare(FormatValue(raw), target.Trim());
        return true;
    }

    static bool TryAsDecimal(object? value, out decimal result)
    {
        switch (value)
        {
            case decimal d:
                result = d;
                return true;
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case short s:
                result = s;
                return true;
            case byte b:
                result = b;
                return true;
            case uint ui:
                result = ui;
                return true;
            case ulong ul:
                result = ul;
                return true;
            case ushort us:
                result = us;
                return true;
            case sbyte sb:
                result = sb;
                return true;
            case double dbl when !double.IsNaN(dbl) && !double.IsInfinity(dbl):
                result = Convert.ToDecimal(dbl, CultureInfo.InvariantCulture);
                return true;
            case float flt when !float.IsNaN(flt) && !float.IsInfinity(flt):
                result = Convert.ToDecimal(flt, CultureInfo.InvariantCulture);
                return true;
            default:
                result = 0m;
                return false;
        }
    }

    static bool TryAsDateTime(object? value, out DateTime result)
    {
        switch (value)
        {
            case DateTime dt:
                result = dt;
                return true;
            case DateTimeOffset dto:
                result = dto.UtcDateTime;
                return true;
            case DateOnly d:
                result = d.ToDateTime(TimeOnly.MinValue);
                return true;
            default:
                result = default;
                return false;
        }
    }

    static bool TryParseDateTime(string raw, out DateTime result, out bool dateOnly)
    {
        var trimmed = raw.Trim();
        dateOnly = !trimmed.Contains(':') && !trimmed.Contains('T', StringComparison.OrdinalIgnoreCase);

        if (DateTime.TryParseExact(
            trimmed,
            ["yyyy-MM-dd", "yyyy/MM/dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "O"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal,
            out result))
        {
            return true;
        }

        return DateTime.TryParse(
            trimmed,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal,
            out result);
    }

    static bool TryParseBool(string raw, out bool result)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "true" or "1" or "yes" or "y":
                result = true;
                return true;
            case "false" or "0" or "no" or "n":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    internal static string FormatValue(object? value) => value switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero
            ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal dec => dec.ToString(CultureInfo.InvariantCulture),
        IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable seq => string.Join(", ", seq.Cast<object?>().Select(FormatValue)),
        _ => value.ToString() ?? ""
    };

    sealed class TypedValueComparer : IComparer<object?>
    {
        public static readonly TypedValueComparer Instance = new();

        public int Compare(object? x, object? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;

            if (TryAsDecimal(x, out var dx) && TryAsDecimal(y, out var dy))
                return decimal.Compare(dx, dy);

            if (TryAsDateTime(x, out var tx) && TryAsDateTime(y, out var ty))
                return DateTime.Compare(tx, ty);

            if (x is bool bx && y is bool by)
                return bx.CompareTo(by);

            return StringComparer.OrdinalIgnoreCase.Compare(FormatValue(x), FormatValue(y));
        }
    }
}

/// Executes Unified Table Query requests across live datasets of any accounting book.
public sealed class DatasetQueryService(
    MultiBookManager books,
    FixedAssetService fixedAssets,
    FileCenterService files,
    AccessControlService access,
    BookCommandExecutor exec)
{
    static IReadOnlyList<TableDatasetInfo> Catalog => L.Cached<IReadOnlyList<TableDatasetInfo>>(() => [
        new("accounts", L.T("Chart of accounts table"), Permissions.GlRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Account code"), TableFieldKind.Code),
            new("name", L.T("Account name"), TableFieldKind.Text),
            new("debit", L.T("Debit amount (total)"), TableFieldKind.Money),
            new("credit", L.T("Credit amount (total)"), TableFieldKind.Money),
            new("balance", L.T("Ending balance"), TableFieldKind.Money)
        ]),
        new("entries", L.T("General ledger entries"), Permissions.GlRead,
        [
            new("no", L.T("Entry no."), TableFieldKind.Integer),
            new("date", L.T("Posting date (alias)"), TableFieldKind.Date),
            new("docId", L.T("Document ID"), TableFieldKind.Integer),
            new("docNo", L.T("Document no."), TableFieldKind.Code),
            new("accountId", L.T("Account ID"), TableFieldKind.Integer),
            new("accountCode", L.T("Account code"), TableFieldKind.Code),
            new("accountName", L.T("Account name"), TableFieldKind.Text),
            new("debit", L.T("Debit"), TableFieldKind.Money),
            new("credit", L.T("Credit"), TableFieldKind.Money),
            new("net", L.T("Net amount"), TableFieldKind.Money),
            new("contactId", L.T("Customer/vendor ID"), TableFieldKind.Integer),
            new("contactName", L.T("Business partner"), TableFieldKind.Text),
            new("memo", L.T("Summary"), TableFieldKind.Text),
            new("dept", L.T("Department"), TableFieldKind.Code),
            new("project", L.T("Project"), TableFieldKind.Code),
            new("sourceCode", L.T("Source code"), TableFieldKind.Code),
            new("transactionNo", L.T("Transaction no."), TableFieldKind.Integer),
            new("registerNo", L.T("Register no."), TableFieldKind.Integer),
            new("reversed", L.T("Reversed"), TableFieldKind.Boolean),
            new("closing", L.T("Year-end entry"), TableFieldKind.Boolean)
        ]),
        new("documents", L.T("Documents"), Permissions.GlRead,
        [
            new("id", L.T("Document ID"), TableFieldKind.Integer),
            new("no", L.T("Document no."), TableFieldKind.Code),
            new("kind", L.T("Document type"), TableFieldKind.Option),
            new("kindLabel", L.T("Document name"), TableFieldKind.Text),
            new("date", L.T("Posting date (alias)"), TableFieldKind.Date),
            new("dueDate", L.T("Due date"), TableFieldKind.Date),
            new("contactId", L.T("Customer/vendor ID"), TableFieldKind.Integer),
            new("contactName", L.T("Business partner"), TableFieldKind.Text),
            new("extDocNo", L.T("External document no."), TableFieldKind.Code),
            new("currency", L.T("Currency"), TableFieldKind.Code),
            new("rate", L.T("Rate"), TableFieldKind.UnitAmount),
            new("lineCount", L.T("Line count"), TableFieldKind.Integer),
            new("totalAmount", L.T("Amount"), TableFieldKind.Money),
            new("posted", L.T("Posted"), TableFieldKind.Boolean),
            new("correction", L.T("Red-letter correction"), TableFieldKind.Boolean),
            new("origin", L.T("Source"), TableFieldKind.Text),
            new("dept", L.T("Department"), TableFieldKind.Code),
            new("project", L.T("Project"), TableFieldKind.Code),
            new("registerNo", L.T("Register no."), TableFieldKind.Integer)
        ]),
        new("contacts", L.T("Customers and vendors"), Permissions.ArRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Customer/vendor code"), TableFieldKind.Code),
            new("name", L.T("Name"), TableFieldKind.Text),
            new("isCustomer", L.T("Customer"), TableFieldKind.Boolean),
            new("isVendor", L.T("Vendor"), TableFieldKind.Boolean),
            new("role", L.T("Role"), TableFieldKind.Option),
            new("vatRegNo", L.T("Tax no."), TableFieldKind.Code),
            new("country", L.T("Country (alias)"), TableFieldKind.Code),
            new("city", L.T("City"), TableFieldKind.Text),
            new("currency", L.T("Default currency"), TableFieldKind.Code),
            new("paymentTerms", L.T("Payment terms (alias)"), TableFieldKind.Code),
            new("creditLimit", L.T("Credit limit"), TableFieldKind.Money),
            new("phone", L.T("Telephone"), TableFieldKind.Text),
            new("email", L.T("Email address"), TableFieldKind.Text),
            new("fiscalPosition", L.T("Tax mapping rules (alias)"), TableFieldKind.Code)
        ]),
        new("items", L.T("Items"), Permissions.InventoryRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Item no."), TableFieldKind.Code),
            new("name", L.T("Item name"), TableFieldKind.Text),
            new("type", L.T("Type"), TableFieldKind.Option),
            new("unit", L.T("Item unit"), TableFieldKind.Code),
            new("category", L.T("Category (short)"), TableFieldKind.Code),
            new("costing", L.T("Costing method (alias)"), TableFieldKind.Option),
            new("tracking", L.T("Tracking"), TableFieldKind.Option),
            new("unitPrice", L.T("Unit price (alias)"), TableFieldKind.UnitAmount),
            new("standardCost", L.T("Standard cost (alias)"), TableFieldKind.UnitAmount),
            new("qtyOnHand", L.T("Balance quantity"), TableFieldKind.Quantity),
            new("inventoryValue", L.T("Inventory value"), TableFieldKind.Money),
            new("blocked", L.T("Is blocked"), TableFieldKind.Boolean)
        ]),
        new("taxes", L.T("Tax types"), Permissions.TaxRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Tax code"), TableFieldKind.Code),
            new("name", L.T("Tax type name"), TableFieldKind.Text),
            new("category", L.T("Tax category"), TableFieldKind.Option),
            new("scope", L.T("Applies to"), TableFieldKind.Option),
            new("amountType", L.T("Tax method"), TableFieldKind.Option),
            new("rate", L.T("Rate/fixed amount"), TableFieldKind.Percent),
            new("priceIncluded", L.T("Price includes tax"), TableFieldKind.Boolean),
            new("compound", L.T("Tax on tax"), TableFieldKind.Boolean),
            new("trigger", L.T("Realization time"), TableFieldKind.Option),
            new("returnForm", L.T("Return"), TableFieldKind.Code),
            new("sequence", L.T("Sort order"), TableFieldKind.Integer),
            new("blocked", L.T("Is blocked"), TableFieldKind.Boolean)
        ]),
        new("fiscal-positions", L.T("Tax mapping rule list"), Permissions.TaxRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Rule code"), TableFieldKind.Code),
            new("name", L.T("Rule name"), TableFieldKind.Text),
            new("description", L.T("Description"), TableFieldKind.Text),
            new("ruleCount", L.T("Mapping count"), TableFieldKind.Integer)
        ]),
        new("vat-entries", L.T("VAT entries"), Permissions.TaxRead,
        [
            new("no", L.T("Entry no."), TableFieldKind.Integer),
            new("postingDate", L.T("Posting date (alias)"), TableFieldKind.Date),
            new("vatDate", L.T("Tax date"), TableFieldKind.Date),
            new("docNo", L.T("Document no."), TableFieldKind.Code),
            new("docType", L.T("Document type"), TableFieldKind.Text),
            new("type", L.T("Sales/purchase"), TableFieldKind.Option),
            new("taxId", L.T("Tax type ID"), TableFieldKind.Integer),
            new("taxCode", L.T("Tax code"), TableFieldKind.Code),
            new("taxName", L.T("Tax type name"), TableFieldKind.Text),
            new("base", L.T("Taxable base"), TableFieldKind.Money),
            new("amount", L.T("Tax amount"), TableFieldKind.Money),
            new("nonDeductible", L.T("Non-deductible tax amount"), TableFieldKind.Money),
            new("contactId", L.T("Customer/vendor ID"), TableFieldKind.Integer),
            new("contactName", L.T("Business partner"), TableFieldKind.Text),
            new("vatRegNo", L.T("Tax no."), TableFieldKind.Code),
            new("tags", L.T("Report label"), TableFieldKind.Text),
            new("unrealized", L.T("Pending realization"), TableFieldKind.Boolean),
            new("closed", L.T("Settled"), TableFieldKind.Boolean),
            new("reversed", L.T("Reversed"), TableFieldKind.Boolean)
        ]),
        new("wht-entries", L.T("Withholding tax entries"), Permissions.TaxRead,
        [
            new("no", L.T("Entry no."), TableFieldKind.Integer),
            new("date", L.T("Posting date (alias)"), TableFieldKind.Date),
            new("docNo", L.T("Document no."), TableFieldKind.Code),
            new("invoiceNo", L.T("Invoice no."), TableFieldKind.Code),
            new("type", L.T("Withholding direction"), TableFieldKind.Option),
            new("contactId", L.T("Customer/vendor ID"), TableFieldKind.Integer),
            new("contactName", L.T("Business partner"), TableFieldKind.Text),
            new("vatRegNo", L.T("Tax no."), TableFieldKind.Code),
            new("taxCode", L.T("Tax code"), TableFieldKind.Code),
            new("returnForm", L.T("Return"), TableFieldKind.Code),
            new("revenueType", L.T("Income type"), TableFieldKind.Text),
            new("base", L.T("Base"), TableFieldKind.Money),
            new("percent", L.T("Withholding rate %"), TableFieldKind.Percent),
            new("amount", L.T("Withholding tax amount"), TableFieldKind.Money),
            new("certificateNo", L.T("Withholding certificate no."), TableFieldKind.Code)
        ]),
        new("cv-entries", L.T("Customer/vendor ledger entries"), Permissions.ArRead,
        [
            new("no", L.T("Entry no."), TableFieldKind.Integer),
            new("side", L.T("Customer/vendor direction"), TableFieldKind.Option),
            new("contactId", L.T("Customer/vendor ID"), TableFieldKind.Integer),
            new("contactCode", L.T("Customer/vendor code"), TableFieldKind.Code),
            new("contactName", L.T("Business partner"), TableFieldKind.Text),
            new("date", L.T("Posting date (alias)"), TableFieldKind.Date),
            new("dueDate", L.T("Due date"), TableFieldKind.Date),
            new("docType", L.T("Voucher type"), TableFieldKind.Option),
            new("docNo", L.T("Document no."), TableFieldKind.Code),
            new("extDocNo", L.T("External document no."), TableFieldKind.Code),
            new("description", L.T("Description"), TableFieldKind.Text),
            new("currency", L.T("Currency"), TableFieldKind.Code),
            new("amount", L.T("Amount in original currency"), TableFieldKind.Money),
            new("amountLcy", L.T("Amount in local currency"), TableFieldKind.Money),
            new("remaining", L.T("Remaining in original currency"), TableFieldKind.Money),
            new("remainingLcy", L.T("Remaining in local currency"), TableFieldKind.Money),
            new("open", L.T("Not settled"), TableFieldKind.Boolean),
            new("reversed", L.T("Reversed"), TableFieldKind.Boolean)
        ]),
        new("bank-accounts", L.T("Bank accounts"), Permissions.BankRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Bank code"), TableFieldKind.Code),
            new("name", L.T("Bank name"), TableFieldKind.Text),
            new("bankAccountNo", L.T("Bank account no."), TableFieldKind.Code),
            new("currency", L.T("Currency"), TableFieldKind.Code),
            new("postingGroup", L.T("Posting group"), TableFieldKind.Code),
            new("glAccountCode", L.T("G/L account"), TableFieldKind.Code),
            new("balance", L.T("Balance in original currency"), TableFieldKind.Money),
            new("balanceLcy", L.T("Balance in local currency"), TableFieldKind.Money),
            new("lastStatementNo", L.T("Last statement no."), TableFieldKind.Code),
            new("balanceLastStatement", L.T("Last statement balance"), TableFieldKind.Money)
        ]),
        new("bank-entries", L.T("Bank ledger entries"), Permissions.BankRead,
        [
            new("no", L.T("Entry no."), TableFieldKind.Integer),
            new("bankAccountId", L.T("Bank account ID"), TableFieldKind.Integer),
            new("bankCode", L.T("Bank code"), TableFieldKind.Code),
            new("date", L.T("Transaction date"), TableFieldKind.Date),
            new("docType", L.T("Voucher type"), TableFieldKind.Text),
            new("docNo", L.T("Document no."), TableFieldKind.Code),
            new("description", L.T("Summary"), TableFieldKind.Text),
            new("currency", L.T("Currency"), TableFieldKind.Code),
            new("amount", L.T("Amount in original currency"), TableFieldKind.Money),
            new("amountLcy", L.T("Amount in local currency"), TableFieldKind.Money),
            new("open", L.T("Not reconciled"), TableFieldKind.Boolean),
            new("statementStatus", L.T("Reconciliation status"), TableFieldKind.Option),
            new("statementNo", L.T("Statement no."), TableFieldKind.Code),
            new("contactName", L.T("Business partner"), TableFieldKind.Text),
            new("reversed", L.T("Reversed"), TableFieldKind.Boolean)
        ]),
        new("fixed-assets", L.T("Fixed asset cards"), Permissions.GlRead,
        [
            new("id", L.T("System ID"), TableFieldKind.Integer),
            new("code", L.T("Asset no."), TableFieldKind.Code),
            new("name", L.T("Asset name"), TableFieldKind.Text),
            new("classCode", L.T("Asset class"), TableFieldKind.Code),
            new("subclassCode", L.T("Asset subclass"), TableFieldKind.Code),
            new("locationCode", L.T("Location"), TableFieldKind.Code),
            new("serialNo", L.T("Serial no."), TableFieldKind.Code),
            new("responsibleEmployee", L.T("Custodian"), TableFieldKind.Text),
            new("status", L.T("Status"), TableFieldKind.Option),
            new("blocked", L.T("Is blocked"), TableFieldKind.Boolean),
            new("notes", L.T("Remark"), TableFieldKind.Text),
            new("createdAtUtc", L.T("Created at"), TableFieldKind.DateTime)
        ]),
        new("files", L.T("File center attachments"), Permissions.BooksRead,
        [
            new("id", L.T("Attachment ID"), TableFieldKind.Integer),
            new("fileName", L.T("File name"), TableFieldKind.Text),
            new("contentType", L.T("MIME type"), TableFieldKind.Code),
            new("sizeBytes", L.T("Size (bytes)"), TableFieldKind.Integer),
            new("sha256", "SHA-256", TableFieldKind.Code),
            new("entityType", L.T("Linked entity type"), TableFieldKind.Code),
            new("entityId", L.T("Linked entity ID"), TableFieldKind.Integer),
            new("entityCode", L.T("Linked business code"), TableFieldKind.Code),
            new("tags", L.T("Tag"), TableFieldKind.Text),
            new("uploadedByUserId", L.T("Uploaded by user ID"), TableFieldKind.Integer),
            new("uploadedAtUtc", L.T("Uploaded at"), TableFieldKind.DateTime)
        ])
    ]);

    static Dictionary<string, TableDatasetInfo> CatalogByName =>
        L.Cached<Dictionary<string, TableDatasetInfo>>(() => Catalog.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase));

    /// Lists all dataset schemas exposed by the Unified Table Query Protocol.
    public IReadOnlyList<TableDatasetInfo> ListDatasets() => Catalog;

    /// Lists dataset schemas accessible for a specific user and book.
    public IReadOnlyList<TableDatasetInfo> ListDatasets(Caller caller)
    {
        EnsureBookExists(caller.BookId);
        return exec.Read(caller, Permissions.BooksRead, _ => Catalog);
    }

    /// Executes a Unified Table Query request against a live book dataset with RBAC enforcement.
    public TableQueryResult<Dictionary<string, object?>> Query(
        Caller caller,
        string dataset,
        TableQueryReq? req = null)
    {
        EnsureBookExists(caller.BookId);
        var normalized = NormalizeDatasetName(dataset);
        if (!CatalogByName.TryGetValue(normalized, out var info))
        {
            throw new NotFoundDomainException(
                L.T("Unknown dataset: {0} (available: {1})", dataset, string.Join(", ", Catalog.Select(c => c.Name))));
        }

        var (perm, canAr, canAp) = DatasetPermission(caller, info);
        var (rows, fast) = exec.Read(caller, perm, gl =>
        {
            var paged = PagedFast(gl, info.Name, req);
            return paged != null ? ((List<Dictionary<string, object?>>?)null, paged) : (LoadDatasetRows(caller, gl, info.Name, canAr, canAp), null);
        });
        return fast ?? TableQueryEngine.Execute(rows!, req);
    }

    /// The first page of a dataset query does not build the whole table's rows: when there is no search term, no filter and at most one sort column (a column the database can sort), the database sorts by this column and fetches this page directly
    /// (rows are built only for the documents / entries of this page), and the total is the number of rows of the table. Other requests (search, filter, multi-column sort, other columns) return null and go through the original whole-table filtering.
    /// Supported datasets: documents (sort columns id / date / registerNo), entries (no / date / docId / accountId / transactionNo / registerNo).
    static TableQueryResult<Dictionary<string, object?>>? PagedFast(GlBook gl, string dataset, TableQueryReq? req)
    {
        if (dataset is not ("documents" or "entries")) return null;
        var q = req ?? new TableQueryReq();
        if (!string.IsNullOrWhiteSpace(q.Search)) return null;
        if (q.Filters != null && q.Filters.Any(f => f != null && !string.IsNullOrWhiteSpace(f.Field))) return null;
        var sorts = (q.Sorts ?? []).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Field)).ToList();
        if (sorts.Count > 1) return null;
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, TableQueryEngine.MinPageSize, TableQueryEngine.MaxPageSize);
        var skipL = (long)(page - 1) * pageSize;
        if (skipL > int.MaxValue / 2) return null;
        var skip = (int)skipL;
        var (field, desc) = sorts.Count == 0 ? (dataset == "documents" ? "pos" : "no", false) : (sorts[0].Field.Trim(), sorts[0].Desc);
        // Column names are case-insensitive (the row is a case-insensitive dictionary)
        string[] known = dataset == "documents" ? ["pos", "id", "date", "registerNo"] : ["no", "date", "docId", "accountId", "transactionNo", "registerNo"];
        var canon = known.FirstOrDefault(k => k.Equals(field, StringComparison.OrdinalIgnoreCase));
        if (canon == null) return null;
        List<Dictionary<string, object?>> items;
        int total;
        if (dataset == "documents")
        {
            var docs = gl.Docs.PageOf(canon, desc, skip, pageSize);
            if (docs == null) return null;
            var contacts = gl.M.Contacts.ByIds(docs.Select(d => (int)d.ContactId).Where(i => i != 0).Distinct().ToList()).ToDictionary(c => (int)c.Id);
            items = BuildDocumentRows(gl, docs, contacts);
            total = gl.Docs.Count;
        }
        else
        {
            var entries = gl.Entries.PageOf(canon, desc, skip, pageSize);
            if (entries == null) return null;
            var contacts = gl.M.Contacts.ByIds(entries.Select(e => (int)e.ContactId).Where(i => i != 0).Distinct().ToList()).ToDictionary(c => (int)c.Id);
            items = BuildEntryRows(gl, entries, contacts);
            total = gl.Entries.Count;
        }
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        return new TableQueryResult<Dictionary<string, object?>>(items, total, page, pageSize, totalPages);
    }

    void EnsureBookExists(int bookId)
    {
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
    }

    /// The read permission a dataset needs; for parties and party details it is "receivables read or payables read", whichever the caller has, and when neither is present the original error is reported.
    (string Perm, bool CanAr, bool CanAp) DatasetPermission(Caller caller, TableDatasetInfo info)
    {
        if (info.Name is "contacts" or "cv-entries")
        {
            access.RequireActiveUser(caller.UserId);
            var canAr = access.HasPermission(caller.UserId, caller.BookId, Permissions.ArRead);
            var canAp = access.HasPermission(caller.UserId, caller.BookId, Permissions.ApRead);
            if (!canAr && !canAp)
                throw new ForbiddenDomainException(L.T("Missing required permission: {0} or {1}", Permissions.ArRead, Permissions.ApRead), Permissions.ArRead);
            return (canAr ? Permissions.ArRead : Permissions.ApRead, canAr, canAp);
        }

        return (info.RequiredPermission, true, true);
    }

    List<Dictionary<string, object?>> LoadDatasetRows(
        Caller caller,
        GlBook gl,
        string dataset,
        bool canAr,
        bool canAp)
    {
        if (dataset == "fixed-assets")
        {
            return fixedAssets.ListAssets(caller)
                .Select(a => Row(
                    ("id", a.Id),
                    ("code", a.Code),
                    ("name", a.Name),
                    ("classCode", a.ClassCode),
                    ("subclassCode", a.SubclassCode),
                    ("locationCode", a.LocationCode),
                    ("serialNo", a.SerialNo),
                    ("responsibleEmployee", a.ResponsibleEmployee),
                    ("status", a.Status.ToString()),
                    ("blocked", a.Blocked),
                    ("notes", a.Notes),
                    ("createdAtUtc", a.CreatedAtUtc)))
                .ToList();
        }

        if (dataset == "files")
        {
            return files.ListByBook(caller)
                .Select(f => Row(
                    ("id", f.Id),
                    ("fileName", f.FileName),
                    ("contentType", f.ContentType),
                    ("sizeBytes", f.SizeBytes),
                    ("sha256", f.Sha256),
                    ("entityType", f.EntityType),
                    ("entityId", f.EntityId),
                    ("entityCode", f.EntityCode),
                    ("tags", string.Join(", ", f.Tags)),
                    ("uploadedByUserId", f.UploadedByUserId),
                    ("uploadedAtUtc", f.UploadedAtUtc)))
                .ToList();
        }

        {
            return dataset switch
            {
                "accounts" => BuildAccountRows(gl),
                "entries" => BuildEntryRows(gl),
                "documents" => BuildDocumentRows(gl),
                "contacts" => BuildContactRows(gl, canAr, canAp),
                "items" => BuildItemRows(gl),
                "taxes" => BuildTaxRows(gl),
                "fiscal-positions" => BuildFiscalPositionRows(gl),
                "vat-entries" => BuildVatEntryRows(gl),
                "wht-entries" => BuildWhtEntryRows(gl),
                "cv-entries" => BuildCvEntryRows(gl, canAr, canAp),
                "bank-accounts" => BuildBankAccountRows(gl),
                "bank-entries" => BuildBankEntryRows(gl),
                _ => throw new NotFoundDomainException(L.T("Unknown dataset: {0}", dataset))
            };
        }
    }

    static List<Dictionary<string, object?>> BuildAccountRows(GlBook gl)
    {
        var (debitByAcc, creditByAcc) = gl.Entries.TurnoverByAccount(DateTime.MinValue, DateTime.MaxValue, true);

        return gl.M.Accounts.Select(a =>
        {
            var dr = debitByAcc.GetValueOrDefault(a.Id);
            var cr = creditByAcc.GetValueOrDefault(a.Id);
            return Row(
                ("id", a.Id),
                ("code", a.Code),
                ("name", a.Name),
                ("debit", dr),
                ("credit", cr),
                ("balance", dr - cr));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildEntryRows(GlBook gl, IEnumerable<GlEntry>? entries = null, IReadOnlyDictionary<int, Contact>? contacts = null)
    {
        var accById = IndexById(gl.M.Accounts, a => a.Id);
        var contactById = contacts ?? IndexById(gl.M.Contacts.ScanAll(), c => c.Id);

        // Whole-table scan (remaining): the dataset query builds all rows first and then filters and pages.
        return (entries ?? gl.Entries.ScanAll()).Select(e =>
        {
            accById.TryGetValue(e.AccountId, out var acc);
            contactById.TryGetValue(e.ContactId, out var contact);
            return Row(
                ("no", e.No),
                ("date", e.Date),
                ("docId", e.DocId),
                ("docNo", e.DocNo),
                ("accountId", e.AccountId),
                ("accountCode", acc?.Code ?? ""),
                ("accountName", acc?.Name ?? ""),
                ("debit", e.Debit),
                ("credit", e.Credit),
                ("net", e.Debit - e.Credit),
                ("contactId", e.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("memo", e.Memo),
                ("dept", e.Dept ?? ""),
                ("project", e.Project ?? ""),
                ("sourceCode", e.SourceCode),
                ("transactionNo", e.TransactionNo),
                ("registerNo", e.RegisterNo),
                ("reversed", e.Reversed),
                ("closing", e.Closing));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildDocumentRows(GlBook gl, IEnumerable<GlDoc>? docs = null, IReadOnlyDictionary<int, Contact>? contacts = null)
    {
        var contactById = contacts ?? IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var lcy = gl.M.Company.Currency;
        var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);

        return (docs ?? gl.Docs.ScanAll()).Select(d =>
        {
            contactById.TryGetValue(d.ContactId, out var contact);
            var total = d.Kind == GlKind.Journal
                ? d.Lines.Sum(l => l.Debit)
                : d.Lines.Sum(l => l.NetAmount != 0m ? l.NetAmount : Money.Round(Math.Abs(l.Qty) * l.Price, decimals));

            return Row(
                ("id", d.Id),
                ("no", d.No),
                ("kind", d.Kind.ToString()),
                ("kindLabel", d.Kind.Text()),
                ("date", d.Date),
                ("dueDate", d.DueDate),
                ("contactId", d.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("extDocNo", d.ExtDocNo),
                ("currency", string.IsNullOrEmpty(d.Currency) ? lcy : d.Currency),
                ("rate", d.Rate),
                ("lineCount", d.Lines.Count),
                ("totalAmount", total),
                ("posted", d.Posted),
                ("correction", d.Correction),
                ("origin", d.Origin),
                ("dept", d.Dept ?? ""),
                ("project", d.Project ?? ""),
                ("registerNo", d.RegisterNo));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildContactRows(GlBook gl, bool canAr, bool canAp)
    {
        var fpById = IndexById(gl.M.FiscalPositions, fp => fp.Id);
        var lcy = gl.M.Company.Currency;

        return gl.M.Contacts.ScanAll()
            .Where(c => (canAr && c.IsCustomer) || (canAp && c.IsVendor) || (canAr && canAp))
            .Select(c =>
            {
                FiscalPosition? fp = c.FiscalPositionId is int fpId && fpById.TryGetValue(fpId, out var found) ? found : null;
                var role = (c.IsCustomer, c.IsVendor) switch
                {
                    (true, true) => "Both",
                    (true, false) => "Customer",
                    (false, true) => "Vendor",
                    _ => "Other"
                };

                return Row(
                    ("id", c.Id),
                    ("code", c.Code),
                    ("name", c.Name),
                    ("isCustomer", c.IsCustomer),
                    ("isVendor", c.IsVendor),
                    ("role", role),
                    ("vatRegNo", c.VatRegNo),
                    ("country", c.Country),
                    ("city", c.City),
                    ("currency", string.IsNullOrEmpty(c.Currency) ? lcy : c.Currency),
                    ("paymentTerms", c.PaymentTerms),
                    ("creditLimit", c.CreditLimit),
                    ("phone", c.Phone),
                    ("email", c.Email),
                    ("fiscalPosition", fp?.Code ?? ""));
            }).ToList();
    }

    static List<Dictionary<string, object?>> BuildItemRows(GlBook gl)
    {
        var values = gl.ItemValues();

        return gl.M.Items.ScanAll().Select(i => Row(
            ("id", i.Id),
            ("code", i.No),
            ("name", i.Name),
            ("type", i.Type.ToString()),
            ("unit", i.Unit),
            ("category", i.Category ?? ""),
            ("costing", i.Costing.ToString()),
            ("tracking", i.Tracking.ToString()),
            ("unitPrice", i.UnitPrice),
            ("standardCost", i.StandardCost),
            ("qtyOnHand", gl.ItemQty(i.Id)),
            ("inventoryValue", values.GetValueOrDefault(i.Id)),
            ("blocked", i.Blocked))).ToList();
    }

    static List<Dictionary<string, object?>> BuildTaxRows(GlBook gl) =>
        gl.M.Taxes.Select(t => Row(
            ("id", t.Id),
            ("code", t.Code),
            ("name", t.Name),
            ("category", t.Category.ToString()),
            ("scope", t.Scope.ToString()),
            ("amountType", t.AmountType.ToString()),
            ("rate", t.Rate),
            ("priceIncluded", t.PriceIncluded),
            ("compound", t.IncludeBaseAmount),
            ("trigger", t.Trigger.ToString()),
            ("returnForm", t.ReturnForm),
            ("sequence", t.Sequence),
            ("blocked", t.Blocked))).ToList();

    static List<Dictionary<string, object?>> BuildFiscalPositionRows(GlBook gl) =>
        gl.M.FiscalPositions.Select(fp => Row(
            ("id", fp.Id),
            ("code", fp.Code),
            ("name", fp.Name),
            ("description", fp.Description),
            ("ruleCount", fp.TaxMaps.Count))).ToList();

    static List<Dictionary<string, object?>> BuildVatEntryRows(GlBook gl)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var taxById = IndexById(gl.M.Taxes, t => t.Id);

        return gl.VatEntries.ScanAll().Select(v =>
        {
            contactById.TryGetValue(v.ContactId, out var contact);
            taxById.TryGetValue(v.TaxId, out var tax);
            return Row(
                ("no", v.No),
                ("postingDate", v.PostingDate),
                ("vatDate", v.VatDate),
                ("docNo", v.DocNo),
                ("docType", v.DocType),
                ("type", v.Type.ToString()),
                ("taxId", v.TaxId),
                ("taxCode", gl.TaxCodeOf(v)),
                ("taxName", tax?.Name ?? v.TaxName),
                ("base", v.Base),
                ("amount", v.Amount),
                ("nonDeductible", v.NonDeductible),
                ("contactId", v.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("vatRegNo", v.VatRegNo),
                ("tags", string.Join(", ", v.Tags)),
                ("unrealized", v.IsUnrealized),
                ("closed", v.Closed),
                ("reversed", v.Reversed));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildWhtEntryRows(GlBook gl)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);

        return gl.WhtEntries.ScanAll().Select(w =>
        {
            contactById.TryGetValue(w.ContactId, out var contact);
            return Row(
                ("no", w.No),
                ("date", w.Date),
                ("docNo", w.DocNo),
                ("invoiceNo", w.InvoiceNo),
                ("type", w.Type.ToString()),
                ("contactId", w.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("vatRegNo", w.VatRegNo),
                ("taxCode", gl.TaxCodeOf(w)),
                ("returnForm", w.ReturnForm),
                ("revenueType", w.RevenueType),
                ("base", w.Base),
                ("percent", w.Percent),
                ("amount", w.Amount),
                ("certificateNo", w.CertificateNo));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildCvEntryRows(GlBook gl, bool canAr, bool canAp)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var lcy = gl.M.Company.Currency;

        return gl.CvEntries.ScanAll()
            .Where(e => (canAr && e.Side == CvSide.Customer) || (canAp && e.Side == CvSide.Vendor))
            .Select(e =>
            {
                contactById.TryGetValue(e.ContactId, out var contact);
                return Row(
                    ("no", e.No),
                    ("side", e.Side.ToString()),
                    ("contactId", e.ContactId),
                    ("contactCode", contact?.Code ?? ""),
                    ("contactName", contact?.Name ?? ""),
                    ("date", e.Date),
                    ("dueDate", e.DueDate),
                    ("docType", e.DocType.ToString()),
                    ("docNo", e.DocNo),
                    ("extDocNo", e.ExtDocNo),
                    ("description", e.Description),
                    ("currency", string.IsNullOrEmpty(e.Currency) ? lcy : e.Currency),
                    ("amount", e.Amount),
                    ("amountLcy", e.AmountLcy),
                    ("remaining", e.Remaining),
                    ("remainingLcy", e.RemainingLcy),
                    ("open", e.Open),
                    ("reversed", e.Reversed));
            }).ToList();
    }

    static List<Dictionary<string, object?>> BuildBankAccountRows(GlBook gl)
    {
        var accById = IndexById(gl.M.Accounts, a => a.Id);
        var lcy = gl.M.Company.Currency;
        var balByBank = new Dictionary<int, (decimal Amt, decimal Lcy)>();

        foreach (var e in gl.BankEntries.ScanAll())
        {
            var cur = balByBank.GetValueOrDefault(e.BankAccountId);
            balByBank[e.BankAccountId] = (cur.Amt + e.Amount, cur.Lcy + e.AmountLcy);
        }

        return gl.M.BankAccounts.Select(b =>
        {
            accById.TryGetValue(b.AccountId, out var acc);
            var bal = balByBank.GetValueOrDefault(b.Id);
            return Row(
                ("id", b.Id),
                ("code", b.Code),
                ("name", b.Name),
                ("bankAccountNo", b.BankAccountNo),
                ("currency", string.IsNullOrEmpty(b.Currency) ? lcy : b.Currency),
                ("postingGroup", b.PostingGroup),
                ("glAccountCode", acc?.Code ?? ""),
                ("balance", bal.Amt),
                ("balanceLcy", bal.Lcy),
                ("lastStatementNo", b.LastStatementNo),
                ("balanceLastStatement", b.BalanceLastStatement));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildBankEntryRows(GlBook gl)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var lcy = gl.M.Company.Currency;

        return gl.BankEntries.ScanAll().Select(e =>
        {
            contactById.TryGetValue(e.ContactId, out var contact);
            return Row(
                ("no", e.No),
                ("bankAccountId", e.BankAccountId),
                ("bankCode", gl.BankCodeOf(e)),
                ("date", e.Date),
                ("docType", e.DocType),
                ("docNo", e.DocNo),
                ("description", e.Description),
                ("currency", string.IsNullOrEmpty(e.Currency) ? lcy : e.Currency),
                ("amount", e.Amount),
                ("amountLcy", e.AmountLcy),
                ("open", e.Open),
                ("statementStatus", e.StatementStatus.ToString()),
                ("statementNo", e.StatementNo),
                ("contactName", contact?.Name ?? ""),
                ("reversed", e.Reversed));
        }).ToList();
    }

    static string NormalizeDatasetName(string raw) =>
        (raw ?? "").Trim().ToLowerInvariant().Replace('_', '-');

    static Dictionary<int, T> IndexById<T>(IEnumerable<T> items, Func<T, int> keySelector)
    {
        var map = new Dictionary<int, T>();
        foreach (var item in items)
            map[keySelector(item)] = item;
        return map;
    }

    static Dictionary<string, object?> Row(params (string Key, object? Value)[] fields)
    {
        var dict = new Dictionary<string, object?>(fields.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in fields)
            dict[key] = value;
        return dict;
    }
}
