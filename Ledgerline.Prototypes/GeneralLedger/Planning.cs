using System.Text.Json;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第三期 b (docs/ui-skeleton.md §8): 补货计划 (replenishment planning), BC style, without sales / production / assembly demand
// (the prototype has no sales orders). Items (商品卡片「补货」「计划」) and stockkeeping units (库存单位, per location) carry the
// reordering policy; 申请工作表「计算计划」nets each planning unit's projected available inventory (inventory + open purchase orders +
// inbound transfers + other worksheet lines − outbound transfers − open return orders) as of the planning horizon's ending date,
// and suggests 新建 (a purchase / transfer) when it is at or below the reorder point (or below safety stock), or 更改数量 / 取消
// an open purchase order that over-supplies. 「执行操作消息」 makes purchase order drafts (one per vendor + location, through
// PurchaseDocs.cs) and transfer orders (one per from + to location, TransferOrders.cs) and removes the lines. Planning never posts.

/// BC: Item / Stockkeeping Unit."Replenishment System" (the ones the prototype has; 调拨 only on stockkeeping units, as in BC).
public enum ReplenishmentSystem { Purchase, Transfer, Assembly }

/// BC: "Reordering Policy" (blank = the item is not planned).
public enum ReorderingPolicy { None, FixedReorderQty, MaximumQty, Order, LotForLot }

/// BC: Requisition Line."Action Message" (重新计划 is not suggested: the prototype has no time-phased demand to reschedule against).
public enum ReqAction { New, ChangeQty, Cancel }

public static class PlanningText
{
    public static string Text(this ReplenishmentSystem r) => r switch { ReplenishmentSystem.Purchase => "采购", ReplenishmentSystem.Assembly => "组装", _ => "调拨" };
    public static string Key(this ReplenishmentSystem r) => r switch { ReplenishmentSystem.Purchase => "purchase", ReplenishmentSystem.Assembly => "assembly", _ => "transfer" };

    public static ReplenishmentSystem ParseReplenishment(string? s, string field) => s switch
    {
        null or "" or "purchase" or "采购" => ReplenishmentSystem.Purchase,
        "transfer" or "调拨" => ReplenishmentSystem.Transfer,
        "assembly" or "组装" or "装配" => ReplenishmentSystem.Assembly,
        "prodOrder" or "生产订单" => throw new UiFieldException(field, "原型没有生产：补货系统只有采购、调拨、组装"),
        _ => throw new UiFieldException(field, $"补货系统看不懂：{s}（采购 / 调拨 / 组装）")
    };

    public static string Text(this ReorderingPolicy p) => p switch
    {
        ReorderingPolicy.None => "", ReorderingPolicy.FixedReorderQty => "固定再订购数量", ReorderingPolicy.MaximumQty => "最大数量",
        ReorderingPolicy.Order => "订单", _ => "批对批"
    };

    public static ReorderingPolicy ParsePolicy(string? s, string field) => s switch
    {
        null or "" or "none" or "无" or "（空）" => ReorderingPolicy.None,
        "fixed" or "fixedReorderQty" or "固定再订购数量" => ReorderingPolicy.FixedReorderQty,
        "maximum" or "maximumQty" or "最大数量" => ReorderingPolicy.MaximumQty,
        "order" or "订单" => ReorderingPolicy.Order,
        "lotForLot" or "lot-for-lot" or "批对批" => ReorderingPolicy.LotForLot,
        _ => throw new UiFieldException(field, $"再订购策略看不懂：{s}（固定再订购数量 / 最大数量 / 订单 / 批对批 / 空）")
    };

    public static string Text(this ReqAction a) => a switch { ReqAction.New => "新建", ReqAction.ChangeQty => "更改数量", _ => "取消" };
}

/// The replenishment and planning fields of an item card or a stockkeeping unit (BC: Replenishment / Planning FastTabs).
/// Quantities are in the item's base unit.
public class PlanningParams
{
    public ReplenishmentSystem Replenishment { get; set; }
    /// 供应商编号 (Vendor No.): the vendor card's contact id (0 = none).
    public int VendorId { get; set; }
    /// 调出地点代码 (Transfer-from Code), stockkeeping units with 调拨 only: the location id.
    public int TransferFromId { get; set; }
    /// 提前期计算 (Lead Time Calculation), a date formula (7D, 2W); blank = the vendor card's (purchase).
    public string LeadTime { get; set; } = "";
    public ReorderingPolicy Policy { get; set; }
    public decimal SafetyStock { get; set; }
    public decimal ReorderPoint { get; set; }
    public decimal ReorderQty { get; set; }
    public decimal MaxInventory { get; set; }
    public decimal MinOrderQty { get; set; }
    public decimal MaxOrderQty { get; set; }
    public decimal OrderMultiple { get; set; }

