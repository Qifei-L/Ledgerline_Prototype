using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 存货第三期 A's desktop contract (docs/ui-skeleton.md §7), on Revaluation.cs (registered from UiWriteInventory.Register):
///   data  reval-journal-lines?batch=          the batch's lines (inv.reval-journal), BC's footer as the record
///   data  reval-journal-batches               the batch filter's options
///   write reval-journal-lines                 key { lineNo }, params { batch }; answers the batch as reval-journal-lines
///   run   reval-calculate-inventory-value     { batch, postingDate, documentNo?, item?, location?, calcBase: item | entry, byLocation }
///   run   reval-journal-post                  { batch } (preview supported: the same posting inside GlBook.DryRun)
public static class UiWriteRevaluation
{
    public static void Register()
    {
        UiData.RegisterRevaluation();
        UiWrite.Writes["reval-journal-lines"] = Lines;
        UiWrite.Runs["reval-calculate-inventory-value"] = (gl, r) => gl.InvUnit(() => (object)new { message = Calculate(gl, r.Params) });
        UiWrite.Runs["reval-journal-post"] = (gl, r) => gl.InvUnit(() => (object)new { message = gl.PostRevaluation(gl.RevalBatchOf(Batch(r.Params))) });
    }

    static string? Batch(JsonObject? p) => p.Str("batch") is { Length: > 0 } b ? b : null;

    static string? Opt(JsonObject? p, string k) => p.Str(k) is { Length: > 0 } s ? s : null;

    /// 计算存货价值 with the request page's options (BC: Posting Date, Document No., Calculate Per, By Location, item / location filters).
    public static string Calculate(GlBook gl, JsonObject? p)
    {
        var b = gl.RevalBatchOf(Batch(p), create: true);
        var per = Opt(p, "calcBase") ?? "item";
        if (per is not ("item" or "entry" or "按商品" or "按商品分类账分录")) throw new UiFieldException("calcBase", $"计算依据看不懂：{per}（item / entry）");
        return gl.CalculateInventoryValue(b, p.Date("postingDate") ?? gl.WorkDate, Opt(p, "documentNo"), Opt(p, "item"), Opt(p, "location"),
            per is "entry" or "按商品分类账分录", p.Bool("byLocation") ?? false);
    }

    /// { op, key: { lineNo }, values, params: { batch } } → the batch's lines as reval-journal-lines reads them, plus the key written.
    public static object Lines(GlBook gl, WriteReq req) => gl.InvUnit(() =>
    {
        var b = gl.RevalBatchOf(Batch(req.Params), create: req.Op == "insert");
        int? lineNo = null;
        switch (req.Op)
        {
            case "insert":
                lineNo = gl.InsertRevalLine(b, req.Values, req.Key.Int("lineNo")).LineNo;
                break;
            case "update":
                lineNo = req.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）");
                gl.UpdateRevalLine(b, lineNo.Value, req.Values);
                break;
            case "delete":
                gl.DeleteRevalLine(b, req.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）"));
                break;
            default:
                throw new ArgumentException($"看不懂的操作：{req.Op}（insert / update / delete）");
        }
        var r = UiData.RevalJournalOut(gl, b.Name, null);
        r["key"] = lineNo is { } n ? new Dictionary<string, object?> { ["lineNo"] = n } : null;
        return (object)r;
    });
}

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
