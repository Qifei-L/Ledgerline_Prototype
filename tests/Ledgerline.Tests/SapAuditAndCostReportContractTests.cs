using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Strict Red-Light Contract &amp; TDD Tests for SAP Audit &amp; Cost Report Coverage:
///   1. Fail Gate (Existing): Already-implemented cost/CO and profitability capabilities
///      (COGS Split, Budget vs Actual w/ VariancePct, Project Profitability, Multi-Level
///      Standard Cost Rollup, Dimension Balance, GL Budget vs Actual) must remain registered.
///   2. Fail Gate (SAP Goal 1): Cost Variance &amp; Margin-% Reports (KKBC_ORD, KSB1/S_ALR_87013611,
///      KE30, and ProjectProfitabilityRow.GrossMarginPct).
///   3. Fail Gate (SAP Goal 2): Core Audit &amp; Historical Cutoff Reports (FBL5N/FBL1N,
///      RFBELJ00, MB5B, and FAGL_FCV).
///
/// Unimplemented SAP audit and cost reports MUST fail red until genuinely implemented.
/// </summary>
public sealed class SapAuditAndCostReportContractTests
{
    private readonly ITestOutputHelper _output;

    public SapAuditAndCostReportContractTests(ITestOutputHelper output) => _output = output;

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

    private static string? FindRouteOrMethod(
        IEnumerable<(string RelPath, string Text)> files,
        string routeSlug,
        string methodName,
        string? requiredSymbol = null)
        => FindRouteOrMethod(files, [routeSlug], methodName, requiredSymbol);

