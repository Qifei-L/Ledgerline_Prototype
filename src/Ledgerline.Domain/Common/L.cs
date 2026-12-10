using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Ledgerline.Domain.Common;

/// <summary>
/// User-visible text. English is the source text in code; Chinese comes from the embedded resource
/// <c>Resources/zh.json</c> (flat object, key = the exact English source string, value = Chinese).
/// The language is the current UI culture: "zh" gives Chinese, anything else gives English.
/// A text with no Chinese entry comes back as its English source.
/// <code>
/// L.T("Posting date is required")
/// L.T("Line {0}: amount must be greater than 0", n)   // composite format, formatted like an interpolated string
/// </code>
/// Never store the result of L.T as a name or a code: use it at the point of display, or for text that is
/// stored as a document description written in the language of the user who posts.
/// </summary>
public static class L
{
    static readonly Lazy<IReadOnlyDictionary<string, string>> Zh = new(LoadZh);

    /// <summary>English source strings asked for in Chinese mode that have no Chinese entry (diagnostics for the comparison harness).</summary>
    public static readonly ConcurrentDictionary<string, byte> Missing = new();

    /// <summary>True when the current UI culture is Chinese.</summary>
    public static bool IsChinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";

    /// <summary>"zh" or "en": the language of the current UI culture.</summary>
    public static string Language => IsChinese ? "zh" : "en";

    /// <summary>Runs <paramref name="f"/> with the UI culture set to <paramref name="lang"/> ("zh" or "en") and restores it afterwards.</summary>
    public static T In<T>(string lang, Func<T> f)
    {
        var old = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang == "zh" ? "zh" : "en");
        try { return f(); }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    /// <summary>Translates an English source string into the current language.</summary>
    public static string T(string en)
    {
        if (!IsChinese) return en;
        if (Zh.Value.TryGetValue(en, out var zh)) return zh;
        Missing.TryAdd(en, 0);
        return en;
    }

    /// <summary>Translates an English composite format and fills in the arguments (current culture, like an interpolated string).</summary>
    public static string T(string en, params object?[] args) => string.Format(T(en), args);

    /// <summary>
    /// The Chinese text of an English source string whatever the current language is. For input aliases (column headers in an
    /// imported file, accepted spellings) that must keep matching Chinese input when the user interface is English.
    /// </summary>
    public static string InChinese(string en) => Zh.Value.TryGetValue(en, out var zh) ? zh : en;
    /// <summary>Format for a date written out on reports and statements: ISO in English, the written form from the resource in Chinese.</summary>
    public static string WrittenDate => IsChinese ? InChinese("Written date format yyyy-MM-dd") : "yyyy-MM-dd";

    static readonly Lazy<IReadOnlyDictionary<string, string>> ZhToKey = new(() =>
    {
        var d = new Dictionary<string, string>();
        foreach (var kv in Zh.Value.OrderBy(kv => kv.Key, StringComparer.Ordinal)) d.TryAdd(kv.Value, kv.Key);   // several keys with one Chinese text: the first in ordinal order
        return d;
    });

    /// <summary>
    /// For input that may be written in either language (or stored earlier in either language): Chinese text that is the translation
    /// of an English source string comes back as that English string; anything else comes back unchanged. Use it as the governing
    /// expression of a <c>switch</c> / <c>is</c> pattern / comparison that lists the English strings. When one Chinese text belongs to
    /// several English strings the pattern lists all of them.
    /// </summary>
    public static string? Norm(string? s) => s != null && ZhToKey.Value.TryGetValue(s, out var en) ? en : s;

    /// <summary>
    /// Sentence case for a name placed inside a longer English text ("New {0}" with "Sales invoice" reads "New sales invoice"):
    /// the first letter goes lower case when the second is lower case too (so "VAT return" and "G/L account" stay). Chinese text is unchanged.
    /// </summary>
    public static string Lower(string s) => IsChinese || s.Length < 2 || !char.IsUpper(s[0]) || !char.IsLower(s[1]) ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>
    /// True when the two texts are the same text in the same or in different languages: equal, or the same English source string
    /// (<see cref="Norm"/>). For a filter or key that arrives from the browser, a saved view or a stored record and is compared with the
    /// display text of an enum or status, so a language switch between save and read does not break the match.
    /// </summary>
    public static bool Same(string? a, string? b) => a == b || (a != null && b != null && Norm(a) == Norm(b));

