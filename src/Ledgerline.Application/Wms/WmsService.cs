using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Wms;
using Ledgerline.Prototypes.GeneralLedger;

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
public sealed class WmsService(
    IWmsStore store,
    MultiBookManager books,
    AccessControlService access,
    IBookClock clock)
{
    public const string DefaultInTransitLocationCode = "IN-TRANSIT";
    const string DefaultTransitBinCode = "IN-TRANSIT";
    const string DefaultReceiveBinCode = "DEFAULT";

    readonly object _opLock = new();

    // ---------- Warehouse Bin CRUD & Bin Contents ----------

    public IReadOnlyList<WarehouseBin> ListBins(
        int bookId,
        string? locationCode = null,
        string? zoneType = null,
        bool? blocked = null)
    {
        EnsureBookExists(bookId);
        IEnumerable<WarehouseBin> q = store.ListBins(bookId, locationCode);
        if (!string.IsNullOrWhiteSpace(zoneType))
        {
            var parsedZone = ParseZoneType(zoneType);
            q = q.Where(b => b.ZoneType == parsedZone);
        }
        if (blocked is bool blk)
            q = q.Where(b => b.Blocked == blk);
        return q.ToList();
    }

    public WarehouseBin GetBin(int bookId, int binId)
    {
        EnsureBookExists(bookId);
        return store.FindBinById(bookId, binId)
            ?? throw new NotFoundDomainException($"库位不存在：#{binId}");
    }

    public WarehouseBin CreateBin(int actorUserId, int bookId, CreateBinReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        EnsureBookExists(bookId);
        books.RequireModuleFeature(bookId, ModuleFeature.Bins);

        var locationCode = NormalizeLocationCode(req.LocationCode, "仓库代码");
        var binCode = NormalizeCode(req.Code, "库位代码");
        var name = string.IsNullOrWhiteSpace(req.Name) ? binCode : req.Name.Trim();
        var zone = string.IsNullOrWhiteSpace(req.ZoneType) ? BinZoneType.Storage : ParseZoneType(req.ZoneType);
        if (req.CapacityQty < 0m)
            throw new ArgumentException("库位容量（CapacityQty）不能为负数");

        WarehouseBin created;
        lock (_opLock)
        {
            if (store.FindBin(bookId, locationCode, binCode) != null)
                throw new ConflictDomainException($"仓库 {locationCode} 下库位编码已存在：{binCode}");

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

        access.Log(actor, bookId, "wms.bin.created", $"{created.LocationCode}:{created.Code}",
            $"创建库位 {created.Code}（{created.Name}，区类型 {created.ZoneType}）", true, ip);
        return created;
    }

    public WarehouseBin UpdateBin(int actorUserId, int bookId, int binId, UpdateBinReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        EnsureBookExists(bookId);

        WarehouseBin saved;
        lock (_opLock)
        {
            var bin = store.FindBinById(bookId, binId)
                ?? throw new NotFoundDomainException($"库位不存在：#{binId}");

            if (req.Name != null) bin.Name = AccessControlService.NormalizeRequired(req.Name, "库位名称");
            if (req.ZoneType != null) bin.ZoneType = ParseZoneType(req.ZoneType);
            if (req.CapacityQty is decimal cap)
            {
                if (cap < 0m) throw new ArgumentException("库位容量（CapacityQty）不能为负数");
                bin.CapacityQty = cap;
            }
            if (req.Blocked is bool blk) bin.Blocked = blk;

            saved = store.UpdateBin(bin);
        }

        access.Log(actor, bookId, "wms.bin.updated", $"{saved.LocationCode}:{saved.Code}",
            $"更新库位 {saved.Code}（冻结={saved.Blocked}，容量={saved.CapacityQty}）", true, ip);
        return saved;
    }

    /// Seeds/receives stock into a bin (positive Qty) or adjusts stock out of a bin (negative Qty).
    public BinContent AdjustBinStock(int actorUserId, int bookId, AdjustBinStockReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        EnsureBookExists(bookId);
        books.RequireModuleFeature(bookId, ModuleFeature.Bins);

        var locationCode = NormalizeLocationCode(req.LocationCode, "仓库代码");
        var binCode = NormalizeCode(req.BinCode, "库位代码");
        var itemCode = NormalizeItemCode(req.ItemCode);
        var lotNo = NormalizeLot(req.LotNo);
        if (req.Qty == 0m)
            throw new ArgumentException("库位库存调整数量（Qty）不能为 0");

        BinContent updated;
        lock (_opLock)
        {
            var bin = store.FindBin(bookId, locationCode, binCode)
                ?? throw new NotFoundDomainException($"仓库 {locationCode} 下库位不存在：{binCode}");
            if (bin.Blocked)
                throw new ArgumentException($"库位 {locationCode}/{binCode} 已冻结，禁止库存变动");

            var existing = store.FindBinContent(bookId, locationCode, binCode, itemCode, lotNo);
            var currentQty = existing?.Qty ?? 0m;
            var nextQty = currentQty + req.Qty;
            if (nextQty < 0m)
                throw new ArgumentException($"库位 {locationCode}/{binCode} 物料 {itemCode} 库存不足：当前 {currentQty:0.####}，调整 {req.Qty:0.####}");

            if (req.Qty > 0m && bin.CapacityQty > 0m)
            {
                var binTotal = store.GetBinTotalQty(bookId, locationCode, binCode);
                if (binTotal + req.Qty > bin.CapacityQty)
                    throw new ArgumentException($"库位 {locationCode}/{binCode} 超出容量上限：当前 {binTotal:0.####} + {req.Qty:0.####} > {bin.CapacityQty:0.####}");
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

        access.Log(actor, bookId, "wms.bin.stock_adjusted", $"{locationCode}:{binCode}:{itemCode}",
            $"库位库存变动 {req.Qty:+0.####;-0.####}，结存 {updated.Qty:0.####}" +
            (string.IsNullOrWhiteSpace(req.Reason) ? "" : $"（{req.Reason.Trim()}）"), true, ip);
        return updated;
    }

    public IReadOnlyList<BinContent> ListBinContents(
        int bookId,
        string? locationCode = null,
        string? itemCode = null,
        string? binCode = null)
    {
        EnsureBookExists(bookId);
        return store.ListBinContents(bookId, locationCode, itemCode, binCode);
    }

    // ---------- Warehouse Activities (Put-away / Pick / Movement) ----------

    public IReadOnlyList<WarehouseActivity> ListActivities(
        int bookId,
        string? type = null,
        string? status = null,
        string? locationCode = null)
    {
        EnsureBookExists(bookId);
        WmsActivityType? parsedType = string.IsNullOrWhiteSpace(type) ? null : ParseActivityType(type);
        WmsActivityStatus? parsedStatus = string.IsNullOrWhiteSpace(status) ? null : ParseActivityStatus(status);
        return store.ListActivities(bookId, parsedType, parsedStatus, locationCode);
    }

    public WarehouseActivity GetActivity(int bookId, int activityId)
    {
        EnsureBookExists(bookId);
        return store.FindActivityById(bookId, activityId)
            ?? throw new NotFoundDomainException($"仓库作业单不存在：#{activityId}");
    }

    public WarehouseActivity CreateActivity(int actorUserId, int bookId, CreateActivityReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        EnsureBookExists(bookId);
        books.RequireModuleFeature(bookId, ModuleFeature.WarehouseActivities);

        var actType = ParseActivityType(req.Type);
        var locationCode = NormalizeLocationCode(req.LocationCode, "仓库代码");
        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException("仓库作业单至少需要一条明细行");

        WarehouseActivity created;
        lock (_opLock)
        {
            var lines = new List<WarehouseActivityLine>(req.Lines.Count);
            for (var i = 0; i < req.Lines.Count; i++)
            {
                var l = req.Lines[i];
                var itemCode = NormalizeItemCode(l.ItemCode);
                if (l.Qty <= 0m)
                    throw new ArgumentException($"第 {i + 1} 行数量必须大于 0");

                var destCode = NormalizeCode(l.DestBinCode, "目标库位");
                var destBin = store.FindBin(bookId, locationCode, destCode)
                    ?? throw new NotFoundDomainException($"目标库位不存在：{locationCode}/{destCode}");
                if (destBin.Blocked)
                    throw new ArgumentException($"目标库位已冻结：{locationCode}/{destCode}");

                var srcCode = string.IsNullOrWhiteSpace(l.SourceBinCode)
                    ? ""
                    : NormalizeCode(l.SourceBinCode, "来源库位");

                if (actType is WmsActivityType.Pick or WmsActivityType.Movement && srcCode == "")
                    throw new ArgumentException($"{actType} 作业第 {i + 1} 行必须指定来源库位（SourceBinCode）");

                if (srcCode != "")
                {
                    if (srcCode.Equals(destCode, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"第 {i + 1} 行来源库位与目标库位不能相同：{srcCode}");

                    var srcBin = store.FindBin(bookId, locationCode, srcCode)
                        ?? throw new NotFoundDomainException($"来源库位不存在：{locationCode}/{srcCode}");
                    if (srcBin.Blocked)
                        throw new ArgumentException($"来源库位已冻结：{locationCode}/{srcCode}");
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
                : NormalizeCode(req.No, "仓库作业单号");

            if (store.FindActivityByNo(bookId, no) != null)
                throw new ConflictDomainException($"仓库作业单号已存在：{no}");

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

        access.Log(actor, bookId, "wms.activity.created", created.No,
            $"创建{ActivityTypeLabel(created.Type)}单 {created.No}（仓库 {created.LocationCode}，{created.Lines.Count} 行）", true, ip);
        return created;
    }

    /// Atomically registers a warehouse activity, validating every bin (exists, not blocked, capacity)
    /// and sufficient source bin balance for Pick/Movement before committing any balance mutation.
    public WarehouseActivity RegisterActivity(int actorUserId, int bookId, int activityId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        EnsureBookExists(bookId);
        books.RequireModuleFeature(bookId, ModuleFeature.WarehouseActivities);

        WarehouseActivity registered;
        lock (_opLock)
        {
            var activity = store.FindActivityById(bookId, activityId)
                ?? throw new NotFoundDomainException($"仓库作业单不存在：#{activityId}");

            if (activity.Status != WmsActivityStatus.Open)
                throw new ConflictDomainException($"仓库作业单 {activity.No} 当前状态为 {activity.Status}，无法登记");
            if (activity.Lines.Count == 0)
                throw new ArgumentException($"仓库作业单 {activity.No} 没有明细行");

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
                    throw new ArgumentException($"第 {line.LineNo} 行数量必须大于 0");

                var destBin = store.FindBin(bookId, loc, line.DestBinCode)
                    ?? throw new NotFoundDomainException($"目标库位不存在：{loc}/{line.DestBinCode}");
                if (destBin.Blocked)
                    throw new ArgumentException($"目标库位已冻结：{loc}/{line.DestBinCode}");

                var hasSource = !string.IsNullOrWhiteSpace(line.SourceBinCode);
                if (activity.Type is WmsActivityType.Pick or WmsActivityType.Movement && !hasSource)
                    throw new ArgumentException($"{activity.Type} 作业第 {line.LineNo} 行缺少来源库位");

                if (hasSource)
                {
                    if (line.SourceBinCode.Equals(line.DestBinCode, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"第 {line.LineNo} 行来源库位与目标库位不能相同：{line.SourceBinCode}");

                    var srcBin = store.FindBin(bookId, loc, line.SourceBinCode)
                        ?? throw new NotFoundDomainException($"来源库位不存在：{loc}/{line.SourceBinCode}");
                    if (srcBin.Blocked)
                        throw new ArgumentException($"来源库位已冻结：{loc}/{line.SourceBinCode}");

                    var srcQty = GetStagedBalance(srcBin.Code, line.ItemCode, line.LotNo);
                    if (activity.Type is WmsActivityType.Pick or WmsActivityType.Movement)
                    {
                        if (srcQty < line.Qty)
                            throw new ArgumentException(
                                $"来源库位 {loc}/{srcBin.Code} 物料 {line.ItemCode} 库存不足：现有 {srcQty:0.####}，需要 {line.Qty:0.####}");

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
                        $"目标库位 {loc}/{destBin.Code} 超出容量上限：当前 {destTotal:0.####} + {line.Qty:0.####} > {destBin.CapacityQty:0.####}");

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

        access.Log(actor, bookId, "wms.activity.registered", registered.No,
            $"登记{ActivityTypeLabel(registered.Type)}单 {registered.No}（{registered.Lines.Count} 行）", true, ip);
        return registered;
    }

    // ---------- Two-Step Transfer Orders with In-Transit Location ----------

    public IReadOnlyList<TransferOrder> ListTransferOrders(int bookId, string? status = null)
    {
        EnsureBookExists(bookId);
        TransferOrderStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseTransferStatus(status);
        return store.ListTransferOrders(bookId, parsed);
    }

    public TransferOrder GetTransferOrder(int bookId, int orderId)
    {
        EnsureBookExists(bookId);
        return store.FindTransferOrderById(bookId, orderId)
            ?? throw new NotFoundDomainException($"调拨单不存在：#{orderId}");
    }

    public TransferOrder CreateTransferOrder(int actorUserId, int bookId, CreateTransferOrderReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        var gl = books.GetLiveBook(bookId);

        var fromLoc = NormalizeLocationCode(req.FromLocationCode, "调出仓库");
        var toLoc = NormalizeLocationCode(req.ToLocationCode, "调入仓库");
        var inTransitLoc = string.IsNullOrWhiteSpace(req.InTransitLocationCode)
            ? DefaultInTransitLocationCode
            : NormalizeLocationCode(req.InTransitLocationCode, "在途仓库");

        if (fromLoc.Equals(toLoc, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"调出仓库与调入仓库不能相同：{fromLoc}");
        if (fromLoc.Equals(inTransitLoc, StringComparison.OrdinalIgnoreCase) ||
            toLoc.Equals(inTransitLoc, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"在途仓库（{inTransitLoc}）必须与调出仓库及调入仓库不同");

        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException("调拨单至少需要一条商品明细行");

        DateTime defaultDate;
        lock (gl)
        {
            defaultDate = DefaultPostingDate(gl, bookId);
        }

        var shipmentDate = (req.ShipmentDate ?? defaultDate).Date;
        var receiptDate = (req.ReceiptDate ?? shipmentDate).Date;
        if (receiptDate < shipmentDate)
            throw new ArgumentException($"预计收货日期（{receiptDate:yyyy-MM-dd}）不能早于发货日期（{shipmentDate:yyyy-MM-dd}）");

        var lines = new List<TransferOrderLine>(req.Lines.Count);
        for (var i = 0; i < req.Lines.Count; i++)
        {
            var l = req.Lines[i];
            var itemCode = NormalizeItemCode(l.ItemCode);
            if (l.Qty <= 0m)
                throw new ArgumentException($"调拨单第 {i + 1} 行数量必须大于 0");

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
                : NormalizeCode(req.No, "调拨单号");

            if (store.FindTransferOrderByNo(bookId, no) != null)
                throw new ConflictDomainException($"调拨单号已存在：{no}");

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

        access.Log(actor, bookId, "wms.transfer.created", created.No,
            $"创建两步调拨单 {created.No}：{created.FromLocationCode} → {created.InTransitLocationCode} → {created.ToLocationCode}（{created.Lines.Count} 行）",
            true, ip);
        return created;
    }

    /// Step 1 of two-step transfer: ships stock from FromLocation into InTransitLocation,
    /// updates QtyShipped, and posts a G/L transfer out on GlBook when both locations & setups match.
    public TransferOrder ShipTransferOrder(
        int actorUserId,
        int bookId,
        int orderId,
        ShipTransferOrderReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        if (!string.IsNullOrWhiteSpace(req?.FromBinCode)) books.RequireModuleFeature(bookId, ModuleFeature.Bins, "调拨不能指定库位");
        var gl = books.GetLiveBook(bookId);

        TransferOrder saved;
        string? postedGlDocNo = null;
        lock (_opLock)
        {
            var order = store.FindTransferOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"调拨单不存在：#{orderId}");

            if (order.Status is TransferOrderStatus.Received or TransferOrderStatus.Cancelled)
                throw new ConflictDomainException($"调拨单 {order.No} 当前状态为 {order.Status}，无法发货");

            var overrides = BuildQtyOverrides(order, req?.Lines);
            var shipPlan = new List<(TransferOrderLine Line, decimal Qty)>();
            foreach (var line in order.Lines)
            {
                var qty = overrides != null
                    ? overrides.GetValueOrDefault(line.LineNo, 0m)
                    : line.OutstandingQty;
                if (qty < 0m)
                    throw new ArgumentException($"调拨单第 {line.LineNo} 行发货数量不能为负数");
                if (qty == 0m) continue;
                if (qty > line.OutstandingQty)
                    throw new ArgumentException(
                        $"调拨单第 {line.LineNo} 行发货数量 {qty:0.####} 超过未发数量 {line.OutstandingQty:0.####}");
                shipPlan.Add((line, qty));
            }

            if (shipPlan.Count == 0)
                throw new ArgumentException($"调拨单 {order.No} 没有可发货的剩余数量");

            // Validate explicit source bin if provided before mutating anything.
            string? explicitFromBin = null;
            if (!string.IsNullOrWhiteSpace(req?.FromBinCode))
            {
                explicitFromBin = NormalizeCode(req.FromBinCode, "发货来源库位");
                var srcBin = store.FindBin(bookId, order.FromLocationCode, explicitFromBin)
                    ?? throw new NotFoundDomainException($"调出库位不存在：{order.FromLocationCode}/{explicitFromBin}");
                if (srcBin.Blocked)
                    throw new ArgumentException($"调出库位已冻结：{order.FromLocationCode}/{explicitFromBin}");

                foreach (var (line, qty) in shipPlan)
                {
                    var avail = store.ListBinContents(bookId, order.FromLocationCode, line.ItemCode, explicitFromBin)
                        .Sum(c => c.Qty);
                    if (avail < qty)
                        throw new ArgumentException(
                            $"调出库位 {order.FromLocationCode}/{explicitFromBin} 物料 {line.ItemCode} 库存不足：现有 {avail:0.####}，需要 {qty:0.####}");
                }
            }

            // Attempt G/L transfer FromLocation -> InTransitLocation if both exist in GlBook with valid setups.
            var shipDate = (req?.PostingDate ?? order.ShipmentDate).Date;
            lock (gl)
            {
                var fromGlLoc = FindGlLocation(gl, order.FromLocationCode);
                var transitGlLoc = FindGlLocation(gl, order.InTransitLocationCode);
                if (fromGlLoc != null && transitGlLoc != null && fromGlLoc.Id != transitGlLoc.Id)
                {
                    var doc = TryPostGlTransfer(gl, fromGlLoc, transitGlLoc, shipDate, shipPlan, $"调拨发货 {order.No}", req?.Memo);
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

        access.Log(actor, bookId, "wms.transfer.shipped", saved.No,
            $"调拨单 {saved.No} 发货至在途仓 {saved.InTransitLocationCode}" +
            (postedGlDocNo != null ? $"（G/L 调拨单：{postedGlDocNo}）" : ""), true, ip);
        return saved;
    }

    /// Step 2 of two-step transfer: receives in-transit stock into ToLocation,
    /// posts real inventory transfer on GlBook via GlOps.Post when locations & items match, and updates status.
    public TransferOrder ReceiveTransferOrder(
        int actorUserId,
        int bookId,
        int orderId,
        ReceiveTransferOrderReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryWrite);
        if (!string.IsNullOrWhiteSpace(req?.ToBinCode)) books.RequireModuleFeature(bookId, ModuleFeature.Bins, "调拨不能指定库位");
        var gl = books.GetLiveBook(bookId);

        TransferOrder saved;
        string? postedGlDocNo = null;
        lock (_opLock)
        {
            var order = store.FindTransferOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"调拨单不存在：#{orderId}");

            if (order.Status is not (TransferOrderStatus.Shipped or TransferOrderStatus.PartiallyReceived))
                throw new ConflictDomainException($"调拨单 {order.No} 当前状态为 {order.Status}，必须先发货后才能收货");

            var overrides = BuildQtyOverrides(order, req?.Lines);
            var recvPlan = new List<(TransferOrderLine Line, decimal Qty)>();
            foreach (var line in order.Lines)
            {
                var qty = overrides != null
                    ? overrides.GetValueOrDefault(line.LineNo, 0m)
                    : line.QtyInTransit;
                if (qty < 0m)
                    throw new ArgumentException($"调拨单第 {line.LineNo} 行收货数量不能为负数");
                if (qty == 0m) continue;
                if (qty > line.QtyInTransit)
                    throw new ArgumentException(
                        $"调拨单第 {line.LineNo} 行收货数量 {qty:0.####} 超过在途数量 {line.QtyInTransit:0.####}");
                recvPlan.Add((line, qty));
            }

            if (recvPlan.Count == 0)
                throw new ArgumentException($"调拨单 {order.No} 没有可收货的在途数量");

            // Validate destination bin (explicit or auto-resolved).
            var destBinCode = ResolveReceiveBinCode(bookId, order.ToLocationCode, req?.ToBinCode, recvPlan.Sum(p => p.Qty));

            // Post real inventory transfer on GlBook via GlOps.Post when applicable.
            var recvDate = (req?.PostingDate ?? order.ReceiptDate).Date;
            lock (gl)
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
                    var doc = TryPostGlTransfer(gl, glSourceLoc, toGlLoc, recvDate, recvPlan, $"调拨收货 {order.No}", req?.Memo);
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

        access.Log(actor, bookId, "wms.transfer.received", saved.No,
            $"调拨单 {saved.No} 收货入库 {saved.ToLocationCode}（状态：{saved.Status}" +
            (postedGlDocNo != null ? $"，G/L 调拨单：{postedGlDocNo}" : "") + "）", true, ip);
        return saved;
    }

    // ---------- Inventory Revaluation (Preview & G/L Posting) ----------

    public IReadOnlyList<InventoryRevaluation> ListRevaluations(int bookId, string? itemCode = null)
    {
        var gl = books.GetLiveBook(bookId);
        string? resolvedItemCode = itemCode;
        if (!string.IsNullOrWhiteSpace(itemCode))
        {
            lock (gl)
            {
                resolvedItemCode = FindGlItem(gl, itemCode)?.No ?? itemCode;
            }
        }
        return store.ListRevaluations(bookId, resolvedItemCode);
    }

    public RevaluationPreview PreviewRevaluation(int bookId, PreviewRevalReq req) =>
        PreviewRevaluation(
            bookId,
            req.ItemCode,
            req.NewUnitCost,
            req.InventoryAccountCode,
            req.VarianceAccountCode,
            req.LocationCode,
            req.ApplyToIleNo,
            req.UpdateStandardCost,
            req.PostingDate);

    /// Previews inventory revaluation via GlBook.PreviewRevaluation (live open inbound layers & subledger values).
    public RevaluationPreview PreviewRevaluation(
        int bookId,
        string itemCode,
        decimal newUnitCost,
        string? inventoryAccountCode = null,
        string? varianceAccountCode = null,
        string? locationCode = null,
        int? applyToIleNo = null,
        bool updateStandardCost = false,
        DateTime? postingDate = null)
    {
        if (newUnitCost < 0m)
            throw new ValidationDomainException("新单位成本（NewUnitCost）不能为负数");

        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var normItem = AccessControlService.NormalizeRequired(itemCode, "商品代码");
            var item = FindGlItem(gl, normItem)
                ?? throw new NotFoundDomainException($"商品不存在：{normItem}");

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
    public InventoryRevaluation PostRevaluation(
        int actorUserId,
        int bookId,
        PostRevalReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.InventoryCost);

        if (req.NewUnitCost < 0m)
            throw new ValidationDomainException("新单位成本（NewUnitCost）不能为负数");

        var gl = books.GetLiveBook(bookId);

        InventoryRevaluation created;
        lock (_opLock)
        {
            lock (gl)
            {
                var normItem = AccessControlService.NormalizeRequired(req.ItemCode, "商品代码");
                var item = FindGlItem(gl, normItem)
                    ?? throw new NotFoundDomainException($"商品不存在：{normItem}");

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
                gl.Save();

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
                    CreatedByUserId = actorUserId,
                    CreatedAtUtc = DateTime.UtcNow
                });
            }
        }

        access.Log(actor, bookId, "wms.revaluation.posted", created.ItemCode,
            $"存货重估 {created.ItemCode}：单价 {created.OldUnitCost:0.####} → {created.NewUnitCost:0.####}，重估金额 {created.RevalAmount:+0.00;-0.00}（G/L 凭证：{created.GlDocNo}）",
            true, ip);
        return created;
    }

    // ---------- Internal Helpers ----------

    void EnsureBookExists(int bookId) => _ = books.GetLiveBook(bookId);

    DateTime ResolveRevalDate(GlBook gl, int bookId, int itemId, DateTime? requestedDate, bool requireInRange)
    {
        if (requestedDate is DateTime d)
            return d.Date;

        var defaultDate = DefaultPostingDate(gl, bookId);
        var latestIle = gl.Iles
            .Where(e => e.ItemId == itemId && (!requireInRange || gl.InRange(e.Date)))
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
        gl.Save();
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
            var code = NormalizeCode(requestedBinCode, "收货目标库位");
            var bin = store.FindBin(bookId, toLocationCode, code)
                ?? throw new NotFoundDomainException($"收货目标库位不存在：{toLocationCode}/{code}");
            if (bin.Blocked)
                throw new ArgumentException($"收货目标库位已冻结：{toLocationCode}/{code}");
            if (bin.CapacityQty > 0m)
            {
                var cur = store.GetBinTotalQty(bookId, toLocationCode, code);
                if (cur + addQty > bin.CapacityQty)
                    throw new ArgumentException($"收货目标库位 {toLocationCode}/{code} 超出容量上限");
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
                    throw new ArgumentException($"默认收货库位 {toLocationCode}/{preferred.Code} 超出容量上限，请显式指定 ToBinCode");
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
                throw new ArgumentException($"调拨单 {order.No} 不存在第 {l.LineNo} 行");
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
        var today = clock.TodayInBook(bookId);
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
        return gl.M.Items.FirstOrDefault(i =>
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
            throw new ArgumentException($"{label}长度不能超过 48 个字符");
        return code;
    }

    static string NormalizeLocationCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 64)
            throw new ArgumentException($"{label}长度不能超过 64 个字符");
        return code;
    }

    static string NormalizeItemCode(string? raw)
    {
        var code = AccessControlService.NormalizeRequired(raw, "商品代码").ToUpperInvariant();
        if (code.Length > 64)
            throw new ArgumentException("商品代码长度不能超过 64 个字符");
        return code;
    }

    static string? NormalizeLot(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

    static string LotKey(string? lot) =>
        string.IsNullOrWhiteSpace(lot) ? "" : lot.Trim().ToUpperInvariant();

    static BinZoneType ParseZoneType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "receiving" or "recv" or "收货区" => BinZoneType.Receiving,
        "storage" or "bulk" or "存储区" => BinZoneType.Storage,
        "picking" or "pick" or "拣货区" => BinZoneType.Picking,
        "shipping" or "ship" or "发货区" => BinZoneType.Shipping,
        "staging" or "stage" or "暂存区" => BinZoneType.Staging,
        "qualityhold" or "quality_hold" or "quality-hold" or "qc" or "质检区" => BinZoneType.QualityHold,
        _ => throw new ArgumentException($"不支持的库区类型：{raw}（可选：Receiving / Storage / Picking / Shipping / Staging / QualityHold）")
    };

    static WmsActivityType ParseActivityType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "putaway" or "put_away" or "put-away" or "上架" => WmsActivityType.PutAway,
        "pick" or "拣货" => WmsActivityType.Pick,
        "movement" or "move" or "移库" => WmsActivityType.Movement,
        _ => throw new ArgumentException($"不支持的仓库作业类型：{raw}（可选：PutAway / Pick / Movement）")
    };

    static WmsActivityStatus ParseActivityStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "open" or "打开" => WmsActivityStatus.Open,
        "registered" or "已登记" => WmsActivityStatus.Registered,
        "cancelled" or "canceled" or "已取消" => WmsActivityStatus.Cancelled,
        _ => throw new ArgumentException($"不支持的作业状态：{raw}（可选：Open / Registered / Cancelled）")
    };

    static TransferOrderStatus ParseTransferStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "open" or "打开" => TransferOrderStatus.Open,
        "shipped" or "已发货" => TransferOrderStatus.Shipped,
        "partiallyreceived" or "partially_received" or "partially-received" or "部分收货" => TransferOrderStatus.PartiallyReceived,
        "received" or "已收货" => TransferOrderStatus.Received,
        "cancelled" or "canceled" or "已取消" => TransferOrderStatus.Cancelled,
        _ => throw new ArgumentException($"不支持的调拨单状态：{raw}（可选：Open / Shipped / PartiallyReceived / Received / Cancelled）")
    };

    static string ActivityTypeLabel(WmsActivityType type) => type switch
    {
        WmsActivityType.PutAway => "上架",
        WmsActivityType.Pick => "拣货",
        WmsActivityType.Movement => "移库",
        _ => type.ToString()
    };

    /// What this service holds that still uses a 模块功能: bins, open warehouse activities.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.Bins => FeatureSwitches.Few(store.ListBins(bookId).Select(b => $"库位 {b.LocationCode}/{b.Code}")),
        ModuleFeature.WarehouseActivities => FeatureSwitches.Few(store.ListActivities(bookId)
            .Where(a => a.Status == WmsActivityStatus.Open).Select(a => $"未登记的仓库作业 {a.No}")),
        _ => []
    };
}
