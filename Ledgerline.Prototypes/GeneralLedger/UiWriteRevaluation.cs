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

/// Local REST API for the revaluation journal (docs/api.md), the same code as the desktop's write / run contract.
public static class RevaluationApi
{
    static IResult Do(GlBook gl, bool save, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(e is UiFieldException u ? new { error = e.Message, field = (string?)u.Field } : new { error = e.Message, field = (string?)null }); }
            finally { if (save) GlStore.Save(gl); }
        }
    }

    static JsonObject P(string? batch, JsonObject? body = null)
    {
        var p = body?.DeepClone().AsObject() ?? new JsonObject();
        if (batch != null) p["batch"] = batch;
        return p;
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/revaluation-journal", (GlBook gl, string? batch) => Do(gl, false, () => UiData.RevalJournalOut(gl, batch, null)));
        api.MapPost("/revaluation-journal/calculate", (GlBook gl, JsonObject body) => Do(gl, true, () =>
            new { message = gl.InvUnit(() => UiWriteRevaluation.Calculate(gl, body)), journal = UiData.RevalJournalOut(gl, body.Str("batch"), null) }));
        api.MapPost("/revaluation-journal/lines", (GlBook gl, string? batch, JsonObject body) => Do(gl, true, () =>
            UiWriteRevaluation.Lines(gl, new WriteReq("insert", null, body, P(batch)))));
        api.MapPut("/revaluation-journal/lines/{lineNo:int}", (GlBook gl, int lineNo, string? batch, JsonObject body) => Do(gl, true, () =>
            UiWriteRevaluation.Lines(gl, new WriteReq("update", new JsonObject { ["lineNo"] = (decimal)lineNo }, body, P(batch)))));
        api.MapDelete("/revaluation-journal/lines/{lineNo:int}", (GlBook gl, int lineNo, string? batch) => Do(gl, true, () =>
            UiWriteRevaluation.Lines(gl, new WriteReq("delete", new JsonObject { ["lineNo"] = (decimal)lineNo }, null, P(batch)))));
        // preview=true: what posting would append (the same posting inside DryRun), nothing kept.
        api.MapPost("/revaluation-journal/post", (GlBook gl, string? batch, bool? preview) => Do(gl, preview != true, () =>
        {
            Func<object> post = () => gl.InvUnit(() => gl.PostRevaluation(gl.RevalBatchOf(batch)));
            if (preview != true) return new { message = post() };
            var before = gl.Values.Count;
            var values = new List<ValueEntry>();
            var p = gl.DryRun("重估日记账", () => { var r = post(); values = gl.Values.Skip(before).ToList(); return r; });
            if (p.Error != null) throw new ArgumentException(p.Error);
            return new { preview = new { tables = UiWrite.PreviewTables(gl, p, values) } };
        }));
    }
}
