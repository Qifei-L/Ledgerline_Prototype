namespace Ledgerline.Prototypes.GeneralLedger;

// 调拨单 (Transfer Order), BC style: a draft with 调出 / 调入 / 在途 locations and lines; 发货 (Ship) posts a 调拨发货 document
// (调出 → 在途), 收货 (Receive) a 调拨收货 document (在途 → 调入), each partial by 待发货数量 / 待收货数量. Both are transfers in
// the book's posting code: two item ledger entries per line at the same cost; the receipt's outbound entry is applied to the
// in-transit entry its shipment made, so FIFO layers / average cost travel through 在途 unchanged. Fully received → deleted.

/// What an inventory action did: message and the page to open.
public record InvResult(string Message, object? Open = null);

/// BC: Transfer Header.Status.
public enum TransferStatus { Open, Released }

public static class TransferText
{
    public static string Text(this TransferStatus s) => s == TransferStatus.Open ? "未结" : "已发布";
    public static string Key(this TransferStatus s) => s == TransferStatus.Open ? "open" : "released";
}

/// BC: Transfer Header (with its lines).
public class TransferOrder
{
    public string No { get; set; } = "";
    public int FromId { get; set; }
    public int ToId { get; set; }
    public int InTransitId { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime ShipmentDate { get; set; }
    public DateTime ReceiptDate { get; set; }
    public TransferStatus Status { get; set; }
    public string AssignedUser { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public int LastLineNo { get; set; }
    public List<TransferLine> Lines { get; set; } = new();
}

/// BC: Transfer Line.
public class TransferLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    /// 单位代码 / 每单位数量 (ItemUoms.cs): "" = the item's base unit. The line's quantities are in this unit; the legs in base units.
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal QtyToShip { get; set; }
    public decimal QtyShipped { get; set; }
    public decimal QtyToReceive { get; set; }
    public decimal QtyReceived { get; set; }
    public DateTime? ShipmentDate { get; set; }
    public DateTime? ReceiptDate { get; set; }
    /// Item tracking for the shipment (blank lot = FEFO; a serial item needs its serial, one per line).
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public string? Dept { get; set; }
    /// 调出库位代码 / 调入库位代码 (Transfer-from / Transfer-To Bin Code, Warehouse.cs) at bin-mandatory locations; blank = default bin.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BinCode { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiveBinCode { get; set; }
    /// 变体代码 (Variant Code, PurchPricing.cs); blank = none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VariantCode { get; set; }
    /// What each shipment put in transit: the in-transit item ledger entry, its quantity and how much of it was received (base units).
    public List<TransferLeg> Legs { get; set; } = new();
}

public class TransferLeg
{
    public int IleNo { get; set; }
    public decimal Qty { get; set; }
    public decimal Received { get; set; }
}

public partial class GlBook
{
    public List<TransferOrder> TransferOrders { get; } = new();

    public TransferOrder TransferOrderOf(string? no) => TransferOrders.FirstOrDefault(t => t.No.Equals(no ?? "", StringComparison.OrdinalIgnoreCase))
        ?? throw new UiFieldException("no", $"找不到调拨单：{no}");

    public const string InTransitName = "在途";

    /// The in-transit location (BC: a location with 用作在途). None yet: create 在途 with an inventory posting setup row per
    /// inventory posting group on account 1408 在途存货 (created if missing), so goods in transit stay in inventory on the G/L.
    public Location EnsureInTransit()
    {
        if (M.Locations.FirstOrDefault(l => l.UseAsInTransit) is { } t) return t;
        var name = M.Locations.Any(l => l.Name == InTransitName) ? InTransitName + "地点" : InTransitName;
        var loc = GlOps.AddLocation(M, new(name));
        loc.UseAsInTransit = true;
        M.Log("仓库", loc.Name, "用作在途", null, "是");
        var acc = M.Accounts.FirstOrDefault(a => a.Name == "在途存货")
            ?? (M.Accounts.Any(a => a.Code == "1408") ? throw new ArgumentException("要建在途地点：科目 1408 已被占用，请先建一个名为「在途存货」的科目")
                : GlOps.AddAccount(M, new("1408", "在途存货")));
        foreach (var grp in M.InventorySetups.Where(s => s.Location != "").Select(s => s.InvGroup).Distinct().ToList())
            GlOps.PutInventorySetup(M, new(loc.Name, grp, acc.Code));
        return loc;
    }

