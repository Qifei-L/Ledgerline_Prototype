using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Tax;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Journals;

public static class JournalsEndpoints
{
    public static RouteGroupBuilder MapJournalsEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var jnl = bookGroup.MapGroup("/journals").WithTags("Journals");

        jnl.MapGet("/vouchers", async (HttpContext ctx, string bookSlug, DocumentStatus? status, string? search, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVouchersAsync(await resolveCaller(ctx, bookSlug, ct), status, search, ct)));

        jnl.MapGet("/vouchers/{id:int}", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        jnl.MapPost("/vouchers", async (HttpContext ctx, string bookSlug, SaveVoucherRequest req, VoucherService svc, CancellationToken ct) =>
            Results.Created($"/api/v1/books/{bookSlug}/journals/vouchers", await svc.CreateDraftAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        jnl.MapPut("/vouchers/{id:int}", async (HttpContext ctx, string bookSlug, int id, SaveVoucherRequest req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateDraftAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        jnl.MapDelete("/vouchers/{id:int}", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
        {
            await svc.DeleteDraftAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        jnl.MapPost("/vouchers/{id:int}/preview", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewPostVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        jnl.MapPost("/vouchers/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        jnl.MapPost("/vouchers/{id:int}/reverse-preview", async (HttpContext ctx, string bookSlug, int id, ReverseApiRequest? req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewReverseVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, req?.ReversalDate, req?.ReasonCode, req?.NegativeReversal ?? true, ct)));

        jnl.MapPost("/vouchers/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReverseApiRequest? req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, req?.ReversalDate, req?.ReasonCode, req?.NegativeReversal ?? true, ct)));

        // L5 Tax + Bank atomic settlement orchestration (keeps L3 Tax and L3 Bank decoupled)
        jnl.MapPost("/tax-bank-settlements/vat", async (HttpContext ctx, string bookSlug, PostVatBankSettlementRequest req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostVatBankSettlementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        jnl.MapPost("/tax-bank-settlements/wht", async (HttpContext ctx, string bookSlug, PostWhtBankSettlementRequest req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostWhtBankSettlementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        jnl.MapPost("/tax-bank-settlements/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReverseTaxSettlementRequest? req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseTaxBankSettlementAsync(await resolveCaller(ctx, bookSlug, ct), id, req ?? new ReverseTaxSettlementRequest(), ct)));

        return bookGroup;
    }
}
