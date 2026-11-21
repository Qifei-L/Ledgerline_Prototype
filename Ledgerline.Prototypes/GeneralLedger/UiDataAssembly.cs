namespace Ledgerline.Prototypes.GeneralLedger;

/// 组装's data sources (Assembly.cs; registered from UiWriteAssembly.Register):
///   assembly-bom?item=                          组装物料清单 of an item (record: roll-up)
///   assembly-orders?status=, assembly-order?no= 组装单 (list, document)
///   posted-assembly-orders, posted-assembly-order?no=
/// It also adds the assembly fields to the item card's record (source "item").
public static partial class UiData
{
    public static void RegisterAssembly()
    {
        Sources["assembly-bom"] = (gl, q) => BomOut(gl, Str(q, "item"), q);
        Sources["assembly-orders"] = AssemblyOrderRows;
        Sources["assembly-order"] = (gl, q) => AssemblyOut(gl, gl.AssemblyOrderOf(Str(q, "no")));
        Sources["posted-assembly-orders"] = PostedAssemblies;
        Sources["posted-assembly-order"] = PostedAssembly;
        var item = Sources["item"];
        Sources["item"] = (gl, q) => ItemCardAssembly(gl, q, item(gl, q));
    }

    static string UomText(Item? i, string uom) => i == null ? "" : uom != "" ? uom : i.Unit;

    // ---------- BOM ----------

    public static Row BomOut(GlBook gl, string? itemNo, IQueryCollection? q)
    {
        var m = gl.M;
        var parent = itemNo == null ? null : m.Items.FirstOrDefault(i => i.No == itemNo) ?? m.ItemByName(itemNo);
        var rows = (parent?.AssemblyBom ?? []).Select(c =>
        {
            var ci = m.ItemById(c.ItemId);
            var unit = ci == null ? (decimal?)null : gl.UnitCost(ci) * c.QtyPerUom;
            return R(("lineNo", c.LineNo), ("type", "商品"), ("no", ci?.No), ("description", c.Description), ("quantityPer", c.QtyPer),
                ("unitOfMeasureCode", UomText(ci, c.Uom)), ("qtyPerUnitOfMeasure", ci == null ? null : c.QtyPerUom),
                ("quantityPerBase", ci == null ? null : Uom.Base(c.QtyPer, c.QtyPerUom)), ("position", c.Position),
                ("unitCost", unit == null ? null : Math.Round(unit.Value, 5, MidpointRounding.AwayFromZero)),
                ("costAmount", unit == null ? null : Math.Round(unit.Value * c.QtyPer, 5, MidpointRounding.AwayFromZero)),
                ("assemblyBom", ci == null ? null : YesNoText(ci.AssemblyBom is { Count: > 0 })), ("costingMethod", ci?.Costing.Text()),
                ("replenishmentSystem", ci == null ? null : (ci.Planning?.Replenishment ?? ReplenishmentSystem.Purchase).Text()));
        }).ToList();
        var res = List(rows, q ?? Query(), ["no", "description", "position"], "costAmount");
        res["record"] = parent == null ? R(("item", itemNo)) : R(("item", parent.No), ("itemDescription", parent.Name), ("baseUnit", parent.Unit),
            ("costingMethod", parent.Costing.Text()), ("standardCost", parent.StandardCost), ("unitCost", gl.UnitCost(parent)),
            ("rolledUpCost", gl.RollUpCost(parent)), ("replenishmentSystem", (parent.Planning?.Replenishment ?? ReplenishmentSystem.Purchase).Text()),
            ("lineCount", rows.Count));
        return res;
    }

    // ---------- assembly orders ----------

    static Row AsmHeaderRow(GlBook gl, AssemblyOrder a)
    {
        var m = gl.M;
        var item = m.ItemById(a.ItemId);
        var open = a.Status == AssemblyStatus.Open;
        return R(("no", a.No), ("itemNo", item?.No), ("description", a.Description), ("quantity", a.Quantity),
            ("quantityToAssemble", a.QtyToAssemble), ("assembledQuantity", a.AssembledQty), ("remainingQuantity", a.Quantity - a.AssembledQty),
            ("unitOfMeasureCode", item?.Unit), ("locationCode", a.LocationId == 0 ? null : m.LocName(a.LocationId)),
            ("postingDate", D(a.PostingDate)), ("dueDate", D(a.DueDate)), ("startingDate", D(a.StartingDate)), ("endingDate", D(a.EndingDate)),
            ("status", a.Status.Text()), ("statusKey", a.Status.Key()), ("assignedUserId", a.AssignedUser), ("assemblyPolicy", AssemblyText.Policy),
            ("lotNo", a.LotNo), ("serialNo", a.SerialNo), ("expirationDate", D(a.Expiry)), ("shortcutDimension1Code", a.Dept),
            ("isOpen", open), ("isReleased", !open), ("canPost", a.QtyToAssemble > 0), ("hasItem", item != null), ("binCode", a.BinCode));
    }

