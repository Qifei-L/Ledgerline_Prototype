using Microsoft.Extensions.Primitives;

namespace Ledgerline.Prototypes.GeneralLedger;

public static partial class UiData
{
    /// Item numbers changed on the card (old → new): a card still open on the old number finds the item.
    static readonly Dictionary<string, string> RenamedItems = new();

    public static void RegisterItemCard()
    {
        var item = Sources["item"];
        Sources["item"] = (gl, q) => ItemCardRecord(gl, item(gl, ItemQuery(gl, q)));
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => ItemSetupCodes(gl, q) ?? codes(gl, q);
    }

    public static void ItemRenamed(string from, string to)
    {
        foreach (var k in RenamedItems.Where(x => x.Value == from).Select(x => x.Key).ToList()) RenamedItems[k] = to;
        RenamedItems[from] = to;
    }

    static IQueryCollection ItemQuery(GlBook gl, IQueryCollection q)
    {
        var no = Str(q, "no");
        if (no == null || gl.M.Items.Any(i => i.No == no) || !RenamedItems.TryGetValue(no, out var now)) return q;
        var d = q.ToDictionary(x => x.Key, x => x.Value);
        d["no"] = now;
        return new QueryCollection(d);
    }

    /// The item card's record (source "item"), as the card writes answer it.
    public static object ItemCardRecordOut(GlBook gl, Item i) =>
        Sources["item"](gl, new QueryCollection(new Dictionary<string, StringValues> { ["no"] = i.No }));

    /// The lookup fields carry their codes (BC shows the code; the lookup shows the description), plus the fields of this file
    /// and what the card needs to tell why a field is locked.
    static object ItemCardRecord(GlBook gl, object inner)
    {
        if (inner is not Row r || r.GetValueOrDefault("record") is not Row rec || rec.GetValueOrDefault("no") is not string no) return inner;
        var i = gl.M.Items.FirstOrDefault(x => x.No == no);
        if (i == null) return inner;
        rec["category"] = i.Category;
        rec["genProd"] = i.GenProd;
        rec["vatProd"] = i.VatProd;
        rec["invGroup"] = i.InvGroup;
        rec["whtProd"] = i.WhtProd;
        rec["baseUnit"] = i.Unit == "" ? null : i.Unit;
        rec["vendorItemNo"] = i.VendorItemNo;
        rec["tariffNo"] = i.TariffNo;
        rec["countryRegionOfOriginCode"] = i.CountryOfOrigin;
        rec["preventNegativeInventory"] = YesNoText(i.PreventNegativeInventory);
        rec["hasEntries"] = gl.ItemIles(i.Id).Count > 0;
        if (i.Unit == "") { rec["purchUnitOfMeasure"] = null; rec["salesUnitOfMeasure"] = null; }
        return r;
    }

    /// setup-codes?table= for the item card; null = not an item table (the vendor card's tables answer).
    static object? ItemSetupCodes(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)>? rows = Str(q, "table") switch
        {
            "units-of-measure" => m.UnitsOfMeasure.Select(x => (x.Code, x.Description)),
            "item-categories" => m.CategoryTree().Select(x => (x.Cat.Code, x.Cat.Description)),
            "gen-prod-posting-groups" => m.GenProdGroups.Select(x => (x.Code, x.Description)),
            "inventory-posting-groups" => m.InvGroups.Select(x => (x.Code, x.Description)),
            "vat-prod-posting-groups" => m.VatProdGroups.Select(x => (x.Code, x.Description)),
            "wht-prod-posting-groups" => m.WhtProdGroups.Select(x => (x.Code, x.Description)),
            "no-series" => (m.NoSeries ?? []).Select(x => (x.Code, $"{x.Description}（下一个 {(x.LastNoUsed == null ? x.StartingNo : GlBook.IncStr(x.LastNoUsed))}）")),
            // The prototype's item tracking codes are fixed (BC: Item Tracking Codes table): 无 / 批号 / 序列号 / 批号+到期日.
            "item-tracking-codes" => new[] { TrackingCode.None, TrackingCode.Lot, TrackingCode.Serial, TrackingCode.LotExpiry }.Select(t => (t.Text(), t switch
            {
                TrackingCode.Lot => "按批号跟踪（BC：LOTALL）", TrackingCode.Serial => "按序列号跟踪（BC：SNALL）",
                TrackingCode.LotExpiry => "按批号跟踪，要填到期日期", _ => "不跟踪"
            })),
            "costing-methods" => new[] { CostingMethod.Fifo, CostingMethod.Average, CostingMethod.Standard, CostingMethod.Specific }.Select(c => (c.Text(), c.Text())),
            _ => null
        };
        return rows == null ? null : List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : x.Label))), q, ["code", "label"]);
    }
}
