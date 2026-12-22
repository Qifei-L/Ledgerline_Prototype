using System.Text.RegularExpressions;
using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// Zero-Legacy / Anti-Tech-Debt Red-Light Contract Tests.
/// Every [Fact] targets a concrete, verified piece of tech debt, legacy parity shim,
/// fake stub, prototype shortcut, architecture purity violation, or frontend debt in src/.
/// All tests MUST FAIL RED until the underlying tech debt is cleanly purged.
/// </summary>
public sealed class ZeroLegacyTechDebtContractTests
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

    private static string SrcRoot => Path.Combine(FindRepoRoot(), "src");

    private static string ReadSrcFile(params string[] relParts)
    {
        var fullPath = Path.Combine([SrcRoot, .. relParts]);
        Assert.True(File.Exists(fullPath), $"Expected source file not found: src/{string.Join('/', relParts)}");
        return File.ReadAllText(fullPath);
    }

    private static IEnumerable<string> EnumerateSrcFiles(string subDir, string pattern)
    {
        var root = Path.Combine(SrcRoot, subDir);
        Assert.True(Directory.Exists(root), $"Expected source directory not found: src/{subDir}");
        return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(p =>
            {
                var norm = p.Replace('\\', '/');
                return !norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    && !norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
    }

    private static string RelSrcPath(string fullPath) =>
        Path.GetRelativePath(SrcRoot, fullPath).Replace('\\', '/');

    private static List<string> FindLineMatches(string fullPath, Regex regex)
    {
        var hits = new List<string>();
        var lines = File.ReadAllLines(fullPath);
        for (var i = 0; i < lines.Length; i++)
        {
            if (regex.IsMatch(lines[i]))
                hits.Add($"src/{RelSrcPath(fullPath)}:{i + 1}: {lines[i].Trim()}");
        }
        return hits;
    }

    // -------------------------------------------------------------------------
    // 1. PrototypeShortcuts
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PrototypeShortcuts")]
    public void FoundationParityOps_VerifyBackupRestore_MustPerformRealRestoreInsteadOfNoOpStub()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "Foundation", "FoundationBackupAndTemplateOps.cs");
        var match = Regex.Match(
            text,
            @"VerifyBackupRestoreAsync\([^)]*\)\s*\{(?<body>.*?)\n\s*\}",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate VerifyBackupRestoreAsync in src/Ledgerline.Modules/Foundation/FoundationParityOps.cs.");
        var body = match.Groups["body"].Value;

        var isFakeNoOp = Regex.IsMatch(
            body,
            @"Task\.FromResult\s*<[^>]+>\s*\(\s*new\s*\{\s*verified\s*=\s*true",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        Assert.False(
            isFakeNoOp,
            "src/Ledgerline.Modules/Foundation/FoundationParityOps.cs:423-431 — VerifyBackupRestoreAsync is a fake no-op stub: " +
            "it only parses JSON table/row counts and returns Task.FromResult(new { verified = true, ... }) without restoring " +
            "or verifying data against a database schema.");
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PrototypeShortcuts")]
    public void ProgramCs_MustNotClearKnownIpNetworksAndKnownProxies()
    {
        var text = ReadSrcFile("Ledgerline.Web", "Program.cs");
        var clearsNetworks = Regex.IsMatch(text, @"KnownIPNetworks\.Clear\s*\(\s*\)", RegexOptions.CultureInvariant);
        var clearsProxies = Regex.IsMatch(text, @"KnownProxies\.Clear\s*\(\s*\)", RegexOptions.CultureInvariant);

        Assert.False(
            clearsNetworks || clearsProxies,
            "src/Ledgerline.Web/Program.cs:27-28 — ForwardedHeadersOptions blindly calls KnownIPNetworks.Clear() and " +
            "KnownProxies.Clear(), trusting X-Forwarded-For / X-Forwarded-Proto from any untrusted source. " +
            "Configure explicit reverse-proxy IPs/CIDRs via appsettings instead of clearing trust lists.");
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PrototypeShortcuts")]
    public void ProgramCs_MustNotUseUnsafeRelaxedJsonEscaping()
    {
        var text = ReadSrcFile("Ledgerline.Web", "Program.cs");
        var usesUnsafeEncoder = Regex.IsMatch(
            text,
            @"UnsafeRelaxedJsonEscaping",
            RegexOptions.CultureInvariant);

        Assert.False(
            usesUnsafeEncoder,
            "src/Ledgerline.Web/Program.cs:50 — Global HTTP JSON options set JavaScriptEncoder.UnsafeRelaxedJsonEscaping, " +
            "weakening output escaping across all API responses. Use the default safe encoder or explicit scoped encoding.");
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "PrototypeShortcuts")]
    public void LedgerlineModules_MustNotResolveVulnerableMicrosoftOpenApi200()
    {
        var offenders = new List<string>();
        foreach (var proj in new[] { "Ledgerline.Modules", "Ledgerline.Web" })
        {
            var assetsPath = Path.Combine(SrcRoot, proj, "obj", "project.assets.json");
            if (!File.Exists(assetsPath))
                continue;

            var hits = FindLineMatches(
                assetsPath,
                new Regex(@"""Microsoft\.OpenApi/2\.0\.0""", RegexOptions.CultureInvariant));
            offenders.AddRange(hits);
        }

        Assert.True(
            offenders.Count == 0,
            "Transitive package Microsoft.OpenApi 2.0.0 (NU1903 high-severity vulnerability warning) is resolved:\n" +
            string.Join('\n', offenders) +
            "\nPin a patched Microsoft.OpenApi version or upgrade Microsoft.AspNetCore.OpenApi in src/Ledgerline.Modules/Ledgerline.Modules.csproj.");
    }

    // -------------------------------------------------------------------------
    // 2. LegacyShims
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LegacyShims")]
    public void SrcModules_MustNotContainLegacyParityOpsFiles()
    {
        var parityFiles = EnumerateSrcFiles("Ledgerline.Modules", "*Parity*.cs")
            .Select(p => $"src/{RelSrcPath(p)}")
            .ToList();

        Assert.True(
            parityFiles.Count == 0,
            $"Found {parityFiles.Count} legacy *Parity*.cs shim file(s) carrying parallel Python/Rust compatibility layers:\n" +
            string.Join('\n', parityFiles));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LegacyShims")]
    public void Reporting_MustNotMaintainDuplicateCustomReportEngine()
    {
        var glAnalysis = ReadSrcFile("Ledgerline.Modules", "Gl", "GlAnalysisService.cs");
        var rptParity = ReadSrcFile("Ledgerline.Modules", "Reporting", "ReportingExportAndCustomOps.cs");

        var hasGlEngine = Regex.IsMatch(glAnalysis, @"\.ToTable\(\s*""gl_fin_report_def""\s*\)", RegexOptions.CultureInvariant);
        var hasDuplicateRptEngine = Regex.IsMatch(rptParity, @"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS\s+rpt_definition", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        Assert.False(
            hasGlEngine && hasDuplicateRptEngine,
            "Duplicate custom report engines detected:\n" +
            "- src/Ledgerline.Modules/Gl/GlAnalysisService.cs:124 defines `gl_fin_report_def` (with gl_fin_report_row/col)\n" +
            "- src/Ledgerline.Modules/Reporting/ReportingParityOps.cs:50 defines a second parallel `rpt_definition` engine.\n" +
            "Consolidate onto a single custom report engine and purge the duplicate.");
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LegacyShims")]
    public void ReportingParityOps_MustNotRunRuntimeDdlOrManualSearchPath()
    {
        var path = Path.Combine(SrcRoot, "Ledgerline.Modules", "Reporting", "ReportingExportAndCustomOps.cs");
        Assert.True(File.Exists(path), "Expected src/Ledgerline.Modules/Reporting/ReportingParityOps.cs");

        var ddlHits = FindLineMatches(path, new Regex(@"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        var searchPathHits = FindLineMatches(path, new Regex(@"SET\s+search_path\s+TO", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        var all = ddlHits.Concat(searchPathHits).ToList();

        Assert.True(
            all.Count == 0,
            "Runtime DDL and manual interpolated SET search_path found inside service code instead of EF Core migrations/IBookModelConfigurer:\n" +
            string.Join('\n', all));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LegacyShims")]
    public void Foundation_RustSetupParityOps_MustNotHostForeignModuleSetupTables()
    {
        var path = Path.Combine(SrcRoot, "Ledgerline.Modules", "Foundation", "FoundationModuleSetupOps.cs");
        Assert.True(File.Exists(path), "Expected src/Ledgerline.Modules/Foundation/RustSetupParityOps.cs");

        var foreignTables = FindLineMatches(
            path,
            new Regex(@"\.ToTable\(\s*""fnd_(sales|purchases|inventory|vat|fa)_", RegexOptions.CultureInvariant));

        Assert.True(
            foreignTables.Count == 0,
            "src/Ledgerline.Modules/Foundation/RustSetupParityOps.cs owns foreign-module setup tables instead of placing them in Sales/Purchases/Inventory/Tax/Assets:\n" +
            string.Join('\n', foreignTables));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LegacyShims")]
    public void SalesAndPurchases_MustNotMixModulePrefixesWithArApPrefixes()
    {
        var salesMixed = EnumerateSrcFiles("Ledgerline.Modules/Sales", "*.cs")
            .SelectMany(f => FindLineMatches(f, new Regex(@"\.ToTable\(\s*""ar_", RegexOptions.CultureInvariant)))
            .ToList();

        var purchMixed = EnumerateSrcFiles("Ledgerline.Modules/Purchases", "*.cs")
            .SelectMany(f => FindLineMatches(f, new Regex(@"\.ToTable\(\s*""ap_", RegexOptions.CultureInvariant)))
            .ToList();

        var all = salesMixed.Concat(purchMixed).ToList();
        Assert.True(
            all.Count == 0,
            "Inconsistent DB table prefixes: SalesDbConfig.cs uses `sales_*` and PurchasesDbConfig.cs uses `purch_*`, " +
            "but extension files mix in `ar_*` / `ap_*` prefixes:\n" +
            string.Join('\n', all));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "LegacyShims")]
    public void Foundation_TablesMustUseConsistentModulePrefix()
    {
        var unprefixed = EnumerateSrcFiles("Ledgerline.Modules/Foundation", "*.cs")
            .SelectMany(f => FindLineMatches(f, new Regex(@"\.ToTable\(\s*""(?!fnd_)[a-z0-9_]+""", RegexOptions.CultureInvariant)))
            .ToList();

        Assert.True(
            unprefixed.Count == 0,
            "Inconsistent DB table naming in Foundation/: newer files use `fnd_*` while legacy files omit the module prefix:\n" +
            string.Join('\n', unprefixed));
    }

    // -------------------------------------------------------------------------
    // 3. ArchitecturePurity
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ArchitecturePurity")]
    public void Reporting_FindEntriesAuditService_MustUsePureSqlNotEfCoreReadBookAsync()
    {
        var path = Path.Combine(SrcRoot, "Ledgerline.Modules", "Reporting", "FindEntriesAuditService.cs");
        Assert.True(File.Exists(path), "Expected src/Ledgerline.Modules/Reporting/FindEntriesAuditService.cs");

        var hits = FindLineMatches(
            path,
            new Regex(@"\b(ReadBookAsync|ExecuteBookAsync|BookDbContext)\b", RegexOptions.CultureInvariant));

        Assert.True(
            hits.Count == 0,
            "Pure-SQL read-path violation in Reporting/ — FindEntriesAuditService uses EF Core instead of Dapper/SQL:\n" +
            string.Join('\n', hits));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ArchitecturePurity")]
    public void Src_MustNotAllocateRawHttpClientDirectly()
    {
        var hits = EnumerateSrcFiles("Ledgerline.Core", "*.cs")
            .Concat(EnumerateSrcFiles("Ledgerline.Modules", "*.cs"))
            .Concat(EnumerateSrcFiles("Ledgerline.Web", "*.cs"))
            .Concat(EnumerateSrcFiles("Ledgerline.Web", "*.razor"))
            .SelectMany(f => FindLineMatches(f, new Regex(@"\bnew\s+HttpClient\b", RegexOptions.CultureInvariant)))
            .ToList();

        Assert.True(
            hits.Count == 0,
            "Direct `new HttpClient` allocations found (use IHttpClientFactory to avoid socket exhaustion and centralize timeouts/policies):\n" +
            string.Join('\n', hits));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "ArchitecturePurity")]
    public void SrcModules_MustNotUseInterpolatedFromSqlRaw()
    {
        var hits = EnumerateSrcFiles("Ledgerline.Modules", "*.cs")
            .SelectMany(f => FindLineMatches(f, new Regex(@"\.FromSqlRaw\s*\(\s*\$""", RegexOptions.CultureInvariant)))
            .ToList();

        Assert.True(
            hits.Count == 0,
            "Interpolated string passed to FromSqlRaw (causes EF1002 warning; use FormattableString/FromSql or Dapper with validated schema identifier):\n" +
            string.Join('\n', hits));
    }

    // -------------------------------------------------------------------------
    // 4. FrontendDebt
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "FrontendDebt")]
    public void LedgerlineWeb_MustNotContainZeroByteOrphanRazorFiles()
    {
        var orphans = EnumerateSrcFiles("Ledgerline.Web", "*.razor")
            .Where(f => new FileInfo(f).Length == 0)
            .Select(f => $"src/{RelSrcPath(f)} (0 bytes, no @page)")
            .ToList();

        Assert.True(
            orphans.Count == 0,
            "Empty/orphaned 0-byte .razor files found in src/Ledgerline.Web/:\n" +
            string.Join('\n', orphans));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "FrontendDebt")]
    public void LedgerlineWeb_FeaturePages_MustNotHaveInlineStyleSprawl()
    {
        const int maxAllowedPerFile = 10;
        var offenders = new List<string>();
        var styleRegex = new Regex(@"\bstyle\s*=\s*""", RegexOptions.CultureInvariant);

        foreach (var file in EnumerateSrcFiles("Ledgerline.Web/Features", "*.razor"))
        {
            var count = styleRegex.Matches(File.ReadAllText(file)).Count;
            if (count > maxAllowedPerFile)
                offenders.Add($"src/{RelSrcPath(file)}: {count} inline style=\"...\" attributes (max {maxAllowedPerFile})");
        }

        Assert.True(
            offenders.Count == 0,
            "Inline style sprawl in feature .razor pages (move styles into app.css / bc-shell.css design tokens):\n" +
            string.Join('\n', offenders));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "FrontendDebt")]
    public void LedgerlineWeb_SharedAndShell_MustNotHaveInlineStyleSprawl()
    {
        const int maxAllowedPerFile = 10;
        var offenders = new List<string>();
        var styleRegex = new Regex(@"\bstyle\s*=\s*""", RegexOptions.CultureInvariant);

        foreach (var file in EnumerateSrcFiles("Ledgerline.Web/Shared", "*.razor")
            .Concat(EnumerateSrcFiles("Ledgerline.Web/Shell", "*.razor")))
        {
            var count = styleRegex.Matches(File.ReadAllText(file)).Count;
            if (count > maxAllowedPerFile)
                offenders.Add($"src/{RelSrcPath(file)}: {count} inline style=\"...\" attributes (max {maxAllowedPerFile})");
        }

        Assert.True(
            offenders.Count == 0,
            "Inline style sprawl in Shared/Shell .razor components (move styles into app.css / bc-shell.css design tokens):\n" +
            string.Join('\n', offenders));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "FrontendDebt")]
    public void LedgerlineWeb_MustNotHaveEmptyCatchBlocksSwallowingExceptions()
    {
        var emptyCatchRegex = new Regex(@"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant);
        var hits = EnumerateSrcFiles("Ledgerline.Web", "*.razor")
            .Concat(EnumerateSrcFiles("Ledgerline.Web", "*.cs"))
            .SelectMany(f => FindLineMatches(f, emptyCatchRegex))
            .ToList();

        Assert.True(
            hits.Count == 0,
            "Empty catch blocks silently swallowing exceptions found in src/Ledgerline.Web/:\n" +
            string.Join('\n', hits));
    }

    [Fact]
    [Trait("Source", "AntiTechDebt")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "FrontendDebt")]
    public void LedgerlineCore_BookUnitOfWork_MustNotSilentlySwallowRollbackException()
    {
        var path = Path.Combine(SrcRoot, "Ledgerline.Core", "Persistence", "BookUnitOfWork.cs");
        Assert.True(File.Exists(path), "Expected src/Ledgerline.Core/Persistence/BookUnitOfWork.cs");

        var hits = FindLineMatches(
            path,
            new Regex(@"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant));

        Assert.True(
            hits.Count == 0,
            "Empty catch block silently swallowing transaction rollback failure in BookUnitOfWork.cs:\n" +
            string.Join('\n', hits));
    }
}
