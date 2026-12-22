using System.Globalization;
using System.Text.Json;
using Ledgerline.Modules.Reporting;
using MudBlazor;

namespace Ledgerline.Web.Shared;

/// <summary>
/// Translates MudBlazor MudDataGrid GridState (paging, sorting, column filters, quick search)
/// directly into L5 Reporting SqlDatasetEngine DatasetQuery requests and dynamically builds DataCol definitions.
/// </summary>
public sealed record DatasetRow(Dictionary<string, object?> Values);

public static class MudGridDatasetAdapter
{
    public static DatasetQuery ToDatasetQuery(
        GridState<DatasetRow> state,
        string? search,
        IReadOnlyList<DatasetColumn> schemaCols,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        string? groupBy = null,
        IReadOnlyList<DatasetFilter>? extraFilters = null)
    {
        var byTitle = schemaCols.ToDictionary(c => c.Label, c => c, StringComparer.OrdinalIgnoreCase);
        var byField = schemaCols.ToDictionary(c => c.Field, c => c, StringComparer.OrdinalIgnoreCase);

        DatasetColumn? ResolveCol(string? titleOrProp)
        {
            if (string.IsNullOrWhiteSpace(titleOrProp)) return null;
            if (byField.TryGetValue(titleOrProp, out var c1)) return c1;
            if (byTitle.TryGetValue(titleOrProp, out var c2)) return c2;
            return null;
        }

        var filters = new List<DatasetFilter>();
        if (extraFilters != null)
            filters.AddRange(extraFilters);

        foreach (var fd in state.FilterDefinitions)
        {
            if (fd.Value == null) continue;
            var col = ResolveCol(fd.Column?.Title) ?? ResolveCol(fd.Title) ?? ResolveCol(fd.Column?.PropertyName);
            if (col == null || !col.Filterable) continue;

            var op = MapOperator(fd.Operator, col.DataType);
            if (op == null) continue;

            var jsonVal = ToJsonElement(fd.Value, col.DataType);
            if (jsonVal == null) continue;

            filters.Add(new DatasetFilter(col.Field, op, jsonVal));
        }

        string? sortBy = null;
        string sortDir = "asc";
        var primarySort = state.SortDefinitions.OrderBy(s => s.Index).FirstOrDefault();
        if (primarySort != null)
        {
            var sortCol = ResolveCol(primarySort.SortBy);
            if (sortCol != null)
            {
                sortBy = sortCol.Field;
                sortDir = primarySort.Descending ? "desc" : "asc";
            }
        }

        List<string>? groupList = !string.IsNullOrWhiteSpace(groupBy) ? [groupBy.Trim()] : null;

        return new DatasetQuery(
            FromDate: fromDate,
            ToDate: toDate,
            Filters: filters.Count > 0 ? filters : null,
            GroupBy: groupList,
            SortBy: sortBy,
            SortDir: sortDir,
            Page: Math.Max(1, state.Page + 1),
            PageSize: state.PageSize > 0 ? state.PageSize : 50,
            Search: string.IsNullOrWhiteSpace(search) ? null : search.Trim());
    }

    public static List<DataCol<DatasetRow>> BuildColumns(IReadOnlyList<DatasetColumn> cols)
    {
        var list = new List<DataCol<DatasetRow>>(cols.Count);
        foreach (var c in cols)
        {
            var field = c.Field;
            switch (c.DataType)
            {
                case "int":
                    list.Add(DataCol<DatasetRow>.Int(
                        key: field,
                        title: c.Label,
                        value: r => GetInt(r.Values, field),
                        Sum: c.Summable,
                        Id: !c.Summable,
                        MinWidth: 74,
                        Filterable: c.Filterable));
                    break;

                case "decimal":
                    list.Add(DataCol<DatasetRow>.Money(
                        key: field,
                        title: c.Label,
                        value: r => GetDecimal(r.Values, field),
                        Sum: c.Summable,
                        BlankZero: false,
                        MinWidth: 108,
                        Filterable: c.Filterable));
                    break;

                case "date":
                    list.Add(DataCol<DatasetRow>.Date(
                        key: field,
                        title: c.Label,
                        value: r => GetDate(r.Values, field),
                        MinWidth: 98,
                        Filterable: c.Filterable));
                    break;

                case "bool":
                    list.Add(DataCol<DatasetRow>.Text(
                        key: field,
                        title: c.Label,
                        value: r => GetBoolText(r.Values, field),
                        MinWidth: 72,
                        Filterable: c.Filterable));
                    break;

                default:
                    list.Add(DataCol<DatasetRow>.Text(
                        key: field,
                        title: c.Label,
                        value: r => GetString(r.Values, field),
                        MinWidth: 110,
                        MaxWidth: 260,
                        Filterable: c.Filterable));
                    break;
            }
        }
        return list;
    }