    private static string? FindRouteOrMethod(
        IEnumerable<(string RelPath, string Text)> files,
        string[] routeSlugs,
        string methodName,
        string? requiredSymbol = null)
    {
        var slugPattern = string.Join("|", routeSlugs.Select(Regex.Escape));
        var routePattern = new Regex(
            $@"Map(?:Get|Post|Put|Delete|Patch)\s*\(\s*""[^""]*(?:{slugPattern})[^""]*""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var methodPattern = new Regex(
            $@"\b{Regex.Escape(methodName)}\s*\(",
            RegexOptions.CultureInvariant);

        foreach (var (rel, text) in files)
        {
            if (!routePattern.IsMatch(text) && !methodPattern.IsMatch(text))
                continue;
            if (requiredSymbol == null || text.Contains(requiredSymbol, StringComparison.Ordinal))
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

    private static bool RecordContainsField(string text, string recordName, string fieldName)
    {
        var pattern = new Regex(
            $@"record\s+{Regex.Escape(recordName)}\s*\([^)]*\b{Regex.Escape(fieldName)}\b[^)]*\)",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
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
            $"[SAP AUDIT & COST REPORT CONTRACT FAIL] {goalTitle} is missing {pendingItems.Count}/{total} required report(s):\n"
            + string.Join("\n", pendingItems));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SapCostAndAuditReports")]
    [Trait("Source", "SapAuditReports")]
    [Trait("Tier", "Baseline")]
    public void Fail_ExistingCostAndProfitabilityCapabilities_MustRemainRegistered()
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
                missing.Add($"{module}/{file}: missing symbol \"{symbol}\"");
        }

        // Reporting/ReportingParityOps.cs: /cogs-split and CogsSplitRow
        RequireRoute("Reporting", "ReportingExportAndCustomOps.cs", "/cogs-split");
        RequireSymbol("Reporting", "ReportingExportAndCustomOps.cs", "CogsSplitRow");

        // Reporting/ExtendedSqlReports.cs: BudgetVsActualRow w/ VariancePct, and ProjectProfitabilityRow
        var extSqlText = ReadModuleFile("Reporting", "ExtendedSqlReports.cs");
        if (!RecordContainsField(extSqlText, "BudgetVsActualRow", "VariancePct"))
            missing.Add("Reporting/ExtendedSqlReports.cs: missing BudgetVsActualRow with VariancePct");
        if (!extSqlText.Contains("record ProjectProfitabilityRow", StringComparison.Ordinal))
            missing.Add("Reporting/ExtendedSqlReports.cs: missing record \"ProjectProfitabilityRow\"");

        // Mfg/MfgAdvancedOps.cs: /items/{itemId:int}/cost-rollup and CalculateStandardCostRollupAsync
        RequireRoute("Mfg", "MfgAdvancedOps.cs", "/items/{itemId:int}/cost-rollup");
        RequireSymbol("Mfg", "MfgAdvancedOps.cs", "CalculateStandardCostRollupAsync");

        // Gl/GlEndpoints.cs: /by-dimension and /budget-vs-actual
        RequireRoute("Gl", "GlEndpoints.cs", "/by-dimension");
        RequireRoute("Gl", "GlEndpoints.cs", "/budget-vs-actual");

        _output.WriteLine($"Verified existing cost & profitability capabilities across 4 module files (missing: {missing.Count}).");
        Assert.True(
            missing.Count == 0,
            $"Existing cost/profitability capability regression(s) ({missing.Count}):\n" + string.Join("\n", missing));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SapCostAndAuditReports")]
    [Trait("Source", "SapAuditReports")]
    [Trait("Priority", "P1")]
    public void Fail_SapGoal1_CostVarianceAndMarginPctReports_MustBeImplemented()
    {
        var done = new List<string>();
        var pending = new List<string>();

        // 1. Production Order Cost & Variance (KKBC_ORD)
        var prodVarHit = FindRouteOrMethod(
            ReadModuleCsFiles("Mfg", "Reporting"),
            "production-cost-variance",
            "GetProductionCostVarianceAsync");
        if (prodVarHit != null)
            done.Add($"Production Order Cost & Variance (KKBC_ORD) [{prodVarHit}: production-cost-variance / GetProductionCostVarianceAsync]");
        else
            pending.Add("Production Order Cost & Variance (KKBC_ORD) (add production-cost-variance route or GetProductionCostVarianceAsync in Mfg/ or Reporting/)");

        // 2. Cost Center / Dimension Budget vs Actual with VariancePct (KSB1 / S_ALR_87013611)
        var dimBvaHit = FindRouteOrMethod(
            ReadModuleCsFiles("Gl", "Reporting"),
            "dimension-budget-variance",
            "GetDimensionBudgetVarianceAsync",
            requiredSymbol: "VariancePct");
        if (dimBvaHit != null)
            done.Add($"Cost Center / Dimension Budget vs Actual w/ VariancePct (KSB1 / S_ALR_87013611) [{dimBvaHit}: dimension-budget-variance / GetDimensionBudgetVarianceAsync + VariancePct]");
        else
            pending.Add("Cost Center / Dimension Budget vs Actual (KSB1 / S_ALR_87013611) (add dimension-budget-variance route or GetDimensionBudgetVarianceAsync with VariancePct in Gl/ or Reporting/)");

        // 3. Multi-Dimensional Gross Margin / CO-PA with GrossMarginPct (KE30)
        var copaHit = FindRouteOrMethod(
            ReadModuleCsFiles("Reporting"),
            ["gross-margin", "profitability-analysis"],
            "GetGrossMarginAnalysisAsync",
            requiredSymbol: "GrossMarginPct");
        if (copaHit != null)
            done.Add($"Multi-Dimensional Gross Margin / CO-PA w/ GrossMarginPct (KE30) [{copaHit}: gross-margin / profitability-analysis / GetGrossMarginAnalysisAsync + GrossMarginPct]");
        else
            pending.Add("Multi-Dimensional Gross Margin / CO-PA (KE30) (add gross-margin or profitability-analysis route or GetGrossMarginAnalysisAsync with GrossMarginPct in Reporting/)");

        // 4. ProjectProfitabilityRow includes GrossMarginPct in Reporting/ExtendedSqlReports.cs
        var extSqlText = ReadModuleFile("Reporting", "ExtendedSqlReports.cs");
        if (RecordContainsField(extSqlText, "ProjectProfitabilityRow", "GrossMarginPct"))
            done.Add("ProjectProfitabilityRow.GrossMarginPct [Reporting/ExtendedSqlReports.cs]");
        else
            pending.Add("ProjectProfitabilityRow.GrossMarginPct (add GrossMarginPct metric to ProjectProfitabilityRow in Reporting/ExtendedSqlReports.cs)");

        AssertGoalComplete("SAP Goal 1 — Cost Variance & Margin-% Reports (4)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SapCostAndAuditReports")]
    [Trait("Source", "SapAuditReports")]
    [Trait("Priority", "P1")]
    public void Fail_SapGoal2_CoreAuditAndHistoricalCutoffReports_MustBeImplemented()
    {
        var done = new List<string>();
        var pending = new List<string>();

        // 1. Historical Key-Date Open Items (FBL5N / FBL1N)
        var openItemsHit = FindRouteOrMethod(
            ReadModuleCsFiles("Sales", "Purchases", "Reporting"),
            "open-items-as-of",
            "GetOpenItemsAsOfAsync");
        if (openItemsHit != null)
            done.Add($"Historical Key-Date Open Items (FBL5N / FBL1N) [{openItemsHit}: open-items-as-of / GetOpenItemsAsOfAsync]");
        else
            pending.Add("Historical Key-Date Open Items (FBL5N / FBL1N) (add open-items-as-of route or GetOpenItemsAsOfAsync in Sales/, Purchases/, or Reporting/)");

        // 2. Compact Document Journal (RFBELJ00)
        var docJournalHit = FindRouteOrMethod(
            ReadModuleCsFiles("Gl", "Reporting"),
            "document-journal",
            "GetDocumentJournalAsync");
        if (docJournalHit != null)
            done.Add($"Compact Document Journal (RFBELJ00) [{docJournalHit}: document-journal / GetDocumentJournalAsync]");
        else
            pending.Add("Compact Document Journal (RFBELJ00) (add document-journal route or GetDocumentJournalAsync in Gl/ or Reporting/)");

        // 3. Historical Stock Balance Rollforward (MB5B)
        var stockRollHit = FindRouteOrMethod(
            ReadModuleCsFiles("Inventory", "Reporting"),
            "stock-rollforward",
            "GetStockRollforwardAsync");
        if (stockRollHit != null)
            done.Add($"Historical Stock Balance Rollforward (MB5B) [{stockRollHit}: stock-rollforward / GetStockRollforwardAsync]");
        else
            pending.Add("Historical Stock Balance Rollforward (MB5B) (add stock-rollforward route or GetStockRollforwardAsync in Inventory/ or Reporting/)");

        // 4. FX Revaluation Audit Schedule (FAGL_FCV)
        var fxRevalHit = FindRouteOrMethod(
            ReadModuleCsFiles("Gl", "Reporting"),
            "fx-revaluation-report",
            "GetFxRevaluationReportAsync");
        if (fxRevalHit != null)
            done.Add($"FX Revaluation Audit Schedule (FAGL_FCV) [{fxRevalHit}: fx-revaluation-report / GetFxRevaluationReportAsync]");
        else
            pending.Add("FX Revaluation Audit Schedule (FAGL_FCV) (add fx-revaluation-report route or GetFxRevaluationReportAsync in Gl/ or Reporting/)");

        AssertGoalComplete("SAP Goal 2 — Core Audit & Historical Cutoff Reports (4)", done, pending);
    }
}
