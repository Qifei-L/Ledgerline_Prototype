using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Wms;

public sealed record SuggestPutAwayItemInput(int ItemId, decimal Qty, string? SourceBinCode = null, string? LotNo = null);

public sealed record SuggestPutAwayRequest(
    string LocationCode,
    IReadOnlyList<SuggestPutAwayItemInput> Items,
    string SourceDocNo = "");

public sealed record SuggestPickItemInput(int ItemId, decimal Qty, string? DestBinCode = null, string? LotNo = null);

public sealed record SuggestPickRequest(
    string LocationCode,
    IReadOnlyList<SuggestPickItemInput> Items,
    string SourceDocNo = "");

public sealed record BinInventoryReconRow(
    string LocationCode,
    int ItemId,
    string ItemNo,
    decimal BinTotalQty,
    decimal InventoryLedgerQty,
    decimal VarianceQty,
    bool IsReconciled);

public sealed class WmsOptimizationService(IBookContextFactory factory, WmsService wms)
{
    /// <summary>
    /// Auto-suggests Storage bins with available capacity (CapacityQty - current occupancy) and creates an Open Put-Away activity.
    /// </summary>
    public async Task<WarehouseActivity> SuggestAndCreatePutAwayAsync(
        CallerContext caller,
        SuggestPutAwayRequest req,
        CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var loc = (req.LocationCode ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(loc)) throw new ValidationDomainException("Location code is required.");
        if (req.Items.Count == 0) throw new ValidationDomainException("At least one item is required for put-away suggestion.");

        var (bins, occupancy, defaultRecvBin) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var allBins = await db.Bins.AsNoTracking()
                .Where(x => x.LocationCode == loc && !x.Blocked)
                .OrderBy(x => x.Code)
                .ToListAsync(ct);

            var occ = await db.BinContents.AsNoTracking()
                .Where(x => x.LocationCode == loc)
                .GroupBy(x => x.BinCode)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.Qty), ct);

            var recv = allBins.FirstOrDefault(b => b.ZoneType == BinZoneType.Receiving)?.Code ?? "";
            var storage = allBins
                .Where(b => b.ZoneType == BinZoneType.Storage || b.ZoneType == BinZoneType.Picking)
                .OrderBy(b => b.ZoneType == BinZoneType.Storage ? 0 : 1)
                .ThenBy(b => b.Code)
                .ToList();
            return (storage, occ, recv);
        }, ct);

        if (bins.Count == 0)
            throw new ValidationDomainException($"No active Storage or Pick bins found at location '{loc}'.");

        var runningOcc = new Dictionary<string, decimal>(occupancy, StringComparer.OrdinalIgnoreCase);
        var lines = new List<WarehouseActivityLineInput>();

        foreach (var item in req.Items)
        {
            if (item.Qty <= 0m) throw new ValidationDomainException("Put-away quantity must be positive.");
            var remaining = item.Qty;
            var srcBin = string.IsNullOrWhiteSpace(item.SourceBinCode) ? defaultRecvBin : item.SourceBinCode.Trim().ToUpperInvariant();

            foreach (var bin in bins)
            {
                if (remaining <= 0m) break;
                var used = runningOcc.GetValueOrDefault(bin.Code, 0m);
                var avail = bin.CapacityQty > 0m ? Math.Max(0m, bin.CapacityQty - used) : remaining;
                if (avail <= 0m) continue;

                var alloc = Math.Min(remaining, avail);
                lines.Add(new WarehouseActivityLineInput(item.ItemId, alloc, srcBin, bin.Code, item.LotNo));
                runningOcc[bin.Code] = used + alloc;
                remaining -= alloc;
            }

            if (remaining > 0m)
                throw new ConflictDomainException($"Insufficient storage bin capacity at location '{loc}' for item #{item.ItemId} (unallocated qty: {remaining}).");
        }

        return await wms.CreateActivityAsync(caller, new CreateWarehouseActivityRequest(
            WmsActivityType.PutAway, loc, lines, req.SourceDocNo), ct);
    }

    /// <summary>
    /// Auto-suggests source bins (prioritizing Pick zone over Storage zone) and creates an Open Pick activity.
    /// </summary>
    public async Task<WarehouseActivity> SuggestAndCreatePickAsync(
        CallerContext caller,
        SuggestPickRequest req,
        CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var loc = (req.LocationCode ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(loc)) throw new ValidationDomainException("Location code is required.");
        if (req.Items.Count == 0) throw new ValidationDomainException("At least one item is required for pick suggestion.");

        var (binMap, contents, defaultShipBin) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var allBins = await db.Bins.AsNoTracking()
                .Where(x => x.LocationCode == loc && !x.Blocked)
                .ToListAsync(ct);
            var map = allBins.ToDictionary(b => b.Code, StringComparer.OrdinalIgnoreCase);
            var ship = allBins.FirstOrDefault(b => b.ZoneType == BinZoneType.Shipping)?.Code ?? "";

            var itemIds = req.Items.Select(i => i.ItemId).Distinct().ToList();
            var bc = await db.BinContents.AsNoTracking()
                .Where(x => x.LocationCode == loc && itemIds.Contains(x.ItemId) && x.Qty > 0m)
                .ToListAsync(ct);
            return (map, bc, ship);
        }, ct);

        var availByKey = contents.ToDictionary(
            c => (c.BinCode.ToUpperInvariant(), c.ItemId, c.LotNo.ToUpperInvariant()),
            c => c.Qty);
        var lines = new List<WarehouseActivityLineInput>();

        foreach (var item in req.Items)
        {
            if (item.Qty <= 0m) throw new ValidationDomainException("Pick quantity must be positive.");
            var remaining = item.Qty;
            var dstBin = string.IsNullOrWhiteSpace(item.DestBinCode) ? defaultShipBin : item.DestBinCode.Trim().ToUpperInvariant();
            var reqLot = (item.LotNo ?? "").Trim().ToUpperInvariant();

            var candidates = contents
                .Where(c => c.ItemId == item.ItemId
                         && binMap.ContainsKey(c.BinCode)
                         && (string.IsNullOrEmpty(reqLot) || string.Equals(c.LotNo, reqLot, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(c => binMap[c.BinCode].ZoneType == BinZoneType.Picking ? 0 : 1)
                .ThenBy(c => c.BinCode)
                .ToList();

            foreach (var c in candidates)
            {
                if (remaining <= 0m) break;
                var key = (c.BinCode.ToUpperInvariant(), c.ItemId, c.LotNo.ToUpperInvariant());
                var avail = availByKey.GetValueOrDefault(key, 0m);
                if (avail <= 0m) continue;

                var pick = Math.Min(remaining, avail);
                lines.Add(new WarehouseActivityLineInput(item.ItemId, pick, c.BinCode, dstBin, c.LotNo));
                availByKey[key] = avail - pick;
                remaining -= pick;
            }

            if (remaining > 0m)
                throw new ConflictDomainException($"Insufficient pickable bin stock at location '{loc}' for item #{item.ItemId} (short by {remaining}).");
        }

        return await wms.CreateActivityAsync(caller, new CreateWarehouseActivityRequest(
            WmsActivityType.Pick, loc, lines, req.SourceDocNo), ct);
    }

    /// <summary>Reconciles total BinContent quantities against ItemLedgerEntries per (LocationCode, ItemId).</summary>
    public Task<List<BinInventoryReconRow>> ReconcileBinVsInventoryAsync(
        CallerContext caller,
        string? locationCode = null,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var locFilter = string.IsNullOrWhiteSpace(locationCode) ? null : locationCode.Trim().ToUpperInvariant();

            var binQ = db.BinContents.AsNoTracking().AsQueryable();
            var ileQ = db.ItemLedgerEntries.AsNoTracking().AsQueryable();
            if (locFilter != null)
            {
                binQ = binQ.Where(x => x.LocationCode == locFilter);
                ileQ = ileQ.Where(x => x.LocationCode == locFilter);
            }

            var binSums = await binQ
                .GroupBy(x => new { x.LocationCode, x.ItemId })
                .Select(g => new { g.Key.LocationCode, g.Key.ItemId, Qty = g.Sum(x => x.Qty) })
                .ToListAsync(ct);

            var ileSums = await ileQ
                .GroupBy(x => new { x.LocationCode, x.ItemId })
                .Select(g => new { g.Key.LocationCode, g.Key.ItemId, Qty = g.Sum(x => x.Quantity) })
                .ToListAsync(ct);

            var binMap = binSums.ToDictionary(x => (x.LocationCode, x.ItemId), x => x.Qty);
            var ileMap = ileSums.ToDictionary(x => (x.LocationCode, x.ItemId), x => x.Qty);
            var keys = binMap.Keys.Union(ileMap.Keys).ToList();
            var itemIds = keys.Select(k => k.ItemId).Distinct().ToList();
            var items = await db.Items.AsNoTracking().Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.ItemNo, ct);

            return keys
                .Select(k =>
                {
                    var bQty = Math.Round(binMap.GetValueOrDefault(k, 0m), 6, MidpointRounding.ToEven);
                    var iQty = Math.Round(ileMap.GetValueOrDefault(k, 0m), 6, MidpointRounding.ToEven);
                    var diff = Math.Round(bQty - iQty, 6, MidpointRounding.ToEven);
                    return new BinInventoryReconRow(
                        LocationCode: k.LocationCode,
                        ItemId: k.ItemId,
                        ItemNo: items.GetValueOrDefault(k.ItemId, $"#{k.ItemId}"),
                        BinTotalQty: bQty,
                        InventoryLedgerQty: iQty,
                        VarianceQty: diff,
                        IsReconciled: diff == 0m);
                })
                .OrderBy(r => r.IsReconciled)
                .ThenBy(r => r.LocationCode)
                .ThenBy(r => r.ItemNo)
                .ToList();
        }, ct);
}

public static class WmsAdvancedEndpoints
{
    public static RouteGroupBuilder MapWmsAdvancedEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/wms").WithTags("Warehouse");

        g.MapPost("/activities/suggest-putaway", async (HttpContext ctx, string bookSlug, SuggestPutAwayRequest req, WmsOptimizationService svc, CancellationToken ct) =>
            Results.Ok(await svc.SuggestAndCreatePutAwayAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapPost("/activities/suggest-pick", async (HttpContext ctx, string bookSlug, SuggestPickRequest req, WmsOptimizationService svc, CancellationToken ct) =>
            Results.Ok(await svc.SuggestAndCreatePickAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/reconcile-bins", async (HttpContext ctx, string bookSlug, string? locationCode, WmsOptimizationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReconcileBinVsInventoryAsync(await resolve(ctx, bookSlug, ct), locationCode, ct)));

        return book;
    }
}