    private static string? MapOperator(string? mudOp, string dataType)
    {
        if (string.IsNullOrWhiteSpace(mudOp))
            return dataType == "string" ? "contains" : "eq";

        return mudOp switch
        {
            FilterOperator.String.Contains => "contains",
            FilterOperator.String.StartsWith => "contains",
            FilterOperator.String.EndsWith => "contains",
            FilterOperator.String.Equal => "eq",
            FilterOperator.String.NotEqual => "neq",
            FilterOperator.Number.Equal => "eq",
            FilterOperator.Number.NotEqual => "neq",
            FilterOperator.Number.GreaterThanOrEqual => "gte",
            FilterOperator.Number.GreaterThan => "gte",
            FilterOperator.Number.LessThanOrEqual => "lte",
            FilterOperator.Number.LessThan => "lte",
            FilterOperator.DateTime.Is => "eq",
            FilterOperator.DateTime.IsNot => "neq",
            FilterOperator.DateTime.OnOrAfter => "gte",
            FilterOperator.DateTime.After => "gte",
            FilterOperator.DateTime.OnOrBefore => "lte",
            FilterOperator.DateTime.Before => "lte",
            _ => dataType == "string" ? "contains" : "eq"
        };
    }

    private static JsonElement? ToJsonElement(object val, string dataType)
    {
        try
        {
            return dataType switch
            {
                "date" when val is DateTime dt => JsonSerializer.SerializeToElement(DateOnly.FromDateTime(dt).ToString("yyyy-MM-dd")),
                "date" when val is DateOnly d => JsonSerializer.SerializeToElement(d.ToString("yyyy-MM-dd")),
                "bool" when val is string s && bool.TryParse(s, out var b) => JsonSerializer.SerializeToElement(b),
                "bool" when val is string s && (s.Equals("yes", StringComparison.OrdinalIgnoreCase) || s == "1") => JsonSerializer.SerializeToElement(true),
                "bool" when val is string s && (s.Equals("no", StringComparison.OrdinalIgnoreCase) || s == "0") => JsonSerializer.SerializeToElement(false),
                _ => JsonSerializer.SerializeToElement(val)
            };
        }
        catch
        {
            return null;
        }
    }

    private static string GetString(Dictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";

    private static string GetBoolText(Dictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var v) && v is bool b ? (b ? "Yes" : "No") : GetString(row, key);

    private static int GetInt(Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v == null) return 0;
        return v switch
        {
            int i => i,
            long l => (int)l,
            decimal d => (int)d,
            _ => int.TryParse(v.ToString(), out var parsed) ? parsed : 0
        };
    }

    private static decimal GetDecimal(Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v == null) return 0m;
        return v switch
        {
            decimal d => d,
            double db => (decimal)db,
            float f => (decimal)f,
            int i => i,
            long l => l,
            _ => decimal.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m
        };
    }

    private static DateTime? GetDate(Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v == null) return null;
        return v switch
        {
            DateOnly d => d.ToDateTime(TimeOnly.MinValue),
            DateTime dt => dt,
            DateTimeOffset dto => dto.DateTime,
            string s when DateOnly.TryParse(s, out var parsed) => parsed.ToDateTime(TimeOnly.MinValue),
            _ => null
        };
    }
}
