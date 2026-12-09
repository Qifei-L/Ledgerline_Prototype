using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Infrastructure.IO;

/// Renders HTML documents to native PDF using local headless Edge/Chrome (full Noto Sans Khmer & CJK support),
/// and gracefully falls back to print-ready A4 HTML bytes when headless rendering is unavailable or disabled.
public sealed class HtmlAndHeadlessPdfRenderer : IPdfRenderer
{
    readonly bool _enableHeadless;
    readonly string? _configuredBrowserPath;
    readonly TimeSpan _timeout;

    public HtmlAndHeadlessPdfRenderer(IConfiguration? configuration = null)
    {
        _enableHeadless = !string.Equals(
            configuration?["Pdf:EnableHeadlessBrowser"] ?? Environment.GetEnvironmentVariable("LEDGERLINE_PDF_HEADLESS"),
            "false",
            StringComparison.OrdinalIgnoreCase);

        _configuredBrowserPath = configuration?["Pdf:ExecutablePath"]
            ?? Environment.GetEnvironmentVariable("LEDGERLINE_PDF_BROWSER");

        var timeoutSec = 20;
        if (int.TryParse(configuration?["Pdf:TimeoutSeconds"], out var configuredSec) && configuredSec is >= 3 and <= 120)
            timeoutSec = configuredSec;
        _timeout = TimeSpan.FromSeconds(timeoutSec);
    }

    public async Task<PdfRenderResult> RenderHtmlAsync(
        string html,
        PdfRenderOptions? options = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(html))
            throw new ArgumentException("待渲染的 HTML 内容不能为空");

        var opts = options ?? new PdfRenderOptions();
        var preparedHtml = PreparePrintHtml(html, opts);

        if (_enableHeadless)
        {
            var browserPath = ResolveHeadlessBrowserPath();
            if (browserPath != null)
            {
                var pdfBytes = await TryRenderWithHeadlessBrowserAsync(browserPath, preparedHtml, ct);
                if (pdfBytes != null)
                {
                    return new PdfRenderResult(
                        Format: "pdf",
                        ContentType: "application/pdf",
                        Bytes: pdfBytes,
                        NativePdfUsed: true,
                        EngineName: Path.GetFileNameWithoutExtension(browserPath));
                }
            }
        }

