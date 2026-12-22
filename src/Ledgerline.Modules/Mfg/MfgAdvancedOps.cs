using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Mfg;

public sealed record MultiLevelMrpRequest(
    int DefaultLeadTimeDays = 7,
    IReadOnlyDictionary<int, decimal>? SafetyStockByItem = null,
    IReadOnlyDictionary<int, int>? LeadTimeDaysByItem = null);

public sealed record MultiLevelMrpSuggestion(
    int BomLevel,
    int ItemId,
    string ItemNo,
    string Description,
    decimal OnHandQty,
    decimal SafetyStockQty,
    decimal GrossDemandQty,
    decimal ScheduledSupplyQty,
    decimal NetShortageQty,
    MrpAction Action,
    decimal SuggestedQty,
    DateOnly DueDate,
    DateOnly ReleaseDate);

public sealed record CostRollupComponentLine(
    int Level,
    int ItemId,
    string ItemNo,
    decimal QtyPerParent,
    decimal ScrapPct,
    decimal UnitCost,
    decimal ExtendedCost,
    bool IsSubAssembly);

public sealed record StandardCostRollupResult(
    int ParentItemId,
    string ParentItemNo,
    decimal MaterialCost,
    decimal DirectCapacityCost,
    decimal OverheadCost,
    decimal SubcontractCost,
    decimal TotalStandardCost,
    bool UpdatedOnItem,
    IReadOnlyList<CostRollupComponentLine> Components);

public sealed class MfgPlanningService(IBookContextFactory factory)
{
    private const int MaxBomDepth = 15;

    /// <summary>
    /// Multi-level recursive BOM MRP explosion with safety stock buffers and lead-time backward scheduling (ReleaseDate).
    /// </summary>
    public Task<List<MultiLevelMrpSuggestion>> RunMultiLevelMrpAsync(
        CallerContext caller,
        MultiLevelMrpRequest? req = null,
        CancellationToken ct = default)
    {
        var defaultLead = Math.Max(0, req?.DefaultLeadTimeDays ?? 7);
        var safetyMap = req?.SafetyStockByItem;
        var leadMap = req?.LeadTimeDaysByItem;

        return factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var openOrders = await db.ProductionOrders.AsNoTracking()
                .Where(x => x.Status == ProductionOrderStatus.Planned
                         || x.Status == ProductionOrderStatus.FirmPlanned
                         || x.Status == ProductionOrderStatus.Released)
                .ToListAsync(ct);

            var allBoms = await db.ProductionBoms.AsNoTracking()
                .Include(x => x.Lines)
                .ToListAsync(ct);
            var bomById = allBoms.ToDictionary(x => x.Id);
            var certifiedByParent = allBoms
                .Where(x => x.Status == BomStatus.Certified)
                .GroupBy(x => x.ParentItemId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.EffectiveFrom).ThenByDescending(b => b.Id).First());

