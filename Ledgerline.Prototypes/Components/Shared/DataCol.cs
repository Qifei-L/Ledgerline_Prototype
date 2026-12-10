using System.Linq.Expressions;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// What a DataTable column holds; decides alignment, format, filter operators and totals.
public enum ColKind { Text, Money, Number, Int, Date }

/// One column of a DataTable. Make it with the factories (Text / Money / Number / Int / Date);
/// the value expression drives sorting, the column filter, quick search and the detail panel.
public class DataCol<T>
{
    public required string Key { get; init; }
    /// Chinese header.
    public required string Title { get; init; }
    public ColKind Kind { get; init; }
    internal Expression<Func<T, string?>>? TextExpr { get; init; }
    internal Expression<Func<T, decimal>>? NumExpr { get; init; }
    internal Expression<Func<T, int>>? IntExpr { get; init; }
    internal Expression<Func<T, DateTime?>>? DateExpr { get; init; }

    /// Shown until the user picks columns (column chooser).
    public bool Default { get; init; } = true;
    /// Makes the value a link (to a card or to Navigate). Null for a row keeps it plain text.
    public Func<T, string?>? Href { get; init; }
    /// Custom cell (chips, buttons, several links). The value expression still sorts and filters.
    public Func<T, RenderFragment>? Cell { get; init; }
    /// Money / Number: total in the footer row (and per group).
    public bool Sum { get; init; }
    /// An amount in each row's own currency (a bank or document currency): the total shows only when all rows share one currency, else blank.
    public Func<T, string>? SumCurrency { get; init; }
    /// Money / Number: show nothing for zero (debit/credit style).
    public bool BlankZero { get; init; }
    /// Number: .NET format; Money uses the company's amount decimals.
    public string? Format { get; init; }
    public int MinWidth { get; init; }
    /// Longer text is cut with "…" (full text in the tooltip and the detail panel).
    public int MaxWidth { get; init; } = 220;
    public bool Sortable { get; init; } = true;
    public bool Filterable { get; init; } = true;
    /// Extra class per cell (e.g. "b" for bold, "muted").
    public Func<T, string?>? CellClass { get; init; }

    Func<T, string?>? _text; Func<T, decimal>? _num; Func<T, int>? _int; Func<T, DateTime?>? _date;

    /// Int: an entry or line number (sequence number, entry number), not a quantity: left-aligned like other labels.
    public bool Id { get; init; }

    public bool IsNumeric => Kind is ColKind.Money or ColKind.Number or ColKind.Int;

    /// Amounts and quantities sit on the right; numbers that are ids sit on the left.
    public bool AlignRight => IsNumeric && !Id;

    public string NumberFormat => Kind switch
    {
        ColKind.Money => "N" + Ledgerline.Domain.GeneralLedger.Money.Decimals,
        ColKind.Int => Format ?? "0",
        _ => Format ?? "#,0.##########"
    };

    public decimal Num(T row) => Kind == ColKind.Int ? (_int ??= IntExpr!.Compile())(row) : (_num ??= NumExpr!.Compile())(row);

    public DateTime? Date(T row) => (_date ??= DateExpr!.Compile())(row);

    /// The displayed text: what quick search matches and the detail panel shows.
    public string Text(T row)
    {
        switch (Kind)
        {
            case ColKind.Text: return (_text ??= TextExpr!.Compile())(row) ?? "";
            case ColKind.Date: return Date(row)?.ToString("yyyy-MM-dd") ?? "";
            default:
                var v = Num(row);
                return BlankZero && v == 0 ? "" : v.ToString(NumberFormat);
        }
    }

    public string FormatTotal(decimal v) => v.ToString(Kind == ColKind.Int ? "N0" : NumberFormat);

    /// The total of the rows; blank when the column is in each row's own currency and the rows mix currencies.
    public string TotalOf(IEnumerable<T> rows)
    {
        var list = rows as IList<T> ?? rows.ToList();
        if (SumCurrency != null && list.Select(SumCurrency).Distinct().Skip(1).Any()) return "";
        return FormatTotal(list.Sum(Num));
    }

    public static DataCol<T> Text(string key, string title, Expression<Func<T, string?>> value, bool Default = true, Func<T, string?>? Href = null,
        Func<T, RenderFragment>? Cell = null, int MinWidth = 0, int MaxWidth = 220, bool Sortable = true, bool Filterable = true, Func<T, string?>? CellClass = null) =>
        new() { Key = key, Title = title, Kind = ColKind.Text, TextExpr = value, Default = Default, Href = Href, Cell = Cell, MinWidth = MinWidth,
            MaxWidth = MaxWidth, Sortable = Sortable, Filterable = Filterable, CellClass = CellClass };

