using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 日记账的桌面录入和过账 (docs/api.md): the write "journal-lines" (insert / update / delete one line of a batch, field by
// field as BC validates them) and the action "journal-post" (post the batch; with preview:true UiWrite runs it through GlBook.DryRun,
// the same posting code as GlBook.PreviewBatch). Reads: "journal-lines" (the batch's lines, as journal-batch-lines plus the fields only
// the general journal shows), "general-journal-batches", and the editors' lookups "journal-accounts" / "journal-apply-docs".
public static class UiWriteJournals
{
    public static void Register()
    {
        UiWrite.Writes["journal-lines"] = Lines;
        UiWrite.Runs["journal-post"] = Post;
        UiWrite.Runs["vendor-suggest-payments"] = Suggest;
    }

    /// 建议供应商付款 on the payment journal (GlBook.SuggestVendorPayments): params batch and the request page's options from the
    /// journal's filter bar: lastPaymentDate (required), findPaymentDiscounts, postingDate (blank = work date), startingDocNo,
    /// vendor (no. or name; blank = all), bank (the balancing bank account; blank = the first), summarizePerVendor.
    static object Suggest(GlBook gl, RunReq req)
    {
        var p = req.Params;
        var batch = p.Str("batch") is { Length: > 0 } b ? b : throw new ArgumentException("请先选一个批名（batch）");
        var last = p.Date("lastPaymentDate") ?? throw new UiFieldException("lastPaymentDate", "请填最后付款日期（BC：Last Payment Date）");
        var posting = p.Date("postingDate") ?? gl.WorkDate;
        var vendor = p.Str("vendor") is { Length: > 0 } v ? gl.JournalAccount(JnlAccType.Vendor, v).Name : null;
        var bank = p.Str("bank") is { Length: > 0 } bk ? gl.JournalAccount(JnlAccType.Bank, bk).No : null;
        var r = new SuggestReq(last, posting, bank, p.Bool("findPaymentDiscounts") ?? false, p.Bool("summarizePerVendor") ?? false,
            vendor == null ? null : [vendor], null, p.Str("startingDocNo"));
        var lines = gl.SuggestVendorPayments(batch, r);
        if (lines.Count == 0)
            return new { message = $"没有要建议的付款：到 {last:yyyy-MM-dd} 到期（或可享付款折扣）的未结清供应商分录都已暂挂、已在日记账里核销，或没有。" };
        var byCur = lines.GroupBy(l => l.Currency).Select(g => $"{g.Sum(l => l.Amount):#,0.00} {(g.Key == "" ? "本位币" : g.Key)}");
        return new { message = $"已建议 {lines.Count} 行付款（{lines.Select(l => l.AccNo).Distinct().Count()} 家供应商，{string.Join(" + ", byCur)}），单据号 {lines[0].DocNo}–{lines[^1].DocNo}。检查后「预览过账」/「过账」。" };
    }

    static (string Template, string Batch) Where(JsonObject? p) =>
        (p.Str("template") is { Length: > 0 } t ? t : GlBook.JournalTemplate,
         p.Str("batch") is { Length: > 0 } b ? b : throw new ArgumentException("请先选一个批名（batch）"));

    /// { op, key: { lineNo }, values: { postingDate, accountNo, amount, ... }, params: { template, batch } } →
    /// { rows, record, key }: the batch's lines as the page reads them (journal-lines) and the key of the line written.
    static object Lines(GlBook gl, WriteReq req)
    {
        var (template, batch) = Where(req.Params);
        var b = gl.Batch(batch, create: req.Op == "insert", template: template);
        int? lineNo = null;
        switch (req.Op)
        {
            case "insert":
                lineNo = gl.InsertJournalLine(b, req.Values, req.Key.Int("lineNo")).LineNo;
                break;
            case "update":
                lineNo = req.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）");
                gl.UpdateJournalLine(b, lineNo.Value, req.Values);
                break;
            case "delete":
                gl.DeleteJournalLine(batch, req.Key.Int("lineNo") ?? throw new ArgumentException("请指定行号（lineNo）"));
                break;
            default:
                throw new ArgumentException($"看不懂的操作：{req.Op}（insert / update / delete）");
        }
        var r = (Dictionary<string, object?>)UiData.JournalLinesOf(gl, template, batch);
        r["key"] = lineNo is { } n ? new Dictionary<string, object?> { ["lineNo"] = n } : null;
        return r;
    }

    /// Post the batch (params template, batch). Run inside DryRun for the preview, so preview and posting are one code path.
    static object Post(GlBook gl, RunReq req)
    {
        var (template, batch) = Where(req.Params);
        var b = gl.Batch(batch, template: template);
        if (b.Lines.FirstOrDefault(l => l.AccNo == "") is { } empty)
            throw new ArgumentException($"行 {empty.LineNo}（单据 {empty.DocNo}）没有账户编号：填上或删掉这一行");
        var n = b.Lines.Count;
        gl.M.NoSeriesWarnings.Clear();
        var reg = gl.PostJournal(batch);
        // BC shows "The No. Series ... is soon running out" as a message after taking the number.
        var warn = string.Concat(gl.M.NoSeriesWarnings.Distinct().Select(w => $" 注意：{w}。"));
        return new
        {
            message = $"已过账 {template}/{batch} 的 {n} 行：总账登记 {reg.No}，总账分录 {reg.From}–{reg.To}（{reg.To - reg.From + 1} 条）。日记账批已清空。{warn}",
            register = reg.No
        };
    }
}
