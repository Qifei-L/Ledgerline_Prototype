using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Inventory;

public static class InventoryEndpoints
{
    public static RouteGroupBuilder MapInventoryEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var inv = bookGroup.MapGroup("/inventory").WithTags("Inventory");

        inv.MapGet("/locations", async (HttpContext ctx, string bookSlug, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLocationsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        inv.MapPost("/locations", async (HttpContext ctx, string bookSlug, UpsertLocationRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertLocationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapGet("/posting-groups", async (HttpContext ctx, string bookSlug, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        inv.MapPost("/posting-groups", async (HttpContext ctx, string bookSlug, UpsertInvPostingGroupRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapGet("/posting-setups", async (HttpContext ctx, string bookSlug, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingSetupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        inv.MapPost("/posting-setups", async (HttpContext ctx, string bookSlug, UpsertInvPostingSetupRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapGet("/items", async (HttpContext ctx, string bookSlug, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListItemsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        inv.MapGet("/items/{id:int}", async (HttpContext ctx, string bookSlug, int id, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetItemAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        inv.MapGet("/items/by-no/{itemNo}", async (HttpContext ctx, string bookSlug, string itemNo, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetItemByNoAsync(await resolveCaller(ctx, bookSlug, ct), itemNo, ct)));

        inv.MapPost("/items", async (HttpContext ctx, string bookSlug, UpsertItemRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertItemAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? itemId, string? locationCode, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListEntriesAsync(await resolveCaller(ctx, bookSlug, ct), itemId, locationCode, ct)));

        inv.MapGet("/value-entries", async (HttpContext ctx, string bookSlug, int? itemId, int? itemLedgerEntryId, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListValueEntriesAsync(await resolveCaller(ctx, bookSlug, ct), itemId, itemLedgerEntryId, ct)));

        inv.MapGet("/balances", async (HttpContext ctx, string bookSlug, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBalancesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        inv.MapPost("/adjustments", async (HttpContext ctx, string bookSlug, PostInventoryAdjustmentRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostAdjustmentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/receipts", async (HttpContext ctx, string bookSlug, PostInventoryReceiptRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostReceiptAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/shipments", async (HttpContext ctx, string bookSlug, PostInventoryShipmentRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostShipmentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/invoice-entry", async (HttpContext ctx, string bookSlug, InvoiceItemEntryRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.InvoiceItemEntryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/adjust-cost", async (HttpContext ctx, string bookSlug, AdjustCostRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.AdjustCostAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/revalue", async (HttpContext ctx, string bookSlug, RevalueItemEntryRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.RevalueEntryAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/landed-cost", async (HttpContext ctx, string bookSlug, AllocateLandedCostRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.AllocateLandedCostAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        inv.MapPost("/reverse", async (HttpContext ctx, string bookSlug, ReverseInventoryTransactionRequest req, InventoryService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseInventoryTransactionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        return bookGroup;
    }
}
