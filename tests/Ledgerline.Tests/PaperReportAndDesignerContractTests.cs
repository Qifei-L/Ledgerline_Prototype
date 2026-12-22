using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Goal-Driven Contract &amp; TDD Tests for Template #6:
///   1. Report Frame (&lt;ReportPaperShell&gt; — BC Teal/Cool Grey ActionBar + compact filter bar + Print/Export)
///   2. Formal Paper Renderer (&lt;PaperReportRenderer&gt; — Big-4/Xero .ll-rep-sheet driven by read-only PaperReportDocument JSON)
///   3. Structured Report Designer (CustomReportsPage — Row/Column definitions + JSON import/export + live Paper Preview)
///
/// Two tiers (matching UiConformanceTests &amp; CardAndLookupContractTests):
///   - [Trait("Severity", "Fail")] : Protects locked .ll-rep-sheet paper CSS, @media print rules, and
///                                   site-wide anti-footgun guards on &lt;ReportPaperShell&gt;/&lt;PaperReportRenderer&gt;.
///   - [Trait("Severity", "Warn")] : Goal-driven TDD burndown for Step 1 (Shell + Renderer + JSON Schema),
///                                   Step 1.5 (Built-in GL &amp; Subledger Reports migration), and
///                                   Step 2 (Structured Row/Column Designer + Live Paper Preview).
///                                   Set UI_CONFORMANCE_STRICT=1 to fail on any pending goal.
///
/// Run scoreboard:
///   dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "FullyQualifiedName~PaperReportAndDesignerContractTests" --logger "console;verbosity=detailed"
/// </summary>
public sealed class PaperReportAndDesignerContractTests
{
    private readonly ITestOutputHelper _output;

    public PaperReportAndDesignerContractTests(ITestOutputHelper output) => _output = output;

    private static bool StrictMode =>
        string.Equals(Environment.GetEnvironmentVariable("UI_CONFORMANCE_STRICT"), "1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable("UI_CONFORMANCE_STRICT"), "true", StringComparison.OrdinalIgnoreCase);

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
    private static string ModulesRoot => Path.Combine(FindRepoRoot(), "src", "Ledgerline.Modules");

    private static string ReadWeb(string relPath) => File.ReadAllText(Path.Combine(WebRoot, relPath));

    private static bool WebFileExists(string relPath) => File.Exists(Path.Combine(WebRoot, relPath));

    private static IEnumerable<string> EnumerateFeatureRazorPages() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private void ReportGoalChecklist(string goalTitle, List<string> doneItems, List<string> pendingItems)
    {
        var total = doneItems.Count + pendingItems.Count;
        _output.WriteLine($"=== {goalTitle}: {doneItems.Count}/{total} DONE ===");
        foreach (var d in doneItems)
            _output.WriteLine($"  [DONE]    {d}");
        foreach (var p in pendingItems)
            _output.WriteLine($"  [PENDING] {p}");

        if (pendingItems.Count > 0 && StrictMode)
        {
            Assert.Fail($"[STRICT REPORT TDD GATE] {goalTitle} still has {pendingItems.Count}/{total} pending item(s):\n"
                + string.Join("\n", pendingItems));
        }
    }

    // =========================================================================
    // PART A — HARD CONTRACT GATES (Severity = Fail)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PaperReportCss")]
    public void Fail_PaperReportCss_FormalBig4SheetAndPrintTokensMustRemainIntact()
    {
        var appCss = ReadWeb(Path.Combine("wwwroot", "app.css"));

        // 1. Formal white paper sheet container & typography
        Assert.Contains(".ll-rep-sheet {", appCss, StringComparison.Ordinal);
        Assert.Contains(".ll-rep-header {", appCss, StringComparison.Ordinal);
        Assert.Contains(".ll-rep-title {", appCss, StringComparison.Ordinal);
        Assert.Contains(".ll-rep-company {", appCss, StringComparison.Ordinal);
        Assert.Contains(".ll-rep-meta {", appCss, StringComparison.Ordinal);

        // 2. Formal accounting table, collapsible sections, drill-down & tabular mono numbers
        Assert.Contains(".ll-rep-table {", appCss, StringComparison.Ordinal);
        Assert.Contains("tr.sec-title td", appCss, StringComparison.Ordinal);
        Assert.Contains("tr.sec-sub td", appCss, StringComparison.Ordinal);
        Assert.Contains(".ll-rep-drill", appCss, StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric: tabular-nums", appCss, StringComparison.Ordinal);

        // 3. Classic accounting double underline on Grand Total
        Assert.Contains("tfoot tr.grand td", appCss, StringComparison.Ordinal);
        Assert.Contains("border-bottom: 4px double var(--ll-text)", appCss, StringComparison.Ordinal);

        // 4. Audit footer & clean @media print strip-chrome rules
        Assert.Contains(".ll-rep-footer {", appCss, StringComparison.Ordinal);
        Assert.Contains("@media print", appCss, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PaperReportShell")]
    public void Fail_SiteWide_AnyPageUsingReportPaperShellMustAvoidLegacyFilterBox()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("<ReportPaperShell", StringComparison.Ordinal))
                continue;

            var rel = Path.GetRelativePath(WebRoot, file);
            if (!text.Contains("Title=", StringComparison.Ordinal))
                violations.Add($"{rel} <ReportPaperShell> missing required parameter Title=");
            if (text.Contains("ll-w1-filterbar", StringComparison.Ordinal))
                violations.Add($"{rel} uses <ReportPaperShell> but still renders legacy bulky 'll-w1-filterbar' box");
        }

        Assert.True(violations.Count == 0,
            $"ReportPaperShell contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PaperReportRenderer")]
    public void Fail_SiteWide_AnyPageUsingPaperReportRendererMustBindReadOnlyDocument()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("<PaperReportRenderer", StringComparison.Ordinal))
                continue;

