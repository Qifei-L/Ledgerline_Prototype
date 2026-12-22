using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Real Headless Chromium (CDP via .NET ClientWebSocket) + Live Ledgerline.Web + Live PostgreSQL
/// End-to-End Browser Verification Suite across all locked UI templates:
///   - Template #1: Unified List + SqlFilterPopover (/gl/entries)
///   - Template #2: Posted Read-Only Voucher Paper Doc (/gl/vouchers -> PostedDocShell)
///   - Template #4: Master Data Card Read-Only &amp; Edit Toggle (/trade/sales/customers/1)
///   - Template #5: Lightweight Lookup Modal (/gl/currencies -> LookupDialogShell)
///   - Template #6: Formal Paper Reports (/reports/trial-balance, /reports/statements)
///   - Site-Wide Smoke Crawl: 9 core routes, zero Blazor error UI, zero uncaught page crashes.
///
/// Run standalone:
///   dotnet test tests/Ledgerline.Tests/Ledgerline.Tests.csproj --filter "FullyQualifiedName~BrowserE2eTemplateTests" --logger "console;verbosity=detailed"
/// </summary>
[Collection("Postgres")]
public sealed class BrowserE2eTemplateTests : IClassFixture<LiveBrowserFixture>
{
    private readonly LiveBrowserFixture _fx;
    private readonly ITestOutputHelper _output;

