using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

public sealed record SyncBookRatesReq(string SourceCode, DateTime? Date = null);

/// Minimal APIs for i18n Localization Bundles, Central-Bank Exchange Rate Sources, and JSON Starter Packs.
public static class LocalizationAndRatesApi
{
    public static void MapLocalizationAndRatesApi(this WebApplication app)
    {
        // ============================================================
        // 1. i18n Localization Dictionaries (/api/i18n)
        // ============================================================
        var i18n = app.MapGroup("/api/i18n");

        i18n.MapGet("/locales", (ILocalizationService svc) =>
            PlatformHttp.Run(() => svc.ListLocales()));

        i18n.MapGet("/{locale}", (ILocalizationService svc, string locale, string? prefix) =>
            PlatformHttp.Run(() =>
            {
                var normalized = LocalizationService.NormalizeLocale(locale);
                var bundle = svc is LocalizationService concrete
                    ? concrete.GetBundle(locale, prefix)
                    : FilterPrefix(svc.GetBundle(locale), prefix);

                return new
                {
                    locale = normalized,
                    prefix = string.IsNullOrWhiteSpace(prefix) ? null : prefix.Trim(),
                    count = bundle.Count,
                    entries = bundle
                };
            }));

        // ============================================================
        // 2. Exchange Rate Sources (/api/rate-sources & book sync)
        // ============================================================
        var rateSources = app.MapGroup("/api/rate-sources");

        rateSources.MapGet("", (RateSourceService svc) =>
            PlatformHttp.Run(() => svc.ListSources()));

        rateSources.MapGet("/{code}/fetch", (
            RateSourceService svc,
            string code,
            DateTime? date,
            CancellationToken ct) =>
            RunAsync(async () =>
            {
                var effectiveDate = date?.Date ?? DateTime.UtcNow.Date;
                var rates = await svc.FetchAsync(code, effectiveDate, ct);
                return new
                {
                    sourceCode = code.Trim().ToUpperInvariant(),
                    date = effectiveDate.ToString("yyyy-MM-dd"),
                    count = rates.Count,
                    rates
                };
            }));

        app.MapPost("/api/books/{bookId:int}/rate-sources/sync", (
            HttpContext http,
            RateSourceService svc,
            int bookId,
            SyncBookRatesReq req,
            CancellationToken ct) =>
            RunAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var effectiveDate = req.Date?.Date ?? DateTime.UtcNow.Date;
                return await svc.SyncIntoBookAsync(uid, bookId, req.SourceCode, effectiveDate, ct);
            }));

        // ============================================================
        // 3. JSON Accounting Starter Packs (/api/starter-packs & apply)
        // ============================================================
        var packs = app.MapGroup("/api/starter-packs");

        packs.MapGet("", (StarterPackService svc) =>
            PlatformHttp.Run(() => svc.ListPacks()));

        packs.MapGet("/{code}", (StarterPackService svc, string code) =>
            PlatformHttp.Run(() => svc.GetPack(code)));

        app.MapPost("/api/books/{bookId:int}/starter-packs/{code}/apply", (
            HttpContext http,
            StarterPackService svc,
            int bookId,
            string code) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ApplyToBook(uid, bookId, code);
            }));
    }

    static IReadOnlyDictionary<string, string> FilterPrefix(IReadOnlyDictionary<string, string> bundle, string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return bundle;

        var trimmed = prefix.Trim();
        return bundle
            .Where(kv => kv.Key.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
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
}
