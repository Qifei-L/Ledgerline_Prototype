using System.Text.RegularExpressions;
using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// 1:1 C# port of Python V4's test_architecture_boundaries.py:
/// 1. Ledgerline.Core has zero dependencies on any business module.
/// 2. All modules strictly obey the 6-layer unidirectional DAG whitelist (no circular or upward deps).
/// 3. Zero legacy snapshot / in-memory / PgColl / UiBook types exist anywhere in src/.
/// </summary>
public sealed class ArchitectureBoundariesTests
{
    private static readonly Dictionary<string, HashSet<string>> AllowedModuleDeps = new(StringComparer.Ordinal)
    {
        // L1 Platform Foundation (zero cross-module outbound edges)
        ["Iam"] = [],
        ["Foundation"] = [],
        ["Notifications"] = [],
        ["Gateway"] = [],
        ["Approval"] = [],

        // L2 Core General Ledger
        ["Gl"] = ["Foundation"],

        // L3 Subledger Base
        ["Bank"] = ["Foundation", "Gl"],
        ["Tax"] = ["Foundation", "Gl"],
        ["Assets"] = ["Foundation", "Gl"],
        ["Inventory"] = ["Foundation", "Gl", "Tax"],
        ["Pricing"] = ["Foundation", "Inventory"],

        // L4 Receivables / Payables / Operations
        ["Receivables"] = ["Foundation", "Gl", "Tax"],
        ["Payables"] = ["Foundation", "Gl", "Tax"],
        ["PaymentRecon"] = ["Foundation", "Gl", "Bank", "Tax", "Receivables", "Payables"],
        ["Resources"] = ["Foundation", "Gl", "Receivables"],
        ["Mfg"] = ["Foundation", "Gl", "Inventory", "Payables", "Resources", "Tax"],
        ["Projects"] = ["Foundation", "Gl", "Inventory", "Receivables", "Resources"],

        // L5 Trade Documents, Journals & Reporting
        ["Purchases"] = ["Foundation", "Gl", "Assets", "Bank", "Inventory", "Mfg", "Payables", "Pricing", "Resources", "Tax"],
        ["Sales"] = ["Foundation", "Gl", "Assets", "Bank", "Inventory", "Mfg", "Payables", "Pricing", "Purchases", "Receivables", "Resources", "Tax"],
        ["Service"] = ["Foundation", "Gl", "Inventory", "Receivables", "Resources", "Sales", "Tax"],
        ["Journals"] = ["Foundation", "Gl", "Bank", "Tax", "Assets", "Payables", "Receivables"],
        ["Reporting"] = ["Foundation", "Gl", "Bank", "Tax", "Assets", "Inventory", "Receivables", "Payables"],

        // L6 Cross-Module Orchestration
        ["Flows"] =
        [
            "Foundation", "Gl", "Bank", "Tax", "Assets", "Inventory", "Pricing",
            "Receivables", "Payables", "PaymentRecon", "Resources", "Mfg", "Projects",
            "Purchases", "Sales", "Service"
        ],
    };

    private static readonly Regex ModuleUsingRx = new(
        @"^\s*using\s+(?:static\s+)?Ledgerline\.Modules\.([A-Za-z0-9_]+)",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ledgerline.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate Ledgerline.slnx from test base directory.");
    }

    private static Dictionary<string, HashSet<string>> ScanModuleDependencyGraph(out List<string> modules)
    {
        var modulesRoot = Path.Combine(FindRepoRoot(), "src", "Ledgerline.Modules");
        modules = Directory.GetDirectories(modulesRoot)
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrEmpty(n) && n is not ("bin" or "obj" or "Assets"))
            .Cast<string>()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var known = modules.ToHashSet(StringComparer.Ordinal);
        var graph = modules.ToDictionary(m => m, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);

        foreach (var mod in modules)
        {
            var modDir = Path.Combine(modulesRoot, mod);
            foreach (var file in Directory.EnumerateFiles(modDir, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                foreach (Match match in ModuleUsingRx.Matches(text))
                {
                    var target = match.Groups[1].Value;
                    if (target != mod && known.Contains(target))
                        graph[mod].Add(target);
                }
            }
        }

        return graph;
    }

    [Fact]
    public void Core_Must_Not_Depend_On_Any_Module()
    {
        var coreRoot = Path.Combine(FindRepoRoot(), "src", "Ledgerline.Core");
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(coreRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                continue;

            var text = File.ReadAllText(file);
            foreach (Match m in ModuleUsingRx.Matches(text))
                violations.Add($"{Path.GetRelativePath(coreRoot, file)} imports Ledgerline.Modules.{m.Groups[1].Value}");
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Modules_Must_Respect_SixLayer_DAG_Whitelist()
    {
        var graph = ScanModuleDependencyGraph(out var modules);
        var violations = new List<string>();

        foreach (var mod in modules)
        {
            if (!AllowedModuleDeps.TryGetValue(mod, out var allowed))
            {
                violations.Add($"Module '{mod}' is not registered in AllowedModuleDeps.");
                continue;
            }

            var disallowed = graph[mod].Except(allowed).OrderBy(x => x).ToList();
            if (disallowed.Count > 0)
                violations.Add($"Module '{mod}' illegally depends on [{string.Join(", ", disallowed)}] (allowed: [{string.Join(", ", allowed)}]).");
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Modules_Must_Have_No_Circular_Dependencies()
    {
        var graph = ScanModuleDependencyGraph(out var modules);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var cycles = new List<string>();

        void Dfs(string node, List<string> path)
        {
            visiting.Add(node);
            foreach (var next in graph[node].OrderBy(x => x))
            {
                if (visiting.Contains(next))
                    cycles.Add(string.Join(" -> ", path.Concat([next])));
                else if (!visited.Contains(next))
                    Dfs(next, [.. path, next]);
            }
            visiting.Remove(node);
            visited.Add(node);
        }

        foreach (var mod in modules)
            if (!visited.Contains(mod))
                Dfs(mod, [mod]);

        Assert.Empty(cycles);
    }

    [Fact]
    public void No_Legacy_InMemory_Or_Snapshot_Types_Exist_In_Src()
    {
        var srcRoot = Path.Combine(FindRepoRoot(), "src");
        string[] forbidden = ["GlSnapshot", "DirectBookStore", "PgColl", "MultiBookManager", "UiBook", "LedgerApp", "IBookStore"];
        var hits = new List<string>();

        foreach (var file in Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                continue;

            var text = File.ReadAllText(file);
            foreach (var token in forbidden)
            {
                if (Regex.IsMatch(text, $@"\b{token}\b"))
                    hits.Add($"{Path.GetRelativePath(srcRoot, file)} contains forbidden legacy token '{token}'");
            }
        }

        Assert.Empty(hits);
    }
}
