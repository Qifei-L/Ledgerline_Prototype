using Ledgerline.Application.Files;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for the File Center, Document Archive & Field History, and the 27 Standard Reports + Export Engine.
/// Only forwards: permissions, lock and audit are all done in the service through the unified entry; download and export only wrap the result as a file.
public static class FilesAndReportsApi
{
    public static void MapFilesAndReportsApi(this WebApplication app)
    {
        var bookGroup = app.MapGroup("/api/books/{bookId:int}");

        // ============================================================
        // 1. File Center (/api/books/{bookId}/files)
        // ============================================================
        bookGroup.MapGet("/files", (
            HttpContext http,
            FileCenterService files,
            string? entityType,
            int? entityId,
            string? entityCode,
            string? tag,
            string? search) =>
            ApiExecutor.App(http, c => !string.IsNullOrWhiteSpace(entityType)
                ? files.ListByEntity(c, entityType, entityId, entityCode)
                : files.ListByBook(c, tag, search)));

        bookGroup.MapPost("/files", (HttpContext http, FileCenterService files, UploadFileReq req) =>
            ApiExecutor.App(http, c => files.Upload(c, req), StatusCodes.Status201Created));

        bookGroup.MapPut("/files/{id:int}", (HttpContext http, FileCenterService files, int id, RelinkFileReq req) =>
            ApiExecutor.App(http, c => files.AttachOrRelink(c, id, req)));

        bookGroup.MapGet("/files/{id:int}/download", (HttpContext http, FileCenterService files, int id) =>
            RunResult(() =>
            {
                var (meta, content) = files.Download(PlatformHttp.CallerOf(http), id);
                return Results.File(content, meta.ContentType, meta.FileName);
            }));

        bookGroup.MapDelete("/files/{id:int}", (HttpContext http, FileCenterService files, int id) =>
            ApiExecutor.App(http, c =>
            {
                files.Delete(c, id);
                return new { deleted = id };
            }));

        // ============================================================
        // 2. Document Archives & Field-Level History (/api/books/{bookId}/history)
        // ============================================================
        bookGroup.MapGet("/history/archives", (HttpContext http, DocumentHistoryService history, string? docType, string? docNo) =>
            ApiExecutor.App(http, c => history.ListArchives(c, docType, docNo)));

        bookGroup.MapPost("/history/archives", (HttpContext http, DocumentHistoryService history, CreateArchiveReq req) =>
            ApiExecutor.App(http, c => history.ArchiveDocument(c, req), StatusCodes.Status201Created));

        // Field changes are no longer recorded here: the ledger's own change log (the change-log of the G/L API) is the only change log.

        // ============================================================
        // 3. Standard Reports & Export Engine (/api/books/{bookId}/standard-reports)
        // ============================================================
        bookGroup.MapGet("/standard-reports", (HttpContext http, StandardReportService reports) =>
            ApiExecutor.App(http, c => reports.ListDefinitions(c)));

        bookGroup.MapGet("/standard-reports/{code}", (
            HttpContext http,
            StandardReportService reports,
            string code,
            DateTime? from,
            DateTime? to,
            DateTime? asOf,
            string? party) =>
            ApiExecutor.App(http, c => reports.Run(c, code, from, to, asOf, party, forExport: false)));

        bookGroup.MapGet("/standard-reports/{code}/export", (
            HttpContext http,
            StandardReportService reports,
            OutputAuditApp output,
            string code,
            string? format,
            DateTime? from,
            DateTime? to,
            DateTime? asOf,
            string? party) =>
            RunResult(() =>
            {
                var caller = PlatformHttp.CallerOf(http);
                var report = reports.Run(caller, code, from, to, asOf, party, forExport: true);
                var fmt = (format ?? "csv").Trim().ToLowerInvariant();
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd");

                var result = fmt switch
                {
                    "csv" => Results.File(
                        reports.ExportCsv(report),
                        "text/csv; charset=utf-8",
                        $"{report.Code}-{stamp}.csv"),
                    "excel" or "xls" => Results.File(
                        reports.ExportExcelXml(report),
                        "application/vnd.ms-excel; charset=utf-8",
                        $"{report.Code}-{stamp}.xls"),
                    "html" or "print" => Results.Content(
                        reports.ExportPrintHtml(report),
                        "text/html; charset=utf-8"),
                    _ => throw new ArgumentException(L.T("Unsupported export format: {0} (supported: csv / excel / html)", format))
                };
                if (fmt is "html" or "print") output.Printed(caller, report.Title);
                else output.Exported(caller, report.Title, $"{report.Code}-{stamp}.{(fmt == "csv" ? "csv" : "xls")}");
                return result;
            }));
    }

    static IResult RunResult(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (UnauthorizedDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (ForbiddenDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "forbidden", requiredPermission = e.RequiredPermission }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (NotFoundDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        }
        catch (ConflictDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "conflict" }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (ArgumentException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
        catch (FormatException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
    }
}
