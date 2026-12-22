using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Strict Red-Light Contract &amp; TDD Tests for Business Central (BC) Audit Report Coverage:
///   1. Fail Gate (Existing): All already-implemented backend audit, reconciliation, analytics, GL,
///      and partner statement routes/methods must remain registered.
///   2. Fail Gate (Goal 1): 5-Way Subledger-to-GL Reconciliation (Bank, Inventory, AR, AP, FA).
///   3. Fail Gate (Goal 2): Trade Accrual / Uninvoiced Cutoff Reports (Shipped Not Invoiced,
///      Received Not Invoiced).
///   4. Fail Gate (Goal 3): Subledger Trial Balances &amp; Tax/FA Detail Reports (Customer TB,
///      Vendor TB, VAT Statement, FA Projected Value).
///
/// Unimplemented BC audit reports MUST fail red until genuinely implemented.
/// </summary>
public sealed class BcAuditReportCoverageContractTests
{
    private readonly ITestOutputHelper _output;

    public BcAuditReportCoverageContractTests(ITestOutputHelper output) => _output = output;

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

    private static string ModulesRoot => Path.Combine(FindRepoRoot(), "src", "Ledgerline.Modules");

    private static string ReadModuleFile(params string[] relParts)
    {
        var fullPath = Path.Combine([ModulesRoot, .. relParts]);
        return File.ReadAllText(fullPath);
    }

