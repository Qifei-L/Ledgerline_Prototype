using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Wms;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Wms;

// ---------- Request & Response DTOs ----------

public sealed record CreateBinReq(
    string LocationCode,
    string Code,
    string? Name = null,
    string? ZoneType = null,
    decimal CapacityQty = 0m,
    bool Blocked = false);

public sealed record UpdateBinReq(
    string? Name = null,
    string? ZoneType = null,
    decimal? CapacityQty = null,
    bool? Blocked = null);

public sealed record AdjustBinStockReq(
    string LocationCode,
    string BinCode,
    string ItemCode,
    decimal Qty,
    string? LotNo = null,
    string? Reason = null);

public sealed record ActivityLineReq(
    string ItemCode,
    string SourceBinCode,
    string DestBinCode,
    decimal Qty,
    string? LotNo = null);

public sealed record CreateActivityReq(
    string Type,
    string LocationCode,
    List<ActivityLineReq> Lines,
    string? SourceDocNo = null,
    string? No = null);

public sealed record TransferOrderLineReq(
    string ItemCode,
    decimal Qty);

public sealed record CreateTransferOrderReq(
    string FromLocationCode,
    string ToLocationCode,
    List<TransferOrderLineReq> Lines,
    string? InTransitLocationCode = null,
    DateTime? ShipmentDate = null,
    DateTime? ReceiptDate = null,
    string? No = null,
    string? Memo = null);

public sealed record TransferLineQtyReq(
    int LineNo,
    decimal Qty);

public sealed record ShipTransferOrderReq(
    DateTime? PostingDate = null,
    List<TransferLineQtyReq>? Lines = null,
    string? FromBinCode = null,
    string? Memo = null);

public sealed record ReceiveTransferOrderReq(
    DateTime? PostingDate = null,
    List<TransferLineQtyReq>? Lines = null,
    string? ToBinCode = null,
    string? Memo = null);

public sealed record PreviewRevalReq(
    string ItemCode,
    decimal NewUnitCost,
    string? InventoryAccountCode = null,
    string? VarianceAccountCode = null,
    string? LocationCode = null,
    int? ApplyToIleNo = null,
    bool UpdateStandardCost = false,
    DateTime? PostingDate = null);

public sealed record PostRevalReq(
    string ItemCode,
    decimal NewUnitCost,
    DateTime? PostingDate = null,
    string? Reason = null,
    string? InventoryAccountCode = null,
    string? VarianceAccountCode = null,
    string? Dept = null,
    string? Project = null,
    string? LocationCode = null,
    int? ApplyToIleNo = null,
    bool UpdateStandardCost = false);

public sealed record RevaluationPreview(
    string ItemCode,
    string ItemName,
    decimal QtyOnHand,
    decimal OldUnitCost,
    decimal OldValue,
    decimal NewUnitCost,
    decimal NewValue,
    decimal RevalAmount,
    string InventoryAccountCode,
    string VarianceAccountCode,
    List<InventoryRevalLayerPreview>? Layers = null);

// ---------- Application Service ----------

