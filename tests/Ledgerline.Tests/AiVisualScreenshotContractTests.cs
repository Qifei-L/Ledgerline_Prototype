using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Permanent AI Visual Screenshot Regression &amp; DOM Telemetry Contract Suite.
/// Starts a live Ledgerline.Web instance against PostgreSQL 15, invokes the tracked headless
/// Chromium CDP runner (tests/Ledgerline.Tests/VisualQa/capture_visual_qa.py) across all 5+1
/// locked UI templates and the AI Assistant drawer, writes 1440x920 PNGs + manifest_results.json
/// to tests/Ledgerline.Tests/VisualQa/latest/, and asserts zero DOM/routing/overflow regressions.
/// </summary>
[Collection("Postgres")]
public sealed class AiVisualScreenshotContractTests
{
    private readonly ITestOutputHelper _output;

    public AiVisualScreenshotContractTests(ITestOutputHelper output) => _output = output;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Ledgerline.slnx")))
            dir = dir.Parent;
        if (dir == null)
            throw new DirectoryNotFoundException("Could not locate Ledgerline.slnx");
        return dir.FullName;
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "AiVisualScreenshot")]
    public async Task Fail_AiVisualScreenshot_CaptureAllTemplatesAndVerifyZeroDomRegressions()
    {
        var root = RepoRoot();
        var qaDir = Path.Combine(root, "tests", "Ledgerline.Tests", "VisualQa");
        var latestDir = Path.Combine(qaDir, "latest");
        Directory.CreateDirectory(latestDir);

        var webPort = GetFreePort();
        var cdpPort = GetFreePort();
        var baseUrl = $"http://127.0.0.2:{webPort}";
        var dbUrl = Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? "postgresql://postgres@127.0.0.1:5439/ledgerline_wave1";

        var webBin = Path.Combine(root, "src", "Ledgerline.Web", "bin", "Debug", "net10.0");
        var webDll = Path.Combine(webBin, "Ledgerline.Web.dll");
        var openApiDll = Path.Combine(webBin, "Microsoft.AspNetCore.OpenApi.dll");
        var noBuildFlag = (File.Exists(webDll) && File.Exists(openApiDll)) ? "--no-build " : "";
        var psi = new ProcessStartInfo("dotnet", $"run --project src/Ledgerline.Web/Ledgerline.Web.csproj {noBuildFlag}--no-launch-profile --urls {baseUrl}")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.Environment["DATABASE_URL"] = dbUrl;
        psi.Environment["ASPNETCORE_URLS"] = baseUrl;
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";

        using var appProc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Ledgerline.Web");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var ready = false;
            for (var i = 0; i < 60; i++)
            {
                if (appProc.HasExited)
                    throw new InvalidOperationException($"Ledgerline.Web exited early: {await appProc.StandardError.ReadToEndAsync()}");
                try
                {
                    var resp = await http.GetAsync($"{baseUrl}/login");
                    if (resp.StatusCode == HttpStatusCode.OK) { ready = true; break; }
                }
                catch { }
                await Task.Delay(500);
            }
            Assert.True(ready, $"Ledgerline.Web did not become ready on {baseUrl}/login");

            var manifest = new object[]
            {
                new { name = "01_login_page",             route = "/login",                              skip_auth = true, wait_ms = 1200 },
                new { name = "02_dashboard_home",         route = "/",                                   wait_ms = 1600 },
                new { name = "03_gl_entries",             route = "/gl/entries",                         wait_ms = 1600 },
                new { name = "04_gl_entries_filter_open", route = "/gl/entries",                         stay_on_page = true, click_js = "Array.from(document.querySelectorAll('button')).find(b => /Filter/i.test(b.innerText))?.click()", post_click_wait_ms = 900 },
                new { name = "05_gl_registers",           route = "/gl/registers",                       wait_ms = 1400 },
                new { name = "06_gl_vouchers_list",       route = "/gl/vouchers",                        wait_ms = 1400 },
                new { name = "07_sales_invoices",         route = "/sales/invoices",                     wait_ms = 1400 },
                new { name = "08_sales_quotes",           route = "/sales/quotes",                       wait_ms = 1400 },
                new { name = "09_purchases_bills",        route = "/purchases/bills",                    wait_ms = 1400 },
                new { name = "10_purchases_quotes",       route = "/purchases/quotes",                   wait_ms = 1400 },
                new { name = "11_bank_payments",          route = "/finance/bank/payments",              wait_ms = 1400 },
                new { name = "12_supply_inv_entries",     route = "/supply/inventory/entries",           wait_ms = 1400 },
                new { name = "13_customer_card_ro",       route = "/trade/sales/customers/1",            wait_ms = 1400 },
                new { name = "14_gl_account_card_new",    route = "/gl/coa/new",                         wait_ms = 1400 },
                new { name = "15_vendor_card_ro",         route = "/trade/purchases/vendors/1",          wait_ms = 1400 },
                new { name = "16_bank_card_ro",           route = "/finance/bank/accounts/1",            wait_ms = 1400 },
                new { name = "17_fa_card_ro",             route = "/finance/assets/cards/1",             wait_ms = 1400 },
                new { name = "18_currencies_list",        route = "/gl/currencies",                      wait_ms = 1400 },
                new { name = "19_paper_trial_balance",    route = "/reports/trial-balance",              wait_ms = 1800 },
                new { name = "20_paper_statements",       route = "/reports/statements",                 wait_ms = 1800 },
                new { name = "21_paper_ar_aging",         route = "/reporting/subledger/ar-aging",       wait_ms = 1800 },
                new { name = "22_paper_asset_register",   route = "/reporting/subledger/asset-register", wait_ms = 1800 },
                new { name = "23_custom_report_designer", route = "/reporting/custom",                   wait_ms = 1800 },
                new { name = "24_ai_floating_panel",      route = "/gl/entries",                         wait_ms = 1600, click_js = "document.querySelector('.ll-ai-fab')?.click()", post_click_wait_ms = 900 },
                new { name = "25_ai_fullscreen",          route = "/gl/entries",                         stay_on_page = true, click_js = "document.querySelector('.ll-ai-fullscreen-btn')?.click()", post_click_wait_ms = 800 },
                new { name = "26_gateway_status_page",    route = "/setup/gateway/ai",                   wait_ms = 1400 },
                new { name = "27_missing_record_status",  route = "/supply-chain/inventory/items/999",   wait_ms = 1400 },
                new { name = "28_gl_account_card_saved",  route = "/gl/coa/1",                           wait_ms = 1500 },
            };

            var manifestPath = Path.Combine(qaDir, "manifest_all.json");
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

            var scriptPath = Path.Combine(qaDir, "capture_visual_qa.py");
            var pyPsi = new ProcessStartInfo("python3", $"\"{scriptPath}\" --base-url {baseUrl} --cdp-port {cdpPort} --out-dir \"{latestDir}\" --manifest \"{manifestPath}\"")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var pyProc = Process.Start(pyPsi) ?? throw new InvalidOperationException("Failed to start capture_visual_qa.py");
            var pyOut = await pyProc.StandardOutput.ReadToEndAsync();
            var pyErr = await pyProc.StandardError.ReadToEndAsync();
            await pyProc.WaitForExitAsync();

            _output.WriteLine(pyOut);
            Assert.True(pyProc.ExitCode == 0, $"capture_visual_qa.py failed (exit {pyProc.ExitCode}): {pyErr}");

            var resultsPath = Path.Combine(latestDir, "manifest_results.json");
            Assert.True(File.Exists(resultsPath), "manifest_results.json was not written");

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(resultsPath));
            var failures = new List<string>();
            var count = 0;

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                count++;
                var name = item.GetProperty("name").GetString() ?? "";
                var route = item.GetProperty("route").GetString() ?? "";
                var pngBytes = item.GetProperty("pngBytes").GetInt64();
                var tel = item.GetProperty("telemetry");
                var textLen = tel.TryGetProperty("textLen", out var tl) ? tl.GetInt32() : 0;
                var hOverflow = tel.TryGetProperty("horizontalOverflowPx", out var ho) ? ho.GetInt32() : 0;
                var blazorErr = tel.TryGetProperty("blazorError", out var be) && be.GetBoolean();
                var brokenImgs = tel.TryGetProperty("brokenImgs", out var bi) ? bi.GetInt32() : 0;
                var hasNotFound = tel.TryGetProperty("hasNotFound", out var nf) && nf.GetBoolean();

                if (blazorErr) failures.Add($"{name} ({route}): Blazor error UI visible");
                if (hasNotFound && name != "27_missing_record_status") failures.Add($"{name} ({route}): 404 / NotFound");
                if (hOverflow > 0) failures.Add($"{name} ({route}): Horizontal overflow {hOverflow}px");
                if (brokenImgs > 0) failures.Add($"{name} ({route}): {brokenImgs} broken image(s)");
                if (textLen < 60) failures.Add($"{name} ({route}): Near-empty body (textLen={textLen})");
                if (pngBytes < 5000) failures.Add($"{name} ({route}): Screenshot too small ({pngBytes} bytes)");
            }

            Assert.Equal(manifest.Length, count);
            Assert.True(failures.Count == 0,
                $"AI Visual Screenshot Regression detected {failures.Count} issue(s):\n" + string.Join("\n", failures));
        }
        finally
        {
            if (!appProc.HasExited)
            {
                try { appProc.Kill(entireProcessTree: true); } catch { }
            }
        }
    }
}
