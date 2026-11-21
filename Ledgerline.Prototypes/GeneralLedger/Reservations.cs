using System.Text.Json;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第三期 D (docs/ui-skeleton.md §8): 预留 (Reservations), BC style. The prototype has no sales orders, so the demand that can be
// reserved is what exists: 调拨单行 (outbound from the transfer-from location) and 组装单行 (component consumption). Supply: inventory
// (an item ledger entry with remaining quantity at the demand's location) and open purchase order lines for that location.
// A 预留分录 (Reservation Entry) pairs one demand line with one supply for a quantity in base units (BC keeps the pair as two
// entries, + supply / − demand, with one entry no.; the prototype keeps one row per pair, status always 预留).
// 预留 (Reserve) = BC's Auto Reserve: inventory first (oldest entry; FEFO for lots), then purchase order lines (earliest expected
// receipt), or one item ledger entry named. Reserved inventory is not free: another outbound that would dig into it is refused.
// Posting the demand consumes its inventory reservations: the outbound takes those entries (FIFO items: applied to the reserved entry,
// BC's fixed application through reservation; lot / serial items: that lot / serial). Receiving a reserved purchase order line moves
// the reservation onto the receipt's item ledger entry. A deleted or reduced demand / supply loses what no longer fits (SyncReservations).

public enum ResDemandType { Transfer, Assembly }
public enum ResSupplyType { ItemLedger, PurchaseLine }

public static class ResText
{
    public static string Text(this ResDemandType t) => t == ResDemandType.Transfer ? "调拨单行" : "组装单行";
    public static string Text(this ResSupplyType t) => t == ResSupplyType.ItemLedger ? "商品分类账分录" : "采购订单行";
    public static ResDemandType ParseDemand(string? s) => s switch
    {
        "transfer" or "调拨" or "调拨单" or "调拨单行" => ResDemandType.Transfer,
        "assembly" or "组装" or "组装单" or "组装单行" => ResDemandType.Assembly,
        _ => throw new UiFieldException("demandType", $"预留的需求类型看不懂：{s}（transfer / assembly）")
    };
}

/// BC: Reservation Entry (status 预留), one row per demand ↔ supply pair. Quantities in base units.
public class ResEntry
{
    public int No { get; set; }
    public int ItemId { get; set; }
    public int LocationId { get; set; }
    public decimal Qty { get; set; }
    public ResDemandType DemandType { get; set; }
    public string DemandNo { get; set; } = "";
    public int DemandLineNo { get; set; }
    public ResSupplyType SupplyType { get; set; }
    /// Supply = an item ledger entry: its no.; = a purchase order line: the order and line no.
    public int SupplyIle { get; set; }
    public string SupplyNo { get; set; } = "";
    public int SupplyLineNo { get; set; }
    public DateTime Created { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
}

public partial class GlBook
{
    List<ResEntry> Res => Whse.Reservations;

    /// Remember the reservations as they are; a rollback (failed write, preview) puts them back.
    void ResTouch()
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(Res);
        var last = Whse.LastResNo;
        OnUndo(() => { Whse.Reservations.Clear(); Whse.Reservations.AddRange(JsonSerializer.Deserialize<List<ResEntry>>(json)!); Whse.LastResNo = last; });
    }

    public record ResDemand(Item Item, int LocationId, decimal Outstanding, DateTime? Date, string? Lot, string? Serial, string Text);

    /// The demand line a reservation is for, as it is now (null = gone).
    public ResDemand? DemandOf(ResDemandType t, string no, int lineNo)
    {
        if (t == ResDemandType.Transfer)
        {
            var o = TransferOrders.FirstOrDefault(x => x.No == no);
            var l = o?.Lines.FirstOrDefault(x => x.LineNo == lineNo);
            if (o == null || l == null || M.ItemById(l.ItemId) is not { } item) return null;
            return new(item, o.FromId, Uom.Base(l.Quantity - l.QtyShipped, l.QtyPerUom), l.ShipmentDate, l.LotNo, l.SerialNo, $"调拨单 {no} 第 {lineNo} 行");
        }
        var a = AssemblyOrders.FirstOrDefault(x => x.No == no);
        var al = a?.Lines.FirstOrDefault(x => x.LineNo == lineNo);
        if (a == null || al == null || M.ItemById(al.ItemId) is not { } ci) return null;
        return new(ci, al.LocationId, Uom.Base(al.Quantity - al.ConsumedQty, al.QtyPerUom), al.DueDate ?? a.StartingDate, al.LotNo, al.SerialNo, $"组装单 {no} 第 {lineNo} 行");
    }

