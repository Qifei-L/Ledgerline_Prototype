using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// Desktop sources, writes and actions for PurchTracking.cs (docs/ui-skeleton.md §6):
//   data  purchase-tracking-lines?no=&lineNo=        商品追踪行 of a draft line (rows + the header numbers as the record)
//   data  purchase-tracking-available?no=&lineNo=    选择分录: lots / serials in stock at the document's location (returns)
//   data  purchase-lines-to-get?no=&returns=         获取收货行 / 获取退货发货行: posted lines not invoiced / credited yet
//   data  no-series                                  编号系列 (lookup of the item card's 序列号 / 批号编号系列)
//   write purchase-tracking-line   key { entryNo }, params { no, lineNo }
//   write item-tracking-nos        key { no }, values { serialNos | lotNos }   (item card, 商品跟踪)
//   run   purchase-tracking-open { no, lineNo }      opens 商品追踪行 for the selected line
//   run   purchase-tracking-assign-serial { no, lineNo, qtyToCreate? } / -assign-lot { no, lineNo }
//   run   purchase-tracking-create-customized-sn { no, lineNo, customizedSn, increment?, qtyToCreate? }
//   run   purchase-tracking-select { no, lineNo, serialNo | lotNo }
//   run   purchase-get-receipt-lines / purchase-get-return-shipment-lines { no, receiptNo?, lineNo? } (none = all listed)
//   run   purchase-undo-receipt / purchase-undo-return-shipment { no (posted doc), lineNo } (preview supported)
//   run   purchase-invoice-cancel / purchase-invoice-correct { no } (preview supported) / purchase-invoice-create-corrective-cm { no }
public static class UiWritePurchTracking
{
    public static void Register()
    {
        UiWrite.Writes["purchase-tracking-line"] = TrackingWrite;
        UiWrite.Writes["item-tracking-nos"] = ItemNosWrite;
        UiWrite.Runs["purchase-tracking-open"] = (gl, r) => Line(gl, r, (d, l) =>
        {
            gl.TrackedItem(d, l);
            return new { message = $"打开第 {l.LineNo} 行的商品追踪行", open = Page(d, l) };
        });
        UiWrite.Runs["purchase-tracking-assign-serial"] = (gl, r) => Line(gl, r, (d, l) =>
        {
            var n = gl.AssignSerialNos(d, l, r.Params.Dec("qtyToCreate"));
            return new { message = $"已分配 {n} 个序列号", open = (object?)null };
        });
        UiWrite.Runs["purchase-tracking-assign-lot"] = (gl, r) => Line(gl, r, (d, l) => new { message = $"已分配批号 {gl.AssignLotNo(d, l)}", open = (object?)null });
        UiWrite.Runs["purchase-tracking-create-customized-sn"] = (gl, r) => Line(gl, r, (d, l) =>
        {
            var n = gl.CreateCustomizedSn(d, l, r.Params.Str("customizedSn"), r.Params.Int("increment") is int i && i != 0 ? i : 1, r.Params.Dec("qtyToCreate"));
            return new { message = $"已创建 {n} 个序列号", open = (object?)null };
        });
        UiWrite.Runs["purchase-tracking-select"] = (gl, r) => Line(gl, r, (d, l) =>
        {
            var t = gl.SelectTrackEntry(d, l, r.Params.Str("lotNo"), r.Params.Str("serialNo"));
            return new { message = $"已选择 {t.SerialNo ?? t.LotNo}（{t.Qty:0.#####}）", open = (object?)null };
        });
        UiWrite.Runs["purchase-get-receipt-lines"] = (gl, r) => GetLines(gl, r, false);
        UiWrite.Runs["purchase-get-return-shipment-lines"] = (gl, r) => GetLines(gl, r, true);
        UiWrite.Runs["purchase-undo-receipt"] = (gl, r) => Undo(gl, r, GlKind.PurchaseReceipt);
        UiWrite.Runs["purchase-undo-return-shipment"] = (gl, r) => Undo(gl, r, GlKind.ReturnShipment);
        UiWrite.Runs["purchase-invoice-cancel"] = (gl, r) => gl.PurchUnit(() =>
        {
            var (cm, msg) = gl.CancelInvoice(PostedInvoice(gl, r));
            return (object)new { message = msg, open = new { page = "ap.posted-credit-memo", @params = new Dictionary<string, string> { ["no"] = cm.No } } };
        });
        UiWrite.Runs["purchase-invoice-correct"] = (gl, r) => gl.PurchUnit(() => Result(gl.CorrectInvoice(PostedInvoice(gl, r))));
        UiWrite.Runs["purchase-invoice-create-corrective-cm"] = (gl, r) => gl.PurchUnit(() => Result(gl.CreateCorrectiveCreditMemo(PostedInvoice(gl, r))));
    }

    static object Result(PurchResult res) => new { message = res.Message, open = res.Open };

    static object Page(PurchDraft d, PurchDraftLine l) =>
        new { page = "ap.item-tracking-lines", @params = new Dictionary<string, string> { ["no"] = d.No, ["lineNo"] = l.LineNo.ToString() } };

    static GlDoc PostedInvoice(GlBook gl, RunReq r) =>
        gl.Doc(r.Params.Str("no") ?? "") is { Posted: true, Kind: GlKind.PurchaseInvoice } x ? x : throw new UiFieldException("no", $"找不到已过账采购发票：{r.Params.Str("no")}");

