using Ledgerline.Application.Files;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for the File Center, Document Archive & Field History, and the 27 Standard Reports + Export Engine.
/// 只转发：权限、锁、审计都在服务里经统一入口完成；下载和导出只把结果包成文件。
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

        bookGroup.MapGet("/history/changes", (
            HttpContext http,
            DocumentHistoryService history,
            string? entityType,
            int? entityId,
            string? entityCode,
            string? fieldName,
            DateTime? from,
            DateTime? to,
            int? limit) =>
            ApiExecutor.App(http, c => history.QueryChanges(c, entityType, entityId, entityCode, fieldName, from, to, limit ?? 200)));

        bookGroup.MapPost("/history/changes", (HttpContext http, DocumentHistoryService history, RecordFieldChangesReq req) =>
            ApiExecutor.App(http, c => history.RecordDiff(c, req), StatusCodes.Status201Created));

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
            string code,
            string? format,
            DateTime? from,
            DateTime? to,
            DateTime? asOf,
            string? party) =>
            RunResult(() =>
            {
                var report = reports.Run(PlatformHttp.CallerOf(http), code, from, to, asOf, party, forExport: true);
                var fmt = (format ?? "csv").Trim().ToLowerInvariant();
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd");

                return fmt switch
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
                    _ => throw new ArgumentException($"不支持的导出格式：{format}（支持：csv / excel / html）")
                };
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
