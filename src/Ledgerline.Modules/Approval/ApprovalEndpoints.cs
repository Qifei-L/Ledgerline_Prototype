using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Approval;

public static class ApprovalEndpoints
{
    public static RouteGroupBuilder MapApprovalEndpoints(
        this RouteGroupBuilder bookGroup,
        Func<HttpContext, string, CancellationToken, Task<CallerContext>> resolveCaller)
    {
        var grp = bookGroup.MapGroup("/approval").WithTags("Approval");

        grp.MapGet("/rules", async (HttpContext ctx, string bookSlug, ApprovalDocType? docType, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRulesAsync(await resolveCaller(ctx, bookSlug, ct), docType, ct)));

        grp.MapPost("/rules", async (HttpContext ctx, string bookSlug, SaveApprovalRuleRequest req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateRuleAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapDelete("/rules/{id:int}", async (HttpContext ctx, string bookSlug, int id, ApprovalService svc, CancellationToken ct) =>
        {
            await svc.DeleteRuleAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/delegates", async (HttpContext ctx, string bookSlug, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDelegatesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/delegates", async (HttpContext ctx, string bookSlug, SaveApprovalDelegateRequest req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDelegateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapDelete("/delegates/{id:int}", async (HttpContext ctx, string bookSlug, int id, ApprovalService svc, CancellationToken ct) =>
        {
            await svc.DeleteDelegateAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/requests", async (HttpContext ctx, string bookSlug, ApprovalStatus? status, bool? pendingForMe, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRequestsAsync(await resolveCaller(ctx, bookSlug, ct), status, pendingForMe ?? false, ct)));

        grp.MapPost("/requests", async (HttpContext ctx, string bookSlug, SubmitApprovalRequest req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.SubmitAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/requests/{id:int}/approve", async (HttpContext ctx, string bookSlug, int id, DecideApprovalRequest? req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApproveAsync(await resolveCaller(ctx, bookSlug, ct), id, req ?? new DecideApprovalRequest(), ct)));

        grp.MapPost("/requests/{id:int}/reject", async (HttpContext ctx, string bookSlug, int id, DecideApprovalRequest? req, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.RejectAsync(await resolveCaller(ctx, bookSlug, ct), id, req ?? new DecideApprovalRequest(), ct)));

        grp.MapPost("/requests/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, ApprovalService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        return bookGroup;
    }
}
