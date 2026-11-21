using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// POST /api/ui/write/{name}: { op: insert | update | delete, key, values, params } → { record } or { rows }.
public record WriteReq(string? Op, JsonObject? Key, JsonObject? Values, JsonObject? Params);

/// POST /api/ui/run/{action}: { params, preview } → { preview: { tables } } or { result: { message, open? } }.
public record RunReq(JsonObject? Params, bool Preview);

/// A delete that needs the user's go-ahead (BC: "... is used ... Do you want to delete it?"): 400 { error, field: null, confirm: true }.
/// The desktop asks with the error text and sends the same delete again with values { confirmed: true }.
public class UiConfirmException(string message) : ArgumentException(message);

/// A refused write that belongs to one field: 400 { error, field }.
public class UiFieldException(string field, string message) : ArgumentException(message)
{
    public string Field { get; } = field;
}

/// The desktop's write and run contract (docs/api.md). Each module registers its handlers by name (UiModules.cs); the routes lock
/// the book, turn ArgumentException into 400 { error, field? }, save the book after a write / run, and run a preview through
/// GlBook.DryRun: the same handler, the same posting code, then everything is cut back ("preview what is posted").
public static class UiWrite
{
    public static readonly Dictionary<string, Func<GlBook, WriteReq, object>> Writes = new();
    public static readonly Dictionary<string, Func<GlBook, RunReq, object>> Runs = new();

    static IResult Error(ArgumentException e) => Results.BadRequest(e switch
    {
        UiFieldException f => new { error = e.Message, field = (string?)f.Field, confirm = false },
        UiConfirmException => new { error = e.Message, field = (string?)null, confirm = true },
        _ => new { error = e.Message, field = (string?)null, confirm = false }
    });

    public static void MapUiWrite(this WebApplication app)
    {
        UiModules.RegisterAll();   // every module's sources, writes and runs (UiModules.cs)
        var ui = app.MapGroup("/api/ui");
        ui.MapPost("/write/{name}", (GlBook gl, string name, WriteReq req) =>
        {
            if (!Writes.TryGetValue(name, out var f)) return Results.NotFound(new { error = $"没有这个写入：{name}" });
            lock (gl)
            {
                // Reservations (Reservations.cs) give way to what a write deleted or reduced.
                try { var res = f(gl, req); gl.SyncReservations(); return Results.Ok(res); }
                catch (ArgumentException e) { return Error(e); }
                finally { GlStore.Save(gl); }
            }
        });
        ui.MapPost("/run/{action}", (GlBook gl, string action, RunReq req) =>
        {
            if (!Runs.TryGetValue(action, out var f)) return Results.NotFound(new { error = $"没有这个动作：{action}" });
            lock (gl)
            {
                if (req.Preview)
                {
                    var values = new List<ValueEntry>();
                    var before = gl.Values.Count;
                    var queuedBefore = gl.CostQueue.Count;
                    List<PostValueEntryToGl> queued = [];
                    List<object> extra = [];
                    var p = gl.DryRun(action, () =>
                    {
                        var r = f(gl, req); values = gl.Values.Skip(before).ToList(); gl.SyncReservations();
                        // 自动成本过账 off (InventoryPosting.cs): the cost G/L lines that wait for 过账存货成本到总账.
                        queued = gl.CostQueue.Count > queuedBefore ? gl.CostQueue.Skip(queuedBefore).ToList() : [];
                        // A batch that changes entries in place (调整附加报告币种) shows what it did in tables of its own.
                        if (r is IPreviewExtra x) extra = x.Tables(gl);
                        return r;
                    });
                    if (p.Error != null) return Results.BadRequest(new { error = p.Error, field = (string?)null });
                    return Results.Ok(new { preview = new { tables = PreviewTables(gl, p, values).Concat(UiData.DeferredTables(gl, queued)).Concat(extra).ToList() } });
                }
                try { var res = f(gl, req); gl.SyncReservations(); return Results.Ok(new { result = res }); }
                catch (ArgumentException e) { return Error(e); }
                finally { GlStore.Save(gl); }
            }
        });
    }

    // ---------- the preview's tables, one per ledger that the posting appended to ----------

    static object Col(string key, string title, string kind) => new { key, title, kind };

