using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ledgerline.Prototypes.GeneralLedger;

/// A text the backend shows the user, like a BC Label: a stable id plus the English source text; {0}, {1}, ... are parameters.
/// The language files translate it by id (section "messages"); UiI18n.T formats it in the request's language.
public sealed record UiText(string Id, string Source);

/// Multi-language UI (pilot), after BC's XLIFF: page descriptions hold BC's English (marked "sourceLanguage": "en-US"),
/// and each language has one file UiPages/i18n/{lang}.json:
///   { "language": "zh-CN", "name": "简体中文",
///     "glossary": { "postingDate": { "source": "Posting Date", "target": "记账日期", "avoid": ["过账日期"] } },
///     "messages": { "vendor-card/nameTaken": { "source": "There is already ... \"{0}\" ...", "target": "已经有往来方叫「{0}」..." } },
///     "texts":    { "ap.vendors/columns/balance/title": { "source": "Balance (LCY)", "target": "余额（应付）" } } }
/// A target may use glossary terms as {{postingDate}}: the term is translated once, in the glossary.
/// Keys: page id / element path / property. Array elements are named by their "key" (options by their "value", "" = "(blank)"),
/// e.g. ap.entries/filters/status/options/open/label; action groups by their English text: ap.vendors/actions/@group/Reports.
/// Fallback: no file, no entry, an empty target, or a target whose source no longer matches the page (stale) → the English.
/// The language of a request: ?lang=xx-XX, else Accept-Language (a language that has a file), else Ui:DefaultLanguage (appsettings).
/// Pages without "sourceLanguage" are served exactly as before.
/// Tool: GET /api/ui/i18n/{lang}/missing[?pages=a,b][&all=true] lists what a language file lacks (and stale entries), in the
/// file's own format, plus counts and glossary warnings; all=true also counts the strings of pages not converted to English yet.
public static class UiI18n
{
    public const string SourceLanguage = "en-US";

    static readonly AsyncLocal<string?> CurrentLang = new();
    static string _default = SourceLanguage;
    static string _pagesDir = "";
    static string I18nDir => Path.Combine(_pagesDir, "i18n");

    /// The language of the current request (set for /api/ui/* requests by MapUiI18n's middleware).
    public static string Current => CurrentLang.Value ?? _default;

    // ---------- language files ----------

    sealed record Entry(string Source, string Target);
    sealed record Term(string Source, string Target, string[] Avoid);
    sealed record LangFile(DateTime Stamp, string Version, Dictionary<string, Term> Glossary, Dictionary<string, Entry> Texts, Dictionary<string, Entry> Messages);

    static readonly Dictionary<string, LangFile> Files = new(StringComparer.OrdinalIgnoreCase);

    static string FileOf(string lang) => Path.Combine(I18nDir, lang + ".json");

