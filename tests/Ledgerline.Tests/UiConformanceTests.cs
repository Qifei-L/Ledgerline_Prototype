using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Frontend UI Design System &amp; Locked Page Template Conformance Tests.
///
/// Two severity tiers:
///   - [Trait("Severity", "Fail")] : Hard contract gates. Breaking a locked template or design token fails the build.
///   - [Trait("Severity", "Warn")] : Soft hygiene &amp; migration drift checks. Prints structured [WARN] lines without
///                                   breaking CI. Set env var UI_CONFORMANCE_STRICT=1 to promote all warnings to failures.
///
/// Filter examples:
///   dotnet test --filter "FullyQualifiedName~UiConformanceTests&amp;Severity=Fail"
///   dotnet test --filter "FullyQualifiedName~UiConformanceTests&amp;Severity=Warn" --logger "console;verbosity=detailed"
/// </summary>
public sealed class UiConformanceTests
{
    private readonly ITestOutputHelper _output;

    public UiConformanceTests(ITestOutputHelper output) => _output = output;

    private static bool StrictWarnings =>
        string.Equals(Environment.GetEnvironmentVariable("UI_CONFORMANCE_STRICT"), "1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable("UI_CONFORMANCE_STRICT"), "true", StringComparison.OrdinalIgnoreCase);

    private void ReportWarnings(string ruleName, List<string> warnings)
    {
        if (warnings.Count == 0)
        {
            _output.WriteLine($"[PASS] {ruleName}: 0 warnings");
            return;
        }

        _output.WriteLine($"[WARN] {ruleName}: {warnings.Count} warning(s):");
        foreach (var w in warnings)
            _output.WriteLine($"  - {w}");

        if (StrictWarnings)
            Assert.Fail($"[STRICT WARN->FAIL] {ruleName} ({warnings.Count}):\n" + string.Join("\n", warnings));
    }

    private static readonly string[] ForbiddenPurpleHex =
    [
        "#5B4DF0", "#4B3DD8", "#6C5CE7",
        "#F1EFFD", "#D4CFF7", "#D9D5F8", "#E7E3FC", "#C7C3FA",
        "#6D28D9", "#7C3AED", "#4F46E5", "#EEF2FF", "#E0E7FF"
    ];

    private static readonly HashSet<string> AllowedTopLevelModules = new(StringComparer.Ordinal)
    {
        "General Ledger",
        "Sales",
        "Purchases",
        "Finance",
        "Inventory",
        "Reports",
        "Setup"
    };

    private static readonly HashSet<string> ShellExemptPages = new(StringComparer.OrdinalIgnoreCase)
    {
        "LoginPage.razor",
        "BookOnboardingPage.razor",
        "HomePage.razor"
    };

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

    private static string WebRoot => Path.Combine(FindRepoRoot(), "src", "Ledgerline.Web");

    private static IEnumerable<string> EnumerateFeatureRazorPages() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateNavFiles() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*Nav.cs", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private static string Rel(string fullPath) => Path.GetRelativePath(WebRoot, fullPath);

    // =========================================================================
    // TIER 1 (FAIL) — A. Theme & Visual Tokens
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "Theme")]
    public void Fail_Theme_NoLegacyPurpleOrLavenderColors()
    {
        var violations = new List<string>();
        var files = Directory.EnumerateFiles(WebRoot, "*.css", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(WebRoot, "*.razor", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var hex in ForbiddenPurpleHex)
            {
                if (text.Contains(hex, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{Rel(file)} contains forbidden legacy color {hex}");
            }
        }

        Assert.True(violations.Count == 0, $"Legacy purple/lavender colors found ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "Theme")]
    public void Fail_Theme_PrimaryButtonMustBeBCSubtleStyle()
    {
        var violations = new List<string>();

        var appCss = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "app.css"));
        if (appCss.Contains("v1-bc-teal-primary", StringComparison.OrdinalIgnoreCase))
            violations.Add("wwwroot/app.css contains forbidden v1-bc-teal-primary override");

        var solidPrimaryCssRx = new Regex(@"\.ll-cmd-btn\.ll-cmd-primary\s*\{[^}]*background\s*:\s*#00858A", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (solidPrimaryCssRx.IsMatch(appCss))
            violations.Add("wwwroot/app.css gives .ll-cmd-btn.ll-cmd-primary a solid #00858A fill");

        var inlineSolidCmdRx = new Regex(@"class=""[^""]*ll-cmd-btn[^""]*""[^>]*style=""[^""]*background\s*:\s*#00858A", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            var matches = inlineSolidCmdRx.Matches(text);
            if (matches.Count > 0)
                violations.Add($"{Rel(file)} has {matches.Count} inline solid-teal ll-cmd-btn override(s) instead of subtle .ll-cmd-btn.ll-cmd-primary");
        }

        Assert.True(violations.Count == 0, $"Primary button style violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "Theme")]
    public void Fail_Theme_ZeroCardLayout_NoMudCardOrMudPaperWrappingDataTable()
    {
        var violations = new List<string>();
        var mudPaperWrapRx = new Regex(@"<MudPaper\b[^>]*>[\s\S]{0,400}<DataTable\b", RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (text.Contains("<MudCard", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} uses <MudCard> (violates flat zero-card BC layout)");
            if (mudPaperWrapRx.IsMatch(text))
                violations.Add($"{Rel(file)} wraps <DataTable> inside <MudPaper> (violates flat zero-card list layout)");
        }

        Assert.True(violations.Count == 0, $"Zero-card layout violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    // =========================================================================
    // TIER 1 (FAIL) — B. Navigation Architecture
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "Navigation")]
    public void Fail_Nav_TopLevelModulesLockedToSeven()
    {
        var violations = new List<string>();
        var foundModules = new HashSet<string>(StringComparer.Ordinal);
        var pageItemRx = new Regex(@"new\(\s*""[^""]+""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""/", RegexOptions.Compiled);

        foreach (var file in EnumerateNavFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in pageItemRx.Matches(text))
            {
                var mod = m.Groups[1].Value;
                foundModules.Add(mod);
                if (!AllowedTopLevelModules.Contains(mod))
                    violations.Add($"{Rel(file)} registers page '{m.Groups[3].Value}' under unauthorized module '{mod}'");
            }
        }

        Assert.True(foundModules.Count >= 5, $"Nav parser found only {foundModules.Count} modules — check regex!");
        Assert.True(violations.Count == 0, $"Unauthorized top-level nav modules ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "Navigation")]
    public void Fail_Nav_MaxThreeDropdownGroupsPerModule()
    {
        var violations = new List<string>();
        var groupsByModule = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var pageItemRx = new Regex(@"new\(\s*""[^""]+""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""/", RegexOptions.Compiled);

        foreach (var file in EnumerateNavFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in pageItemRx.Matches(text))
            {
                var mod = m.Groups[1].Value;
                var grp = m.Groups[2].Value;
                if (!groupsByModule.TryGetValue(mod, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    groupsByModule[mod] = set;
                }
                set.Add(grp);
            }
        }

        Assert.True(groupsByModule.Count >= 5, $"Nav parser found only {groupsByModule.Count} modules — check regex!");

        foreach (var (mod, groups) in groupsByModule.OrderBy(kv => kv.Key))
        {
            if (groups.Count > 3)
                violations.Add($"Module '{mod}' has {groups.Count} dropdown groups (max 3): [{string.Join(", ", groups.OrderBy(g => g))}]");
        }

        Assert.True(violations.Count == 0, $"Fragmented nav dropdowns ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "Navigation")]
    public void Fail_Nav_NoLegacyNewVoucherShortcut()
    {
        var glNav = File.ReadAllText(Path.Combine(WebRoot, "Features", "Gl", "GlNav.cs"));
        Assert.DoesNotContain("New Journal Voucher", glNav, StringComparison.OrdinalIgnoreCase);
    }

    // =========================================================================
    // TIER 1 (FAIL) — C. Locked Template #1: List Page Contract
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_EveryRoutablePageMustUseApprovedShellAndPageTitle()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var name = Path.GetFileName(file);
            if (ShellExemptPages.Contains(name))
                continue;

            var text = File.ReadAllText(file);
            if (!text.Contains("@page ", StringComparison.Ordinal))
                continue;

            var usesApprovedShell = text.Contains("<ActionBar", StringComparison.Ordinal)
                                 || text.Contains("<CardPage", StringComparison.Ordinal)
                                 || text.Contains("<PostedDocShell", StringComparison.Ordinal)
                                 || text.Contains("<MasterCardShell", StringComparison.Ordinal)
                                 || text.Contains("<ReportPaperShell", StringComparison.Ordinal);

            if (!usesApprovedShell)
                violations.Add($"{Rel(file)} has @page route but uses none of <ActionBar>, <CardPage>, or <PostedDocShell>");

            if (!text.Contains("<PageTitle>", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} has @page route but is missing <PageTitle>");
        }

        Assert.True(violations.Count == 0, $"Unframed or untitled pages ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_ActionBarMustUseCommandButtonsNotMudButton()
    {
        var violations = new List<string>();
        var actionBarRx = new Regex(@"<ActionBar\b[^>]*>(.*?)</ActionBar>", RegexOptions.Singleline | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in actionBarRx.Matches(text))
            {
                if (m.Groups[1].Value.Contains("<MudButton", StringComparison.Ordinal))
                    violations.Add($"{Rel(file)} uses <MudButton> inside <ActionBar> instead of unified .ll-cmd-btn");
            }
        }

        Assert.True(violations.Count == 0, $"ActionBar button style violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_NoRawMudTableOrMudSimpleTable()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (text.Contains("<MudTable", StringComparison.Ordinal) || text.Contains("<MudSimpleTable", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} uses legacy <MudTable>/<MudSimpleTable> instead of unified <DataTable>");
        }

        Assert.True(violations.Count == 0, $"Pages still using legacy MudTable/MudSimpleTable ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_StatusColumnsMustRenderSchemeABadges()
    {
        var violations = new List<string>();
        var statusColRx = new Regex(@"DataCol<[^>]+>\.Text\(\s*""status""[^;\n]*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in statusColRx.Matches(text))
            {
                if (!m.Value.Contains("Cell:", StringComparison.Ordinal))
                    violations.Add($"{Rel(file)} renders plain-text Status column without Scheme A pill Cell: {m.Value.Trim()}");
            }
        }

        Assert.True(violations.Count == 0, $"Plain-text Status columns missing Scheme A badges ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_NoLegacyMudChipStatusBadges()
    {
        var violations = new List<string>();
        var mudChipStatusRx = new Regex(@"<MudChip\b[^>]*Color=""(Color\.(Success|Error|Warning|Info|Default)|@[^""]*Status[^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (mudChipStatusRx.IsMatch(text))
                violations.Add($"{Rel(file)} uses legacy <MudChip Color=...> status badge instead of Scheme A (.ll-count-tag st-*)");
        }

        Assert.True(violations.Count == 0, $"Pages still using legacy MudChip status badges ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_NoInlineRowActionButtonsInDataTable()
    {
        var violations = new List<string>();
        var rowActionColRx = new Regex(@"DataCol<[^>]+>\.Text\(\s*""actions?""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var inlineRowBtnRx = new Regex(@"Cell:\s*\w+\s*=>[^;]*<(button|MudIconButton|MudButton)\b", RegexOptions.Singleline | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("<DataTable", StringComparison.Ordinal))
                continue;

            if (rowActionColRx.IsMatch(text))
                violations.Add($"{Rel(file)} defines an inline 'Actions' column in <DataTable> (violates clean BC list template)");
            if (inlineRowBtnRx.IsMatch(text))
                violations.Add($"{Rel(file)} embeds action buttons inside a <DataTable> row Cell (open document via clickable No. link instead)");
        }

        Assert.True(violations.Count == 0, $"List row action clutter violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ListTemplate")]
    public void Fail_ListTemplate_DocumentListPagesMustMeetFullLockedContract()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var name = Path.GetFileName(file);
            if (!name.EndsWith("ListPage.razor", StringComparison.Ordinal) && name != "GlVouchersPage.razor")
                continue;

            var text = File.ReadAllText(file);
            if (!text.Contains("<PageTitle>", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} missing <PageTitle>");
            if (!text.Contains("<ActionBar", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} missing <ActionBar>");
            if (!text.Contains("ll-cmd-primary", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} missing subtle .ll-cmd-primary (+ New) button in <ActionBar>");
            if (!text.Contains("<DataTable", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} missing <DataTable>");
            if (!text.Contains("PageKey=", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <DataTable> missing PageKey=");
            if (!text.Contains("Empty=", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <DataTable> missing Empty=");
            if (!text.Contains("Toolbar=", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <DataTable> missing Toolbar= filter bar");
            if (!text.Contains("Href:", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <DataTable> missing clickable No. Href: link to document page");
            if (!text.Contains("st-posted", StringComparison.Ordinal) || !text.Contains("st-draft", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} missing Scheme A status classes (st-draft / st-posted)");
        }

        Assert.True(violations.Count == 0, $"Locked Document List Page contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    // =========================================================================
    // TIER 1 (FAIL) — D. Locked Template #2: Posted Read-Only Document Contract
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PostedDocTemplate")]
    public void Fail_PostedDocTemplate_ShellComponentContract()
    {
        var shell = File.ReadAllText(Path.Combine(WebRoot, "Shared", "PostedDocShell.razor"));

        // 1. Icon-only FactBox toggle on far right (no text label)
        Assert.Contains("ll-cmd-icon-btn", shell, StringComparison.Ordinal);
        Assert.DoesNotContain("<span>@(_showFactBox ? L.T(\"Hide FactBox\")", shell, StringComparison.Ordinal);

        // 2. Dual reversal mode: Reverse (positive) + Void (negative red-storno, danger)
        Assert.Contains("OnReverse", shell, StringComparison.Ordinal);
        Assert.Contains("OnVoid", shell, StringComparison.Ordinal);
        Assert.Contains("@L.T(\"Reverse\")", shell, StringComparison.Ordinal);
        Assert.Contains("@L.T(\"Void\")", shell, StringComparison.Ordinal);
        Assert.Contains("ll-cmd-danger", shell, StringComparison.Ordinal);

        // 3. Required standard commands & FactBox anatomy
        Assert.Contains("window.print()", shell, StringComparison.Ordinal);
        Assert.Contains("@L.T(\"Find Entries\")", shell, StringComparison.Ordinal);
        Assert.Contains("@L.T(\"Posting Summary\")", shell, StringComparison.Ordinal);
        Assert.Contains("<RecordAccessoriesPanel", shell, StringComparison.Ordinal);
        Assert.Contains("Compact=\"true\"", shell, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PostedDocTemplate")]
    public void Fail_PostedDocTemplate_AllDocumentPagesMustUseShellWithRequiredParams()
    {
        var violations = new List<string>();
        string[] requiredParams =
        [
            "BackHref=", "HeaderTitle=", "NewHref=", "CanReverse=",
            "OnReverse=", "OnVoid=", "TransactionNo=", "StatusText=",
            "IsReversed=", "LineCount=", "TotalDisplay=", "EntityType=",
            "RecordSystemId=", "<PaperContent>"
        ];

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var name = Path.GetFileName(file);
            var text = File.ReadAllText(file);
            var isDocPage = name.EndsWith("DocumentPage.razor", StringComparison.Ordinal) || name == "GlVouchersPage.razor";

            if (text.Contains("ll-w1-paper", StringComparison.Ordinal) || text.Contains("ll-doc-split", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} hand-rolls ll-w1-paper/ll-doc-split instead of using <PostedDocShell>");

            if (!isDocPage)
                continue;

            if (!text.Contains("<PostedDocShell", StringComparison.Ordinal))
            {
                violations.Add($"{Rel(file)} is a document page but does not use <PostedDocShell>");
                continue;
            }

            foreach (var req in requiredParams)
            {
                if (!text.Contains(req, StringComparison.Ordinal))
                    violations.Add($"{Rel(file)} <PostedDocShell> missing required parameter {req}");
            }
        }

        Assert.True(violations.Count == 0, $"PostedDocShell parameter contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PostedDocTemplate")]
    public void Fail_PostedDocTemplate_PaperContentMustFollowLockedAnatomy()
    {
        var violations = new List<string>();
        var paperRx = new Regex(@"<PaperContent>(.*?)</PaperContent>", RegexOptions.Singleline | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("<PostedDocShell", StringComparison.Ordinal))
                continue;

            var match = paperRx.Match(text);
            if (!match.Success)
            {
                violations.Add($"{Rel(file)} has <PostedDocShell> but missing <PaperContent>");
                continue;
            }

            var paper = match.Groups[1].Value;
            if (!paper.Contains("ll-count-tag", StringComparison.Ordinal) || !paper.Contains("st-posted", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <PaperContent> header missing Scheme A status badge (.ll-count-tag st-posted)");
            if (!paper.Contains("/gl/entries?txNo=", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <PaperContent> metadata missing clickable Transaction # drilldown (/gl/entries?txNo=)");
            if (!paper.Contains("3px double", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <PaperContent> totals row missing accounting double-rule border (3px double)");
            if (!paper.Contains("tabular-nums", StringComparison.Ordinal) || !paper.Contains("var(--ll-font-mono)", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <PaperContent> amounts missing tabular-nums / var(--ll-font-mono)");
            if (!paper.Contains("Created by", StringComparison.Ordinal) && !paper.Contains("Posted by", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} <PaperContent> missing audit footer (Created by / Posted by)");
        }

        Assert.True(violations.Count == 0, $"Posted paper anatomy violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PostedDocTemplate")]
    public void Fail_PostedDocTemplate_NoLegacyOmniLabelInCommandBar()
    {
        var shell = File.ReadAllText(Path.Combine(WebRoot, "Shared", "PostedDocShell.razor"));
        Assert.DoesNotContain("Omni", shell, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PostedDocTemplate")]
    public void Fail_FindEntriesAndPreview_MustUseUnifiedFindEntriesDialog()
    {
        var shell = File.ReadAllText(Path.Combine(WebRoot, "Shared", "PostedDocShell.razor"));
        Assert.Contains("FindEntriesDialog", shell, StringComparison.Ordinal);

        var dialog = File.ReadAllText(Path.Combine(WebRoot, "Shared", "FindEntriesDialog.razor"));
        Assert.Contains("<FindEntriesView", dialog, StringComparison.Ordinal);
        Assert.Contains("PreviewResult", dialog, StringComparison.Ordinal);
        Assert.Contains("ConfirmButtonText", dialog, StringComparison.Ordinal);

        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var name = Path.GetFileName(file);
            var isDocPage = name.EndsWith("DocumentPage.razor", StringComparison.Ordinal) || name == "GlVouchersPage.razor";
            if (!isDocPage)
                continue;

            var text = File.ReadAllText(file);
            if (!text.Contains("FindEntriesDialog", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} must use unified FindEntriesDialog for posting/reverse/void previews");
            if (text.Contains("Trial Posting Preview (PG SAVEPOINT)", StringComparison.Ordinal))
                violations.Add($"{Rel(file)} still contains legacy inline 'Trial Posting Preview (PG SAVEPOINT)' dialog markup");
        }

        Assert.True(violations.Count == 0, $"Unified FindEntriesDialog preview violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    // =========================================================================
    // TIER 2 (WARN) — Soft Hygiene, Completeness & Migration Burndown
    // (Passes by default with structured output; set UI_CONFORMANCE_STRICT=1 to fail)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ListTemplate")]
    public void Warn_ListTemplate_DataTableShouldSpecifyPageKey()
    {
        var warnings = new List<string>();
        var dtRx = new Regex(@"<DataTable\b[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            var missing = dtRx.Matches(text).Count(m => !m.Value.Contains("PageKey=", StringComparison.Ordinal));
            if (missing > 0)
                warnings.Add($"{Rel(file)} has {missing} <DataTable> instance(s) without PageKey= (column preferences won't persist)");
        }

        ReportWarnings(nameof(Warn_ListTemplate_DataTableShouldSpecifyPageKey), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ListTemplate")]
    public void Warn_ListTemplate_DataTableShouldSpecifyEmptyText()
    {
        var warnings = new List<string>();
        var dtRx = new Regex(@"<DataTable\b[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            var missing = dtRx.Matches(text).Count(m => !m.Value.Contains("Empty=", StringComparison.Ordinal));
            if (missing > 0)
                warnings.Add($"{Rel(file)} has {missing} <DataTable> instance(s) without custom Empty= message");
        }

        ReportWarnings(nameof(Warn_ListTemplate_DataTableShouldSpecifyEmptyText), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ListTemplate")]
    public void Warn_ListTemplate_ActionBarShouldStayRestrained()
    {
        var warnings = new List<string>();
        var abRx = new Regex(@"<ActionBar\b[^>]*>(.*?)</ActionBar>", RegexOptions.Singleline | RegexOptions.Compiled);
        var btnRx = new Regex(@"<(a|button|MudButton)\b", RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in abRx.Matches(text))
            {
                var count = btnRx.Matches(m.Groups[1].Value).Count;
                if (count > 6)
                    warnings.Add($"{Rel(file)} has {count} command items in <ActionBar> (recommended <= 6 for BC restraint)");
            }
        }

        ReportWarnings(nameof(Warn_ListTemplate_ActionBarShouldStayRestrained), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ListTemplate")]
    public void Warn_ListTemplate_MegaPagesUsingMudTabsShouldBeSplit()
    {
        var warnings = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (text.Contains("<MudTabs", StringComparison.Ordinal))
                warnings.Add($"{Rel(file)} bundles multiple views inside <MudTabs> (consider splitting into dedicated List pages)");
        }

        ReportWarnings(nameof(Warn_ListTemplate_MegaPagesUsingMudTabsShouldBeSplit), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "PostedDocTemplate")]
    public void Warn_Template_RawHtmlTablesOutsidePaperContent()
    {
        var warnings = new List<string>();
        var paperRx = new Regex(@"<PaperContent>[\s\S]*?</PaperContent>", RegexOptions.Compiled);
        var tableRx = new Regex(@"<table\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            var stripped = paperRx.Replace(text, string.Empty);
            if (tableRx.IsMatch(stripped))
                warnings.Add($"{Rel(file)} uses raw HTML <table> outside <PaperContent> (verify whether <DataTable> or <DocLines> should be used)");
        }

        ReportWarnings(nameof(Warn_Template_RawHtmlTablesOutsidePaperContent), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "PostedDocTemplate")]
    public void Warn_PostedDocTemplate_SecondaryPostablePagesNotYetOnPostedDocShell()
    {
        var warnings = new List<string>();
        string[] secondaryPostablePages =
        [
            "SalesAdvancedPage.razor",
            "PurchasesAdvancedPage.razor",
            "MfgPage.razor",
            "WmsPage.razor",
            "ServicePage.razor",
            "AssetsPage.razor"
        ];

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var name = Path.GetFileName(file);
            if (!secondaryPostablePages.Contains(name, StringComparer.OrdinalIgnoreCase))
                continue;

            var text = File.ReadAllText(file);
            if (!text.Contains("<PostedDocShell", StringComparison.Ordinal))
                warnings.Add($"{Rel(file)} handles postable operational records but does not yet link to a dedicated <PostedDocShell> read-only view");
        }

        ReportWarnings(nameof(Warn_PostedDocTemplate_SecondaryPostablePagesNotYetOnPostedDocShell), warnings);
    }
}
