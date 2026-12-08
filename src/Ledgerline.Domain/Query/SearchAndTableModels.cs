using System.Text.Json.Serialization;

namespace Ledgerline.Domain.Query;

/// A single weighted match returned by book-scoped global search (ported from Rust infra/search + Ctrl+K palette).
public sealed record GlobalSearchHit(
    string Kind,
    int Id,
    string Code,
    string Title,
    string Subtitle,
    string Route,
    double Score);

/// Aggregated response for global search across a book's master records, posted documents, assets, and files.
public sealed record GlobalSearchResponse(
    string Query,
    int TotalHits,
    IReadOnlyList<GlobalSearchHit> Hits);

/// Supported comparison operators for the Unified Table Query Protocol.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TableFilterOp
{
    Eq,
    Neq,
    Contains,
    StartsWith,
    Gt,
    Gte,
    Lt,
    Lte,
    In
}

/// A single field predicate applied to rows in a table query.
public sealed record TableFilter(string Field, TableFilterOp Op, string Value);

/// A single sort column and direction in a multi-column sort specification.
public sealed record TableSort(string Field, bool Desc = false);

/// Unified Table Query request payload supporting full-row search, typed filters, multi-column sorting, and pagination.
public sealed record TableQueryReq(
    int Page = 1,
    int PageSize = 25,
    string? Search = null,
    List<TableSort>? Sorts = null,
    List<TableFilter>? Filters = null);

/// Paginated result envelope returned by table queries.
public sealed record TableQueryResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages);

/// Display/data kind of a dataset column (ported from Rust crates/infra/table/src/schema.rs).
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TableFieldKind
{
    Money,
    UnitAmount,
    Quantity,
    Integer,
    Percent,
    Date,
    DateTime,
    Boolean,
    Option,
    Code,
    Text
}

/// Column schema metadata for a queryable dataset.
public sealed record TableFieldDef(string Name, string Caption, TableFieldKind Kind);

/// Descriptor of a live book dataset exposed through the Unified Table Query Protocol.
public sealed record TableDatasetInfo(
    string Name,
    string Caption,
    string RequiredPermission,
    IReadOnlyList<TableFieldDef> Fields);