    private static IEnumerable<(string RelPath, string Text)> ReadModuleCsFiles(params string[] moduleNames)
    {
        var dirs = moduleNames.Length > 0
            ? moduleNames.Select(m => Path.Combine(ModulesRoot, m)).Where(Directory.Exists)
            : [ModulesRoot];

        foreach (var dir in dirs)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(ModulesRoot, file);
                if (rel.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || rel.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || rel.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return (rel, File.ReadAllText(file));
            }
        }
    }

    /// <summary>
    /// Matches an actual Minimal API route registration or async service method name
    /// (avoiding false positives from plain error-message strings such as
    /// "shipped-not-invoiced." in SalesService.cs / PurchasesService.cs).
    /// </summary>
    private static string? FindRouteOrMethod(
        IEnumerable<(string RelPath, string Text)> files,
        string routeSlug,
        string methodName)
    {
        var routePattern = new Regex(
            $@"Map(?:Get|Post|Put|Delete|Patch)\s*\(\s*""[^""]*{Regex.Escape(routeSlug)}[^""]*""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var methodPattern = new Regex(
            $@"\b{Regex.Escape(methodName)}\s*\(",
            RegexOptions.CultureInvariant);

        foreach (var (rel, text) in files)
        {
            if (routePattern.IsMatch(text) || methodPattern.IsMatch(text))
                return rel;
        }

        return null;
    }

    private static bool HasRoute(string text, string route)
    {
        var pattern = new Regex(
            $@"Map(?:Get|Post|Put|Delete|Patch)\s*\(\s*""{Regex.Escape(route)}""",
            RegexOptions.CultureInvariant);
        return pattern.IsMatch(text);
    }

    private void AssertGoalComplete(string goalTitle, List<string> doneItems, List<string> pendingItems)
    {
        var total = doneItems.Count + pendingItems.Count;
        _output.WriteLine($"=== {goalTitle}: {doneItems.Count}/{total} DONE ===");
        foreach (var d in doneItems)
            _output.WriteLine($"  [DONE]    {d}");
        foreach (var p in pendingItems)
            _output.WriteLine($"  [MISSING] {p}");

        Assert.True(
            pendingItems.Count == 0,
            $"[BC AUDIT REPORT CONTRACT FAIL] {goalTitle} is missing {pendingItems.Count}/{total} required report(s):\n"
            + string.Join("\n", pendingItems));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BcAuditReports")]
    [Trait("Source", "BcAuditReports")]
    [Trait("Tier", "Baseline")]
    public void Fail_ExistingBackendAuditAndAnalyticsReports_MustRemainRegisteredInEndpoints()
    {
        var missing = new List<string>();

        void RequireRoute(string module, string file, string route)
        {
            var text = ReadModuleFile(module, file);
            if (!HasRoute(text, route))
                missing.Add($"{module}/{file}: missing route registration \"{route}\"");
        }

        void RequireSymbol(string module, string file, string symbol)
        {
            var text = ReadModuleFile(module, file);
            if (!text.Contains(symbol, StringComparison.Ordinal))
                missing.Add($"{module}/{file}: missing method \"{symbol}\"");
        }

        // Bank
        RequireRoute("Bank", "BankEndpoints.cs", "/gl-reconciliation");

        // Inventory
        RequireRoute("Inventory", "InventoryCatalogAndAnalyticsOps.cs", "/gl-reconciliation");
        RequireRoute("Inventory", "InventoryCatalogAndAnalyticsOps.cs", "/aging");
        RequireRoute("Inventory", "InventoryCatalogAndAnalyticsOps.cs", "/stock-card/{itemId:int}");
        RequireRoute("Inventory", "InventoryCatalogAndAnalyticsOps.cs", "/expiring-lots");

        // Reporting
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/cash-flow");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/comparative-pnl");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/vat-return");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/wht-summary");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/ar-aging");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/ap-aging");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/bank-position");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/asset-register");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/asset-rollforward");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/inventory-valuation");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/inventory-movements");
        RequireRoute("Reporting", "ReportingEndpoints.cs", "/find-entries");

        // Reporting Parity
        RequireRoute("Reporting", "ReportingExportAndCustomOps.cs", "/cogs-split");
        RequireRoute("Reporting", "ReportingExportAndCustomOps.cs", "/definitions");
        RequireRoute("Reporting", "ReportingExportAndCustomOps.cs", "/run/{code}");

        // GL
        RequireRoute("Gl", "GlEndpoints.cs", "/trial-balance");
        RequireRoute("Gl", "GlEndpoints.cs", "/detail-ledger/{accountId:int}");
        RequireRoute("Gl", "GlEndpoints.cs", "/income-statement");
        RequireRoute("Gl", "GlEndpoints.cs", "/balance-sheet");
        RequireRoute("Gl", "GlEndpoints.cs", "/by-dimension");
        RequireRoute("Gl", "GlEndpoints.cs", "/budget-vs-actual");

        // Partner Statements
        RequireSymbol("Sales", "SalesPartnerAndArOps.cs", "GetCustomerStatementAsync");
        RequireSymbol("Purchases", "PurchasesPartnerAndApOps.cs", "GetVendorStatementAsync");
        RequireSymbol("Purchases", "PurchasesPartnerAndApOps.cs", "GetRemittanceAdviceAsync");

        _output.WriteLine($"Verified existing BC audit/analytics routes & methods across 7 module files (missing: {missing.Count}).");
        Assert.True(missing.Count == 0,
            $"Existing backend audit/analytics report regression(s) ({missing.Count}):\n" + string.Join("\n", missing));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BcAuditReports")]
    [Trait("Source", "BcAuditReports")]
    [Trait("Priority", "P1")]
    public void Fail_Goal1_FiveWaySubledgerToGlReconciliation_MustBeImplemented()
    {
        var done = new List<string>();
        var pending = new List<string>();

        // 1. Bank-to-GL
        var bankText = ReadModuleFile("Bank", "BankEndpoints.cs");
        if (HasRoute(bankText, "/gl-reconciliation"))
            done.Add("Bank-to-GL [Bank/BankEndpoints.cs: /gl-reconciliation]");
        else
            pending.Add("Bank-to-GL (add /gl-reconciliation route in Bank/BankEndpoints.cs)");

        // 2. Inventory-to-GL
        var invText = ReadModuleFile("Inventory", "InventoryCatalogAndAnalyticsOps.cs");
        if (HasRoute(invText, "/gl-reconciliation"))
            done.Add("Inventory-to-GL [Inventory/InventoryCatalogAndAnalyticsOps.cs: /gl-reconciliation]");
        else
            pending.Add("Inventory-to-GL (add /gl-reconciliation route in Inventory/InventoryCatalogAndAnalyticsOps.cs)");

        // 3. AR-to-GL (Sales or Reporting)
        var arHit = FindRouteOrMethod(
            ReadModuleCsFiles("Sales", "Reporting"),
            "ar-gl-reconciliation",
            "GetArGlReconciliationAsync");
        if (arHit != null)
            done.Add($"AR-to-GL [{arHit}: ar-gl-reconciliation / GetArGlReconciliationAsync]");
        else
            pending.Add("AR-to-GL (add ar-gl-reconciliation route or GetArGlReconciliationAsync in Sales/ or Reporting/)");

        // 4. AP-to-GL (Purchases or Reporting)
        var apHit = FindRouteOrMethod(
            ReadModuleCsFiles("Purchases", "Reporting"),
            "ap-gl-reconciliation",
            "GetApGlReconciliationAsync");
        if (apHit != null)
            done.Add($"AP-to-GL [{apHit}: ap-gl-reconciliation / GetApGlReconciliationAsync]");
        else
            pending.Add("AP-to-GL (add ap-gl-reconciliation route or GetApGlReconciliationAsync in Purchases/ or Reporting/)");

        // 5. FA-to-GL (Assets or Reporting)
        var faHit = FindRouteOrMethod(
            ReadModuleCsFiles("Assets", "Reporting"),
            "fa-gl-reconciliation",
            "GetFaGlReconciliationAsync");
        if (faHit != null)
            done.Add($"FA-to-GL [{faHit}: fa-gl-reconciliation / GetFaGlReconciliationAsync]");
        else
            pending.Add("FA-to-GL (add fa-gl-reconciliation route or GetFaGlReconciliationAsync in Assets/ or Reporting/)");

        AssertGoalComplete("Goal 1 — Subledger-to-GL Reconciliation (5)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BcAuditReports")]
    [Trait("Source", "BcAuditReports")]
    [Trait("Priority", "P1")]
    public void Fail_Goal2_TradeAccrualUninvoicedCutoffReports_MustBeImplemented()
    {
        var done = new List<string>();
        var pending = new List<string>();
        var allModules = ReadModuleCsFiles().ToList();

        // 1. Sales Shipped Not Invoiced
        var shippedHit = FindRouteOrMethod(allModules, "shipped-not-invoiced", "GetShippedNotInvoicedAsync");
        if (shippedHit != null)
            done.Add($"Sales Shipped Not Invoiced [{shippedHit}: shipped-not-invoiced / GetShippedNotInvoicedAsync]");
        else
            pending.Add("Sales Shipped Not Invoiced (add shipped-not-invoiced route or GetShippedNotInvoicedAsync)");

        // 2. Purchases Received Not Invoiced
        var receivedHit = FindRouteOrMethod(allModules, "received-not-invoiced", "GetReceivedNotInvoicedAsync");
        if (receivedHit != null)
            done.Add($"Purchases Received Not Invoiced [{receivedHit}: received-not-invoiced / GetReceivedNotInvoicedAsync]");
        else
            pending.Add("Purchases Received Not Invoiced (add received-not-invoiced route or GetReceivedNotInvoicedAsync)");

        AssertGoalComplete("Goal 2 — Trade Accrual / Uninvoiced Cutoff Reports (2)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BcAuditReports")]
    [Trait("Source", "BcAuditReports")]
    [Trait("Priority", "P1")]
    public void Fail_Goal3_SubledgerTrialBalancesAndTaxDetailReports_MustBeImplemented()
    {
        var done = new List<string>();
        var pending = new List<string>();
        var allModules = ReadModuleCsFiles().ToList();

        (string Name, string RouteSlug, string MethodName)[] checks =
        [
            ("Customer Trial Balance", "customer-trial-balance", "GetCustomerTrialBalanceAsync"),
            ("Vendor Trial Balance", "vendor-trial-balance", "GetVendorTrialBalanceAsync"),
            ("VAT Statement / Register Detail", "vat-statement", "GetVatStatementAsync"),
            ("FA Projected Value", "projected-value", "GetProjectedValueAsync"),
        ];

        foreach (var (name, routeSlug, methodName) in checks)
        {
            var hit = FindRouteOrMethod(allModules, routeSlug, methodName);
            if (hit != null)
                done.Add($"{name} [{hit}: {routeSlug} / {methodName}]");
            else
                pending.Add($"{name} (add {routeSlug} route or {methodName})");
        }

        AssertGoalComplete("Goal 3 — Subledger Trial Balances & Tax/FA Detail Reports (4)", done, pending);
    }
}
