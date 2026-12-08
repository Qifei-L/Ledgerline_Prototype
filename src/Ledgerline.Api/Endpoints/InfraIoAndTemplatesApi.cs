using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

public sealed record UpsertBookEmailScenarioReq(
    string Scenario,
    string AccountCode,
    string SubjectTemplate,
    string BodyTemplate,
    bool Active = true);

public sealed record SendMailAttachmentReq(
    string FileName,
    string ContentType,
    string Base64Content);

public sealed record SendMailByScenarioReq(
    string Scenario,
    List<string> To,
    Dictionary<string, string>? Tokens = null,
    List<string>? Cc = null,
    List<SendMailAttachmentReq>? Attachments = null);

public sealed record SpreadsheetImportReq(
    string Content,
    bool DryRun = true);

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

public sealed record ApplyConfigPackageReq(
    ConfigPackageSnapshot Package,
    bool DryRun = false);

/// Minimal APIs for Mail & Email Scenarios, Spreadsheet Batch Import (CSV/Excel XML),
/// PDF Rendering, and RapidStart Configuration Packages.
public static class InfraIoAndTemplatesApi
{
    public static void MapInfraIoAndTemplatesApi(this WebApplication app)
    {
        // ============================================================
        // 1. Mail Accounts & Per-Book Email Scenarios (/api/infra/mail, /api/books/{bookId}/mail)
        // ============================================================
        var mailInfra = app.MapGroup("/api/infra/mail");

        mailInfra.MapGet("/accounts", (HttpContext http, IEmailService mail) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mail.ListAccounts(uid);
            }));

        mailInfra.MapPost("/accounts", (HttpContext http, IEmailService mail, UpsertEmailAccountReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mail.UpsertAccount(uid, req);
            }, StatusCodes.Status201Created));

        mailInfra.MapDelete("/accounts/{id:int}", (HttpContext http, IEmailService mail, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var deleted = mail.DeleteAccount(uid, id);
                return new { deleted, id };
            }));

        var bookGroup = app.MapGroup("/api/books/{bookId:int}");

        bookGroup.MapGet("/mail/scenarios", (HttpContext http, IEmailService mail, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mail.ListScenarios(uid, bookId);
            }));

        bookGroup.MapPut("/mail/scenarios", (
            HttpContext http,
            IEmailService mail,
            int bookId,
            UpsertBookEmailScenarioReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scenario = ParseEnum<EmailScenario>(req.Scenario, "邮件场景");
                return mail.UpsertScenario(uid, bookId, new UpsertEmailScenarioReq(
                    scenario,
                    req.AccountCode,
                    req.SubjectTemplate,
                    req.BodyTemplate,
                    req.Active));
            }));

        bookGroup.MapPost("/mail/send", (
            HttpContext http,
            IEmailService mail,
            int bookId,
            SendMailByScenarioReq req,
            CancellationToken ct) =>
            RunAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scenario = ParseEnum<EmailScenario>(req.Scenario, "邮件场景");
                List<EmailAttachment>? attachments = null;
                if (req.Attachments is { Count: > 0 })
                {
                    attachments = req.Attachments.Select(a => new EmailAttachment(
                        string.IsNullOrWhiteSpace(a.FileName) ? "attachment.bin" : a.FileName.Trim(),
                        string.IsNullOrWhiteSpace(a.ContentType) ? "application/octet-stream" : a.ContentType.Trim(),
                        Convert.FromBase64String(a.Base64Content ?? ""))).ToList();
                }

                return await mail.SendByScenarioAsync(
                    uid,
                    bookId,
                    scenario,
                    req.To ?? [],
                    req.Tokens,
                    attachments,
                    req.Cc,
                    ct);
            }));

        bookGroup.MapGet("/mail/outbox", (HttpContext http, IEmailService mail, int bookId, int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mail.ListOutbox(uid, bookId, limit ?? 100);
            }));

        // ============================================================
        // 2. Excel / CSV Batch Import (/api/books/{bookId}/import/{kind})
        // ============================================================
        bookGroup.MapPost("/import/{kind}", (
            HttpContext http,
            ISpreadsheetImporter importer,
            int bookId,
            string kind,
            SpreadsheetImportReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var entityKind = ParseEnum<ImportEntityKind>(kind, "导入实体类型");
                return importer.Import(uid, bookId, entityKind, req.Content, req.DryRun);
            }));

        // ============================================================
        // 3. PDF Rendering (/api/books/{bookId}/pdf/render)
        // ============================================================
        bookGroup.MapPost("/pdf/render", (
            HttpContext http,
            StandardReportService reports,
            IPdfRenderer pdfRenderer,
            AccessControlService access,
            MultiBookManager books,
            int bookId,
            RenderPdfReq req,
            CancellationToken ct) =>
            RunResultAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                string html;
                string fileBase;
                bool defaultLandscape = false;

                if (!string.IsNullOrWhiteSpace(req.ReportCode))
                {
                    var report = reports.Run(
                        new Caller(uid, bookId, PlatformHttp.ClientIp(http)),
                        req.ReportCode.Trim(),
                        req.From,
                        req.To,
                        req.AsOf,
                        req.Party,
                        forExport: true);
                    html = reports.ExportPrintHtml(report);
                    fileBase = $"{report.Code}-{DateTime.UtcNow:yyyyMMdd}";
                    defaultLandscape = report.Columns.Count > 6;
                }
                else if (!string.IsNullOrWhiteSpace(req.Html))
                {
                    if (books.FindRecord(bookId) == null)
                        throw new NotFoundDomainException($"账套不存在：#{bookId}");
                    access.RequirePermission(uid, bookId, Permissions.ReportsExport);
                    html = req.Html;
                    fileBase = $"document-{bookId}-{DateTime.UtcNow:yyyyMMdd}";
                }
                else
                {
                    throw new ArgumentException("请提供 reportCode 或 html 内容");
                }

                var opts = new PdfRenderOptions(
                    PageSize: string.IsNullOrWhiteSpace(req.PageSize) ? "A4" : req.PageSize.Trim(),
                    Landscape: req.Landscape ?? defaultLandscape,
                    HeaderText: req.HeaderText ?? "",
                    FooterText: req.FooterText ?? "");

                var rendered = await pdfRenderer.RenderHtmlAsync(html, opts, ct);
                http.Response.Headers["X-Pdf-Engine"] = rendered.EngineName;
                http.Response.Headers["X-Pdf-Native"] = rendered.NativePdfUsed ? "true" : "false";

                var ext = rendered.Format.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "html";
                return Results.File(rendered.Bytes, rendered.ContentType, $"{fileBase}.{ext}");
            }));

        // ============================================================
        // 4. RapidStart Configuration Packages (/api/books/{bookId}/config-packages/*)
        // ============================================================
        bookGroup.MapGet("/config-packages/export", (
            HttpContext http,
            IConfigPackageService packages,
            int bookId,
            string? packageCode,
            string? name) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return packages.ExportBookPackage(uid, bookId, packageCode ?? "", name ?? "");
            }));

        bookGroup.MapPost("/config-packages/apply", (
            HttpContext http,
            IConfigPackageService packages,
            int bookId,
            ApplyConfigPackageReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return packages.ApplyPackage(uid, bookId, req.Package, req.DryRun);
            }));
    }

    static TEnum ParseEnum<TEnum>(string? raw, string label) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException($"{label}不能为空");

        var compact = raw.Trim().Replace("-", "").Replace("_", "").Replace(" ", "");
        if (Enum.TryParse<TEnum>(compact, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;

        var allowed = string.Join(" / ", Enum.GetNames<TEnum>());
        throw new ArgumentException($"未知{label}：{raw}（可选：{allowed}）");
    }

    static async Task<IResult> RunAsync(Func<Task<object?>> action, int successStatus = StatusCodes.Status200OK)
    {
        try
        {
            var data = await action();
            return successStatus switch
            {
                StatusCodes.Status201Created => Results.Json(data, statusCode: StatusCodes.Status201Created),
                StatusCodes.Status204NoContent => Results.NoContent(),
                _ => Results.Ok(data)
            };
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

    static async Task<IResult> RunResultAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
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