/// Multi-book Advanced Warehouse Management (WMS) service:
/// warehouse bins and bin balances, atomic Put-away / Pick / Movement activities,
/// two-step Transfer Orders with In-Transit location and G/L transfer bridge,
/// and live Inventory Revaluation preview & balanced G/L variance voucher posting.
/// Every method goes through BookCommandExecutor (permissions, this book's lock, saving, audit); what is returned is a copy.
public sealed class WmsService(
    IWmsStore store,
    BookCommandExecutor exec)
{
    public const string DefaultInTransitLocationCode = "IN-TRANSIT";
    const string DefaultTransitBinCode = "IN-TRANSIT";
    const string DefaultReceiveBinCode = "DEFAULT";

    readonly object _opLock = new();

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes warehouse records only; nothing is posted")));
    static ApprovalRequirement WmsPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Transfer and inventory revaluation vouchers keep the original no-approval behavior")));

    // ---------- Warehouse Bin CRUD & Bin Contents ----------

    public IReadOnlyList<WarehouseBin> ListBins(
        Caller caller,
        string? locationCode = null,
        string? zoneType = null,
        bool? blocked = null) =>
        exec.Read(caller, Permissions.InventoryRead, gl =>
    {
        IEnumerable<WarehouseBin> q = store.ListBins(caller.BookId, locationCode);
        if (!string.IsNullOrWhiteSpace(zoneType))
        {
            var parsedZone = ParseZoneType(zoneType);
            q = q.Where(b => b.ZoneType == parsedZone);
        }
        if (blocked is bool blk)
            q = q.Where(b => b.Blocked == blk);
        return Snapshot.CopyAll(q);
    });

    public WarehouseBin GetBin(Caller caller, int binId) =>
        exec.Read(caller, Permissions.InventoryRead, gl => Snapshot.Copy(store.FindBinById(caller.BookId, binId)
            ?? throw new NotFoundDomainException(L.T("Bin does not exist: #{0}", binId))));

    public WarehouseBin CreateBin(Caller caller, CreateBinReq req) =>
        exec.Write(caller, Permissions.InventoryWrite, NoPosting, AuditAction.WmsBinCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Bins);
        var bookId = caller.BookId;

        var locationCode = NormalizeLocationCode(req.LocationCode, L.T("Warehouse code"));
        var binCode = NormalizeCode(req.Code, L.T("Bin code"));
        var name = string.IsNullOrWhiteSpace(req.Name) ? binCode : req.Name.Trim();
        var zone = string.IsNullOrWhiteSpace(req.ZoneType) ? BinZoneType.Storage : ParseZoneType(req.ZoneType);
        if (req.CapacityQty < 0m)
            throw new ArgumentException(L.T("The bin capacity (CapacityQty) cannot be negative"));

        WarehouseBin created;
        lock (_opLock)
        {
            if (store.FindBin(bookId, locationCode, binCode) != null)
                throw new ConflictDomainException(L.T("The bin code already exists in warehouse {0}: {1}", locationCode, binCode));

            created = store.AddBin(new WarehouseBin
            {
                BookId = bookId,
                LocationCode = locationCode,
                Code = binCode,
                Name = name,
                ZoneType = zone,
                CapacityQty = req.CapacityQty,
                Blocked = req.Blocked
            });
        }

        return Snapshot.Copy(created);
    }, r => $"{r.LocationCode}:{r.Code}");

    public WarehouseBin UpdateBin(Caller caller, int binId, UpdateBinReq req) =>
        exec.Write(caller, Permissions.InventoryWrite, NoPosting, AuditAction.WmsBinUpdated, gl =>
    {
        WarehouseBin saved;
        lock (_opLock)
        {
            var bin = store.FindBinById(caller.BookId, binId)
                ?? throw new NotFoundDomainException(L.T("Bin does not exist: #{0}", binId));

            if (req.Name != null) bin.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Bin name"));
            if (req.ZoneType != null) bin.ZoneType = ParseZoneType(req.ZoneType);
            if (req.CapacityQty is decimal cap)
            {
                if (cap < 0m) throw new ArgumentException(L.T("The bin capacity (CapacityQty) cannot be negative"));
                bin.CapacityQty = cap;
            }
            if (req.Blocked is bool blk) bin.Blocked = blk;

            saved = store.UpdateBin(bin);
        }

        return Snapshot.Copy(saved);
    }, r => $"{r.LocationCode}:{r.Code}");

    /// Seeds/receives stock into a bin (positive Qty) or adjusts stock out of a bin (negative Qty).
    public BinContent AdjustBinStock(Caller caller, AdjustBinStockReq req) =>
        exec.Write(caller, Permissions.InventoryWrite, NoPosting, AuditAction.WmsBinStockAdjusted, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Bins);
        var bookId = caller.BookId;

        var locationCode = NormalizeLocationCode(req.LocationCode, L.T("Warehouse code"));
        var binCode = NormalizeCode(req.BinCode, L.T("Bin code"));
        var itemCode = NormalizeItemCode(req.ItemCode);
        var lotNo = NormalizeLot(req.LotNo);
        if (req.Qty == 0m)
            throw new ArgumentException(L.T("The bin stock adjustment quantity (Qty) cannot be 0"));

        BinContent updated;
        lock (_opLock)
        {
            var bin = store.FindBin(bookId, locationCode, binCode)
                ?? throw new NotFoundDomainException(L.T("Bin does not exist in warehouse {0}: {1}", locationCode, binCode));
            if (bin.Blocked)
                throw new ArgumentException(L.T("Bin {0}/{1} is blocked; stock movements are not allowed", locationCode, binCode));

            var existing = store.FindBinContent(bookId, locationCode, binCode, itemCode, lotNo);
            var currentQty = existing?.Qty ?? 0m;
            var nextQty = currentQty + req.Qty;
            if (nextQty < 0m)
                throw new ArgumentException(L.T("Bin {0}/{1} has not enough stock of item {2}: current {3:0.####}, adjustment {4:0.####}", locationCode, binCode, itemCode, currentQty, req.Qty));

            if (req.Qty > 0m && bin.CapacityQty > 0m)
            {
                var binTotal = store.GetBinTotalQty(bookId, locationCode, binCode);
                if (binTotal + req.Qty > bin.CapacityQty)
                    throw new ArgumentException(L.T("Bin {0}/{1} exceeds its capacity: current {2:0.####} + {3:0.####} > {4:0.####}", locationCode, binCode, binTotal, req.Qty, bin.CapacityQty));
            }

            updated = store.UpsertBinContent(new BinContent
            {
                BookId = bookId,
                LocationCode = locationCode,
                BinCode = binCode,
                ItemCode = itemCode,
                LotNo = lotNo,
                Qty = nextQty,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }

        return Snapshot.Copy(updated);
    }, r => $"{r.LocationCode}:{r.BinCode}:{r.ItemCode} {req.Qty:+0.####;-0.####} → {r.Qty:0.####}");

    public IReadOnlyList<BinContent> ListBinContents(
        Caller caller,
        string? locationCode = null,
        string? itemCode = null,
        string? binCode = null) =>
        exec.Read(caller, Permissions.InventoryRead, gl =>
            Snapshot.CopyAll(store.ListBinContents(caller.BookId, locationCode, itemCode, binCode)));

    // ---------- Warehouse Activities (Put-away / Pick / Movement) ----------

    public IReadOnlyList<WarehouseActivity> ListActivities(
        Caller caller,
        string? type = null,
        string? status = null,
        string? locationCode = null) =>
        exec.Read(caller, Permissions.InventoryRead, gl =>
    {
        WmsActivityType? parsedType = string.IsNullOrWhiteSpace(type) ? null : ParseActivityType(type);
        WmsActivityStatus? parsedStatus = string.IsNullOrWhiteSpace(status) ? null : ParseActivityStatus(status);
        return Snapshot.CopyAll(store.ListActivities(caller.BookId, parsedType, parsedStatus, locationCode));
    });

    public WarehouseActivity GetActivity(Caller caller, int activityId) =>
        exec.Read(caller, Permissions.InventoryRead, gl => Snapshot.Copy(store.FindActivityById(caller.BookId, activityId)
            ?? throw new NotFoundDomainException(L.T("Warehouse activity does not exist: #{0}", activityId))));

    public WarehouseActivity CreateActivity(Caller caller, CreateActivityReq req) =>
        exec.Write(caller, Permissions.InventoryWrite, NoPosting, AuditAction.WmsActivityCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.WarehouseActivities);
        var bookId = caller.BookId;

        var actType = ParseActivityType(req.Type);
        var locationCode = NormalizeLocationCode(req.LocationCode, L.T("Warehouse code"));
        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException(L.T("A warehouse activity needs at least one line"));

        WarehouseActivity created;
        lock (_opLock)
        {
            var lines = new List<WarehouseActivityLine>(req.Lines.Count);
            for (var i = 0; i < req.Lines.Count; i++)
            {
                var l = req.Lines[i];
                var itemCode = NormalizeItemCode(l.ItemCode);
                if (l.Qty <= 0m)
                    throw new ArgumentException(L.T("The quantity of line {0} must be greater than 0", i + 1));

                var destCode = NormalizeCode(l.DestBinCode, L.T("Destination bin"));
                var destBin = store.FindBin(bookId, locationCode, destCode)
                    ?? throw new NotFoundDomainException(L.T("Destination bin does not exist: {0}/{1}", locationCode, destCode));
                if (destBin.Blocked)
                    throw new ArgumentException(L.T("Destination bin is blocked: {0}/{1}", locationCode, destCode));

                var srcCode = string.IsNullOrWhiteSpace(l.SourceBinCode)
                    ? ""
                    : NormalizeCode(l.SourceBinCode, L.T("Source bin"));

                if (actType is WmsActivityType.Pick or WmsActivityType.Movement && srcCode == "")
                    throw new ArgumentException(L.T("Line {1} of the {0} activity must give a source bin (SourceBinCode)", actType, i + 1));

                if (srcCode != "")
                {
                    if (srcCode.Equals(destCode, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException(L.T("The source bin and destination bin of line {0} cannot be the same: {1}", i + 1, srcCode));

                    var srcBin = store.FindBin(bookId, locationCode, srcCode)
                        ?? throw new NotFoundDomainException(L.T("Source bin does not exist: {0}/{1}", locationCode, srcCode));
                    if (srcBin.Blocked)
                        throw new ArgumentException(L.T("Source bin is blocked: {0}/{1}", locationCode, srcCode));
                }

                lines.Add(new WarehouseActivityLine
                {
                    LineNo = i + 1,
                    ItemCode = itemCode,
                    LotNo = NormalizeLot(l.LotNo),
                    SourceBinCode = srcCode,
                    DestBinCode = destCode,
                    Qty = l.Qty
                });
            }

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextActivityNo(bookId, actType)
                : NormalizeCode(req.No, L.T("Warehouse activity no."));

            if (store.FindActivityByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("The warehouse activity no. already exists: {0}", no));

            created = store.AddActivity(new WarehouseActivity
            {
                BookId = bookId,
                No = no,
                Type = actType,
                LocationCode = locationCode,
                Status = WmsActivityStatus.Open,
                SourceDocNo = req.SourceDocNo?.Trim() ?? "",
                CreatedAtUtc = DateTime.UtcNow,
                Lines = lines
            });
        }

        return Snapshot.Copy(created);
    }, r => r.No);

    /// Atomically registers a warehouse activity, validating every bin (exists, not blocked, capacity)
    /// and sufficient source bin balance for Pick/Movement before committing any balance mutation.
    public WarehouseActivity RegisterActivity(Caller caller, int activityId) =>
        exec.Write(caller, Permissions.InventoryWrite, NoPosting, AuditAction.WmsActivityRegistered, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.WarehouseActivities);
        var bookId = caller.BookId;

        WarehouseActivity registered;
        lock (_opLock)
        {
            var activity = store.FindActivityById(bookId, activityId)
                ?? throw new NotFoundDomainException(L.T("Warehouse activity does not exist: #{0}", activityId));

            if (activity.Status != WmsActivityStatus.Open)
                throw new ConflictDomainException(L.T("Warehouse activity {0} has status {1}; it cannot be registered", activity.No, activity.Status));
            if (activity.Lines.Count == 0)
                throw new ArgumentException(L.T("Warehouse activity {0} has no lines", activity.No));

            var loc = activity.LocationCode;
            var stagedBalances = new Dictionary<(string Bin, string Item, string Lot), (string? DisplayLot, decimal Qty)>();
            var stagedBinTotals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            decimal GetStagedBalance(string binCode, string itemCode, string? lotNo)
            {
                var lotKey = LotKey(lotNo);
                var k = (binCode, itemCode, lotKey);
                if (stagedBalances.TryGetValue(k, out var slot)) return slot.Qty;
                var current = store.FindBinContent(bookId, loc, binCode, itemCode, lotNo)?.Qty ?? 0m;
                stagedBalances[k] = (lotNo, current);
                return current;
            }

            void SetStagedBalance(string binCode, string itemCode, string? lotNo, decimal value)
            {
                var k = (binCode, itemCode, LotKey(lotNo));
                stagedBalances[k] = (lotNo, value);
            }

            decimal GetStagedBinTotal(string binCode)
            {
                if (stagedBinTotals.TryGetValue(binCode, out var total)) return total;
                total = store.GetBinTotalQty(bookId, loc, binCode);
                stagedBinTotals[binCode] = total;
                return total;
            }

            // Phase 1: Validate all lines & compute staged balances atomically (zero mutations on failure).
            foreach (var line in activity.Lines)
            {
                if (line.Qty <= 0m)
                    throw new ArgumentException(L.T("The quantity of line {0} must be greater than 0", line.LineNo));

                var destBin = store.FindBin(bookId, loc, line.DestBinCode)
                    ?? throw new NotFoundDomainException(L.T("Destination bin does not exist: {0}/{1}", loc, line.DestBinCode));
                if (destBin.Blocked)
                    throw new ArgumentException(L.T("Destination bin is blocked: {0}/{1}", loc, line.DestBinCode));

                var hasSource = !string.IsNullOrWhiteSpace(line.SourceBinCode);
                if (activity.Type is WmsActivityType.Pick or WmsActivityType.Movement && !hasSource)
                    throw new ArgumentException(L.T("Line {1} of the {0} activity has no source bin", activity.Type, line.LineNo));

                if (hasSource)
                {
                    if (line.SourceBinCode.Equals(line.DestBinCode, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException(L.T("The source bin and destination bin of line {0} cannot be the same: {1}", line.LineNo, line.SourceBinCode));

                    var srcBin = store.FindBin(bookId, loc, line.SourceBinCode)
                        ?? throw new NotFoundDomainException(L.T("Source bin does not exist: {0}/{1}", loc, line.SourceBinCode));
                    if (srcBin.Blocked)
                        throw new ArgumentException(L.T("Source bin is blocked: {0}/{1}", loc, line.SourceBinCode));

                    var srcQty = GetStagedBalance(srcBin.Code, line.ItemCode, line.LotNo);
                    if (activity.Type is WmsActivityType.Pick or WmsActivityType.Movement)
                    {
                        if (srcQty < line.Qty)
                            throw new ArgumentException(
                                L.T("Source bin {0}/{1} has not enough stock of item {2}: available {3:0.####}, needed {4:0.####}", loc, srcBin.Code, line.ItemCode, srcQty, line.Qty));

                        SetStagedBalance(srcBin.Code, line.ItemCode, line.LotNo, srcQty - line.Qty);
                        stagedBinTotals[srcBin.Code] = GetStagedBinTotal(srcBin.Code) - line.Qty;
                    }
                    else if (srcQty > 0m)
                    {
                        // PutAway: move available qty out of receiving/source bin into destination storage bin.
                        var take = Math.Min(srcQty, line.Qty);
                        SetStagedBalance(srcBin.Code, line.ItemCode, line.LotNo, srcQty - take);
                        stagedBinTotals[srcBin.Code] = GetStagedBinTotal(srcBin.Code) - take;
                    }
                }

                var destTotal = GetStagedBinTotal(destBin.Code);
                if (destBin.CapacityQty > 0m && destTotal + line.Qty > destBin.CapacityQty)
                    throw new ArgumentException(
                        L.T("Destination bin {0}/{1} exceeds its capacity: current {2:0.####} + {3:0.####} > {4:0.####}", loc, destBin.Code, destTotal, line.Qty, destBin.CapacityQty));

                var destQty = GetStagedBalance(destBin.Code, line.ItemCode, line.LotNo);
                SetStagedBalance(destBin.Code, line.ItemCode, line.LotNo, destQty + line.Qty);
                stagedBinTotals[destBin.Code] = destTotal + line.Qty;
            }

            // Phase 2: Commit staged bin balances and mark activity Registered.
            var now = DateTime.UtcNow;
            foreach (var ((binCode, itemCode, _), (displayLot, qty)) in stagedBalances)
            {
                store.UpsertBinContent(new BinContent
                {
                    BookId = bookId,
                    LocationCode = loc,
                    BinCode = binCode,
                    ItemCode = itemCode,
                    LotNo = displayLot,
                    Qty = qty,
                    UpdatedAtUtc = now
                });
            }

            activity.Status = WmsActivityStatus.Registered;
            activity.RegisteredAtUtc = now;
            registered = store.UpdateActivity(activity);
        }

        return Snapshot.Copy(registered);
    }, r => r.No);

    // ---------- Two-Step Transfer Orders with In-Transit Location ----------

    public IReadOnlyList<TransferOrder> ListTransferOrders(Caller caller, string? status = null) =>
        exec.Read(caller, Permissions.InventoryRead, gl =>
    {
        TransferOrderStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseTransferStatus(status);
        return Snapshot.CopyAll(store.ListTransferOrders(caller.BookId, parsed));
    });

    public TransferOrder GetTransferOrder(Caller caller, int orderId) =>
        exec.Read(caller, Permissions.InventoryRead, gl => Snapshot.Copy(store.FindTransferOrderById(caller.BookId, orderId)
            ?? throw new NotFoundDomainException(L.T("Transfer order does not exist: #{0}", orderId))));

    public TransferOrder CreateTransferOrder(Caller caller, CreateTransferOrderReq req) =>
        exec.Write(caller, Permissions.InventoryWrite, NoPosting, AuditAction.WmsTransferCreated, gl =>
    {
        var bookId = caller.BookId;
        var fromLoc = NormalizeLocationCode(req.FromLocationCode, L.T("Transfer-from warehouse"));
        var toLoc = NormalizeLocationCode(req.ToLocationCode, L.T("Transfer-to warehouse"));
        var inTransitLoc = string.IsNullOrWhiteSpace(req.InTransitLocationCode)
            ? DefaultInTransitLocationCode
            : NormalizeLocationCode(req.InTransitLocationCode, L.T("In-transit warehouse"));

        if (fromLoc.Equals(toLoc, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(L.T("The transfer-from and transfer-to warehouses cannot be the same: {0}", fromLoc));
        if (fromLoc.Equals(inTransitLoc, StringComparison.OrdinalIgnoreCase) ||
            toLoc.Equals(inTransitLoc, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(L.T("The in-transit warehouse ({0}) must differ from the transfer-from and transfer-to warehouses", inTransitLoc));

        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException(L.T("A transfer order needs at least one item line"));

        var defaultDate = DefaultPostingDate(gl, bookId);

        var shipmentDate = (req.ShipmentDate ?? defaultDate).Date;
        var receiptDate = (req.ReceiptDate ?? shipmentDate).Date;
        if (receiptDate < shipmentDate)
            throw new ArgumentException(L.T("The expected receipt date ({0:yyyy-MM-dd}) cannot be earlier than the shipment date ({1:yyyy-MM-dd})", receiptDate, shipmentDate));

        var lines = new List<TransferOrderLine>(req.Lines.Count);
        for (var i = 0; i < req.Lines.Count; i++)
        {
            var l = req.Lines[i];
            var itemCode = NormalizeItemCode(l.ItemCode);
            if (l.Qty <= 0m)
                throw new ArgumentException(L.T("The quantity of transfer order line {0} must be greater than 0", i + 1));

            lines.Add(new TransferOrderLine
            {
                LineNo = i + 1,
                ItemCode = itemCode,
                Qty = l.Qty,
                QtyShipped = 0m,
                QtyReceived = 0m
            });
        }

        TransferOrder created;
        lock (_opLock)
        {
            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextTransferOrderNo(bookId)
                : NormalizeCode(req.No, L.T("Transfer order no."));

            if (store.FindTransferOrderByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("The transfer order no. already exists: {0}", no));

            created = store.AddTransferOrder(new TransferOrder
            {
                BookId = bookId,
                No = no,
                FromLocationCode = fromLoc,
                InTransitLocationCode = inTransitLoc,
                ToLocationCode = toLoc,
                ShipmentDate = shipmentDate,
                ReceiptDate = receiptDate,
                Status = TransferOrderStatus.Open,
                Memo = req.Memo?.Trim() ?? "",
                CreatedAtUtc = DateTime.UtcNow,
                Lines = lines
            });
        }

        return Snapshot.Copy(created);
    }, r => r.No);

    /// Step 1 of two-step transfer: ships stock from FromLocation into InTransitLocation,
    /// updates QtyShipped, and posts a G/L transfer out on GlBook when both locations & setups match.
    public TransferOrder ShipTransferOrder(Caller caller, int orderId, ShipTransferOrderReq? req = null) =>
        exec.Write(caller, Permissions.InventoryWrite, WmsPosting, AuditAction.WmsTransferShipped, gl =>
    {
        if (!string.IsNullOrWhiteSpace(req?.FromBinCode)) gl.M.RequireModuleFeature(ModuleFeature.Bins, L.T("A transfer cannot specify a bin"));
        var bookId = caller.BookId;

        TransferOrder saved;
        string? postedGlDocNo = null;
        lock (_opLock)
        {
            var order = store.FindTransferOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Transfer order does not exist: #{0}", orderId));

            if (order.Status is TransferOrderStatus.Received or TransferOrderStatus.Cancelled)
                throw new ConflictDomainException(L.T("Transfer order {0} has status {1}; it cannot be shipped", order.No, order.Status));

            var overrides = BuildQtyOverrides(order, req?.Lines);
            var shipPlan = new List<(TransferOrderLine Line, decimal Qty)>();
            foreach (var line in order.Lines)
            {
                var qty = overrides != null
                    ? overrides.GetValueOrDefault(line.LineNo, 0m)
                    : line.OutstandingQty;
                if (qty < 0m)
                    throw new ArgumentException(L.T("The ship quantity of transfer order line {0} cannot be negative", line.LineNo));
                if (qty == 0m) continue;
                if (qty > line.OutstandingQty)
                    throw new ArgumentException(
                        L.T("The ship quantity {1:0.####} of transfer order line {0} exceeds the quantity not yet shipped {2:0.####}", line.LineNo, qty, line.OutstandingQty));
                shipPlan.Add((line, qty));
            }

            if (shipPlan.Count == 0)
                throw new ArgumentException(L.T("Transfer order {0} has no remaining quantity to ship", order.No));

            // Validate explicit source bin if provided before mutating anything.
            string? explicitFromBin = null;
            if (!string.IsNullOrWhiteSpace(req?.FromBinCode))
            {
                explicitFromBin = NormalizeCode(req.FromBinCode, L.T("Shipping source bin"));
                var srcBin = store.FindBin(bookId, order.FromLocationCode, explicitFromBin)
                    ?? throw new NotFoundDomainException(L.T("Transfer-from bin does not exist: {0}/{1}", order.FromLocationCode, explicitFromBin));
                if (srcBin.Blocked)
                    throw new ArgumentException(L.T("Transfer-from bin is blocked: {0}/{1}", order.FromLocationCode, explicitFromBin));

                foreach (var (line, qty) in shipPlan)
                {
                    var avail = store.ListBinContents(bookId, order.FromLocationCode, line.ItemCode, explicitFromBin)
                        .Sum(c => c.Qty);
                    if (avail < qty)
                        throw new ArgumentException(
                            L.T("Transfer-from bin {0}/{1} has not enough stock of item {2}: available {3:0.####}, needed {4:0.####}", order.FromLocationCode, explicitFromBin, line.ItemCode, avail, qty));
                }
            }

            // Attempt G/L transfer FromLocation -> InTransitLocation if both exist in GlBook with valid setups.
            var shipDate = (req?.PostingDate ?? order.ShipmentDate).Date;
            {
                var fromGlLoc = FindGlLocation(gl, order.FromLocationCode);
                var transitGlLoc = FindGlLocation(gl, order.InTransitLocationCode);
                if (fromGlLoc != null && transitGlLoc != null && fromGlLoc.Id != transitGlLoc.Id)
                {
                    var doc = TryPostGlTransfer(gl, fromGlLoc, transitGlLoc, shipDate, shipPlan, L.T("Transfer shipment {0}", order.No), req?.Memo);
                    if (doc != null)
                        postedGlDocNo = doc.No;
                }
            }

            // Move WMS bin contents: FromLocation -> InTransitLocation.
            var transitBin = ResolveTransitBinCode(bookId, order.InTransitLocationCode);
            var now = DateTime.UtcNow;
            foreach (var (line, qty) in shipPlan)
            {
                DeductFromLocationBins(bookId, order.FromLocationCode, line.ItemCode, qty, explicitFromBin, now);
                AddToBinContent(bookId, order.InTransitLocationCode, transitBin, line.ItemCode, null, qty, now);

                line.QtyShipped += qty;
                if (postedGlDocNo != null)
                    line.ShippedDocNo = postedGlDocNo;
            }

            order.ShipmentDate = shipDate;
            order.Status = RecomputeTransferStatus(order);
            saved = store.UpdateTransferOrder(order);
        }

        return (Order: Snapshot.Copy(saved), Doc: postedGlDocNo);
    }, r => r.Doc == null ? r.Order.No : $"{r.Order.No} → {r.Doc}").Order;

    /// Step 2 of two-step transfer: receives in-transit stock into ToLocation,
    /// posts real inventory transfer on GlBook via GlOps.Post when locations & items match, and updates status.
    public TransferOrder ReceiveTransferOrder(Caller caller, int orderId, ReceiveTransferOrderReq? req = null) =>
        exec.Write(caller, Permissions.InventoryWrite, WmsPosting, AuditAction.WmsTransferReceived, gl =>
    {
        if (!string.IsNullOrWhiteSpace(req?.ToBinCode)) gl.M.RequireModuleFeature(ModuleFeature.Bins, L.T("A transfer cannot specify a bin"));
        var bookId = caller.BookId;

        TransferOrder saved;
        string? postedGlDocNo = null;
        lock (_opLock)
        {
            var order = store.FindTransferOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Transfer order does not exist: #{0}", orderId));

            if (order.Status is not (TransferOrderStatus.Shipped or TransferOrderStatus.PartiallyReceived))
                throw new ConflictDomainException(L.T("Transfer order {0} has status {1}; it must be shipped before it can be received", order.No, order.Status));

            var overrides = BuildQtyOverrides(order, req?.Lines);
            var recvPlan = new List<(TransferOrderLine Line, decimal Qty)>();
            foreach (var line in order.Lines)
            {
                var qty = overrides != null
                    ? overrides.GetValueOrDefault(line.LineNo, 0m)
                    : line.QtyInTransit;
                if (qty < 0m)
                    throw new ArgumentException(L.T("The receive quantity of transfer order line {0} cannot be negative", line.LineNo));
                if (qty == 0m) continue;
                if (qty > line.QtyInTransit)
                    throw new ArgumentException(
                        L.T("The receive quantity {1:0.####} of transfer order line {0} exceeds the in-transit quantity {2:0.####}", line.LineNo, qty, line.QtyInTransit));
                recvPlan.Add((line, qty));
            }

            if (recvPlan.Count == 0)
                throw new ArgumentException(L.T("Transfer order {0} has no in-transit quantity to receive", order.No));

            // Validate destination bin (explicit or auto-resolved).
            var destBinCode = ResolveReceiveBinCode(bookId, order.ToLocationCode, req?.ToBinCode, recvPlan.Sum(p => p.Qty));

            // Post real inventory transfer on GlBook via GlOps.Post when applicable.
            var recvDate = (req?.PostingDate ?? order.ReceiptDate).Date;
            {
                var fromGlLoc = FindGlLocation(gl, order.FromLocationCode);
                var transitGlLoc = FindGlLocation(gl, order.InTransitLocationCode);
                var toGlLoc = FindGlLocation(gl, order.ToLocationCode);

                // If step 1 already posted From -> InTransit in GlBook, post InTransit -> To now;
                // otherwise post the direct From -> To inventory transfer upon receipt.
                var step1PostedToTransit = transitGlLoc != null && recvPlan.Any(p => !string.IsNullOrWhiteSpace(p.Line.ShippedDocNo));
                var glSourceLoc = step1PostedToTransit ? transitGlLoc : fromGlLoc;

                if (glSourceLoc != null && toGlLoc != null && glSourceLoc.Id != toGlLoc.Id)
                {
                    var doc = TryPostGlTransfer(gl, glSourceLoc, toGlLoc, recvDate, recvPlan, L.T("Transfer receipt {0}", order.No), req?.Memo);
                    if (doc != null)
                        postedGlDocNo = doc.No;
                }
            }

            // Move WMS bin contents: InTransitLocation -> ToLocation.
            var now = DateTime.UtcNow;
            foreach (var (line, qty) in recvPlan)
            {
                DeductFromLocationBins(bookId, order.InTransitLocationCode, line.ItemCode, qty, null, now);
                AddToBinContent(bookId, order.ToLocationCode, destBinCode, line.ItemCode, null, qty, now);

                line.QtyReceived += qty;
                if (postedGlDocNo != null)
                    line.ReceivedDocNo = postedGlDocNo;
            }

            order.ReceiptDate = recvDate;
            order.Status = RecomputeTransferStatus(order);
            saved = store.UpdateTransferOrder(order);
        }

        return (Order: Snapshot.Copy(saved), Doc: postedGlDocNo);
    }, r => r.Doc == null ? r.Order.No : $"{r.Order.No} → {r.Doc}").Order;

    // ---------- Inventory Revaluation (Preview & G/L Posting) ----------

    public IReadOnlyList<InventoryRevaluation> ListRevaluations(Caller caller, string? itemCode = null) =>
        exec.Read(caller, Permissions.InventoryRead, gl =>
    {
        string? resolvedItemCode = itemCode;
        if (!string.IsNullOrWhiteSpace(itemCode))
            resolvedItemCode = FindGlItem(gl, itemCode)?.No ?? itemCode;
        return Snapshot.CopyAll(store.ListRevaluations(caller.BookId, resolvedItemCode));
    });

    public RevaluationPreview PreviewRevaluation(Caller caller, PreviewRevalReq req) =>
        exec.Read(caller, Permissions.InventoryRead, gl => Snapshot.Copy(PreviewRevaluation(
            gl,
            caller.BookId,
            req.ItemCode,
            req.NewUnitCost,
            req.InventoryAccountCode,
            req.VarianceAccountCode,
            req.LocationCode,
            req.ApplyToIleNo,
            req.UpdateStandardCost,
            req.PostingDate)));

    /// Previews inventory revaluation via GlBook.PreviewRevaluation (live open inbound layers & subledger values).
    RevaluationPreview PreviewRevaluation(
        GlBook gl,
        int bookId,
        string itemCode,
        decimal newUnitCost,
        string? inventoryAccountCode,
        string? varianceAccountCode,
        string? locationCode,
        int? applyToIleNo,
        bool updateStandardCost,
        DateTime? postingDate)
    {
        if (newUnitCost < 0m)
            throw new ValidationDomainException(L.T("The new unit cost (NewUnitCost) cannot be negative"));

        {
            var normItem = AccessControlService.NormalizeRequired(itemCode, L.T("Item number"));
            var item = FindGlItem(gl, normItem)
                ?? throw new NotFoundDomainException(L.T("Item does not exist: {0}", normItem));

            var asOfDate = ResolveRevalDate(gl, bookId, item.Id, postingDate, requireInRange: false);
            var domainPreview = gl.PreviewRevaluation(new InventoryRevalReq(
                string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No,
                newUnitCost,
                asOfDate,
                Location: string.IsNullOrWhiteSpace(locationCode) ? null : locationCode.Trim(),
                ApplyToIleNo: applyToIleNo,
                VarianceAccountCode: string.IsNullOrWhiteSpace(varianceAccountCode) ? null : varianceAccountCode.Trim(),
                UpdateStandardCost: updateStandardCost));

            var invAcc = ResolveDisplayInventoryAccount(gl, item, domainPreview, inventoryAccountCode);
            return new RevaluationPreview(
                domainPreview.ItemNo,
                domainPreview.ItemName,
                domainPreview.QtyOnHand,
                domainPreview.OldUnitCost,
                domainPreview.OldValue,
                domainPreview.NewUnitCost,
                domainPreview.NewValue,
                domainPreview.RevalAmount,
                invAcc,
                domainPreview.VarianceAccountCode,
                domainPreview.Layers);
        }
    }

    /// Posts a domain-native inventory revaluation via GlBook.PostRevaluation (writes Revaluation ValueEntry records
    /// directly into gl.Values and posts balanced Inventory / Variance G/L entries), then saves the audit record.
    public InventoryRevaluation PostRevaluation(Caller caller, PostRevalReq req) =>
        exec.Write(caller, Permissions.InventoryCost, WmsPosting, AuditAction.WmsRevaluationPosted, gl =>
    {
        var bookId = caller.BookId;
        if (req.NewUnitCost < 0m)
            throw new ValidationDomainException(L.T("The new unit cost (NewUnitCost) cannot be negative"));

        InventoryRevaluation created;
        lock (_opLock)
        {
            {
                var normItem = AccessControlService.NormalizeRequired(req.ItemCode, L.T("Item number"));
                var item = FindGlItem(gl, normItem)
                    ?? throw new NotFoundDomainException(L.T("Item does not exist: {0}", normItem));

                var postingDate = ResolveRevalDate(gl, bookId, item.Id, req.PostingDate, requireInRange: true);
                var reason = req.Reason?.Trim() ?? "";

                var result = gl.PostRevaluation(new InventoryRevalReq(
                    string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No,
                    req.NewUnitCost,
                    postingDate,
                    Location: string.IsNullOrWhiteSpace(req.LocationCode) ? null : req.LocationCode.Trim(),
                    ApplyToIleNo: req.ApplyToIleNo,
                    Reason: string.IsNullOrWhiteSpace(reason) ? null : reason,
                    VarianceAccountCode: string.IsNullOrWhiteSpace(req.VarianceAccountCode) ? null : req.VarianceAccountCode.Trim(),
                    Dept: req.Dept,
                    Project: req.Project,
                    UpdateStandardCost: req.UpdateStandardCost));

                var preview = result.Preview;
                created = store.AddRevaluation(new InventoryRevaluation
                {
                    BookId = bookId,
                    PostingDate = postingDate,
                    ItemCode = preview.ItemNo,
                    QtyOnHand = preview.QtyOnHand,
                    OldUnitCost = preview.OldUnitCost,
                    NewUnitCost = preview.NewUnitCost,
                    RevalAmount = preview.RevalAmount,
                    GlDocNo = result.DocNo,
                    Reason = reason,
                    CreatedByUserId = caller.UserId,
                    CreatedAtUtc = DateTime.UtcNow
                });
            }
        }

        return Snapshot.Copy(created);
    }, r => $"{r.ItemCode} → {r.GlDocNo}");

    // ---------- Internal Helpers ----------

    DateTime ResolveRevalDate(GlBook gl, int bookId, int itemId, DateTime? requestedDate, bool requireInRange)
    {
        if (requestedDate is DateTime d)
            return d.Date;

        var defaultDate = DefaultPostingDate(gl, bookId);
        var latestIle = gl.Iles.OfItem(itemId)
            .Where(e => (!requireInRange || gl.InRange(e.Date)))
            .Select(e => e.Date.Date)
            .DefaultIfEmpty(defaultDate)
            .Max();
        return latestIle > defaultDate ? latestIle : defaultDate;
    }

    static string ResolveDisplayInventoryAccount(GlBook gl, Item item, InventoryRevalPreview preview, string? requested)
    {
        if (preview.Layers.Count > 0)
        {
            var top = preview.Layers
                .OrderByDescending(l => Math.Abs(l.RevalDelta))
                .ThenByDescending(l => l.RemainingQty)
                .First();
            if (!string.IsNullOrWhiteSpace(top.InventoryAccountCode))
                return top.InventoryAccountCode;
        }
        if (!string.IsNullOrWhiteSpace(requested))
            return requested.Trim();
        var setup = gl.M.InventorySetups.FirstOrDefault(s => s.InvGroup == item.InvGroup && s.InventoryAccountId != 0);
        if (setup != null && gl.M.Code(setup.InventoryAccountId) is { } setupCode)
            return setupCode;
        return "";
    }

    static GlDoc? TryPostGlTransfer(
        GlBook gl,
        Location fromLoc,
        Location toLoc,
        DateTime postingDate,
        List<(TransferOrderLine Line, decimal Qty)> plan,
        string origin,
        string? memo)
    {
        if (!gl.InRange(postingDate)) return null;

        var glLines = new List<LineReq>(plan.Count);
        foreach (var (line, qty) in plan)
        {
            var item = FindGlItem(gl, line.ItemCode);
            if (item == null || item.Type != ItemType.Inventory || item.Blocked || item.Tracking == TrackingCode.Serial)
                return null;
            if (!HasInventorySetup(gl.M, fromLoc.Id, item) || !HasInventorySetup(gl.M, toLoc.Id, item))
                return null;

            glLines.Add(new LineReq(
                item.Name,
                qty,
                0m,
                null,
                null,
                0m,
                0m,
                string.IsNullOrWhiteSpace(memo) ? origin : memo.Trim()));
        }

        if (glLines.Count == 0) return null;

        var doc = GlOps.Post(gl, new DocReq("transfer", postingDate, null, fromLoc.Name, toLoc.Name, glLines));
        doc.Origin = origin;
        return doc;
    }

    void DeductFromLocationBins(
        int bookId,
        string locationCode,
        string itemCode,
        decimal qty,
        string? explicitBinCode,
        DateTime now)
    {
        var remaining = qty;
        var contents = store.ListBinContents(bookId, locationCode, itemCode, explicitBinCode)
            .Where(c => c.Qty > 0m)
            .OrderBy(c => c.BinCode, StringComparer.Ordinal)
            .ThenBy(c => c.LotNo ?? "", StringComparer.Ordinal)
            .ToList();

        foreach (var c in contents)
        {
            if (remaining <= 0m) break;
            var bin = store.FindBin(bookId, locationCode, c.BinCode);
            if (bin is { Blocked: true }) continue;

            var take = Math.Min(c.Qty, remaining);
            store.UpsertBinContent(new BinContent
            {
                BookId = bookId,
                LocationCode = locationCode,
                BinCode = c.BinCode,
                ItemCode = itemCode,
                LotNo = c.LotNo,
                Qty = c.Qty - take,
                UpdatedAtUtc = now
            });
            remaining -= take;
        }
    }

    void AddToBinContent(
        int bookId,
        string locationCode,
        string binCode,
        string itemCode,
        string? lotNo,
        decimal qty,
        DateTime now)
    {
        var existing = store.FindBinContent(bookId, locationCode, binCode, itemCode, lotNo);
        store.UpsertBinContent(new BinContent
        {
            BookId = bookId,
            LocationCode = locationCode,
            BinCode = binCode,
            ItemCode = itemCode,
            LotNo = lotNo,
            Qty = (existing?.Qty ?? 0m) + qty,
            UpdatedAtUtc = now
        });
    }

    string ResolveTransitBinCode(int bookId, string inTransitLocationCode)
    {
        var bins = store.ListBins(bookId, inTransitLocationCode).Where(b => !b.Blocked).ToList();
        var staging = bins.FirstOrDefault(b => b.ZoneType == BinZoneType.Staging) ?? bins.FirstOrDefault();
        return staging?.Code ?? DefaultTransitBinCode;
    }

    string ResolveReceiveBinCode(int bookId, string toLocationCode, string? requestedBinCode, decimal addQty)
    {
        if (!string.IsNullOrWhiteSpace(requestedBinCode))
        {
            var code = NormalizeCode(requestedBinCode, L.T("Receiving destination bin"));
            var bin = store.FindBin(bookId, toLocationCode, code)
                ?? throw new NotFoundDomainException(L.T("Receiving destination bin does not exist: {0}/{1}", toLocationCode, code));
            if (bin.Blocked)
                throw new ArgumentException(L.T("Receiving destination bin is blocked: {0}/{1}", toLocationCode, code));
            if (bin.CapacityQty > 0m)
            {
                var cur = store.GetBinTotalQty(bookId, toLocationCode, code);
                if (cur + addQty > bin.CapacityQty)
                    throw new ArgumentException(L.T("Receiving destination bin {0}/{1} exceeds its capacity", toLocationCode, code));
            }
            return bin.Code;
        }

        var bins = store.ListBins(bookId, toLocationCode).Where(b => !b.Blocked).ToList();
        var preferred = bins.FirstOrDefault(b => b.ZoneType == BinZoneType.Receiving)
            ?? bins.FirstOrDefault(b => b.ZoneType == BinZoneType.Storage)
            ?? bins.FirstOrDefault();

        if (preferred != null)
        {
            if (preferred.CapacityQty > 0m)
            {
                var cur = store.GetBinTotalQty(bookId, toLocationCode, preferred.Code);
                if (cur + addQty > preferred.CapacityQty)
                    throw new ArgumentException(L.T("The default receiving bin {0}/{1} exceeds its capacity; give ToBinCode explicitly", toLocationCode, preferred.Code));
            }
            return preferred.Code;
        }

        return DefaultReceiveBinCode;
    }

    static Dictionary<int, decimal>? BuildQtyOverrides(TransferOrder order, List<TransferLineQtyReq>? lines)
    {
        if (lines == null || lines.Count == 0) return null;
        var map = new Dictionary<int, decimal>();
        foreach (var l in lines)
        {
            if (!order.Lines.Any(x => x.LineNo == l.LineNo))
                throw new ArgumentException(L.T("Transfer order {0} has no line {1}", order.No, l.LineNo));
            map[l.LineNo] = map.GetValueOrDefault(l.LineNo) + l.Qty;
        }
        return map;
    }

    static TransferOrderStatus RecomputeTransferStatus(TransferOrder order)
    {
        if (order.Status == TransferOrderStatus.Cancelled)
            return TransferOrderStatus.Cancelled;
        if (order.Lines.All(l => l.QtyReceived >= l.Qty))
            return TransferOrderStatus.Received;
        if (order.Lines.Any(l => l.QtyReceived > 0m))
            return TransferOrderStatus.PartiallyReceived;
        if (order.Lines.Any(l => l.QtyShipped > 0m))
            return TransferOrderStatus.Shipped;
        return TransferOrderStatus.Open;
    }

    string GenerateNextActivityNo(int bookId, WmsActivityType type)
    {
        var prefix = type switch
        {
            WmsActivityType.PutAway => "PA",
            WmsActivityType.Pick => "PK",
            WmsActivityType.Movement => "MV",
            _ => "WA"
        };
        var existing = store.ListActivities(bookId, type: type).Count;
        for (var i = existing + 1; i < existing + 10000; i++)
        {
            var candidate = $"{prefix}-{i:0000}";
            if (store.FindActivityByNo(bookId, candidate) == null)
                return candidate;
        }
        return $"{prefix}-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    string GenerateNextTransferOrderNo(int bookId)
    {
        var existing = store.ListTransferOrders(bookId).Count;
        for (var i = existing + 1; i < existing + 10000; i++)
        {
            var candidate = $"TO-{i:0000}";
            if (store.FindTransferOrderByNo(bookId, candidate) == null)
                return candidate;
        }
        return $"TO-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    // ---------- G/L Lookup & Account Helpers ----------

    DateTime DefaultPostingDate(GlBook gl, int bookId)
    {
        var today = exec.TodayInBook(bookId);
        return gl.InRange(today) ? today : gl.AllowTo.Date;
    }

    static Location? FindGlLocation(GlBook gl, string codeOrName)
    {
        var key = codeOrName.Trim();
        return gl.M.Locations.FirstOrDefault(l =>
            l.Code.Equals(key, StringComparison.OrdinalIgnoreCase) ||
            l.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    static Item? FindGlItem(GlBook gl, string codeOrName)
    {
        var key = codeOrName.Trim();
        return gl.M.Items.ScanAll().FirstOrDefault(i =>
            i.No.Equals(key, StringComparison.OrdinalIgnoreCase) ||
            i.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    static bool HasInventorySetup(BcMaster m, int locationId, Item item)
    {
        var loc = m.LocName(locationId);
        return m.InventorySetups.Any(x =>
            (x.LocationId != 0 ? x.LocationId == locationId : x.Location == loc) &&
            x.InvGroup == item.InvGroup &&
            x.InventoryAccountId != 0);
    }

    // ---------- Parsing & Normalization ----------

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 48)
            throw new ArgumentException(L.T("{0} cannot be longer than 48 characters", label));
        return code;
    }

    static string NormalizeLocationCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 64)
            throw new ArgumentException(L.T("{0} cannot be longer than 64 characters", label));
        return code;
    }

    static string NormalizeItemCode(string? raw)
    {
        var code = AccessControlService.NormalizeRequired(raw, L.T("Item number")).ToUpperInvariant();
        if (code.Length > 64)
            throw new ArgumentException(L.T("The item code cannot be longer than 64 characters"));
        return code;
    }

    static string? NormalizeLot(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

    static string LotKey(string? lot) =>
        string.IsNullOrWhiteSpace(lot) ? "" : lot.Trim().ToUpperInvariant();

    static BinZoneType ParseZoneType(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "receiving" or "recv" or "Receiving zone" => BinZoneType.Receiving,
        "storage" or "bulk" or "Storage zone" => BinZoneType.Storage,
        "picking" or "pick" or "Picking zone" => BinZoneType.Picking,
        "shipping" or "ship" or "Shipping zone" => BinZoneType.Shipping,
        "staging" or "stage" or "Staging zone" => BinZoneType.Staging,
        "qualityhold" or "quality_hold" or "quality-hold" or "qc" or "Quality inspection zone" => BinZoneType.QualityHold,
        _ => throw new ArgumentException(L.T("Unsupported zone type: {0} (available: Receiving / Storage / Picking / Shipping / Staging / QualityHold)", raw))
    };

    static WmsActivityType ParseActivityType(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "putaway" or "put_away" or "put-away" or "Put-away" => WmsActivityType.PutAway,
        "pick" or "Pick" => WmsActivityType.Pick,
        "movement" or "move" or "Bin movement" => WmsActivityType.Movement,
        _ => throw new ArgumentException(L.T("Unsupported warehouse activity type: {0} (available: PutAway / Pick / Movement)", raw))
    };

    static WmsActivityStatus ParseActivityStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "open" or "Opened" => WmsActivityStatus.Open,
        "registered" or "Registered" => WmsActivityStatus.Registered,
        "cancelled" or "canceled" or "Cancelled" => WmsActivityStatus.Cancelled,
        _ => throw new ArgumentException(L.T("Unsupported activity status: {0} (available: Open / Registered / Cancelled)", raw))
    };

    static TransferOrderStatus ParseTransferStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "open" or "Opened" => TransferOrderStatus.Open,
        "shipped" or "Shipped" => TransferOrderStatus.Shipped,
        "partiallyreceived" or "partially_received" or "partially-received" or "Partially received" => TransferOrderStatus.PartiallyReceived,
        "received" or "Received" => TransferOrderStatus.Received,
        "cancelled" or "canceled" or "Cancelled" => TransferOrderStatus.Cancelled,
        _ => throw new ArgumentException(L.T("Unsupported transfer order status: {0} (available: Open / Shipped / PartiallyReceived / Received / Cancelled)", raw))
    };

    /// What this service holds that still uses a module feature: bins, open warehouse activities.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.Bins => FeatureSwitches.Few(store.ListBins(bookId).Select(b => L.T("Bin {0}/{1}", b.LocationCode, b.Code))),
        ModuleFeature.WarehouseActivities => FeatureSwitches.Few(store.ListActivities(bookId)
            .Where(a => a.Status == WmsActivityStatus.Open).Select(a => L.T("Unregistered warehouse activity {0}", a.No))),
        _ => []
    };
}
