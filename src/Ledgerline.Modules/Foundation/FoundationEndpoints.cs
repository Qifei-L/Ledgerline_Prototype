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

        fnd.MapGet("/no-series/{code}/preview", async (HttpContext ctx, string bookSlug, string code, FoundationService svc, CancellationToken ct) =>
            Results.Ok(new { seriesCode = code, nextNo = await svc.PreviewNextNoAsync(await resolveCaller(ctx, bookSlug, ct), code, ct) }));

        fnd.MapGet("/source-codes", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSourceCodesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/source-codes", async (HttpContext ctx, string bookSlug, UpsertCodeApiRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertSourceCodeAsync(await resolveCaller(ctx, bookSlug, ct), req.Code, req.Description, ct)));

        fnd.MapDelete("/source-codes/{code}", async (HttpContext ctx, string bookSlug, string code, FoundationService svc, CancellationToken ct) =>
        {
            await svc.DeleteSourceCodeAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        fnd.MapGet("/reason-codes", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReasonCodesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/reason-codes", async (HttpContext ctx, string bookSlug, UpsertCodeApiRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertReasonCodeAsync(await resolveCaller(ctx, bookSlug, ct), req.Code, req.Description, ct)));

        fnd.MapDelete("/reason-codes/{code}", async (HttpContext ctx, string bookSlug, string code, FoundationService svc, CancellationToken ct) =>
        {
            await svc.DeleteReasonCodeAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        fnd.MapGet("/change-logs", async (HttpContext ctx, string bookSlug, string? table, int? limit, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListChangeLogsAsync(await resolveCaller(ctx, bookSlug, ct), table, limit ?? 200, ct)));

        fnd.MapGet("/payment-terms", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPaymentTermsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/payment-terms", async (HttpContext ctx, string bookSlug, SavePaymentTermsRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPaymentTermsAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fnd.MapDelete("/payment-terms/{code}", async (HttpContext ctx, string bookSlug, string code, FoundationService svc, CancellationToken ct) =>
        {
            await svc.DeletePaymentTermsAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        fnd.MapGet("/units-of-measure", async (HttpContext ctx, string bookSlug, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListUnitsOfMeasureAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fnd.MapPost("/units-of-measure", async (HttpContext ctx, string bookSlug, SaveUnitOfMeasureRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertUnitOfMeasureAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fnd.MapDelete("/units-of-measure/{code}", async (HttpContext ctx, string bookSlug, string code, FoundationService svc, CancellationToken ct) =>
        {
            await svc.DeleteUnitOfMeasureAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        fnd.MapGet("/attachments", async (HttpContext ctx, string bookSlug, Guid recordSystemId, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAttachmentsAsync(await resolveCaller(ctx, bookSlug, ct), recordSystemId, ct)));

        fnd.MapPost("/attachments", async (HttpContext ctx, string bookSlug, UploadAttachmentRequest req, FoundationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UploadAttachmentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fnd.MapGet("/attachments/{systemId:guid}/download", async (HttpContext ctx, string bookSlug, Guid systemId, FoundationService svc, CancellationToken ct) =>
        {
            var att = await svc.GetAttachmentAsync(await resolveCaller(ctx, bookSlug, ct), systemId, ct);
            return Results.File(att.Content, att.ContentType, att.FileName);
        });

        fnd.MapDelete("/attachments/{systemId:guid}", async (HttpContext ctx, string bookSlug, Guid systemId, FoundationService svc, CancellationToken ct) =>
        {
            await svc.DeleteAttachmentAsync(await resolveCaller(ctx, bookSlug, ct), systemId, ct);
            return Results.NoContent();
        });

        return bookGroup;
    }
}
