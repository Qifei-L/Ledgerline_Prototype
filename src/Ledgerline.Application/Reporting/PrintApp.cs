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

/// 出好的打印文件：文件名不带扩展名，扩展名按实际格式（pdf 或退回的 html）。
public sealed record RenderedPrintFile(PdfRenderResult Result, string FileBase)
{
    public string FileName => $"{FileBase}.{(Result.Format.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "html")}";
}

/// 打印成 PDF 的应用层入口：标准报表按报表读权限出 HTML；直接给 HTML 的要报表导出权限。API 只转发、设响应头。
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
            // 渲染是异步的外部进程，不能放进账套锁里：先经统一入口查权限，再渲染。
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