    /// <summary>
    /// A stored display text in the current language: Chinese text of a known English source string comes back as the current-language
    /// text of that string, anything else unchanged. Use it as a grouping / dictionary key over stored texts that may have been written
    /// in either language.
    /// </summary>
    public static string Canon(string s) { var en = Norm(s) ?? s; return !IsChinese ? en : Zh.Value.TryGetValue(en, out var zh) ? zh : s; }

    /// <summary>
    /// Both spellings (English source and Chinese) of a text that is a known display string, or just the text itself. For a database
    /// condition on a stored display text that may have been written in either language.
    /// </summary>
    public static string[] Forms(string s)
    {
        var en = Norm(s) ?? s;
        var zh = InChinese(en);
        return zh == en ? [en] : [en, zh];
    }

    /// <summary>
    /// Stored display text may have been written in either language (users post in the language they use). True when
    /// <paramref name="s"/> starts with one of the English texts or with its Chinese text.
    /// </summary>
    public static bool StartsWithText(string? s, params string[] en) => PrefixLength(s, en) > 0;

    /// <summary>Length of the prefix of <paramref name="s"/> that is one of the English texts or its Chinese text (the longest); 0 when none.</summary>
    public static int PrefixLength(string? s, params string[] en)
    {
        var n = 0;
        if (s == null) return 0;
        foreach (var e in en)
        {
            if (e.Length > 0 && s.StartsWith(e, StringComparison.Ordinal)) n = Math.Max(n, e.Length);
            var z = InChinese(e);
            if (z.Length > 0 && s.StartsWith(z, StringComparison.Ordinal)) n = Math.Max(n, z.Length);
        }
        return n;
    }

    /// <summary>True when <paramref name="s"/> ends with the English composite format filled in with <paramref name="args"/>, or with its Chinese text filled in.</summary>
    public static bool EndsWithFormat(string? s, string enFormat, params object?[] args) =>
        s != null && (s.EndsWith(string.Format(enFormat, args), StringComparison.Ordinal) || s.EndsWith(string.Format(InChinese(enFormat), args), StringComparison.Ordinal));

    /// <summary>True when <paramref name="s"/> equals the English composite format filled in with <paramref name="args"/>, or its Chinese text filled in.</summary>
    public static bool EqualsFormat(string? s, string enFormat, params object?[] args) =>
        s != null && (s == string.Format(enFormat, args) || s == string.Format(InChinese(enFormat), args));

    /// <summary>
    /// A regex matching a stored composite-format text in either language: <paramref name="argPatterns"/> replace the {n} holes
    /// (regex source, already escaped), the rest is matched literally. Anchored at both ends.
    /// </summary>
    public static System.Text.RegularExpressions.Regex FormatRegex(string enFormat, params string[] argPatterns)
    {
        string One(string f) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Escape(f), @"\\\{(\d+)\}", m => argPatterns[int.Parse(m.Groups[1].Value)]);
        var zh = InChinese(enFormat);
        return new System.Text.RegularExpressions.Regex("^(?:" + One(enFormat) + (zh == enFormat ? "" : "|" + One(zh)) + ")$");
    }

    static readonly ConcurrentDictionary<(string Lang, string File, int Line), object?> Cache = new();

    /// <summary>
    /// For tables of display text that used to be static readonly fields: builds the value once per language and call site
    /// (<c>static X =&gt; L.Cached&lt;T&gt;(() =&gt; ...L.T(...)...)</c>), so each language sees its own text.
    /// </summary>
    public static T Cached<T>(Func<T> make, [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        => (T)Cache.GetOrAdd((Language, file, line), _ => make())!;

    static IReadOnlyDictionary<string, string> LoadZh()
    {
        var asm = typeof(L).Assembly;
        using var s = asm.GetManifestResourceStream("Ledgerline.Domain.Resources.zh.json");
        if (s == null) return new Dictionary<string, string>();
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new Dictionary<string, string>();
    }
}
