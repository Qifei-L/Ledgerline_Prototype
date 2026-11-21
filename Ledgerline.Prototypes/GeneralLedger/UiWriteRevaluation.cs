using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 重估日记账 (Revaluation Journal) on the desktop, on Revaluation.cs (sources: UiDataRevaluation.cs):
///   data  reval-journal-lines?batch=          the batch's lines (inv.reval-journal), BC's footer as the record
///   data  reval-journal-batches               the batch filter's options
///   write reval-journal-lines                 key { lineNo }, params { batch }; answers the batch as reval-journal-lines
///   run   reval-calculate-inventory-value     { batch, postingDate, documentNo?, item?, location?, calcBase: item | entry, byLocation }
///   run   reval-journal-post                  { batch } (preview supported: the same posting inside GlBook.DryRun)
public static class UiWriteRevaluation
{
    public static void Register()
    {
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
