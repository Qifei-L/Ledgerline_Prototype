using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

/// Loads, flattens, and caches JSON i18n bundles (zh-CN, km-KH, and derived en-US) from Assets/i18n or embedded resources.
public sealed class LocalizationService : ILocalizationService
{
    static (string Code, string Name)[] KnownLocales => L.Cached<(string Code, string Name)[]>(() => [
        ("en-US", "English (US)"),
        ("zh-CN", L.T("Chinese (Simplified, China)")),
        ("km-KH", "ភាសាខ្មែរ (កម្ពុជា)")
    ]);

    readonly Lazy<LoadedCatalog> _catalog;

    public LocalizationService()
    {
        _catalog = new Lazy<LoadedCatalog>(LoadAll, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public IReadOnlyList<LocaleInfo> ListLocales()
    {
        var cat = _catalog.Value;
        var list = new List<LocaleInfo>();

        foreach (var (code, name) in KnownLocales)
        {
            if (cat.Bundles.TryGetValue(code, out var bundle))
                list.Add(new LocaleInfo(code, name, bundle.Count));
        }

        foreach (var kvp in cat.Bundles.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (list.All(x => !x.Code.Equals(kvp.Key, StringComparison.OrdinalIgnoreCase)))
                list.Add(new LocaleInfo(kvp.Key, kvp.Key, kvp.Value.Count));
        }

        return list;
    }

    public IReadOnlyDictionary<string, string> GetBundle(string locale)
    {
        var canonical = NormalizeLocale(locale);
        var cat = _catalog.Value;
        if (!cat.Bundles.TryGetValue(canonical, out var bundle))
            throw new NotFoundDomainException(L.T("Language pack not found: {0}", locale));

        return bundle;
    }

    /// Returns a bundle filtered to keys matching an optional prefix (case-insensitive).
    public IReadOnlyDictionary<string, string> GetBundle(string locale, string? prefix)
    {
        var bundle = GetBundle(locale);
        if (string.IsNullOrWhiteSpace(prefix))
            return bundle;

        var trimmed = prefix.Trim();
        var filtered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kvp in bundle)
        {
            if (kvp.Key.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
                filtered[kvp.Key] = kvp.Value;
        }

        return new ReadOnlyDictionary<string, string>(filtered);
    }

    public string Translate(string locale, string key, string? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            return fallback ?? "";

        var canonical = NormalizeLocale(locale);
        var cat = _catalog.Value;

        if (cat.Bundles.TryGetValue(canonical, out var bundle))
        {
            if (bundle.TryGetValue(key, out var exact))
                return exact;

            if (cat.ShortKeys.TryGetValue(canonical, out var shortMap) && shortMap.TryGetValue(key, out var shortHit))
                return shortHit;
        }

        if (cat.Bundles.TryGetValue("en-US", out var enBundle) && enBundle.TryGetValue(key, out var enHit))
            return enHit;

        return fallback ?? key;
    }

    public static string NormalizeLocale(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
            return "en-US";

        var norm = locale.Trim().Replace('_', '-');
        return norm.ToLowerInvariant() switch
        {
            "zh" or "zh-cn" or "zh-hans" or "zh-sg" => "zh-CN",
            "km" or "km-kh" => "km-KH",
            "en" or "en-us" or "en-gb" => "en-US",
            _ => norm
        };
    }

    static LoadedCatalog LoadAll()
    {
        var rawBundles = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var shortMaps = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var englishDerived = new Dictionary<string, string>(StringComparer.Ordinal);
        var englishShort = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (localeCode, json) in ReadLocaleJsonFiles())
        {
            var canonical = NormalizeLocale(localeCode);
            var flat = new Dictionary<string, string>(StringComparer.Ordinal);
            var shortIndex = new Dictionary<string, string>(StringComparer.Ordinal);

            ParseJsonIntoDictionaries(json, flat, shortIndex, englishDerived, englishShort);

            rawBundles[canonical] = flat;
            shortMaps[canonical] = shortIndex;
        }

        // Always provide en-US derived from the union of all dictionary keys
        if (!rawBundles.ContainsKey("en-US"))
        {
            rawBundles["en-US"] = englishDerived;
            shortMaps["en-US"] = englishShort;
        }

        // Ensure known locales exist even if asset files were not deployed alongside the binary
        foreach (var (code, _) in KnownLocales)
        {
            rawBundles.TryAdd(code, new Dictionary<string, string>(StringComparer.Ordinal));
            shortMaps.TryAdd(code, new Dictionary<string, string>(StringComparer.Ordinal));
        }

        var roBundles = rawBundles.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyDictionary<string, string>)new ReadOnlyDictionary<string, string>(kvp.Value),
            StringComparer.OrdinalIgnoreCase);