    public PlanningParams CopyParams() => new()
    {
        Replenishment = Replenishment == ReplenishmentSystem.Transfer ? ReplenishmentSystem.Purchase : Replenishment, VendorId = VendorId,
        LeadTime = LeadTime, Policy = Policy, SafetyStock = SafetyStock, ReorderPoint = ReorderPoint, ReorderQty = ReorderQty,
        MaxInventory = MaxInventory, MinOrderQty = MinOrderQty, MaxOrderQty = MaxOrderQty, OrderMultiple = OrderMultiple
    };
}

/// 库存单位 (Stockkeeping Unit): an item's planning fields at one location; they replace the item card's there.
public class StockkeepingUnit : PlanningParams
{
    public int ItemId { get; set; }
    public int LocationId { get; set; }
}

/// BC: Requisition Line. Quantity is in the line's unit (Uom "" = base, QtyPerUom 1).
public class ReqLine
{
    public int LineNo { get; set; }
    public ReqAction Action { get; set; }
    /// 接受操作消息 (Accept Action Message): only accepted lines are carried out.
    public bool Accept { get; set; } = true;
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    public int LocationId { get; set; }
    public ReplenishmentSystem Replenishment { get; set; }
    public int VendorId { get; set; }
    public int TransferFromId { get; set; }
    /// 原数量 (Original Quantity): the purchase order line's quantity before 更改数量 / 取消.
    public decimal OriginalQty { get; set; }
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    public decimal DirectUnitCost { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime OrderDate { get; set; }
    /// 参考订单编号 / 行号 (Ref. Order No.): the purchase order line a 更改数量 / 取消 acts on.
    public string RefOrderNo { get; set; } = "";
    public int RefLineNo { get; set; }
    /// 计划说明: why the plan suggested this line (prototype addition; BC shows it through Order Tracking / Planning Components).
    public string Note { get; set; } = "";
}

/// BC: Requisition Wksh. Name (a batch of the 申请 template) with its lines.
public class ReqWorksheet
{
    public string Name { get; set; } = "";
    public int LastLineNo { get; set; }
    public List<ReqLine> Lines { get; set; } = new();
}

/// Everything planning keeps besides the item cards: stockkeeping units and requisition worksheets.
public class PlanningData
{
    public List<StockkeepingUnit> Skus { get; set; } = new();
    public List<ReqWorksheet> Worksheets { get; set; } = new();
    public bool IsEmpty => Skus.Count == 0 && Worksheets.All(w => w.Lines.Count == 0);
}

/// One item's projected availability in a planning unit (the item card's locations, or one stockkeeping unit's location).
public record Availability(decimal Inventory, decimal ScheduledReceipts, decimal PlannedReceipts, decimal GrossRequirement)
{
    public decimal Projected => Inventory + ScheduledReceipts + PlannedReceipts - GrossRequirement;
}

public partial class GlBook
{
    public PlanningData Plan { get; set; } = new();

    public const string DefaultReqBatch = "默认";

    // ---------- one unit of work: worksheets, stockkeeping units, the drafts carrying out creates ----------

    void PlanUndo()
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(Plan);
        OnUndo(() => Plan = JsonSerializer.Deserialize<PlanningData>(json)!);
    }

    /// Run a planning change as one unit: if it throws, worksheets, stockkeeping units, purchase drafts and transfer orders are as before.
    public T PlanUnit<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try { DraftsUndo(); InvUndo(); PlanUndo(); return f(); }
        catch (ArgumentException) { Rollback(mark, true); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    /// Put an item's planning fields back if the write fails (they are master data, outside the unit's snapshots).
    public void TouchPlanning(Item item)
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(item.Planning);
        var purch = item.PurchUom;
        OnUndo(() => { item.Planning = JsonSerializer.Deserialize<PlanningParams>(json)!; item.PurchUom = purch; });
    }

    // ---------- worksheets ----------

    public ReqWorksheet? FindReqBatch(string? name) =>
        Plan.Worksheets.FirstOrDefault(w => w.Name == (string.IsNullOrWhiteSpace(name) ? DefaultReqBatch : name.Trim()));

    public ReqWorksheet ReqBatch(string? name)
    {
        if (FindReqBatch(name) is { } w) return w;
        w = new ReqWorksheet { Name = string.IsNullOrWhiteSpace(name) ? DefaultReqBatch : name.Trim() };
        Plan.Worksheets.Add(w);
        return w;
    }

    public ReqLine ReqLineOf(ReqWorksheet w, int lineNo) => w.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new UiFieldException("lineNo", $"申请工作表 {w.Name} 没有第 {lineNo} 行（可能已被删除，请刷新）");

    ReqLine AddReqLine(ReqWorksheet w, int? before = null)
    {
        var l = new ReqLine { LineNo = w.LastLineNo += 10000, OrderDate = WorkDate, DueDate = WorkDate };
        var at = before is { } b ? w.Lines.FindIndex(x => x.LineNo == b) : -1;
        if (at >= 0) w.Lines.Insert(at, l); else w.Lines.Add(l);
        return l;
    }