    public static List<object> PreviewTables(GlBook gl, PostingPreview p, List<ValueEntry> values)
    {
        var m = gl.M;
        var tables = new List<object>();
        void Add(string title, object[] cols, IEnumerable<Dictionary<string, object?>> rows)
        {
            var list = rows.ToList();
            if (list.Count > 0) tables.Add(new { title, columns = cols, rows = list });
        }
        static string D(DateTime d) => d.ToString("yyyy-MM-dd");
        object[] glCols = [Col("date", "过账日期", "date"), Col("doc", "单据编号", "code"), Col("accountCode", "科目编号", "code"), Col("accountName", "科目名称", "text"),
                Col("memo", "说明", "text"), Col("debit", "借方金额", "money"), Col("credit", "贷方金额", "money")];
        // With an additional reporting currency: 附加币种金额 (Additional-Currency Amount) too.
        if (gl.Arc != null) glCols = [.. glCols, Col("acy", $"附加币种金额（{gl.Arc}）", "money")];
        Add("总账分录", glCols,
            p.Entries.Select(e =>
            {
                var r = new Dictionary<string, object?>
                {
                    ["date"] = D(e.Date), ["doc"] = e.DocNo, ["accountCode"] = m.Acc(e.AccountId)?.Code, ["accountName"] = m.Acc(e.AccountId)?.Name,
                    ["memo"] = e.Memo, ["debit"] = e.Debit, ["credit"] = e.Credit
                };
                if (gl.Arc != null) r["acy"] = e.AddCurrAmount;
                return r;
            }));
        Add("增值税分录", [Col("date", "过账日期", "date"), Col("doc", "单据编号", "code"), Col("type", "类型", "status"), Col("vatBus", "增值税业务过账组", "code"),
                Col("vatProd", "增值税产品过账组", "code"), Col("base", "基数", "money"), Col("amount", "金额", "money")],
            p.Vat.Select(v => new Dictionary<string, object?>
            {
                ["date"] = D(v.PostingDate), ["doc"] = v.DocNo, ["type"] = v.Type.Text(), ["vatBus"] = v.VatBus, ["vatProd"] = v.VatProd, ["base"] = v.Base, ["amount"] = v.Amount
            }));
        Add("预扣税分录", UiData.WhtPreviewColumns, UiData.WhtPreviewRows(gl, p.Wht));   // UiDataWht.cs
        Add("供应商/客户分类账分录", [Col("date", "过账日期", "date"), Col("docType", "单据类型", "status"), Col("doc", "单据编号", "code"), Col("contact", "往来方", "text"),
                Col("currency", "币种", "code"), Col("amount", "金额", "money"), Col("amountLcy", "金额（本币）", "money"), Col("dueDate", "到期日", "date")],
            p.Cv.Select(e => new Dictionary<string, object?>
            {
                ["date"] = D(e.Date), ["docType"] = e.DocType.Text(), ["doc"] = e.DocNo, ["contact"] = m.ContactById(e.ContactId)?.Name, ["currency"] = e.Currency,
                ["amount"] = e.Amount, ["amountLcy"] = e.AmountLcy, ["dueDate"] = D(e.DueDate)
            }));
        // Applications, unapplications and reversals write detailed entries only (often no G/L at all): show them.
        Add("明细供应商/客户分类账分录", [Col("date", "过账日期", "date"), Col("entryType", "分录类型", "status"), Col("doc", "单据编号", "code"), Col("entryNo", "分类账分录号", "int"),
                Col("appliedEntryNo", "已核销分录号", "int"), Col("contact", "往来方", "text"), Col("currency", "币种", "code"), Col("amount", "金额", "money"), Col("amountLcy", "金额（本币）", "money")],
            p.Dtl.Where(x => x.Type != DtlType.InitialEntry).Select(x => new Dictionary<string, object?>
            {
                ["date"] = D(x.Date), ["entryType"] = x.Type.Text() + (x.Unapplied ? "（撤销）" : ""), ["doc"] = x.DocNo, ["entryNo"] = x.EntryNo,
                ["appliedEntryNo"] = x.AppliedEntryNo == 0 ? null : x.AppliedEntryNo, ["contact"] = m.ContactById(x.ContactId)?.Name, ["currency"] = x.Currency,
                ["amount"] = x.Amount, ["amountLcy"] = x.AmountLcy
            }));
        Add("商品分类账分录", [Col("date", "过账日期", "date"), Col("doc", "单据编号", "code"), Col("itemNo", "商品编号", "code"), Col("description", "说明", "text"),
                Col("location", "位置代码", "code"), Col("qty", "数量", "qty"), Col("tracking", "序列号 / 批号", "code")],
            p.Iles.Select(e => new Dictionary<string, object?>
            {
                ["date"] = D(e.Date), ["doc"] = e.DocNo, ["itemNo"] = m.ItemById(e.ItemId)?.No, ["description"] = m.ItemById(e.ItemId)?.Name,
                ["location"] = m.LocName(e.LocationId), ["qty"] = e.Qty, ["tracking"] = e.SerialNo ?? e.LotNo
            }));
        Add("仓库分录", [Col("date", "过账日期", "date"), Col("doc", "单据编号", "code"), Col("entryType", "分录类型", "status"), Col("itemNo", "商品编号", "code"),
                Col("location", "地点代码", "code"), Col("bin", "库位代码", "code"), Col("lotNo", "批号", "code"), Col("qty", "数量", "qty"), Col("ileNo", "商品分类账分录编号", "int")],
            p.Whse.Select(w => new Dictionary<string, object?>
            {
                ["date"] = D(w.Date), ["doc"] = w.DocNo, ["entryType"] = w.EntryType, ["itemNo"] = m.ItemById(w.ItemId)?.No, ["location"] = m.LocName(w.LocationId),
                ["bin"] = w.BinCode, ["lotNo"] = w.LotNo ?? w.SerialNo, ["qty"] = w.Qty, ["ileNo"] = w.IleNo
            }));
        Add("价值分录", [Col("date", "过账日期", "date"), Col("doc", "单据编号", "code"), Col("itemNo", "商品编号", "code"), Col("ileNo", "商品分类账分录编号", "int"),
                Col("entryType", "分录类型", "status"), Col("expected", "成本金额（预期）", "money"), Col("actual", "成本金额（实际）", "money"), Col("invoicedQty", "已开票数量", "qty"), Col("chargeNo", "商品附加费编号", "code")],
            values.Select(v => new Dictionary<string, object?>
            {
                ["date"] = D(v.Date), ["doc"] = v.DocNo, ["itemNo"] = m.ItemById(v.ItemId)?.No, ["ileNo"] = v.IleNo, ["entryType"] = v.EntryType.Text(),
                ["expected"] = v.ExpectedAmount, ["actual"] = v.ActualAmount, ["invoicedQty"] = v.InvoicedQty, ["chargeNo"] = v.ChargeNo
            }));
        Add("银行账户分类账分录", [Col("date", "过账日期", "date"), Col("doc", "单据编号", "code"), Col("bank", "银行账户", "code"), Col("amount", "金额", "money")],
            p.Bank.Select(b => new Dictionary<string, object?> { ["date"] = D(b.Date), ["doc"] = b.DocNo, ["bank"] = b.Bank, ["amount"] = b.Amount }));
        return tables;
    }

