using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 存货第二期's writes and actions for the desktop (docs/ui-skeleton.md §7), on ItemJournals.cs and TransferOrders.cs:
///   write item-journal-lines     key { lineNo }, params { template: item | phys | reclass, batch }; answers the batch as item-journal-lines
///   run   item-journal-post      { template, batch } (preview supported: the same posting inside GlBook.DryRun)
///   run   phys-calculate-inventory { batch, postingDate, item?, location?, includeZero? }
///   write transfer-order         key { no }; insert makes a new order; values keyed like the document page's fields
///   write transfer-order-line    key { lineNo }, params { no }; values keyed like the lines' columns
///   run   transfer-new / transfer-release / transfer-reopen      { no }
///   run   transfer-post          { no, option: ship | receive } (preview supported)
public static class UiWriteInventory
{
    public static void Register()
    {
        UiData.RegisterInventory2();
        UiData.RegisterUoms();
        UiWriteRevaluation.Register();
        UiWriteAssembly.Register();
        UiWrite.Writes["item-journal-lines"] = JournalLines;
        UiWrite.Runs["item-journal-post"] = (gl, r) => gl.InvUnit(() =>
        {
            var (t, batch) = Where(r.Params);
            return (object)new { message = gl.PostItemJournal(gl.ItemBatch(t, batch)) };
        });
        UiWrite.Runs["phys-calculate-inventory"] = (gl, r) => gl.InvUnit(() =>
        {
            var p = r.Params;
            var b = gl.ItemBatch(ItemJnlTemplate.Phys, p.Str("batch"), create: true);
            var msg = gl.CalculateInventory(b, p.Date("postingDate") ?? gl.WorkDate, p.Str("item") is { Length: > 0 } i ? i : null,
                p.Str("location") is { Length: > 0 } l ? l : null, p.Bool("includeZero") ?? false);
            return (object)new { message = msg };
        });
        UiWrite.Writes["transfer-order"] = TransferHeader;
        UiWrite.Writes["transfer-order-line"] = TransferLineWrite;
        UiWrite.Runs["transfer-new"] = (gl, r) => gl.InvUnit(() =>
        {
            var t = gl.NewTransferOrder();
            return (object)new { message = $"已新建调拨单 {t.No}", open = new { page = "inv.transfer-order", @params = new Dictionary<string, string> { ["no"] = t.No } } };
        });
        UiWrite.Runs["transfer-release"] = (gl, r) => Run(gl, r, t => gl.ReleaseTransfer(t));
        UiWrite.Runs["transfer-reopen"] = (gl, r) => Run(gl, r, t => gl.ReopenTransfer(t));
        UiWrite.Runs["transfer-post"] = (gl, r) => Run(gl, r, t => gl.PostTransfer(t, r.Params.Str("option")));
        UiWarehouse.Register();
    }

    static (ItemJnlTemplate Template, string Batch) Where(JsonObject? p) =>
        (ItemJnlText.ParseTemplate(p.Str("template")), p.Str("batch") is { Length: > 0 } b ? b : GlBook.DefaultItemBatch);