    static IEnumerable<string> Languages() => new[] { SourceLanguage }.Concat(Directory.Exists(I18nDir)
        ? Directory.GetFiles(I18nDir, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(IsTag) : []).Distinct(StringComparer.OrdinalIgnoreCase);

    static bool IsTag(string s) => s.Length is > 0 and <= 20 && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');

    static LangFile? Load(string lang)
    {
        if (!IsTag(lang)) return null;
        var file = FileOf(lang);
        if (!File.Exists(file)) return null;
        var stamp = File.GetLastWriteTimeUtc(file);
        lock (Files)
        {
            if (Files.TryGetValue(lang, out var f) && f.Stamp == stamp) return f;
            var bytes = File.ReadAllBytes(file);
            var json = JsonNode.Parse(bytes) as JsonObject ?? throw new ArgumentException($"语言文件 {lang} 不是一个对象");
            Dictionary<string, Entry> Entries(string section) => (json[section] as JsonObject ?? [])
                .ToDictionary(kv => kv.Key, kv => new Entry(Str(kv.Value?["source"]), Str(kv.Value?["target"])));
            var glossary = (json["glossary"] as JsonObject ?? []).ToDictionary(kv => kv.Key, kv => new Term(Str(kv.Value?["source"]), Str(kv.Value?["target"]),
                (kv.Value?["avoid"] as JsonArray ?? []).Select(Str).Where(x => x != "").ToArray()));
            f = new LangFile(stamp, Hash(bytes), glossary, Entries("texts"), Entries("messages"));
            Files[lang] = f;
            return f;
        }
    }

    static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
    static string Hash(string s) => Hash(Encoding.UTF8.GetBytes(s));

    static readonly Regex TermRef = new(@"\{\{([A-Za-z0-9_.-]+)\}\}", RegexOptions.Compiled);

    /// {{term}} → the glossary's target (its English source while the term has no target).
    static string Expand(LangFile f, string target) => TermRef.Replace(target, m =>
        f.Glossary.TryGetValue(m.Groups[1].Value, out var t) ? (t.Target != "" ? t.Target : t.Source) : m.Value);

    /// The translation of a source text under a key, or null (missing, empty or stale: the caller keeps the English).
    static string? Translate(LangFile? f, Dictionary<string, Entry>? section, string key, string source) =>
        f != null && section != null && section.TryGetValue(key, out var e) && e.Target != "" && e.Source == source ? Expand(f, e.Target) : null;

    // ---------- backend messages ----------

    /// A message in the current request's language: the translation of its id, else its English source; then {0}.. filled in.
    public static string T(UiText text, params object?[] args)
    {
        var f = Current.Equals(SourceLanguage, StringComparison.OrdinalIgnoreCase) ? null : Load(Current);
        var s = Translate(f, f?.Messages, text.Id, text.Source) ?? text.Source;
        return args.Length == 0 ? s : string.Format(CultureInfo.InvariantCulture, s, args);
    }

    /// Every UiText the backend declares (static fields), for the extraction tool.
    static IEnumerable<UiText> AllMessages() => typeof(UiI18n).Assembly.GetTypes()
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        .Where(fi => fi.FieldType == typeof(UiText)).Select(fi => (UiText?)fi.GetValue(null)).OfType<UiText>()
        .DistinctBy(t => t.Id).OrderBy(t => t.Id, StringComparer.Ordinal);

    // ---------- page descriptions ----------

    /// Properties whose strings are user-visible text. "label" only in options, "group" only on actions (keyed by its text).
    static readonly HashSet<string> TextProps = ["title", "hint", "description", "placeholder", "empty", "confirm", "blankText", "note", "text", "leftTitle", "rightTitle"];
    /// Objects that hold field names, parameters or structure, never text.
    static readonly HashSet<string> SkipProps = ["menu", "alsoIn", "source", "link", "lookup", "params", "write", "open", "header", "rowStyle", "id", "version", "sourceLanguage"];

    /// Calls visit(key, text) for every translatable string; a non-null result replaces it.
    static void Walk(JsonObject o, string path, string? arrayName, string arrayPath, Func<string, string, string?> visit)
    {
        foreach (var (k, v) in o.ToList())
        {
            if (SkipProps.Contains(k)) continue;
            switch (v)
            {
                case JsonValue sv when sv.GetValueKind() == JsonValueKind.String:
                    var s = sv.GetValue<string>();
                    string? key = TextProps.Contains(k) || (k == "label" && arrayName == "options") ? path + "/" + k
                        : k == "group" && arrayName == "actions" ? arrayPath + "/@group/" + s
                        : null;
                    if (key != null && s != "" && visit(key, s) is { } r) o[k] = r;
                    break;
                case JsonObject child:
                    Walk(child, path + "/" + k, null, "", visit);
                    break;
                case JsonArray arr:
                    for (var i = 0; i < arr.Count; i++)
                    {
                        if (arr[i] is not JsonObject e) continue;
                        var seg = Str(e["key"]) is { Length: > 0 } ek ? ek
                            : e["value"] is JsonValue ev ? (ev.GetValueKind() == JsonValueKind.String ? ev.GetValue<string>() : ev.ToJsonString()) is { Length: > 0 } val ? val : "(blank)"
                            : "#" + i;
                        Walk(e, path + "/" + k + "/" + seg, k, path + "/" + k, visit);
                    }
                    break;
            }
        }
    }

    /// For the English UI (or any untranslated title): a bcName equal to its title would only repeat it, so it is cleared.
    static void DropRepeatedBcNames(JsonNode? n)
    {
        if (n is JsonObject o)
        {
            if (Str(o["bcName"]) is { Length: > 0 } bc && bc == Str(o["title"])) o["bcName"] = "";
            foreach (var (k, v) in o.ToList()) if (k is not ("menu" or "source" or "link")) DropRepeatedBcNames(v);
        }
        else if (n is JsonArray a) foreach (var x in a) DropRepeatedBcNames(x);
    }

    static readonly Dictionary<(string Id, string Lang), (string Base, JsonObject Json, string Version)> Served = new();

    /// UiPages' description of a page in the current language. Pages without "sourceLanguage" pass through untouched.
    public static (JsonObject Json, string Version)? Page(string id, (JsonObject Json, string Version)? d)
    {
        if (d is not { } p || p.Json["sourceLanguage"] is null) return d;
        var lang = Current;
        var f = lang.Equals(SourceLanguage, StringComparison.OrdinalIgnoreCase) ? null : Load(lang);
        var stamp = p.Version + "|" + lang + "|" + f?.Version;
        lock (Served)
        {
            if (Served.TryGetValue((id, lang), out var c) && c.Base == stamp) return (c.Json, c.Version);
            var json = (JsonObject)p.Json.DeepClone();
            Walk(json, id, null, "", (key, s) => Translate(f, f?.Texts, key, s));
            DropRepeatedBcNames(json);
            var version = Hash(stamp);
            json["version"] = version;
            Served[(id, lang)] = (stamp, json, version);
            return (json, version);
        }
    }

    /// The desktop menu in the current language: the items of translated pages take the page's title and bcName,
    /// and the version list the translated versions (the desktop caches descriptions by version).
    public static object Nav(object nav)
    {
        var node = JsonSerializer.SerializeToNode(nav, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        if (node["pages"] is JsonObject versions)
            foreach (var (id, _) in versions.ToList())
                if (Page(id, UiPages.Get(id)) is { } d) versions[id] = d.Version;
        foreach (var item in (node["modules"] as JsonArray ?? []).SelectMany(m => m?["groups"] as JsonArray ?? []).SelectMany(g => g?["items"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var id = Str(item["page"]);
            if (id == "" || id.Contains(':') || UiPages.Get(id) is not { } raw || raw.Json["sourceLanguage"] is null || Page(id, raw) is not { } d) continue;
            item["title"] = Str(d.Json["title"]);
            item["bcName"] = Str(d.Json["bcName"]);
        }
        return node;
    }

    // ---------- the extraction tool ----------

    static IEnumerable<string> PageIds() => Directory.Exists(Path.Combine(_pagesDir, "pages"))
        ? Directory.GetFiles(Path.Combine(_pagesDir, "pages"), "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal)
        : [];

    static List<(string Key, string Source)> Strings(string id, JsonObject json)
    {
        var list = new List<(string, string)>();
        Walk((JsonObject)json.DeepClone(), id, null, "", (k, s) => { list.Add((k, s)); return null; });
        return list.DistinctBy(x => x.Item1).ToList();
    }

    /// What a language lacks, in the language file's own format: missing entries with an empty target, stale ones with the old
    /// target and "state": "needs-review". Paste them into UiPages/i18n/{lang}.json and fill in the targets.
    static object Missing(string lang, string[]? only, bool all)
    {
        var isSource = lang.Equals(SourceLanguage, StringComparison.OrdinalIgnoreCase);
        var f = isSource ? null : Load(lang);
        var texts = new JsonObject();
        var messages = new JsonObject();
        int strings = 0, translated = 0, stale = 0, pages = 0, msgTranslated = 0, msgStale = 0;
        var unconverted = new JsonObject();
        int unStrings = 0;
        var unUnique = new HashSet<string>();
        JsonObject Item(string source, Entry? old) => old == null || old.Target == ""
            ? new JsonObject { ["source"] = source, ["target"] = "" }
            : new JsonObject { ["source"] = source, ["target"] = old.Target, ["state"] = "needs-review", ["oldSource"] = old.Source };
        foreach (var id in PageIds())
        {
            if (only != null && !only.Contains(id)) continue;
            if (UiPages.Get(id) is not { } d) continue;
            var list = Strings(id, d.Json);
            if (d.Json["sourceLanguage"] is null)
            {
                if (!all) continue;
                unconverted[id] = list.Count;
                unStrings += list.Count;
                foreach (var (_, s) in list) unUnique.Add(s);
                continue;
            }
            pages++;
            foreach (var (key, source) in list)
            {
                strings++;
                if (isSource) { translated++; continue; }
                var e = f?.Texts.GetValueOrDefault(key);
                if (e != null && e.Target != "" && e.Source == source) { translated++; continue; }
                if (e != null && e.Target != "") stale++;
                texts[key] = Item(source, e);
            }
        }
        var msgs = AllMessages().ToList();
        foreach (var m in msgs)
        {
            if (isSource) { msgTranslated++; continue; }
            var e = f?.Messages.GetValueOrDefault(m.Id);
            if (e != null && e.Target != "" && e.Source == m.Source) { msgTranslated++; continue; }
            if (e != null && e.Target != "") msgStale++;
            messages[m.Id] = Item(m.Source, e);
        }
        // Glossary check: a translated text that still uses a wording the glossary replaced (its "avoid" list).
        var warnings = new JsonArray();
        if (f != null)
            foreach (var (key, e) in f.Texts.Select(kv => ("texts/" + kv.Key, kv.Value)).Concat(f.Messages.Select(kv => ("messages/" + kv.Key, kv.Value))))
            {
                var target = Expand(f, e.Target);
                foreach (var (name, t) in f.Glossary)
                    foreach (var avoid in t.Avoid.Where(a => target.Contains(a, StringComparison.Ordinal)))
                        warnings.Add(new JsonObject { ["key"] = key, ["term"] = name, ["found"] = avoid, ["use"] = t.Target });
            }
        var summary = new JsonObject
        {
            ["pages"] = pages, ["strings"] = strings, ["translated"] = translated, ["missing"] = strings - translated - stale, ["stale"] = stale,
            ["messages"] = msgs.Count, ["messagesTranslated"] = msgTranslated, ["messagesMissing"] = msgs.Count - msgTranslated - msgStale, ["messagesStale"] = msgStale,
        };
        if (all) { summary["unconvertedPages"] = unconverted.Count; summary["unconvertedStrings"] = unStrings; summary["unconvertedUniqueStrings"] = unUnique.Count; }
        var result = new JsonObject
        {
            ["language"] = lang, ["sourceLanguage"] = SourceLanguage, ["fileExists"] = isSource || f != null,
            ["summary"] = summary, ["glossaryWarnings"] = warnings, ["messages"] = messages, ["texts"] = texts,
        };
        if (all) result["unconverted"] = unconverted;
        return result;
    }

    // ---------- wiring ----------

    /// The request's language: ?lang=, else the first Accept-Language entry that has a language file, else the default.
    static string Resolve(HttpContext ctx)
    {
        var langs = Languages().ToList();
        string? Known(string tag) => langs.FirstOrDefault(l => l.Equals(tag, StringComparison.OrdinalIgnoreCase))
            ?? (tag.Length == 2 ? langs.FirstOrDefault(l => l.StartsWith(tag + "-", StringComparison.OrdinalIgnoreCase)) : null);
        if (ctx.Request.Query["lang"].ToString().Trim() is { Length: > 0 } q && IsTag(q)) return Known(q) ?? q;
        foreach (var part in ctx.Request.Headers.AcceptLanguage.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Known(part.Split(';')[0].Trim()) is { } l) return l;
        return _default;
    }

    public static void MapUiI18n(this WebApplication app)
    {
        _pagesDir = new[] { app.Environment.ContentRootPath, AppContext.BaseDirectory }.Select(d => Path.Combine(d, "UiPages"))
            .FirstOrDefault(d => Directory.Exists(Path.Combine(d, "pages"))) ?? Path.Combine(app.Environment.ContentRootPath, "UiPages");
        _default = app.Configuration["Ui:DefaultLanguage"] is { Length: > 0 } dl && IsTag(dl) ? dl : SourceLanguage;
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api/ui")) CurrentLang.Value = Resolve(ctx);
            await next();
        });
        var ui = app.MapGroup("/api/ui/i18n");
        ui.MapGet("", () => Results.Ok(new { @default = _default, current = Current, source = SourceLanguage, languages = Languages() }));
        ui.MapGet("/{lang}/missing", (string lang, string? pages, bool? all) =>
        {
            if (!IsTag(lang)) return Results.BadRequest(new { error = $"language tag not understood: {lang}" });
            try { return Results.Ok(Missing(lang, pages?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), all == true)); }
            catch (Exception e) when (e is ArgumentException or JsonException) { return Results.BadRequest(new { error = e.Message }); }
        });
    }
}
