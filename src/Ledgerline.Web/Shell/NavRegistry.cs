namespace Ledgerline.Web.Shell;

public sealed record NavPageItem(
    string Key,
    string ModuleKey,
    string GroupKey,
    string Title,
    string Path,
    string Icon,
    string Keywords,
    bool OrgAdminOnly = false,
    bool ShowInWorkspace = true);

public sealed record NavModuleDef(
    string Key,
    string Title,
    string DefaultPath,
    int Order);

public sealed record ResolvedNav(
    NavModuleDef? Module,
    NavPageItem? Page,
    string? DetailLabel);

/// <summary>Implemented by each Web feature slice (Features/Gl, Features/Bank, ...) to self-register into Home, App Launcher, and Ctrl+K Search.</summary>
public interface INavContributor
{
    IEnumerable<NavModuleDef> Modules => [];
    IEnumerable<NavPageItem> Pages { get; }
}

public sealed class NavRegistry
{
    public IReadOnlyList<NavModuleDef> Modules { get; }
    public IReadOnlyList<NavPageItem> Pages { get; }

    public NavRegistry(IEnumerable<INavContributor> contributors)
    {
        var list = contributors.ToList();
        Modules = list.SelectMany(c => c.Modules)
            .GroupBy(m => m.Key, StringComparer.Ordinal)
            .Select(g => g.OrderBy(x => x.Order).First())
            .OrderBy(m => m.Order)
            .ToList();
        Pages = list.SelectMany(c => c.Pages).ToList();
    }

    public IEnumerable<NavPageItem> PagesInModule(string moduleKey, bool includeAdmin, bool workspaceOnly = false) =>
        Pages.Where(p => p.ModuleKey == moduleKey
                      && (!p.OrgAdminOnly || includeAdmin)
                      && (!workspaceOnly || p.ShowInWorkspace));

    public NavPageItem? FindByKey(string key) =>
        Pages.FirstOrDefault(p => p.Key == key);

    public ResolvedNav Resolve(string rawPath)
    {
        var path = NormalizePath(rawPath);

        var exact = Pages.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
        {
            var mod = Modules.FirstOrDefault(m => m.Key == exact.ModuleKey);
            return new ResolvedNav(mod, exact, null);
        }

        if (path.StartsWith("/gl/vouchers/", StringComparison.OrdinalIgnoreCase))
        {
            var tail = path["/gl/vouchers/".Length..];
            var parent = FindByKey("gl.vouchers");
            var mod = Modules.FirstOrDefault(m => m.Key == "General Ledger");
            return new ResolvedNav(mod, parent, $"#{tail}");
        }

        if (path.StartsWith("/trade/sales/documents/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/sales/", StringComparison.OrdinalIgnoreCase))
        {
            var parent = FindByKey("sales.invoices");
            var mod = Modules.FirstOrDefault(m => m.Key == "Sales");
            return new ResolvedNav(mod, parent, null);
        }

        if (path.StartsWith("/trade/purchases/documents/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/purchases/", StringComparison.OrdinalIgnoreCase))
        {
            var parent = FindByKey("purch.bills");
            var mod = Modules.FirstOrDefault(m => m.Key == "Purchases");
            return new ResolvedNav(mod, parent, null);
        }

        if (path.StartsWith("/finance/bank/documents/", StringComparison.OrdinalIgnoreCase))
        {
            var parent = FindByKey("fin.bank.payments");
            var mod = Modules.FirstOrDefault(m => m.Key == "Finance");
            return new ResolvedNav(mod, parent, null);
        }

        return new ResolvedNav(null, null, null);
    }

    public List<NavPageItem> SearchPages(string query, bool includeAdmin)
    {
        var q = (query ?? string.Empty).Trim().ToLowerInvariant();
        var pool = Pages.Where(p => !p.OrgAdminOnly || includeAdmin);
        if (string.IsNullOrEmpty(q))
            return pool.Take(8).ToList();

        return pool
            .Where(p => p.Title.ToLowerInvariant().Contains(q)
                     || L.T(p.Title).ToLowerInvariant().Contains(q)
                     || p.Keywords.ToLowerInvariant().Contains(q)
                     || p.Path.ToLowerInvariant().Contains(q))
            .Take(8)
            .ToList();
    }

    public static string NormalizePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "/";
        var idx = raw.IndexOf('?');
        var p = idx >= 0 ? raw[..idx] : raw;
        if (!p.StartsWith('/')) p = "/" + p;
        return p.Length > 1 ? p.TrimEnd('/') : p;
    }
}