    public TransferOrder NewTransferOrder()
    {
        var transit = EnsureInTransit();
        string no;
        do { InvSeq["TO"] = InvSeq.GetValueOrDefault("TO") + 1; no = $"TO-{InvSeq["TO"]:000}"; }
        while (TransferOrders.Any(t => t.No == no));
        var date = WorkDate;
        var t = new TransferOrder
        {
            No = no, FromId = M.Locations.FirstOrDefault(l => !l.UseAsInTransit)?.Id ?? 0, InTransitId = transit.Id,
            PostingDate = date, ShipmentDate = date, ReceiptDate = date
        };
        TransferOrders.Add(t);
        return t;
    }

    public TransferLine NewTransferLine(TransferOrder t, int? before = null)
    {
        var l = new TransferLine { LineNo = t.LastLineNo += 10000, ShipmentDate = t.ShipmentDate, ReceiptDate = t.ReceiptDate };
        var at = before is { } bn ? t.Lines.FindIndex(x => x.LineNo == bn) : -1;
        if (at >= 0) t.Lines.Insert(at, l); else t.Lines.Add(l);
        return l;
    }

    public TransferLine TransferLineOf(TransferOrder t, int lineNo) => t.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new UiFieldException("lineNo", $"调拨单 {t.No} 没有行 {lineNo}（可能已被删除，请刷新）");

    /// 数量: not below what was shipped; 待发货数量 follows the outstanding quantity (BC: InitQtyToShip).
    public void SetTransferQty(TransferLine l, decimal q)
    {
        if (q < 0) throw new UiFieldException("quantity", "数量不能为负");
        if (q < l.QtyShipped) throw new UiFieldException("quantity", $"已经发货 {l.QtyShipped:0.#####}，数量不能小于它");
        l.Quantity = q;
        l.QtyToShip = q - l.QtyShipped;
    }

    public void SetQtyToShip(TransferLine l, decimal q)
    {
        if (q < 0 || q > l.Quantity - l.QtyShipped) throw new UiFieldException("qtyToShip", $"待发货数量要在 0 ~ {l.Quantity - l.QtyShipped:0.#####}（未发货数量）之间");
        l.QtyToShip = q;
    }

    public void SetQtyToReceive(TransferLine l, decimal q)
    {
        if (q < 0 || q > l.QtyShipped - l.QtyReceived) throw new UiFieldException("qtyToReceive", $"待收货数量要在 0 ~ {l.QtyShipped - l.QtyReceived:0.#####}（在途数量）之间");
        l.QtyToReceive = q;
    }

    void CheckTransferHeader(TransferOrder t)
    {
        if (t.FromId == 0) throw new UiFieldException("transferFromCode", $"调拨单 {t.No} 没有调出地点代码");
        if (t.ToId == 0) throw new UiFieldException("transferToCode", $"调拨单 {t.No} 没有调入地点代码");
        if (t.FromId == t.ToId) throw new UiFieldException("transferToCode", "调出地点和调入地点不能相同");
        if (t.InTransitId == 0) throw new UiFieldException("inTransitCode", $"调拨单 {t.No} 没有在途代码");
    }

