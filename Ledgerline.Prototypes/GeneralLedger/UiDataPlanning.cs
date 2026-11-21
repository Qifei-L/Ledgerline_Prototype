namespace Ledgerline.Prototypes.GeneralLedger;

/// 补货计划's data sources (registered from UiWritePlanning.Register):
///   requisition-lines?batch=          申请工作表 lines (Journal page); record = the footer
///   requisition-batches               the batch filter's options
///   item-planning?item=               商品补货和计划参数: one row per inventory item with the card's replenishment / planning fields
///   skus?item=                        库存单位 of an item
///   item-availability?item=&location=&endingDate=   商品可用量 (Item Availability by Period, simplified): one row per item
///   reordering-policies, replenishment-systems       choice lookups
/// It also adds the planning fields and 采购订单数量 to the item card's record (source "item").
public static partial class UiData
{
    public static void RegisterPlanning()
    {
        Sources["requisition-lines"] = (gl, q) => ReqOut(gl, Str(q, "batch"), q);
        Sources["requisition-batches"] = ReqBatches;
        Sources["item-planning"] = (gl, q) => List(ItemPlanningRows(gl, Str(q, "item")), q, ["itemNo", "description", "vendorNo", "reorderingPolicy"]);
        Sources["skus"] = (gl, q) => List(Str(q, "item") is { } no ? SkuRows(gl, no) : gl.Plan.Skus.Select(s => SkuRow(gl, s)).ToList(), q, ["itemNo", "locationCode", "description"]);
        Sources["item-availability"] = ItemAvailability;
        var item = Sources["item"];
        Sources["item"] = (gl, q) => ItemCardPlanning(gl, q, item(gl, q));
    }

    static string VendorNoOf(GlBook gl, int id) => gl.M.ContactById(id) is { IsVendor: true } c ? c.Vend.No : "";
    static string VendorNameOf(GlBook gl, int id) => gl.M.ContactById(id) is { IsVendor: true } c ? c.Name : "";

    /// The planning fields as the pages show them (item card, 商品补货和计划参数, 库存单位).
    static void PlanningFields(GlBook gl, Row r, PlanningParams? p)
    {
        p ??= new PlanningParams();
        r["replenishmentSystem"] = p.Replenishment.Text();
        r["vendorNo"] = VendorNoOf(gl, p.VendorId);
        r["vendorName"] = VendorNameOf(gl, p.VendorId);
        r["leadTimeCalculation"] = p.LeadTime;
        r["reorderingPolicy"] = p.Policy.Text();
        r["safetyStockQuantity"] = p.SafetyStock;
        r["reorderPoint"] = p.ReorderPoint;
        r["reorderQuantity"] = p.ReorderQty;
        r["maximumInventory"] = p.MaxInventory;
        r["minimumOrderQuantity"] = p.MinOrderQty;
        r["maximumOrderQuantity"] = p.MaxOrderQty;
        r["orderMultiple"] = p.OrderMultiple;
    }

