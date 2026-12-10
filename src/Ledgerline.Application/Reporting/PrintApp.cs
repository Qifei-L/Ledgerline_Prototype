using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Reporting;

public sealed record RenderPdfReq(
    string? ReportCode = null,
    DateTime? AsOf = null,
    DateTime? From = null,
    DateTime? To = null,
    string? Party = null,
    bool? Landscape = null,
    string? PageSize = null,
    string? HeaderText = null,
    string? FooterText = null,
    string? Html = null);

/// The print file that was produced: the file name has no extension, and the extension follows the actual format (pdf or the fallback html).
public sealed record RenderedPrintFile(PdfRenderResult Result, string FileBase)
{
    public string FileName => $"{FileBase}.{(Result.Format.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "html")}";
}

/// The application-layer entry for printing to PDF: standard reports produce HTML by report read permission; giving HTML directly needs report export permission. The API only forwards and sets the response headers.
public sealed class PrintApp(
    StandardReportService reports,
    IPdfRenderer pdfRenderer,
    MultiBookManager books,
    BookCommandExecutor exec,
    OutputAuditApp output)
{
    public async Task<RenderedPrintFile> RenderPdfAsync(Caller c, RenderPdfReq req, CancellationToken ct)
    {
        string html;
        string fileBase;
        string what;
        bool defaultLandscape = false;

        if (!string.IsNullOrWhiteSpace(req.ReportCode))
        {
            var report = reports.Run(c, req.ReportCode.Trim(), req.From, req.To, req.AsOf, req.Party, forExport: true);
            html = reports.ExportPrintHtml(report);
            fileBase = $"{report.Code}-{DateTime.UtcNow:yyyyMMdd}";
            what = report.Title;
            defaultLandscape = report.Columns.Count > 6;
        }
        else if (!string.IsNullOrWhiteSpace(req.Html))
        {
            if (books.FindRecord(c.BookId) == null)
                throw new NotFoundDomainException(L.T("Book does not exist: #{0}", c.BookId));
            // Rendering is an asynchronous external process and cannot be put inside the book lock: first check permission through the unified entry, then render.
            exec.Read(c, Permissions.ReportsExport, _ => 0);
            html = req.Html;
            fileBase = $"document-{c.BookId}-{DateTime.UtcNow:yyyyMMdd}";
            what = string.IsNullOrWhiteSpace(req.HeaderText) ? L.T("Document") : req.HeaderText.Trim();
        }
        else
        {
            throw new ArgumentException(L.T("Provide reportCode or html content"));
        }

        var opts = new PdfRenderOptions(
            PageSize: string.IsNullOrWhiteSpace(req.PageSize) ? "A4" : req.PageSize.Trim(),
            Landscape: req.Landscape ?? defaultLandscape,
            HeaderText: req.HeaderText ?? "",
            FooterText: req.FooterText ?? "");

        var rendered = await pdfRenderer.RenderHtmlAsync(html, opts, ct);
        output.Printed(c, L.T("{0} (PDF {1}.pdf)", what, fileBase));
        return new RenderedPrintFile(rendered, fileBase);
    }
}
