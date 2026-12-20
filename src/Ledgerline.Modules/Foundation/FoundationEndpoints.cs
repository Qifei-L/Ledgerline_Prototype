using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Foundation;

public sealed record UpsertCodeApiRequest(string Code, string Description);

public delegate Task<CallerContext> BookCallerResolver(HttpContext ctx, string bookSlug, CancellationToken ct);

public static class FoundationEndpoints
{
    public static RouteGroupBuilder MapFoundationEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var fnd = bookGroup.MapGroup("/foundation").WithTags("Foundation");

        fnd.MapGet("/company", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCompanyInfoAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPut("/company", async (HttpContext ctx, string bookSlug, UpdateCompanyInfoRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateCompanyInfoAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fnd.MapGet("/no-series", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListNoSeriesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/no-series", async (HttpContext ctx, string bookSlug, SaveNoSeriesRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertNoSeriesAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fnd.MapGet("/source-codes", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSourceCodesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/source-codes", async (HttpContext ctx, string bookSlug, UpsertCodeApiRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertSourceCodeAsync(await resolveCaller(ctx, bookSlug, ct), req.Code, req.Description, ct)));

        fnd.MapGet("/reason-codes", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReasonCodesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/reason-codes", async (HttpContext ctx, string bookSlug, UpsertCodeApiRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertReasonCodeAsync(await resolveCaller(ctx, bookSlug, ct), req.Code, req.Description, ct)));

        fnd.MapGet("/change-logs", async (HttpContext ctx, string bookSlug, string? table, int? limit, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListChangeLogsAsync(await resolveCaller(ctx, bookSlug, ct), table, limit ?? 200, ct)));

        return bookGroup;
    }
}
