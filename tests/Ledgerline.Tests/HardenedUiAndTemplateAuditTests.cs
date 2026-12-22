using System.Text.Json;
using System.Text.RegularExpressions;
using Ledgerline.Modules.Reporting;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Standalone hardened audit test suite created during the Passing-Test Quality Audit
/// (UI, Templates, Design Tokens &amp; Browser E2E).
///
/// Purpose:
///   - Exposes every fake-green [Trait("Severity", "Warn")] burndown test that silently passed
///     at 0% or partial completion without UI_CONFORMANCE_STRICT=1.
///   - Eliminates vacuous passes (e.g. 0 matched usages of ReportPaperShell / PaperReportRenderer).
///   - Strips Razor/HTML comments before static regex audits so comments cannot cause false hits.
///   - Hardens shallow Browser E2E and live PostgreSQL filter assertions to verify real behavior,
///     actual data rendering, Read-Only input enforcement, and dialog/filter interactions.
/// </summary>
[Collection("Postgres")]
public sealed class HardenedUiAndTemplateAuditTests : IClassFixture<LiveBrowserFixture>
{
    private readonly LiveBrowserFixture _fx;
    private readonly ITestOutputHelper _output;

    public HardenedUiAndTemplateAuditTests(LiveBrowserFixture fx, ITestOutputHelper output)
    {
        _fx = fx;
        _output = output;
    }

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
    private static string ReadModules(string relPath) => File.ReadAllText(Path.Combine(ModulesRoot, relPath));
    private static bool WebFileExists(string relPath) => File.Exists(Path.Combine(WebRoot, relPath));

    private static IEnumerable<string> EnumerateFeatureRazorPages() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateWebRazorFiles() =>
        Directory.EnumerateFiles(WebRoot, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(p => p, StringComparer.Ordinal);

    private static string RelWeb(string fullPath) => Path.GetRelativePath(WebRoot, fullPath);

    private static string StripRazorAndHtmlComments(string input)
    {
        var noRazor = Regex.Replace(input, @"@\*[\s\S]*?\*@", string.Empty, RegexOptions.CultureInvariant);
        return Regex.Replace(noRazor, @"<!--[\s\S]*?-->", string.Empty, RegexOptions.CultureInvariant);
    }

    private void AssertZeroPending(string sectionName, List<string> doneItems, List<string> pendingItems)
    {
        var total = doneItems.Count + pendingItems.Count;
        _output.WriteLine($"=== {sectionName}: {doneItems.Count}/{total} DONE ===");
        foreach (var d in doneItems)
            _output.WriteLine($"  [DONE]    {d}");
        foreach (var p in pendingItems)
            _output.WriteLine($"  [PENDING] {p}");

        Assert.True(pendingItems.Count == 0,
            $"[AUDIT FAIL] {sectionName} has {pendingItems.Count}/{total} incomplete item(s):\n"
            + string.Join("\n", pendingItems));
    }

    private static string ResolveConnectionString()
    {
        var raw = Environment.GetEnvironmentVariable("DATABASE_URL")
                  ?? "postgresql://postgres@127.0.0.1:5439/ledgerline_wave1";
        if (raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(raw);
            var userInfo = uri.UserInfo.Split(':', 2);
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port > 0 ? uri.Port : 5432,
                Database = uri.AbsolutePath.TrimStart('/'),
                Username = Uri.UnescapeDataString(userInfo[0]),
            };
            if (userInfo.Length > 1)
                builder.Password = Uri.UnescapeDataString(userInfo[1]);
            return builder.ConnectionString;
        }
        return raw;
    }

    private static async Task<(NpgsqlConnection Conn, string BookSchema)> OpenBookConnectionAsync()
    {
        var conn = new NpgsqlConnection(ResolveConnectionString());
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT schema_name FROM information_schema.schemata WHERE schema_name LIKE 'book_%' ORDER BY schema_name LIMIT 1",
            conn);
        var schema = (await cmd.ExecuteScalarAsync())?.ToString();
        Assert.False(string.IsNullOrWhiteSpace(schema),
            "Live PostgreSQL audit test requires at least one provisioned 'book_*' schema.");

