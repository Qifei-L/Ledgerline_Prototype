namespace Ledgerline.Prototypes.GeneralLedger;

public static partial class UiData
{
    public static void RegisterRevaluation()
    {
        Sources["reval-journal-lines"] = (gl, q) => RevalJournalOut(gl, Str(q, "batch"), q);
        Sources["reval-journal-batches"] = (gl, q) =>
        {
            var rows = gl.RevalBatches.Select(b => R(("name", b.Name), ("label", $"{b.Lines.Count} 行未过账"), ("lines", b.Lines.Count))).ToList();
            if (rows.All(r => (string?)r["name"] != GlBook.DefaultRevalBatch)) rows.Insert(0, R(("name", GlBook.DefaultRevalBatch), ("label", "0 行未过账"), ("lines", 0)));
            return List(rows, q, ["name"]);
        };
    }

    public static Row RevalJournalOut(GlBook gl, string? batch, IQueryCollection? q)
    {
        var b = gl.FindRevalBatch(batch);
        var m = gl.M;
        var rows = (b?.Lines ?? []).Select(l =>
        {
            var item = m.ItemById(l.ItemId);
            return R(("lineNo", l.LineNo), ("postingDate", D(l.PostingDate)), ("documentNo", l.DocNo), ("itemNo", item?.No),
                ("description", l.Description), ("locationCode", l.LocationId == 0 ? null : m.LocName(l.LocationId)),
                ("appliesToEntry", l.AppliesToEntry == 0 ? null : l.AppliesToEntry), ("costingMethod", item?.Costing.Text()),
                ("quantity", l.Quantity), ("unitCostCalculated", l.UnitCostCalc), ("inventoryValueCalculated", l.InvValueCalc),
                ("unitCostRevalued", l.UnitCostRevalued), ("inventoryValueRevalued", l.InvValueRevalued), ("amount", l.Amount),
                ("standardCost", item is { Costing: CostingMethod.Standard } ? item.StandardCost : null),
                ("reasonCode", l.ReasonCode), ("shortcutDimension1Code", l.Dept), ("shortcutDimension2Code", l.Project), ("itemDescription", item?.Name));
        }).ToList();
        var res = List(rows, q ?? Query(), ["documentNo", "itemNo", "description", "locationCode"], "quantity", "inventoryValueCalculated", "inventoryValueRevalued", "amount");
        var last = rows.LastOrDefault();
        res["record"] = R(("batch", b?.Name ?? (string.IsNullOrEmpty(batch) ? GlBook.DefaultRevalBatch : batch)), ("lineCount", rows.Count),
            ("itemDescription", last?["itemDescription"]), ("totalAmount", (b?.Lines ?? []).Sum(l => l.Amount)));
        return res;
    }

    /// 采购差异科目 shown on a standard cost item's card: the blank-location inventory posting setup row of its group (else the first).
    static string? PurchVarianceText(GlBook gl, Item i)
    {
        if (i.Costing != CostingMethod.Standard || i.Type != ItemType.Inventory) return null;
        var rows = gl.M.InventorySetups.Where(s => s.InvGroup == i.InvGroup).OrderBy(s => s.Location != "").ToList();
        if (rows.Count == 0) return $"缺少存货过账设置（存货过账组 {i.InvGroup}）";
        var acc = rows.FirstOrDefault(s => s.PurchVarianceAccountId != 0)?.PurchVarianceAccountId ?? 0;
        return acc == 0 ? "未设置（存货过账设置没有填采购差异科目，标准成本商品不能入库）" : gl.M.AccLabel(acc);
    }
}
