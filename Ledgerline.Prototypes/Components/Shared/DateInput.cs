using System.Globalization;

namespace Ledgerline.Prototypes.Components.Shared;

/// <summary>Date typing rules (BC style) and the quick periods used by DateField and DateRangeFilter.</summary>
public static class DateInput
{
    public static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");
    /// <summary>Culture of the calendar popup (month and weekday names): follows the interface language.</summary>
    public static CultureInfo Picker => Ledgerline.Domain.Common.L.IsChinese ? Zh : CultureInfo.GetCultureInfo("en-US");

    public static string Hint => L.T("Enter 2026-01-31, 20260131, 0131 (this year), 31 (this month) or t (today)");

    public static string Format(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    /// <summary>
    /// Reads what the user typed. Empty means "no date". Accepted:
    /// t / today / the word for "today" in Chinese -> today; 2026-01-31, 2026/1/31, 2026.1.31, the Chinese-style date 2026-1-31 (year, month, day characters); 20260131 (yyyyMMdd);
    /// 260131 (yyMMdd); 1-31 or 0131 (month and day in the current year); 31 (day in the current month).
    /// </summary>
    public static bool TryParse(string? text, DateTime today, out DateTime? result)
    {
        result = null;
        var s = (text ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) return true;
        if (s is "t" or "today" || s == L.InChinese("Today") || s == L.InChinese("Today (alias)")) { result = today.Date; return true; }

        s = s.Replace('/', '-').Replace('.', '-').Replace('\u5E74', '-').Replace('\u6708', '-').Replace("\u65E5", "").Replace(" ", "").TrimEnd('-');
        if (s.Contains('-'))
        {
            var p = s.Split('-');
            if (p.Any(x => x.Length == 0 || !x.All(char.IsAsciiDigit))) return false;
            return p.Length switch
            {
                3 => Make(Year(p[0]), Int(p[1]), Int(p[2]), out result),
                2 => Make(today.Year, Int(p[0]), Int(p[1]), out result),
                _ => false,
            };
        }
        if (!s.All(char.IsAsciiDigit)) return false;
        return s.Length switch
        {
            1 or 2 => Make(today.Year, today.Month, Int(s), out result),
            4 => Make(today.Year, Int(s[..2]), Int(s[2..]), out result),
            6 => Make(Year(s[..2]), Int(s[2..4]), Int(s[4..]), out result),
            8 => Make(Int(s[..4]), Int(s[4..6]), Int(s[6..]), out result),
            _ => false,
        };
    }

    static int Int(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
    static int Year(string s) => s.Length == 2 ? 2000 + Int(s) : s.Length == 4 ? Int(s) : -1;

    static bool Make(int y, int m, int d, out DateTime? result)
    {
        result = null;
        if (y < 1900 || y > 9999 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        result = new DateTime(y, m, d);
        return true;
    }

    // ---------- quick periods ----------

    public enum Period { ThisMonth, LastMonth, ThisQuarter, ThisYear, LastYear, All, Custom }

    public static string Name(Period p) => p switch
    {
        Period.ThisMonth => L.T("This month"),
        Period.LastMonth => L.T("Last month"),
        Period.ThisQuarter => L.T("This quarter"),
        Period.ThisYear => L.T("This year"),
        Period.LastYear => L.T("Last year"),
        Period.All => L.T("All"),
        _ => L.T("Custom"),
    };

    public static (DateTime? From, DateTime? To) Range(Period p, DateTime today)
    {
        var month = new DateTime(today.Year, today.Month, 1);
        var quarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        var year = new DateTime(today.Year, 1, 1);
        return p switch
        {
            Period.ThisMonth => (month, month.AddMonths(1).AddDays(-1)),
            Period.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            Period.ThisQuarter => (quarter, quarter.AddMonths(3).AddDays(-1)),
            Period.ThisYear => (year, year.AddYears(1).AddDays(-1)),
            Period.LastYear => (year.AddYears(-1), year.AddDays(-1)),
            _ => (null, null),
        };
    }

    /// <summary>The quick period a range matches, or Custom.</summary>
    public static Period Match(DateTime? from, DateTime? to, DateTime today)
    {
        foreach (var p in Enum.GetValues<Period>())
        {
            if (p == Period.Custom) continue;
            var (f, t) = Range(p, today);
            if (f == from?.Date && t == to?.Date) return p;
        }
        return Period.Custom;
    }
}