    /// 新建行 by hand: a 新建 line to fill in (BC lets you enter requisition lines manually).
    public ReqLine NewReqLine(ReqWorksheet w, int? before)
    {
        var l = AddReqLine(w, before);
        l.Note = "手工录入";
        return l;
    }

    /// The planning fields in force for an item at a location: its stockkeeping unit's, else the item card's.
    public PlanningParams? ParamsAt(Item item, int locationId) =>
        (PlanningParams?)Plan.Skus.FirstOrDefault(s => s.ItemId == item.Id && s.LocationId == locationId) ?? item.Planning;

    /// 编号 on a manual line: the item's (or its stockkeeping unit's) replenishment system, vendor, purchase unit and cost.
    public void SetReqItem(ReqLine l, string no)
    {
        if (l.Action != ReqAction.New) throw new UiFieldException("no", "更改数量、取消的行指向一张采购订单，不能改商品");
        var item = GlOps.FindItem(M, no);
        if (item.Type != ItemType.Inventory) throw new UiFieldException("no", $"{item.Name} 不是库存商品，不能计划补货");
        if (item.Blocked) throw new UiFieldException("no", $"商品 {item.Name} 已冻结");
        l.ItemId = item.Id; l.Description = item.Name;
        if (l.LocationId == 0) l.LocationId = M.Locations.FirstOrDefault(x => !x.UseAsInTransit)?.Id ?? 0;
        var p = ParamsAt(item, l.LocationId) ?? new PlanningParams();
        l.Replenishment = p.Replenishment; l.VendorId = p.VendorId; l.TransferFromId = p.TransferFromId;
        SetReqUnit(l, item);
        RecalcReqDueDate(l);
    }

    /// 到期日 = 订单日期 + 提前期 (the item's / stockkeeping unit's, else the vendor's): again when the vendor or order date changes.
    public void RecalcReqDueDate(ReqLine l)
    {
        if (l.Action != ReqAction.New || M.ItemById(l.ItemId) is not { } item) return;
        l.DueDate = DateFormula.Calc(LeadTimeOf(ParamsAt(item, l.LocationId) ?? new PlanningParams(), l.Replenishment, l.VendorId), l.OrderDate);
    }

    /// A purchase line is in the item's 采购计量单位 (its direct unit cost per that unit); a transfer line in the base unit.
    void SetReqUnit(ReqLine l, Item item)
    {
        var u = l.Replenishment == ReplenishmentSystem.Purchase ? item.PurchUomOf() : new ItemUom { Code = item.Unit, QtyPer = 1 };
        var baseQty = Uom.Base(l.Quantity, l.QtyPerUom);
        l.Uom = u.Code == item.Unit ? "" : u.Code; l.QtyPerUom = u.QtyPer;
        l.Quantity = Uom.FromBase(baseQty, u.QtyPer);
        // An assembly line: the item's cost now (its rolled-up cost when it has no stock yet).
        l.DirectUnitCost = l.Replenishment == ReplenishmentSystem.Purchase ? ItemCostPer(item, u.QtyPer)
            : l.Replenishment == ReplenishmentSystem.Assembly ? AsmPlanningCost(item) : 0;
    }

    public void SetReqReplenishment(ReqLine l, ReplenishmentSystem r)
    {
        if (l.Action != ReqAction.New) throw new UiFieldException("replenishmentSystem", "更改数量、取消的行改的是采购订单，补货系统固定为采购");
        if (l.Replenishment == r) return;
        l.Replenishment = r;
        if (r != ReplenishmentSystem.Transfer) l.TransferFromId = 0;
        if (r != ReplenishmentSystem.Purchase) l.VendorId = 0;
        if (M.ItemById(l.ItemId) is { } item) SetReqUnit(l, item);
    }

    /// 提前期: the item's (stockkeeping unit's), else for a purchase the vendor card's (BC: Vendor."Lead Time Calculation").
    string LeadTimeOf(PlanningParams p, ReplenishmentSystem r, int vendorId) =>
        p.LeadTime != "" ? p.LeadTime : r == ReplenishmentSystem.Purchase && M.ContactById(vendorId) is { IsVendor: true } v ? v.Vend.LeadTime : "";

    // ---------- availability ----------

    /// The non-transit locations an item's card plans: those without a stockkeeping unit of the item.
    List<int> ItemLevelLocations(Item item)
    {
        var sku = Plan.Skus.Where(s => s.ItemId == item.Id).Select(s => s.LocationId).ToHashSet();
        return M.Locations.Where(l => !l.UseAsInTransit && !sku.Contains(l.Id)).Select(l => l.Id).ToList();
    }

    static DateTime DraftLineDate(PurchDraft d, PurchDraftLine l) => l.ExpectedReceiptDate ?? d.ExpectedReceiptDate ?? d.OrderDate;

