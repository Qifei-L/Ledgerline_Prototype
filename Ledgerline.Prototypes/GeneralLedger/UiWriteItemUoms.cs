namespace Ledgerline.Prototypes.GeneralLedger;

/// Writes of the units-of-measure pages (ItemUoms.cs): item-uom key { code }, params { item }; uom key { code }.
public static partial class UiData
{
    public static void RegisterItemUomWrites()
    {
        UiWrite.Writes["item-uom"] = ItemUomWrite;
        UiWrite.Writes["uom"] = UomWrite;
    }

    static object ItemUomWrite(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var no = r.Params.Str("item") ?? r.Key.Str("itemNo") ?? throw new UiFieldException("item", "请先选商品（item）");
        var item = GlOps.FindItem(gl.M, no);
        ItemUom u;
        switch (r.Op)
        {
            case "insert": u = gl.AddItemUom(item); break;
            case "update":
                u = item.FindUom(r.Key.Str("code") ?? "") ?? throw new UiFieldException("code", $"商品 {item.Name} 没有计量单位 {r.Key.Str("code")}");
                break;
            case "delete":
                u = item.FindUom(r.Key.Str("code") ?? "") ?? throw new UiFieldException("code", $"商品 {item.Name} 没有计量单位 {r.Key.Str("code")}");
                gl.DeleteItemUom(item, u);
                return (object)new { rows = ItemUomRows(gl, item), deleted = u.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        // The code first (a new row's placeholder becomes the real code), then its quantity.
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "code" ? 0 : 1)) gl.SetItemUom(item, u, k, v);
        return (object)new { rows = ItemUomRows(gl, item), key = new Dictionary<string, object> { ["code"] = u.Code } };
    });

    static object UomWrite(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var m = gl.M;
        GroupCode Find() => m.UnitsOfMeasure.FirstOrDefault(x => x.Code == r.Key.Str("code")) ?? throw new UiFieldException("code", $"找不到计量单位：{r.Key.Str("code")}");
        GroupCode g;
        switch (r.Op)
        {
            case "insert": g = gl.AddUnitOfMeasure(); break;
            case "update": g = Find(); break;
            case "delete":
                g = Find();
                gl.DeleteUnitOfMeasure(g);
                return (object)new { rows = ((Row)UomRows(gl, Query()))["rows"], deleted = g.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? []) gl.SetUnitOfMeasure(g, k, v);
        return (object)new { rows = ((Row)UomRows(gl, Query()))["rows"], key = new Dictionary<string, object> { ["code"] = g.Code } };
    });
}
