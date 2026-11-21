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
        UiData.RegisterPurchTracking();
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

public static partial class UiData
{
    public static void RegisterPurchTracking()
    {
        Sources["purchase-tracking-lines"] = (gl, q) => { var d = gl.Draft(Str(q, "no")); return TrackingOut(gl, d, gl.DraftLine(d, int.TryParse(Str(q, "lineNo"), out var n) ? n : 0)); };
        Sources["purchase-tracking-available"] = TrackingAvailable;
        Sources["purchase-lines-to-get"] = LinesToGet;
        Sources["no-series"] = (gl, q) => List((gl.M.NoSeries ?? []).Select(s => R(("code", s.Code), ("description", s.Description), ("startingNo", s.StartingNo),
            ("lastNoUsed", s.LastNoUsed), ("label", $"{s.Code} {s.Description}（下一个 {(s.LastNoUsed == null ? s.StartingNo : GlBook.IncStr(s.LastNoUsed))}）"))), q, ["code", "description"]);
        // The posted receipt / return shipment lines: line no., what undo needs, the line's lot / serial and whether it is a correction.
        var receipt = Sources["posted-purchase-doc"];
        Sources["posted-purchase-doc"] = (gl, q) => PostedTrackingFields(gl, q, receipt(gl, q));
        var shipment = Sources["posted-return-shipment"];
        Sources["posted-return-shipment"] = (gl, q) => PostedTrackingFields(gl, q, shipment(gl, q));
        var item = Sources["item"];
        Sources["item"] = (gl, q) =>
        {
            var r = item(gl, q);
            if (r is Row row && row["record"] is Row rec && rec.GetValueOrDefault("no") is string no && gl.M.Items.FirstOrDefault(i => i.No == no) is { } it)
                foreach (var (k, v) in ItemTrackingFields(gl, it)) rec[k] = v;
            return r;
        };
    }

