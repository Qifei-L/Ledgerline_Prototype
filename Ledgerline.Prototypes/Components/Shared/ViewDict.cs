using System.Globalization;

namespace Ledgerline.Prototypes.Components.Shared;

/// A list page's filters as the text dictionary a saved view keeps (ListViews).
/// A date range that is a quick period (This month, This year ...) is kept as that period, so the view still means This month next month.
public static class ViewDict
{
    public static void Put(Dictionary<string, string> d, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) d[key] = value.Trim();
    }

    public static void Put(Dictionary<string, string> d, string key, int? value)
    {
        if (value is { } v) d[key] = v.ToString(CultureInfo.InvariantCulture);
    }

    public static void Put(Dictionary<string, string> d, string key, bool on)
    {
        if (on) d[key] = "1";
    }

    public static void PutRange(Dictionary<string, string> d, DateTime? from, DateTime? to)
    {
        var p = DateInput.Match(from, to, DateTime.Today);
        if (p == DateInput.Period.All) return;
        if (p != DateInput.Period.Custom) { d["period"] = p.ToString(); return; }
        if (from is { } f) d["from"] = DateInput.Format(f);
        if (to is { } t) d["to"] = DateInput.Format(t);
    }

    public static string? Str(Dictionary<string, string> d, string key) => d.TryGetValue(key, out var v) ? v : null;

    public static int? Int(Dictionary<string, string> d, string key) =>
        d.TryGetValue(key, out var v) && int.TryParse(v, CultureInfo.InvariantCulture, out var n) ? n : null;

    public static bool Flag(Dictionary<string, string> d, string key) => d.ContainsKey(key);

    public static (DateTime? From, DateTime? To) Range(Dictionary<string, string> d)
    {
        if (d.TryGetValue("period", out var p) && Enum.TryParse<DateInput.Period>(p, out var period))
            return DateInput.Range(period, DateTime.Today);
        return (Date(d, "from"), Date(d, "to"));
    }

    static DateTime? Date(Dictionary<string, string> d, string key) =>
        d.TryGetValue(key, out var v) && DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) ? x : null;

    /// Text of a date range for a filter chip.
    public static string RangeText(DateTime? from, DateTime? to)
    {
        var p = DateInput.Match(from, to, DateTime.Today);
        return p != DateInput.Period.Custom ? DateInput.Name(p) : $"{DateInput.Format(from)} ~ {DateInput.Format(to)}";
    }

    public static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
}