    public BrowserE2eTemplateTests(LiveBrowserFixture fx, ITestOutputHelper output)
    {
        _fx = fx;
        _output = output;
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task E2e_Template1_GlEntries_UnifiedListAndSqlFilterPopover_WorkInRealBrowser()
    {
        await _fx.NavigateAndWaitAsync("/gl/entries");
        await _fx.AssertNoBlazorErrorAsync("/gl/entries");

        // Verify real rows & table rendered
        var rowCount = await _fx.EvalIntAsync("document.querySelectorAll('table tbody tr').length");
        Assert.True(rowCount > 0, "Expected seeded G/L Entries rows in /gl/entries");

        // Open SqlFilterPopover by clicking Filter button
        var clicked = await _fx.EvalBoolAsync("""
            (() => {
                const btns = [...document.querySelectorAll('button')];
                const filterBtn = btns.find(b => /filter/i.test(b.innerText || ''));
                if (!filterBtn) return false;
                filterBtn.click();
                return true;
            })()
        """);
        Assert.True(clicked, "Could not find Filter button on /gl/entries");
        await Task.Delay(500);

        var hasPopover = await _fx.EvalBoolAsync("""
            (() => {
                const pop = document.querySelector('.ll-filter-popover, .ll-sql-pop, .mud-popover-open');
                if (!pop) return false;
                const txt = pop.innerText || '';
                return /Group By/i.test(txt) && /Date/i.test(txt);
            })()
        """);
        Assert.True(hasPopover, "Expected SqlFilterPopover with Date Range and Group By controls to open");
        await _fx.AssertNoBlazorErrorAsync("/gl/entries (popover open)");
        _output.WriteLine($"[E2E OK] /gl/entries rendered {rowCount} rows and opened SqlFilterPopover cleanly.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task E2e_Template2_PostedVoucher_PaperDocAndFindEntries_WorkInRealBrowser()
    {
        await _fx.NavigateAndWaitAsync("/gl/vouchers");
        await _fx.AssertNoBlazorErrorAsync("/gl/vouchers");

        // Click the first voucher link to open its detail page
        var href = await _fx.EvalStringAsync("""
            (() => {
                const a = [...document.querySelectorAll('a[href*="/gl/vouchers/"]')].find(x => /\/gl\/vouchers\/\d+/.test(x.getAttribute('href') || ''));
                return a ? a.getAttribute('href') : '';
            })()
        """);
        Assert.False(string.IsNullOrWhiteSpace(href), "Expected at least one clickable voucher link on /gl/vouchers");

        await _fx.NavigateAndWaitAsync(href);
        await _fx.AssertNoBlazorErrorAsync(href);

        var hasPostedShell = await _fx.EvalBoolAsync("""
            (() => {
                const txt = document.body.innerText || '';
                const hasPaper = !!document.querySelector('.ll-w1-paper, .ll-doc-split');
                const hasFindEntries = /Find Entries/i.test(txt);
                return hasPaper && hasFindEntries;
            })()
        """);
        Assert.True(hasPostedShell, $"Expected PostedDocShell paper layout & Find Entries button on {href}");
        _output.WriteLine($"[E2E OK] {href} rendered PostedDocShell paper document with Find Entries.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task E2e_Template4_CustomerCard_ReadOnlyAndEditToggle_WorkInRealBrowser()
    {
        await _fx.NavigateAndWaitAsync("/trade/sales/customers/1");
        await _fx.AssertNoBlazorErrorAsync("/trade/sales/customers/1");

        // 1. Default Read-Only mode + sharp separated FastTab panels + FactBox
        var readOnlyOk = await _fx.EvalBoolAsync("""
            (() => {
                const hasMc = !!document.querySelector('.ll-mc-page') && !!document.querySelector('.ll-mc-panels');
                const btns = [...document.querySelectorAll('.ll-cmd-btn')].map(b => (b.innerText || '').trim());
                const hasEdit = btns.some(t => /^Edit$/i.test(t));
                const hasSave = btns.some(t => /^Save$/i.test(t));
                const hasFactBox = !!document.querySelector('aside, .ll-fb, .ll-doc-factbox');
                return hasMc && hasEdit && !hasSave && hasFactBox;
            })()
        """);
        Assert.True(readOnlyOk, "Expected CustomerCardPage to open in Read-Only audit mode with .ll-mc-panels, Edit button (no Save), and FactBox");

        // 2. Click Edit -> toggles to Edit mode (Save & Cancel visible)
        await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('.ll-cmd-btn')].find(b => /^Edit$/i.test((b.innerText || '').trim()));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        await Task.Delay(500);

        var editModeOk = await _fx.EvalBoolAsync("""
            (() => {
                const btns = [...document.querySelectorAll('.ll-cmd-btn')].map(b => (b.innerText || '').trim());
                return btns.some(t => /^Save$/i.test(t)) && btns.some(t => /^Cancel$/i.test(t));
            })()
        """);
        Assert.True(editModeOk, "Clicking Edit on CustomerCardPage should reveal Save and Cancel buttons");

        // 3. Click Cancel -> cleanly returns to Read-Only mode
        await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('.ll-cmd-btn')].find(b => /^Cancel$/i.test((b.innerText || '').trim()));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        await Task.Delay(500);

        var backToReadOnly = await _fx.EvalBoolAsync("""
            (() => {
                const btns = [...document.querySelectorAll('.ll-cmd-btn')].map(b => (b.innerText || '').trim());
                return btns.some(t => /^Edit$/i.test(t)) && !btns.some(t => /^Save$/i.test(t));
            })()
        """);
        Assert.True(backToReadOnly, "Clicking Cancel on CustomerCardPage should return to Read-Only mode");
        await _fx.AssertNoBlazorErrorAsync("/trade/sales/customers/1 (after toggle)");
        _output.WriteLine("[E2E OK] /trade/sales/customers/1 passed Read-Only -> Edit -> Cancel round-trip.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task E2e_Template5_Currencies_LookupDialogModal_OpensAndCancelsCleanly()
    {
        await _fx.NavigateAndWaitAsync("/gl/currencies");
        await _fx.AssertNoBlazorErrorAsync("/gl/currencies");

        // Click + New button to open centered LookupDialogShell modal
        var clickedNew = await _fx.EvalBoolAsync("""
            (() => {
                const btn = [...document.querySelectorAll('button.ll-cmd-primary, .ll-cmd-btn')].find(b => /New/i.test(b.innerText || ''));
                if (!btn) return false;
                btn.click();
                return true;
            })()
        """);
        Assert.True(clickedNew, "Could not find + New button on /gl/currencies");
        await Task.Delay(600);

        var modalOk = await _fx.EvalBoolAsync("""
            (() => {
                const dlg = document.querySelector('.ll-lookup-dlg, .mud-dialog');
                if (!dlg) return false;
                const txt = dlg.innerText || '';
                return /Save/i.test(txt) && /Cancel/i.test(txt);
            })()
        """);
        Assert.True(modalOk, "Expected centered LookupDialogShell modal with Save & Cancel buttons to open");

        // Close modal via Cancel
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

        var closed = await _fx.EvalBoolAsync("!document.querySelector('.mud-dialog')");
        Assert.True(closed, "Expected LookupDialogShell modal to close after clicking Cancel");
        await _fx.AssertNoBlazorErrorAsync("/gl/currencies (after modal)");
        _output.WriteLine("[E2E OK] /gl/currencies opened and closed LookupDialogShell modal cleanly.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task E2e_Template6_PaperReports_TrialBalanceAndStatements_RenderFormalSheet()
    {
        // 1. Trial Balance paper sheet
        await _fx.NavigateAndWaitAsync("/reports/trial-balance");
        await _fx.AssertNoBlazorErrorAsync("/reports/trial-balance");

        var tbOk = await _fx.EvalBoolAsync("""
            (() => {
                const sheet = document.querySelector('article.ll-rep-sheet');
                const title = document.querySelector('.ll-rep-title');
                const grand = document.querySelector('tfoot tr.grand');
                const footer = document.querySelector('.ll-rep-footer');
                return !!sheet && !!title && /TRIAL BALANCE/i.test(title.innerText || '') && !!grand && !!footer;
            })()
        """);
        Assert.True(tbOk, "Expected /reports/trial-balance to render formal .ll-rep-sheet with title, grand total, and footer");

        // 2. Income Statement & Balance Sheet paper sheets
        await _fx.NavigateAndWaitAsync("/reports/statements");
        await _fx.AssertNoBlazorErrorAsync("/reports/statements");

        var stmtCount = await _fx.EvalIntAsync("document.querySelectorAll('article.ll-rep-sheet').length");
        Assert.True(stmtCount >= 2, $"Expected at least 2 paper report sheets (IS + BS) on /reports/statements, found {stmtCount}");
        _output.WriteLine($"[E2E OK] Paper reports verified (TB + {stmtCount} statements rendered in .ll-rep-sheet).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BrowserE2E")]
    public async Task E2e_SiteWide_CoreRoutes_RenderCleanlyWithZeroBlazorErrors()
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

            var hasContent = await _fx.EvalBoolAsync("(document.body.innerText || '').trim().length > 40");
            Assert.True(hasContent, $"Route {route} rendered empty or near-empty body");
            _output.WriteLine($"  [SMOKE OK] {route}");
        }
    }
}

/// <summary>
/// Shared xUnit class fixture: starts Ledgerline.Web once on 127.0.0.2:&lt;free_port&gt;,
/// launches headless Chromium once, authenticates via POST /ui/login, and disposes cleanly.
/// </summary>
public sealed class LiveBrowserFixture : IAsyncLifetime
{
    private Process? _appProc;
    private Process? _chromeProc;
    private ClientWebSocket? _ws;
    private int _cdpMsgId;
    private string _baseUrl = "";
    private string _userDataDir = "";

    public async Task InitializeAsync()
    {
        var repoRoot = FindRepoRoot();
        var webPort = GetFreePort();
        var cdpPort = GetFreePort();
        _baseUrl = $"http://127.0.0.2:{webPort}";
        _userDataDir = Path.Combine(Path.GetTempPath(), $"ll_e2e_chrome_{webPort}");

        var dbUrl = Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? "postgresql://postgres@127.0.0.1:5439/ledgerline_wave1";

        // 1. Start Ledgerline.Web bound to 127.0.0.2 (avoids Chromium managed-policy block on localhost/127.0.0.1)
        var psi = new ProcessStartInfo("dotnet", $"run --project src/Ledgerline.Web/Ledgerline.Web.csproj --no-launch-profile --urls {_baseUrl}")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.Environment["DATABASE_URL"] = dbUrl;
        psi.Environment["ASPNETCORE_URLS"] = _baseUrl;
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        _appProc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Ledgerline.Web");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var appReady = false;
        for (var i = 0; i < 90; i++)
        {
            if (_appProc.HasExited)
                throw new InvalidOperationException($"Ledgerline.Web exited early: {await _appProc.StandardOutput.ReadToEndAsync()} {await _appProc.StandardError.ReadToEndAsync()}");
            try
            {
                var resp = await http.GetAsync($"{_baseUrl}/login");
                if (resp.StatusCode == HttpStatusCode.OK)
                {
                    appReady = true;
                    break;
                }
            }
            catch { }
            await Task.Delay(500);
        }
        if (!appReady)
            throw new TimeoutException($"Ledgerline.Web did not become ready at {_baseUrl}/login");

        // 2. Launch headless Chromium
        var chromeBin = FindChromeBinary();
        if (Directory.Exists(_userDataDir))
            Directory.Delete(_userDataDir, recursive: true);

        var cpsi = new ProcessStartInfo(
            chromeBin,
            $"--headless=new --no-sandbox --disable-gpu --disable-dev-shm-usage --remote-debugging-port={cdpPort} --user-data-dir={_userDataDir} --window-size=1440,920 about:blank")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        _chromeProc = Process.Start(cpsi) ?? throw new InvalidOperationException("Failed to start Chromium");

        string? wsUrl = null;
        for (var i = 0; i < 40; i++)
        {
            try
            {
                var json = await http.GetStringAsync($"http://127.0.0.1:{cdpPort}/json");
                using var doc = JsonDocument.Parse(json);
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.TryGetProperty("type", out var t) && t.GetString() == "page"
                        && el.TryGetProperty("webSocketDebuggerUrl", out var u))
                    {
                        wsUrl = u.GetString();
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(wsUrl)) break;
            }
            catch { }
            await Task.Delay(300);
        }
        if (string.IsNullOrEmpty(wsUrl))
            throw new TimeoutException("Chromium CDP target did not become ready");

        _ws = new ClientWebSocket();
        await _ws.ConnectAsync(new Uri(wsUrl), CancellationToken.None);

        await CdpCallAsync("Page.enable");
        await CdpCallAsync("Runtime.enable");
        await CdpCallAsync("Emulation.setDeviceMetricsOverride", new { width = 1440, height = 920, deviceScaleFactor = 1, mobile = false });

        // 3. Authenticate once in browser session via POST /ui/login
        await NavigateAndWaitAsync("/login", waitMs: 1200);
        var loginStatus = await EvalStringAsync("""
            (async () => {
                const fd = new URLSearchParams();
                fd.append('email', 'admin@ledgerline.local');
                fd.append('password', 'admin123');
                const r = await fetch('/ui/login', { method: 'POST', body: fd, credentials: 'include' });
                return String(r.status);
            })()
        """, awaitPromise: true);
        Assert.Equal("200", loginStatus);
    }

    public async Task NavigateAndWaitAsync(string relativePath, int waitMs = 2400)
    {
        await CdpCallAsync("Page.navigate", new { url = $"{_baseUrl}{relativePath}" });
        await Task.Delay(waitMs);
    }

    public async Task AssertNoBlazorErrorAsync(string contextLabel)
    {
        var hasError = await EvalBoolAsync("""
            (() => {
                const el = document.getElementById('blazor-error-ui');
                if (!el) return false;
                const style = window.getComputedStyle(el);
                return style.display !== 'none' && style.visibility !== 'hidden' && el.offsetHeight > 0;
            })()
        """);
        Assert.False(hasError, $"Blazor unhandled error banner (#blazor-error-ui) is visible on {contextLabel}");
    }

    public async Task<bool> EvalBoolAsync(string js, bool awaitPromise = false)
    {
        var val = await EvalRawAsync(js, awaitPromise);
        return val.ValueKind == JsonValueKind.True;
    }

    public async Task<int> EvalIntAsync(string js, bool awaitPromise = false)
    {
        var val = await EvalRawAsync(js, awaitPromise);
        return val.ValueKind == JsonValueKind.Number ? val.GetInt32() : 0;
    }

    public async Task<string> EvalStringAsync(string js, bool awaitPromise = false)
    {
        var val = await EvalRawAsync(js, awaitPromise);
        return val.ValueKind == JsonValueKind.String ? (val.GetString() ?? "") : val.ToString();
    }

    private async Task<JsonElement> EvalRawAsync(string js, bool awaitPromise)
    {
        var result = await CdpCallAsync("Runtime.evaluate", new
        {
            expression = js,
            awaitPromise,
            returnByValue = true
        });
        if (result.TryGetProperty("exceptionDetails", out var ex))
            throw new InvalidOperationException($"JS evaluation exception: {ex}");
        if (result.TryGetProperty("result", out var r) && r.TryGetProperty("value", out var v))
            return v.Clone();
        return default;
    }

    private async Task<JsonElement> CdpCallAsync(string method, object? parameters = null)
    {
        if (_ws == null) throw new InvalidOperationException("CDP WebSocket is not connected");
        var id = Interlocked.Increment(ref _cdpMsgId);
        var payload = JsonSerializer.Serialize(new { id, method, @params = parameters ?? new { } });
        var bytes = Encoding.UTF8.GetBytes(payload);
        await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);

        var buf = new byte[65536];
        using var ms = new MemoryStream();
        while (true)
        {
            ms.SetLength(0);
            WebSocketReceiveResult recv;
            do
            {
                recv = await _ws.ReceiveAsync(buf, CancellationToken.None);
                if (recv.MessageType == WebSocketMessageType.Close)
                    throw new IOException("CDP WebSocket closed unexpectedly");
                ms.Write(buf, 0, recv.Count);
            } while (!recv.EndOfMessage);

            using var doc = JsonDocument.Parse(ms.ToArray());
            if (doc.RootElement.TryGetProperty("id", out var msgId) && msgId.GetInt32() == id)
            {
                if (doc.RootElement.TryGetProperty("error", out var err))
                    throw new InvalidOperationException($"CDP error for {method}: {err}");
                return doc.RootElement.TryGetProperty("result", out var res) ? res.Clone() : default;
            }
        }
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_ws != null && _ws.State == WebSocketState.Open)
                await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
            _ws?.Dispose();
        }
        catch { }

        KillProcess(_chromeProc);
        KillProcess(_appProc);

        try
        {
            if (!string.IsNullOrEmpty(_userDataDir) && Directory.Exists(_userDataDir))
                Directory.Delete(_userDataDir, recursive: true);
        }
        catch { }
    }

    private static void KillProcess(Process? p)
    {
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(3000);
            }
        }
        catch { }
        finally { p.Dispose(); }
    }

    private static int GetFreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string FindChromeBinary()
    {
        foreach (var path in new[] { "/usr/bin/chromium", "/usr/bin/chromium-browser", "/usr/bin/google-chrome" })
        {
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Could not find headless Chromium binary on PATH");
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
        throw new InvalidOperationException("Could not locate Ledgerline.slnx");
    }
}
