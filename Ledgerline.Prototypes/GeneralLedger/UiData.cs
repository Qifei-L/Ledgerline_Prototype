namespace Ledgerline.Prototypes.GeneralLedger;

/// The data behind page descriptions: GET /api/ui/data/{source}. Read-only; every source wraps the book's existing logic.
/// A list answers { total, rows, totals, ms }: rows are flat objects keyed like the description's columns. Any list takes
/// search, sort, desc, page and pageSize; a record answers { record, lines, ms }. Decimals stay exact (strings in MessagePack).
public static partial class UiData
{
    public delegate object Source(GlBook gl, IQueryCollection q);

    /// Every source by name. Each module registers its own (UiData.Register<Module>) from the one list in UiModules.cs.
    static readonly Dictionary<string, Source> Sources = new();

    public static IResult Serve(GlBook gl, string source, IQueryCollection q)
    {
        if (!Sources.TryGetValue(source, out var f)) return Results.NotFound(new { error = $"没有这个数据：{source}" });
        lock (gl)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var r = f(gl, q);
                if (r is Dictionary<string, object?> d) d["ms"] = sw.ElapsedMilliseconds;
                return Results.Ok(r);
            }
            catch (Exception e) when (e is ArgumentException or FormatException) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    // ---------- helpers ----------

    public class Row : Dictionary<string, object?> { }

    static Row R(params (string Key, object? Value)[] kv)
    {
        var r = new Row();
        foreach (var (k, v) in kv) r[k] = v;
        return r;
    }

    static string? Str(IQueryCollection q, string k) => q.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
    static DateTime? Date(IQueryCollection q, string k) => Str(q, k) is { } s ? DateTime.TryParse(s, out var d) ? d : throw new FormatException($"日期看不懂：{s}") : null;
    static bool? Bool(IQueryCollection q, string k) => Str(q, k) is { } s ? s is "true" or "1" : null;
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");
    static string CodeName(string? code, string? name) => string.IsNullOrEmpty(code) ? "" : string.IsNullOrEmpty(name) ? code : $"{code} {name}";
    static string Lk(List<GroupCode> list, string code) => CodeName(code, list.FirstOrDefault(g => g.Code == code)?.Description);

    static int Cmp(object? a, object? b) => (a, b) switch
    {
        (null, null) => 0, (null, _) => -1, (_, null) => 1,
        (decimal x, decimal y) => x.CompareTo(y),
        (int x, int y) => x.CompareTo(y),
        (bool x, bool y) => x.CompareTo(y),
        _ => string.CompareOrdinal(a.ToString(), b.ToString())
    };

    /// Search (any of the given keys contains the text), sort by a row key, one page. Totals are over the whole filter.
    static Row List(IEnumerable<Row> all, IQueryCollection q, string[] searchKeys, params string[] sumKeys)
    {
        var rows = all.ToList();
        if (Str(q, "search") is { } s)
            rows = rows.Where(r => searchKeys.Any(k => r.GetValueOrDefault(k)?.ToString()?.Contains(s, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        if (Str(q, "sort") is { } key)
        {
            var sorted = rows.Select((r, i) => (r, i)).OrderBy(x => x.r.GetValueOrDefault(key), Comparer<object?>.Create(Cmp)).ThenBy(x => x.i).Select(x => x.r);
            rows = (Bool(q, "desc") == true ? sorted.Reverse() : sorted).ToList();
        }
        var totals = new Row();
        foreach (var k in sumKeys) totals[k] = rows.Sum(r => r.GetValueOrDefault(k) is decimal d ? d : 0);
        var total = rows.Count;
        if (Str(q, "page") is { } p)
        {
            var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
            rows = rows.Skip((Math.Max(1, int.Parse(p)) - 1) * size).Take(size).ToList();
        }
        else if (total > 20000) throw new ArgumentException($"一次最多 20000 行，这里有 {total} 行：请分页或缩小筛选");
        return R(("total", total), ("rows", rows), ("totals", totals));
    }

    static Contact CustomerByNo(GlBook gl, string? no) =>
        gl.M.Contacts.FirstOrDefault(c => c.IsCustomer && (c.Cust.No == no || c.Name == no)) ?? throw new ArgumentException($"找不到客户：{no}");
}