    /// 发布 (Release): header complete and at least one line with a quantity.
    public InvResult ReleaseTransfer(TransferOrder t)
    {
        if (t.Status == TransferStatus.Released) throw new ArgumentException($"调拨单 {t.No} 已经发布");
        CheckTransferHeader(t);
        if (t.Lines.All(l => l.Quantity == 0)) throw new ArgumentException($"调拨单 {t.No} 没有要调拨的行（BC：There is nothing to release）");
        if (t.Lines.FirstOrDefault(l => l.Quantity != 0 && l.ItemId == 0) is { } bad) throw new ArgumentException($"第 {bad.LineNo} 行有数量但没有商品编号");
        t.Status = TransferStatus.Released;
        return new($"调拨单 {t.No} 已发布", TransferOpen(t.No));
    }

    public InvResult ReopenTransfer(TransferOrder t)
    {
        if (t.Status == TransferStatus.Open) throw new ArgumentException($"调拨单 {t.No} 已经是未结");
        t.Status = TransferStatus.Open;
        return new($"调拨单 {t.No} 已重新打开", TransferOpen(t.No));
    }

    static object TransferOpen(string no) => new { page = "inv.transfer-order", @params = new Dictionary<string, string> { ["no"] = no } };
    static object PostedTransferOpen(string page, string no) => new { page, @params = new Dictionary<string, string> { ["no"] = no } };

    public void DeleteTransferOrder(TransferOrder t)
    {
        if (t.Lines.Any(l => l.QtyShipped != l.QtyReceived)) throw new ArgumentException($"调拨单 {t.No} 还有在途的数量，收完货才能删除");
        TransferOrders.Remove(t);
    }

    GlDoc NewTransferDoc(TransferOrder t, GlKind kind, int from, int to)
    {
        var d = NewDoc(kind, t.PostingDate);
        d.LocationId = from; d.ToLocationId = to; d.OrderNo = t.No; d.ExtDocNo = t.ExtDocNo;
        d.TransferFromId = t.FromId; d.TransferToId = t.ToId;
        return d;
    }

