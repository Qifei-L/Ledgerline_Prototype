using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Master Data Card (MasterCardShell, Template #4), Lightweight Code/Dictionary Modal
/// (LookupDialogShell, Template #5), and Site-Wide Page Architecture Classification Tests.
///
/// Two tiers (matching UiConformanceTests):
///   - [Trait("Severity", "Fail")] : Locked contracts for MasterCardShell, LookupDialogShell,
///                                   their CSS grouping tokens, gold-standard reference pages
///                                   (CustomerCardPage &amp; GlCurrenciesPage/CurrencyDialog),
///                                   and the Site-Wide Routable Page Classification reverse-discovery gate.
///   - [Trait("Severity", "Warn")] : Full inventory burndown across all Master Data Card targets
///                                   and Lightweight Lookup / Code Table targets. Set
///                                   UI_CONFORMANCE_STRICT=1 to fail on any pending item.
///
/// Run scoreboard:
///   dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "FullyQualifiedName~CardAndLookupContractTests" --logger "console;verbosity=detailed"
/// </summary>
public sealed class CardAndLookupContractTests
{
    private readonly ITestOutputHelper _output;

    public CardAndLookupContractTests(ITestOutputHelper output) => _output = output;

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

    private static string ReadWeb(string relPath) => File.ReadAllText(Path.Combine(WebRoot, relPath));

    private static IEnumerable<string> EnumerateFeatureRazorPages() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateAllWebRazorFiles() =>
        Directory.EnumerateFiles(WebRoot, "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private void ReportBurndown(string sectionName, List<string> doneItems, List<string> pendingItems)
    {
        var total = doneItems.Count + pendingItems.Count;
        _output.WriteLine($"=== {sectionName}: {doneItems.Count}/{total} DONE ===");
        foreach (var d in doneItems)
            _output.WriteLine($"  [DONE]    {d}");
        foreach (var p in pendingItems)
            _output.WriteLine($"  [PENDING] {p}");

        if (pendingItems.Count > 0 && StrictMode)
        {
            Assert.Fail($"[STRICT CARD/LOOKUP GATE] {sectionName} still has {pendingItems.Count}/{total} pending item(s):\n"
                + string.Join("\n", pendingItems));
        }
    }

    // =========================================================================
    // PART A — HARD CONTRACT GATES (Severity = Fail)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "MasterCard")]
    public void Fail_MasterCardShell_ComponentAndSharpGroupingCssContract()
    {
        var shell = ReadWeb(Path.Combine("Shared", "MasterCardShell.razor"));
        var bcCss = ReadWeb(Path.Combine("wwwroot", "bc-shell.css"));

        // 1. Default Read-Only + Edit/Save/Cancel toggle + icon-only FactBox toggle
        Assert.Contains("ll-mc-page", shell, StringComparison.Ordinal);
        Assert.Contains("ll-mc-panels", shell, StringComparison.Ordinal);
        Assert.Contains("OnStartEdit", shell, StringComparison.Ordinal);
        Assert.Contains("OnSave", shell, StringComparison.Ordinal);
        Assert.Contains("OnCancelEdit", shell, StringComparison.Ordinal);
        Assert.Contains("ll-cmd-icon-btn", shell, StringComparison.Ordinal);
        Assert.Contains("RecordAccessoriesPanel", shell, StringComparison.Ordinal);
        Assert.Contains("Compact=\"true\"", shell, StringComparison.Ordinal);

        // 2. Must not accidentally render raw Razor "v@Version" literal
        Assert.DoesNotContain(">v@Version<", shell, StringComparison.Ordinal);

        // 3. Sharp separated FastTab section grouping CSS rules
        Assert.Contains(".ll-ft-panels.ll-mc-panels", bcCss, StringComparison.Ordinal);
        Assert.Contains("border-left: 3px solid var(--ll-accent)", bcCss, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "MasterCard")]
    public void Fail_CustomerCardReferenceTemplate_MeetsMasterCardContract()
    {
        var text = ReadWeb(Path.Combine("Features", "Trade", "CustomerCardPage.razor"));

        Assert.Contains("@page \"/trade/sales/customers/new\"", text, StringComparison.Ordinal);
        Assert.Contains("@page \"/trade/sales/customers/{Id:int}\"", text, StringComparison.Ordinal);
        Assert.Contains("<MasterCardShell", text, StringComparison.Ordinal);
        Assert.Contains("<FastTab", text, StringComparison.Ordinal);
        Assert.Contains("FactBoxContent", text, StringComparison.Ordinal);
        Assert.Contains("EntityType=\"CUSTOMER\"", text, StringComparison.Ordinal);
        Assert.Contains("st-posted", text, StringComparison.Ordinal);
        Assert.Contains("st-reversed", text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LookupDialog")]
    public void Fail_LookupDialogShell_ComponentAndCurrencyReferenceContract()
    {
        var shell = ReadWeb(Path.Combine("Shared", "LookupDialogShell.razor"));
        Assert.Contains("<MudDialog", shell, StringComparison.Ordinal);
        Assert.Contains("ll-lookup-dlg", shell, StringComparison.Ordinal);
        Assert.Contains("OnSave", shell, StringComparison.Ordinal);
        Assert.Contains("OnSaveAndNew", shell, StringComparison.Ordinal);
        Assert.Contains("OnCancel", shell, StringComparison.Ordinal);
        Assert.Contains("ll-cmd-primary", shell, StringComparison.Ordinal);

        var curDlg = ReadWeb(Path.Combine("Features", "Gl", "CurrencyDialog.razor"));
        Assert.Contains("<LookupDialogShell", curDlg, StringComparison.Ordinal);

        var curPage = ReadWeb(Path.Combine("Features", "Gl", "GlCurrenciesPage.razor"));
        Assert.Contains("CurrencyDialog", curPage, StringComparison.Ordinal);
        Assert.DoesNotContain("<MudPaper", curPage, StringComparison.Ordinal);
        Assert.Contains("ll-cmd-primary", curPage, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "MasterCard")]
    public void Fail_SiteWide_AllCardPagesUsingMasterCardShellMustSpecifyRequiredParams()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("<MasterCardShell", StringComparison.Ordinal))
                continue;

            var rel = Path.GetRelativePath(WebRoot, file);
            foreach (var required in new[] { "Title=", "BackHref=", "StatusLabel=", "IsEditing=", "OnSave=" })
            {
                if (!text.Contains(required, StringComparison.Ordinal))
                    violations.Add($"{rel} <MasterCardShell> missing required parameter {required}");
            }
            if (!text.Contains("<FastTab", StringComparison.Ordinal))
                violations.Add($"{rel} uses <MasterCardShell> without any <FastTab> section");
        }

        Assert.True(violations.Count == 0,
            $"MasterCardShell contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LookupDialog")]
    public void Fail_SiteWide_AllDialogsUsingLookupDialogShellMustSpecifyRequiredParams()
    {
        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("<LookupDialogShell", StringComparison.Ordinal))
                continue;

            var rel = Path.GetRelativePath(WebRoot, file);
            foreach (var required in new[] { "Title=", "OnSave=", "OnCancel=" })
            {
                if (!text.Contains(required, StringComparison.Ordinal))
                    violations.Add($"{rel} <LookupDialogShell> missing required parameter {required}");
            }
        }

        Assert.True(violations.Count == 0,
            $"LookupDialogShell contract violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PageArchitecture")]
    public void Fail_SiteWide_EveryRoutablePageMustBeClassifiedIntoTemplateOrBespoke()
    {
        // Authoritative architectural registry of EVERY @page file in src/Ledgerline.Web.
        // Whenever a new routable .razor page is added, this gate forces an explicit decision:
        //   - Template1_UnifiedList       (ActionBar + DataTable + SqlFilterPopover / Lookup host)
        //   - Template2_3_DocumentDetail  (PostedDocShell + CardPage/DocLines)
        //   - Template4_MasterCard        (MasterCardShell + FastTabs + FactBox)
        //   - Bespoke_PortalAndAuth       (Home Role Center, SiteMap, Login, Onboarding, Console)
        //   - Bespoke_ReportingAnalytics  (Financial Statements, Aging/Tax Reports, Analysis Matrix, SQL Explorer)
        //   - Bespoke_Workbench           (Bank Recon, Period Close, MRP Roll-Up, WMS Recon)
        //   - Bespoke_PlatformAndAudit    (Global Find Entries, API/AI Gateway, Platform Import/Jobs)
        var classified = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // --- Template #1: Unified List / Multi-Tab List & Lookup Hosts (26) ---
            ["Features/Finance/AssetsPage.razor"]               = "Template1_UnifiedList",
            ["Features/Finance/BankDocumentsListPage.razor"]    = "Template1_UnifiedList",
            ["Features/Finance/BankPage.razor"]                 = "Template1_UnifiedList",
            ["Features/Finance/TaxPage.razor"]                  = "Template1_UnifiedList",
            ["Features/Foundation/ChangeLogPage.razor"]         = "Template1_UnifiedList",
            ["Features/Gl/GlCoaPage.razor"]                     = "Template1_UnifiedList",
            ["Features/Gl/GlCurrenciesPage.razor"]              = "Template1_UnifiedList",
            ["Features/Gl/GlDeferralsPage.razor"]               = "Template1_UnifiedList",
            ["Features/Gl/GlDimensionsPage.razor"]              = "Template1_UnifiedList",
            ["Features/Gl/GlEntriesPage.razor"]                 = "Template1_UnifiedList",
            ["Features/Gl/GlSetupPage.razor"]                   = "Template1_UnifiedList",
            ["Features/Operations/ApprovalPage.razor"]          = "Template1_UnifiedList",
            ["Features/Operations/ProjectsPage.razor"]          = "Template1_UnifiedList",
            ["Features/Operations/ResourcesPage.razor"]         = "Template1_UnifiedList",
            ["Features/Operations/ServicePage.razor"]           = "Template1_UnifiedList",
            ["Features/Operations/ServiceSlaPage.razor"]        = "Template1_UnifiedList",
            ["Features/SupplyChain/InventoryPage.razor"]        = "Template1_UnifiedList",
            ["Features/SupplyChain/MfgPage.razor"]              = "Template1_UnifiedList",
            ["Features/SupplyChain/WmsPage.razor"]              = "Template1_UnifiedList",
            ["Features/Trade/PricingPage.razor"]                = "Template1_UnifiedList",
            ["Features/Trade/PurchaseDocumentsListPage.razor"]  = "Template1_UnifiedList",
            ["Features/Trade/PurchasesAdvancedPage.razor"]      = "Template1_UnifiedList",
            ["Features/Trade/PurchasesPage.razor"]              = "Template1_UnifiedList",
            ["Features/Trade/SalesAdvancedPage.razor"]          = "Template1_UnifiedList",
            ["Features/Trade/SalesDocumentsListPage.razor"]     = "Template1_UnifiedList",
            ["Features/Trade/SalesPage.razor"]                  = "Template1_UnifiedList",

            // --- Template #2 & #3: Posted Voucher Read-Only & Draft Document Pages (4) ---
            ["Features/Finance/BankDocumentPage.razor"]         = "Template2_3_DocumentDetail",
            ["Features/Gl/GlVouchersPage.razor"]                = "Template2_3_DocumentDetail",
            ["Features/SupplyChain/LandedCostPage.razor"]       = "Template2_3_DocumentDetail",
            ["Features/Trade/PurchaseDocumentPage.razor"]       = "Template2_3_DocumentDetail",
            ["Features/Trade/SalesDocumentPage.razor"]          = "Template2_3_DocumentDetail",
            ["Features/Finance/BankReconDocPage.razor"]         = "Template2_3_DocumentDetail",
            ["Features/Operations/ServiceOrderDocPage.razor"]   = "Template2_3_DocumentDetail",
            ["Features/SupplyChain/AssemblyOrderDocPage.razor"] = "Template2_3_DocumentDetail",
            ["Features/SupplyChain/ProductionOrderDocPage.razor"] = "Template2_3_DocumentDetail",
            ["Features/SupplyChain/SubcontractOrderDocPage.razor"] = "Template2_3_DocumentDetail",
            ["Features/SupplyChain/TransferOrderDocPage.razor"] = "Template2_3_DocumentDetail",
            ["Features/Trade/FinanceChargeDocPage.razor"]       = "Template2_3_DocumentDetail",
            ["Features/Trade/PurchaseReceiptDocPage.razor"]     = "Template2_3_DocumentDetail",
            ["Features/Trade/PurchaseReturnDocPage.razor"]      = "Template2_3_DocumentDetail",
            ["Features/Trade/SalesReturnDocPage.razor"]         = "Template2_3_DocumentDetail",
            ["Features/Trade/SalesShipmentDocPage.razor"]       = "Template2_3_DocumentDetail",

            // --- Template #4: Master Data Card Pages (1 -> expanding to 15) ---
            ["Features/Trade/CustomerCardPage.razor"]           = "Template4_MasterCard",
            ["Features/Gl/GlAccountCardPage.razor"]             = "Template4_MasterCard",
            ["Features/Trade/VendorCardPage.razor"]             = "Template4_MasterCard",
            ["Features/Finance/BankAccountCardPage.razor"]      = "Template4_MasterCard",
            ["Features/SupplyChain/ItemCardPage.razor"]         = "Template4_MasterCard",
            ["Features/Finance/FixedAssetCardPage.razor"]       = "Template4_MasterCard",
            ["Features/Finance/TaxTypeCardPage.razor"]          = "Template4_MasterCard",
            ["Features/Foundation/CompanyInfoCardPage.razor"]   = "Template4_MasterCard",
            ["Features/Operations/ProjectCardPage.razor"]       = "Template4_MasterCard",
            ["Features/Operations/ResourceCardPage.razor"]      = "Template4_MasterCard",
            ["Features/Operations/ServiceContractCardPage.razor"] = "Template4_MasterCard",
            ["Features/Operations/ServiceItemCardPage.razor"]   = "Template4_MasterCard",
            ["Features/SupplyChain/ProductionBomCardPage.razor"] = "Template4_MasterCard",
            ["Features/SupplyChain/WorkCenterCardPage.razor"]   = "Template4_MasterCard",

            // --- Bespoke Category 1: Portal, Navigation & Auth / Tenant Console (5) ---
            ["Features/Home/HomePage.razor"]                    = "Bespoke_PortalAndAuth",
            ["Shell/SiteMapPage.razor"]                         = "Bespoke_PortalAndAuth",
            ["Features/Iam/LoginPage.razor"]                    = "Bespoke_PortalAndAuth",
            ["Features/Iam/BookOnboardingPage.razor"]           = "Bespoke_PortalAndAuth",
            ["Features/Iam/ConsolePage.razor"]                  = "Bespoke_PortalAndAuth",

            // --- Bespoke Category 2: Financial Statements, Aging & Analytical Matrices (4) ---
            ["Features/Gl/GlReportsPage.razor"]                 = "Bespoke_ReportingAnalytics",
            ["Features/Reporting/SubledgerReportsPage.razor"]   = "Bespoke_ReportingAnalytics",
            ["Features/Gl/GlAnalysisPage.razor"]                = "Bespoke_ReportingAnalytics",
            ["Features/Reporting/DatasetExplorerPage.razor"]    = "Bespoke_ReportingAnalytics",
            ["Features/Reporting/CustomReportsPage.razor"]      = "Bespoke_ReportingAnalytics",
            ["Features/Reporting/ReportCenterPage.razor"]       = "Bespoke_ReportingAnalytics",

            // --- Bespoke Category 3: Reconciliation, Period-End & Planning Workbenches (4) ---
            ["Features/Finance/PaymentReconPage.razor"]         = "Bespoke_Workbench",
            ["Features/Gl/GlClosePage.razor"]                   = "Bespoke_Workbench",
            ["Features/SupplyChain/MfgPlanningPage.razor"]      = "Bespoke_Workbench",
            ["Features/SupplyChain/WmsAdvancedPage.razor"]      = "Bespoke_Workbench",

            // --- Bespoke Category 4: Global Audit & Platform Operations (3) ---
            ["Features/Gl/FindEntriesPage.razor"]               = "Bespoke_PlatformAndAudit",
            ["Features/Foundation/GatewayAndEventsPage.razor"]  = "Bespoke_PlatformAndAudit",
            ["Features/Foundation/PlatformToolsPage.razor"]     = "Bespoke_PlatformAndAudit",
        };

        var discovered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in EnumerateAllWebRazorFiles())
        {
            var text = File.ReadAllText(file);
            if (!Regex.IsMatch(text, @"@page\s+""[^""]+"""))
                continue;

            var rel = Path.GetRelativePath(WebRoot, file).Replace('\\', '/');
            discovered.Add(rel);
        }

        var unclassified = discovered.Where(p => !classified.ContainsKey(p)).OrderBy(p => p).ToList();
        var stale = classified.Keys.Where(p => !discovered.Contains(p)).OrderBy(p => p).ToList();

        _output.WriteLine($"Total routable pages discovered: {discovered.Count} (Standard Templates: {classified.Values.Count(v => v.StartsWith("Template"))}, Bespoke: {classified.Values.Count(v => v.StartsWith("Bespoke"))})");

        Assert.True(unclassified.Count == 0,
            $"Unclassified @page file(s) found ({unclassified.Count}). Register each in CardAndLookupContractTests.Fail_SiteWide_EveryRoutablePageMustBeClassifiedIntoTemplateOrBespoke:\n"
            + string.Join("\n", unclassified));

        Assert.True(stale.Count == 0,
            $"Stale @page entries in architectural registry ({stale.Count}) no longer exist on disk:\n"
            + string.Join("\n", stale));
    }

    // =========================================================================
    // PART B — FULL INVENTORY BURNDOWN (Severity = Warn)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "MasterCardMigration")]
    public void Warn_Inventory_Tier1CoreMasterDataCards_All6MustUseMasterCardShell()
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
                && File.ReadAllText(f).Contains("<MasterCardShell", StringComparison.Ordinal));

            if (match != null)
                done.Add($"{name} ({entity}) [{Path.GetRelativePath(WebRoot, match)}]");
            else
                pending.Add($"{name} ({entity}) -> create *{hint}Page.razor on <MasterCardShell>");
        }

        ReportBurndown("Tier-1 Core Financial Master Data Cards (6)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "MasterCardMigration")]
    public void Warn_Inventory_Tier2OperationalAndTier3SingletonCards_Burndown()
    {
        (string Name, string Entity, string FileHint)[] tier2And3Cards =
        [
            // Tier-2 Operational & Manufacturing Cards (6)
            ("Project Card",           "Project",          "ProjectCard"),
            ("Resource Card",          "Resource",         "ResourceCard"),
            ("Service Item Card",      "ServiceItem",      "ServiceItemCard"),
            ("Service Contract Card",  "ServiceContract",  "ServiceContractCard"),
            ("Work Center Card",       "WorkCenter",       "WorkCenterCard"),
            ("Production BOM Card",    "ProductionBom",    "ProductionBomCard"),
            // Tier-3 Singleton / Tax Cards (3)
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
                && File.ReadAllText(f).Contains("<MasterCardShell", StringComparison.Ordinal));

            if (match != null)
                done.Add($"{name} ({entity}) [{Path.GetRelativePath(WebRoot, match)}]");
            else
                pending.Add($"{name} ({entity}) -> migrate to <MasterCardShell>");
        }

        ReportBurndown("Tier-2 Operational & Tier-3 Singleton Cards (9)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "LookupDialogMigration")]
    public void Warn_Inventory_LightweightLookupCodeTables_MustUseLookupDialogShell()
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
                && File.ReadAllText(f).Contains("<LookupDialogShell", StringComparison.Ordinal));

            if (match != null)
                done.Add($"{name} ({entity}) [{Path.GetRelativePath(WebRoot, match)}]");
            else
                pending.Add($"{name} ({entity}) -> create {hint}.razor on <LookupDialogShell>");
        }

        ReportBurndown("Lightweight Code / Dictionary Lookup Modals (13)", done, pending);
    }
}
