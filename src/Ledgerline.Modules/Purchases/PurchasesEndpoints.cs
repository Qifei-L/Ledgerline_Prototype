using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Purchases;

public static class PurchasesEndpoints
{
    public static RouteGroupBuilder MapPurchasesEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var purch = bookGroup.MapGroup("/purchases").WithTags("Purchases & AP");

        purch.MapGet("/posting-groups", async (HttpContext ctx, string bookSlug, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        purch.MapPost("/posting-groups", async (HttpContext ctx, string bookSlug, UpsertVendorPostingGroupRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        purch.MapGet("/vendors", async (HttpContext ctx, string bookSlug, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVendorsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        purch.MapGet("/vendors/{id:int}", async (HttpContext ctx, string bookSlug, int id, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVendorAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        purch.MapPost("/vendors", async (HttpContext ctx, string bookSlug, UpsertVendorRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertVendorAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        purch.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? vendorId, bool? openOnly, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVendorEntriesAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, openOnly ?? false, ct)));

        purch.MapGet("/documents", async (HttpContext ctx, string bookSlug, int? vendorId, PurchaseDocStatus? status, PurchaseDocType? docType, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDocumentsAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, status, docType, ct)));

        purch.MapGet("/documents/{id:int}", async (HttpContext ctx, string bookSlug, int id, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        purch.MapPost("/documents", async (HttpContext ctx, string bookSlug, CreatePurchaseDocumentRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDocumentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        purch.MapDelete("/documents/{id:int}", async (HttpContext ctx, string bookSlug, int id, PurchasesService svc, CancellationToken ct) =>
        {
            await svc.DeleteDraftDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        purch.MapPost("/documents/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        purch.MapPost("/documents/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReversePurchaseDocumentRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        // Procure-to-Pay 3-way matching (Order -> Expected-Cost Receipt -> Actual-Cost Invoice)
        purch.MapGet("/receipts", async (HttpContext ctx, string bookSlug, int? orderId, int? vendorId, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReceiptsAsync(await resolveCaller(ctx, bookSlug, ct), orderId, vendorId, ct)));

        purch.MapPost("/orders/{id:int}/receive", async (HttpContext ctx, string bookSlug, int id, ReceivePurchaseOrderRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReceiveOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        purch.MapPost("/orders/{id:int}/invoice", async (HttpContext ctx, string bookSlug, int id, InvoicePurchaseOrderRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.InvoiceOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        // AP payments & full application/unapplication
        purch.MapPost("/payments", async (HttpContext ctx, string bookSlug, PostVendorPaymentRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostPaymentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        purch.MapGet("/applications", async (HttpContext ctx, string bookSlug, int? vendorId, int? entryId, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListApplicationsAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, entryId, ct)));

        purch.MapPost("/applications/apply", async (HttpContext ctx, string bookSlug, ApplyVendorEntriesRequest req, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApplyVendorEntriesAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        purch.MapPost("/applications/{id:int}/unapply", async (HttpContext ctx, string bookSlug, int id, PurchasesService svc, CancellationToken ct) =>
            Results.Ok(await svc.UnapplyVendorEntryAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        return bookGroup;
    }
}