    public decimal ReservedFor(ResDemandType t, string no, int lineNo) =>
        Res.Where(r => r.DemandType == t && r.DemandNo == no && r.DemandLineNo == lineNo).Sum(r => r.Qty);
    public decimal ReservedOnIle(int ileNo) => Res.Where(r => r.SupplyType == ResSupplyType.ItemLedger && r.SupplyIle == ileNo).Sum(r => r.Qty);
    public decimal ReservedOnPurchLine(string no, int lineNo) =>
        Res.Where(r => r.SupplyType == ResSupplyType.PurchaseLine && r.SupplyNo == no && r.SupplyLineNo == lineNo).Sum(r => r.Qty);
    /// Inventory of an item reserved at a location (null = everywhere), and reserved against open purchase order lines.
    public decimal ReservedInventory(int itemId, ICollection<int>? locs = null) =>
        Res.Where(r => r.SupplyType == ResSupplyType.ItemLedger && r.ItemId == itemId && (locs == null || locs.Contains(r.LocationId))).Sum(r => r.Qty);
    public decimal ReservedOnOrders(int itemId, ICollection<int>? locs = null) =>
        Res.Where(r => r.SupplyType == ResSupplyType.PurchaseLine && r.ItemId == itemId && (locs == null || locs.Contains(r.LocationId))).Sum(r => r.Qty);

    ResEntry NewRes(ResDemandType t, string no, int lineNo, ResDemand dm, decimal qty)
    {
        var r = new ResEntry
        {
            No = ++Whse.LastResNo, ItemId = dm.Item.Id, LocationId = dm.LocationId, Qty = qty, DemandType = t, DemandNo = no, DemandLineNo = lineNo,
            Created = WorkDate
        };
        Res.Add(r);
        return r;
    }

    /// 预留 (Reserve): what the demand line still needs, from inventory at its location (or only the entry given), then from open
    /// purchase order lines for that location (source: inventory / purchase limits it). Returns the message.
    public string Reserve(ResDemandType t, string no, int lineNo, int? entryNo = null, string? source = null)
    {
        var dm = DemandOf(t, no, lineNo) ?? throw new ArgumentException($"找不到{t.Text()}：{no} 第 {lineNo} 行（先填商品编号）");
        if (dm.Item.Type != ItemType.Inventory) throw new ArgumentException($"{dm.Item.Name} 不是库存商品，不能预留");
        if (dm.LocationId == 0) throw new ArgumentException($"{dm.Text} 没有地点，不能预留");
        var have = ReservedFor(t, no, lineNo);
        var need = dm.Outstanding - have;
        if (dm.Outstanding <= 0) throw new ArgumentException($"{dm.Text} 没有未发货 / 未消耗的数量");
        if (need <= 0) throw new ArgumentException($"{dm.Text} 已经全部预留（{have:0.#####} {dm.Item.Unit}）");
        ResTouch();
        var loc = M.LocName(dm.LocationId);
        var made = new List<string>();
        if (source != "purchase")
        {
            var rem = RemainingQtys(dm.Item.Id);
            var cands = ItemIles(dm.Item.Id).Where(e => e.Qty > 0 && e.LocationId == dm.LocationId && rem.GetValueOrDefault(e.No) > 0
                && (dm.Lot == null || e.LotNo == dm.Lot) && (dm.Serial == null || e.SerialNo == dm.Serial));
            if (entryNo is { } en)
            {
                cands = cands.Where(e => e.No == en).ToList();
                if (!cands.Any()) throw new UiFieldException("entryNo", $"商品分类账分录 {en} 不是 {dm.Item.Name} 在 {loc} 还有剩余数量的入库分录");
            }
            foreach (var e in cands.OrderBy(e => e.Expiry ?? DateTime.MaxValue).ThenBy(e => e.Date).ThenBy(e => e.No).ToList())
            {
                if (need == 0) break;
                var free = rem[e.No] - ReservedOnIle(e.No);
                if (free <= 0) continue;
                var q = Math.Min(free, need);
                var r = NewRes(t, no, lineNo, dm, q);
                (r.SupplyType, r.SupplyIle, r.LotNo, r.SerialNo) = (ResSupplyType.ItemLedger, e.No, e.LotNo, e.SerialNo);
                made.Add($"库存 {q:0.#####}（商品分类账分录 {e.No}，{e.DocNo}{(e.LotNo != null ? $" 批号 {e.LotNo}" : "")}）");
                need -= q;
            }
            if (entryNo != null && made.Count == 0) throw new UiFieldException("entryNo", $"商品分类账分录 {entryNo} 的剩余数量已全部预留给别的需求");
        }
        if (need > 0 && entryNo == null && source != "inventory" && dm.Lot == null && dm.Serial == null)
            foreach (var (d, l, outstanding, date) in OpenOrderLines(dm.Item, [dm.LocationId]).OrderBy(x => x.Date).ThenBy(x => x.Doc.No).ToList())
            {
                if (need == 0) break;
                var free = outstanding - ReservedOnPurchLine(d.No, l.LineNo);
                if (free <= 0) continue;
                var q = Math.Min(free, need);
                var r = NewRes(t, no, lineNo, dm, q);
                (r.SupplyType, r.SupplyNo, r.SupplyLineNo) = (ResSupplyType.PurchaseLine, d.No, l.LineNo);
                made.Add($"采购订单 {d.No} 第 {l.LineNo} 行 {q:0.#####}（预计收货 {date:yyyy-MM-dd}）");
                need -= q;
            }
        if (made.Count == 0)
            throw new ArgumentException($"{dm.Item.Name} 在 {loc} 没有可以预留的{(source == "purchase" ? "采购订单行" : source == "inventory" ? "库存" : "库存或采购订单行")}（已被别的需求预留，或没有）");
        return $"{dm.Text}：已预留 {string.Join("、", made)}" + (need > 0 ? $"；还差 {need:0.#####} {dm.Item.Unit} 没有可预留的供应" : "");
    }