    /// { op, key: { lineNo }, values, params: { template, batch } } → the batch's lines as item-journal-lines reads them, plus the key written.
    static object JournalLines(GlBook gl, WriteReq req) => gl.InvUnit(() =>
    {
        var (t, batch) = Where(req.Params);
        var b = gl.ItemBatch(t, batch, create: req.Op == "insert");
        int? lineNo = null;
        switch (req.Op)
        {
            case "insert":
                lineNo = gl.InsertItemJnlLine(b, req.Values, req.Key.Int("lineNo")).LineNo;
                break;
            case "update":
                lineNo = req.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）");
                gl.UpdateItemJnlLine(b, lineNo.Value, req.Values);
                break;
            case "delete":
                gl.DeleteItemJnlLine(b, req.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）"));
                break;
            default:
                throw new ArgumentException($"看不懂的操作：{req.Op}（insert / update / delete）");
        }
        var r = UiData.ItemJournalOut(gl, t, b.Name, null);
        r["key"] = lineNo is { } n ? new Dictionary<string, object?> { ["lineNo"] = n } : null;
        return (object)r;
    });

    static object Run(GlBook gl, RunReq r, Func<TransferOrder, InvResult> f) => gl.InvUnit(() =>
    {
        var res = f(gl.TransferOrderOf(r.Params.Str("no")));
        return (object)new { message = res.Message, open = res.Open };
    });

    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    /// Fields that may change on a released order (BC lets you set the posting date and what to ship / receive).
    static readonly HashSet<string> ReleasedOk = ["postingDate", "assignedUserId", "externalDocumentNo", "qtyToShip", "qtyToReceive", "transferFromBinCode", "transferToBinCode"];

    static void CheckStatus(TransferOrder t, IEnumerable<string> keys)
    {
        if (t.Status == TransferStatus.Open) return;
        if (keys.FirstOrDefault(k => !ReleasedOk.Contains(k)) is { } bad)
            throw new UiFieldException(bad, $"调拨单 {t.No} 的状态是「已发布」，必须是「未结」才能修改（BC：Status must be equal to 'Open'）");
    }

    // ---------- header ----------

    static object TransferHeader(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var v = r.Values;
        TransferOrder t;
        switch (r.Op)
        {
            case "insert": t = gl.NewTransferOrder(); break;
            case "update": t = gl.TransferOrderOf(r.Key.Str("no")); break;
            case "delete":
                t = gl.TransferOrderOf(r.Key.Str("no"));
                gl.DeleteTransferOrder(t);
                return (object)new { record = (object?)null, rows = new List<object>(), deleted = t.No };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        CheckStatus(t, keys);
        foreach (var k in keys) OnField(k, () => SetHeader(gl, t, k, v));
        return (object)UiData.TransferOut(gl, t);
    });

    static void SetHeader(GlBook gl, TransferOrder t, string k, JsonObject? v)
    {
        string S() => v.Str(k) ?? "";
        DateTime Dt() => v.Date(k) ?? throw new UiFieldException(k, "日期不能为空");
        var moved = t.Lines.Any(l => l.QtyShipped != 0);
        Location Loc()
        {
            if (moved) throw new UiFieldException(k, "已经发货的调拨单不能改地点");
            return gl.LocationByCode(S(), k);
        }
        switch (k)
        {
            case "transferFromCode":
                var from = Loc();
                if (from.UseAsInTransit) throw new UiFieldException(k, $"{from.Name} 是在途地点，不能作调出地点");
                if (from.Id == t.ToId) throw new UiFieldException(k, "调出地点和调入地点不能相同");
                t.FromId = from.Id;
                foreach (var l in t.Lines.Where(l => l.QtyShipped == 0)) l.BinCode = gl.DefaultBin(l.ItemId, from.Id);
                break;
            case "transferToCode":
                var to = Loc();
                if (to.UseAsInTransit) throw new UiFieldException(k, $"{to.Name} 是在途地点，不能作调入地点");
                if (to.Id == t.FromId) throw new UiFieldException(k, "调出地点和调入地点不能相同");
                t.ToId = to.Id;
                foreach (var l in t.Lines) l.ReceiveBinCode = gl.DefaultBin(l.ItemId, to.Id);
                break;
            case "inTransitCode":
                var it = Loc();
                if (!it.UseAsInTransit) throw new UiFieldException(k, $"{it.Name} 不是在途地点（地点卡片上「用作在途」）");
                t.InTransitId = it.Id;
                break;
            case "postingDate": t.PostingDate = Dt(); break;
            case "shipmentDate":
                var oldS = t.ShipmentDate; t.ShipmentDate = Dt();
                foreach (var l in t.Lines.Where(l => l.ShipmentDate == oldS)) l.ShipmentDate = t.ShipmentDate;
                break;
            case "receiptDate":
                var oldR = t.ReceiptDate; t.ReceiptDate = Dt();
                foreach (var l in t.Lines.Where(l => l.ReceiptDate == oldR)) l.ReceiptDate = t.ReceiptDate;
                break;
            case "assignedUserId": t.AssignedUser = S(); break;
            case "externalDocumentNo": t.ExtDocNo = S(); break;
            default: throw new UiFieldException(k, $"这个字段不能改：{k}");
        }
    }

    // ---------- lines ----------

    static readonly string[] LineOrder = ["itemNo", "description", "unitOfMeasureCode", "quantity", "qtyToShip", "qtyToReceive"];

    static object TransferLineWrite(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var t = gl.TransferOrderOf(r.Params.Str("no") ?? r.Key.Str("no"));
        var v = r.Values;
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        TransferLine l;
        switch (r.Op)
        {
            case "insert":
                if (t.Status != TransferStatus.Open) throw new ArgumentException($"调拨单 {t.No} 已发布，先重新打开才能加行");
                l = gl.NewTransferLine(t, r.Key.Int("lineNo"));
                break;
            case "update":
                l = gl.TransferLineOf(t, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"));
                CheckStatus(t, keys);
                break;
            case "delete":
                if (t.Status != TransferStatus.Open) throw new ArgumentException($"调拨单 {t.No} 已发布，先重新打开才能删行");
                l = gl.TransferLineOf(t, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"));
                if (l.QtyShipped != 0) throw new ArgumentException($"第 {l.LineNo} 行已经发货，不能删除");
                t.Lines.Remove(l);
                return (object)UiData.TransferOut(gl, t);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in keys.OrderBy(k => Array.IndexOf(LineOrder, k) is var i && i >= 0 ? i : 99)) OnField(k, () => SetLine(gl, t, l, k, v));
        var res = UiData.TransferOut(gl, t);
        res["key"] = new Dictionary<string, object?> { ["lineNo"] = l.LineNo };
        return (object)res;
    });

    static void SetLine(GlBook gl, TransferOrder t, TransferLine l, string k, JsonObject? v)
    {
        string? S() => v.Str(k) is { Length: > 0 } s ? s : null;
        decimal N() => v.Dec(k) ?? 0;
        switch (k)
        {
            case "itemNo":
                if (l.QtyShipped != 0) throw new UiFieldException(k, "已经发货的行不能改商品");
                if (S() == null) { (l.ItemId, l.Description, l.Uom, l.QtyPerUom, l.VariantCode) = (0, "", "", 1, null); break; }
                var item = GlOps.FindItem(gl.M, S()!);
                if (item.Type != ItemType.Inventory) throw new UiFieldException(k, $"{item.Name} 不是库存商品，不能调拨");
                var oldName = gl.M.ItemById(l.ItemId)?.Name;
                if (l.ItemId != item.Id) l.VariantCode = null;
                l.ItemId = item.Id;
                (l.Uom, l.QtyPerUom) = ("", 1);   // BC: a transfer line starts in the item's base unit
                if (l.Description == "" || l.Description == oldName) l.Description = item.Name;
                if (item.Tracking == TrackingCode.None) (l.LotNo, l.SerialNo) = (null, null);
                // 库位 (Warehouse.cs): from the item's default bin content at each location, else the location's default bin.
                l.BinCode = gl.DefaultBin(item.Id, t.FromId);
                l.ReceiveBinCode = gl.DefaultBin(item.Id, t.ToId);
                break;
            case "transferFromBinCode":
                if (l.QtyShipped != 0 && l.QtyShipped == l.Quantity) throw new UiFieldException(k, "这一行已经全部发货");
                l.BinCode = gl.CheckBinCode(t.FromId, S(), k);
                break;
            case "transferToBinCode": l.ReceiveBinCode = gl.CheckBinCode(t.ToId, S(), k); break;
            case "description": l.Description = S() ?? ""; break;
            case "variantCode":
                if (l.QtyShipped != 0) throw new UiFieldException(k, "已经发货的行不能改变体代码");
                l.VariantCode = S() == null ? null : GlBook.CheckVariant(gl.M.ItemById(l.ItemId) ?? throw new UiFieldException(k, "先填商品编号，再选变体代码"), S(), k);
                break;
            case "unitOfMeasureCode":
                if (l.QtyShipped != 0) throw new UiFieldException(k, "已经发货的行不能改单位代码");
                var it = gl.M.ItemById(l.ItemId) ?? throw new UiFieldException(k, "先填商品编号，再选单位代码");
                var u = it.UomOf(S(), k);
                (l.Uom, l.QtyPerUom) = (u.Code == it.Unit ? "" : u.Code, u.QtyPer);
                break;
            case "quantity": gl.SetTransferQty(l, N()); break;
            case "qtyToShip": gl.SetQtyToShip(l, N()); break;
            case "qtyToReceive": gl.SetQtyToReceive(l, N()); break;
            case "shipmentDate": l.ShipmentDate = v.Date(k); break;
            case "receiptDate": l.ReceiptDate = v.Date(k); break;
            case "lotNo": l.LotNo = S(); break;
            case "serialNo": l.SerialNo = S(); break;
            case "shortcutDimension1Code": l.Dept = S(); break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }
}