    static (PurchDraft, PurchDraftLine) DraftLine(GlBook gl, JsonObject? p)
    {
        var d = gl.Draft(p.Str("no"));
        return (d, gl.DraftLine(d, p.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行")));
    }

    static object Line(GlBook gl, RunReq r, Func<PurchDraft, PurchDraftLine, object> f) => gl.PurchUnit(() =>
    {
        var (d, l) = DraftLine(gl, r.Params);
        return f(d, l);
    });

    static object GetLines(GlBook gl, RunReq r, bool returns) => gl.PurchUnit(() =>
    {
        var d = gl.Draft(r.Params.Str("no"));
        PurchResult One(JsonObject? p)
        {
            var doc = p.Str(returns ? "returnShipmentNo" : "receiptNo") ?? p.Str("receiptNo") ?? p.Str("documentNo");
            return gl.GetLinkedLines(d, returns, string.IsNullOrEmpty(doc) ? null : doc, p.Int("receiptLineNo") ?? p.Int("postedLineNo"));
        }
        // Several lines selected in the list (a "multi" action sends each one's params in `rows`): take them in one go.
        if (r.Params?["rows"] is JsonArray many && many.Count > 0 && r.Params.Bool("all") != true)
        {
            foreach (var p in many) One(p as JsonObject);
            return (object)new { message = $"已获取 {many.Count} 行到 {d.No}", open = (object?)null };
        }
        var res = One(r.Params);
        // One line taken from the list: stay on the list (pick more); all of them: back to the document.
        return (object)new { message = res.Message, open = r.Params.Bool("all") == true ? res.Open : null };
    });

    static object Undo(GlBook gl, RunReq r, GlKind kind) => gl.PurchUnit(() =>
    {
        var doc = gl.Doc(r.Params.Str("no") ?? "") is { Posted: true } x && x.Kind == kind ? x : throw new UiFieldException("no", $"找不到已过账的{kind.Text()}：{r.Params.Str("no")}");
        // A shown line covers the posted lines of its lots / serials (GroupPostedLines): undo them together, as BC undoes the line.
        var lineNo = r.Params.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行");
        if (lineNo < 1 || lineNo > doc.Lines.Count) throw new UiFieldException("lineNo", $"{doc.No} 没有第 {lineNo} 行");
        var group = GlBook.PostedLineGroup(doc, lineNo - 1);
        foreach (var g in group) if (gl.UndoRefusal(doc, g + 1) is { } why) throw new ArgumentException(why);
        PurchResult? last = null;
        foreach (var g in group) last = gl.UndoLine(doc, g + 1);
        if (group.Count == 1) return Result(last!);
        var n = doc.Lines.Count;
        var tail = last!.Message.IndexOf('；') is var at && at >= 0 ? last.Message[at..] : "";
        return Result(new PurchResult($"已{(kind == GlKind.PurchaseReceipt ? "撤销收货" : "撤销退货发货")}：{doc.No} 第 {lineNo} 行（{group.Count} 个序列号 / 批号），更正行为第 {n - group.Count + 1}–{n} 行{tail}", last.Open));
    });

    static object TrackingWrite(GlBook gl, WriteReq r) => gl.PurchUnit(() =>
    {
        var (d, l) = DraftLine(gl, r.Params);
        PurchTrackLine t;
        switch (r.Op)
        {
            case "insert": t = gl.NewTrackLine(d, l); break;
            case "update": t = gl.TrackLine(l, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请给追踪行号（entryNo）")); break;
            case "delete":
                gl.DeleteTrackLine(d, l, gl.TrackLine(l, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请给追踪行号（entryNo）")));
                return (object)UiData.TrackingOut(gl, d, l);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        // The lot / serial first: a serial sets the quantity to 1, an entry applied to sets the lot / serial.
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k is "serialNo" or "lotNo" ? 0 : k == "applToItemEntry" ? 1 : 2))
            gl.SetTrackField(d, l, t, k, v.Str(k), k is "quantityBase" or "qtyToHandleBase" or "qtyToInvoiceBase" or "applToItemEntry" ? v.Dec(k) ?? 0 : null, k == "expirationDate" ? v.Date(k) : null);
        var o = UiData.TrackingOut(gl, d, l);
        o["key"] = new Dictionary<string, object> { ["entryNo"] = t.EntryNo };
        return o;
    });

    /// 序列号编号系列 / 批号编号系列 on the item card (BC: Serial Nos. / Lot Nos.): one of the 编号系列, blank = none.
    static object ItemNosWrite(GlBook gl, WriteReq r)
    {
        if (r.Op != "update") throw new UiFieldException("op", "商品卡片在这里只能改编号系列");
        var item = GlOps.FindItem(gl.M, r.Key.Str("no") ?? throw new UiFieldException("no", "请给商品编号"));
        foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
        {
            var s = r.Values.Str(k) ?? "";
            if (s != "" && gl.M.NoSeries?.Any(x => x.Code == s) != true) throw new UiFieldException(k, $"找不到编号系列：{s}");
            switch (k)
            {
                case "serialNos":
                    if (s != "" && item.Tracking != TrackingCode.Serial) throw new UiFieldException(k, $"商品 {item.Name} 的跟踪代码不是序列号");
                    item.SerialNos = s == "" ? null : s;
                    break;
                case "lotNos":
                    if (s != "" && !item.Tracking.UsesLot()) throw new UiFieldException(k, $"商品 {item.Name} 的跟踪代码不用批号");
                    item.LotNos = s == "" ? null : s;
                    break;
                default: throw new UiFieldException(k, $"商品卡片上的 {k} 不能在这里修改");
            }
        }
        // The whole card, as the item source shows it (the desktop draws the record it gets back).
        return UiData.ItemCardOut(gl, item.No);
    }
}
