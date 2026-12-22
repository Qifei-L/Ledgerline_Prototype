using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Global UI/UX Interaction &amp; Component Contract Tests (Layer 1 — Static Analysis).
///
/// Applies globally across src/Ledgerline.Web/ to surface BOTH passing standards
/// and every remaining "red light" (failing page/component/CSS rule) across the codebase.
///
/// Run:
///   dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --no-restore --filter GlobalUiInteractionAndComponentContractTests
/// </summary>
public sealed class GlobalUiInteractionAndComponentContractTests
{
    private readonly ITestOutputHelper _output;

    public GlobalUiInteractionAndComponentContractTests(ITestOutputHelper output) => _output = output;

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

    private static string ReadWeb(string relPath) => File.ReadAllText(Path.Combine(WebRoot, relPath));

    private static string Rel(string fullPath) => Path.GetRelativePath(WebRoot, fullPath);

    private static IEnumerable<string> EnumerateFeatureRazorFiles() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateAllRazorFiles() =>
        Directory.EnumerateFiles(WebRoot, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .OrderBy(p => p, StringComparer.Ordinal);

    private static string GetLineNumberText(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n') line++;
        }
        return line.ToString();
    }

    // =========================================================================
    // 1. FactBox & Document Edit Page Unification
    // =========================================================================

