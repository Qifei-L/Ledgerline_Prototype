using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Global Design Token Single-Source-of-Truth &amp; Drift Conformance Tests.
///
/// Two tiers (matching UiConformanceTests):
///   - [Trait("Severity", "Fail")] : Hard token contracts (CSS :root token definitions, zero undefined
///                                   var(--ll-*) references across all .css/.razor, MudTheme <-> CSS sync,
///                                   Scheme A status badge tokens).
///   - [Trait("Severity", "Warn")] : Site-wide hardcoded hex color, off-scale font-size, and raw font-family
///                                   drift audit. Set UI_CONFORMANCE_STRICT=1 to promote warnings to failures.
///
/// Run:
///   dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "FullyQualifiedName~DesignTokenTests" --logger "console;verbosity=detailed"
/// </summary>
public sealed class DesignTokenTests
{
    private readonly ITestOutputHelper _output;

    public DesignTokenTests(ITestOutputHelper output) => _output = output;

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

    private static IEnumerable<string> EnumerateWebSourceFiles() =>
        Directory.EnumerateFiles(WebRoot, "*.css", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(WebRoot, "*.razor", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .OrderBy(p => p, StringComparer.Ordinal);

    private static string RelWeb(string fullPath) => Path.GetRelativePath(WebRoot, fullPath);

    private void ReportDrift(string ruleName, List<string> warnings)
    {
        if (warnings.Count == 0)
        {
            _output.WriteLine($"[PASS] {ruleName}: 0 drift items");
            return;
        }

        _output.WriteLine($"[WARN] {ruleName}: {warnings.Count} drift item(s):");
        foreach (var w in warnings.Take(40))
            _output.WriteLine($"  - {w}");
        if (warnings.Count > 40)
            _output.WriteLine($"  ... and {warnings.Count - 40} more");

        if (StrictMode)
            Assert.Fail($"[STRICT DESIGN TOKEN GATE] {ruleName} ({warnings.Count}):\n" + string.Join("\n", warnings.Take(40)));
    }

    // =========================================================================
    // PART A — HARD DESIGN TOKEN GATES (Severity = Fail)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Fail_DesignTokens_RootCssMustDefineCoreBrandScaleAndSemanticTokens()
    {
        var appCss = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "app.css"));

        // Exact locked token values
        (string Token, string ExpectedValue)[] lockedValues =
        [
            ("--ll-accent",        "#00858A"),
            ("--ll-accent-hover",  "#00676B"),
            ("--ll-accent-soft",   "#E6F3F4"),
            ("--ll-accent-border", "#B4DBDD"),
            ("--ll-fs-xs",         "12px"),
            ("--ll-fs-sm",         "13px"),
            ("--ll-fs-base",       "14px"),
            ("--ll-fs-md",         "15px"),
            ("--ll-fs-lg",         "20px"),
            ("--ll-fs-xl",         "22px"),
        ];

        var violations = new List<string>();
        foreach (var (token, expected) in lockedValues)
        {
            var rx = new Regex($@"{Regex.Escape(token)}\s*:\s*{Regex.Escape(expected)}\s*;", RegexOptions.IgnoreCase);
            if (!rx.IsMatch(appCss))
                violations.Add($"wwwroot/app.css missing or altered locked token: {token}: {expected};");
        }

        // Required semantic & surface token presence
        string[] requiredTokens =
        [
            "--ll-font-sans", "--ll-font-mono",
            "--ll-bg", "--ll-surface", "--ll-surface-subtle",
            "--ll-border", "--ll-border-strong", "--ll-border-subtle",
            "--ll-text", "--ll-text-2", "--ll-muted",
            "--ll-success", "--ll-success-bg", "--ll-success-border",
            "--ll-danger", "--ll-danger-bg", "--ll-danger-border",
            "--ll-warn", "--ll-warn-bg", "--ll-warn-border",
            "--ll-info-bg", "--ll-shadow-pop"
        ];

        foreach (var token in requiredTokens)
        {
            if (!appCss.Contains($"{token}:", StringComparison.Ordinal))
                violations.Add($"wwwroot/app.css missing required design token definition: {token}");
        }

        Assert.True(violations.Count == 0,
            $"Core Design Token contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Fail_DesignTokens_AllVarReferencesMustResolveToDefinedCssTokens()
    {
        // Collect every --ll-* token defined across all wwwroot/*.css files
        var defRx = new Regex(@"(--ll-[a-zA-Z0-9-]+)\s*:", RegexOptions.Compiled);
        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var srcFile in EnumerateWebSourceFiles())
        {
            var src = File.ReadAllText(srcFile);
            foreach (Match m in defRx.Matches(src))
                defined.Add(m.Groups[1].Value);
        }

        Assert.True(defined.Count >= 25, $"Expected >= 25 defined --ll-* tokens, found only {defined.Count}");

        // Scan every .css and .razor file for var(--ll-*) usages without fallback
        var useRx = new Regex(@"var\(\s*(--ll-[a-zA-Z0-9-]+)\s*(?:,|\))", RegexOptions.Compiled);
        var undefinedRefs = new List<string>();

        foreach (var file in EnumerateWebSourceFiles())
        {
            var text = File.ReadAllText(file);
            var seenInFile = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in useRx.Matches(text))
            {
                var token = m.Groups[1].Value;
                if (!defined.Contains(token) && seenInFile.Add(token))
                    undefinedRefs.Add($"{RelWeb(file)} references undefined design token: var({token})");
            }
        }

        _output.WriteLine($"[TOKENS] Verified {defined.Count} defined --ll-* tokens across all .css/.razor files.");
        Assert.True(undefinedRefs.Count == 0,
            $"Undefined design token references ({undefinedRefs.Count}):\n" + string.Join("\n", undefinedRefs));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Fail_DesignTokens_MudThemeMustStaySyncedWithCssTokens()
    {
        var mainLayout = File.ReadAllText(Path.Combine(WebRoot, "Shell", "MainLayout.razor"));

        Assert.Contains("Primary = \"#00858A\"", mainLayout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PrimaryDarken = \"#00676B\"", mainLayout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Success = \"#15803D\"", mainLayout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Warning = \"#B45309\"", mainLayout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Error = \"#B91C1C\"", mainLayout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DefaultBorderRadius = \"4px\"", mainLayout, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "DesignTokens")]
    public void Fail_DesignTokens_SchemeAStatusClassesMustBeDefined()
    {
        var appCss = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "app.css"));
        string[] requiredStatusClasses =
        [
            ".ll-count-tag.st-draft",
            ".ll-count-tag.st-posted",
            ".ll-count-tag.st-reversed",
            ".ll-count-tag.st-info"
        ];

