using System.Text.RegularExpressions;
using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// Round-1 Red-Team Static Contract Tests (Con Judge 2: Security, Tenant Isolation, UI Robustness &amp; AI Safety).
/// Every [Fact] asserts a concrete security, tenant-isolation, AI-boundary, or UI-robustness invariant
/// directly against src/ and fails red while the verified flaw exists.
/// </summary>
public sealed class AdversarialSecurityAndUiRedTeamTests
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

    private static string ReadSrcFile(params string[] relParts)
    {
        var fullPath = Path.Combine([FindRepoRoot(), "src", .. relParts]);
        Assert.True(File.Exists(fullPath), $"Expected source file not found: {string.Join('/', relParts)}");
        return File.ReadAllText(fullPath);
    }

    private static string SrcPath(params string[] relParts) =>
        Path.Combine([FindRepoRoot(), "src", .. relParts]);

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "AuthApiKeyScope")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void BookCallerResolver_MustEnforce_ReadOnlyApiKeyClaim()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "ModuleRegistration.cs");
        var match = Regex.Match(
            text,
            @"BookCallerResolver\s+resolveCaller\s*=\s*[^;]+;",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate BookCallerResolver resolveCaller lambda in ModuleRegistration.cs.");

        var lambda = match.Value;
        var checksReadOnlyClaim = Regex.IsMatch(
            lambda,
            @"read_only|ReadOnly",
            RegexOptions.CultureInvariant);

        Assert.True(
            checksReadOnlyClaim,
            "src/Ledgerline.Modules/ModuleRegistration.cs:257-259 — BookCallerResolver resolveCaller calls " +
            "ResolveCallerBySlugAsync(ctx.RequireUserId(), bookSlug, ct) without checking the BearerAuthHandler " +
            "'read_only' claim or forcing CallerContext.ReadOnly = true. A read-only API key (llk_*, ReadOnly=true) " +
            "issued to an ACCOUNTANT or ADMIN retains full write/post/delete privileges on every /api/v1/books/{bookSlug}/* endpoint.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "AiGatewayRbac")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void GatewayAiConfigEndpoints_MustRequireOrgAdmin()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "Gateway", "GatewayOps.cs");
        var match = Regex.Match(
            text,
            @"MapPost\(\s*""/ai-config""\s*,[\s\S]{0,400}?\)\s*;",
            RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate MapPost(\"/ai-config\", ...) in GatewayOps.cs.");

        var block = match.Value;
        var hasAdminGuard = Regex.IsMatch(
            block,
            @"IsOrgAdmin|org_admin|RequireAuthorization\s*\(\s*""[^""]*Admin",
            RegexOptions.CultureInvariant);

        Assert.True(
            hasAdminGuard,
            "src/Ledgerline.Modules/Gateway/GatewayOps.cs:761-768 — GET/POST /api/v1/gateway/ai-config only inherit " +
            ".RequireAuthorization() with zero IsOrgAdmin check. Any authenticated user (including VIEWER or read-only API key) " +
            "can overwrite the global AiProviderConfig (BaseUrl, Model, SystemPrompt). Because SaveAiConfigAsync preserves the " +
            "existing ApiKey when req.ApiKey is empty (lines 340-341), pointing BaseUrl to an attacker-controlled host " +
            "exfiltrates the global LLM Bearer API key and poisons the SystemPrompt for all tenants.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "AiGatewaySsrf")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void GatewayExcludedPrefixes_MustBlockIamAndKeyManagementRoutes()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "Gateway", "GatewayOps.cs");
        var match = Regex.Match(
            text,
            @"ExcludedPrefixes\s*=\s*new\([^)]*\)\s*\{[^}]*\};",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate ExcludedPrefixes in GatewayOps.cs.");

        var block = match.Value;
        var requiredExclusions = new[]
        {
            "/api/v1/auth/api-keys",
            "/api/v1/auth/audits",
            "/api/v1/users",
            "/api/v1/memberships"
        };

        var missing = requiredExclusions
            .Where(prefix => !block.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(
            missing.Count == 0,
            "src/Ledgerline.Modules/Gateway/GatewayOps.cs:187-193 — ExcludedPrefixes does not block sensitive IAM/admin " +
            $"routes from AI gateway execution (missing: {string.Join(", ", missing)}). " +
            "Indirect prompt injection or compromised tool calls can discover and invoke these routes via call_api_read/call_api_write.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "AiGatewaySsrf")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void GatewaySaveAiConfig_MustValidateBaseUrlAgainstSsrfAndClearApiKeyOnHostChange()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "Gateway", "GatewayOps.cs");
        var match = Regex.Match(
            text,
            @"public async Task<AiConfigView> SaveAiConfigAsync\([\s\S]{0,1200}?\n\s*\}",
            RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate SaveAiConfigAsync in GatewayOps.cs.");

        var body = match.Value;
        var validatesUriSchemeOrHost = Regex.IsMatch(
            body,
            @"Uri\.TryCreate|UriKind\.Absolute|IsLoopback|https|Allowlist|AllowedHosts",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        Assert.True(
            validatesUriSchemeOrHost,
            "src/Ledgerline.Modules/Gateway/GatewayOps.cs:326-348 — SaveAiConfigAsync stores arbitrary req.BaseUrl " +
            "without validating URI scheme (e.g. requiring https) or blocking loopback/private/metadata hosts (SSRF). " +
            "It also preserves cfg.ApiKey when BaseUrl changes and req.ApiKey is blank, enabling credential exfiltration.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "Secrets")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void TokenSigningKey_MustNotSilentlyFallBackToHardcodedLiteral()
    {
        var tokenAuth = ReadSrcFile("Ledgerline.Core", "Security", "TokenAuth.cs");
        var modReg = ReadSrcFile("Ledgerline.Modules", "ModuleRegistration.cs");

        const string devLiteral = "ledgerline-dev-signing-key-change-in-production-32bytes!";
        var hasHardcodedDefaultInOptions = tokenAuth.Contains(devLiteral, StringComparison.Ordinal);
        var hasHardcodedFallbackInRegistration = modReg.Contains(devLiteral, StringComparison.Ordinal);

        Assert.True(
            !hasHardcodedDefaultInOptions && !hasHardcodedFallbackInRegistration,
            "src/Ledgerline.Core/Security/TokenAuth.cs:30 and src/Ledgerline.Modules/ModuleRegistration.cs:93 — " +
            "JWT SigningKey silently falls back to the hardcoded literal " +
            "'ledgerline-dev-signing-key-change-in-production-32bytes!' with no production fail-fast check. " +
            "Any deployment missing Ledgerline:SigningKey / LEDGERLINE_SIGNING_KEY allows forging valid IsOrgAdmin bearer tokens.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "Csrf")]
    [Trait("Priority", "P1")]
    [Trait("Verdict", "Downgraded")]
    public void AuthenticatedUiPostEndpoints_MustNotDisableAntiforgery()
    {
        var text = ReadSrcFile("Ledgerline.Web", "Shell", "UiAuthEndpoints.cs");
        var onboardingBlock = Regex.Match(
            text,
            @"MapPost\(\s*""/ui/onboarding/create-book""[\s\S]{0,1200}?\.DisableAntiforgery\(\)",
            RegexOptions.CultureInvariant);

        var disableCount = Regex.Matches(
            text,
            @"\.DisableAntiforgery\s*\(\s*\)",
            RegexOptions.CultureInvariant).Count;

        Assert.True(
            !onboardingBlock.Success && disableCount == 0,
            $"src/Ledgerline.Web/Shell/UiAuthEndpoints.cs — Found {disableCount} .DisableAntiforgery() call(s), " +
            "including authenticated state-changing POST /ui/onboarding/create-book (line 73) and /ui/logout (line 113). " +
            "Authenticated cookie-based POST routes must enforce ASP.NET Core antiforgery validation.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "GatewayHeaderInjection")]
    [Trait("Priority", "P1")]
    [Trait("Verdict", "Conceded")]
    public void GatewayForwardInternalAsync_MustNotTrustRawRequestHostHeader()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "Gateway", "GatewayOps.cs");
        var match = Regex.Match(
            text,
            @"private static async Task<object> ForwardInternalAsync\([\s\S]{0,900}?targetUri\s*=\s*[^;]+;",
            RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate ForwardInternalAsync targetUri construction in GatewayOps.cs.");

        var usesUntrustedHost = Regex.IsMatch(
            match.Value,
            @"ctx\.Request\.Host",
            RegexOptions.CultureInvariant);

        Assert.True(
            !usesUntrustedHost,
            "src/Ledgerline.Modules/Gateway/GatewayOps.cs:698-712 — ForwardInternalAsync constructs targetUri from " +
            "ctx.Request.Host and forwards Authorization, X-Api-Key, and Cookie headers via a newly allocated HttpClient. " +
            "Use an in-process dispatch or validated loopback base URI plus IHttpClientFactory to avoid Host-header SSRF/credential leaks and socket exhaustion.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "DoS")]
    [Trait("Priority", "P1")]
    [Trait("Verdict", "Conceded")]
    public void BackupRestoreUpload_MustEnforceRequestBodySizeLimit()
    {
        var text = ReadSrcFile("Ledgerline.Modules", "Foundation", "FoundationBackupAndTemplateOps.cs");
        var match = Regex.Match(
            text,
            @"MapPost\(\s*""/backups/restore-upload""[\s\S]{0,450}?\}\s*\)\s*;",
            RegexOptions.CultureInvariant);

        Assert.True(match.Success, "Could not locate /backups/restore-upload endpoint in FoundationParityOps.cs.");

        var block = match.Value;
        var hasSizeLimit = Regex.IsMatch(
            block,
            @"MaxRequestBodySize|maxBytes|RequestSizeLimit|ContentLength|Length\s*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        Assert.True(
            hasSizeLimit,
            "src/Ledgerline.Modules/Foundation/FoundationParityOps.cs:513-519 — POST /backups/restore-upload copies " +
            "ctx.Request.Body unconditionally into a MemoryStream and calls ms.ToArray() with no byte cap, " +
            "allowing an authenticated caller to exhaust server memory (OOM DoS).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "UiRobustness")]
    [Trait("Priority", "P2")]
    [Trait("Verdict", "Downgraded")]
    public void RazorPages_MustNotBeZeroByteStubs()
    {
        var candidates = new[]
        {
            new[] { "Ledgerline.Web", "Features", "Foundation", "TemplatesAndBackupsPage.razor" },
            new[] { "Ledgerline.Web", "Features", "Reporting", "CustomReportsPage.razor" }
        };

        var emptyPages = candidates
            .Where(parts => File.Exists(SrcPath(parts)) && new FileInfo(SrcPath(parts)).Length == 0)
            .Select(parts => string.Join('/', parts))
            .ToList();

        Assert.True(
            emptyPages.Count == 0,
            $"Zero-byte stub Razor page(s) remain under src/: {string.Join(", ", emptyPages)}. " +
            "Remove dead placeholder files or implement proper pages with @page directives and auth guards.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "ApiExposure")]
    [Trait("Priority", "P2")]
    [Trait("Verdict", "Downgraded")]
    public void OpenApiEndpoint_MustNotBeExposedUnconditionallyOutsideDevelopment()
    {
        var text = ReadSrcFile("Ledgerline.Web", "Program.cs");
        var hasUnconditionalMapOpenApi = Regex.IsMatch(
            text,
            @"(?m)^\s*app\.MapOpenApi\s*\(\s*\)\s*;",
            RegexOptions.CultureInvariant);

        Assert.True(
            !hasUnconditionalMapOpenApi,
            "src/Ledgerline.Web/Program.cs:81 — app.MapOpenApi() is called unconditionally at top level outside " +
            "an IsDevelopment() check, publicly exposing the complete ERP API route schema in production environments.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con2_SecurityUiAi")]
    [Trait("Area", "UiAuditability")]
    [Trait("Priority", "P2")]
    [Trait("Verdict", "Downgraded")]
    public void MainLayout_MustNotSilentlyClearLockDateOnError()
    {
        var text = ReadSrcFile("Ledgerline.Web", "Shell", "MainLayout.razor");
        var swallowsLockDateError = Regex.IsMatch(
            text,
            @"catch\s*\{\s*_lockDate\s*=\s*null\s*;\s*\}",
            RegexOptions.CultureInvariant);

        Assert.True(
            !swallowsLockDateError,
            "src/Ledgerline.Web/Shell/MainLayout.razor:402 — catch { _lockDate = null; } silently swallows errors " +
            "while loading the accounting period lock date and resets the displayed lock state to null, masking an " +
            "active period lock or backend failure from accountants.");
    }
}
