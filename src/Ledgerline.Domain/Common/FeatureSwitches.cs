using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Level: one click for a group of feature switches (inventory, party and trade). Custom = the switches match no level.
public enum FeatureLevel { Simple, Standard, Full, Custom }

/// What the feature-switch groups share: levels, parsing, and turning switches on / off with the "still in use" check.
public static class FeatureSwitches
{
    public static string Text(this FeatureLevel l) => l switch
    {
        FeatureLevel.Simple => L.T("Simple"), FeatureLevel.Standard => L.T("Standard"), FeatureLevel.Full => L.T("Full"), _ => L.T("Custom")
    };

    static readonly FeatureLevel[] Levels = [FeatureLevel.Simple, FeatureLevel.Standard, FeatureLevel.Full];

    public static FeatureLevel ParseLevel(string s)
    {
        foreach (var l in Levels)
            if (l.ToString().Equals(s.Trim(), StringComparison.OrdinalIgnoreCase) || L.Same(l.Text(), s.Trim())) return l;
        throw new ArgumentException(L.T("Unknown level: {0} (available: Simple / Standard / Full)", s));
    }

    public static T Parse<T>(string s, Func<T, string> text, string group) where T : struct, Enum
    {
        foreach (var f in Enum.GetValues<T>())
            if (f.ToString().Equals(s.Trim(), StringComparison.OrdinalIgnoreCase) || text(f) == s.Trim()) return f;
        throw new ArgumentException(L.T("No {0} feature: {1} (available: {2})", group, s, string.Join(" / ", Enum.GetValues<T>().Select(text))));
    }

    /// The level the switches match, or Custom.
    public static FeatureLevel LevelOf<T>(List<T> off, Func<FeatureLevel, HashSet<T>> levelOn) where T : struct, Enum
    {
        var on = Enum.GetValues<T>().Where(f => !off.Contains(f)).ToHashSet();
        foreach (var l in Levels)
            if (on.SetEquals(levelOn(l))) return l;
        return FeatureLevel.Custom;
    }

    /// The switches a level leaves off.
    public static List<T> OffAt<T>(FeatureLevel l, Func<FeatureLevel, HashSet<T>> levelOn) where T : struct, Enum
    {
        var on = levelOn(l);
        return Enum.GetValues<T>().Where(f => !on.Contains(f)).ToList();
    }

    /// Five names and "and N more" for longer lists.
    public static List<string> Few(IEnumerable<string> xs)
    {
        var l = xs.ToList();
        return l.Count > 5 ? [.. l.Take(5), L.T("and {0} more", l.Count)] : l;
    }

    /// Turn switches on or off together. Every one turned off is checked first (nothing changes if one is still in use).
    public static void Set<T>(BcMaster m, List<T> off, IReadOnlyDictionary<T, bool> want, Func<T, List<string>> use, Func<T, string> text, string table)
        where T : struct, Enum
    {
        var refused = new List<string>();
        foreach (var (f, on) in want)
        {
            if (on || off.Contains(f)) continue;
            if (use(f) is { Count: > 0 } u) refused.Add(L.T("\"{0}\" is still in use: {1}", text(f), string.Join(L.T("; "), u)));
        }
        if (refused.Count > 0) throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Cannot turn off: {0}", string.Join(L.T("."), refused)));
        foreach (var (f, on) in want)
        {
            if (!off.Contains(f) == on) continue;
            m.Log(table, text(f), L.T("Enabled"), on ? L.T("No") : L.T("Yes"), on ? L.T("Yes") : L.T("No"));
            if (on) off.Remove(f); else off.Add(f);
        }
    }

    /// The wanted switches for a level, or one switch.
    public static Dictionary<T, bool> Want<T>(string? level, string? feature, bool? on, Func<FeatureLevel, HashSet<T>> levelOn, Func<T, string> text, string group)
        where T : struct, Enum
    {
        if (level != null)
        {
            var set = levelOn(ParseLevel(level));
            return Enum.GetValues<T>().ToDictionary(f => f, set.Contains);
        }
        if (feature != null && on is { } o) return new() { [Parse(feature, text, group)] = o };
        throw new ArgumentException(L.T("Give a level (Simple / Standard / Full), or feature + on"));
    }
}