            var items = await db.Items.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
            var onHand = await db.ItemLedgerEntries.AsNoTracking()
                .GroupBy(x => x.ItemId)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.Quantity), ct);
            var scheduledSupply = openOrders
                .GroupBy(o => o.ItemId)
                .ToDictionary(g => g.Key, g => g.Sum(o => Math.Max(0m, o.Quantity - o.QtyCompleted)));

            // Track demand per item across recursive BOM levels
            var demandByItem = new Dictionary<int, (int maxLevel, decimal grossQty, DateOnly earliestDue)>();

            void ExplodeBom(ProductionBom bom, decimal parentQty, DateOnly parentNeedDate, int level, HashSet<int> path)
            {
                if (level > MaxBomDepth) return;
                foreach (var line in bom.Lines)
                {
                    if (path.Contains(line.ComponentItemId)) continue; // cycle guard
                    var need = Math.Round(parentQty * line.QtyPer * (1m + line.ScrapPct / 100m), 6, MidpointRounding.ToEven);
                    if (need <= 0m) continue;

                    if (demandByItem.TryGetValue(line.ComponentItemId, out var cur))
                    {
                        demandByItem[line.ComponentItemId] = (
                            Math.Max(cur.maxLevel, level),
                            cur.grossQty + need,
                            parentNeedDate < cur.earliestDue ? parentNeedDate : cur.earliestDue);
                    }
                    else
                    {
                        demandByItem[line.ComponentItemId] = (level, need, parentNeedDate);
                    }

                    // If component is itself a manufactured sub-assembly with a Certified BOM, explode recursively
                    if (certifiedByParent.TryGetValue(line.ComponentItemId, out var subBom))
                    {
                        var compLead = leadMap != null && leadMap.TryGetValue(line.ComponentItemId, out var lt) ? Math.Max(0, lt) : defaultLead;
                        var subNeedDate = parentNeedDate.AddDays(-compLead);
                        path.Add(line.ComponentItemId);
                        ExplodeBom(subBom, need, subNeedDate, level + 1, path);
                        path.Remove(line.ComponentItemId);
                    }
                }
            }

            foreach (var o in openOrders)
            {
                var rem = Math.Max(0m, o.Quantity - o.QtyCompleted);
                if (rem <= 0m) continue;
                ProductionBom? bom = null;
                if (o.BomId.HasValue) bomById.TryGetValue(o.BomId.Value, out bom);
                bom ??= certifiedByParent.GetValueOrDefault(o.ItemId);
                if (bom == null) continue;

                var parentLead = leadMap != null && leadMap.TryGetValue(o.ItemId, out var lt) ? Math.Max(0, lt) : defaultLead;
                var compDueDate = o.DueDate.AddDays(-parentLead);
                var path = new HashSet<int> { o.ItemId };
                ExplodeBom(bom, rem, compDueDate, 1, path);
            }

            // Also check items with explicit safety stock that fall below threshold even without open order demand
            if (safetyMap != null)
            {
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                foreach (var (itemId, safetyQty) in safetyMap)
                {
                    if (safetyQty <= 0m) continue;
                    if (!demandByItem.ContainsKey(itemId))
                        demandByItem[itemId] = (0, 0m, today.AddDays(defaultLead));
                }
            }

            var suggestions = new List<MultiLevelMrpSuggestion>();
            foreach (var (itemId, (level, gross, dueDate)) in demandByItem)
            {
                var oh = onHand.GetValueOrDefault(itemId, 0m);
                var sup = scheduledSupply.GetValueOrDefault(itemId, 0m);
                var safety = safetyMap != null && safetyMap.TryGetValue(itemId, out var ss) ? Math.Max(0m, ss) : 0m;
                var shortage = Math.Round((gross + safety) - oh - sup, 6, MidpointRounding.ToEven);
                if (shortage <= 0m) continue;

                var lead = leadMap != null && leadMap.TryGetValue(itemId, out var lt) ? Math.Max(0, lt) : defaultLead;
                var item = items.GetValueOrDefault(itemId);
                suggestions.Add(new MultiLevelMrpSuggestion(
                    BomLevel: level,
                    ItemId: itemId,
                    ItemNo: item?.ItemNo ?? $"#{itemId}",
                    Description: item?.Description ?? "",
                    OnHandQty: oh,
                    SafetyStockQty: safety,
                    GrossDemandQty: gross,
                    ScheduledSupplyQty: sup,
                    NetShortageQty: shortage,
                    Action: certifiedByParent.ContainsKey(itemId) ? MrpAction.Produce : MrpAction.Purchase,
                    SuggestedQty: shortage,
                    DueDate: dueDate,
                    ReleaseDate: dueDate.AddDays(-lead)));
            }

            return suggestions
                .OrderBy(x => x.BomLevel)
                .ThenBy(x => x.ReleaseDate)
                .ThenBy(x => x.ItemNo)
                .ToList();
        }, ct);
    }

    /// <summary>
    /// Recursively rolls up standard cost from multi-level Certified BOM components + Routing direct/overhead/subcontract costs.
    /// </summary>
    public Task<StandardCostRollupResult> CalculateStandardCostRollupAsync(
        CallerContext caller,
        int parentItemId,
        int? routingId = null,
        bool updateItemStandardCost = false,
        CancellationToken ct = default)
    {
        if (updateItemStandardCost) FoundationService.EnsureWritable(caller);

        return factory.WriteBookAsync(caller, lockBook: updateItemStandardCost, async db =>
        {
            var parent = await db.Items.FirstOrDefaultAsync(x => x.Id == parentItemId, ct)
                ?? throw new NotFoundDomainException($"Item #{parentItemId} not found.");

            var allBoms = await db.ProductionBoms.AsNoTracking()
                .Include(x => x.Lines)
                .Where(x => x.Status == BomStatus.Certified)
                .ToListAsync(ct);
            var certifiedByParent = allBoms
                .GroupBy(x => x.ParentItemId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.EffectiveFrom).ThenByDescending(b => b.Id).First());

            var items = await db.Items.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
            var components = new List<CostRollupComponentLine>();
            var visited = new HashSet<int> { parentItemId };

            decimal RollupMaterial(int itemId, decimal multiplier, int level)
            {
                if (level > MaxBomDepth || !certifiedByParent.TryGetValue(itemId, out var bom))
                    return items.TryGetValue(itemId, out var leaf) ? leaf.StandardCost : 0m;

                decimal total = 0m;
                foreach (var line in bom.Lines.OrderBy(l => l.LineNo))
                {
                    if (visited.Contains(line.ComponentItemId)) continue;
                    var effQty = line.QtyPer * (1m + line.ScrapPct / 100m);
                    var hasSub = certifiedByParent.ContainsKey(line.ComponentItemId);
                    decimal compUnitCost;
                    if (hasSub)
                    {
                        visited.Add(line.ComponentItemId);
                        compUnitCost = RollupMaterial(line.ComponentItemId, multiplier * effQty, level + 1);
                        visited.Remove(line.ComponentItemId);
                    }
                    else
                    {
                        compUnitCost = items.TryGetValue(line.ComponentItemId, out var ci) ? ci.StandardCost : 0m;
                    }

                    var ext = Math.Round(effQty * compUnitCost, 4, MidpointRounding.ToEven);
                    var compItem = items.GetValueOrDefault(line.ComponentItemId);
                    components.Add(new CostRollupComponentLine(
                        Level: level,
                        ItemId: line.ComponentItemId,
                        ItemNo: compItem?.ItemNo ?? $"#{line.ComponentItemId}",
                        QtyPerParent: Math.Round(effQty, 6, MidpointRounding.ToEven),
                        ScrapPct: line.ScrapPct,
                        UnitCost: Math.Round(compUnitCost, 4, MidpointRounding.ToEven),
                        ExtendedCost: ext,
                        IsSubAssembly: hasSub));
                    total += ext;
                }
                return total;
            }

            var matCost = certifiedByParent.ContainsKey(parentItemId)
                ? Math.Round(RollupMaterial(parentItemId, 1m, 1), 4, MidpointRounding.ToEven)
                : parent.StandardCost;

            decimal directCap = 0m, overhead = 0m, subCost = 0m;
            Routing? routing = null;
            if (routingId.HasValue)
            {
                routing = await db.Routings.AsNoTracking().Include(x => x.Operations)
                    .FirstOrDefaultAsync(x => x.Id == routingId.Value, ct);
            }
            else
            {
                // Fallback: look for a certified routing matching the item's code
                routing = await db.Routings.AsNoTracking().Include(x => x.Operations)
                    .Where(x => x.Status == BomStatus.Certified && x.Code == parent.ItemNo)
                    .OrderByDescending(x => x.Id)
                    .FirstOrDefaultAsync(ct);
            }

            if (routing != null)
            {
                var wcCodes = routing.Operations.Select(o => o.WorkCenterCode).Distinct().ToList();
                var wcs = await db.WorkCenters.AsNoTracking()
                    .Where(x => wcCodes.Contains(x.Code))
                    .ToDictionaryAsync(x => x.Code, ct);

                foreach (var op in routing.Operations)
                {
                    if (op.IsSubcontracted)
                    {
                        subCost += op.SubcontractUnitFee;
                    }
                    else if (wcs.TryGetValue(op.WorkCenterCode, out var wc))
                    {
                        var mins = op.SetupMinutes + op.RunMinutesPerUnit;
                        var d = mins * wc.DirectCostPerMinute;
                        var oh = d * (wc.OverheadRatePct / 100m);
                        directCap += d;
                        overhead += oh;
                    }
                }
            }

            directCap = Math.Round(directCap, 4, MidpointRounding.ToEven);
            overhead = Math.Round(overhead, 4, MidpointRounding.ToEven);
            subCost = Math.Round(subCost, 4, MidpointRounding.ToEven);
            var totalStd = Math.Round(matCost + directCap + overhead + subCost, 4, MidpointRounding.ToEven);

            if (updateItemStandardCost)
            {
                parent.StandardCost = totalStd;
                parent.Version++;
                await db.SaveChangesAsync(ct);
            }

            return new StandardCostRollupResult(
                ParentItemId: parent.Id,
                ParentItemNo: parent.ItemNo,
                MaterialCost: matCost,
                DirectCapacityCost: directCap,
                OverheadCost: overhead,
                SubcontractCost: subCost,
                TotalStandardCost: totalStd,
                UpdatedOnItem: updateItemStandardCost,
                Components: components);
        }, ct);
    }
}

public static class MfgAdvancedEndpoints
{
    public static RouteGroupBuilder MapMfgAdvancedEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/mfg").WithTags("Manufacturing");

        g.MapPost("/mrp/multi-level", async (HttpContext ctx, string bookSlug, MultiLevelMrpRequest? req, MfgPlanningService svc, CancellationToken ct) =>
            Results.Ok(await svc.RunMultiLevelMrpAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapPost("/items/{itemId:int}/cost-rollup", async (HttpContext ctx, string bookSlug, int itemId, int? routingId, bool? update, MfgPlanningService svc, CancellationToken ct) =>
            Results.Ok(await svc.CalculateStandardCostRollupAsync(await resolve(ctx, bookSlug, ct), itemId, routingId, update ?? false, ct)));

        return book;
    }
}
