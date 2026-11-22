using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// Writes and runs of 收款日记账 and 核销客户分录 (CashReceipts.cs): write cash-receipt-lines, customer-apply-entry;
// run customer-apply-set-id, customer-post-application, cash-receipt-replace-lines.

public static class UiWriteCashReceipts
{
    public static void Register()
    {
        UiWrite.Writes["cash-receipt-lines"] = Lines;
        UiWrite.Writes["customer-apply-entry"] = (gl, r) =>
        {
            if (r.Op != "update") throw new UiFieldException("op", "核销分录页只能修改核销金额");
            var a = gl.CustApplyContext(r.Params);
            var e = gl.Cv(CvSide.Customer, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请指定分录号（entryNo）"));
            foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
                switch (k)
                {
                    case "amountToApply": gl.CustSetAmountToApply(a, e, r.Values.Dec(k) ?? 0); break;
                    default: throw new UiFieldException(k, $"核销分录页上只能改核销金额（{k} 不能改）");
                }
            return UiData.CustApplyOut(gl, gl.CustApplyContext(r.Params));
        };
        UiWrite.Runs["customer-apply-set-id"] = (gl, r) =>
        {
            var a = gl.CustApplyContext(r.Params);
            var e = gl.Cv(CvSide.Customer, r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行"));
            gl.CustToggleAppliesToId(a, e);
            var on = GlBook.Marked(a, e);
            return new { message = on ? $"分录 #{e.No} {e.DocNo} 已设置核销 ID {a.Id}，核销金额 {Math.Abs(GlBook.ToApply(e)):N2}" : $"分录 #{e.No} {e.DocNo} 已取消核销 ID" };
        };
        UiWrite.Runs["cash-receipt-replace-lines"] = ReplaceLines;
        UiWrite.Runs["customer-post-application"] = (gl, r) =>
        {
            var a = gl.CustApplyContext(r.Params);
            var app = gl.CustPostApplyWorksheet(a, r.Params.Date("postingDate"));
            var n = gl.DtlEntries.Count(x => x.Side == CvSide.Customer && x.ApplicationNo == app);
            return new { message = $"已过账核销 #{app}（{n} 条明细分录）" };
        };
    }

    /// The cash receipt journal's line write: the general journal-lines write on the template 收款, with the page's 收款 read back as
    /// BC's Payment (付款) and, on a new line, the balancing bank chosen on the page (BC: the batch's Bal. Account).
    static object Lines(GlBook gl, WriteReq req)
    {
        var p = req.Params?.DeepClone() as JsonObject ?? new JsonObject();
        p["template"] = GlBook.CashReceiptTemplate;
        if (p.Str("batch") is not { Length: > 0 }) p["batch"] = GlBook.CashReceiptTemplate;
        var values = req.Values?.DeepClone() as JsonObject ?? new JsonObject();
        if (values.Has("documentType")) values["documentType"] = UiData.ReceiptDocTypeIn(values.Str("documentType"));
        if (req.Op == "insert" && !values.Has("balAccountNo") && p.Str("bank") is { Length: > 0 } bank)
        {
            values["balAccountType"] = JnlAccType.Bank.Text();
            values["balAccountNo"] = bank;
        }
        var apply = values.Get("appliesToEntries") as JsonArray;
        values.Remove("appliesToEntries");
        if (apply != null && req.Op != "delete") return WithApplication(gl, req with { Params = p, Values = values }, apply);
        var res = UiWrite.Writes["journal-lines"](gl, req with { Params = p, Values = values });
        var row = new UiData.Row();
        foreach (var (k, v) in (Dictionary<string, object?>)res) row[k] = v;
        return UiData.DecorateReceipts(gl, row);
    }

    /// The web 核销 dialog's write: the line's values, then its marks (Applies-to ID) replaced by appliesToEntries
    /// [ { entryNo, amountToApply } ] (核销金额 positive, in the entry's terms; its whole remaining = all of it), as 核销分录 marks
    /// them (customer-apply-entry / vendor-apply-entry). [] only drops the marks (a single document goes by appliesToDocNo). The
    /// line's amount stays as written. A refused value or entry leaves the batch and the marks as they were.
    static object WithApplication(GlBook gl, WriteReq req, JsonArray apply)
    {
        var b = gl.Batch(req.Params.Str("batch")!, create: req.Op == "insert", template: GlBook.CashReceiptTemplate);
        var lines = b.Lines.ToList();
        var lastLineNo = b.LastLineNo;
        var series = gl.Batches.Where(x => x.Template == b.Template).Select(x => (x, x.LastNo)).ToList();
        var old = req.Key.Int("lineNo") is int k ? b.Lines.FirstOrDefault(l => l.LineNo == k) : null;
        var oldApply = old == null ? default : (Entries: old.AppliesToEntries, old.AppliesToDocNo);
        var marks = gl.CvEntries.Where(e => e.AppliesToId != null || e.AmountToApply != 0).Select(e => (e, e.AppliesToId, e.AmountToApply)).ToList();
        try
        {
            // The old marks go first (核销单据编号 drops the list without unmarking the entries).
            if (old != null)
            {
                var side = old.AccType == JnlAccType.Vendor ? CvSide.Vendor : CvSide.Customer;
                foreach (var no in old.AppliesToEntries)
                    if (gl.CvOf(side).FirstOrDefault(e => e.No == no) is { } e && e.AppliesToId == old.DocNo) { e.AppliesToId = null; e.AmountToApply = 0; }
                old.AppliesToEntries = [];
            }
            var res = (Dictionary<string, object?>)UiWrite.Writes["journal-lines"](gl, req);
            var lineNo = (res.GetValueOrDefault("key") as Dictionary<string, object?>)?.GetValueOrDefault("lineNo") as int? ?? throw new ArgumentException("写入后找不到这一行");
            var l = b.Lines.First(x => x.LineNo == lineNo);
            if (apply.Count > 0)
            {
                if (l.AccType is not (JnlAccType.Customer or JnlAccType.Vendor)) throw new UiFieldException("accountType", "只有客户、供应商行能核销");
                var keep = l.Amount;
                var cust = l.AccType == JnlAccType.Customer;
                var ctx = new JsonObject { ["template"] = b.Template, ["batch"] = b.Name, ["lineNo"] = (decimal)l.LineNo };
                var a = cust ? gl.CustApplyContext(ctx) : gl.ApplyContext(ctx);
                foreach (var en in apply.OfType<JsonObject>())
                {
                    var no = en.Int("entryNo") ?? throw new UiFieldException("appliesToEntries", "核销分录缺分录号");
                    var amt = en.Dec("amountToApply") ?? 0;
                    if (cust) gl.CustSetAmountToApply(a, gl.Cv(CvSide.Customer, no), amt);
                    else gl.SetAmountToApply(a, gl.Cv(CvSide.Vendor, no), amt);
                }
                l.Amount = keep;
            }
            var row = new UiData.Row();
            foreach (var (key, v) in (Dictionary<string, object?>)UiData.JournalLinesOf(gl, b.Template, b.Name)) row[key] = v;
            row["key"] = res.GetValueOrDefault("key");
            return UiData.DecorateReceipts(gl, row);
        }
        catch (Exception)
        {
            b.Lines.Clear();
            b.Lines.AddRange(lines);
            b.LastLineNo = lastLineNo;
            foreach (var (x, n) in series) x.LastNo = n;
            if (old != null) (old.AppliesToEntries, old.AppliesToDocNo) = (oldApply.Entries, oldApply.AppliesToDocNo);
            foreach (var (e, id, amt) in marks) { e.AppliesToId = id; e.AmountToApply = amt; }
            foreach (var e in gl.CvEntries.Where(e => (e.AppliesToId != null || e.AmountToApply != 0) && !marks.Any(m => m.e == e)))
            { e.AppliesToId = null; e.AmountToApply = 0; }
            throw;
        }
    }

    /// Save a whole batch edited locally (the Qt sheet): params { batch, lines: [ { the line's fields as journal-lines writes them,
    /// appliesToEntries: [ { entryNo, amountToApply } ] } ] }. The batch's lines are replaced in one go: a refused line or field
    /// leaves the batch as it was (400, field "line:{index}:{field}"). Document numbers are taken as given; the number series is
    /// advanced only past the numbers actually used.
    static object ReplaceLines(GlBook gl, RunReq req)
    {
        var p = req.Params;
        var batch = p.Str("batch") is { Length: > 0 } bn ? bn : GlBook.CashReceiptTemplate;
        var lines = p.Get("lines") as JsonArray ?? throw new UiFieldException("lines", "请给出要保存的行（lines）");
        var b = gl.Batch(batch, create: true, template: GlBook.CashReceiptTemplate);
        var series = gl.Batches.Where(x => x.Template == b.Template).ToList();
        var oldLines = b.Lines.ToList();
        var oldLastLineNo = b.LastLineNo;
        var oldLastNo = series.Select(x => (x, x.LastNo)).ToList();
        var marks = gl.CvOf(CvSide.Customer).Where(e => e.AppliesToId != null || e.AmountToApply != 0).Select(e => (e, e.AppliesToId, e.AmountToApply)).ToList();
        try
        {
            // The old lines' Applies-to ID marks go with them.
            foreach (var l in oldLines)
                foreach (var no in l.AppliesToEntries)
                    if (gl.CvOf(CvSide.Customer).FirstOrDefault(e => e.No == no) is { } e && e.AppliesToId == l.DocNo) { e.AppliesToId = null; e.AmountToApply = 0; }
            b.Lines.Clear();
            for (var i = 0; i < lines.Count; i++)
            {
                var v = lines[i] as JsonObject ?? throw new UiFieldException($"line:{i}:", $"第 {i + 1} 行看不懂");
                v = (JsonObject)v.DeepClone();
                var entries = v.Get("appliesToEntries") as JsonArray;
                v.Remove("appliesToEntries");
                if (v.Has("documentType")) v["documentType"] = UiData.ReceiptDocTypeIn(v.Str("documentType"));
                try
                {
                    var line = gl.InsertJournalLine(b, v);
                    if (entries is { Count: > 0 })
                    {
                        var a = gl.CustApplyContext(new JsonObject { ["template"] = b.Template, ["batch"] = b.Name, ["lineNo"] = line.LineNo });
                        foreach (var en in entries.OfType<JsonObject>())
                        {
                            var e = gl.Cv(CvSide.Customer, en.Int("entryNo") ?? throw new UiFieldException("appliesToEntries", "核销分录缺分录号"));
                            var amt = en.Dec("amountToApply") ?? 0;
                            if (amt == 0) gl.CustToggleAppliesToId(a, e);
                            else gl.CustSetAmountToApply(a, e, amt);
                        }
                    }
                }
                catch (UiFieldException f) { throw new UiFieldException($"line:{i}:{f.Field}", $"第 {i + 1} 行：{f.Message}"); }
                catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException($"line:{i}:", $"第 {i + 1} 行：{e.Message}"); }
            }
            // Inserting takes a default number before the given one replaces it: keep the series where the used numbers leave it.
            var used = b.Lines.Select(l => l.DocNo.StartsWith(b.Prefix) && int.TryParse(l.DocNo[b.Prefix.Length..], out var n) ? n : 0)
                .Concat(oldLastNo.Select(x => x.LastNo)).DefaultIfEmpty(0).Max();
            foreach (var x in series) x.LastNo = used;
            return new { message = $"已保存 {batch} 的 {b.Lines.Count} 行", lines = b.Lines.Count };
        }
        catch (ArgumentException)
        {
            b.Lines.Clear();
            b.Lines.AddRange(oldLines);
            b.LastLineNo = oldLastLineNo;
            foreach (var (x, n) in oldLastNo) x.LastNo = n;
            foreach (var (e, id, amt) in marks) { e.AppliesToId = id; e.AmountToApply = amt; }
            foreach (var e in gl.CvOf(CvSide.Customer).Where(e => (e.AppliesToId != null || e.AmountToApply != 0) && !marks.Any(m => m.e == e)))
            { e.AppliesToId = null; e.AmountToApply = 0; }
            throw;
        }
    }
}