    // ---------- reading the request ----------

    public static JsonNode? Get(this JsonObject? o, string k) => o != null && o.TryGetPropertyValue(k, out var v) ? v : null;
    public static bool Has(this JsonObject? o, string k) => o != null && o.ContainsKey(k);

    public static string? Str(this JsonObject? o, string k) => o.Get(k) switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>().Trim(),
        JsonValue v when v.GetValueKind() == JsonValueKind.Null => null,
        var n => n.ToJsonString().Trim('"')
    };

    public static decimal? Dec(this JsonObject? o, string k)
    {
        var n = o.Get(k);
        if (n is JsonValue v && v.GetValueKind() == JsonValueKind.Number) return v.GetValue<decimal>();
        var s = o.Str(k);
        if (string.IsNullOrEmpty(s)) return null;
        return decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d
            : throw new UiFieldException(k, $"数字看不懂：{s}");
    }

    public static int? Int(this JsonObject? o, string k) => o.Dec(k) is { } d ? (int)d : null;

    public static DateTime? Date(this JsonObject? o, string k) => o.Str(k) is { Length: > 0 } s
        ? DateTime.TryParse(s, out var d) ? d.Date : throw new UiFieldException(k, $"日期看不懂：{s}")
        : null;

    public static bool? Bool(this JsonObject? o, string k) => o.Get(k) switch
    {
        null => null,
        JsonValue v when v.GetValueKind() is JsonValueKind.True or JsonValueKind.False => v.GetValue<bool>(),
        _ => o.Str(k) is { } s ? s is "true" or "1" or "是" : null
    };
}
