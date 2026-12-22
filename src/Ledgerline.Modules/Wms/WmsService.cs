using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Wms;

public sealed record UpsertBinRequest(
    string LocationCode,
    string Code,
    string Description = "",
    string ZoneCode = "",
    BinZoneType ZoneType = BinZoneType.Storage,
    decimal CapacityQty = 0m,
    bool Blocked = false);

public sealed record AdjustBinContentRequest(
    string LocationCode,
    string BinCode,
    int ItemId,
    decimal DeltaQty,
    string? LotNo = null);

public sealed record WarehouseActivityLineInput(
    int ItemId,
    decimal Qty,
    string SourceBinCode = "",
    string DestBinCode = "",
    string? LotNo = null);

public sealed record CreateWarehouseActivityRequest(
    WmsActivityType Type,
    string LocationCode,
    IReadOnlyList<WarehouseActivityLineInput> Lines,
    string SourceDocNo = "");

public sealed record TransferOrderLineInput(int ItemId, decimal Qty);

public sealed record CreateTransferOrderRequest(
    string FromLocationCode,
    string InTransitLocationCode,
    string ToLocationCode,
    DateOnly ShipmentDate,
    DateOnly ReceiptDate,
    IReadOnlyList<TransferOrderLineInput> Lines,
    string Memo = "");

public sealed record TransferOrderQtyLineInput(int LineNo, decimal Qty);

public sealed record PostRevaluationRequest(
    int ItemId,
    string LocationCode,
    DateOnly PostingDate,
    decimal NewUnitCost,
    int OffsetAccountId,
    string Reason = "");

public sealed record WarehouseTransferRequest(
    int ItemId,
    string FromLocationCode,
    string ToLocationCode,
    DateOnly PostingDate,
    decimal Quantity,
    string? DocumentNo = null,
    string Description = "");

public sealed record PhysCountLineInput(int ItemId, decimal QtyCounted);

public sealed record CreatePhysCountRequest(
    string LocationCode,
    DateOnly CountDate,
    IReadOnlyList<PhysCountLineInput> Lines,
    string Notes = "");

