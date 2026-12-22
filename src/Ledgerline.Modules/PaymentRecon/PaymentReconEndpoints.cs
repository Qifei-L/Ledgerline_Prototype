using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.PaymentRecon;

public static class PaymentReconEndpoints
{
    public static RouteGroupBuilder MapPaymentReconEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var pr = bookGroup.MapGroup("/payment-recon").WithTags("Payment Reconciliation");

        pr.MapGet("/rules", async (HttpContext ctx, string bookSlug, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRulesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        pr.MapPost("/rules", async (HttpContext ctx, string bookSlug, UpsertMatchRuleRequest req, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateRuleAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        pr.MapDelete("/rules/{id:int}", async (HttpContext ctx, string bookSlug, int id, PaymentReconService svc, CancellationToken ct) =>
        {
            await svc.DeleteRuleAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        pr.MapGet("/reconciliations/{reconId:int}/proposals", async (HttpContext ctx, string bookSlug, int reconId, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListProposalsAsync(await resolveCaller(ctx, bookSlug, ct), reconId, ct)));

        pr.MapPost("/reconciliations/{reconId:int}/propose", async (HttpContext ctx, string bookSlug, int reconId, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.GenerateProposalsAsync(await resolveCaller(ctx, bookSlug, ct), reconId, ct)));

        pr.MapPost("/proposals/{id:int}/apply", async (HttpContext ctx, string bookSlug, int id, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApplyProposalAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        pr.MapPost("/proposals/{id:int}/dismiss", async (HttpContext ctx, string bookSlug, int id, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.DismissProposalAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        pr.MapPost("/reconciliations/{reconId:int}/batch-apply", async (HttpContext ctx, string bookSlug, int reconId, MatchConfidence? minConfidence, PaymentReconService svc, CancellationToken ct) =>
            Results.Ok(await svc.BatchApplyProposalsAsync(await resolveCaller(ctx, bookSlug, ct), reconId, minConfidence ?? MatchConfidence.High, ct)));

        return bookGroup;
    }
}