    /// 取消预留 (Cancel Reservation) of a demand line, or one reservation entry.
    public string CancelReservations(ResDemandType t, string no, int lineNo)
    {
        var mine = Res.Where(r => r.DemandType == t && r.DemandNo == no && r.DemandLineNo == lineNo).ToList();
        if (mine.Count == 0) throw new ArgumentException($"{t.Text()} {no} 第 {lineNo} 行没有预留");
        ResTouch();
        foreach (var r in mine) Res.Remove(r);
        return $"已取消 {t.Text()} {no} 第 {lineNo} 行的预留：{mine.Count} 条，{mine.Sum(r => r.Qty):0.#####}";
    }

    public string CancelReservation(int entryNo)
    {
        var r = Res.FirstOrDefault(x => x.No == entryNo) ?? throw new UiFieldException("entryNo", $"没有预留分录 {entryNo}");
        ResTouch();
        Res.Remove(r);
        return $"已取消预留分录 {r.No}（{r.DemandType.Text()} {r.DemandNo} 第 {r.DemandLineNo} 行，{r.Qty:0.#####}）";
    }

    // ---------- posting the demand / receiving the supply ----------

    /// The inventory reservations of a demand line, up to qty (base units): the parts an outbound posts from reserved entries.
    public List<(ResEntry Res, Ile Ile, decimal Qty)> ReservedParts(ResDemandType t, string no, int lineNo, decimal qty)
    {
        var parts = new List<(ResEntry, Ile, decimal)>();
        foreach (var r in Res.Where(r => r.DemandType == t && r.DemandNo == no && r.DemandLineNo == lineNo && r.SupplyType == ResSupplyType.ItemLedger).OrderBy(r => r.No))
        {
            if (qty <= 0) break;
            var q = Math.Min(r.Qty, qty);
            parts.Add((r, Iles[r.SupplyIle - 1], q));
            qty -= q;
        }
        return parts;
    }

    /// A document line for a reserved part: its lot / serial and, for a FIFO item, applied to the reserved entry (the outbound
    /// takes that entry's cost layer). Average / standard items keep their average cost (BC: the application does not change it).
    public void MarkReserved(GlLine g, ResEntry r, Ile e, Item item)
    {
        g.ResNo = r.No;
        g.LotNo = e.LotNo; g.SerialNo = e.SerialNo; g.Expiry = e.Expiry;
        if (item.Costing == CostingMethod.Fifo) g.ApplToIleNo = e.No;
    }

    /// After posting: the reservations the outbound used are used up.
    public void ConsumeReservations(IEnumerable<(ResEntry Res, decimal Qty)> used)
    {
        var list = used.ToList();
        if (list.Count == 0) return;
        ResTouch();
        foreach (var (r, q) in list)
        {
            r.Qty -= q;
            if (r.Qty <= 0) Res.Remove(r);
        }
    }

    /// A purchase order line received: its reservations move onto the receipt's item ledger entry, up to the quantity received.
    public void MoveReservationsToReceipt(string orderNo, int lineNo, Ile receipt)
    {
        var left = receipt.Qty;
        var mine = Res.Where(r => r.SupplyType == ResSupplyType.PurchaseLine && r.SupplyNo == orderNo && r.SupplyLineNo == lineNo).OrderBy(r => r.No).ToList();
        if (mine.Count == 0) return;
        ResTouch();
        foreach (var r in mine)
        {
            if (left <= 0) break;
            var q = Math.Min(r.Qty, left);
            var to = r;
            if (q < r.Qty)
            {
                r.Qty -= q;
                to = new ResEntry
                {
                    No = ++Whse.LastResNo, ItemId = r.ItemId, LocationId = r.LocationId, Qty = q, DemandType = r.DemandType, DemandNo = r.DemandNo,
                    DemandLineNo = r.DemandLineNo, Created = r.Created
                };
                Res.Add(to);
            }
            (to.SupplyType, to.SupplyIle, to.SupplyNo, to.SupplyLineNo, to.LotNo, to.SerialNo) = (ResSupplyType.ItemLedger, receipt.No, "", 0, receipt.LotNo, receipt.SerialNo);
            left -= q;
        }
    }