public sealed class WmsService(IBookContextFactory factory, InventoryService inventory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
            throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    private static string NormOpt(string? raw)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        return s.Length > 32 ? s[..32] : s;
    }

    // ── Bins & Bin Content ────────────────────────────────────────────────────

    public Task<List<Bin>> ListBinsAsync(CallerContext caller, string? locationCode = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.Bins.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(locationCode))
            {
                var loc = locationCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.LocationCode == loc);
            }
            return q.OrderBy(x => x.LocationCode).ThenBy(x => x.Code).ToListAsync(ct);
        }, ct);

    public Task<Bin> UpsertBinAsync(CallerContext caller, UpsertBinRequest req, CancellationToken ct = default)
    {
        var loc = Norm(req.LocationCode, "Location code");
        var code = Norm(req.Code, "Bin code");
        if (req.CapacityQty < 0m) throw new ValidationDomainException("Capacity quantity cannot be negative.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.Bins.FirstOrDefaultAsync(x => x.LocationCode == loc && x.Code == code, ct);
            if (row == null) { row = new Bin { LocationCode = loc, Code = code }; db.Bins.Add(row); }
            row.Description = req.Description.Trim();
            row.ZoneCode = req.ZoneCode.Trim().ToUpperInvariant();
            row.ZoneType = req.ZoneType;
            row.CapacityQty = req.CapacityQty;
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<BinContent>> ListBinContentsAsync(CallerContext caller, string? locationCode = null, string? binCode = null, int? itemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.BinContents.AsNoTracking().Where(x => x.Qty != 0m);
            if (!string.IsNullOrWhiteSpace(locationCode))
            {
                var loc = locationCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.LocationCode == loc);
            }
            if (!string.IsNullOrWhiteSpace(binCode))
            {
                var bin = binCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.BinCode == bin);
            }
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            return q.OrderBy(x => x.LocationCode).ThenBy(x => x.BinCode).ThenBy(x => x.ItemId).ToListAsync(ct);
        }, ct);

    public Task<BinContent> AdjustBinContentAsync(CallerContext caller, AdjustBinContentRequest req, CancellationToken ct = default)
    {
        var loc = Norm(req.LocationCode, "Location code");
        var bin = Norm(req.BinCode, "Bin code");
        var lot = (req.LotNo ?? "").Trim().ToUpperInvariant();
        if (req.DeltaQty == 0m) throw new ValidationDomainException("Delta quantity must be non-zero.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var row = await ApplyBinDeltaInTxAsync(db, loc, bin, req.ItemId, lot, req.DeltaQty, ct);
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    private static async Task<BinContent> ApplyBinDeltaInTxAsync(BookDbContext db, string loc, string binCode, int itemId, string lot, decimal delta, CancellationToken ct)
    {
        var bin = await db.Bins.AsNoTracking().FirstOrDefaultAsync(x => x.LocationCode == loc && x.Code == binCode, ct)
            ?? throw new NotFoundDomainException($"Bin '{loc}/{binCode}' not found.");
        if (bin.Blocked)
            throw new ConflictDomainException($"Bin '{loc}/{binCode}' is blocked.");

        var row = await db.BinContents.FirstOrDefaultAsync(
            x => x.LocationCode == loc && x.BinCode == binCode && x.ItemId == itemId && x.LotNo == lot, ct);
        if (row == null)
        {
            row = new BinContent { LocationCode = loc, BinCode = binCode, ItemId = itemId, LotNo = lot, Qty = 0m };
            db.BinContents.Add(row);
        }

        var nextQty = row.Qty + delta;
        if (nextQty < 0m)
            throw new ConflictDomainException($"Insufficient stock in bin '{loc}/{binCode}' for item #{itemId}: available {row.Qty}, requested {-delta}.");

        if (delta > 0m && bin.CapacityQty > 0m)
        {
            var currentBinTotal = await db.BinContents.Where(x => x.LocationCode == loc && x.BinCode == binCode).SumAsync(x => (decimal?)x.Qty, ct) ?? 0m;
            if (currentBinTotal + delta > bin.CapacityQty)
                throw new ConflictDomainException($"Bin '{loc}/{binCode}' capacity ({bin.CapacityQty}) exceeded.");
        }

        row.Qty = nextQty;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        return row;
    }

    // ── Warehouse Activities (Put-Away / Pick / Movement) ─────────────────────

    public Task<WarehouseActivity> GetActivityAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.WarehouseActivities.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Warehouse activity #{id} not found."), ct);

    public Task<List<WarehouseActivity>> ListActivitiesAsync(CallerContext caller, WmsActivityType? type = null, WmsActivityStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.WarehouseActivities.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (type.HasValue) q = q.Where(x => x.Type == type.Value);
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<WarehouseActivity> CreateActivityAsync(CallerContext caller, CreateWarehouseActivityRequest req, CancellationToken ct = default)
    {
        var loc = Norm(req.LocationCode, "Location code");
        if (req.Lines.Count == 0) throw new ValidationDomainException("At least one activity line is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var prefix = req.Type switch
            {
                WmsActivityType.PutAway => "WMS-PA",
                WmsActivityType.Pick => "WMS-PK",
                _ => "WMS-MV"
            };
            var actNo = await FoundationService.AllocateNextNoAsync(db, prefix, DateOnly.FromDateTime(DateTime.UtcNow), ct);
            var act = new WarehouseActivity
            {
                ActivityNo = actNo,
                Type = req.Type,
                LocationCode = loc,
                SourceDocNo = req.SourceDocNo.Trim(),
                CreatedBy = caller.Email
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Qty <= 0m) throw new ValidationDomainException("Activity line quantity must be positive.");
                var src = NormOpt(l.SourceBinCode);
                var dst = NormOpt(l.DestBinCode);
                if (string.IsNullOrEmpty(src) && string.IsNullOrEmpty(dst))
                    throw new ValidationDomainException("Source or destination bin code is required.");
                act.Lines.Add(new WarehouseActivityLine
                {
                    LineNo = lineNo,
                    ItemId = l.ItemId,
                    LotNo = (l.LotNo ?? "").Trim().ToUpperInvariant(),
                    SourceBinCode = src,
                    DestBinCode = dst,
                    Qty = l.Qty
                });
                lineNo += 10;
            }
            db.WarehouseActivities.Add(act);
            await db.SaveChangesAsync(ct);
            return act;
        }, ct);
    }

    public Task<WarehouseActivity> RegisterActivityAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var act = await db.WarehouseActivities.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Warehouse activity #{id} not found.");
            if (act.Status != WmsActivityStatus.Open)
                throw new ConflictDomainException($"Warehouse activity '{act.ActivityNo}' is {act.Status}.");

            foreach (var l in act.Lines)
            {
                if (!string.IsNullOrEmpty(l.SourceBinCode))
                    await ApplyBinDeltaInTxAsync(db, act.LocationCode, l.SourceBinCode, l.ItemId, l.LotNo, -l.Qty, ct);
                if (!string.IsNullOrEmpty(l.DestBinCode))
                    await ApplyBinDeltaInTxAsync(db, act.LocationCode, l.DestBinCode, l.ItemId, l.LotNo, l.Qty, ct);
            }

            act.Status = WmsActivityStatus.Registered;
            act.RegisteredBy = caller.Email;
            act.RegisteredAt = DateTimeOffset.UtcNow;
            act.Version++;
            await db.SaveChangesAsync(ct);
            return act;
        }, ct);
    }

    public Task<WarehouseActivity> CancelActivityAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var act = await db.WarehouseActivities.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Warehouse activity #{id} not found.");
            if (act.Status != WmsActivityStatus.Open)
                throw new ConflictDomainException($"Only Open activities can be cancelled (current: {act.Status}).");
            act.Status = WmsActivityStatus.Cancelled;
            act.Version++;
            await db.SaveChangesAsync(ct);
            return act;
        }, ct);
    }

    // ── Two-Step Transfer Orders (From -> In-Transit -> To) ───────────────────

    public Task<TransferOrder> GetTransferOrderAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.TransferOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Transfer order #{id} not found."), ct);

    public Task<TransferOrder> CancelTransferOrderAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var order = await db.TransferOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Transfer order #{id} not found.");
            if (order.Status != TransferOrderStatus.Open)
                throw new ConflictDomainException($"Only Open transfer orders can be cancelled (current status: {order.Status}).");
            order.Status = TransferOrderStatus.Cancelled;
            order.Version++;
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public Task<List<TransferOrder>> ListTransferOrdersAsync(CallerContext caller, TransferOrderStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.TransferOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<TransferOrder> CreateTransferOrderAsync(CallerContext caller, CreateTransferOrderRequest req, CancellationToken ct = default)
    {
        var fromLoc = Norm(req.FromLocationCode, "From location");
        var transitLoc = Norm(req.InTransitLocationCode, "In-transit location");
        var toLoc = Norm(req.ToLocationCode, "To location");
        if (fromLoc == toLoc || fromLoc == transitLoc || transitLoc == toLoc)
            throw new ValidationDomainException("From, In-Transit, and To locations must be distinct.");
        if (req.Lines.Count == 0)
            throw new ValidationDomainException("Transfer order requires at least one line.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var orderNo = await FoundationService.AllocateNextNoAsync(db, "WMS-TO", req.ShipmentDate, ct);
            var order = new TransferOrder
            {
                OrderNo = orderNo,
                FromLocationCode = fromLoc,
                InTransitLocationCode = transitLoc,
                ToLocationCode = toLoc,
                ShipmentDate = req.ShipmentDate,
                ReceiptDate = req.ReceiptDate,
                Memo = req.Memo.Trim(),
                CreatedBy = caller.Email
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Qty <= 0m) throw new ValidationDomainException("Transfer quantity must be positive.");
                order.Lines.Add(new TransferOrderLine { LineNo = lineNo, ItemId = l.ItemId, Qty = l.Qty });
                lineNo += 10;
            }
            db.TransferOrders.Add(order);
            await db.SaveChangesAsync(ct);
            return order;
        }, ct);
    }

    public async Task<TransferOrder> ShipTransferOrderAsync(CallerContext caller, int id, IReadOnlyList<TransferOrderQtyLineInput>? lines = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var order = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.TransferOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Transfer order #{id} not found."), ct);

        if (order.Status is TransferOrderStatus.Received or TransferOrderStatus.Cancelled)
            throw new ConflictDomainException($"Transfer order '{order.OrderNo}' cannot be shipped in status {order.Status}.");

        var qtyMap = lines?.ToDictionary(x => x.LineNo, x => x.Qty);
        var shippedUpdates = new Dictionary<int, (decimal qty, string docNo)>();
        foreach (var l in order.Lines)
        {
            var qtyToShip = qtyMap != null ? qtyMap.GetValueOrDefault(l.LineNo, 0m) : l.OutstandingQty;
            if (qtyToShip <= 0m) continue;
            if (qtyToShip > l.OutstandingQty)
                throw new ValidationDomainException($"Line {l.LineNo} ship qty ({qtyToShip}) exceeds outstanding ({l.OutstandingQty}).");

            var docNo = $"{order.OrderNo}-SHP-{l.LineNo}";
            await inventory.PostTransferCoreAsync(caller, l.ItemId, order.FromLocationCode, order.InTransitLocationCode,
                order.ShipmentDate, qtyToShip, docNo, $"Transfer ship {order.OrderNo}", ct);
            shippedUpdates[l.LineNo] = (qtyToShip, docNo);
        }

        if (shippedUpdates.Count == 0)
            throw new ValidationDomainException("No quantities to ship on transfer order.");

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.TransferOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstAsync(x => x.Id == id, ct);
            foreach (var l in tracked.Lines)
            {
                if (shippedUpdates.TryGetValue(l.LineNo, out var u))
                {
                    l.QtyShipped += u.qty;
                    l.ShippedDocNo = u.docNo;
                }
            }
            if (tracked.Status == TransferOrderStatus.Open)
                tracked.Status = TransferOrderStatus.Shipped;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    public async Task<TransferOrder> ReceiveTransferOrderAsync(CallerContext caller, int id, IReadOnlyList<TransferOrderQtyLineInput>? lines = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var order = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.TransferOrders.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Transfer order #{id} not found."), ct);

        if (order.Status is TransferOrderStatus.Open or TransferOrderStatus.Received or TransferOrderStatus.Cancelled)
            throw new ConflictDomainException($"Transfer order '{order.OrderNo}' cannot be received in status {order.Status}.");

        var qtyMap = lines?.ToDictionary(x => x.LineNo, x => x.Qty);
        var recvUpdates = new Dictionary<int, (decimal qty, string docNo)>();
        foreach (var l in order.Lines)
        {
            var qtyToRecv = qtyMap != null ? qtyMap.GetValueOrDefault(l.LineNo, 0m) : l.QtyInTransit;
            if (qtyToRecv <= 0m) continue;
            if (qtyToRecv > l.QtyInTransit)
                throw new ValidationDomainException($"Line {l.LineNo} receive qty ({qtyToRecv}) exceeds in-transit ({l.QtyInTransit}).");

            var docNo = $"{order.OrderNo}-RCV-{l.LineNo}";
            await inventory.PostTransferCoreAsync(caller, l.ItemId, order.InTransitLocationCode, order.ToLocationCode,
                order.ReceiptDate, qtyToRecv, docNo, $"Transfer receive {order.OrderNo}", ct);
            recvUpdates[l.LineNo] = (qtyToRecv, docNo);
        }

        if (recvUpdates.Count == 0)
            throw new ValidationDomainException("No in-transit quantities to receive on transfer order.");

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.TransferOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstAsync(x => x.Id == id, ct);
            foreach (var l in tracked.Lines)
            {
                if (recvUpdates.TryGetValue(l.LineNo, out var u))
                {
                    l.QtyReceived += u.qty;
                    l.ReceivedDocNo = u.docNo;
                }
            }
            tracked.Status = tracked.Lines.All(l => l.QtyReceived >= l.Qty)
                ? TransferOrderStatus.Received
                : TransferOrderStatus.PartiallyReceived;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    // ── Inventory Revaluation ─────────────────────────────────────────────────

    public Task<List<InventoryRevaluation>> ListRevaluationsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.InventoryRevaluations.AsNoTracking().OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<InventoryRevaluation> PostRevaluationAsync(CallerContext caller, PostRevaluationRequest req, CancellationToken ct = default)
    {
        var loc = Norm(req.LocationCode, "Location code");
        if (req.NewUnitCost < 0m) throw new ValidationDomainException("New unit cost cannot be negative.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var item = await db.Items.FirstOrDefaultAsync(x => x.Id == req.ItemId, ct)
                ?? throw new NotFoundDomainException($"Item #{req.ItemId} not found.");
            var setup = await db.InventoryPostingSetups.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LocationCode == loc && x.InventoryPostingGroupCode == item.InventoryPostingGroupCode, ct)
                ?? throw new ValidationDomainException($"Inventory posting setup missing for location '{loc}' and group '{item.InventoryPostingGroupCode}'.");

            var qtyOnHand = await db.ItemLedgerEntries.AsNoTracking()
                .Where(x => x.ItemId == req.ItemId && x.LocationCode == loc)
                .SumAsync(x => (decimal?)x.Quantity, ct) ?? 0m;
            if (qtyOnHand <= 0m)
                throw new ValidationDomainException($"No positive inventory on hand for item '{item.ItemNo}' at location '{loc}'.");

            var oldUnitCost = item.StandardCost;
            var revalAmount = Math.Round((req.NewUnitCost - oldUnitCost) * qtyOnHand, 2, MidpointRounding.ToEven);
            if (revalAmount == 0m)
                throw new ValidationDomainException("Revaluation amount rounds to zero.");

            var revalNo = await FoundationService.AllocateNextNoAsync(db, "INV-REV", req.PostingDate, ct);
            var desc = string.IsNullOrWhiteSpace(req.Reason) ? $"Inventory revaluation {item.ItemNo}" : req.Reason.Trim();
            var lines = new[]
            {
                new PostingLineInput(10, setup.InventoryAccountId, req.PostingDate, req.PostingDate, revalNo, revalAmount, desc, SourceCode: "INV-REVAL"),
                new PostingLineInput(20, req.OffsetAccountId, req.PostingDate, req.PostingDate, revalNo, -revalAmount, desc, SourceCode: "INV-REVAL")
            };

            await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);

            item.StandardCost = req.NewUnitCost;
            item.Version++;

            var rec = new InventoryRevaluation
            {
                RevalNo = revalNo,
                PostingDate = req.PostingDate,
                ItemId = item.Id,
                LocationCode = loc,
                QtyOnHand = qtyOnHand,
                OldUnitCost = oldUnitCost,
                NewUnitCost = req.NewUnitCost,
                RevalAmount = revalAmount,
                GlDocNo = revalNo,
                Reason = req.Reason.Trim(),
                CreatedBy = caller.Email
            };
            db.InventoryRevaluations.Add(rec);
            await db.SaveChangesAsync(ct);
            return rec;
        }, ct);
    }

    // ── Direct Single-Step Transfer & Physical Counts ─────────────────────────

    public Task<bool> PostTransferAsync(CallerContext caller, WarehouseTransferRequest req, CancellationToken ct = default) =>
        inventory.PostTransferCoreAsync(caller, req.ItemId, req.FromLocationCode, req.ToLocationCode, req.PostingDate, req.Quantity, req.DocumentNo, req.Description, ct);

    public Task<List<PhysCount>> ListPhysCountsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PhysCounts.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).OrderByDescending(x => x.CountDate).ThenByDescending(x => x.Id).ToListAsync(ct), ct);

    public Task<PhysCount> CreatePhysCountAsync(CallerContext caller, CreatePhysCountRequest req, CancellationToken ct = default)
    {
        var loc = Norm(req.LocationCode, "Location code");
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var countNo = await FoundationService.AllocateNextNoAsync(db, "WMS-CNT", req.CountDate, ct);
            var itemIds = req.Lines.Select(l => l.ItemId).Distinct().ToList();
            var expected = await db.ItemLedgerEntries.AsNoTracking()
                .Where(x => x.LocationCode == loc && itemIds.Contains(x.ItemId))
                .GroupBy(x => x.ItemId)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.Quantity), ct);

            var count = new PhysCount
            {
                CountNo = countNo,
                LocationCode = loc,
                CountDate = req.CountDate,
                Notes = req.Notes.Trim(),
                CreatedBy = caller.Email
            };
            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                count.Lines.Add(new PhysCountLine
                {
                    LineNo = lineNo,
                    ItemId = l.ItemId,
                    QtyExpected = expected.GetValueOrDefault(l.ItemId, 0m),
                    QtyCounted = l.QtyCounted
                });
                lineNo += 10;
            }
            db.PhysCounts.Add(count);
            await db.SaveChangesAsync(ct);
            return count;
        }, ct);
    }

    public async Task<PhysCount> PostPhysCountAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var count = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.PhysCounts.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Physical count #{id} not found."), ct);

        if (count.Status == PhysCountStatus.Posted)
            throw new ConflictDomainException($"Physical count '{count.CountNo}' is already posted.");

        foreach (var line in count.Lines)
        {
            var variance = line.QtyCounted - line.QtyExpected;
            if (variance == 0m) continue;
            await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                line.ItemId, count.LocationCode, count.CountDate, variance,
                DocumentNo: $"{count.CountNo}-{line.LineNo}",
                Description: $"Physical count variance ({count.CountNo})"), ct);
        }

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.PhysCounts.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstAsync(x => x.Id == id, ct);
            tracked.Status = PhysCountStatus.Posted;
            tracked.PostedBy = caller.Email;
            tracked.PostedAt = DateTimeOffset.UtcNow;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }
}