    static object AssemblyOrderRows(GlBook gl, IQueryCollection q)
    {
        var status = Str(q, "status");
        var rows = gl.AssemblyOrders.Where(a => status == null || a.Status.Key() == status).Select(a => AsmHeaderRow(gl, a));
        return List(rows, q, ["no", "itemNo", "description", "locationCode"]);
    }

    public static Row AssemblyOut(GlBook gl, AssemblyOrder a)
    {
        var m = gl.M;
        var rec = AsmHeaderRow(gl, a);
        var item = m.ItemById(a.ItemId);
        var open = a.Status == AssemblyStatus.Open;
        decimal expected = 0;
        var lines = a.Lines.Select(l =>
        {
            var ci = m.ItemById(l.ItemId);
            var unit = ci == null ? 0 : Math.Round(gl.UnitCost(ci) * l.QtyPerUom, 5, MidpointRounding.AwayFromZero);
            var cost = Money.Round(unit * l.Quantity);
            expected += cost;
            var onHand = ci == null ? (decimal?)null : gl.ItemIles(ci.Id).Where(e => e.LocationId == l.LocationId).Sum(e => e.Qty);
            return R(("lineNo", l.LineNo), ("type", "商品"), ("no", ci?.No), ("description", l.Description),
                ("locationCode", l.LocationId == 0 ? null : m.LocName(l.LocationId)), ("quantityPer", l.QtyPer), ("quantity", l.Quantity),
                ("unitOfMeasureCode", UomText(ci, l.Uom)), ("qtyPerUnitOfMeasure", ci == null ? null : l.QtyPerUom),
                ("quantityBase", ci == null ? null : Uom.Base(l.Quantity, l.QtyPerUom)),
                ("quantityToConsume", l.QtyToConsume), ("consumedQuantity", l.ConsumedQty), ("remainingQuantity", l.Quantity - l.ConsumedQty),
                ("dueDate", D(l.DueDate)), ("unitCost", unit), ("costAmount", cost), ("position", l.Position),
                ("lotNo", l.LotNo), ("serialNo", l.SerialNo), ("availability", onHand), ("isOpen", open),
                // 库位 and 预留 (Warehouse.cs, Reservations.cs); documentNo feeds the line actions (the line's own "no" is the component).
                ("binCode", l.BinCode), ("documentNo", a.No), ("reservedQuantity", gl.ReservedFor(ResDemandType.Assembly, a.No, l.LineNo)),
                ("canReserve", ci != null && Uom.Base(l.Quantity - l.ConsumedQty, l.QtyPerUom) > gl.ReservedFor(ResDemandType.Assembly, a.No, l.LineNo)),
                ("hasReservation", gl.ReservedFor(ResDemandType.Assembly, a.No, l.LineNo) != 0));
        }).ToList();
        // 组装统计 (Statistics FactBox): what the components cost now, the item's standard cost, and the difference.
        rec["expectedCost"] = expected;
        rec["standardCostTotal"] = item == null ? null : Money.Round(item.StandardCost * a.Quantity);
        rec["unitCostExpected"] = a.Quantity == 0 ? 0 : Math.Round(expected / a.Quantity, 5, MidpointRounding.AwayFromZero);
        rec["costingMethod"] = item?.Costing.Text();
        rec["hasLines"] = a.Lines.Count > 0;
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    // ---------- posted assembly orders ----------

    static (Ile? Output, List<ValueEntry> Values) AsmOutputOf(GlBook gl, GlDoc d)
    {
        var o = gl.Iles.LastOrDefault(e => e.DocId == d.Id && e.AsmOutput);
        return (o, o == null ? [] : gl.Values.Where(v => v.IleNo == o.No).ToList());
    }

    static object PostedAssemblies(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var rows = gl.Docs.Where(d => d.Posted && d.Kind == GlKind.Assembly && (from == null || d.Date >= from) && (to == null || d.Date <= to)).OrderBy(d => d.Id)
            .Select(d =>
            {
                var (o, vs) = AsmOutputOf(gl, d);
                var item = o == null ? null : m.ItemById(o.ItemId);
                return R(("no", d.No), ("orderNo", d.OrderNo), ("itemNo", item?.No), ("description", item?.Name), ("quantity", o?.Qty),
                    ("unitOfMeasureCode", item?.Unit), ("locationCode", m.LocName(d.LocationId)), ("postingDate", D(d.Date)),
                    ("costAmount", vs.Where(v => !v.IsAdjustment).Sum(v => v.Amount)), ("costAmountAdjusted", vs.Sum(v => v.Amount)));
            });
        return List(rows, q, ["no", "orderNo", "itemNo", "description"], "costAmount", "costAmountAdjusted");
    }

    static object PostedAssembly(GlBook gl, IQueryCollection q)
    {
        var d = gl.Doc(Str(q, "no") ?? "") is { Posted: true, Kind: GlKind.Assembly } x ? x : throw new ArgumentException($"找不到已过账组装单：{Str(q, "no")}");
        var m = gl.M;
        var (o, vs) = AsmOutputOf(gl, d);
        var item = o == null ? null : m.ItemById(o.ItemId);
        var values = gl.Values.Where(v => d.Lines.Any(l => l.IleNo == v.IleNo)).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.ToList());
        var lines = d.Lines.Where(l => l.Qty < 0).Select((l, i) =>
        {
            var ci = m.ItemById(l.ItemId);
            var v = values.GetValueOrDefault(l.IleNo) ?? [];
            return R(("lineNo", (i + 1) * 10000), ("type", "商品"), ("no", ci?.No), ("description", l.Memo == "" ? ci?.Name : l.Memo),
                ("locationCode", m.LocName(l.LocationId)), ("quantity", -l.PriceQty), ("unitOfMeasureCode", l.Uom ?? ci?.Unit),
                ("qtyPerUnitOfMeasure", l.QtyPerUom ?? 1), ("quantityBase", -l.Qty), ("lotNo", l.LotNo), ("serialNo", l.SerialNo),
                ("itemLedgerEntryNo", l.IleNo), ("costAmount", -v.Where(x => !x.IsAdjustment).Sum(x => x.Amount)), ("costAmountAdjusted", -v.Sum(x => x.Amount)));
        }).ToList();
        var outLine = d.Lines.FirstOrDefault(l => l.Qty > 0);
        var rec = R(("no", d.No), ("orderNo", d.OrderNo), ("itemNo", item?.No), ("description", outLine?.Memo is { Length: > 0 } s ? s : item?.Name),
            ("quantity", o?.Qty), ("unitOfMeasureCode", item?.Unit), ("locationCode", m.LocName(d.LocationId)), ("postingDate", D(d.Date)),
            ("lotNo", o?.LotNo), ("serialNo", o?.SerialNo), ("itemLedgerEntryNo", o?.No), ("register", d.RegisterNo), ("costingMethod", item?.Costing.Text()),
            ("consumptionCost", lines.Sum(r => (decimal)r["costAmount"]!)), ("consumptionCostAdjusted", lines.Sum(r => (decimal)r["costAmountAdjusted"]!)),
            ("directCost", vs.Where(v => v.EntryType == ValueEntryType.DirectCost && !v.IsAdjustment).Sum(v => v.Amount)),
            ("materialVariance", -vs.Where(v => v.EntryType == ValueEntryType.Variance).Sum(v => v.Amount)),
            ("costAmount", vs.Where(v => !v.IsAdjustment).Sum(v => v.Amount)), ("costAmountAdjusted", vs.Sum(v => v.Amount)),
            ("costAdjustment", vs.Where(v => v.IsAdjustment).Sum(v => v.Amount)));
        return R(("record", rec), ("lines", lines));
    }

    // ---------- item card ----------

    static object ItemCardAssembly(GlBook gl, IQueryCollection q, object res)
    {
        if (res is not Row r || r.GetValueOrDefault("record") is not Row rec) return res;
        var i = ItemOf(gl, Str(q, "no"));
        rec["assemblyBom"] = YesNoText(i.AssemblyBom is { Count: > 0 });
        rec["assemblyPolicy"] = AssemblyText.Policy;
        rec["qtyOnAssemblyOrder"] = gl.AssemblyOrders.Where(a => a.ItemId == i.Id).Sum(a => a.Quantity - a.AssembledQty);
        rec["qtyOnAsmComponent"] = gl.AssemblyOrders.SelectMany(a => a.Lines).Where(l => l.ItemId == i.Id).Sum(l => Uom.Base(l.Quantity - l.ConsumedQty, l.QtyPerUom));
        rec["rolledUpCost"] = i.AssemblyBom is { Count: > 0 } ? gl.RollUpCost(i) : null;
        return r;
    }
}
