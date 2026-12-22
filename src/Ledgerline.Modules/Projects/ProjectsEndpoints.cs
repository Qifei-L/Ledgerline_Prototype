using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Projects;

public static class ProjectsEndpoints
{
    public static RouteGroupBuilder MapProjectsEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/projects").WithTags("Projects");

        grp.MapGet("", async (HttpContext ctx, string bookSlug, ProjectStatus? status, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListProjectsAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));

        grp.MapGet("/{id:int}", async (HttpContext ctx, string bookSlug, int id, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetProjectAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("", async (HttpContext ctx, string bookSlug, UpsertProjectRequest req, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertProjectAsync(await resolveCaller(ctx, bookSlug, ct), null, req, ct)));

        grp.MapPut("/{id:int}", async (HttpContext ctx, string bookSlug, int id, UpsertProjectRequest req, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertProjectAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/{id:int}/ledger", async (HttpContext ctx, string bookSlug, int id, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLedgerEntriesAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/usage", async (HttpContext ctx, string bookSlug, PostProjectUsageRequest req, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostUsageAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/{id:int}/bill", async (HttpContext ctx, string bookSlug, int id, BillProjectRequest req, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.BillUsageAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/{id:int}/wip", async (HttpContext ctx, string bookSlug, int id, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListWipEntriesAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/{id:int}/wip", async (HttpContext ctx, string bookSlug, int id, DateOnly asOfDate, bool? postToGl, ProjectsService svc, CancellationToken ct) =>
            Results.Ok(await svc.CalculateWipAsync(await resolveCaller(ctx, bookSlug, ct), id, asOfDate, postToGl ?? false, ct)));

        return bookGroup;
    }
}