    [Fact]
    [Trait("Category", "FactBoxAndDocUnification")]
    public void Cat1_FactBox_CardFactBoxAndCardPage_UnifiedWhiteBorderedCards()
    {
        var violations = new List<string>();

        var cardFactBox = ReadWeb(Path.Combine("Shared", "CardFactBox.razor"));
        var cardPage = ReadWeb(Path.Combine("Shared", "CardPage.razor"));
        var postedShell = ReadWeb(Path.Combine("Shared", "PostedDocShell.razor"));

        if (!cardFactBox.Contains("ll-pdoc-card", StringComparison.Ordinal))
            violations.Add("Shared/CardFactBox.razor does not use unified .ll-pdoc-card container class.");
        if (!cardFactBox.Contains("ll-pdoc-card-hdr", StringComparison.Ordinal))
            violations.Add("Shared/CardFactBox.razor missing unified .ll-pdoc-card-hdr header.");
        if (!postedShell.Contains("ll-pdoc-card", StringComparison.Ordinal))
            violations.Add("Shared/PostedDocShell.razor does not use .ll-pdoc-card (alignment baseline missing).");

        // CardPage right pane must be transparent host with stacked cards (not shaded single slab)
        if (!cardPage.Contains("ll-fbpane", StringComparison.Ordinal))
            violations.Add("Shared/CardPage.razor missing .ll-fbpane container.");
        if (!cardPage.Contains("background:transparent", StringComparison.OrdinalIgnoreCase)
            && !cardPage.Contains("background: transparent", StringComparison.OrdinalIgnoreCase))
        {
            violations.Add("Shared/CardPage.razor .ll-fbpane should have transparent background so FactBox cards render as unified white bordered cards.");
        }

        Assert.True(violations.Count == 0,
            $"FactBox unification red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    [Fact]
    [Trait("Category", "FactBoxAndDocUnification")]
    public void Cat1_DocLines_NoLegacyMoreHorizDetailTriggerInActionColumns()
    {
        var violations = new List<string>();
        var docLinePages = EnumerateFeatureRazorFiles()
            .Where(f => File.ReadAllText(f).Contains("<DocLines", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(docLinePages);

        var moreHorizRx = new Regex(@"Icons\.Material\.(Outlined|Filled|Rounded|TwoTone|Sharp)\.MoreHoriz|···|&middot;&middot;&middot;", RegexOptions.Compiled);

        foreach (var file in docLinePages)
        {
            var text = File.ReadAllText(file);
            foreach (Match m in moreHorizRx.Matches(text))
            {
                var ln = GetLineNumberText(text, m.Index);
                violations.Add($"{Rel(file)}:{ln} contains legacy '{m.Value}' trigger — detail dialogs belong in contextual business columns.");
            }
        }

        // Check warning dot styling exists in PurchaseDocumentPage (and any DocLines page with detail dialogs)
        foreach (var file in docLinePages)
        {
            var text = File.ReadAllText(file);
            if (text.Contains("LineDetailsDialog", StringComparison.Ordinal) || text.Contains("ShowDetails", StringComparison.Ordinal))
            {
                if (!text.Contains("#DC2626", StringComparison.OrdinalIgnoreCase) && !text.Contains("ll-det-dot", StringComparison.Ordinal))
                    violations.Add($"{Rel(file)} opens line details dialog but lacks #DC2626 warning dot indicator for missing required fields.");
            }
        }

        _output.WriteLine($"Checked {docLinePages.Count} page(s) using <DocLines>: {string.Join(", ", docLinePages.Select(Rel))}");
        Assert.True(violations.Count == 0,
            $"Legacy MoreHoriz / missing warning dot red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    // =========================================================================
    // 2. DocLines Keyboard Switching & Placeholder-Number Clearing
    // =========================================================================

    [Fact]
    [Trait("Category", "DocLinesKeyboard")]
    public void Cat2_DocLines_WrapperFocusRowAndRestoreFocusContract()
    {
        var docLines = ReadWeb(Path.Combine("Shared", "DocLines.razor"));
        var violations = new List<string>();

        if (!docLines.Contains("ll-doclines-wrap", StringComparison.Ordinal))
            violations.Add("Shared/DocLines.razor missing .ll-doclines-wrap wrapper class.");
        if (!docLines.Contains("FocusRowAsync", StringComparison.Ordinal))
            violations.Add("Shared/DocLines.razor missing FocusRowAsync method.");
        if (!docLines.Contains("llDocLinesRestoreFocus", StringComparison.Ordinal))
            violations.Add("Shared/DocLines.razor missing llDocLinesRestoreFocus invocation.");
        if (!docLines.Contains("llDocLinesFocusCell", StringComparison.Ordinal))
            violations.Add("Shared/DocLines.razor missing llDocLinesFocusCell invocation.");

        Assert.True(violations.Count == 0,
            $"DocLines.razor contract red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    [Fact]
    [Trait("Category", "DocLinesKeyboard")]
    public void Cat2_TableUxJs_KeyboardNavigationAndPlaceholderClearing()
    {
        var js = ReadWeb(Path.Combine("wwwroot", "table-ux.js"));
        var violations = new List<string>();

        string[] requiredTokens =
        [
            "isPopoverOpen",
            "llDocLinesFocusCell",
            "llDocLinesRestoreFocus",
            "focusin",
            "focusout",
            "llClearedDefault",
            "Enter",
            "Tab",
            "shiftKey",
            "ArrowUp",
            "ArrowDown",
            "Delete",
            "ctrlKey",
            "ll-doclines-wrap",
            "isZeroPlaceholder",
            "ll-qty-field"
        ];

        foreach (var tok in requiredTokens)
        {
            if (!js.Contains(tok, StringComparison.Ordinal))
                violations.Add($"wwwroot/table-ux.js missing expected token '{tok}'.");
        }

        Assert.True(violations.Count == 0,
            $"table-ux.js keyboard/placeholder red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    [Fact]
    [Trait("Category", "DocLinesKeyboard")]
    public void Cat2_DocLines_DeleteAndNonRequiredInlineButtonsHaveTabIndexMinusOne()
    {
        var violations = new List<string>();
        var docLinePages = EnumerateFeatureRazorFiles()
            .Where(f => File.ReadAllText(f).Contains("<DocLines", StringComparison.Ordinal))
            .ToList();

        var delBlockRx = new Regex(@"ll-lc-del[\s\S]{0,260}<(?:MudIconButton|button)\b[^>]*>", RegexOptions.Compiled);
        var inlineBtnRx = new Regex(@"<MudIconButton\b[^>]*>", RegexOptions.Compiled);

        foreach (var file in docLinePages)
        {
            var text = File.ReadAllText(file);
            foreach (Match m in delBlockRx.Matches(text))
            {
                if (!m.Value.Contains("tabindex=\"-1\"", StringComparison.OrdinalIgnoreCase))
                {
                    var ln = GetLineNumberText(text, m.Index);
                    violations.Add($"{Rel(file)}:{ln} delete button inside .ll-lc-del is missing tabindex=\"-1\".");
                }
            }

            // Check any inline line-column icon buttons (Icons.Material.Outlined.Close / Delete)
            foreach (Match m in inlineBtnRx.Matches(text))
            {
                var tag = m.Value;
                if ((tag.Contains("Delete", StringComparison.OrdinalIgnoreCase) || tag.Contains(".Close", StringComparison.Ordinal))
                    && !tag.Contains("tabindex=\"-1\"", StringComparison.OrdinalIgnoreCase))
                {
                    var ln = GetLineNumberText(text, m.Index);
                    violations.Add($"{Rel(file)}:{ln} <MudIconButton> close/delete action missing tabindex=\"-1\": {tag.Replace("\n", " ").Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"DocLines tabindex='-1' red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    // =========================================================================
    // 3. Column Widths, Copy & Desktop/Laptop Responsive Rules (No Mobile)
    // =========================================================================

    [Fact]
    [Trait("Category", "ResponsiveAndWidths")]
    public void Cat3_AppCss_DocLinesFixedLayoutMudTableCollapseAndBreakpoints()
    {
        var appCss = ReadWeb(Path.Combine("wwwroot", "app.css"));
        var bcCss = ReadWeb(Path.Combine("wwwroot", "bc-shell.css"));
        var combinedCss = appCss + "\n" + bcCss;
        var violations = new List<string>();

        if (!Regex.IsMatch(appCss, @"\.ll-line-table[^{]*\{[^}]*table-layout\s*:\s*fixed", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            violations.Add("wwwroot/app.css missing 'table-layout: fixed' on .ll-line-table.");

        // MudTable trailing empty column collapsed to 0px
        var collapseRx = new Regex(@"(mud-table|ll-line-table)[^{]*last-child[^{]*\{[^}]*width\s*:\s*0(px)?", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!collapseRx.IsMatch(combinedCss))
            violations.Add("CSS missing rule collapsing MudTable trailing empty last-child column to 0px.");

        // Bottom margin / padding reserved for AI FAB (.ll-doc-foot)
        if (!Regex.IsMatch(combinedCss, @"\.ll-doc-foot[^{]*\{[^}]*(margin-bottom|padding-bottom)\s*:", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            violations.Add("CSS missing bottom spacing reserved for AI FAB on .ll-doc-foot.");

        // Compact laptop tier @media (max-width: 1366px)
        if (!appCss.Contains("@media (max-width: 1366px)", StringComparison.OrdinalIgnoreCase)
            && !appCss.Contains("@media(max-width:1366px)", StringComparison.OrdinalIgnoreCase))
            violations.Add("wwwroot/app.css missing @media (max-width: 1366px) compact laptop breakpoint.");

        // Large desktop tier @media (min-width: 1680px) expanding .ll-w1-sheet:has(.ll-doclines-wrap) to 1620px with centering
        var wideTierRx = new Regex(@"@media\s*\(\s*min-width\s*:\s*1680px\s*\)\s*\{(?<body>[\s\S]*?\})\s*\}", RegexOptions.IgnoreCase);
        var has1680 = combinedCss.Contains("1680px", StringComparison.OrdinalIgnoreCase);
        var has1620 = combinedCss.Contains("1620px", StringComparison.OrdinalIgnoreCase);
        var hasSheetHasDocLines = combinedCss.Contains(".ll-w1-sheet:has(.ll-doclines-wrap)", StringComparison.OrdinalIgnoreCase);
        var hasMarginAuto = Regex.IsMatch(combinedCss, @"\.ll-w1-sheet[^{]*\{[^}]*margin-left\s*:\s*auto", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                            && Regex.IsMatch(combinedCss, @"\.ll-w1-sheet[^{]*\{[^}]*margin-right\s*:\s*auto", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        if (!has1680)
            violations.Add("CSS missing @media (min-width: 1680px) large desktop tier.");
        if (!hasSheetHasDocLines)
            violations.Add("CSS missing .ll-w1-sheet:has(.ll-doclines-wrap) selector for wide document expansion.");
        if (!has1620)
            violations.Add("CSS missing 1620px max-width/width expansion for large desktop tier.");
        if (!hasMarginAuto)
            violations.Add("CSS missing horizontal centering (margin-left: auto; margin-right: auto;) on .ll-w1-sheet.");

        Assert.True(violations.Count == 0,
            $"Responsive/width CSS red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    // =========================================================================
    // 4. Global Search Contrast & Placeholder
    // =========================================================================

    [Fact]
    [Trait("Category", "GlobalSearch")]
    public void Cat4_GlobalSearch_DarkTextContrastWidthAndPlaceholder()
    {
        var bcCss = ReadWeb(Path.Combine("wwwroot", "bc-shell.css"));
        var searchRazor = ReadWeb(Path.Combine("Shell", "GlobalSearch.razor"));
        var violations = new List<string>();

        // .ll-w1-search-pop must explicitly set a dark color
        var popMatch = Regex.Match(bcCss, @"\.ll-w1-search-pop\s*\{([^}]*)\}", RegexOptions.Singleline);
        if (!popMatch.Success)
            violations.Add("wwwroot/bc-shell.css missing .ll-w1-search-pop rule.");
        else if (!Regex.IsMatch(popMatch.Groups[1].Value, @"(?<![-\w])color\s*:", RegexOptions.IgnoreCase))
            violations.Add("wwwroot/bc-shell.css .ll-w1-search-pop does not explicitly set dark text 'color:' (risk of inheriting white topbar text!).");

        // .ll-w1-hit-title must explicitly set a dark color
        var titleMatch = Regex.Match(bcCss, @"(?<!\.sel\s)\.ll-w1-hit-title\s*\{([^}]*)\}", RegexOptions.Singleline);
        if (!titleMatch.Success)
            violations.Add("wwwroot/bc-shell.css missing standalone .ll-w1-hit-title rule with explicit dark text color.");
        else if (!Regex.IsMatch(titleMatch.Groups[1].Value, @"(?<![-\w])color\s*:", RegexOptions.IgnoreCase))
            violations.Add("wwwroot/bc-shell.css .ll-w1-hit-title missing explicit 'color:' declaration.");

        // .ll-w1-search max-width >= 300px
        var searchMatch = Regex.Match(bcCss, @"\.ll-w1-search\s*\{([^}]*)\}", RegexOptions.Singleline);
        if (!searchMatch.Success)
        {
            violations.Add("wwwroot/bc-shell.css missing .ll-w1-search rule.");
        }
        else
        {
            var mw = Regex.Match(searchMatch.Groups[1].Value, @"max-width\s*:\s*(\d+)px", RegexOptions.IgnoreCase);
            if (!mw.Success)
                violations.Add("wwwroot/bc-shell.css .ll-w1-search missing explicit max-width in px.");
            else if (int.Parse(mw.Groups[1].Value) < 300)
                violations.Add($"wwwroot/bc-shell.css .ll-w1-search max-width is {mw.Groups[1].Value}px (must be >= 300px).");
        }

        // Placeholder length sanity so it doesn't clip against Ctrl K badge
        var phMatch = Regex.Match(searchRazor, @"placeholder=""@L\.T\(""([^""]+)""\)""");
        if (!phMatch.Success)
            violations.Add("Shell/GlobalSearch.razor missing localized placeholder attribute.");
        else if (phMatch.Groups[1].Value.Length > 34)
            violations.Add($"Shell/GlobalSearch.razor placeholder '{phMatch.Groups[1].Value}' ({phMatch.Groups[1].Value.Length} chars) risks clipping against Ctrl K.");

        Assert.True(violations.Count == 0,
            $"Global Search contrast/width red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    // =========================================================================
    // 5. Filter Popover Zero-SQL-Jargon & Primary Apply
    // =========================================================================

    [Fact]
    [Trait("Category", "FilterPopover")]
    public void Cat5_FilterPopovers_ZeroSqlJargonInUserFacingMarkup()
    {
        var violations = new List<string>();
        string[] filterFiles =
        [
            Path.Combine("Shared", "SqlFilterPopover.razor"),
            Path.Combine("Shared", "FilterButton.razor")
        ];

        // Check only user-facing markup (before @code block, with Razor comments @*...*@ stripped)
        var razorCommentRx = new Regex(@"@\*[\s\S]*?\*@", RegexOptions.Compiled);
        string[] forbiddenTerms = ["PostgreSQL", "SERVER PIVOT", "SQL WHERE", "SQL Group By", "@Schema.Code"];
        var standaloneSqlRx = new Regex(@"(?<![A-Za-z0-9_.\-""])(SQL|WHERE)(?![A-Za-z0-9_.\-""])", RegexOptions.Compiled);

        foreach (var relPath in filterFiles)
        {
            var full = Path.Combine(WebRoot, relPath);
            var raw = File.ReadAllText(full);
            var codeIdx = raw.IndexOf("@code", StringComparison.Ordinal);
            var markup = codeIdx >= 0 ? raw[..codeIdx] : raw;
            var cleaned = razorCommentRx.Replace(markup, m => new string('\n', m.Value.Count(c => c == '\n')));

            // Also strip HTML attributes like class="..." so internal class names like ll-sqlf-* don't false-positive
            var visibleOnly = Regex.Replace(cleaned, @"\b(class|id|value|href|title|aria-label|placeholder|@[\w:]+)=""[^""]*""", "", RegexOptions.IgnoreCase);

            foreach (var term in forbiddenTerms)
            {
                if (visibleOnly.Contains(term, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{relPath} exposes forbidden technical term '{term}' in user-facing markup.");
            }

            foreach (Match m in standaloneSqlRx.Matches(visibleOnly))
            {
                var ln = GetLineNumberText(visibleOnly, m.Index);
                violations.Add($"{relPath}:{ln} exposes standalone SQL jargon '{m.Value}' in user-facing markup.");
            }
        }

        Assert.True(violations.Count == 0,
            $"Filter popover SQL-jargon red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    [Fact]
    [Trait("Category", "FilterPopover")]
    public void Cat5_FilterPopover_ApplyFiltersHasSolidTealPrimaryStyling()
    {
        var appCss = ReadWeb(Path.Combine("wwwroot", "app.css"));
        var bcCss = ReadWeb(Path.Combine("wwwroot", "bc-shell.css"));
        var combinedCss = appCss + "\n" + bcCss;
        var violations = new List<string>();

        var applyMatch = Regex.Match(combinedCss, @"\.ll-sqlf-btn-apply\s*\{([^}]*)\}", RegexOptions.Singleline);
        if (!applyMatch.Success)
        {
            violations.Add("CSS missing .ll-sqlf-btn-apply rule.");
        }
        else
        {
            var body = applyMatch.Groups[1].Value;
            if (!Regex.IsMatch(body, @"background(-color)?\s*:\s*#00858A", RegexOptions.IgnoreCase))
                violations.Add($"CSS .ll-sqlf-btn-apply does not set solid teal background (#00858A). Found: {body.Trim()}");
        }

        // Also check if app.css specifically has it
        var appApply = Regex.Match(appCss, @"\.ll-sqlf-btn-apply[^{]*\{([^}]*)\}", RegexOptions.Singleline);
        if (!appApply.Success || !Regex.IsMatch(appApply.Groups[1].Value, @"background(-color)?\s*:\s*#00858A", RegexOptions.IgnoreCase))
            violations.Add("wwwroot/app.css missing solid teal (#00858A) background override on .ll-sqlf-btn-apply.");

        Assert.True(violations.Count == 0,
            $"Filter Apply primary styling red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    // =========================================================================
    // 6. Shared <SearchSelect> Global Adoption Audit
    // =========================================================================

    [Fact]
    [Trait("Category", "SearchSelectAdoption")]
    public void Cat6_SearchSelect_ComponentExistsWithRequiredCapabilities()
    {
        var ss = ReadWeb(Path.Combine("Shared", "SearchSelect.razor"));
        var appCss = ReadWeb(Path.Combine("wwwroot", "app.css"));
        var bcCss = ReadWeb(Path.Combine("wwwroot", "bc-shell.css"));
        var combinedCss = appCss + "\n" + bcCss;
        var violations = new List<string>();

        string[] requiredTokens =
        [
            "Inline",
            "Split(",
            "CodeFunc",
            "NameFunc",
            "SecondaryFunc",
            "NoItemsTemplate",
            "ll-ss-pop-wide",
            "ll-ss-code",
            "ll-ss-name"
        ];

        foreach (var tok in requiredTokens)
        {
            if (!ss.Contains(tok, StringComparison.Ordinal))
                violations.Add($"Shared/SearchSelect.razor missing '{tok}'.");
        }

        var popWideMatch = Regex.Match(combinedCss, @"\.ll-ss-pop-wide\s*\{([^}]*)\}", RegexOptions.Singleline);
        if (!popWideMatch.Success)
        {
            violations.Add("CSS missing .ll-ss-pop-wide rule.");
        }
        else
        {
            var mw = Regex.Match(popWideMatch.Groups[1].Value, @"min-width\s*:\s*(\d+)px", RegexOptions.IgnoreCase);
            if (!mw.Success)
                violations.Add("CSS .ll-ss-pop-wide missing min-width in px.");
            else if (int.Parse(mw.Groups[1].Value) < 380)
                violations.Add($"CSS .ll-ss-pop-wide min-width is {mw.Groups[1].Value}px (must be >= 380px).");
        }

        Assert.True(violations.Count == 0,
            $"SearchSelect component contract red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    [Fact]
    [Trait("Category", "SearchSelectAdoption")]
    public void Cat6_AdoptionCheckA_NoFeatureRazorHandRollsRawMudAutocomplete()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"<MudAutocomplete\b"))
            {
                var ln = GetLineNumberText(text, m.Index);
                violations.Add($"{Rel(file)}:{ln} uses raw <MudAutocomplete> instead of shared <SearchSelect>.");
            }
        }

        Assert.True(violations.Count == 0,
            $"Raw <MudAutocomplete> red lights ({violations.Count}):\n  - " + string.Join("\n  - ", violations));
    }

    [Fact]
    [Trait("Category", "SearchSelectAdoption")]
    public void Cat6_AdoptionCheckB_EntityPickersShouldUseSearchSelectNotMudSelect()
    {
        // Global audit across ALL document & master entry pages for non-searchable <MudSelect>
        // bound to entity pickers (Vendor, Customer, Item, FixedAsset, GlAccount, BankAccount, ItemCharge).
        var entityHintRx = new Regex(
            @"\b(Vendor|Customer|Item|FixedAsset|GlAccount|BankAccount|ItemCharge|PartyId|VendorId|CustomerId|ItemId|AssetId|FaId|AccountId|BankAccountId|ChargeId|BankId|AcctId|OffsetAccountId|ExpenseAccountId|CogsAccountId|InventoryAccountId|SalesAccountId|PurchaseAccountId|ReceivableAccountId|PayableAccountId|ControlAccountId|TaxAccountId|DeprAccountId|AccumDeprAccountId|GainAccountId|LossAccountId|WipAccountId|ClearingAccountId)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var mudSelectRx = new Regex(@"<MudSelect\b[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled);
        var findings = new List<string>();

        foreach (var file in EnumerateAllRazorFiles())
        {
            var rel = Rel(file);
            if (!rel.StartsWith("Features" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;

            var text = File.ReadAllText(file);
            foreach (Match m in mudSelectRx.Matches(text))
            {
                var tag = m.Value;
                // Ignore pure enum/code/type dropdowns like DocType, Status, LineType, TaxType, Currency, etc.
                var hasEntityBinding = entityHintRx.IsMatch(tag);
                if (!hasEntityBinding)
                    continue;

                if (Regex.IsMatch(tag, @"T=""(?:ItemType|AccountType|VendorType|CustomerType)\??""", RegexOptions.IgnoreCase)) continue;
                // Filter out false positives like Label="Item Type" or Value="line.Kind" when only word "Item" appeared in Label="Item Type"
                if (Regex.IsMatch(tag, @"Label=""(?:Item Type|Account Type|Vendor Type|Customer Type|Asset Type|Charge Type|Bank Type)""", RegexOptions.IgnoreCase)
                    && !Regex.IsMatch(tag, @"(Id|Account|Vendor|Customer|Asset|Charge)\s*=", RegexOptions.IgnoreCase))
                    continue;

                var ln = GetLineNumberText(text, m.Index);
                var compact = Regex.Replace(tag, @"\s+", " ").Trim();
                if (compact.Length > 140) compact = compact[..140] + "…";
                findings.Add($"{rel}:{ln} -> {compact}");
            }
        }

        _output.WriteLine($"Global Entity Picker Audit: found {findings.Count} non-searchable <MudSelect> entity picker(s).");
        foreach (var f in findings)
            _output.WriteLine($"  [RED LIGHT] {f}");

        Assert.True(findings.Count == 0,
            $"Non-searchable <MudSelect> entity picker red lights ({findings.Count}):\n  - " + string.Join("\n  - ", findings));
    }
}