    /// An amount in the company's currency: its decimals, right-aligned, totalled unless Sum: false.
    public static DataCol<T> Money(string key, string title, Expression<Func<T, decimal>> value, bool Default = true, bool Sum = true, bool BlankZero = false,
        Func<T, string?>? Href = null, Func<T, RenderFragment>? Cell = null, int MinWidth = 96, bool Sortable = true, bool Filterable = true, Func<T, string?>? CellClass = null) =>
        new() { Key = key, Title = title, Kind = ColKind.Money, NumExpr = value, Default = Default, Sum = Sum, BlankZero = BlankZero, Href = Href, Cell = Cell,
            MinWidth = MinWidth, Sortable = Sortable, Filterable = Filterable, CellClass = CellClass };

    /// A quantity, price or rate: right-aligned with its own format; not totalled unless Sum: true.
    public static DataCol<T> Number(string key, string title, Expression<Func<T, decimal>> value, string? Format = null, bool Default = true, bool Sum = false,
        bool BlankZero = false, Func<T, string?>? Href = null, Func<T, RenderFragment>? Cell = null, int MinWidth = 72, bool Sortable = true, bool Filterable = true,
        Func<T, string>? SumCurrency = null) =>
        new() { Key = key, Title = title, Kind = ColKind.Number, NumExpr = value, Format = Format, Default = Default, Sum = Sum, BlankZero = BlankZero, Href = Href,
            Cell = Cell, MinWidth = MinWidth, Sortable = Sortable, Filterable = Filterable, SumCurrency = SumCurrency };

    /// An entry or line number, a count.
    public static DataCol<T> Int(string key, string title, Expression<Func<T, int>> value, bool Default = true, bool Sum = false, bool BlankZero = false,
        Func<T, string?>? Href = null, Func<T, RenderFragment>? Cell = null, int MinWidth = 52, bool Sortable = true, bool Filterable = true, string? Format = null,
        bool Id = false) =>
        new() { Key = key, Title = title, Kind = ColKind.Int, IntExpr = value, Default = Default, Sum = Sum, BlankZero = BlankZero, Href = Href, Cell = Cell,
            MinWidth = MinWidth, Sortable = Sortable, Filterable = Filterable, Format = Format, Id = Id };

    /// A date, shown as yyyy-MM-dd.
    public static DataCol<T> Date(string key, string title, Expression<Func<T, DateTime?>> value, bool Default = true, Func<T, string?>? Href = null,
        Func<T, RenderFragment>? Cell = null, int MinWidth = 92, bool Sortable = true, bool Filterable = true) =>
        new() { Key = key, Title = title, Kind = ColKind.Date, DateExpr = value, Default = Default, Href = Href, Cell = Cell, MinWidth = MinWidth,
            Sortable = Sortable, Filterable = Filterable };
}

/// ServerData over an in-process source: the grid's column filters, the quick search, the sort and one page.
public static class DataQuery
{
    public static GridData<T> Page<T>(IEnumerable<T> rows, GridState<T> state, string? search, IReadOnlyList<DataCol<T>> cols)
    {
        // 1. Column filters as the grid would apply them.
        var options = new MudBlazor.FilterOptions { FilterCaseSensitivity = DataGridFilterCaseSensitivity.CaseInsensitive };
        foreach (var f in state.FilterDefinitions)
            if (f is FilterDefinition<T> fd) rows = rows.Where(fd.GenerateFilterFunction(options));
        // 2. Quick search over every column's text.
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            rows = rows.Where(r => cols.Any(c => c.Text(r).Contains(s, StringComparison.OrdinalIgnoreCase)));
        }
        var list = rows.ToList();
        // 3. Sort, then the page.
        IOrderedEnumerable<T>? sorted = null;
        foreach (var d in state.SortDefinitions.OrderBy(d => d.Index))
            sorted = sorted == null
                ? (d.Descending ? list.OrderByDescending(d.SortFunc) : list.OrderBy(d.SortFunc))
                : (d.Descending ? sorted.ThenByDescending(d.SortFunc) : sorted.ThenBy(d.SortFunc));
        IEnumerable<T> ordered = sorted ?? (IEnumerable<T>)list;
        return new GridData<T> { TotalItems = list.Count, Items = ordered.Skip(state.Page * state.PageSize).Take(state.PageSize).ToList() };
    }
}
