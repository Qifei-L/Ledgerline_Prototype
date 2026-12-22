using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Assets;

public static class AssetsEndpoints
{
    public static RouteGroupBuilder MapAssetsEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var fa = bookGroup.MapGroup("/assets").WithTags("Fixed Assets");

        fa.MapGet("/classes", async (HttpContext ctx, string bookSlug, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListClassesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fa.MapPost("/classes", async (HttpContext ctx, string bookSlug, UpsertFaClassRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertClassAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("/posting-groups", async (HttpContext ctx, string bookSlug, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fa.MapPost("/posting-groups", async (HttpContext ctx, string bookSlug, UpsertFaPostingGroupRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("/subclasses", async (HttpContext ctx, string bookSlug, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSubclassesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fa.MapPost("/subclasses", async (HttpContext ctx, string bookSlug, UpsertFaSubclassRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertSubclassAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("/books", async (HttpContext ctx, string bookSlug, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBooksAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fa.MapPost("/books", async (HttpContext ctx, string bookSlug, UpsertDepreciationBookRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBookAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("", async (HttpContext ctx, string bookSlug, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAssetsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        fa.MapGet("/{id:int}", async (HttpContext ctx, string bookSlug, int id, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAssetAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        fa.MapPost("", async (HttpContext ctx, string bookSlug, CreateFixedAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateAssetAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? fixedAssetId, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListEntriesAsync(await resolveCaller(ctx, bookSlug, ct), fixedAssetId, ct)));

        fa.MapPost("/acquire", async (HttpContext ctx, string bookSlug, AcquireAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.AcquireAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/depreciate", async (HttpContext ctx, string bookSlug, DepreciateAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.DepreciateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/depreciate/batch-preview", async (HttpContext ctx, string bookSlug, BatchDepreciationRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewBatchDepreciationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/depreciate/batch-post", async (HttpContext ctx, string bookSlug, BatchDepreciationRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostBatchDepreciationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/write-down", async (HttpContext ctx, string bookSlug, WriteDownAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.WriteDownAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/appreciate", async (HttpContext ctx, string bookSlug, AppreciateAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.AppreciationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/maintenance", async (HttpContext ctx, string bookSlug, MaintenanceAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.MaintenanceAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/dispose", async (HttpContext ctx, string bookSlug, DisposeAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.DisposeAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/partial-dispose", async (HttpContext ctx, string bookSlug, PartialDisposeAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PartialDisposeAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/reclassify", async (HttpContext ctx, string bookSlug, ReclassifyAssetRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReclassifyAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapPost("/reverse", async (HttpContext ctx, string bookSlug, ReverseFaTransactionRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseTransactionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("/insurance", async (HttpContext ctx, string bookSlug, int? fixedAssetId, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListInsurancePoliciesAsync(await resolveCaller(ctx, bookSlug, ct), fixedAssetId, ct)));

        fa.MapPost("/insurance", async (HttpContext ctx, string bookSlug, UpsertFaInsurancePolicyRequest req, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertInsurancePolicyAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        fa.MapGet("/{fixedAssetId:int}/insurance-coverage", async (HttpContext ctx, string bookSlug, int fixedAssetId, string? bookCode, DateOnly? asOfDate, AssetsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CheckInsuranceCoverageAsync(await resolveCaller(ctx, bookSlug, ct), fixedAssetId, bookCode ?? "COMPANY", asOfDate, ct)));

        return bookGroup;
    }
}