    /// Called from PostCore: an outbound that is not one of the reserved parts may not take an item's stock at a location below what
    /// is reserved there (BC: reserved quantity is not available to other demand).
    void CheckReservedStock(GlDoc d, List<Ile> newIles)
    {
        if (Res.Count == 0) return;
        foreach (var g in newIles.Where(e => e.Qty < 0).GroupBy(e => (e.ItemId, e.LocationId)))
        {
            var (itemId, locId) = g.Key;
            var reserved = ReservedInventory(itemId, [locId]);
            if (reserved == 0) continue;
            var consumed = d.Lines.Where(l => l.ResNo != 0 && l.ItemId == itemId && Res.FirstOrDefault(r => r.No == l.ResNo)?.LocationId == locId).Sum(l => Math.Abs(l.Qty));
            var onHand = ItemIles(itemId).Where(e => e.LocationId == locId).Sum(e => e.Qty);
            if (onHand >= reserved - consumed) continue;
            var item = M.ItemById(itemId)!;
            var outQty = -g.Sum(e => e.Qty);
            throw new ArgumentException($"{item.Name} 在 {M.LocName(locId)}：现有 {onHand + outQty:0.#####}，其中 {reserved - consumed:0.#####} 已预留给别的需求，" +
                $"出库 {outQty:0.#####} 会动用已预留的库存（看预留分录；先取消预留，或少出一些）");
        }
    }

    // ---------- keeping reservations in line with their demand and supply ----------

    /// After a change to orders or postings: reservations whose demand or supply is gone are deleted, and where the demand's
    /// outstanding quantity, an entry's remaining quantity or a purchase line's outstanding quantity is now below what is reserved,
    /// the newest reservations give way (BC: deleting / reducing a reserved line cancels / reduces its reservations).
    public void SyncReservations()
    {
        if (Res.Count == 0) return;
        ResTouch();
        void Trim(IEnumerable<ResEntry> rs, decimal max)
        {
            var over = rs.Sum(r => r.Qty) - Math.Max(0, max);
            foreach (var r in rs.OrderByDescending(r => r.No).ToList())
            {
                if (over <= 0) break;
                var q = Math.Min(r.Qty, over);
                r.Qty -= q; over -= q;
                if (r.Qty <= 0) Res.Remove(r);
            }
        }
        foreach (var g in Res.GroupBy(r => (r.DemandType, r.DemandNo, r.DemandLineNo)).ToList())
        {
            var dm = DemandOf(g.Key.DemandType, g.Key.DemandNo, g.Key.DemandLineNo);
            var ok = g.Where(r => dm != null && r.ItemId == dm.Item.Id && r.LocationId == dm.LocationId).ToList();
            foreach (var r in g.Except(ok)) Res.Remove(r);
            if (dm != null) Trim(ok, dm.Outstanding);
        }
        var rems = new Dictionary<int, Dictionary<int, decimal>>();
        foreach (var g in Res.Where(r => r.SupplyType == ResSupplyType.ItemLedger).GroupBy(r => r.SupplyIle).ToList())
        {
            var e = g.Key >= 1 && g.Key <= Iles.Count ? Iles[g.Key - 1] : null;
            if (e == null) { foreach (var r in g) Res.Remove(r); continue; }
            if (!rems.TryGetValue(e.ItemId, out var rem)) rems[e.ItemId] = rem = RemainingQtys(e.ItemId);
            Trim(g, rem.GetValueOrDefault(e.No));
        }
        foreach (var g in Res.Where(r => r.SupplyType == ResSupplyType.PurchaseLine).GroupBy(r => (r.SupplyNo, r.SupplyLineNo)).ToList())
        {
            var d = PurchDrafts.FirstOrDefault(x => x.No == g.Key.SupplyNo && x.Type == PurchDocType.Order);
            var l = d?.Lines.FirstOrDefault(x => x.LineNo == g.Key.SupplyLineNo && x.Type == PurchLineType.Item);
            var item = l == null ? null : M.Items.FirstOrDefault(i => i.No == l.No) ?? M.ItemByName(l.No);
            var ok = g.Where(r => d != null && item != null && r.ItemId == item.Id && r.LocationId == d.LocationId).ToList();
            foreach (var r in g.Except(ok)) Res.Remove(r);
            if (l != null) Trim(ok, Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom));
        }
    }
}
