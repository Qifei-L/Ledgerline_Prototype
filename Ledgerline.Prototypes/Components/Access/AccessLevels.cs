using Ledgerline.Domain.Platform;

namespace Ledgerline.Prototypes.Components.Access;

/// The four levels a role has in a module. They are a way of reading and writing the existing permission strings (Permissions.Catalog); no permission check uses them.
public enum AccessLevel { None = 0, View = 1, Enter = 2, Post = 3 }

/// One module of the permission catalog and the permission strings each level adds on top of the one before (View, then Enter, then Post).
/// A level whose list is empty does not exist for that module (the grid does not offer it). Key is language-neutral; the module's display name is the catalog's own Module text.
public sealed record AccessModule(string Key, string[] ViewCodes, string[] EnterCodes, string[] PostCodes)
{
    public IEnumerable<string> AllCodes => ViewCodes.Concat(EnterCodes).Concat(PostCodes);

    /// The module's name, as the permission catalog gives it (translated at the moment it is read).
    public string Label => Permissions.Catalog.First(p => p.Code == ViewCodes[0]).Module;

    public bool Has(AccessLevel level) => level switch
    {
        AccessLevel.None => true,
        AccessLevel.View => ViewCodes.Length > 0,
        AccessLevel.Enter => EnterCodes.Length > 0,
        _ => PostCodes.Length > 0
    };

    /// The levels this module offers, lowest first.
    public IEnumerable<AccessLevel> Levels => Enum.GetValues<AccessLevel>().Where(Has);

    /// All permission strings of the module held at this level (cumulative).
    public IEnumerable<string> Codes(AccessLevel level) => level switch
    {
        AccessLevel.None => [],
        AccessLevel.View => ViewCodes,
        AccessLevel.Enter => ViewCodes.Concat(EnterCodes),
        _ => AllCodes
    };

    /// The level a permission set holds in this module; null when the set holds a combination that is none of the levels (a custom mix made outside this page).
    public AccessLevel? LevelOf(ISet<string> perms)
    {
        var held = AllCodes.Where(perms.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var level in Levels.Reverse())
            if (held.SetEquals(Codes(level))) return level;
        return null;
    }

    /// The highest level whose permissions the set fully holds (a custom mix reads as the level it fully covers).
    public AccessLevel Covered(ISet<string> perms) =>
        Levels.Reverse().FirstOrDefault(l => l == AccessLevel.None || Codes(l).All(perms.Contains));

    /// The permission set with this module changed to the level; permissions of other modules are kept.
    public HashSet<string> With(IEnumerable<string> perms, AccessLevel level)
    {
        var set = new HashSet<string>(perms, StringComparer.OrdinalIgnoreCase);
        set.ExceptWith(AllCodes);
        set.UnionWith(Codes(level));
        return set;
    }

    /// What the level means, for a tooltip: the catalog labels of the permissions that level adds.
    public string Meaning(AccessLevel level)
    {
        var codes = level switch { AccessLevel.View => ViewCodes, AccessLevel.Enter => EnterCodes, AccessLevel.Post => PostCodes, _ => [] };
        return string.Join(" · ", codes.Select(c => Permissions.Catalog.First(p => p.Code == c).Label));
    }
}

/// The modules of the permission catalog with their level mapping, and the level names.
///
/// Where a module's permissions do not split cleanly into view / enter / post, the closest reading is used:
///   General ledger: entering and posting are one permission (gl:post), so Enter = gl:post; Post adds reversing, closing and the chart of accounts.
///   Tax: Enter = configuring tax types (tax:manage), Post = tax returns (tax:return).
///   Receivable, Payable, Bank, Inventory: Enter = the write permission, Post = the extra one (apply / reconcile / cost).
///   Purchasing and sales, Settings, Multiple books: only View and Enter exist (no permission above the write / manage one).
///   Reports: only View and Post exist (Post = export; nothing is entered in reports).
///   Permission management: View = users:read, Enter = users:manage, Post = roles:manage.
///   Security audit: only View exists.
public static class AccessLevels
{
    public static readonly IReadOnlyList<AccessModule> Modules =
    [
        new("gl", [Permissions.GlRead], [Permissions.GlPost], [Permissions.GlReverse, Permissions.GlClose, Permissions.GlCoaManage]),
        new("tax", [Permissions.TaxRead], [Permissions.TaxManage], [Permissions.TaxReturn]),
        new("ar", [Permissions.ArRead], [Permissions.ArWrite], [Permissions.ArApply]),
        new("ap", [Permissions.ApRead], [Permissions.ApWrite], [Permissions.ApApply]),
        new("bank", [Permissions.BankRead], [Permissions.BankWrite], [Permissions.BankReconcile]),
        new("inventory", [Permissions.InventoryRead], [Permissions.InventoryWrite], [Permissions.InventoryCost]),
        new("trade", [Permissions.TradeRead], [Permissions.TradeWrite], []),
        new("reports", [Permissions.ReportsRead], [], [Permissions.ReportsExport]),
        new("settings", [Permissions.SettingsRead], [Permissions.SettingsManage], []),
        new("books", [Permissions.BooksRead], [Permissions.BooksManage], []),
        new("users", [Permissions.UsersRead], [Permissions.UsersManage], [Permissions.RolesManage]),
        new("audit", [Permissions.AuditRead], [], []),
    ];

    public static string Name(AccessLevel level) => level switch
    {
        AccessLevel.None => L.T("No access"),
        AccessLevel.View => L.T("View only"),
        AccessLevel.Enter => L.T("Enter"),
        _ => L.T("Post")
    };

    /// Every permission string of the catalog belongs to exactly one module of the grid (checked at start-up of the roles page).
    public static IReadOnlyList<string> Unmapped() =>
        Permissions.Catalog.Select(p => p.Code).Except(Modules.SelectMany(m => m.AllCodes), StringComparer.OrdinalIgnoreCase).ToList();

    /// A short reading of a permission set: how many modules it holds at each level.
    public static string Summary(ISet<string> perms)
    {
        var counts = Modules.Select(m => m.Covered(perms)).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
        var parts = new List<string>();
        foreach (var level in new[] { AccessLevel.Post, AccessLevel.Enter, AccessLevel.View })
            if (counts.TryGetValue(level, out var n)) parts.Add(L.T("{0}: {1} modules", Name(level), n));
        return parts.Count == 0 ? Name(AccessLevel.None) : string.Join(L.T("; "), parts);
    }
}