        var roShort = shortMaps.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyDictionary<string, string>)new ReadOnlyDictionary<string, string>(kvp.Value),
            StringComparer.OrdinalIgnoreCase);

        return new LoadedCatalog(roBundles, roShort);
    }

    static void ParseJsonIntoDictionaries(
        string json,
        Dictionary<string, string> flat,
        Dictionary<string, string> shortIndex,
        Dictionary<string, string> englishDerived,
        Dictionary<string, string> englishShort)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return;

        // First walk captions/messages/fields/options/terms in deterministic priority for short-key resolution
        var priorityOrder = new[] { "captions", "terms", "messages", "fields", "options" };
        var visited = new HashSet<string>(StringComparer.Ordinal);

        foreach (var section in priorityOrder)
        {
            if (doc.RootElement.TryGetProperty(section, out var el))
            {
                visited.Add(section);
                FlattenElement(el, section, flat, shortIndex, englishDerived, englishShort);
            }
        }

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (visited.Contains(prop.Name))
                continue;
            FlattenElement(prop.Value, prop.Name, flat, shortIndex, englishDerived, englishShort);
        }
    }

    static void FlattenElement(
        JsonElement element,
        string prefix,
        Dictionary<string, string> flat,
        Dictionary<string, string> shortIndex,
        Dictionary<string, string> englishDerived,
        Dictionary<string, string> englishShort)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.Value.GetString() ?? "";
                        flat[key] = val;
                        shortIndex.TryAdd(prop.Name, val);
                        englishDerived.TryAdd(key, prop.Name);
                        englishShort.TryAdd(prop.Name, prop.Name);
                    }
                    else
                    {
                        FlattenElement(prop.Value, key, flat, shortIndex, englishDerived, englishShort);
                    }
                }
                break;

            case JsonValueKind.String:
                var leafVal = element.GetString() ?? "";
                flat[prefix] = leafVal;
                englishDerived.TryAdd(prefix, prefix);
                break;
        }
    }

    static IEnumerable<(string LocaleCode, string Json)> ReadLocaleJsonFiles()
    {
        var dir = ResolveAssetsDirectory("i18n");
        if (dir != null)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var code = Path.GetFileNameWithoutExtension(file);
                yield return (code, File.ReadAllText(file));
            }
            yield break;
        }

        // Fallback: check embedded resources on this assembly
        var asm = typeof(LocalizationService).Assembly;
        foreach (var resName in asm.GetManifestResourceNames()
                     .Where(n => n.Contains(".i18n.", StringComparison.OrdinalIgnoreCase) &&
                                 n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null) continue;
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            var marker = ".i18n.";
            var idx = resName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            var fileName = idx >= 0 ? resName[(idx + marker.Length)..] : resName;
            var code = Path.GetFileNameWithoutExtension(fileName);
            yield return (code, json);
        }
    }

    internal static string? ResolveAssetsDirectory(string subFolder)
    {
        var direct = Path.Combine(AppContext.BaseDirectory, "Assets", subFolder);
        if (Directory.Exists(direct))
            return direct;

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var cur = new DirectoryInfo(start);
            for (var depth = 0; depth < 8 && cur != null; depth++, cur = cur.Parent)
            {
                var candidates = new[]
                {
                    Path.Combine(cur.FullName, "Assets", subFolder),
                    Path.Combine(cur.FullName, "Ledgerline.Application", "Assets", subFolder),
                    Path.Combine(cur.FullName, "src", "Ledgerline.Application", "Assets", subFolder)
                };

                foreach (var c in candidates)
                {
                    if (Directory.Exists(c))
                        return c;
                }
            }
        }

        return null;
    }

    sealed record LoadedCatalog(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Bundles,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ShortKeys);
}
