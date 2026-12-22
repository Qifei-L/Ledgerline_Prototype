using Ledgerline.Core.Persistence;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Reporting;
using Npgsql;
using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// Permanent contract + live PostgreSQL SQL smoke tests for the Bespoke Report Center (/reports)
/// and the 16 BC &amp; SAP audit, reconciliation, historical cutoff, and cost reports.
/// </summary>
[Collection("Postgres")]
public sealed class ReportCenterContractTests
{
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

    private static string ReadWeb(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Ledgerline.Web", relPath));

    private static string ResolveConnStr()
    {
        var raw = Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? Environment.GetEnvironmentVariable("LEDGERLINE_TEST_PG")
            ?? "Host=127.0.0.1;Port=5439;Database=ledgerline_wave1;Username=postgres";
        if (!raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
            return raw;
        var uri = new Uri(raw);
        var userInfo = uri.UserInfo.Split(':');
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : "postgres",
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : ""
        }.ConnectionString;
    }

    [Fact]
    [Trait("Area", "ReportCenter")]
    public void ReportCenter_BespokeShell_HasRouteCategoriesPaperPreviewExportAndInbox()
    {
        var page = ReadWeb(Path.Combine("Features", "Reporting", "ReportCenterPage.razor"));
        var css = ReadWeb(Path.Combine("wwwroot", "bc-shell.css"));
        var nav = ReadWeb(Path.Combine("Features", "Reporting", "ReportingNav.cs"));

        // 1. Dedicated route & navigation
        Assert.Contains("@page \"/reports\"", page, StringComparison.Ordinal);
        Assert.Contains("\"/reports\"", nav, StringComparison.Ordinal);

        // 2. Uses Template #6 pure read-only PaperReportRenderer (not UnifiedListShell)
        Assert.Contains("<PaperReportRenderer", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<UnifiedListShell", page, StringComparison.Ordinal);

        // 3. Six audit categories present (5 catalog + Custom/Inbox)
        foreach (var cat in new[] { "statutory", "reconciliation", "subledger", "tax", "cost", "inbox" })
            Assert.Contains($"\"{cat}\"", page, StringComparison.Ordinal);

        // 4. All 16 BC & SAP audit/cost report keys wired in ReportCenter
        foreach (var key in new[]
        {
            "ar-gl-reconciliation",
            "ap-gl-reconciliation",
            "fa-gl-reconciliation",
            "shipped-not-invoiced",
            "received-not-invoiced",
            "customer-trial-balance",
            "vendor-trial-balance",
            "vat-statement",
            "projected-value",
            "production-cost-variance",
            "dimension-budget-variance",
            "gross-margin",
            "open-items-as-of",
            "document-journal",
            "stock-rollforward",
            "fx-revaluation-report",
        })
        {
            Assert.Contains($"\"{key}\"", page, StringComparison.Ordinal);
        }

        // 5. Unified parameter bar, search, favorites, print, CSV export, and zero inline style sprawl
        Assert.Contains("ll-rc-search-input", page, StringComparison.Ordinal);
        Assert.Contains("ToggleFavorite", page, StringComparison.Ordinal);
        Assert.Contains("ExportCsvAsync", page, StringComparison.Ordinal);
        Assert.Contains("window.print", page, StringComparison.Ordinal);
        Assert.DoesNotContain("style=\"", page, StringComparison.Ordinal);

        // 6. Design-token CSS registered in bc-shell.css
        Assert.Contains(".ll-rc-shell", css, StringComparison.Ordinal);
        Assert.Contains(".ll-rc-sidebar", css, StringComparison.Ordinal);
        Assert.Contains(".ll-rc-params", css, StringComparison.Ordinal);

        // 7. Full-bleed edge-to-edge white canvas for Report Center Catalog & Home (no left/right gray strips)
        Assert.Contains(".ll-w1-canvas:has(.ll-rc-shell-catalog)", css, StringComparison.Ordinal);
        Assert.Contains(".ll-w1-canvas:has(.ll-rc-cues)", css, StringComparison.Ordinal);

        // 8. Pure 2-layer gray-desk + white-paper layout for Report Center preview & all standalone ReportPaperShell pages
        Assert.Contains(".ll-w1-canvas:has(.ll-rc-shell-preview)", css, StringComparison.Ordinal);
        Assert.Contains(".ll-w1-canvas:has(.ll-rep-stage)", css, StringComparison.Ordinal);

        // 9. Pure black-and-white lines & numbers inside PaperReportRenderer (zero gray background fills)
        var appCss = ReadWeb(Path.Combine("wwwroot", "app.css"));
        foreach (var selector in new[] { ".ll-rep-table thead th {", ".ll-rep-table tbody tr.sec-sub td {", ".ll-rep-table tfoot tr.grand td {" })
        {
            var idx = appCss.IndexOf(selector, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"Missing CSS rule: {selector}");
            var close = appCss.IndexOf('}', idx);
            var block = appCss[idx..close];
            Assert.Contains("background: transparent;", block, StringComparison.Ordinal);
            Assert.DoesNotContain("var(--ll-surface-subtle)", block, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Area", "ReportCenter")]
    public async Task ReportCenter_All16AuditAndCostSqlReports_ExecuteCleanlyAgainstLivePostgres()
    {
        var connStr = ResolveConnStr();
        var factory = new PostgresBookContextFactory(
            new PersistenceOptions { ConnectionString = connStr },
            [],
            [],
            []);
        var svc = new ReportingService(factory);
        var caller = new CallerContext(
            1, "audit-smoke@ledgerline.local", "Audit Smoke",
            1, "demo", "book_demo", "Demo Book", "USD", true, "ADMIN", false);

        var from = new DateOnly(2025, 1, 1);
        var to = new DateOnly(2026, 12, 31);
        var asOf = to;
        var projectTo = new DateOnly(2027, 12, 31);

        var arRecon = await svc.GetArGlReconciliationAsync(caller, asOf);
        Assert.Equal("AR", arRecon.Subledger);

        var apRecon = await svc.GetApGlReconciliationAsync(caller, asOf);
        Assert.Equal("AP", apRecon.Subledger);

        var faRecon = await svc.GetFaGlReconciliationAsync(caller, asOf, "COMPANY");
        Assert.Equal("FA", faRecon.Subledger);

        Assert.NotNull(await svc.GetShippedNotInvoicedAsync(caller, asOf));
        Assert.NotNull(await svc.GetReceivedNotInvoicedAsync(caller, asOf));
        Assert.NotNull(await svc.GetCustomerTrialBalanceAsync(caller, from, to));
        Assert.NotNull(await svc.GetVendorTrialBalanceAsync(caller, from, to));
        Assert.NotNull(await svc.GetVatStatementAsync(caller, from, to));
        Assert.NotNull(await svc.GetProjectedValueAsync(caller, asOf, projectTo, "COMPANY"));
        Assert.NotNull(await svc.GetProductionCostVarianceAsync(caller, from, to));
        Assert.NotNull(await svc.GetDimensionBudgetVarianceAsync(caller, "DEFAULT", "DEPT", from, to));
        Assert.NotNull(await svc.GetGrossMarginAnalysisAsync(caller, from, to));
        Assert.NotNull(await svc.GetOpenItemsAsOfAsync(caller, "ALL", asOf));
        Assert.NotNull(await svc.GetDocumentJournalAsync(caller, from, to));
        Assert.NotNull(await svc.GetStockRollforwardAsync(caller, from, to));
        Assert.NotNull(await svc.GetFxRevaluationReportAsync(caller, from, to));
    }
}