    /// Open purchase order lines of an item at the locations, with their outstanding base quantity (BC: Qty. on Purch. Order).
    IEnumerable<(PurchDraft Doc, PurchDraftLine Line, decimal Outstanding, DateTime Date)> OpenOrderLines(Item item, ICollection<int> locs) =>
        PurchDrafts.Where(d => d.Type == PurchDocType.Order && locs.Contains(d.LocationId))
            .SelectMany(d => d.Lines.Where(l => l.Type == PurchLineType.Item && l.No == item.No)
                .Select(l => (d, l, Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom), DraftLineDate(d, l))))
            .Where(x => x.Item3 > 0);

    /// Projected availability of an item at the locations up to a date: what is on hand, plus supply (open purchase orders, inbound
    /// transfers incl. in transit, worksheet lines) dated up to it, less demand (outbound transfers not shipped, return orders not
    /// shipped, planned transfers out). No sales demand: the prototype has no sales orders.
    public Availability AvailabilityOf(Item item, ICollection<int> locs, DateTime to, ReqWorksheet? skip = null, decimal extraDemand = 0)
    {
        var inv = ItemIles(item.Id).Where(e => locs.Contains(e.LocationId)).Sum(e => e.Qty);
        var po = OpenOrderLines(item, locs).Where(x => x.Date <= to).Sum(x => x.Outstanding);
        var tin = TransferOrders.Where(t => locs.Contains(t.ToId)).SelectMany(t => t.Lines)
            .Where(l => l.ItemId == item.Id && (l.ReceiptDate ?? DateTime.MinValue) <= to).Sum(l => Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom));
        var tout = TransferOrders.Where(t => locs.Contains(t.FromId)).SelectMany(t => t.Lines)
            .Where(l => l.ItemId == item.Id && (l.ShipmentDate ?? DateTime.MinValue) <= to).Sum(l => Uom.Base(l.Quantity - l.QtyShipped, l.QtyPerUom));
        var ret = PurchDrafts.Where(d => d.Type == PurchDocType.ReturnOrder && locs.Contains(d.LocationId) && d.PostingDate <= to)
            .SelectMany(d => d.Lines).Where(l => l.Type == PurchLineType.Item && l.No == item.No).Sum(l => Uom.Base(l.Quantity - l.ReturnQtyShipped, l.QtyPerUom));
        decimal planned = 0, plannedOut = 0;
        foreach (var w in Plan.Worksheets.Where(w => w != skip))
            foreach (var l in w.Lines.Where(l => l.ItemId == item.Id))
            {
                var q = Uom.Base(l.Quantity, l.QtyPerUom);
                switch (l.Action)
                {
                    case ReqAction.New:
                        if (locs.Contains(l.LocationId) && l.DueDate <= to) planned += q;
                        if (l.Replenishment == ReplenishmentSystem.Transfer && locs.Contains(l.TransferFromId) && l.OrderDate <= to) plannedOut += q;
                        break;
                    default:
                        // 更改数量 / 取消: the order line's change (it is counted under scheduled receipts as it is now).
                        if (PurchDrafts.FirstOrDefault(d => d.No == l.RefOrderNo) is { } d && locs.Contains(d.LocationId)
                            && d.Lines.FirstOrDefault(x => x.LineNo == l.RefLineNo) is { } dl && DraftLineDate(d, dl) <= to)
                            planned += Uom.Base((l.Action == ReqAction.Cancel ? dl.QtyReceived : l.Quantity) - dl.Quantity, dl.QtyPerUom);
                        break;
                }
            }
        // Assembly orders (Assembly.cs): what they will output is a scheduled receipt; what their lines will consume is demand.
        var (asmIn, asmOut) = AssemblyAvailability(item, locs, to);
        return new Availability(inv, po + tin + asmIn, planned, tout + ret + plannedOut + extraDemand + asmOut);
    }

    // ---------- 计算计划 (Calculate Plan) ----------

    record PlanTarget(Item Item, PlanningParams P, List<int> Locs, int OrderLocId, StockkeepingUnit? Sku);

    /// What the plan covers: each stockkeeping unit with a policy (at its location), and each item card with a policy (at the
    /// locations without a stockkeeping unit; new orders go to the vendor card's location if it is one of them, else the first).
    List<PlanTarget> PlanTargets(Item? only, int? location)
    {
        var res = new List<PlanTarget>();
        foreach (var item in M.Items.Where(i => i.Type == ItemType.Inventory && !i.Blocked && (only == null || i == only)))
        {
            foreach (var s in Plan.Skus.Where(s => s.ItemId == item.Id && s.Policy != ReorderingPolicy.None && (location == null || s.LocationId == location)))
                res.Add(new(item, s, [s.LocationId], s.LocationId, s));
            if (item.Planning is not { Policy: not ReorderingPolicy.None } p) continue;
            var locs = ItemLevelLocations(item);
            if (locs.Count == 0) continue;
            var vloc = M.ContactById(p.VendorId) is { IsVendor: true } v ? M.Locations.FirstOrDefault(l => l.Name == v.Vend.LocationCode)?.Id : null;
            var orderLoc = vloc is int vl && locs.Contains(vl) ? vl : locs[0];
            if (location == null || locs.Contains(location.Value)) res.Add(new(item, p, locs, orderLoc, null));
        }
        // Transfers first: what they will take from their transfer-from location is demand there in this same run.
        return res.OrderBy(t => t.P.Replenishment == ReplenishmentSystem.Transfer ? 0 : 1).ToList();
    }

    /// 计算计划: replace the batch's lines for the items planned with new suggestions; other batches' lines count as planned supply.
    public string CalculatePlan(ReqWorksheet w, DateTime start, DateTime end, string? itemNo, string? locationCode)
    {
        if (end < start) throw new UiFieldException("endingDate", $"结束日期 {end:yyyy-MM-dd} 早于开始日期 {start:yyyy-MM-dd}");
        var only = string.IsNullOrEmpty(itemNo) ? null : GlOps.FindItem(M, itemNo);
        int? loc = string.IsNullOrEmpty(locationCode) ? null
            : (M.Locations.FirstOrDefault(l => l.Name == locationCode) ?? throw new UiFieldException("location", $"找不到地点：{locationCode}")).Id;
        var targets = PlanTargets(only, loc);
        if (targets.Count == 0)
            throw new ArgumentException(only != null ? $"商品 {only.Name} 没有再订购策略（在「商品补货和计划参数」或「库存单位」里设）"
                : "没有设了再订购策略的商品：先在「商品补货和计划参数」里给商品设再订购策略、再订购点等");
        var planned = targets.Select(t => t.Item.Id).ToHashSet();
        w.Lines.RemoveAll(l => planned.Contains(l.ItemId));
        var runDemand = new Dictionary<(int Item, int Loc), decimal>();
        int news = 0, changes = 0;
        foreach (var t in targets)
        {
            var extra = t.Locs.Sum(lc => runDemand.GetValueOrDefault((t.Item.Id, lc)));
            var a = AvailabilityOf(t.Item, t.Locs, end, w, extra);
            var proj = a.Projected;
            var p = t.P;
            var (need, why) = NeedOf(p, proj);
            var where = t.Sku != null ? $"（地点 {M.LocName(t.OrderLocId)}）" : "";
            if (need > 0)
            {
                foreach (var q in Split(p, need))
                {
                    var l = AddReqLine(w);
                    l.Action = ReqAction.New; l.ItemId = t.Item.Id; l.Description = t.Item.Name; l.LocationId = t.OrderLocId;
                    l.Replenishment = p.Replenishment; l.VendorId = p.Replenishment == ReplenishmentSystem.Purchase ? p.VendorId : 0;
                    if (p.Replenishment == ReplenishmentSystem.Assembly && (t.Item.AssemblyBom?.Count ?? 0) == 0) { l.Accept = false; l.Note = "商品没有组装物料清单；"; }
                    l.TransferFromId = p.Replenishment == ReplenishmentSystem.Transfer ? p.TransferFromId : 0;
                    l.Quantity = q; l.Uom = ""; l.QtyPerUom = 1;
                    SetReqUnit(l, t.Item);
                    // A purchase unit bigger than the base unit is ordered in whole units (rounded up).
                    if (l.QtyPerUom > 1 && l.Quantity != Math.Ceiling(l.Quantity)) l.Quantity = Math.Ceiling(l.Quantity);
                    l.OrderDate = start;
                    l.DueDate = DateFormula.Calc(LeadTimeOf(p, l.Replenishment, l.VendorId), start);
                    l.Note += $"预计可用 {proj:0.#####}{where}：{why}";
                    if (l.Replenishment == ReplenishmentSystem.Purchase && l.VendorId == 0) { l.Accept = false; l.Note += "；没有供应商编号，填上再接受"; }
                    if (l.Replenishment == ReplenishmentSystem.Transfer)
                    {
                        if (l.TransferFromId == 0) { l.Accept = false; l.Note += "；库存单位没有调出地点代码"; }
                        else runDemand[(t.Item.Id, l.TransferFromId)] = runDemand.GetValueOrDefault((t.Item.Id, l.TransferFromId)) + q;
                    }
                    news++;
                }
                continue;
            }
            // Over-supply: reduce open purchase orders (latest first) down to the overflow level; never below what was received.
            var excess = proj - Overflow(p);
            if (excess <= 0 || p.Replenishment != ReplenishmentSystem.Purchase) continue;
            foreach (var (d, dl, outstanding, date) in OpenOrderLines(t.Item, t.Locs).Where(x => x.Date <= end && x.Doc.Status == PurchStatus.Open)
                         .OrderByDescending(x => x.Date).ThenByDescending(x => x.Doc.No).ThenByDescending(x => x.Line.LineNo).ToList())
            {
                if (excess <= 0) break;
                if (w.Lines.Any(l => l.RefOrderNo == d.No && l.RefLineNo == dl.LineNo)) continue;
                var cut = Math.Min(excess, outstanding);
                // Keep what the order modifiers made: cut in whole order multiples, and leave at least the minimum order quantity
                // (unless the whole line goes). Otherwise rounding up a new order would be cut back by the next plan.
                var lineBase = Uom.Base(dl.Quantity, dl.QtyPerUom);
                if (cut < outstanding || dl.QtyReceived != 0)
                {
                    if (p.OrderMultiple > 0) cut = Math.Floor(cut / p.OrderMultiple) * p.OrderMultiple;
                    if (lineBase - cut < p.MinOrderQty) cut = Math.Max(0, lineBase - p.MinOrderQty);
                    cut = Math.Min(cut, outstanding);
                }
                var cutUnits = dl.QtyPerUom == 1 ? cut : Math.Floor(Uom.FromBase(cut, dl.QtyPerUom));
                if (cutUnits <= 0) continue;
                var l = AddReqLine(w);
                l.Action = cutUnits >= dl.Quantity - dl.QtyReceived && dl.QtyReceived == 0 && dl.QtyInvoiced == 0 ? ReqAction.Cancel : ReqAction.ChangeQty;
                l.ItemId = t.Item.Id; l.Description = t.Item.Name; l.LocationId = d.LocationId; l.Replenishment = ReplenishmentSystem.Purchase;
                l.VendorId = d.VendorId; l.OriginalQty = dl.Quantity; l.Quantity = l.Action == ReqAction.Cancel ? 0 : dl.Quantity - cutUnits;
                l.Uom = dl.Uom; l.QtyPerUom = dl.QtyPerUom; l.DirectUnitCost = dl.DirectUnitCost;
                l.DueDate = date; l.OrderDate = d.OrderDate; l.RefOrderNo = d.No; l.RefLineNo = dl.LineNo;
                l.Note = $"预计可用 {proj:0.#####}{where} 超过{(p.Policy == ReorderingPolicy.MaximumQty ? "最大库存" : "需要的水平")} {Overflow(p):0.#####}：采购订单 {d.No} 第 {dl.LineNo} 行多了 {Uom.Base(cutUnits, dl.QtyPerUom):0.#####}";
                excess -= Uom.Base(cutUnits, dl.QtyPerUom);
                changes++;
            }
        }
        return news + changes == 0
            ? $"计算计划完成（{start:yyyy-MM-dd} ~ {end:yyyy-MM-dd}，{targets.Count} 个计划单元）：没有要补货或调整的"
            : $"计算计划完成（{start:yyyy-MM-dd} ~ {end:yyyy-MM-dd}，{targets.Count} 个计划单元）：{string.Join("，", new[] { news > 0 ? $"{news} 行新建" : "", changes > 0 ? $"{changes} 行更改数量 / 取消" : "" }.Where(x => x != ""))}";
    }

    /// How much to order (base units) for a projected available inventory, and why. BC: a reorder is triggered when the projected
    /// inventory is at or below the reorder point (fixed / maximum), or below the safety stock (all policies).
    internal static (decimal Need, string Why) NeedOf(PlanningParams p, decimal proj)
    {
        var belowSafety = proj < p.SafetyStock;
        switch (p.Policy)
        {
            case ReorderingPolicy.FixedReorderQty:
                if (proj > p.ReorderPoint && !belowSafety) return (0, "");
                if (p.ReorderQty <= 0)
                {
                    var q0 = Math.Max(p.ReorderPoint, p.SafetyStock) - proj + (proj <= p.ReorderPoint ? 1 : 0);
                    return (Modify(p, q0), $"再订购数量为 0，补到再订购点以上");
                }
                var q = p.ReorderQty;
                while (proj + q <= p.ReorderPoint || proj + q < p.SafetyStock) q += p.ReorderQty;
                return (Modify(p, q), $"{(belowSafety ? $"低于安全库存 {p.SafetyStock:0.#####}" : $"不高于再订购点 {p.ReorderPoint:0.#####}")}，按固定再订购数量 {p.ReorderQty:0.#####}{(q > p.ReorderQty ? $" × {q / p.ReorderQty:0}" : "")}");
            case ReorderingPolicy.MaximumQty:
                if (proj > p.ReorderPoint && !belowSafety) return (0, "");
                var top = Math.Max(p.MaxInventory, p.SafetyStock);
                if (top <= proj) return (0, "");
                return (Modify(p, top - proj), $"{(belowSafety ? $"低于安全库存 {p.SafetyStock:0.#####}" : $"不高于再订购点 {p.ReorderPoint:0.#####}")}，补到最大库存 {top:0.#####}");
            case ReorderingPolicy.LotForLot:
                if (!belowSafety) return (0, "");
                return (Modify(p, p.SafetyStock - proj), $"批对批：没有需求，补到安全库存 {p.SafetyStock:0.#####}");
            case ReorderingPolicy.Order:
                if (proj >= 0) return (0, "");
                return (Modify(p, -proj), "订单：补上负的预计可用量（订单策略不用安全库存）");
            default:
                return (0, "");
        }
    }

    /// Order modifiers (BC): at least 最小订单数量, rounded up to 订单倍数.
    static decimal Modify(PlanningParams p, decimal q)
    {
        q = Math.Max(q, p.MinOrderQty);
        if (p.OrderMultiple > 0) q = Math.Ceiling(q / p.OrderMultiple) * p.OrderMultiple;
        return q;
    }

    /// 最大订单数量: a bigger quantity becomes several lines (BC makes several supply orders), each a multiple of 订单倍数.
    static List<decimal> Split(PlanningParams p, decimal q)
    {
        var max = p.MaxOrderQty;
        if (max <= 0 || q <= max) return [q];
        if (p.OrderMultiple > 0) max = Math.Max(p.OrderMultiple, Math.Floor(max / p.OrderMultiple) * p.OrderMultiple);
        var res = new List<decimal>();
        while (q > 0) { var c = Math.Min(max, q); res.Add(c); q -= c; }
        return res;
    }

    /// The projected level above which supply is surplus (BC's overflow level): maximum inventory, else reorder point + reorder
    /// quantity (fixed), the safety stock (lot-for-lot), 0 (order).
    static decimal Overflow(PlanningParams p) => p.Policy switch
    {
        ReorderingPolicy.MaximumQty => Math.Max(p.MaxInventory, p.SafetyStock),
        ReorderingPolicy.FixedReorderQty => p.MaxInventory > 0 ? p.MaxInventory : p.ReorderQty > 0 ? Math.Max(p.ReorderPoint + p.ReorderQty, p.SafetyStock) : decimal.MaxValue,
        ReorderingPolicy.LotForLot => p.SafetyStock,
        ReorderingPolicy.Order => 0,
        _ => decimal.MaxValue
    };

    // ---------- 执行操作消息 (Carry Out Action Message) ----------

    /// The accepted lines become documents: 新建 purchase lines → one purchase order per vendor + location; 新建 transfer lines → one
    /// transfer order per transfer-from + location; 更改数量 → the order line's quantity; 取消 → the order line is deleted (and the
    /// order, if nothing is left). The lines carried out leave the worksheet.
    public InvResult CarryOutActionMessages(ReqWorksheet w)
    {
        var lines = w.Lines.Where(l => l.Accept).ToList();
        if (lines.Count == 0) throw new ArgumentException($"申请工作表 {w.Name} 没有勾「接受操作消息」的行（BC：There is nothing to carry out）");
        foreach (var l in lines)
        {
            string At() => $"第 {l.LineNo} 行（{l.Description}）";
            if (M.ItemById(l.ItemId) == null) throw new ArgumentException($"{At()}没有商品编号");
            if (l.Action == ReqAction.New)
            {
                if (l.Quantity <= 0) throw new ArgumentException($"{At()}的数量要大于 0");
                if (l.LocationId == 0) throw new ArgumentException($"{At()}没有地点代码");
                if (l.Replenishment == ReplenishmentSystem.Purchase && M.ContactById(l.VendorId) is not { IsVendor: true })
                    throw new ArgumentException($"{At()}没有供应商编号（BC：Vendor No. must have a value）");
                if (l.Replenishment == ReplenishmentSystem.Transfer && (l.TransferFromId == 0 || l.TransferFromId == l.LocationId))
                    throw new ArgumentException($"{At()}要有调出地点代码，且不能等于地点代码");
                if (l.Replenishment == ReplenishmentSystem.Assembly && (M.ItemById(l.ItemId)!.AssemblyBom?.Count ?? 0) == 0)
                    throw new ArgumentException($"{At()}：商品没有组装物料清单，不能建组装单（在商品卡片「组装物料清单」里建）");
            }
        }
        var made = new List<string>();
        object? open = null;
        int orders = 0, transfers = 0;
        foreach (var g in lines.Where(l => l.Action == ReqAction.New && l.Replenishment == ReplenishmentSystem.Purchase).GroupBy(l => (l.VendorId, l.LocationId)))
        {
            var v = M.ContactById(g.Key.VendorId)!;
            var d = NewDraft(PurchDocType.Order);
            SetVendor(d, v.Vend.No);
            d.LocationId = g.Key.LocationId;
            d.OrderDate = g.Min(l => l.OrderDate);
            d.ExpectedReceiptDate = g.Min(l => l.DueDate);
            foreach (var l in g)
            {
                var item = M.ItemById(l.ItemId)!;
                var n = NewDraftLine(d);
                n.Type = PurchLineType.Item;
                SetLineNo(d, n, item.No);
                SetLineUom(d, n, l.Uom == "" ? item.Unit : l.Uom);
                if (l.DirectUnitCost > 0) n.DirectUnitCost = l.DirectUnitCost;
                n.Description = l.Description == "" ? n.Description : l.Description;
                SetQuantity(d, n, l.Quantity);
                n.ExpectedReceiptDate = l.DueDate;
            }
            made.Add($"采购订单 {d.No}（{v.Name}，{M.LocName(d.LocationId)}）");
            open = new { page = "ap.order", @params = new Dictionary<string, string> { ["no"] = d.No } };
            orders++;
        }
        foreach (var l in lines.Where(l => l.Action != ReqAction.New))
        {
            var d = PurchDrafts.FirstOrDefault(x => x.No == l.RefOrderNo && x.Type == PurchDocType.Order)
                ?? throw new ArgumentException($"第 {l.LineNo} 行：找不到采购订单 {l.RefOrderNo}（可能已经收货完或删除）：重新计算计划");
            var dl = d.Lines.FirstOrDefault(x => x.LineNo == l.RefLineNo)
                ?? throw new ArgumentException($"第 {l.LineNo} 行：采购订单 {d.No} 没有第 {l.RefLineNo} 行了：重新计算计划");
            if (d.Status != PurchStatus.Open)
                throw new ArgumentException($"第 {l.LineNo} 行：采购订单 {d.No} 的状态是「{d.Status.Text()}」，先重新打开才能{l.Action.Text()}（BC：Status must be equal to 'Open'）");
            if (dl.Quantity != l.OriginalQty)
                throw new ArgumentException($"第 {l.LineNo} 行：采购订单 {d.No} 第 {dl.LineNo} 行的数量已经变成 {dl.Quantity:0.#####}（计划时是 {l.OriginalQty:0.#####}）：重新计算计划");
            if (l.Action == ReqAction.ChangeQty)
            {
                SetQuantity(d, dl, l.Quantity);
                made.Add($"采购订单 {d.No} 第 {dl.LineNo} 行数量 {l.OriginalQty:0.#####} → {l.Quantity:0.#####}");
            }
            else
            {
                if (dl.QtyReceived != 0 || dl.QtyInvoiced != 0) throw new ArgumentException($"第 {l.LineNo} 行：采购订单 {d.No} 第 {dl.LineNo} 行已经收货或开票，不能取消");
                d.Lines.Remove(dl);
                if (d.Lines.Count == 0) { DeleteDraft(d); made.Add($"采购订单 {d.No} 已取消（删除）"); }
                else made.Add($"采购订单 {d.No} 第 {dl.LineNo} 行已取消（删除）");
            }
            open ??= PurchDrafts.Contains(d) ? new { page = "ap.order", @params = new Dictionary<string, string> { ["no"] = d.No } }
                : new { page = "ap.orders", @params = new Dictionary<string, string>() };
            orders++;
        }
        foreach (var g in lines.Where(l => l.Action == ReqAction.New && l.Replenishment == ReplenishmentSystem.Transfer).GroupBy(l => (l.TransferFromId, l.LocationId)))
        {
            var t = NewTransferOrder();
            t.FromId = g.Key.TransferFromId; t.ToId = g.Key.LocationId;
            t.ShipmentDate = g.Min(l => l.OrderDate); t.ReceiptDate = g.Min(l => l.DueDate);
            foreach (var l in g)
            {
                var item = M.ItemById(l.ItemId)!;
                var tl = NewTransferLine(t);
                tl.ItemId = item.Id; tl.Description = l.Description == "" ? item.Name : l.Description;
                (tl.Uom, tl.QtyPerUom) = (l.Uom, l.QtyPerUom);
                SetTransferQty(tl, l.Quantity);
                tl.ShipmentDate = l.OrderDate; tl.ReceiptDate = l.DueDate;
            }
            made.Add($"调拨单 {t.No}（{M.LocName(t.FromId)} → {M.LocName(t.ToId)}）");
            open ??= new { page = "inv.transfer-order", @params = new Dictionary<string, string> { ["no"] = t.No } };
            transfers++;
        }
        // 组装: one assembly order per line (BC makes one supply order per planning line).
        var assemblies = 0;
        foreach (var l in lines.Where(l => l.Action == ReqAction.New && l.Replenishment == ReplenishmentSystem.Assembly))
        {
            var a = AssemblyFromPlan(l);
            made.Add($"组装单 {a.No}（{l.Description} {a.Quantity:0.#####}，{M.LocName(a.LocationId)}）");
            open ??= new { page = "inv.assembly-order", @params = new Dictionary<string, string> { ["no"] = a.No } };
            assemblies++;
        }
        foreach (var l in lines) w.Lines.Remove(l);
        if (orders + transfers + assemblies > 1)
            open = orders > 0 ? new { page = "ap.orders", @params = new Dictionary<string, string>() }
                : transfers > 0 ? new { page = "inv.transfer-orders", @params = new Dictionary<string, string>() }
                : new { page = "inv.assembly-orders", @params = new Dictionary<string, string>() };
        return new InvResult($"已执行 {lines.Count} 行操作消息：{string.Join("；", made)}", open);
    }
}