        await using var setPath = new NpgsqlCommand($"SET search_path TO \"{schema}\", public", conn);
        await setPath.ExecuteNonQueryAsync();
        return (conn, schema!);
    }

    // =========================================================================
    // 1. CARD & LOOKUP (formerly fake-green Warn in CardAndLookupContractTests)
    // =========================================================================

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "MasterCardMigration")]
    public void Audit_Tier1CoreMasterDataCards_All6MustUseMasterCardShell()
    {
        (string Name, string Entity, string FileHint)[] tier1Cards =
        [
            ("G/L Account Card",   "GlAccount",   "GlAccountCard"),
            ("Customer Card",      "Customer",    "CustomerCard"),
            ("Vendor Card",        "Vendor",      "VendorCard"),
            ("Bank Account Card",  "BankAccount", "BankAccountCard"),
            ("Item Card",          "Item",        "ItemCard"),
            ("Fixed Asset Card",   "FixedAsset",  "FixedAssetCard"),
        ];

        var allPages = EnumerateFeatureRazorPages().ToList();
        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (name, entity, hint) in tier1Cards)
        {
            var match = allPages.FirstOrDefault(f =>
                Path.GetFileName(f).Contains(hint, StringComparison.OrdinalIgnoreCase)
                && StripRazorAndHtmlComments(File.ReadAllText(f)).Contains("<MasterCardShell", StringComparison.Ordinal));

            if (match != null)
                done.Add($"{name} ({entity}) [{RelWeb(match)}]");
            else
                pending.Add($"{name} ({entity}) -> create *{hint}Page.razor on <MasterCardShell>");
        }

        AssertZeroPending("Tier-1 Core Financial Master Data Cards (6)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "MasterCardMigration")]
    public void Audit_Tier2OperationalAndTier3SingletonCards_All9MustUseMasterCardShell()
    {
        (string Name, string Entity, string FileHint)[] tier2And3Cards =
        [
            ("Project Card",           "Project",          "ProjectCard"),
            ("Resource Card",          "Resource",         "ResourceCard"),
            ("Service Item Card",      "ServiceItem",      "ServiceItemCard"),
            ("Service Contract Card",  "ServiceContract",  "ServiceContractCard"),
            ("Work Center Card",       "WorkCenter",       "WorkCenterCard"),
            ("Production BOM Card",    "ProductionBom",    "ProductionBomCard"),
            ("Company Information",    "CompanyInfo",      "CompanyInfoCard"),
            ("Tax Type / Filing Card", "TaxType",          "TaxTypeCard"),
            ("G/L & Module Setup",     "GlSetup",          "GlSetupPage"),
        ];

        var allPages = EnumerateFeatureRazorPages().ToList();
        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (name, entity, hint) in tier2And3Cards)
        {
            var match = allPages.FirstOrDefault(f =>
                Path.GetFileName(f).Contains(hint, StringComparison.OrdinalIgnoreCase)
                && StripRazorAndHtmlComments(File.ReadAllText(f)).Contains("<MasterCardShell", StringComparison.Ordinal));

            if (match != null)
                done.Add($"{name} ({entity}) [{RelWeb(match)}]");
            else
                pending.Add($"{name} ({entity}) -> migrate to <MasterCardShell>");
        }

        AssertZeroPending("Tier-2 Operational & Tier-3 Singleton Cards (9)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LookupDialogMigration")]
    public void Audit_LightweightLookupCodeTables_All13MustUseLookupDialogShell()
    {
        (string Name, string Entity, string DialogHint)[] lookupTables =
        [
            ("Currencies",               "Currency",              "CurrencyDialog"),
            ("Exchange Rates",           "ExchangeRate",          "ExchangeRateDialog"),
            ("Dimensions & Values",      "Dimension",             "DimensionDialog"),
            ("Units of Measure",         "UnitOfMeasure",         "UomDialog"),
            ("Payment Terms",            "PaymentTerms",          "PaymentTermsDialog"),
            ("Payment Methods",          "PaymentMethod",         "PaymentMethodDialog"),
            ("No. Series",               "NoSeries",              "NoSeriesDialog"),
            ("Item Categories",          "ItemCategory",          "ItemCategoryDialog"),
            ("Bins / Locations",         "Bin",                   "BinDialog"),
            ("Shipment Methods",         "ShipmentMethod",        "ShipmentMethodDialog"),
            ("Return Reasons",           "ReturnReason",          "ReturnReasonDialog"),
            ("Salespeople / Purchasers", "SalespersonPurchaser",  "SalespersonDialog"),
            ("Posting Groups",           "PostingGroup",          "PostingGroupDialog"),
        ];

        var allPages = EnumerateFeatureRazorPages().ToList();
        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (name, entity, hint) in lookupTables)
        {
            var match = allPages.FirstOrDefault(f =>
                Path.GetFileName(f).Contains(hint, StringComparison.OrdinalIgnoreCase)
                && StripRazorAndHtmlComments(File.ReadAllText(f)).Contains("<LookupDialogShell", StringComparison.Ordinal));

            if (match != null)
                done.Add($"{name} ({entity}) [{RelWeb(match)}]");
            else
                pending.Add($"{name} ({entity}) -> create {hint}.razor on <LookupDialogShell>");
        }

        AssertZeroPending("Lightweight Code / Dictionary Lookup Modals (13)", done, pending);
    }

    // =========================================================================
    // 2. PAPER REPORT & DESIGNER (vacuous Fail + fake-green Warn)
    // =========================================================================

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PaperReportShell")]
    public void Audit_ReportPaperShell_MustBeAdoptedWithoutLegacyFilterBox()
    {
        var violations = new List<string>();
        var matchedCount = 0;
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = StripRazorAndHtmlComments(File.ReadAllText(file));
            if (!text.Contains("<ReportPaperShell", StringComparison.Ordinal))
                continue;

            matchedCount++;
            var rel = RelWeb(file);
            if (!text.Contains("Title=", StringComparison.Ordinal))
                violations.Add($"{rel} <ReportPaperShell> missing required parameter Title=");
            if (text.Contains("ll-w1-filterbar", StringComparison.Ordinal))
                violations.Add($"{rel} uses <ReportPaperShell> but still renders legacy 'll-w1-filterbar'");
        }

        Assert.True(matchedCount > 0,
            "Vacuous pass blocked: 0 feature pages currently use <ReportPaperShell>.");
        Assert.True(violations.Count == 0,
            $"ReportPaperShell contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PaperReportRenderer")]
    public void Audit_PaperReportRenderer_MustBeAdoptedWithDocumentBinding()
    {
        var violations = new List<string>();
        var matchedCount = 0;
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = StripRazorAndHtmlComments(File.ReadAllText(file));
            if (!text.Contains("<PaperReportRenderer", StringComparison.Ordinal))
                continue;

            matchedCount++;
            var rel = RelWeb(file);
            if (!text.Contains("Document=", StringComparison.Ordinal))
                violations.Add($"{rel} <PaperReportRenderer> missing required Document= parameter");
        }

        Assert.True(matchedCount > 0,
            "Vacuous pass blocked: 0 feature pages currently use <PaperReportRenderer>.");
        Assert.True(violations.Count == 0,
            $"PaperReportRenderer contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ReportGoal1_FrameAndRenderer")]
    public void Audit_PaperReportGoal1_ShellJsonSchemaAndRendererMustExist()
    {
        var done = new List<string>();
        var pending = new List<string>();

        var shellRel = Path.Combine("Shared", "ReportPaperShell.razor");
        if (WebFileExists(shellRel))
        {
            var shell = StripRazorAndHtmlComments(ReadWeb(shellRel));
            var hasFrame = shell.Contains("<ActionBar", StringComparison.Ordinal)
                && shell.Contains("ll-no-print", StringComparison.Ordinal)
                && shell.Contains("window.print()", StringComparison.Ordinal)
                && !shell.Contains("ll-w1-filterbar", StringComparison.Ordinal);
            if (hasFrame)
                done.Add("Shared/ReportPaperShell.razor");
            else
                pending.Add("Shared/ReportPaperShell.razor missing ActionBar / ll-no-print / window.print() contract");
        }
        else
        {
            pending.Add("Missing Shared/ReportPaperShell.razor");
        }

        var reportingCs = Directory.EnumerateFiles(Path.Combine(ModulesRoot, "Reporting"), "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path: f, Text: File.ReadAllText(f)))
            .ToList();
        var schemaFile = reportingCs.FirstOrDefault(x =>
            x.Text.Contains("record PaperReportDocument", StringComparison.Ordinal)
            || x.Text.Contains("class PaperReportDocument", StringComparison.Ordinal));
        if (schemaFile.Path != null)
        {
            var t = schemaFile.Text;
            if (t.Contains("Columns", StringComparison.Ordinal)
                && t.Contains("Rows", StringComparison.Ordinal)
                && t.Contains("PaperReportRowKind", StringComparison.Ordinal)
                && t.Contains("GrandTotal", StringComparison.Ordinal))
                done.Add($"PaperReportDocument [{Path.GetRelativePath(ModulesRoot, schemaFile.Path)}]");
            else
                pending.Add("PaperReportDocument missing Columns / Rows / PaperReportRowKind / GrandTotal");
        }
        else
        {
            pending.Add("Missing PaperReportDocument schema in Ledgerline.Modules/Reporting/");
        }

        var rendererRel = Path.Combine("Shared", "PaperReportRenderer.razor");
        if (WebFileExists(rendererRel))
        {
            var r = StripRazorAndHtmlComments(ReadWeb(rendererRel));
            if (r.Contains("ll-rep-sheet", StringComparison.Ordinal)
                && r.Contains("ll-rep-header", StringComparison.Ordinal)
                && r.Contains("ll-rep-table", StringComparison.Ordinal)
                && r.Contains("grand", StringComparison.Ordinal)
                && r.Contains("ll-rep-footer", StringComparison.Ordinal))
                done.Add("Shared/PaperReportRenderer.razor");
            else
                pending.Add("Shared/PaperReportRenderer.razor missing .ll-rep-sheet / header / table / grand / footer");
        }
        else
        {
            pending.Add("Missing Shared/PaperReportRenderer.razor");
        }

        AssertZeroPending("Goal 1 — Report Frame + JSON Schema + Paper Renderer (3)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ReportGoal2_BuiltInAdoption")]
    public void Audit_PaperReportGoal2_BuiltInGlAndSubledgerReportsMustAdoptShell()
    {
        var done = new List<string>();
        var pending = new List<string>();

        (string Name, string RelPath)[] reportPages =
        [
            ("G/L Core Financial Reports", Path.Combine("Features", "Gl", "GlReportsPage.razor")),
            ("Subledger & Tax Reports", Path.Combine("Features", "Reporting", "SubledgerReportsPage.razor")),
        ];

        foreach (var (name, rel) in reportPages)
        {
            var text = StripRazorAndHtmlComments(ReadWeb(rel));
            if (text.Contains("<ReportPaperShell", StringComparison.Ordinal)
                && text.Contains("<PaperReportRenderer", StringComparison.Ordinal)
                && !text.Contains("ll-w1-filterbar", StringComparison.Ordinal))
                done.Add($"{name} [{rel}]");
            else
                pending.Add($"{name} [{rel}] -> migrate to <ReportPaperShell> + <PaperReportRenderer>");
        }

        AssertZeroPending("Goal 2 — Built-In Reports Unified on Paper Shell (2)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ReportGoal3_StructuredDesigner")]
    public void Audit_PaperReportGoal3_CustomReportsDesignerMustBeImplemented()
    {
        var done = new List<string>();
        var pending = new List<string>();

        var designerRel = Path.Combine("Features", "Reporting", "CustomReportsPage.razor");
        var text = WebFileExists(designerRel) ? StripRazorAndHtmlComments(ReadWeb(designerRel)) : string.Empty;

        if (Regex.IsMatch(text, @"@page\s+""[^""]+""", RegexOptions.CultureInvariant))
            done.Add("CustomReportsPage.razor has @page route");
        else
            pending.Add("CustomReportsPage.razor missing @page route / implementation (0-byte stub)");

        if (text.Contains("RowType", StringComparison.Ordinal)
            && text.Contains("Totaling", StringComparison.Ordinal)
            && (text.Contains("ColType", StringComparison.Ordinal) || text.Contains("Columns", StringComparison.Ordinal)))
            done.Add("Structured Row & Column Definition editor");
        else
            pending.Add("Missing structured RowType / Totaling / Columns editor");

        if (text.Contains("JsonSerializer", StringComparison.Ordinal)
            || text.Contains("ExportJson", StringComparison.Ordinal)
            || text.Contains("ImportJson", StringComparison.Ordinal))
            done.Add("Report Definition JSON import/export");
        else
            pending.Add("Missing JSON import/export support");

        if (text.Contains("<ReportPaperShell", StringComparison.Ordinal)
            && text.Contains("<PaperReportRenderer", StringComparison.Ordinal))
            done.Add("Live Paper Preview inside <ReportPaperShell> + <PaperReportRenderer>");
        else
            pending.Add("Missing live preview wiring to <ReportPaperShell> + <PaperReportRenderer>");

        var hasBackendBridge = Directory.EnumerateFiles(Path.Combine(ModulesRoot, "Reporting"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(ModulesRoot, "Gl"), "*.cs", SearchOption.AllDirectories))
            .Select(File.ReadAllText)
            .Any(t => t.Contains("PaperReportDocument", StringComparison.Ordinal)
                && (t.Contains("FinReportDefinition", StringComparison.Ordinal) || t.Contains("ReportDefinitionDto", StringComparison.Ordinal)));
        if (hasBackendBridge)
            done.Add("Backend Definition -> PaperReportDocument evaluator");
        else
            pending.Add("Missing backend evaluator bridging Report Definition -> PaperReportDocument");

        AssertZeroPending("Goal 3 — Structured Report Designer + Live Paper Preview (5)", done, pending);
    }

    // =========================================================================
    // 3. DESIGN TOKENS (comment-stripped strict Fail instead of fake-green Warn)
    // =========================================================================

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Audit_DesignTokens_NoUnauthorizedHardcodedHexColorsInRazorMarkup()
    {
        var approvedHex = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "#00858A", "#00676B", "#E6F3F4", "#B4DBDD", "#F6FBFB",
            "#FFFFFF", "#FAFAFA", "#FAFAF9", "#F6F7F8", "#F5F5F4", "#F0EFED",
            "#E7E5E4", "#E1DFDD", "#D6D3D1", "#D3D6DA", "#A8A29E",
            "#78716C", "#67707D", "#525C6B", "#44403C", "#212121", "#1C1917", "#000000",
            "#15803D", "#F0FDF4", "#BBF7D0",
            "#B91C1C", "#DC2626", "#FEF2F2", "#FECACA",
            "#B45309", "#FFFBEB", "#FDE68A"
        };

        var hexRx = new Regex(@"#(?:[0-9a-fA-F]{6})\b", RegexOptions.CultureInvariant);
        var violations = new List<string>();

        foreach (var file in EnumerateWebRazorFiles())
        {
            var text = StripRazorAndHtmlComments(File.ReadAllText(file));
            var bad = hexRx.Matches(text)
                .Select(m => m.Value.ToUpperInvariant())
                .Where(h => !approvedHex.Contains(h))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(h => h)
                .ToList();

            if (bad.Count > 0)
                violations.Add($"{RelWeb(file)}: {string.Join(", ", bad)}");
        }

        Assert.True(violations.Count == 0,
            $"Unauthorized hardcoded hex colors in Razor markup ({violations.Count} file(s)):\n"
            + string.Join("\n", violations.Take(40)));
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Audit_DesignTokens_InlineFontSizesMustRespectScaleInRazorMarkup()
    {
        var allowedPx = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "11px", "11.5px", "12px", "12.5px", "13px", "14px", "15px", "16px", "18px", "20px", "22px"
        };

        var fsRx = new Regex(@"font-size\s*:\s*([0-9]+(?:\.[0-9]+)?px)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var violations = new List<string>();

        foreach (var file in EnumerateWebRazorFiles())
        {
            var text = StripRazorAndHtmlComments(File.ReadAllText(file));
            var offScale = fsRx.Matches(text)
                .Select(m => m.Groups[1].Value.ToLowerInvariant())
                .Where(px => !allowedPx.Contains(px))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(px => px)
                .ToList();

            if (offScale.Count > 0)
                violations.Add($"{RelWeb(file)}: {string.Join(", ", offScale)}");
        }

        Assert.True(violations.Count == 0,
            $"Off-scale inline font-size values in Razor markup ({violations.Count} file(s)):\n"
            + string.Join("\n", violations.Take(40)));
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Audit_DesignTokens_NoHardcodedFontFamilyInRazorMarkup()
    {
        var ffRx = new Regex(@"font-family\s*:\s*(?!var\(--ll-font-|inherit\b|@\()([^;""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var violations = new List<string>();

        foreach (var file in EnumerateWebRazorFiles())
        {
            var text = StripRazorAndHtmlComments(File.ReadAllText(file));
            var matches = ffRx.Matches(text)
                .Select(m => m.Groups[1].Value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (matches.Count > 0)
                violations.Add($"{RelWeb(file)}: {string.Join(" | ", matches)}");
        }

        Assert.True(violations.Count == 0,
            $"Hardcoded font-family literals in Razor markup ({violations.Count} file(s)):\n"
            + string.Join("\n", violations.Take(40)));
    }

    // =========================================================================
    // 4. UNIFIED LIST & DOCUMENT (fake-green Warn + comment-stripped binding guard)
    // =========================================================================

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedList")]
    public void Audit_SqlFilterPopover_MustBeAdoptedWithValidBindings()
    {
        var tagRx = new Regex(@"<SqlFilterPopover\b[\s\S]*?/>", RegexOptions.CultureInvariant);
        var literalGroupByRx = new Regex(@"\bGroupByField\s*=\s*""(?!@)[^""]+""", RegexOptions.CultureInvariant);

        var matchedTags = 0;
        var violations = new List<string>();

        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = StripRazorAndHtmlComments(File.ReadAllText(file));
            foreach (Match m in tagRx.Matches(text))
            {
                matchedTags++;
                var tag = m.Value;
                if (literalGroupByRx.IsMatch(tag))
                    violations.Add($"{RelWeb(file)} passes literal string to GroupByField (missing '@'): {literalGroupByRx.Match(tag).Value}");
                if (!tag.Contains("Schema=", StringComparison.Ordinal))
                    violations.Add($"{RelWeb(file)} <SqlFilterPopover> missing Schema=");
                if (!tag.Contains("AppliedRules=", StringComparison.Ordinal))
                    violations.Add($"{RelWeb(file)} <SqlFilterPopover> missing AppliedRules=");
                if (!tag.Contains("OnApply=", StringComparison.Ordinal))
                    violations.Add($"{RelWeb(file)} <SqlFilterPopover> missing OnApply=");
            }
        }

        Assert.True(matchedTags > 0, "Vacuous pass blocked: zero <SqlFilterPopover /> usages found in Features.");
        Assert.True(violations.Count == 0,
            $"SqlFilterPopover binding violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedMigration")]
    public void Audit_Tier1LedgerSqlDatasets_All10MustBeRegistered()
    {
        var engine = ReadModules(Path.Combine("Reporting", "SqlDatasetEngine.cs"));
        (string Code, string Entity)[] tier1 =
        [
            ("gl_entries",    "GlEntry"),
            ("gl_registers",  "GlRegister"),
            ("ar_ledger",     "CustLedgerEntry"),
            ("ap_ledger",     "VendLedgerEntry"),
            ("bank_ledger",   "BankLedgerEntry"),
            ("item_ledger",   "ItemLedgerEntry"),
            ("value_entries", "ItemValueEntry"),
            ("fa_ledger",     "FaLedgerEntry"),
            ("vat_entries",   "VatEntry"),
            ("wht_entries",   "WhtEntry"),
        ];

        var done = new List<string>();
        var pending = new List<string>();
        foreach (var (code, entity) in tier1)
        {
            if (engine.Contains($"Code: \"{code}\"", StringComparison.Ordinal))
                done.Add($"{code} ({entity})");
            else
                pending.Add($"{code} ({entity}) -> register DatasetSpec in SqlDatasetEngine.cs");
        }

        AssertZeroPending("Tier-1 Ledger SQL Datasets (10)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedMigration")]
    public void Audit_Tier1DocumentSqlDatasets_All4ContainersMustBeRegistered()
    {
        var engine = ReadModules(Path.Combine("Reporting", "SqlDatasetEngine.cs"));
        (string Code, string Entity)[] tier1 =
        [
            ("journal_vouchers",   "JournalVoucher"),
            ("sales_documents",    "SalesDocument"),
            ("purchase_documents", "PurchaseDocument"),
            ("bank_documents",     "BankDocument"),
        ];

        var done = new List<string>();
        var pending = new List<string>();
        foreach (var (code, entity) in tier1)
        {
            if (engine.Contains($"Code: \"{code}\"", StringComparison.Ordinal))
                done.Add($"{code} ({entity})");
            else
                pending.Add($"{code} ({entity}) -> register DatasetSpec in SqlDatasetEngine.cs");
        }

        AssertZeroPending("Tier-1 Document List SQL Datasets (4)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedMigration")]
    public void Audit_Tier1LedgerPages_All10MustUseUnifiedSqlFilterListTemplate()
    {
        (string Name, string DatasetCode, string RelPath)[] tier1LedgerPages =
        [
            ("G/L Entries",                 "gl_entries",    Path.Combine("Features", "Gl", "GlEntriesPage.razor")),
            ("G/L Registers",               "gl_registers",  Path.Combine("Features", "Gl", "GlEntriesPage.razor")),
            ("Customer Ledger Entries",     "ar_ledger",     Path.Combine("Features", "Trade", "SalesPage.razor")),
            ("Vendor Ledger Entries",       "ap_ledger",     Path.Combine("Features", "Trade", "PurchasesPage.razor")),
            ("Bank Account Ledger Entries", "bank_ledger",   Path.Combine("Features", "Finance", "BankPage.razor")),
            ("Item Ledger Entries",         "item_ledger",   Path.Combine("Features", "SupplyChain", "InventoryPage.razor")),
            ("Value Entries",               "value_entries", Path.Combine("Features", "SupplyChain", "InventoryPage.razor")),
            ("FA Ledger Entries",           "fa_ledger",     Path.Combine("Features", "Finance", "AssetsPage.razor")),
            ("VAT Entries",                 "vat_entries",   Path.Combine("Features", "Finance", "TaxPage.razor")),
            ("WHT Entries",                 "wht_entries",   Path.Combine("Features", "Finance", "TaxPage.razor")),
        ];

        var done = new List<string>();
        var pending = new List<string>();

        foreach (var group in tier1LedgerPages.GroupBy(x => x.RelPath))
        {
            var text = StripRazorAndHtmlComments(ReadWeb(group.Key));
            var popoverCount = Regex.Matches(text, @"<SqlFilterPopover\b", RegexOptions.CultureInvariant).Count;
            var hasFindEntries = text.Contains("FindEntriesDialog", StringComparison.Ordinal);

            var datasetBoundItems = group
                .Where(item => Regex.IsMatch(text, $@"QueryDatasetAsync\s*\([^;\n]*""{Regex.Escape(item.DatasetCode)}""", RegexOptions.CultureInvariant))
                .ToList();

            foreach (var (name, code, relPath) in group)
            {
                var hasExactDatasetCall = datasetBoundItems.Contains((name, code, relPath));
                var hasDedicatedPopover = popoverCount >= Math.Max(1, datasetBoundItems.Count);
                if (hasExactDatasetCall && hasDedicatedPopover && hasFindEntries)
                    done.Add($"{name} [{code}] ({relPath})");
                else
                {
                    var gaps = new List<string>();
                    if (!hasExactDatasetCall) gaps.Add($"QueryDatasetAsync(..., \"{code}\")");
                    if (!hasDedicatedPopover) gaps.Add($"<SqlFilterPopover> (found {popoverCount}, need >= {Math.Max(1, datasetBoundItems.Count)})");
                    if (!hasFindEntries) gaps.Add("FindEntriesDialog");
                    pending.Add($"{name} [{code}] ({relPath}) -> missing: {string.Join(", ", gaps)}");
                }
            }
        }

        AssertZeroPending("Tier-1 Ledger Pages on Unified List + SqlFilterPopover (10)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedMigration")]
    public void Audit_Tier1DocumentListPages_All6MustUseUnifiedSqlFilterListTemplate()
    {
        (string Name, string DatasetCode, string RelPath, string RequiredRoute)[] tier1DocLists =
        [
            ("Journal Vouchers List",   "journal_vouchers",   Path.Combine("Features", "Gl", "GlVouchersPage.razor"),               "/gl/vouchers"),
            ("Sales Documents List",    "sales_documents",    Path.Combine("Features", "Trade", "SalesDocumentsListPage.razor"),    "/sales/invoices"),
            ("Sales Quotes Route",      "sales_documents",    Path.Combine("Features", "Trade", "SalesDocumentsListPage.razor"),    "/sales/quotes"),
            ("Purchase Documents List", "purchase_documents", Path.Combine("Features", "Trade", "PurchaseDocumentsListPage.razor"), "/purchases/bills"),
            ("Purchase Quotes Route",   "purchase_documents", Path.Combine("Features", "Trade", "PurchaseDocumentsListPage.razor"), "/purchases/quotes"),
            ("Bank Documents List",     "bank_documents",     Path.Combine("Features", "Finance", "BankDocumentsListPage.razor"),   "/finance/bank/payments"),
        ];

        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (name, code, relPath, reqRoute) in tier1DocLists)
        {
            var text = StripRazorAndHtmlComments(ReadWeb(relPath));
            var hasPopover = text.Contains("<SqlFilterPopover", StringComparison.Ordinal);
            var hasDataset = Regex.IsMatch(text, $@"QueryDatasetAsync\s*\([^;\n]*""{Regex.Escape(code)}""", RegexOptions.CultureInvariant);
            var hasRoute = text.Contains($"@page \"{reqRoute}\"", StringComparison.Ordinal);

            if (hasPopover && hasDataset && hasRoute)
                done.Add($"{name} [{code}] ({relPath})");
            else
            {
                var gaps = new List<string>();
                if (!hasRoute) gaps.Add($"@page \"{reqRoute}\"");
                if (!hasPopover) gaps.Add("SqlFilterPopover");
                if (!hasDataset) gaps.Add($"QueryDatasetAsync(..., \"{code}\")");
                pending.Add($"{name} [{code}] ({relPath}) -> missing: {string.Join(", ", gaps)}");
            }
        }

        AssertZeroPending("Tier-1 Document List Pages & Quote Routes (6)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedMigration")]
    public void Audit_Tier2PostableDocuments_All11MustUsePostedDocShell()
    {
        (string DocName, string Entity, string RelPath, string DedicatedHint)[] tier2PostableDocs =
        [
            ("Sales Shipment",         "SalesShipment",       Path.Combine("Features", "Trade", "SalesPage.razor"),              "SalesShipment"),
            ("Sales Return Order",     "SalesReturnOrder",    Path.Combine("Features", "Trade", "SalesAdvancedPage.razor"),      "SalesReturn"),
            ("Finance Charge Memo",    "FinanceChargeMemo",   Path.Combine("Features", "Trade", "SalesAdvancedPage.razor"),      "FinanceCharge"),
            ("Purchase Receipt",       "PurchaseReceipt",     Path.Combine("Features", "Trade", "PurchasesPage.razor"),          "PurchaseReceipt"),
            ("Purchase Return Order",  "PurchaseReturnOrder", Path.Combine("Features", "Trade", "PurchasesAdvancedPage.razor"),  "PurchaseReturn"),
            ("Bank Reconciliation",    "BankReconciliation",  Path.Combine("Features", "Finance", "BankPage.razor"),             "BankRecon"),
            ("Transfer Order",         "TransferOrder",       Path.Combine("Features", "SupplyChain", "WmsPage.razor"),          "TransferOrder"),
            ("Production Order",       "ProductionOrder",     Path.Combine("Features", "SupplyChain", "MfgPage.razor"),          "ProductionOrder"),
            ("Assembly Order",         "AssemblyOrder",       Path.Combine("Features", "SupplyChain", "MfgPage.razor"),          "AssemblyOrder"),
            ("Subcontract Order",      "SubcontractOrder",    Path.Combine("Features", "SupplyChain", "MfgPage.razor"),          "SubcontractOrder"),
            ("Service Order",          "ServiceOrder",        Path.Combine("Features", "Operations", "ServicePage.razor"),       "ServiceOrder"),
        ];

        var allFeatureFiles = EnumerateFeatureRazorPages().ToList();
        var done = new List<string>();
        var pending = new List<string>();

        foreach (var group in tier2PostableDocs.GroupBy(x => x.RelPath))
        {
            var inlineText = StripRazorAndHtmlComments(ReadWeb(group.Key));
            var inlineShellCount = Regex.Matches(inlineText, @"<PostedDocShell\b", RegexOptions.CultureInvariant).Count;

            foreach (var (docName, entity, relPath, dedicatedHint) in group)
            {
                var hasDedicatedShell = allFeatureFiles.Any(f =>
                    Path.GetFileName(f).Contains(dedicatedHint, StringComparison.OrdinalIgnoreCase)
                    && StripRazorAndHtmlComments(File.ReadAllText(f)).Contains("<PostedDocShell", StringComparison.Ordinal));
                var hasInlineShell = inlineShellCount >= group.Count();

                if (hasDedicatedShell || hasInlineShell)
                    done.Add($"{docName} ({entity})");
                else
                    pending.Add($"{docName} ({entity}) [{relPath}] -> needs read-only <PostedDocShell>");
            }
        }

        AssertZeroPending("Tier-2 Postable Documents on Read-Only PostedDocShell (11)", done, pending);
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedMigration")]
    public void Audit_Tier2AuditAndOperationalLedgers_All4MustUseSqlFilterPopover()
    {
        (string Name, string Entity, string RelPath)[] tier2Ledgers =
        [
            ("Change Log Entries",      "ChangeLogEntry",      Path.Combine("Features", "Foundation", "ChangeLogPage.razor")),
            ("Approval Entries",        "ApprovalEntry",       Path.Combine("Features", "Operations", "ApprovalPage.razor")),
            ("Project Ledger / WIP",    "ProjectLedgerEntry",  Path.Combine("Features", "Operations", "ProjectsPage.razor")),
            ("Resource Ledger Entries", "ResourceLedgerEntry", Path.Combine("Features", "Operations", "ResourcesPage.razor")),
        ];

        var done = new List<string>();
        var pending = new List<string>();
        foreach (var (name, entity, relPath) in tier2Ledgers)
        {
            var text = StripRazorAndHtmlComments(ReadWeb(relPath));
            if (text.Contains("<SqlFilterPopover", StringComparison.Ordinal))
                done.Add($"{name} ({entity}) [{relPath}]");
            else
                pending.Add($"{name} ({entity}) [{relPath}] -> migrate to <SqlFilterPopover>");
        }

        AssertZeroPending("Tier-2 Audit & Operational Ledgers on SqlFilterPopover (4)", done, pending);
    }

    // =========================================================================
    // 5. HARDENED LIVE POSTGRESQL FILTER ASSERTIONS
    // =========================================================================

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SqlDatasetRuntime")]
    public async Task Audit_SqlDatasetEngine_LivePg_FilterOperatorsActuallyConstrainResults()
    {
        var (conn, schema) = await OpenBookConnectionAsync();
        await using var _ = conn;

        var datasets = SqlDatasetEngine.ListDatasets();
        Assert.NotEmpty(datasets);

        foreach (var ds in datasets)
        {
            var unfiltered = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(Page: 1, PageSize: 25));

            var strCol = ds.Columns.FirstOrDefault(c => c.Filterable && c.DataType == "string");
            if (strCol != null)
            {
                using var probeDoc = JsonDocument.Parse("\"__AUDIT_NONEXISTENT_PROBE__\"");
                var eqProbe = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    Filters: [new DatasetFilter(strCol.Field, "eq", probeDoc.RootElement.Clone())],
                    Page: 1,
                    PageSize: 5));
                Assert.True(eqProbe.Total == 0,
                    $"{schema}.{ds.Code}: eq '__AUDIT_NONEXISTENT_PROBE__' on '{strCol.Field}' returned {eqProbe.Total} rows (expected 0).");

                var neqProbe = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    Filters: [new DatasetFilter(strCol.Field, "neq", probeDoc.RootElement.Clone())],
                    Page: 1,
                    PageSize: 5));
                Assert.True(neqProbe.Total <= unfiltered.Total,
                    $"{schema}.{ds.Code}: neq probe returned {neqProbe.Total} > unfiltered {unfiltered.Total}.");

                using var containsDoc = JsonDocument.Parse("\"__AUDIT_NONEXISTENT_PROBE__\"");
                var containsProbe = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    Filters: [new DatasetFilter(strCol.Field, "contains", containsDoc.RootElement.Clone())],
                    Page: 1,
                    PageSize: 5));
                Assert.True(containsProbe.Total == 0,
                    $"{schema}.{ds.Code}: contains '__AUDIT_NONEXISTENT_PROBE__' on '{strCol.Field}' returned {containsProbe.Total} rows (expected 0).");
            }

            var numCol = ds.Columns.FirstOrDefault(c => c.Filterable && c.DataType is "decimal" or "int");
            if (numCol != null)
            {
                using var doc = JsonDocument.Parse("0");
                var gteRes = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    Filters: [new DatasetFilter(numCol.Field, "gte", doc.RootElement.Clone())],
                    Page: 1,
                    PageSize: 5));
                Assert.True(gteRes.Total <= unfiltered.Total,
                    $"{schema}.{ds.Code}: gte 0 on '{numCol.Field}' returned {gteRes.Total} > unfiltered {unfiltered.Total}.");
            }
        }
    }

    // =========================================================================
    // 6. HARDENED REAL BROWSER E2E TESTS (beyond mere element existence)
    // =========================================================================

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task Audit_E2e_GlEntries_FilterPopoverActuallyAppliesAndCloses()
    {
        await _fx.NavigateAndWaitAsync("/gl/entries");
        await _fx.AssertNoBlazorErrorAsync("/gl/entries");

        // Verify real non-empty cell data rendered from PostgreSQL
        var hasRealCellData = await _fx.EvalBoolAsync("""
            (() => {
                const rows = [...document.querySelectorAll('table tbody tr')];
                if (rows.length === 0) return false;
                return rows.some(r => (r.innerText || '').trim().length > 10);
            })()
        """);
        Assert.True(hasRealCellData, "Expected /gl/entries to render non-empty PostgreSQL row data.");

        var opened = await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('button')].find(b => /filter/i.test(b.innerText || ''));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        Assert.True(opened, "Could not open Filter popover on /gl/entries.");
        await Task.Delay(500);

        var applied = await _fx.EvalBoolAsync("""
            (() => {
                const pop = document.querySelector('.ll-sql-filter-pop, .mud-popover-open');
                if (!pop) return false;
                const applyBtn = [...pop.querySelectorAll('button')].find(b => /Apply Filters/i.test(b.innerText || ''));
                if (!applyBtn) return false;
                applyBtn.click();
                return true;
            })()
        """);
        Assert.True(applied, "Could not find and click 'Apply Filters' button inside SqlFilterPopover.");
        await Task.Delay(600);

        var closed = await _fx.EvalBoolAsync("!document.querySelector('.ll-sql-filter-pop.mud-popover-open')");
        Assert.True(closed, "Expected SqlFilterPopover to close after clicking 'Apply Filters'.");
        await _fx.AssertNoBlazorErrorAsync("/gl/entries (after apply)");
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task Audit_E2e_PostedVoucher_FindEntriesDialogOpensAndClosesWithData()
    {
        await _fx.NavigateAndWaitAsync("/gl/vouchers");
        await _fx.AssertNoBlazorErrorAsync("/gl/vouchers");

        var href = await _fx.EvalStringAsync("""
            (() => {
                const a = [...document.querySelectorAll('a[href*="/gl/vouchers/"]')].find(x => /\/gl\/vouchers\/\d+/.test(x.getAttribute('href') || ''));
                return a ? a.getAttribute('href') : '';
            })()
        """);
        Assert.False(string.IsNullOrWhiteSpace(href), "Expected at least one voucher link on /gl/vouchers.");

        await _fx.NavigateAndWaitAsync(href);
        await _fx.AssertNoBlazorErrorAsync(href);

        var clickedFind = await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('button, a')].find(b => /Find Entries/i.test(b.innerText || ''));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        Assert.True(clickedFind, $"Could not find 'Find Entries' trigger on {href}.");
        await Task.Delay(700);

        var dlgHasContent = await _fx.EvalBoolAsync("""
            (() => {
                const dlg = document.querySelector('.ll-find-dialog, .mud-dialog');
                if (!dlg) return false;
                return (dlg.innerText || '').trim().length > 20;
            })()
        """);
        Assert.True(dlgHasContent, $"Expected FindEntriesDialog (.ll-find-dialog) to open with content on {href}.");

        await _fx.EvalBoolAsync("""
            (() => {
                const dlg = document.querySelector('.ll-find-dialog, .mud-dialog');
                const btn = dlg ? [...dlg.querySelectorAll('button')].find(b => /^(Close|Cancel)$/i.test((b.innerText || '').trim()) || /Close/i.test(b.getAttribute('aria-label') || '')) : null;
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        await Task.Delay(400);

        var dlgClosed = await _fx.EvalBoolAsync("!document.querySelector('.mud-dialog')");
        Assert.True(dlgClosed, $"Expected FindEntriesDialog to close cleanly on {href}.");
        await _fx.AssertNoBlazorErrorAsync($"{href} (after Find Entries)");
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task Audit_E2e_CustomerCard_ReadOnlyEnforcesZeroEditableInputsAndEditTogglesRealInputs()
    {
        await _fx.NavigateAndWaitAsync("/trade/sales/customers/1");
        await _fx.AssertNoBlazorErrorAsync("/trade/sales/customers/1");

        // Verify real customer title rendered from PostgreSQL
        var title = await _fx.EvalStringAsync("(document.querySelector('.ll-cmd-title')?.innerText || '').trim()");
        Assert.False(string.IsNullOrWhiteSpace(title), "Expected non-empty customer title in .ll-cmd-title.");

        // Read-Only enforcement: 0 editable inputs/selects inside .ll-mc-panels
        var readOnlyInputCount = await _fx.EvalIntAsync("document.querySelectorAll('.ll-mc-panels input, .ll-mc-panels select').length");
        Assert.Equal(0, readOnlyInputCount);

        // Enter Edit mode -> real input/select controls must appear
        var enteredEdit = await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('.ll-cmd-btn')].find(b => /^Edit$/i.test((b.innerText || '').trim()));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        Assert.True(enteredEdit, "Could not click Edit button on CustomerCardPage.");
        await Task.Delay(500);

        var editInputCount = await _fx.EvalIntAsync("document.querySelectorAll('.ll-mc-panels input, .ll-mc-panels select').length");
        Assert.True(editInputCount > 0, $"Expected editable inputs/selects after clicking Edit, found {editInputCount}.");

        // Cancel -> must return to 0 editable inputs/selects
        var cancelled = await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('.ll-cmd-btn')].find(b => /^Cancel$/i.test((b.innerText || '').trim()));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        Assert.True(cancelled, "Could not click Cancel button on CustomerCardPage.");
        await Task.Delay(500);

        var afterCancelInputCount = await _fx.EvalIntAsync("document.querySelectorAll('.ll-mc-panels input, .ll-mc-panels select').length");
        Assert.Equal(0, afterCancelInputCount);
        await _fx.AssertNoBlazorErrorAsync("/trade/sales/customers/1 (after read-only round-trip)");
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task Audit_E2e_Currencies_SeededRowsRenderedAndLookupDialogHasInputs()
    {
        await _fx.NavigateAndWaitAsync("/gl/currencies");
        await _fx.AssertNoBlazorErrorAsync("/gl/currencies");

        var rowCount = await _fx.EvalIntAsync("document.querySelectorAll('table tbody tr').length");
        Assert.True(rowCount > 0, "Expected seeded currency rows in /gl/currencies.");

        var clickedNew = await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('button.ll-cmd-primary, .ll-cmd-btn')].find(b => /New/i.test(b.innerText || ''));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        Assert.True(clickedNew, "Could not find + New button on /gl/currencies.");
        await Task.Delay(600);

        var inputCount = await _fx.EvalIntAsync("document.querySelectorAll('.ll-lookup-dlg input, .mud-dialog input').length");
        Assert.True(inputCount > 0, $"Expected input fields inside LookupDialogShell, found {inputCount}.");

        await _fx.EvalBoolAsync("""
            (() => {
                const dlg = document.querySelector('.ll-lookup-dlg, .mud-dialog');
                const btn = dlg ? [...dlg.querySelectorAll('button')].find(b => /^Cancel$/i.test((b.innerText || '').trim())) : null;
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        await Task.Delay(400);
        Assert.True(await _fx.EvalBoolAsync("!document.querySelector('.mud-dialog')"),
            "Expected LookupDialogShell to close after Cancel.");
        await _fx.AssertNoBlazorErrorAsync("/gl/currencies (after modal)");
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task Audit_E2e_PaperReports_RenderActualDataRowsAndGrandTotalNumbers()
    {
        await _fx.NavigateAndWaitAsync("/reports/trial-balance");
        await _fx.AssertNoBlazorErrorAsync("/reports/trial-balance");

        var tbDataOk = await _fx.EvalBoolAsync("""
            (() => {
                const sheet = document.querySelector('article.ll-rep-sheet');
                if (!sheet) return false;
                const rows = sheet.querySelectorAll('tbody tr').length;
                const grandTxt = (sheet.querySelector('tfoot tr.grand')?.innerText || '');
                return rows > 0 && /\d/.test(grandTxt);
            })()
        """);
        Assert.True(tbDataOk, "Expected /reports/trial-balance paper sheet to render tbody data rows and numeric grand total.");

        await _fx.NavigateAndWaitAsync("/reports/statements");
        await _fx.AssertNoBlazorErrorAsync("/reports/statements");

        var stmtDataOk = await _fx.EvalBoolAsync("""
            (() => {
                const sheets = [...document.querySelectorAll('article.ll-rep-sheet')];
                return sheets.length >= 2 && sheets.every(s => s.querySelectorAll('tbody tr').length > 0);
            })()
        """);
        Assert.True(stmtDataOk, "Expected /reports/statements to render >= 2 paper sheets each with non-empty tbody rows.");
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task Audit_E2e_CoreRoutes_Reject404LoginRedirectAndErrorStates()
    {
        string[] coreRoutes =
        [
            "/",
            "/gl/coa",
            "/sales/invoices",
            "/purchases/bills",
            "/finance/bank/receipts",
            "/reporting/subledger/ar-aging",
            "/reporting/subledger/vat",
            "/gl/close",
            "/finance/payment-recon"
        ];

        foreach (var route in coreRoutes)
        {
            await _fx.NavigateAndWaitAsync(route, waitMs: 1800);
            await _fx.AssertNoBlazorErrorAsync(route);

            var currentPath = await _fx.EvalStringAsync("window.location.pathname");
            Assert.False(currentPath.Equals("/login", StringComparison.OrdinalIgnoreCase),
                $"Route {route} unexpectedly redirected to /login.");

            var badPage = await _fx.EvalBoolAsync("""
                (() => {
                    const txt = (document.body.innerText || '').trim();
                    if (txt.length <= 40) return true;
                    return /nothing at this address|not found|an error has occurred|unhandled error/i.test(txt);
                })()
            """);
            Assert.False(badPage, $"Route {route} rendered empty, 404, or error text.");
            _output.WriteLine($"  [AUDIT SMOKE OK] {route} ({currentPath})");
        }
    }
}
