using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Inventory;

public sealed record UpsertItemUomInput(string Code, decimal QtyPerUnit);
public sealed record ReplaceItemUomsRequest(List<UpsertItemUomInput> Uoms);

public sealed record InventoryTransferResult(
    string DocumentNo,
    int ItemId,
    string FromLocationCode,
    string ToLocationCode,
    decimal Quantity,
    decimal UnitCost,
    int OutboundEntryId,
    int InboundEntryId);

public sealed class InventoryParityService(IBookContextFactory factory, InventoryService invService)
{
    public Task<List<ItemUnitOfMeasure>> GetItemUomsAsync(CallerContext caller, int itemId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.Set<ItemUnitOfMeasure>().AsNoTracking()
            .Where(u => u.ItemId == itemId)
            .OrderBy(u => u.Code)
            .ToListAsync(ct), ct);

    public Task<List<ItemUnitOfMeasure>> ReplaceItemUomsAsync(CallerContext caller, int itemId, ReplaceItemUomsRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (!await db.Set<Item>().AnyAsync(i => i.Id == itemId, ct))
                throw new NotFoundDomainException($"Item #{itemId} not found.");
            if (req.Uoms == null || req.Uoms.Count == 0)
                throw new ValidationDomainException("At least one UoM entry is required.");

            var existing = await db.Set<ItemUnitOfMeasure>().Where(u => u.ItemId == itemId).ToListAsync(ct);
            db.Set<ItemUnitOfMeasure>().RemoveRange(existing);

            var added = new List<ItemUnitOfMeasure>();
            foreach (var u in req.Uoms)
            {
                if (u.QtyPerUnit <= 0m)
                    throw new ValidationDomainException("QtyPerUnit must be > 0.");
                var row = new ItemUnitOfMeasure
                {
                    ItemId = itemId,
                    Code = u.Code.Trim().ToUpperInvariant(),
                    QtyPerUnit = u.QtyPerUnit
                };
                db.Set<ItemUnitOfMeasure>().Add(row);
                added.Add(row);
            }
            await db.SaveChangesAsync(ct);
            return added;
        }, ct);

    public async Task<InventoryTransferResult> PostTransferAsync(CallerContext caller, PostInventoryTransferRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m)
            throw new ValidationDomainException("Transfer quantity must be > 0.");
        var fromLoc = req.FromLocationCode.Trim().ToUpperInvariant();
        var toLoc = req.ToLocationCode.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(fromLoc) || string.IsNullOrEmpty(toLoc))
            throw new ValidationDomainException("FromLocationCode and ToLocationCode are required.");
        if (fromLoc == toLoc)
            throw new ValidationDomainException("FromLocationCode and ToLocationCode must be different.");

        var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
            ? $"TRF-{DateTime.UtcNow:yyyyMMddHHmmss}"
            : req.DocumentNo.Trim();
        var desc = string.IsNullOrWhiteSpace(req.Description)
            ? $"Transfer {fromLoc} -> {toLoc}"
            : req.Description.Trim();

        var item = await invService.GetItemAsync(caller, req.ItemId, ct);
        var outbound = await invService.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
            req.ItemId, fromLoc, req.PostingDate, -req.Quantity, item.StandardCost, docNo, $"{desc} (Out)", req.LotNo, req.SerialNo));
        var unitCost = outbound.UnitCost > 0m ? outbound.UnitCost : item.StandardCost;

        var inbound = await invService.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
            req.ItemId, toLoc, req.PostingDate, req.Quantity, unitCost, docNo, $"{desc} (In)", req.LotNo, req.SerialNo));

        return new InventoryTransferResult(docNo, req.ItemId, fromLoc, toLoc, req.Quantity, unitCost, outbound.Id, inbound.Id);
    }
}

public static class InventoryParityEndpoints
{
    public static RouteGroupBuilder MapInventoryParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var inv = bookGroup.MapGroup("/inventory").WithTags("Inventory Parity");
        inv.MapGet("/items/{itemId:int}/uoms", async (HttpContext ctx, string bookSlug, int itemId, InventoryParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetItemUomsAsync(await resolveCaller(ctx, bookSlug, ct), itemId, ct)));
        inv.MapPut("/items/{itemId:int}/uoms", async (HttpContext ctx, string bookSlug, int itemId, ReplaceItemUomsRequest req, InventoryParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReplaceItemUomsAsync(await resolveCaller(ctx, bookSlug, ct), itemId, req, ct)));
        inv.MapPost("/transfers", async (HttpContext ctx, string bookSlug, PostInventoryTransferRequest req, InventoryParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostTransferAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        return bookGroup;
    }
}