    /// 采购订单数量 (Qty. on Purch. Order): open order lines not received yet, in base units.
    static decimal QtyOnPurchOrder(GlBook gl, Item i) => gl.PurchDrafts.Where(d => d.Type == PurchDocType.Order).SelectMany(d => d.Lines)
        .Where(l => l.Type == PurchLineType.Item && l.No == i.No).Sum(l => Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom));

    static object ItemCardPlanning(GlBook gl, IQueryCollection q, object res)
    {
        if (res is not Row r || r.GetValueOrDefault("record") is not Row rec) return res;
        var i = ItemOf(gl, Str(q, "no"));
        PlanningFields(gl, rec, i.Planning);
        rec["stockkeepingUnitExists"] = YesNoText(gl.Plan.Skus.Any(s => s.ItemId == i.Id));
        rec["qtyOnPurchOrder"] = QtyOnPurchOrder(gl, i);
        return r;
    }

    public static List<Row> ItemPlanningRows(GlBook gl, string? item) =>
        gl.M.Items.Where(i => i.Type == ItemType.Inventory && (item == null || i.No == item || i.Name == item)).OrderBy(i => i.No, StringComparer.Ordinal).Select(i =>
        {
            var r = R(("itemNo", i.No), ("description", i.Name), ("baseUnit", i.Unit), ("inventory", gl.ItemQty(i.Id)),
                ("purchUnitOfMeasure", i.PurchUom == "" ? i.Unit : i.PurchUom), ("skuCount", gl.Plan.Skus.Count(s => s.ItemId == i.Id)));
            PlanningFields(gl, r, i.Planning);
            return r;
        }).ToList();

    static Row SkuRow(GlBook gl, StockkeepingUnit s)
    {
        var i = gl.M.ItemById(s.ItemId);
        var r = R(("itemNo", i?.No), ("description", i?.Name), ("locationCode", gl.M.LocName(s.LocationId)),
            ("transferFromCode", s.TransferFromId == 0 ? null : gl.M.LocName(s.TransferFromId)),
            ("inventory", i == null ? 0 : gl.ItemIles(i.Id).Where(e => e.LocationId == s.LocationId).Sum(e => e.Qty)));
        PlanningFields(gl, r, s);
        return r;
    }

    public static List<Row> SkuRows(GlBook gl, string itemNo)
    {
        var item = GlOps.FindItem(gl.M, itemNo);
        return gl.Plan.Skus.Where(s => s.ItemId == item.Id).OrderBy(s => gl.M.LocName(s.LocationId)).Select(s => SkuRow(gl, s)).ToList();
    }

    // ---------- requisition worksheet ----------

    public static Row ReqOut(GlBook gl, string? batch, IQueryCollection? q)
    {
        var w = gl.FindReqBatch(batch);
        var m = gl.M;
        var rows = (w?.Lines ?? []).Select(l =>
        {
            var item = m.ItemById(l.ItemId);
            return R(("lineNo", l.LineNo), ("actionMessage", l.Action.Text()), ("acceptActionMessage", YesNoText(l.Accept)), ("type", "商品"),
                ("no", item?.No), ("description", l.Description), ("locationCode", l.LocationId == 0 ? null : m.LocName(l.LocationId)),
                ("originalQuantity", l.Action == ReqAction.New ? null : l.OriginalQty), ("quantity", l.Quantity),
                ("unitOfMeasureCode", item == null ? null : l.Uom != "" ? l.Uom : item.Unit), ("quantityBase", Uom.Base(l.Quantity, l.QtyPerUom)),
                ("directUnitCost", l.DirectUnitCost), ("dueDate", D(l.DueDate)), ("orderDate", D(l.OrderDate)),
                ("vendorNo", l.VendorId == 0 ? null : VendorNoOf(gl, l.VendorId)), ("vendorName", VendorNameOf(gl, l.VendorId)),
                ("replenishmentSystem", l.Replenishment.Text()), ("transferFromCode", l.TransferFromId == 0 ? null : m.LocName(l.TransferFromId)),
                ("refOrderNo", l.RefOrderNo == "" ? null : l.RefOrderNo), ("planningNote", l.Note), ("itemDescription", item?.Name),
                ("isNew", l.Action == ReqAction.New));
        }).ToList();
        var res = List(rows, q ?? Query(), ["no", "description", "vendorNo", "vendorName", "locationCode", "refOrderNo"], "quantityBase");
        var last = rows.LastOrDefault();
        res["record"] = R(("batch", w?.Name ?? (string.IsNullOrEmpty(batch) ? GlBook.DefaultReqBatch : batch)), ("lineCount", rows.Count),
            ("acceptedCount", (w?.Lines ?? []).Count(l => l.Accept)), ("itemDescription", last?["itemDescription"]));
        return res;
    }

    static object ReqBatches(GlBook gl, IQueryCollection q)
    {
        var rows = gl.Plan.Worksheets.Select(w => R(("name", w.Name), ("label", $"{w.Lines.Count} 行"), ("lines", w.Lines.Count))).ToList();
        if (rows.All(r => (string?)r["name"] != GlBook.DefaultReqBatch)) rows.Insert(0, R(("name", GlBook.DefaultReqBatch), ("label", "0 行"), ("lines", 0)));
        return List(rows, q, ["name"]);
    }

    // ---------- 商品可用量 ----------

    /// One row per inventory item (only planned ones unless all=true): inventory, scheduled receipts (open purchase orders and inbound
    /// transfers), planned receipts (requisition worksheet lines), gross requirement (outbound transfers, return orders), projected
    /// available balance up to the ending date, at one location or all (excluding in transit).
    static object ItemAvailability(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var end = Date(q, "endingDate") ?? gl.WorkDate.AddMonths(3);
        var locCode = Str(q, "location");
        var loc = locCode == null ? null : m.Locations.FirstOrDefault(l => l.Name == locCode) ?? throw new ArgumentException($"找不到地点：{locCode}");
        var only = Str(q, "item");
        var all = Bool(q, "all") == true;
        var locs = loc != null ? [loc.Id] : m.Locations.Where(l => !l.UseAsInTransit).Select(l => l.Id).ToList();
        var rows = m.Items.Where(i => i.Type == ItemType.Inventory && (only == null || i.No == only || i.Name == only)
                && (all || only != null || i.Planning is { Policy: not ReorderingPolicy.None } || gl.Plan.Skus.Any(s => s.ItemId == i.Id && s.Policy != ReorderingPolicy.None)))
            .OrderBy(i => i.No, StringComparer.Ordinal).Select(i =>
            {
                var a = gl.AvailabilityOf(i, locs, end);
                var p = loc != null ? gl.ParamsAt(i, loc.Id) : i.Planning;
                var r = R(("itemNo", i.No), ("description", i.Name), ("baseUnit", i.Unit), ("inventory", a.Inventory),
                    ("scheduledReceipts", a.ScheduledReceipts), ("plannedReceipts", a.PlannedReceipts), ("grossRequirement", a.GrossRequirement),
                    ("projectedAvailableBalance", a.Projected), ("qtyOnPurchOrder", QtyOnPurchOrder(gl, i)), ("endingDate", D(end)),
                    // 预留 (Reservations.cs): reservations tie existing supply to existing demand, both already counted above once, so the
                    // projection does not change; what is reserved is no longer free for other demand.
                    ("reservedQtyOnInventory", gl.ReservedInventory(i.Id, locs)), ("reservedQtyOnPurchOrders", gl.ReservedOnOrders(i.Id, locs)),
                    ("availableInventory", a.Inventory - gl.ReservedInventory(i.Id, locs)));
                PlanningFields(gl, r, p);
                r["belowReorderPoint"] = p != null && GlBook.NeedOf(p, a.Projected).Need > 0 ? "是" : "否";
                return r;
            });
        return List(rows, q, ["itemNo", "description", "vendorNo"], "inventory", "scheduledReceipts", "plannedReceipts", "grossRequirement", "projectedAvailableBalance",
            "reservedQtyOnInventory", "reservedQtyOnPurchOrders", "availableInventory");
    }
}
