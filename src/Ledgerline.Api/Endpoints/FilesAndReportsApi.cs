using Ledgerline.Application.Files;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for the File Center, Document Archive & Field History, and the 27 Standard Reports + Export Engine.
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
            int bookId,
            string? entityType,
            int? entityId,
            string? entityCode,
            string? tag,
            string? search) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                if (!string.IsNullOrWhiteSpace(entityType))
                    return files.ListByEntity(uid, bookId, entityType, entityId, entityCode);
                return files.ListByBook(uid, bookId, tag, search);
            }));

        bookGroup.MapPost("/files", (
            HttpContext http,
            FileCenterService files,
            int bookId,
            UploadFileReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return files.Upload(uid, bookId, req);
            }, StatusCodes.Status201Created));

        bookGroup.MapPut("/files/{id:int}", (
            HttpContext http,
            FileCenterService files,
            int bookId,
            int id,
            RelinkFileReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return files.AttachOrRelink(uid, bookId, id, req);
            }));

        bookGroup.MapGet("/files/{id:int}/download", (
            HttpContext http,
            FileCenterService files,
            int bookId,
            int id) =>
            RunResult(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var (meta, content) = files.Download(uid, bookId, id);
                return Results.File(content, meta.ContentType, meta.FileName);
            }));

        bookGroup.MapDelete("/files/{id:int}", (
            HttpContext http,
            FileCenterService files,
            int bookId,
            int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                files.Delete(uid, bookId, id);
                return new { deleted = id };
            }));

        // ============================================================
        // 2. Document Archives & Field-Level History (/api/books/{bookId}/history)
        // ============================================================
        bookGroup.MapGet("/history/archives", (
            HttpContext http,
            DocumentHistoryService history,
            int bookId,
            string? docType,
            string? docNo) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return history.ListArchives(uid, bookId, docType, docNo);
            }));

        bookGroup.MapPost("/history/archives", (
            HttpContext http,
            DocumentHistoryService history,
            int bookId,
            CreateArchiveReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return history.ArchiveDocument(uid, bookId, req);
            }, StatusCodes.Status201Created));

        bookGroup.MapGet("/history/changes", (
            HttpContext http,
            DocumentHistoryService history,
            int bookId,
            string? entityType,
            int? entityId,
            string? entityCode,
            string? fieldName,
            DateTime? from,
            DateTime? to,
            int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return history.QueryChanges(uid, bookId, entityType, entityId, entityCode, fieldName, from, to, limit ?? 200);
            }));

        bookGroup.MapPost("/history/changes", (
            HttpContext http,
            DocumentHistoryService history,
            int bookId,
            RecordFieldChangesReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return history.RecordDiff(uid, bookId, req);
            }, StatusCodes.Status201Created));

        // ============================================================
        // 3. Standard Reports & Export Engine (/api/books/{bookId}/standard-reports)
        // ============================================================
        bookGroup.MapGet("/standard-reports", (
            HttpContext http,
            StandardReportService reports,
            AccessControlService access,
            MultiBookManager books,
            int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                if (books.FindRecord(bookId) == null)
                    throw new NotFoundDomainException($"账套不存在：#{bookId}");
                access.RequirePermission(uid, bookId, Permissions.ReportsRead);
                return reports.ListDefinitions();
            }));

        bookGroup.MapGet("/standard-reports/{code}", (
            HttpContext http,
            StandardReportService reports,
            int bookId,
            string code,
            DateTime? from,
            DateTime? to,
            DateTime? asOf,
            string? party) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return reports.Run(uid, bookId, code, from, to, asOf, party, forExport: false);
            }));

        bookGroup.MapGet("/standard-reports/{code}/export", (
            HttpContext http,
            StandardReportService reports,
            int bookId,
            string code,
            string? format,
            DateTime? from,
            DateTime? to,
            DateTime? asOf,
            string? party) =>
            RunResult(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var report = reports.Run(uid, bookId, code, from, to, asOf, party, forExport: true);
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
