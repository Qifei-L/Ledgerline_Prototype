using System.Text.Json;
using System.Text.RegularExpressions;
using Ledgerline.Modules.Reporting;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Unified List (Document List + Ledger List), Site-Wide SqlFilterPopover, Live PostgreSQL
/// SqlDatasetEngine Runtime Verification, and Read-Only Vouchered Document (PostedDocShell)
/// Contract &amp; Migration Burndown Tests.
///
/// Two tiers (matching UiConformanceTests):
///   - [Trait("Severity", "Fail")] : Hard contract gates + anti-footgun guards + live PostgreSQL
///                                   SQL/operator/GROUP BY execution tests across all registered datasets.
///   - [Trait("Severity", "Warn")] : Per-item migration burndown checklist across the full Document &amp; Ledger
///                                   inventory (with multi-tab false-positive guards). Set UI_CONFORMANCE_STRICT=1
///                                   to fail on any pending migration item.
///
/// Run scoreboard:
///   dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "FullyQualifiedName~UnifiedListAndDocumentContractTests" --logger "console;verbosity=detailed"
/// </summary>
[Collection("Postgres")]
public sealed class UnifiedListAndDocumentContractTests
{
    private readonly ITestOutputHelper _output;

    public UnifiedListAndDocumentContractTests(ITestOutputHelper output) => _output = output;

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
    private static string ReadModules(string relPath) => File.ReadAllText(Path.Combine(ModulesRoot, relPath));

    private static IEnumerable<string> EnumerateFeatureRazorPages() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Features"), "*.razor", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);