    /// 过账：发货 / 收货 (Post: Ship / Receive). BC releases the order when posting it.
    public InvResult PostTransfer(TransferOrder t, string? option)
    {
        var ship = option switch
        {
            "ship" or "发货" => true,
            "receive" or "收货" => false,
            _ => throw new UiFieldException("option", $"过账选项看不懂：{option}（ship / receive）")
        };
        CheckTransferHeader(t);
        if (!InRange(t.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {t.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        t.Status = TransferStatus.Released;
        var todo = t.Lines.Where(l => (ship ? l.QtyToShip : l.QtyToReceive) != 0).ToList();
        if (todo.Count == 0) throw new ArgumentException($"没有要过账的内容（BC：There is nothing to post）：检查行上的{(ship ? "待发货数量" : "待收货数量")}");
        var d = ship ? NewTransferDoc(t, GlKind.TransferShipment, t.FromId, t.InTransitId) : NewTransferDoc(t, GlKind.TransferReceipt, t.InTransitId, t.ToId);
        var map = new List<(TransferLine Line, GlLine Gl, TransferLeg? Leg)>();
        var used = new List<(ResEntry, decimal)>();
        foreach (var l in todo)
        {
            var item = M.ItemById(l.ItemId) ?? throw new ArgumentException($"第 {l.LineNo} 行没有商品编号");
            if (item.Type != ItemType.Inventory) throw new ArgumentException($"{item.Name} 不是库存商品，不能调拨");
            // The item ledger counts base units (数量（基本）= 数量 × 每单位数量).
            var u = item.UomOf(l.Uom, "unitOfMeasureCode");
            if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行：计量单位 {u.Code} 的每单位数量已改成 {u.QtyPer:0.#####}，请重新选单位代码");
            if (ship)
            {
                var baseQty = Uom.Base(l.QtyToShip, u.QtyPer);
                // Reserved inventory first (Reservations.cs): those parts take the reserved entries; the rest as usual.
                var reserved = ReservedParts(ResDemandType.Transfer, t.No, l.LineNo, baseQty);
                var rest = baseQty - reserved.Sum(x => x.Qty);
                List<TrackReq>? given = l.LotNo != null || l.SerialNo != null ? [new TrackReq(l.LotNo, l.SerialNo, null, rest)] : null;
                var parts = reserved.Select(x => new TrackPart(-x.Qty, x.Ile.LotNo, x.Ile.SerialNo, x.Ile.Expiry))
                    .Concat(rest > 0 ? TrackingParts(item, -rest, false, t.FromId, given) : []).ToList();
                var uomQtys = Uom.Split(l.QtyToShip, u.QtyPer, parts.Select(p => -p.Qty).ToList());
                for (var i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    var g = Uom.Mark(new GlLine { ItemId = item.Id, Qty = -p.Qty, LotNo = p.Lot, SerialNo = p.Serial, Expiry = p.Expiry, Dept = l.Dept, Memo = l.Description, BinCode = l.BinCode, VariantCode = l.VariantCode }, item, u, uomQtys[i]);
                    if (i < reserved.Count) { MarkReserved(g, reserved[i].Res, reserved[i].Ile, item); used.Add((reserved[i].Res, reserved[i].Qty)); }
                    d.Lines.Add(g);
                    map.Add((l, g, null));
                }
                continue;
            }
            // Receive from what is in transit, oldest shipment first; each part takes its shipment's in-transit entry (and lot).
            // Receiving all that is in transit takes exactly what the legs have left, whatever the rounding of the base quantities.
            var open = l.Legs.Where(x => x.Qty > x.Received).ToList();
            var left = l.QtyToReceive == l.QtyShipped - l.QtyReceived ? open.Sum(x => x.Qty - x.Received) : Uom.Base(l.QtyToReceive, u.QtyPer);
            var takes = new List<(TransferLeg Leg, decimal Qty)>();
            foreach (var leg in open)
            {
                if (left == 0) break;
                var q = Math.Min(left, leg.Qty - leg.Received);
                takes.Add((leg, q));
                left -= q;
            }
            if (left != 0) throw new ArgumentException($"第 {l.LineNo} 行：在途只有 {Uom.FromBase(takes.Sum(x => x.Qty), u.QtyPer):0.#####}");
            var recQtys = Uom.Split(l.QtyToReceive, u.QtyPer, takes.Select(x => x.Qty).ToList());
            for (var i = 0; i < takes.Count; i++)
            {
                var (leg, q) = takes[i];
                var e = Iles[leg.IleNo - 1];
                var g = Uom.Mark(new GlLine { ItemId = item.Id, Qty = q, ApplToIleNo = leg.IleNo, LotNo = e.LotNo, SerialNo = e.SerialNo, Expiry = e.Expiry, Dept = l.Dept, Memo = l.Description, NewBinCode = l.ReceiveBinCode, VariantCode = e.VariantCode }, item, u, recQtys[i]);
                d.Lines.Add(g);
                map.Add((l, g, leg));
            }
        }
        if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException(err); }
        ConsumeReservations(used);
        foreach (var (l, g, leg) in map)
        {
            if (ship) l.Legs.Add(new TransferLeg { IleNo = g.IleNo + 1, Qty = g.Qty });   // the in-transit entry follows the outbound one
            else leg!.Received += g.Qty;
        }
        foreach (var l in todo)
        {
            if (ship) l.QtyShipped += l.QtyToShip; else l.QtyReceived += l.QtyToReceive;
        }
        // BC: after posting, 待发货数量 = what is left to ship, 待收货数量 = what is in transit.
        foreach (var l in t.Lines) { l.QtyToShip = l.Quantity - l.QtyShipped; l.QtyToReceive = l.QtyShipped - l.QtyReceived; }
        var done = t.Lines.All(l => l.QtyReceived == l.Quantity);
        if (done) TransferOrders.Remove(t);
        var page = ship ? "inv.posted-transfer-shipment" : "inv.posted-transfer-receipt";
        var msg = $"已过账{d.Kind.Text()} {d.No}" + (done ? $"；调拨单 {t.No} 已全部发货并收货，已删除" : "");
        return new(msg, done ? PostedTransferOpen(page, d.No) : TransferOpen(t.No));
    }
}
