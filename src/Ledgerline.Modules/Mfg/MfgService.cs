using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Mfg;

public sealed record BomLineInput(int ComponentItemId, decimal QtyPer, decimal ScrapPct = 0m);

public sealed record UpsertBomRequest(
    string Code,
    string VersionCode,
    int ParentItemId,
    DateOnly EffectiveFrom,
    BomStatus Status,
    IReadOnlyList<BomLineInput> Lines);

public sealed record UpsertWorkCenterRequest(
    string Code,
    string Name,
    decimal CapacityMinutesPerDay = 480m,
    decimal DirectCostPerMinute = 0m,
    decimal OverheadRatePct = 0m,
    int? AppliedOverheadAccountId = null,
    bool Blocked = false);

public sealed record RoutingOpInput(
    int OpNo,
    string WorkCenterCode,
    string Description,
    decimal SetupMinutes = 0m,
    decimal RunMinutesPerUnit = 0m,
    bool IsSubcontracted = false,
    decimal SubcontractUnitFee = 0m);

public sealed record UpsertRoutingRequest(
    string Code,
    string VersionCode,
    BomStatus Status,
    IReadOnlyList<RoutingOpInput> Operations);

public sealed record CreateProductionOrderRequest(
    int ItemId,
    string LocationCode,
    decimal Quantity,
    DateOnly DueDate,
    int? BomId = null,
    int? RoutingId = null);

public sealed record PostProductionOutputRequest(
    DateOnly PostingDate,
    decimal QtyCompleted,
    decimal QtyScrapped = 0m,
    decimal? ActualCapacityMinutes = null);

public sealed record FinishProductionOrderRequest(
    DateOnly PostingDate,
    int WipAccountId,
    int VarianceAccountId);

public sealed record CreateSubcontractOrderRequest(
    int ProductionOrderId,
    int VendorId,
    int OperationNo,
    decimal QtySent,
    decimal UnitFee);

public sealed record SettleSubcontractRequest(
    DateOnly PostingDate,
    decimal QtyReceived,
    int WipAccountId,
    int OffsetAccountId);