    private static string RelWeb(string fullPath) => Path.GetRelativePath(WebRoot, fullPath);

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
            Assert.Fail($"[STRICT MIGRATION GATE] {sectionName} still has {pendingItems.Count}/{total} pending item(s):\n"
                + string.Join("\n", pendingItems));
        }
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
            "Live PostgreSQL test requires at least one provisioned 'book_*' schema.");

        await using var setPath = new NpgsqlCommand($"SET search_path TO \"{schema}\", public", conn);
        await setPath.ExecuteNonQueryAsync();
        return (conn, schema!);
    }

    // =========================================================================
    // PART A — HARD CONTRACT GATES & ANTI-FOOTGUN GUARDS (Severity = Fail)
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedList")]
    public void Fail_SqlFilterPopover_ComponentContract()
    {
        var popoverPath = Path.Combine(WebRoot, "Shared", "SqlFilterPopover.razor");
        Assert.True(File.Exists(popoverPath), "Shared/SqlFilterPopover.razor must exist as the site-wide filter component.");

        var text = File.ReadAllText(popoverPath);

        // 1. Anchored wide popover with Escape close
        Assert.Contains("<MudPopover", text, StringComparison.Ordinal);
        Assert.Contains("ll-sql-filter-pop", text, StringComparison.Ordinal);
        Assert.Contains("Escape", text, StringComparison.Ordinal);

        // 2. Four core native-SQL sections
        Assert.Contains("Date Range", text, StringComparison.Ordinal);
        Assert.Contains("Quick Views", text, StringComparison.Ordinal);
        Assert.Contains("SQL WHERE", text, StringComparison.Ordinal);
        Assert.Contains("SQL Group By", text, StringComparison.Ordinal);

        // 3. Full 6-operator SQL support
        foreach (var op in new[] { "\"eq\"", "\"neq\"", "\"gte\"", "\"lte\"", "\"contains\"", "\"in\"" })
            Assert.Contains(op, text, StringComparison.Ordinal);

        // 4. Schema-driven parameters + active removable chips + apply/reset actions
        Assert.Contains("DatasetSchemaInfo?", text, StringComparison.Ordinal);
        Assert.Contains("AppliedRules", text, StringComparison.Ordinal);
        Assert.Contains("GroupByField", text, StringComparison.Ordinal);
        Assert.Contains("Apply Filters", text, StringComparison.Ordinal);
        Assert.Contains("Reset all", text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedList")]
    public void Fail_SqlFilterPopover_SiteWideBindingAntiFootgunGuard()
    {
        // Scans EVERY feature Razor page that adopts <SqlFilterPopover> to catch real Blazor bugs:
        //   1. Passing literal string GroupByField="_foo" instead of GroupByField="@_foo"
        //   2. Missing required Schema=, AppliedRules=, or OnApply= bindings (empty shell)
        //   3. Passing literal string instead of C# expression on Schema/AppliedRules/OnApply
        var tagRx = new Regex(@"<SqlFilterPopover\b[\s\S]*?/>", RegexOptions.Compiled);
        var literalGroupByRx = new Regex(@"\bGroupByField\s*=\s*""(?!@)[^""]+""", RegexOptions.Compiled);

        var violations = new List<string>();
        foreach (var file in EnumerateFeatureRazorPages())
        {
            var text = File.ReadAllText(file);
            foreach (Match m in tagRx.Matches(text))
            {
                var tag = m.Value;
                if (literalGroupByRx.IsMatch(tag))
                    violations.Add($"{RelWeb(file)} passes unbound string literal to GroupByField (missing '@' prefix): {literalGroupByRx.Match(tag).Value}");
                if (!tag.Contains("Schema=", StringComparison.Ordinal))
                    violations.Add($"{RelWeb(file)} <SqlFilterPopover> missing required Schema= parameter");
                if (!tag.Contains("AppliedRules=", StringComparison.Ordinal))
                    violations.Add($"{RelWeb(file)} <SqlFilterPopover> missing required AppliedRules= parameter");
                if (!tag.Contains("OnApply=", StringComparison.Ordinal))
                    violations.Add($"{RelWeb(file)} <SqlFilterPopover> missing required OnApply= callback");
            }
        }

        Assert.True(violations.Count == 0,
            $"SqlFilterPopover binding footgun(s) detected ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedList")]
    public void Fail_SqlDatasetEngine_GroupedQueriesAndCoreDatasetsContract()
    {
        var engine = ReadModules(Path.Combine("Reporting", "SqlDatasetEngine.cs"));

        // Must emit PostgreSQL COUNT(*) row_count in GROUP BY mode
        Assert.Contains("COUNT(*)::bigint AS \\\"row_count\\\"", engine, StringComparison.Ordinal);

        // All 8 already-registered Tier-1 ledger datasets must never be dropped
        string[] lockedDatasets =
        [
            "gl_entries",
            "ar_ledger",
            "ap_ledger",
            "bank_ledger",
            "item_ledger",
            "value_entries",
            "fa_ledger",
            "vat_entries"
        ];

        var missing = lockedDatasets
            .Where(code => !engine.Contains($"Code: \"{code}\"", StringComparison.Ordinal))
            .ToList();

        Assert.True(missing.Count == 0,
            $"Locked SqlDatasetEngine datasets missing: {string.Join(", ", missing)}");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedList")]
    public void Fail_GlEntriesReferenceTemplate_MeetsUnifiedListContract()
    {
        var text = ReadWeb(Path.Combine("Features", "Gl", "GlEntriesPage.razor"));

        // Gold-standard unified read-only ledger page contract
        Assert.Contains("<ActionBar", text, StringComparison.Ordinal);
        Assert.Contains("<SqlFilterPopover", text, StringComparison.Ordinal);
        Assert.Contains("GroupByField=\"@_groupByField\"", text, StringComparison.Ordinal);
        Assert.Contains("QueryDatasetAsync", text, StringComparison.Ordinal);
        Assert.Contains("\"gl_entries\"", text, StringComparison.Ordinal);
        Assert.Contains("FindEntriesDialog", text, StringComparison.Ordinal);
        Assert.Contains("DrillIntoGroupAsync", text, StringComparison.Ordinal);
        Assert.Contains("st-posted", text, StringComparison.Ordinal);
        Assert.Contains("st-reversed", text, StringComparison.Ordinal);

        // ActionBar for entries/registers must not highlight a redundant self-button
        var entriesActionBar = Regex.Match(
            text,
            @"@if \(_mode is ""entries"" or ""registers""\)[\s\S]*?<ActionBar[^>]*>([\s\S]*?)</ActionBar>");
        Assert.True(entriesActionBar.Success, "GlEntriesPage must have an <ActionBar> for entries/registers mode.");
        Assert.DoesNotContain("ll-cmd-active", entriesActionBar.Groups[1].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("ll-cmd-primary", entriesActionBar.Groups[1].Value, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "VoucheredDocument")]
    public void Fail_Tier1Documents_ReadOnlyStateMustUsePostedDocShell()
    {
        // All 4 Tier-1 financial document containers (covering 15 DocTypes) are locked to PostedDocShell
        (string Container, string DocTypes, string RelPath)[] tier1Docs =
        [
            ("JournalVoucher",   "General Journal Voucher",                                    Path.Combine("Features", "Gl", "GlVouchersPage.razor")),
            ("SalesDocument",    "Quote, Order, Invoice, CreditMemo",                          Path.Combine("Features", "Trade", "SalesDocumentPage.razor")),
            ("PurchaseDocument", "Quote, Order, Invoice, CreditMemo",                          Path.Combine("Features", "Trade", "PurchaseDocumentPage.razor")),
            ("BankDocument",     "Payment, Receipt, Transfer, Charge, Interest, Adjustment",   Path.Combine("Features", "Finance", "BankDocumentPage.razor")),
        ];

        var violations = new List<string>();
        foreach (var (container, docTypes, relPath) in tier1Docs)
        {
            var text = ReadWeb(relPath);
            if (!text.Contains("<PostedDocShell", StringComparison.Ordinal))
                violations.Add($"{container} ({docTypes}) [{relPath}] missing <PostedDocShell> read-only vouchered shell");
            if (!text.Contains("<PaperContent>", StringComparison.Ordinal))
                violations.Add($"{container} ({docTypes}) [{relPath}] missing <PaperContent> vouchered paper layout");
            if (!text.Contains("FindEntriesDialog", StringComparison.Ordinal))
                violations.Add($"{container} ({docTypes}) [{relPath}] missing unified FindEntriesDialog");
        }

        Assert.True(violations.Count == 0,
            $"Tier-1 read-only vouchered document violations ({violations.Count}):\n" + string.Join("\n", violations));
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnifiedList")]
    public void Fail_Inventory_EveryLedgerOrRegisterEntityMustBeAccountedFor()
    {
        // Reverse-discovery guard: scans src/Ledgerline.Modules for ANY new *LedgerEntry / *ValueEntry /
        // *VatEntry / *WhtEntry / *GlEntry / *GlRegister entity so future modules can never slip past
        // SqlDatasetEngine & the unified list migration inventory.
        var entityRx = new Regex(@"public\s+sealed\s+class\s+(\w*(?:LedgerEntry|ValueEntry|VatEntry|WhtEntry|GlEntry|GlRegister))", RegexOptions.Compiled);

        var knownLedgerEntities = new HashSet<string>(StringComparer.Ordinal)
        {
            // Tier-1 Core Financial & Tax Ledgers (10)
            "GlEntry", "GlRegister", "CustLedgerEntry", "VendLedgerEntry", "BankLedgerEntry",
            "ItemLedgerEntry", "ItemValueEntry", "FaLedgerEntry", "VatEntry", "WhtEntry",
            // Tier-2 Operational Ledgers (2)
            "ProjectLedgerEntry", "ResourceLedgerEntry",
        };

        var unaccounted = new List<string>();
        foreach (var cs in Directory.EnumerateFiles(ModulesRoot, "*.cs", SearchOption.AllDirectories))
        {
            var src = File.ReadAllText(cs);
            foreach (Match m in entityRx.Matches(src))
            {
                var name = m.Groups[1].Value;
                if (!knownLedgerEntities.Contains(name))
                    unaccounted.Add($"{name} ({Path.GetRelativePath(ModulesRoot, cs)}) — register in SqlDatasetEngine & UnifiedListAndDocumentContractTests");
            }
        }

        Assert.True(unaccounted.Count == 0,
            $"Unaccounted ledger/register entity(s) discovered ({unaccounted.Count}):\n" + string.Join("\n", unaccounted));
    }

    // =========================================================================
    // PART B — LIVE POSTGRESQL RUNTIME TESTS FOR ALL REGISTERED SQL DATASETS
    // Automatically stress-tests every new dataset added to SqlDatasetEngine!
    // =========================================================================

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SqlDatasetRuntime")]
    public async Task Fail_SqlDatasetEngine_LivePg_AllRegisteredDatasetsExecuteCleanly()
    {
        var (conn, schema) = await OpenBookConnectionAsync();
        await using var _ = conn;

        var datasets = SqlDatasetEngine.ListDatasets();
        Assert.NotEmpty(datasets);

        var failures = new List<string>();
        foreach (var ds in datasets)
        {
          try
          {
            // 1. Unfiltered paginated query + Summary consistency
            var page = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(Page: 1, PageSize: 25));
            Assert.Equal(ds.Code, page.Code);
            Assert.True(page.Total >= page.Items.Count, $"{ds.Code}: Total ({page.Total}) < Items.Count ({page.Items.Count})");
            foreach (var sc in ds.Columns.Where(c => c.Summable))
                Assert.True(page.Summary.ContainsKey(sc.Field), $"{ds.Code}: Summary missing summable column '{sc.Field}'");

            // 2. Date range pushdown (if dataset has DateField)
            if (ds.Columns.Any(c => c.DataType == "date"))
            {
                var ranged = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    FromDate: new DateOnly(2020, 1, 1),
                    ToDate: new DateOnly(2030, 12, 31),
                    Page: 1,
                    PageSize: 10));
                Assert.True(ranged.Total >= 0);
            }

            // 3. Test all 6 SQL operators against appropriate column data types
            var strCol = ds.Columns.FirstOrDefault(c => c.Filterable && c.DataType == "string");
            if (strCol != null)
            {
                foreach (var (op, rawJson) in new[]
                {
                    ("eq", "\"__TEST_PROBE__\""),
                    ("neq", "\"__TEST_PROBE__\""),
                    ("contains", "\"a\""),
                    ("in", "[\"__A__\",\"__B__\"]")
                })
                {
                    using var doc = JsonDocument.Parse(rawJson);
                    var res = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                        Filters: [new DatasetFilter(strCol.Field, op, doc.RootElement.Clone())],
                        Page: 1,
                        PageSize: 5));
                    Assert.True(res.Total >= 0, $"{ds.Code}: operator '{op}' failed on '{strCol.Field}'");
                }
            }

            var numCol = ds.Columns.FirstOrDefault(c => c.Filterable && c.DataType is "decimal" or "int");
            if (numCol != null)
            {
                foreach (var op in new[] { "gte", "lte" })
                {
                    using var doc = JsonDocument.Parse("0");
                    var res = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                        Filters: [new DatasetFilter(numCol.Field, op, doc.RootElement.Clone())],
                        Page: 1,
                        PageSize: 5));
                    Assert.True(res.Total >= 0, $"{ds.Code}: operator '{op}' failed on '{numCol.Field}'");
                }
            }

            var boolCol = ds.Columns.FirstOrDefault(c => c.Filterable && c.DataType == "bool");
            if (boolCol != null)
            {
                using var doc = JsonDocument.Parse("false");
                var res = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    Filters: [new DatasetFilter(boolCol.Field, "eq", doc.RootElement.Clone())],
                    Page: 1,
                    PageSize: 5));
                Assert.True(res.Total >= 0, $"{ds.Code}: bool filter failed on '{boolCol.Field}'");
            }

            // 4. Live PostgreSQL GROUP BY on EVERY Groupable column + row_count verification
            var groupCols = ds.Columns.Where(c => c.Groupable).ToList();
            foreach (var gc in groupCols)
            {
                var grouped = await SqlDatasetEngine.QueryAsync(conn, ds.Code, new DatasetQuery(
                    GroupBy: [gc.Field],
                    Page: 1,
                    PageSize: 50));

                Assert.Contains(grouped.Columns, c => c.Field == "row_count");
                foreach (var row in grouped.Items)
                {
                    Assert.True(row.ContainsKey("row_count"), $"{ds.Code} GROUP BY {gc.Field}: missing row_count");
                    var cnt = Convert.ToInt64(row["row_count"]);
                    Assert.True(cnt >= 1, $"{ds.Code} GROUP BY {gc.Field}: row_count must be >= 1, got {cnt}");
                }
            }

            _output.WriteLine($"[PG OK] {schema}.{ds.Code}: rows={page.Total}, groupable_tested={groupCols.Count}, ops=6/6");
          }
          catch (Exception ex)
          {
            var msg = $"[PG FAIL] {schema}.{ds.Code}: {ex.Message}";
            _output.WriteLine(msg);
            failures.Add(msg);
          }
        }
        Assert.True(failures.Count == 0, $"Live PostgreSQL SqlDatasetEngine failures ({failures.Count}):\n" + string.Join("\n", failures));
    }

    // =========================================================================
    // PART C — FULL INVENTORY MIGRATION BURNDOWN (Severity = Warn)
    // Anti-false-positive: multi-view files check per-dataset wiring & popover count.
    // Set UI_CONFORMANCE_STRICT=1 to enforce 100% completion.
    // =========================================================================

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "UnifiedMigration")]
    public void Warn_Inventory_Tier1LedgerSqlDatasets_All10MustBeRegistered()
    {
        var engine = ReadModules(Path.Combine("Reporting", "SqlDatasetEngine.cs"));

        (string Code, string Entity)[] tier1LedgerDatasets =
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

        foreach (var (code, entity) in tier1LedgerDatasets)
        {
            if (engine.Contains($"Code: \"{code}\"", StringComparison.Ordinal))
                done.Add($"{code} ({entity})");
            else
                pending.Add($"{code} ({entity}) -> register DatasetSpec in SqlDatasetEngine.cs");
        }

        ReportBurndown("Tier-1 Ledger SQL Datasets (10)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "UnifiedMigration")]
    public void Warn_Inventory_Tier1DocumentSqlDatasets_All4ContainersMustBeRegistered()
    {
        var engine = ReadModules(Path.Combine("Reporting", "SqlDatasetEngine.cs"));

        (string Code, string Entity, string DocTypes)[] tier1DocumentDatasets =
        [
            ("journal_vouchers",   "JournalVoucher",   "GENJNL Voucher"),
            ("sales_documents",    "SalesDocument",    "Quote / Order / Invoice / CreditMemo"),
            ("purchase_documents", "PurchaseDocument", "Quote / Order / Invoice / CreditMemo"),
            ("bank_documents",     "BankDocument",     "Payment / Receipt / Transfer / Charge / Interest / Adjustment"),
        ];

        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (code, entity, docTypes) in tier1DocumentDatasets)
        {
            if (engine.Contains($"Code: \"{code}\"", StringComparison.Ordinal))
                done.Add($"{code} ({entity}: {docTypes})");
            else
                pending.Add($"{code} ({entity}: {docTypes}) -> register DatasetSpec in SqlDatasetEngine.cs");
        }

        ReportBurndown("Tier-1 Document List SQL Datasets (4)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "UnifiedMigration")]
    public void Warn_Inventory_Tier1LedgerPages_MustUseUnifiedSqlFilterListTemplate()
    {
        // Each ledger item requires its OWN dataset query call + SqlFilterPopover + FindEntriesDialog.
        // Anti-false-positive: if multiple ledgers share a single .razor file, the number of
        // <SqlFilterPopover instances (or distinct schema bindings) must cover all migrated items in that file.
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
            var text = ReadWeb(group.Key);
            var popoverCount = Regex.Matches(text, @"<SqlFilterPopover\b").Count;
            var hasFindEntries = text.Contains("FindEntriesDialog", StringComparison.Ordinal);

            var datasetBoundItems = group
                .Where(item => Regex.IsMatch(text, $@"QueryDatasetAsync\s*\([^;\n]*""{Regex.Escape(item.DatasetCode)}"""))
                .ToList();

            foreach (var (name, code, relPath) in group)
            {
                var hasExactDatasetCall = datasetBoundItems.Contains((name, code, relPath));
                // Require at least 1 SqlFilterPopover per dataset-bound view in this file (or a shared dynamic dataset selector)
                var hasDedicatedPopover = popoverCount >= Math.Max(1, datasetBoundItems.Count);

                if (hasExactDatasetCall && hasDedicatedPopover && hasFindEntries)
                {
                    done.Add($"{name} [{code}] ({relPath})");
                }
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

        ReportBurndown("Tier-1 Ledger Pages on Unified List + SqlFilterPopover (10)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "UnifiedMigration")]
    public void Warn_Inventory_Tier1DocumentListPages_MustUseUnifiedSqlFilterListTemplate()
    {
        (string Name, string DatasetCode, string RelPath, string? RequiredRoute)[] tier1DocLists =
        [
            ("Journal Vouchers List",       "journal_vouchers",   Path.Combine("Features", "Gl", "GlVouchersPage.razor"),                 "/gl/vouchers"),
            ("Sales Documents List",        "sales_documents",    Path.Combine("Features", "Trade", "SalesDocumentsListPage.razor"),      "/sales/invoices"),
            ("Sales Quotes Route",          "sales_documents",    Path.Combine("Features", "Trade", "SalesDocumentsListPage.razor"),      "/sales/quotes"),
            ("Purchase Documents List",     "purchase_documents", Path.Combine("Features", "Trade", "PurchaseDocumentsListPage.razor"),   "/purchases/bills"),
            ("Purchase Quotes Route",       "purchase_documents", Path.Combine("Features", "Trade", "PurchaseDocumentsListPage.razor"),   "/purchases/quotes"),
            ("Bank Documents List",         "bank_documents",     Path.Combine("Features", "Finance", "BankDocumentsListPage.razor"),     "/finance/bank/payments"),
        ];

        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (name, code, relPath, reqRoute) in tier1DocLists)
        {
            var text = ReadWeb(relPath);
            var hasPopover = text.Contains("<SqlFilterPopover", StringComparison.Ordinal);
            var hasDataset = Regex.IsMatch(text, $@"QueryDatasetAsync\s*\([^;\n]*""{Regex.Escape(code)}""");
            var hasRoute = reqRoute == null || text.Contains($"@page \"{reqRoute}\"", StringComparison.Ordinal);

            if (hasPopover && hasDataset && hasRoute)
            {
                done.Add($"{name} [{code}] ({relPath})");
            }
            else
            {
                var gaps = new List<string>();
                if (!hasRoute) gaps.Add($"@page \"{reqRoute}\"");
                if (!hasPopover) gaps.Add("SqlFilterPopover");
                if (!hasDataset) gaps.Add($"QueryDatasetAsync(..., \"{code}\")");
                pending.Add($"{name} [{code}] ({relPath}) -> missing: {string.Join(", ", gaps)}");
            }
        }

        ReportBurndown("Tier-1 Document List Pages & Quote Routes on Unified List + SqlFilterPopover (6)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "UnifiedMigration")]
    public void Warn_Inventory_Tier2PostableDocuments_ReadOnlyStateMustUsePostedDocShell()
    {
        // Anti-false-positive: checks for entity-specific dedicated document page OR
        // PostedDocShell count >= items sharing the same mega-page file.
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
            var inlineText = ReadWeb(group.Key);
            var inlineShellCount = Regex.Matches(inlineText, @"<PostedDocShell\b").Count;

            foreach (var (docName, entity, relPath, dedicatedHint) in group)
            {
                // Either a dedicated *Page.razor matching the entity uses <PostedDocShell>,
                // OR the mega-page has a distinct <PostedDocShell> for every entity it hosts.
                var hasDedicatedShell = allFeatureFiles.Any(f =>
                    Path.GetFileName(f).Contains(dedicatedHint, StringComparison.OrdinalIgnoreCase)
                    && File.ReadAllText(f).Contains("<PostedDocShell", StringComparison.Ordinal));

                var hasInlineShell = inlineShellCount >= group.Count();

                if (hasDedicatedShell || hasInlineShell)
                    done.Add($"{docName} ({entity})");
                else
                    pending.Add($"{docName} ({entity}) [{relPath}] -> needs dedicated read-only <PostedDocShell> vouchered view");
            }
        }

        ReportBurndown("Tier-2 Postable Documents on Read-Only PostedDocShell (11)", done, pending);
    }

    [Fact]
    [Trait("Severity", "Warn")]
    [Trait("Area", "UnifiedMigration")]
    public void Warn_Inventory_Tier2AuditAndOperationalLedgers_UnifiedFilterAdoption()
    {
        (string Name, string Entity, string RelPath)[] tier2Ledgers =
        [
            ("Change Log Entries",     "ChangeLogEntry",      Path.Combine("Features", "Foundation", "ChangeLogPage.razor")),
            ("Approval Entries",       "ApprovalEntry",       Path.Combine("Features", "Operations", "ApprovalPage.razor")),
            ("Project Ledger / WIP",   "ProjectLedgerEntry",  Path.Combine("Features", "Operations", "ProjectsPage.razor")),
            ("Resource Ledger Entries","ResourceLedgerEntry", Path.Combine("Features", "Operations", "ResourcesPage.razor")),
        ];

        var done = new List<string>();
        var pending = new List<string>();

        foreach (var (name, entity, relPath) in tier2Ledgers)
        {
            var text = ReadWeb(relPath);
            if (text.Contains("<SqlFilterPopover", StringComparison.Ordinal))
                done.Add($"{name} ({entity}) [{relPath}]");
            else
                pending.Add($"{name} ({entity}) [{relPath}] -> migrate to unified <SqlFilterPopover> read-only list");
        }

        ReportBurndown("Tier-2 Audit & Operational Ledgers on Unified Filter List (4)", done, pending);
    }
}
