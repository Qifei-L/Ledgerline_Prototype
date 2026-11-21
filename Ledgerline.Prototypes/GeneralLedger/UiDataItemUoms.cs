namespace Ledgerline.Prototypes.GeneralLedger;

/// Sources of the units-of-measure pages (ItemUoms.cs; writes: UiWriteItemUoms.cs):
///   item-uoms?item=        the item's units of measure (商品计量单位 page, the item card's lines, the 单位代码 lookups of lines)
///   uoms                   计量单位 (code, description, how many items use it)
public static partial class UiData
{
    public static void RegisterItemUoms()
    {
        Sources["item-uoms"] = (gl, q) => ItemUomList(gl, q);
        Sources["uoms"] = UomRows;
    }

    public static List<Row> ItemUomRows(GlBook gl, Item i) => i.Uoms.Select(u => R(("itemNo", i.No), ("code", u.Code),
        ("description", gl.M.UnitsOfMeasure.FirstOrDefault(g => g.Code == u.Code)?.Description), ("qtyPerUnitOfMeasure", u.QtyPer),
        ("isBase", YesNoText(u.Code == i.Unit)), ("purchUnit", YesNoText((i.PurchUom == "" ? i.Unit : i.PurchUom) == u.Code)),
        ("salesUnit", YesNoText((i.SalesUom == "" ? i.Unit : i.SalesUom) == u.Code)), ("label", i.Label(u)))).ToList();

    /// No item (a lookup on a line without an item yet): no rows.
    static Row ItemUomList(GlBook gl, IQueryCollection? q)
    {
        var no = q == null ? null : Str(q, "item");
        var item = no == null ? null : gl.M.Items.FirstOrDefault(i => i.No == no) ?? gl.M.ItemByName(no);
        var res = List(item == null ? [] : ItemUomRows(gl, item), q ?? Query(), ["code", "description"]);
        if (item != null) res["record"] = R(("itemNo", item.No), ("itemName", item.Name), ("baseUnit", item.Unit));
        return res;
    }

    static object UomRows(GlBook gl, IQueryCollection q)
    {
        var used = gl.M.Items.SelectMany(i => i.Uoms.Select(u => u.Code)).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        return List(gl.M.UnitsOfMeasure.Select(g => R(("code", g.Code), ("description", g.Description), ("items", used.GetValueOrDefault(g.Code)),
            ("label", g.Description == "" || g.Description == g.Code ? g.Code : $"{g.Code} {g.Description}"))), q, ["code", "description"]);
    }
}