        return new PdfRenderResult(
            Format: "html",
            ContentType: "text/html; charset=utf-8",
            Bytes: Encoding.UTF8.GetBytes(preparedHtml),
            NativePdfUsed: false,
            EngineName: "html-print-fallback");
    }

    string? ResolveHeadlessBrowserPath()
    {
        if (!string.IsNullOrWhiteSpace(_configuredBrowserPath) && File.Exists(_configuredBrowserPath))
            return _configuredBrowserPath;

        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (!string.IsNullOrEmpty(pf86))
            {
                candidates.Add(Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"));
                candidates.Add(Path.Combine(pf86, "Google", "Chrome", "Application", "chrome.exe"));
            }
            if (!string.IsNullOrEmpty(pf))
            {
                candidates.Add(Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe"));
                candidates.Add(Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"));
            }
            if (!string.IsNullOrEmpty(localApp))
            {
                candidates.Add(Path.Combine(localApp, "Google", "Chrome", "Application", "chrome.exe"));
                candidates.Add(Path.Combine(localApp, "Microsoft", "Edge", "Application", "msedge.exe"));
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates.Add("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");
            candidates.Add("/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge");
        }
        else
        {
            candidates.Add("/usr/bin/chromium");
            candidates.Add("/usr/bin/chromium-browser");
            candidates.Add("/usr/bin/google-chrome");
            candidates.Add("/usr/bin/microsoft-edge");
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    async Task<byte[]?> TryRenderWithHeadlessBrowserAsync(string browserPath, string html, CancellationToken ct)
    {
        var workDir = Path.Combine(Path.GetTempPath(), $"ledgerline-pdf-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(workDir);
            var inputPath = Path.Combine(workDir, "input.html");
            var outputPath = Path.Combine(workDir, "output.pdf");
            var profileDir = Path.Combine(workDir, "profile");

            await File.WriteAllTextAsync(inputPath, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);

            var psi = new ProcessStartInfo
            {
                FileName = browserPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--disable-gpu");
            psi.ArgumentList.Add("--no-sandbox");
            psi.ArgumentList.Add("--disable-extensions");
            psi.ArgumentList.Add("--no-first-run");
            psi.ArgumentList.Add("--disable-dev-shm-usage");
            psi.ArgumentList.Add("--no-pdf-header-footer");
            psi.ArgumentList.Add($"--user-data-dir={profileDir}");
            psi.ArgumentList.Add($"--print-to-pdf={outputPath}");
            psi.ArgumentList.Add(new Uri(inputPath).AbsoluteUri);

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_timeout);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* best-effort cleanup */ }
                return null;
            }

            if (proc.ExitCode != 0 || !File.Exists(outputPath))
                return null;

            var bytes = await File.ReadAllBytesAsync(outputPath, ct);
            if (bytes.Length < 5 || bytes[0] != (byte)'%' || bytes[1] != (byte)'P' || bytes[2] != (byte)'D' || bytes[3] != (byte)'F')
                return null;

            return bytes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(workDir))
                    Directory.Delete(workDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races
            }
        }
    }

    static string PreparePrintHtml(string html, PdfRenderOptions opts)
    {
        var pageSize = string.IsNullOrWhiteSpace(opts.PageSize) ? "A4" : opts.PageSize.Trim();
        var orientation = opts.Landscape ? "landscape" : "portrait";

        var printCss = new StringBuilder();
        printCss.AppendLine("<style data-ledgerline-pdf=\"true\">");
        printCss.AppendLine($"@page {{ size: {pageSize} {orientation}; margin: 14mm 12mm; }}");
        printCss.AppendLine("body { font-family: 'Noto Sans Khmer', 'Inter', 'PingFang SC', 'Hiragino Sans GB', 'Microsoft YaHei', system-ui, -apple-system, sans-serif; }");
        printCss.AppendLine(".ll-pdf-banner { font-size: 10px; color: #475569; border-bottom: 1px solid #cbd5e1; padding-bottom: 4px; margin-bottom: 10px; }");
        printCss.AppendLine(".ll-pdf-footer { font-size: 10px; color: #64748b; border-top: 1px solid #cbd5e1; padding-top: 6px; margin-top: 14px; text-align: right; }");
        printCss.AppendLine("@media print { .no-print { display: none !important; } }");
        printCss.AppendLine("</style>");

        var headerHtml = string.IsNullOrWhiteSpace(opts.HeaderText)
            ? ""
            : $"<div class=\"ll-pdf-banner\">{WebUtility.HtmlEncode(opts.HeaderText)}</div>";
        var footerHtml = string.IsNullOrWhiteSpace(opts.FooterText)
            ? ""
            : $"<div class=\"ll-pdf-footer\">{WebUtility.HtmlEncode(opts.FooterText)}</div>";

        var trimmed = html.TrimStart();
        var isFullDoc = trimmed.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
                        || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase);

        if (!isFullDoc)
        {
            return $"<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"UTF-8\">{printCss}</head><body>{headerHtml}{html}{footerHtml}</body></html>";
        }

        var result = html;
        var headEnd = result.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (headEnd >= 0)
            result = result.Insert(headEnd, printCss.ToString());

        if (!string.IsNullOrEmpty(headerHtml))
        {
            var bodyStart = result.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            if (bodyStart >= 0)
            {
                var bodyCloseBracket = result.IndexOf('>', bodyStart);
                if (bodyCloseBracket >= 0)
                    result = result.Insert(bodyCloseBracket + 1, headerHtml);
            }
        }

        if (!string.IsNullOrEmpty(footerHtml))
        {
            var bodyEnd = result.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (bodyEnd >= 0)
                result = result.Insert(bodyEnd, footerHtml);
        }

        return result;
    }
}
