using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Pricing;

public static class PricingEndpoints
{
    public static RouteGroupBuilder MapPricingEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/pricing").WithTags("Pricing");

        grp.MapGet("/prices", async (HttpContext ctx, string bookSlug, PriceSide? side, int? itemId, PricingService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPricesAsync(await resolveCaller(ctx, bookSlug, ct), side, itemId, ct)));

        grp.MapPost("/prices", async (HttpContext ctx, string bookSlug, SavePriceListLineRequest req, PricingService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreatePriceAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapDelete("/prices/{id:int}", async (HttpContext ctx, string bookSlug, int id, PricingService svc, CancellationToken ct) =>
        {
            await svc.DeletePriceAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/discounts", async (HttpContext ctx, string bookSlug, PriceSide? side, int? itemId, PricingService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDiscountsAsync(await resolveCaller(ctx, bookSlug, ct), side, itemId, ct)));

        grp.MapPost("/discounts", async (HttpContext ctx, string bookSlug, SaveLineDiscountRuleRequest req, PricingService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDiscountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapDelete("/discounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, PricingService svc, CancellationToken ct) =>
        {
            await svc.DeleteDiscountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        grp.MapGet("/resolve", async (HttpContext ctx, string bookSlug, PriceSide side, int itemId, string? partyCode, string? priceGroup, string? uomCode, string? currencyCode, decimal? quantity, DateOnly? docDate, PricingService svc, CancellationToken ct) =>
            Results.Ok(await svc.ResolveBestPriceAsync(
                await resolveCaller(ctx, bookSlug, ct),
                side,
                itemId,
                partyCode,
                priceGroup,
                uomCode,
                currencyCode,
                quantity ?? 1m,
                docDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
                ct)));

        return bookGroup;
    }
}