        var missing = requiredStatusClasses
            .Where(cls => !appCss.Contains(cls, StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0,
            $"Missing Scheme A status badge token classes in wwwroot/app.css: {string.Join(", ", missing)}");
    }

    // =========================================================================
    // PART B — SITE-WIDE DESIGN TOKEN DRIFT AUDITS (Severity = Warn)
    // Tracks hardcoded hex colors, off-scale font sizes, and raw font-family.
    // Set UI_CONFORMANCE_STRICT=1 to enforce zero drift.
    // =========================================================================

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "DesignTokens")]
    public void Warn_DesignTokens_NoUnauthorizedHardcodedHexColorsInRazor()
    {
        // Approved BC Teal + Cool Grey + Semantic palette (from app.css & bc-shell.css)
        var approvedHex = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Brand Teal
            "#00858A", "#00676B", "#E6F3F4", "#B4DBDD", "#F6FBFB",
            // Neutrals & Surfaces
            "#FFFFFF", "#FAFAFA", "#FAFAF9", "#F6F7F8", "#F5F5F4", "#F0EFED",
            "#E7E5E4", "#E1DFDD", "#D6D3D1", "#D3D6DA", "#A8A29E",
            "#78716C", "#67707D", "#525C6B", "#44403C", "#212121", "#1C1917", "#000000",
            // Semantic (Success / Danger / Warn)
            "#15803D", "#F0FDF4", "#BBF7D0",
            "#B91C1C", "#DC2626", "#FEF2F2", "#FECACA",
            "#B45309", "#FFFBEB", "#FDE68A"
        };

        var hexRx = new Regex(@"#(?:[0-9a-fA-F]{6})\b", RegexOptions.Compiled);
        var warnings = new List<string>();

        foreach (var file in EnumerateWebSourceFiles().Where(f => f.EndsWith(".razor", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var bad = hexRx.Matches(text)
                .Select(m => m.Value.ToUpperInvariant())
                .Where(h => !approvedHex.Contains(h))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(h => h)
                .ToList();

            if (bad.Count > 0)
                warnings.Add($"{RelWeb(file)} uses unapproved hex color(s): {string.Join(", ", bad)}");
        }

        ReportDrift(nameof(Warn_DesignTokens_NoUnauthorizedHardcodedHexColorsInRazor), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "DesignTokens")]
    public void Warn_DesignTokens_InlineFontSizesShouldRespectSixStepTypeScale()
    {
        // Allowed exact scale px values (plus compact 11px/11.5px/12.5px micro-labels & 16px icon sizes)
        var allowedPx = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "11px", "11.5px", "12px", "12.5px", "13px", "14px", "15px", "16px", "18px", "20px", "22px"
        };

        var fsRx = new Regex(@"font-size\s*:\s*([0-9]+(?:\.[0-9]+)?px)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var warnings = new List<string>();

        foreach (var file in EnumerateWebSourceFiles().Where(f => f.EndsWith(".razor", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var offScale = fsRx.Matches(text)
                .Select(m => m.Groups[1].Value.ToLowerInvariant())
                .Where(px => !allowedPx.Contains(px))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(px => px)
                .ToList();

            if (offScale.Count > 0)
                warnings.Add($"{RelWeb(file)} uses off-scale inline font-size: {string.Join(", ", offScale)}");
        }

        ReportDrift(nameof(Warn_DesignTokens_InlineFontSizesShouldRespectSixStepTypeScale), warnings);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "DesignTokens")]
    public void Warn_DesignTokens_NoHardcodedFontFamilyInRazor()
    {
        // Razor components should use var(--ll-font-sans) or var(--ll-font-mono), not raw font-family literals
        var ffRx = new Regex(@"font-family\s*:\s*(?!var\(--ll-font-|inherit\b|@\()([^;""']+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var warnings = new List<string>();

        foreach (var file in EnumerateWebSourceFiles().Where(f => f.EndsWith(".razor", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var matches = ffRx.Matches(text)
                .Select(m => m.Groups[1].Value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (matches.Count > 0)
                warnings.Add($"{RelWeb(file)} hardcodes font-family instead of var(--ll-font-*): {string.Join(" | ", matches)}");
        }

        ReportDrift(nameof(Warn_DesignTokens_NoHardcodedFontFamilyInRazor), warnings);
    }
}