    public static object ItemCardOut(GlBook gl, string no) =>
        Sources["item"](gl, new QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["no"] = no }));

    public static Row ItemTrackingFields(GlBook gl, Item it) => R(("no", it.No), ("serialNos", it.SerialNos), ("lotNos", it.LotNos),
        ("isSerial", it.Tracking == TrackingCode.Serial), ("isLot", it.Tracking.UsesLot()));

    static object PostedTrackingFields(GlBook gl, IQueryCollection q, object res)
    {
        if (res is not Row doc || doc["lines"] is not List<Row> lines || doc["record"] is not Row rec) return res;
        var d = gl.Doc(Str(q, "no") ?? "");
        if (d == null) return res;
        for (var i = 0; i < lines.Count && i < d.Lines.Count; i++)
        {
            var l = lines[i]; var dl = d.Lines[i];
            l["docNo"] = d.No; l["lineNo"] = i + 1;
            l["serialNo"] = dl.SerialNo; l["lotNo"] = dl.LotNo; l["expirationDate"] = D(dl.Expiry);
            if (d.Kind is GlKind.PurchaseReceipt or GlKind.ReturnShipment)
            {
                var undone = d.Lines.Any(x => x.CorrectsLine == i + 1);
                l["correction"] = YesNoText(dl.CorrectsLine != null || undone);
                l["muted"] = dl.CorrectsLine != null || undone;
                l["canUndo"] = gl.UndoRefusal(d, i + 1) == null;
                l["orderNo"] = d.OrderNo == "" ? null : d.OrderNo;
            }
        }
        if (d.Kind == GlKind.PurchaseInvoice)
        {
            var why = gl.CorrectRefusal(d);
            rec["canCorrectInvoice"] = why == null; rec["correctRefusal"] = why;
        }
        GroupPostedLines(gl, d, lines);
        return res;
    }

    /// One document line stays one line (BC): the lines a tracked line (one per lot / serial) or an invoiced order line (one per
    /// receipt entry) posted as are shown together, with the quantities and amounts added up; 序列号 / 批号 name the one, or count
    /// them ("5 个序列号"), and 商品追踪行 opens the item ledger entries of the line (ileNos). lineNos are the posted lines it covers.
    static void GroupPostedLines(GlBook gl, GlDoc d, List<Row> lines)
    {
        var n = Math.Min(lines.Count, d.Lines.Count);
        var res = new List<Row>();
        string[] sums = ["qty", "quantity", "quantityBase", "lineAmount", "netAmount", "invDiscountAmount", "quantityInvoiced", "qtyRcdNotInvoiced", "returnQtyShippedNotInvd"];
        for (var i = 0; i < n;)
        {
            var idx = GlBook.PostedLineGroup(d, i);
            var r = lines[i];
            foreach (var k in sums.Where(r.ContainsKey))
                if (idx.Select(x => lines[x].GetValueOrDefault(k)).All(v => v is null or decimal or int))
                    r[k] = idx.Any(x => lines[x].GetValueOrDefault(k) != null) ? idx.Sum(x => Convert.ToDecimal(lines[x].GetValueOrDefault(k) ?? 0m)) : null;
            var ls = idx.Select(x => d.Lines[x]).ToList();
            string? Count(IEnumerable<string?> xs, string what) => xs.Where(x => x != null).Distinct().ToList() is var v && v.Count == 0 ? null : v.Count == 1 ? v[0] : $"{v.Count} 个{what}";
            // An invoice line made from a receipt has its lot / serial on the receipt's entry.
            Ile? Of(GlLine x) => (x.ReceiptIleNo != 0 ? x.ReceiptIleNo : x.ShipmentIleNo) is var k && k > 0 && k <= gl.Iles.Count ? gl.Iles[k - 1] : null;
            r["serialNo"] = Count(ls.Select(x => x.SerialNo ?? Of(x)?.SerialNo), "序列号");
            r["lotNo"] = Count(ls.Select(x => x.LotNo ?? Of(x)?.LotNo), "批号");
            if (ls.Select(x => x.Expiry).Distinct().Count() > 1) r["expirationDate"] = null;
            if (r.ContainsKey("lot")) r["lot"] = Count(ls.Select(x => x.SerialNo), "序列号") ?? Count(ls.Select(x => x.LotNo), "批号");
            var iles = ls.Select(x => x.ReceiptIleNo != 0 ? x.ReceiptIleNo : x.ShipmentIleNo != 0 ? x.ShipmentIleNo : x.IleNo).Where(x => x != 0).Distinct().ToList();
            r["ileNos"] = iles.Count == 0 ? null : string.Join(",", iles);
            r["hasEntries"] = iles.Count > 0;
            r["isTracked"] = r["serialNo"] != null || r["lotNo"] != null;
            r["lineNos"] = string.Join(",", idx.Select(x => x + 1));
            if (r.ContainsKey("canUndo")) r["canUndo"] = idx.All(x => gl.UndoRefusal(d, x + 1) == null);
            res.Add(r);
            i = idx[^1] + 1;
        }
        res.AddRange(lines.Skip(n));
        lines.Clear();
        lines.AddRange(res);
    }

    /// The lines a draft shows, with what 商品追踪行 / 获取收货行 / 核销分录 need (called at the end of DraftOut).
    public static void DraftTrackingFields(GlBook gl, PurchDraft d, Row rec, List<Row> lines)
    {
        var m = gl.M;
        for (var i = 0; i < lines.Count && i < d.Lines.Count; i++)
        {
            var l = d.Lines[i]; var r = lines[i];
            r["docNo"] = d.No;
            var item = l.Type == PurchLineType.Item && l.No != "" ? m.Items.FirstOrDefault(x => x.No == l.No) : null;
            var tracked = item is { Tracking: not TrackingCode.None, Type: ItemType.Inventory } && d.Type is PurchDocType.Order or PurchDocType.Invoice or PurchDocType.CreditMemo or PurchDocType.ReturnOrder;
            r["isTracked"] = tracked;
            if (l.ReceiptNo != null) { r["receiptNo"] = l.ReceiptNo; r["receiptLineNo"] = l.ReceiptLineNo; }
            if (l.ReturnShipmentNo != null) { r["returnShipmentNo"] = l.ReturnShipmentNo; r["returnShipmentLineNo"] = l.ReturnShipmentLineNo; }
            if (l.Type == PurchLineType.Comment) { r["type"] = ""; r["quantity"] = null; r["lineAmount"] = null; r["directUnitCost"] = null; r["lineDiscountPercent"] = null; }
            if (!tracked) continue;
            if (l.ReceiptNo != null || l.ReturnShipmentNo != null)
            {
                var src = gl.Doc(l.ReceiptNo ?? l.ReturnShipmentNo!);
                var n = l.ReceiptNo != null ? l.ReceiptLineNo : l.ReturnShipmentLineNo;
                var gline = src != null && n >= 1 && n <= src.Lines.Count ? src.Lines[n - 1] : null;
                r["itemTracking"] = gline?.SerialNo ?? gline?.LotNo;
                continue;
            }
            var defined = l.Tracking?.Sum(t => t.Qty) ?? 0;
            var lineQty = Uom.Base(l.Quantity, l.QtyPerUom);
            var serial = item!.Tracking == TrackingCode.Serial;
            r["itemTracking"] = l.Tracking is { Count: 1 } one ? $"{one[0].SerialNo ?? one[0].LotNo}（{one[0].Qty:0.#####}）"
                : $"{defined:0.#####} / {lineQty:0.#####}（{l.Tracking?.Count ?? 0} 个{(serial ? "序列号" : "批号")}）";
            r["trackingUndefined"] = lineQty - defined;
        }
        var open = d.Status == PurchStatus.Open;
        rec["canGetReceiptLines"] = d.Type == PurchDocType.Invoice && open && d.VendorId != 0;
        rec["canGetReturnShipmentLines"] = d.Type == PurchDocType.CreditMemo && open && d.VendorId != 0;
        rec["canApplyEntries"] = d.Type is PurchDocType.CreditMemo or PurchDocType.ReturnOrder && d.VendorId != 0 && d.AppliesToDocNo == "" && d.Status != PurchStatus.PendingApproval;
        rec["appliesToId"] = gl.CvOf(CvSide.Vendor).Any(e => e.AppliesToId == d.No) ? d.No : null;
    }

    /// 商品追踪行 (Item Tracking Lines): the line's tracking lines as rows; the record is the page's header (BC: Source, Item, and
    /// Quantity / Qty. to Handle / Qty. to Invoice for the line, the item tracking and what is still undefined), in base units.
    public static Row TrackingOut(GlBook gl, PurchDraft d, PurchDraftLine l)
    {
        var item = gl.TrackedItem(d, l);
        var inbound = GlBook.TrackInbound(d);
        var (lineQty, lineHandle, lineInvoice) = gl.LineBaseQtys(d, l);
        var linked = l.ReceiptNo != null || l.ReturnShipmentNo != null;
        List<Row> rows;
        if (linked)
        {
            var src = gl.Doc(l.ReceiptNo ?? l.ReturnShipmentNo!);
            var n = l.ReceiptNo != null ? l.ReceiptLineNo : l.ReturnShipmentLineNo;
            var gline = src != null && n >= 1 && n <= src.Lines.Count ? src.Lines[n - 1] : null;
            rows = gline == null ? [] : [R(("entryNo", 0), ("serialNo", gline.SerialNo), ("lotNo", gline.LotNo), ("expirationDate", D(gline.Expiry)),
                ("quantityBase", lineQty), ("qtyToHandleBase", lineQty), ("qtyToInvoiceBase", lineQty), ("quantityHandledBase", lineQty), ("quantityInvoicedBase", 0m),
                ("applToItemEntry", gline.IleNo), ("note", $"来自 {src!.No} 第 {n} 行")) ];
        }
        else
            rows = (l.Tracking ?? []).Select(t => R(("entryNo", t.EntryNo), ("serialNo", t.SerialNo), ("lotNo", t.LotNo), ("expirationDate", D(t.ExpirationDate)),
                ("quantityBase", t.Qty), ("qtyToHandleBase", t.QtyToHandle), ("qtyToInvoiceBase", t.QtyToInvoice),
                ("quantityHandledBase", t.QtyHandled), ("quantityInvoicedBase", t.QtyInvoiced),
                ("applToItemEntry", t.ApplToItemEntry == 0 ? null : t.ApplToItemEntry), ("note", null))).ToList();
        decimal Sum(string k) => rows.Sum(r => r[k] is decimal x ? x : 0);
        var (tq, th, ti) = (Sum("quantityBase"), Sum("qtyToHandleBase"), Sum("qtyToInvoiceBase"));
        var editable = !linked && d.Status != PurchStatus.PendingApproval;
        var r = List(rows, new QueryCollection(), ["serialNo", "lotNo"], "quantityBase", "qtyToHandleBase", "qtyToInvoiceBase");
        r["record"] = R(("no", d.No), ("lineNo", l.LineNo), ("docPage", d.Type.Page()),
            ("source", $"{d.Type.Text()} {d.No} 第 {l.LineNo} 行"), ("itemNo", item.No), ("itemName", item.Name), ("trackingCode", item.Tracking.Text()),
            ("direction", inbound ? "入库（新的序列号 / 批号）" : "出库（从库存选择）"), ("locationCode", gl.M.LocName(d.LocationId)),
            ("lineQuantityBase", lineQty), ("lineQtyToHandleBase", lineHandle), ("lineQtyToInvoiceBase", lineInvoice),
            ("trackedQuantityBase", tq), ("trackedQtyToHandleBase", th), ("trackedQtyToInvoiceBase", ti),
            ("undefinedQuantityBase", lineQty - tq), ("undefinedQtyToHandleBase", lineHandle - th), ("undefinedQtyToInvoiceBase", lineInvoice - ti),
            ("serialNos", item.SerialNos), ("lotNos", item.LotNos), ("isOpen", editable),
            ("canAssignSerial", editable && inbound && item.Tracking == TrackingCode.Serial && lineQty > tq),
            ("canAssignLot", editable && inbound && item.Tracking.UsesLot() && lineQty > tq),
            ("canSelect", editable && !inbound && lineQty > tq),
            ("isLinked", linked));
        return r;
    }

    /// 选择分录 (Select Entries / Item Tracking Summary): the lots / serials of the item at the document's location with stock.
    static object TrackingAvailable(GlBook gl, IQueryCollection q)
    {
        var d = gl.Draft(Str(q, "no"));
        var l = gl.DraftLine(d, int.TryParse(Str(q, "lineNo"), out var n) ? n : 0);
        var item = gl.TrackedItem(d, l);
        var chosenOther = gl.PurchDrafts.Where(x => x.Type is PurchDocType.CreditMemo or PurchDocType.ReturnOrder && x.LocationId == d.LocationId)
            .SelectMany(x => x.Lines.Where(y => y.No == item.No && y != l)).SelectMany(y => y.Tracking ?? []).ToList();
        var rows = gl.OnHand(item.Id).Where(x => x.Location == d.LocationId && x.Qty > 0).Select(x =>
        {
            var other = chosenOther.Where(t => t.LotNo == x.Lot && t.SerialNo == x.Serial).Sum(t => t.Qty - t.QtyHandled);
            var here = l.Tracking?.Where(t => t.LotNo == x.Lot && t.SerialNo == x.Serial).Sum(t => t.Qty) ?? 0;
            var inbound = gl.ItemIles(item.Id).Where(e => e.Qty > 0 && e.LotNo == x.Lot && e.SerialNo == x.Serial && e.LocationId == d.LocationId).ToList();
            return R(("serialNo", x.Serial), ("lotNo", x.Lot), ("expirationDate", D(x.Expiry)), ("totalQuantity", x.Qty),
                ("selectedHere", here), ("selectedElsewhere", other), ("available", x.Qty - other - here),
                ("entries", string.Join("、", inbound.Select(e => $"{e.No} {e.DocNo}"))), ("canSelect", x.Qty - other - here > 0 && here == 0));
        });
        var r = List(rows, q, ["serialNo", "lotNo", "entries"], "totalQuantity", "available");
        r["record"] = R(("no", d.No), ("lineNo", l.LineNo), ("source", $"{d.Type.Text()} {d.No} 第 {l.LineNo} 行"), ("itemNo", item.No), ("itemName", item.Name),
            ("locationCode", gl.M.LocName(d.LocationId)), ("undefinedQuantityBase", Uom.Base(l.Quantity, l.QtyPerUom) - (l.Tracking?.Sum(t => t.Qty) ?? 0)));
        return r;
    }

    /// 获取收货行 / 获取退货发货行: the posted lines a draft invoice / credit memo can take (returns=true: return shipment lines).
    static object LinesToGet(GlBook gl, IQueryCollection q)
    {
        var d = gl.Draft(Str(q, "no"));
        var returns = Bool(q, "returns") == true;
        var m = gl.M;
        var cands = d.VendorId == 0 ? [] : gl.LinesToGet(d, returns);
        var rows = cands.Select(c =>
        {
            var item = m.ItemById(c.Line.ItemId);
            var per = c.Line.QtyPerUom ?? 1;
            return R(("documentNo", c.Doc.No), ("receiptLineNo", c.LineNo), ("postingDate", D(c.Doc.Date)), ("orderNo", c.Doc.OrderNo == "" ? null : c.Doc.OrderNo),
                ("buyFromVendorNo", m.ContactById(c.Doc.BuyFrom)?.Vend.No), ("buyFromVendorName", m.ContactById(c.Doc.BuyFrom)?.Name),
                ("type", "商品"), ("itemNo", item?.No), ("description", item?.Name), ("locationCode", m.LocName(c.Doc.LocationId)),
                ("quantity", c.Line.PriceQty), ("unitOfMeasureCode", c.Line.Uom ?? item?.Unit), ("qtyNotInvoiced", Uom.FromBase(c.Open, per)),
                ("directUnitCost", c.Line.Price), ("currencyCode", c.Doc.Currency), ("serialNo", c.Ile.SerialNo), ("lotNo", c.Ile.LotNo),
                ("itemLedgerEntryNo", c.Ile.No));
        }).ToList();
        var r = List(rows, q, ["documentNo", "orderNo", "itemNo", "description", "serialNo", "lotNo"], "qtyNotInvoiced");
        var pay = d.VendorId == 0 ? null : gl.PayToOf(d);
        r["record"] = R(("no", d.No), ("docPage", d.Type.Page()), ("payToVendorNo", pay?.Vend.No), ("payToName", pay?.Name), ("currencyCode", d.Currency),
            ("lineCount", rows.Count), ("canGetAll", rows.Count > 0 && d.Status == PurchStatus.Open));
        return r;
    }
}
