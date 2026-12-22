using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Tax;

public static class TaxEndpoints
{
    public static RouteGroupBuilder MapTaxEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var tax = bookGroup.MapGroup("/tax").WithTags("Tax");

        tax.MapGet("/setup", async (HttpContext ctx, string bookSlug, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        tax.MapPut("/setup", async (HttpContext ctx, string bookSlug, UpdateTaxSetupRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapGet("/bus-groups", async (HttpContext ctx, string bookSlug, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBusGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        tax.MapPost("/bus-groups", async (HttpContext ctx, string bookSlug, UpsertTaxGroupRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBusGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapDelete("/bus-groups/{code}", async (HttpContext ctx, string bookSlug, string code, TaxService svc, CancellationToken ct) =>
        {
            await svc.DeleteBusGroupAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        tax.MapGet("/prod-groups", async (HttpContext ctx, string bookSlug, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListProdGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        tax.MapPost("/prod-groups", async (HttpContext ctx, string bookSlug, UpsertTaxGroupRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertProdGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapDelete("/prod-groups/{code}", async (HttpContext ctx, string bookSlug, string code, TaxService svc, CancellationToken ct) =>
        {
            await svc.DeleteProdGroupAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        tax.MapGet("/types", async (HttpContext ctx, string bookSlug, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListTaxTypesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        tax.MapPost("/types", async (HttpContext ctx, string bookSlug, UpsertTaxTypeRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertTaxTypeAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapDelete("/types/{code}", async (HttpContext ctx, string bookSlug, string code, TaxService svc, CancellationToken ct) =>
        {
            await svc.DeleteTaxTypeAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        tax.MapGet("/posting-setups", async (HttpContext ctx, string bookSlug, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingSetupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        tax.MapPost("/posting-setups", async (HttpContext ctx, string bookSlug, UpsertVatPostingSetupRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapPost("/calculate", async (HttpContext ctx, string bookSlug, CalculateTaxRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.CalculateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapGet("/vat-entries", async (HttpContext ctx, string bookSlug, DateOnly? from, DateOnly? to, bool? includeReversed, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVatEntriesAsync(await resolveCaller(ctx, bookSlug, ct), from, to, includeReversed ?? false, ct)));

        tax.MapGet("/wht-entries", async (HttpContext ctx, string bookSlug, DateOnly? from, DateOnly? to, bool? includeReversed, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListWhtEntriesAsync(await resolveCaller(ctx, bookSlug, ct), from, to, includeReversed ?? false, ct)));

        tax.MapGet("/settlements", async (HttpContext ctx, string bookSlug, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSettlementsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        tax.MapPost("/settlements/vat", async (HttpContext ctx, string bookSlug, PostVatSettlementRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostVatSettlementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapPost("/settlements/wht", async (HttpContext ctx, string bookSlug, PostWhtSettlementRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostWhtSettlementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        tax.MapPost("/settlements/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReverseTaxSettlementRequest req, TaxService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseSettlementAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        return bookGroup;
    }
}
