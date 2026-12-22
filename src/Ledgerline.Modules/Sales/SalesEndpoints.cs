using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Sales;

public static class SalesEndpoints
{
    public static RouteGroupBuilder MapSalesEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var sales = bookGroup.MapGroup("/sales").WithTags("Sales & AR");

        sales.MapGet("/posting-groups", async (HttpContext ctx, string bookSlug, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        sales.MapPost("/posting-groups", async (HttpContext ctx, string bookSlug, UpsertCustomerPostingGroupRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        sales.MapGet("/customers", async (HttpContext ctx, string bookSlug, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCustomersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        sales.MapGet("/customers/{id:int}", async (HttpContext ctx, string bookSlug, int id, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCustomerAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        sales.MapPost("/customers", async (HttpContext ctx, string bookSlug, UpsertCustomerRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertCustomerAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        sales.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? customerId, bool? openOnly, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCustomerEntriesAsync(await resolveCaller(ctx, bookSlug, ct), customerId, openOnly ?? false, ct)));

        sales.MapGet("/documents", async (HttpContext ctx, string bookSlug, int? customerId, SalesDocStatus? status, SalesDocType? docType, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDocumentsAsync(await resolveCaller(ctx, bookSlug, ct), customerId, status, docType, ct)));

        sales.MapGet("/documents/{id:int}", async (HttpContext ctx, string bookSlug, int id, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        sales.MapPost("/documents", async (HttpContext ctx, string bookSlug, CreateSalesDocumentRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDocumentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        sales.MapDelete("/documents/{id:int}", async (HttpContext ctx, string bookSlug, int id, SalesService svc, CancellationToken ct) =>
        {
            await svc.DeleteDraftDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        sales.MapPost("/documents/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        sales.MapPost("/documents/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReverseSalesDocumentRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        // Order-to-Cash 3-way matching (Order -> Shipment -> Invoice)
        sales.MapGet("/shipments", async (HttpContext ctx, string bookSlug, int? orderId, int? customerId, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListShipmentsAsync(await resolveCaller(ctx, bookSlug, ct), orderId, customerId, ct)));

        sales.MapPost("/orders/{id:int}/ship", async (HttpContext ctx, string bookSlug, int id, ShipSalesOrderRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ShipOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        sales.MapPost("/orders/{id:int}/invoice", async (HttpContext ctx, string bookSlug, int id, InvoiceSalesOrderRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.InvoiceOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        // AR receipts & full application/unapplication
        sales.MapPost("/receipts", async (HttpContext ctx, string bookSlug, PostCustomerReceiptRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostReceiptAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        sales.MapGet("/applications", async (HttpContext ctx, string bookSlug, int? customerId, int? entryId, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListApplicationsAsync(await resolveCaller(ctx, bookSlug, ct), customerId, entryId, ct)));

        sales.MapPost("/applications/apply", async (HttpContext ctx, string bookSlug, ApplyCustomerEntriesRequest req, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApplyCustomerEntriesAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        sales.MapPost("/applications/{id:int}/unapply", async (HttpContext ctx, string bookSlug, int id, SalesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UnapplyCustomerEntryAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        return bookGroup;
    }
}