public sealed class MfgService(IBookContextFactory factory, InventoryService inventory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s)) throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    // ── BOMs ──────────────────────────────────────────────────────────────────

    public Task<List<ProductionBom>> ListBomsAsync(CallerContext caller, int? parentItemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ProductionBoms.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (parentItemId.HasValue) q = q.Where(x => x.ParentItemId == parentItemId.Value);
            return q.OrderBy(x => x.Code).ThenBy(x => x.VersionCode).ToListAsync(ct);
        }, ct);

    public Task<ProductionBom> UpsertBomAsync(CallerContext caller, UpsertBomRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "BOM code");
        var ver = Norm(req.VersionCode, "Version");
        if (req.Lines.Count == 0) throw new ValidationDomainException("BOM must contain at least one component line.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var bom = await db.ProductionBoms.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Code == code && x.VersionCode == ver, ct);
            if (bom == null)
            {
                bom = new ProductionBom { Code = code, VersionCode = ver, CreatedBy = caller.Email };
                db.ProductionBoms.Add(bom);
            }
            bom.ParentItemId = req.ParentItemId;
            bom.EffectiveFrom = req.EffectiveFrom;
            bom.Status = req.Status;
            bom.Version++;
            bom.Lines.Clear();

            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.QtyPer <= 0m) throw new ValidationDomainException("BOM component QtyPer must be positive.");
                if (l.ComponentItemId == req.ParentItemId) throw new ValidationDomainException("BOM cannot reference its own parent item.");
                bom.Lines.Add(new ProductionBomLine
                {
                    LineNo = lineNo,
                    ComponentItemId = l.ComponentItemId,
                    QtyPer = l.QtyPer,
                    ScrapPct = l.ScrapPct
                });
                lineNo += 10;
            }
            await db.SaveChangesAsync(ct);
            return bom;
        }, ct);
    }

    // ── Work Centers & Routings ───────────────────────────────────────────────

    public Task<List<WorkCenter>> ListWorkCentersAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.WorkCenters.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<WorkCenter> UpsertWorkCenterAsync(CallerContext caller, UpsertWorkCenterRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Work center code");
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Work center name is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var wc = await db.WorkCenters.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (wc == null)
            {
                wc = new WorkCenter { Code = code, CreatedBy = caller.Email };
                db.WorkCenters.Add(wc);
            }
            wc.Name = req.Name.Trim();
            wc.CapacityMinutesPerDay = req.CapacityMinutesPerDay;
            wc.DirectCostPerMinute = req.DirectCostPerMinute;
            wc.OverheadRatePct = req.OverheadRatePct;
            wc.AppliedOverheadAccountId = req.AppliedOverheadAccountId;
            wc.Blocked = req.Blocked;
            wc.Version++;
            await db.SaveChangesAsync(ct);
            return wc;
        }, ct);
    }

    public Task<List<Routing>> ListRoutingsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.Routings.AsNoTracking().Include(x => x.Operations.OrderBy(o => o.OpNo)).OrderBy(x => x.Code).ThenBy(x => x.VersionCode).ToListAsync(ct), ct);

    public Task<Routing> UpsertRoutingAsync(CallerContext caller, UpsertRoutingRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Routing code");
        var ver = Norm(req.VersionCode, "Version");
        if (req.Operations.Count == 0) throw new ValidationDomainException("Routing requires at least one operation.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var r = await db.Routings.Include(x => x.Operations).FirstOrDefaultAsync(x => x.Code == code && x.VersionCode == ver, ct);
            if (r == null)
            {
                r = new Routing { Code = code, VersionCode = ver, CreatedBy = caller.Email };
                db.Routings.Add(r);
            }
            r.Status = req.Status;
            r.Version++;
            r.Operations.Clear();
            foreach (var op in req.Operations.OrderBy(o => o.OpNo))
            {
                r.Operations.Add(new RoutingOperation
                {
                    OpNo = op.OpNo,
                    WorkCenterCode = Norm(op.WorkCenterCode, "Work center code"),
                    Description = op.Description.Trim(),
                    SetupMinutes = op.SetupMinutes,
                    RunMinutesPerUnit = op.RunMinutesPerUnit,
                    IsSubcontracted = op.IsSubcontracted,
                    SubcontractUnitFee = op.SubcontractUnitFee
                });
            }
            await db.SaveChangesAsync(ct);
            return r;
        }, ct);
    }

    // ── Production Orders ─────────────────────────────────────────────────────

    public Task<ProductionOrder> GetProductionOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Production order #{id} not found."), ct);

    public Task<ProductionOrder> CancelProductionOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Production order #{id} not found.");
            if (order.Status is ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
                throw new ConflictDomainException($"Cannot cancel a {order.Status} production order.");
            if (order.QtyCompleted > 0m)
                throw new ConflictDomainException("Cannot cancel a production order that already has posted output.");
            order.Status = ProductionOrderStatus.Cancelled;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<List<ProductionOrder>> ListProductionOrdersAsync(CallerContext caller, ProductionOrderStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ProductionOrders.AsNoTracking().AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<ProductionOrder> CreateProductionOrderAsync(CallerContext caller, CreateProductionOrderRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m) throw new ValidationDomainException("Production quantity must be positive.");
        var loc = Norm(req.LocationCode, "Location code");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.ItemId, ct)
                ?? throw new NotFoundDomainException($"Item #{req.ItemId} not found.");
            var orderNo = await FoundationService.AllocateNextNoAsync(db, "PROD", req.DueDate, ct);

            var po = new ProductionOrder
            {
                OrderNo = orderNo,
                Status = ProductionOrderStatus.Planned,
                ItemId = item.Id,
                BomId = req.BomId,
                RoutingId = req.RoutingId,
                LocationCode = loc,
                Quantity = req.Quantity,
                DueDate = req.DueDate,
                StandardUnitCost = item.StandardCost,
                CreatedBy = caller.Email
            };
            db.ProductionOrders.Add(po);
            await db.SaveChangesAsync(ct);
            return po;
        }, ct);
    }

    public Task<ProductionOrder> ReleaseProductionOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var po = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Production order #{id} not found.");
            if (po.Status is not (ProductionOrderStatus.Planned or ProductionOrderStatus.FirmPlanned))
                throw new ConflictDomainException($"Cannot release production order in status {po.Status}.");
            po.Status = ProductionOrderStatus.Released;
            po.Version++;
            await db.SaveChangesAsync(ct);
            return po;
        }, ct);
    }

    /// <summary>Backflushes BOM components from inventory and records actual material cost on the production order.</summary>
    public async Task<ProductionOrder> PostConsumptionAsync(CallerContext caller, int id, DateOnly postingDate, decimal? qtyToConsumeFor = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var (po, bom, itemCosts) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var order = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Production order #{id} not found.");
            if (order.Status != ProductionOrderStatus.Released)
                throw new ConflictDomainException($"Production order '{order.OrderNo}' must be Released before posting consumption.");
            if (!order.BomId.HasValue)
                throw new ValidationDomainException($"Production order '{order.OrderNo}' has no BOM assigned.");
            var b = await db.ProductionBoms.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == order.BomId.Value, ct)
                ?? throw new NotFoundDomainException($"BOM #{order.BomId.Value} not found.");
            var compIds = b.Lines.Select(l => l.ComponentItemId).Distinct().ToList();
            var costs = await db.Items.AsNoTracking().Where(x => compIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.StandardCost, ct);
            return (order, b, costs);
        }, ct);

        var baseQty = qtyToConsumeFor ?? po.Quantity;
        decimal matCost = 0m;
        foreach (var line in bom.Lines)
        {
            var reqQty = Math.Round(baseQty * line.QtyPer * (1m + line.ScrapPct / 100m), 6, MidpointRounding.ToEven);
            if (reqQty <= 0m) continue;
            await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                line.ComponentItemId, po.LocationCode, postingDate, -reqQty,
                DocumentNo: $"{po.OrderNo}-CONS-{line.LineNo}",
                Description: $"Production consumption for {po.OrderNo}"), ct);
            matCost += Math.Round(reqQty * itemCosts.GetValueOrDefault(line.ComponentItemId, 0m), 2, MidpointRounding.ToEven);
        }

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.ProductionOrders.FirstAsync(x => x.Id == id, ct);
            tracked.ActualMaterialCost = Math.Round(tracked.ActualMaterialCost + matCost, 2, MidpointRounding.ToEven);
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    public async Task<ProductionOrder> PostOutputAsync(CallerContext caller, int id, PostProductionOutputRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        if (req.QtyCompleted <= 0m) throw new ValidationDomainException("Completed quantity must be positive.");

        var (po, capCost) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var order = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Production order #{id} not found.");
            if (order.Status != ProductionOrderStatus.Released)
                throw new ConflictDomainException($"Production order '{order.OrderNo}' must be Released before posting output.");

            decimal capacityCost = 0m;
            if (order.RoutingId.HasValue)
            {
                var routing = await db.Routings.AsNoTracking().Include(x => x.Operations).FirstOrDefaultAsync(x => x.Id == order.RoutingId.Value, ct);
                if (routing != null)
                {
                    var wcCodes = routing.Operations.Select(o => o.WorkCenterCode).Distinct().ToList();
                    var wcs = await db.WorkCenters.AsNoTracking().Where(x => wcCodes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, ct);
                    foreach (var op in routing.Operations.Where(o => !o.IsSubcontracted))
                    {
                        if (!wcs.TryGetValue(op.WorkCenterCode, out var wc)) continue;
                        var mins = req.ActualCapacityMinutes ?? (op.SetupMinutes + op.RunMinutesPerUnit * req.QtyCompleted);
                        var direct = mins * wc.DirectCostPerMinute;
                        var overhead = direct * (wc.OverheadRatePct / 100m);
                        capacityCost += Math.Round(direct + overhead, 2, MidpointRounding.ToEven);
                    }
                }
            }
            return (order, capacityCost);
        }, ct);

        var outDocNo = $"{po.OrderNo}-OUT";
        await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
            po.ItemId, po.LocationCode, req.PostingDate, req.QtyCompleted,
            UnitCost: po.StandardUnitCost > 0m ? po.StandardUnitCost : null,
            DocumentNo: outDocNo,
            Description: $"Production output for {po.OrderNo}"), ct);

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.ProductionOrders.FirstAsync(x => x.Id == id, ct);
            tracked.QtyCompleted += req.QtyCompleted;
            tracked.QtyScrapped += req.QtyScrapped;
            tracked.ActualCapacityCost = Math.Round(tracked.ActualCapacityCost + capCost, 2, MidpointRounding.ToEven);
            tracked.OutputDocNo = outDocNo;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    public Task<ProductionOrder> FinishProductionOrderAsync(CallerContext caller, int id, FinishProductionOrderRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var po = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Production order #{id} not found.");
            if (po.Status != ProductionOrderStatus.Released)
                throw new ConflictDomainException($"Production order '{po.OrderNo}' must be Released to finish.");

            var totalActual = Math.Round(po.ActualMaterialCost + po.ActualCapacityCost + po.SubcontractCost, 2, MidpointRounding.ToEven);
            var totalStandard = Math.Round(po.QtyCompleted * po.StandardUnitCost, 2, MidpointRounding.ToEven);
            var variance = Math.Round(totalActual - totalStandard, 2, MidpointRounding.ToEven);

            string? glDocNo = null;
            if (variance != 0m)
            {
                var docNo = $"{po.OrderNo}-VAR";
                var desc = $"Production variance settlement for {po.OrderNo}";
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, req.VarianceAccountId, req.PostingDate, req.PostingDate, docNo, variance, desc, SourceCode: "MFGVAR"),
                    new PostingLineInput(20, req.WipAccountId, req.PostingDate, req.PostingDate, docNo, -variance, desc, SourceCode: "MFGVAR")
                ], ct);
                glDocNo = docNo;
            }

            po.TotalVariance = variance;
            po.FinishedGlDocNo = glDocNo;
            po.Status = ProductionOrderStatus.Finished;
            po.Version++;
            await db.SaveChangesAsync(ct);
            return po;
        }, ct);
    }

    // ── Subcontracting ────────────────────────────────────────────────────────

    public Task<List<SubcontractOrder>> ListSubcontractOrdersAsync(CallerContext caller, int? productionOrderId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.SubcontractOrders.AsNoTracking().AsQueryable();
            if (productionOrderId.HasValue) q = q.Where(x => x.ProductionOrderId == productionOrderId.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<SubcontractOrder> CreateSubcontractOrderAsync(CallerContext caller, CreateSubcontractOrderRequest req, CancellationToken ct = default)
    {
        if (req.QtySent <= 0m || req.UnitFee < 0m) throw new ValidationDomainException("Invalid subcontract quantity or unit fee.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var no = await FoundationService.AllocateNextNoAsync(db, "SUB", DateOnly.FromDateTime(DateTime.UtcNow), ct);
            var sub = new SubcontractOrder
            {
                OrderNo = no,
                ProductionOrderId = req.ProductionOrderId,
                VendorId = req.VendorId,
                OperationNo = req.OperationNo,
                QtySent = req.QtySent,
                UnitFee = req.UnitFee,
                TotalFee = Math.Round(req.QtySent * req.UnitFee, 2, MidpointRounding.ToEven),
                Status = SubcontractOrderStatus.Sent,
                CreatedBy = caller.Email
            };
            db.SubcontractOrders.Add(sub);
            await db.SaveChangesAsync(ct);
            return sub;
        }, ct);
    }

    public Task<SubcontractOrder> SettleSubcontractOrderAsync(CallerContext caller, int id, SettleSubcontractRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var sub = await db.SubcontractOrders.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Subcontract order #{id} not found.");
            if (sub.Status == SubcontractOrderStatus.Settled)
                throw new ConflictDomainException($"Subcontract order '{sub.OrderNo}' is already settled.");

            sub.QtyReceived = req.QtyReceived;
            var fee = Math.Round(req.QtyReceived * sub.UnitFee, 2, MidpointRounding.ToEven);
            sub.TotalFee = fee;

            if (fee > 0m)
            {
                var docNo = $"{sub.OrderNo}-SET";
                var desc = $"Subcontract fee settlement {sub.OrderNo}";
                await GlPostingEngine.PostEntriesAsync(db, caller,
                [
                    new PostingLineInput(10, req.WipAccountId, req.PostingDate, req.PostingDate, docNo, fee, desc, SourceCode: "MFGSUB"),
                    new PostingLineInput(20, req.OffsetAccountId, req.PostingDate, req.PostingDate, docNo, -fee, desc, SourceCode: "MFGSUB")
                ], ct);
                sub.SettledGlDocNo = docNo;
            }

            var po = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == sub.ProductionOrderId, ct);
            if (po != null)
            {
                po.SubcontractCost = Math.Round(po.SubcontractCost + fee, 2, MidpointRounding.ToEven);
                po.Version++;
            }

            sub.Status = SubcontractOrderStatus.Settled;
            sub.Version++;
            await db.SaveChangesAsync(ct);
            return sub;
        }, ct);
    }

    // ── MRP Net-Shortage Calculation ──────────────────────────────────────────

    public Task<List<MrpSuggestion>> RunMrpAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var openOrders = await db.ProductionOrders.AsNoTracking()
                .Where(x => x.Status == ProductionOrderStatus.Planned || x.Status == ProductionOrderStatus.FirmPlanned || x.Status == ProductionOrderStatus.Released)
                .ToListAsync(ct);
            if (openOrders.Count == 0) return new List<MrpSuggestion>();

            var bomIds = openOrders.Where(o => o.BomId.HasValue).Select(o => o.BomId!.Value).Distinct().ToList();
            var boms = await db.ProductionBoms.AsNoTracking().Include(x => x.Lines)
                .Where(x => bomIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);

            var grossDemand = new Dictionary<int, (decimal qty, DateOnly earliestDue)>();
            foreach (var o in openOrders)
            {
                var rem = Math.Max(0m, o.Quantity - o.QtyCompleted);
                if (rem <= 0m || !o.BomId.HasValue || !boms.TryGetValue(o.BomId.Value, out var bom)) continue;
                foreach (var l in bom.Lines)
                {
                    var need = Math.Round(rem * l.QtyPer * (1m + l.ScrapPct / 100m), 6, MidpointRounding.ToEven);
                    if (grossDemand.TryGetValue(l.ComponentItemId, out var cur))
                        grossDemand[l.ComponentItemId] = (cur.qty + need, o.DueDate < cur.earliestDue ? o.DueDate : cur.earliestDue);
                    else
                        grossDemand[l.ComponentItemId] = (need, o.DueDate);
                }
            }

            if (grossDemand.Count == 0) return new List<MrpSuggestion>();
            var itemIds = grossDemand.Keys.ToList();
            var items = await db.Items.AsNoTracking().Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var onHand = await db.ItemLedgerEntries.AsNoTracking()
                .Where(x => itemIds.Contains(x.ItemId))
                .GroupBy(x => x.ItemId)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.Quantity), ct);
            var certifiedBomParents = await db.ProductionBoms.AsNoTracking()
                .Where(x => itemIds.Contains(x.ParentItemId) && x.Status == BomStatus.Certified)
                .Select(x => x.ParentItemId).Distinct().ToHashSetAsync(ct);
            var scheduledSupply = openOrders.GroupBy(o => o.ItemId)
                .ToDictionary(g => g.Key, g => g.Sum(o => Math.Max(0m, o.Quantity - o.QtyCompleted)));

            var result = new List<MrpSuggestion>();
            foreach (var (itemId, (demand, dueDate)) in grossDemand)
            {
                var oh = onHand.GetValueOrDefault(itemId, 0m);
                var sup = scheduledSupply.GetValueOrDefault(itemId, 0m);
                var shortage = Math.Round(demand - oh - sup, 6, MidpointRounding.ToEven);
                if (shortage <= 0m) continue;
                var itemNo = items.TryGetValue(itemId, out var it) ? it.ItemNo : $"#{itemId}";
                result.Add(new MrpSuggestion(
                    ItemId: itemId,
                    ItemNo: itemNo,
                    OnHandQty: oh,
                    GrossDemandQty: demand,
                    ScheduledSupplyQty: sup,
                    NetShortageQty: shortage,
                    Action: certifiedBomParents.Contains(itemId) ? MrpAction.Produce : MrpAction.Purchase,
                    SuggestedQty: shortage,
                    DueDate: dueDate));
            }
            return result.OrderBy(x => x.DueDate).ThenBy(x => x.ItemNo).ToList();
        }, ct);
}
