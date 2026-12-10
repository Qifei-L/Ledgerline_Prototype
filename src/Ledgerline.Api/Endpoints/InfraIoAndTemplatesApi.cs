using Ledgerline.Application.Platform;
using Ledgerline.Application.Reporting;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.GeneralLedger;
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

        mailInfra.MapGet("/accounts", (HttpContext http, InfraIoApp io) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return io.MailAccounts(uid);
            }));

        mailInfra.MapPost("/accounts", (HttpContext http, InfraIoApp io, UpsertEmailAccountReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return io.UpsertMailAccount(uid, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        mailInfra.MapDelete("/accounts/{id:int}", (HttpContext http, InfraIoApp io, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var deleted = io.DeleteMailAccount(uid, id, PlatformHttp.ClientIp(http));
                return new { deleted, id };
            }));

        var bookGroup = app.MapGroup("/api/books/{bookId:int}");

        bookGroup.MapGet("/mail/scenarios", (HttpContext http, InfraIoApp io, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return io.MailScenarios(uid, bookId);
            }));

        bookGroup.MapPut("/mail/scenarios", (
            HttpContext http,
            InfraIoApp io,
            int bookId,
            UpsertBookEmailScenarioReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scenario = ParseEnum<EmailScenario>(req.Scenario, L.T("Mail scenario"));
                return io.UpsertMailScenario(uid, bookId, new UpsertEmailScenarioReq(
                    scenario,
                    req.AccountCode,
                    req.SubjectTemplate,
                    req.BodyTemplate,
                    req.Active), PlatformHttp.ClientIp(http));
            }));

        bookGroup.MapPost("/mail/send", (
            HttpContext http,
            InfraIoApp io,
            int bookId,
            SendMailByScenarioReq req,
            CancellationToken ct) =>
            RunAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scenario = ParseEnum<EmailScenario>(req.Scenario, L.T("Mail scenario"));
                List<EmailAttachment>? attachments = null;
                if (req.Attachments is { Count: > 0 })
                {
                    attachments = req.Attachments.Select(a => new EmailAttachment(
                        string.IsNullOrWhiteSpace(a.FileName) ? "attachment.bin" : a.FileName.Trim(),
                        string.IsNullOrWhiteSpace(a.ContentType) ? "application/octet-stream" : a.ContentType.Trim(),
                        Convert.FromBase64String(a.Base64Content ?? ""))).ToList();
                }

                return await io.SendMailAsync(
                    uid,
                    bookId,
                    scenario,
                    req.To ?? [],
                    req.Tokens,
                    attachments,
                    req.Cc,
                    PlatformHttp.ClientIp(http),
                    ct);
            }));

        bookGroup.MapGet("/mail/outbox", (HttpContext http, InfraIoApp io, int bookId, int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return io.MailOutbox(uid, bookId, limit ?? 100);
            }));

        // ============================================================
        // 2. Excel / CSV Batch Import (/api/books/{bookId}/import/{kind})
        // ============================================================
        bookGroup.MapPost("/import/{kind}", (
            HttpContext http,
            InfraIoApp io,
            int bookId,
            string kind,
            SpreadsheetImportReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var entityKind = ParseEnum<ImportEntityKind>(kind, L.T("Import entity type"));
                return io.Import(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)), entityKind, req.Content, req.DryRun);
            }));

        // ============================================================
        // 3. PDF Rendering (/api/books/{bookId}/pdf/render)
        // ============================================================
        bookGroup.MapPost("/pdf/render", (
            HttpContext http,
            PrintApp print,
            int bookId,
            RenderPdfReq req,
            CancellationToken ct) =>
            RunResultAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var file = await print.RenderPdfAsync(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)), req, ct);
                http.Response.Headers["X-Pdf-Engine"] = file.Result.EngineName;
                http.Response.Headers["X-Pdf-Native"] = file.Result.NativePdfUsed ? "true" : "false";
                return Results.File(file.Result.Bytes, file.Result.ContentType, file.FileName);
            }));

        // ============================================================
        // 4. RapidStart Configuration Packages (/api/books/{bookId}/config-packages/*)
        // ============================================================
        bookGroup.MapGet("/config-packages/export", (
            HttpContext http,
            InfraIoApp io,
            int bookId,
            string? packageCode,
            string? name) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return io.ExportPackage(uid, bookId, packageCode ?? "", name ?? "", PlatformHttp.ClientIp(http));
            }));

        bookGroup.MapPost("/config-packages/apply", (
            HttpContext http,
            InfraIoApp io,
            int bookId,
            ApplyConfigPackageReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return io.ApplyPackage(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)), req.Package, req.DryRun);
            }));
    }

    static TEnum ParseEnum<TEnum>(string? raw, string label) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException(L.T("{0} cannot be empty", label));

        var compact = raw.Trim().Replace("-", "").Replace("_", "").Replace(" ", "");
        if (Enum.TryParse<TEnum>(compact, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;

        var allowed = string.Join(" / ", Enum.GetNames<TEnum>());
        throw new ArgumentException(L.T("Unknown {0}: {1} (available: {2})", label, raw, allowed));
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