            var rel = Path.GetRelativePath(WebRoot, file);
            if (!text.Contains("Document=", StringComparison.Ordinal))
                violations.Add($"{rel} <PaperReportRenderer> missing required Document= parameter");
        }

        Assert.True(violations.Count == 0,
            $"PaperReportRenderer contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    // =========================================================================
    // PART B — GOAL-DRIVEN TDD CHECKLISTS (Severity = Warn -> Strict Fail)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ReportGoal1_FrameAndRenderer")]
    public void Warn_Goal1_ReportPaperShell_ReadOnlyJsonSchema_AndPaperRenderer()
    {
        var done = new List<string>();
        var pending = new List<string>();

        // 1. ReportPaperShell.razor (modern BC Teal/Cool Grey frame: ActionBar + compact Filter bar + Print/PDF + Export)
        var shellRel = Path.Combine("Shared", "ReportPaperShell.razor");
        if (WebFileExists(shellRel))
        {
            var shell = ReadWeb(shellRel);
            var hasFrame = shell.Contains("<ActionBar", StringComparison.Ordinal)
                && shell.Contains("ll-no-print", StringComparison.Ordinal)
                && shell.Contains("window.print()", StringComparison.Ordinal)
                && !shell.Contains("ll-w1-filterbar", StringComparison.Ordinal);

            if (hasFrame)
                done.Add("Shared/ReportPaperShell.razor (ActionBar + compact filter/chips bar + Print/PDF, zero legacy filterbar)");
            else
                pending.Add("Shared/ReportPaperShell.razor exists but missing ActionBar / compact bar / window.print() contract");
        }
        else
        {
            pending.Add("Create Shared/ReportPaperShell.razor (modern frame wrapping paper reports with compact Filter popover/chips + Print/PDF + Export)");
        }

        // 2. Unified Read-Only PaperReportDocument JSON Schema in Modules/Reporting
        var reportingCs = Directory.EnumerateFiles(Path.Combine(ModulesRoot, "Reporting"), "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path: f, Text: File.ReadAllText(f)))
            .ToList();
        var schemaFile = reportingCs.FirstOrDefault(x => x.Text.Contains("record PaperReportDocument", StringComparison.Ordinal)
            || x.Text.Contains("class PaperReportDocument", StringComparison.Ordinal));

        if (schemaFile.Path != null)
        {
            var t = schemaFile.Text;
            var hasSchemaFields = t.Contains("Columns", StringComparison.Ordinal)
                && t.Contains("Rows", StringComparison.Ordinal)
                && t.Contains("PaperReportRowKind", StringComparison.Ordinal)
                && t.Contains("GrandTotal", StringComparison.Ordinal);

            if (hasSchemaFields)
                done.Add($"Unified read-only JSON schema PaperReportDocument [{Path.GetRelativePath(ModulesRoot, schemaFile.Path)}]");
            else
                pending.Add("PaperReportDocument found but missing Columns / Rows / PaperReportRowKind (Heading, Account, Subtotal, GrandTotal, Blank)");
        }
        else
        {
            pending.Add("Define unified read-only PaperReportDocument JSON schema in Ledgerline.Modules/Reporting/ (Title, CompanyName, PeriodLabel, Currency, MetaItems, Columns, Rows[Kind/Indent/DrillHref/Cells], FooterLeft/Right)");
        }

        // 3. PaperReportRenderer.razor (renders any PaperReportDocument into classic .ll-rep-sheet Big-4 paper layout)
        var rendererRel = Path.Combine("Shared", "PaperReportRenderer.razor");
        if (WebFileExists(rendererRel))
        {
            var r = ReadWeb(rendererRel);
            var hasPaper = r.Contains("ll-rep-sheet", StringComparison.Ordinal)
                && r.Contains("ll-rep-header", StringComparison.Ordinal)
                && r.Contains("ll-rep-table", StringComparison.Ordinal)
                && r.Contains("grand", StringComparison.Ordinal)
                && r.Contains("ll-rep-footer", StringComparison.Ordinal);

            if (hasPaper)
                done.Add("Shared/PaperReportRenderer.razor (renders PaperReportDocument JSON into classic .ll-rep-sheet Big-4 paper format)");
            else
                pending.Add("Shared/PaperReportRenderer.razor exists but missing .ll-rep-sheet / header / table / grand total / footer markup");
        }
        else
        {
            pending.Add("Create Shared/PaperReportRenderer.razor (pure read-only renderer converting PaperReportDocument into .ll-rep-sheet paper layout with double-underline totals & drill-down)");
        }

        ReportGoalChecklist("Goal 1 — Report Frame + Read-Only JSON Schema + Paper Renderer (3)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ReportGoal2_BuiltInAdoption")]
    public void Warn_Goal2_BuiltInGlAndSubledgerReports_MustAdoptReportPaperShellAndRenderer()
    {
        var done = new List<string>();
        var pending = new List<string>();

        (string Name, string RelPath)[] reportPages =
        [
            ("G/L Core Financial Reports (TB, IS, BS, CF, Detail, Dimension)", Path.Combine("Features", "Gl", "GlReportsPage.razor")),
            ("Subledger & Tax Reports (AR/AP Aging, Bank, VAT, Assets, Inventory, WHT)", Path.Combine("Features", "Reporting", "SubledgerReportsPage.razor")),
        ];

        foreach (var (name, rel) in reportPages)
        {
            var text = ReadWeb(rel);
            var migrated = text.Contains("<ReportPaperShell", StringComparison.Ordinal)
                && text.Contains("<PaperReportRenderer", StringComparison.Ordinal)
                && !text.Contains("ll-w1-filterbar", StringComparison.Ordinal);

            if (migrated)
                done.Add($"{name} [{rel}]");
            else
                pending.Add($"{name} [{rel}] -> migrate to <ReportPaperShell> + <PaperReportRenderer>");
        }

        ReportGoalChecklist("Goal 2 — Built-In Reports Unified on Paper Shell (2)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "ReportGoal3_StructuredDesigner")]
    public void Warn_Goal3_StructuredReportDesigner_WithJsonAndLivePaperPreview()
    {
        var done = new List<string>();
        var pending = new List<string>();

        var designerRel = Path.Combine("Features", "Reporting", "CustomReportsPage.razor");
        var text = WebFileExists(designerRel) ? ReadWeb(designerRel) : string.Empty;

        // 1. Routable Designer Page implemented (currently 0-byte stub)
        if (Regex.IsMatch(text, @"@page\s+""[^""]+"""))
            done.Add("Features/Reporting/CustomReportsPage.razor has @page route and implementation");
        else
            pending.Add("Implement Features/Reporting/CustomReportsPage.razor with @page route (currently empty stub) and register in PageArchitecture gate");

        // 2. Structured Row & Column Definition editor (not free-form canvas)
        var hasRowColEditor = text.Contains("RowType", StringComparison.Ordinal)
            && text.Contains("Totaling", StringComparison.Ordinal)
            && (text.Contains("ColType", StringComparison.Ordinal) || text.Contains("Columns", StringComparison.Ordinal));
        if (hasRowColEditor)
            done.Add("Structured Row & Column Definition editor (RowType, Totaling/Formula, Columns)");
        else
            pending.Add("Add structured Row Definition (Heading/Posting/Totaling/Formula/Blank, Indent, Bold, InvertSign) & Column Definition editor");

        // 3. JSON Definition Import / Export (supports user & AI authoring)
        var hasJsonSupport = text.Contains("JsonSerializer", StringComparison.Ordinal)
            || text.Contains("ExportJson", StringComparison.Ordinal)
            || text.Contains("ImportJson", StringComparison.Ordinal);
        if (hasJsonSupport)
            done.Add("Report Definition JSON import/export support");
        else
            pending.Add("Add Report Definition JSON import/export so definitions can be versioned or authored by AI");

        // 4. Live Read-Only Paper Preview inside ReportPaperShell + PaperReportRenderer
        var hasLivePreview = text.Contains("<ReportPaperShell", StringComparison.Ordinal)
            && text.Contains("<PaperReportRenderer", StringComparison.Ordinal);
        if (hasLivePreview)
            done.Add("Live Paper Preview rendered inside <ReportPaperShell> + <PaperReportRenderer>");
        else
            pending.Add("Wire Designer output directly into <ReportPaperShell> + <PaperReportRenderer> for WYSIWYG paper preview & Print/PDF");

        // 5. Backend Designer -> PaperReportDocument evaluation bridge
        var reportingCs = Directory.EnumerateFiles(Path.Combine(ModulesRoot, "Reporting"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(ModulesRoot, "Gl"), "*.cs", SearchOption.AllDirectories))
            .Select(File.ReadAllText)
            .ToList();
        var hasBackendBridge = reportingCs.Any(t =>
            t.Contains("PaperReportDocument", StringComparison.Ordinal)
            && (t.Contains("FinReportDefinition", StringComparison.Ordinal) || t.Contains("ReportDefinitionDto", StringComparison.Ordinal)));

        if (hasBackendBridge)
            done.Add("Backend evaluator converts Designer Definition -> read-only PaperReportDocument JSON");
        else
            pending.Add("Add backend evaluator bridging Report Definition (Row/Column JSON) -> read-only PaperReportDocument output");

        ReportGoalChecklist("Goal 3 — Structured Report Designer + Live Paper Preview (5)", done, pending);
    }
}
