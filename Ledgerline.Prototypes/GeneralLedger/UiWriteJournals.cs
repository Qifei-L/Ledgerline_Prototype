using System.Text.Json.Nodes;
using Microsoft.Extensions.Primitives;

namespace Ledgerline.Prototypes.GeneralLedger;

// 日记账的桌面录入和过账 (docs/ui-skeleton.md §7): the write "journal-lines" (insert / update / delete one line of a batch, field by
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
        var reg = gl.PostJournal(batch);
        return new
        {
            message = $"已过账 {template}/{batch} 的 {n} 行：总账登记 {reg.No}，总账分录 {reg.From}–{reg.To}（{reg.To - reg.From + 1} 条）。日记账批已清空。",
            register = reg.No
        };
    }
}

public partial class GlBook
{
    /// A new line, BC style: posting date and (while that document is unbalanced) document no. from the line before, else the next
    /// number; the template's usual account type; on a payment / receipt / purchase / sales journal the previous line's balancing
    /// account. Then the given values, validated field by field. Inserted before `before` (a line no.), else at the end.
    public JournalLine InsertJournalLine(JournalBatch b, JsonObject? values, int? before = null)
    {
        var at = before is { } bn ? b.Lines.FindIndex(x => x.LineNo == bn) : -1;
        var prev = at > 0 ? b.Lines[at - 1] : at == 0 ? null : b.Lines.LastOrDefault();
        var l = new JournalLine
        {
            Date = prev?.Date ?? WorkDate,
            AccType = b.Template switch { "付款" or "采购" => JnlAccType.Vendor, "收款" or "销售" => JnlAccType.Customer, _ => JnlAccType.GL },
            DocType = b.Template switch { "付款" => "付款", "收款" => "付款", "采购" or "销售" => "发票", _ => "" },
        };
        if (prev != null && b.Template != JournalTemplate) (l.BalType, l.BalNo) = (prev.BalType, prev.BalNo);
        l.DocNo = prev != null && Unbalanced(b.Lines.Where(x => x.DocNo == prev.DocNo && x.Date == prev.Date)) != 0 ? prev.DocNo : NextJournalNo(b);
        SetJournalFields(l, values);
        l.LineNo = b.LastLineNo += 10000;
        if (at >= 0)
        {
            // BC numbers an inserted line between its neighbours; here the numbers only identify lines, the list keeps the order.
            b.Lines.Insert(at, l);
        }
        else b.Lines.Add(l);
        return l;
    }

    /// Change fields of one line. All given fields are checked on a copy first, so a refused value changes nothing.
    public void UpdateJournalLine(JournalBatch b, int lineNo, JsonObject? values)
    {
        var i = b.Lines.FindIndex(x => x.LineNo == lineNo);
        if (i < 0) throw new ArgumentException($"日记账批 {b.Name} 没有行 {lineNo}（可能已被删除，请刷新）");
        var l = Copy(b.Lines[i]);
        SetJournalFields(l, values);
        b.Lines[i] = l;
    }

    static JournalLine Copy(JournalLine x) => new()
    {
        LineNo = x.LineNo, Date = x.Date, DocType = x.DocType, DocNo = x.DocNo, ExtDocNo = x.ExtDocNo, AccType = x.AccType, AccNo = x.AccNo,
        Description = x.Description, Amount = x.Amount, BalType = x.BalType, BalNo = x.BalNo, Dept = x.Dept, Project = x.Project, ReasonCode = x.ReasonCode,
        GenPostingType = x.GenPostingType, VatBus = x.VatBus, VatProd = x.VatProd, Currency = x.Currency, AppliesToDocNo = x.AppliesToDocNo,
        AppliesToEntries = x.AppliesToEntries.ToList(), DueDate = x.DueDate
    };

    /// The page's field keys (journal-lines rows) → the line, in an order where the account type comes before the account and the
    /// account before what depends on it. Errors name the field.
    void SetJournalFields(JournalLine l, JsonObject? v)
    {
        if (v == null) return;
        string? S(string k) => v.Str(k) is { Length: > 0 } s ? s : null;
        void Field(string k, Action<string?> set)
        {
            if (!v.Has(k)) return;
            try { set(S(k)); }
            catch (UiFieldException) { throw; }
            catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
        }
        Field("postingDate", s => l.Date = v.Date("postingDate") ?? throw new ArgumentException("过账日期不能为空"));
        Field("documentType", s => { CvText.ParseDocType(s); l.DocType = s ?? ""; });
        Field("documentNo", s => l.DocNo = s ?? throw new ArgumentException("单据编号不能为空"));
        Field("externalDocumentNo", s => l.ExtDocNo = s);
        Field("accountType", s =>
        {
            var t = JnlAccTypeText.Parse(s);
            if (t != l.AccType) (l.AccType, l.AccNo, l.AppliesToDocNo) = (t, "", null);
        });
        Field("accountNo", s =>
        {
            var (no, name, cur) = JournalAccount(l.AccType, s);
            var oldName = l.AccNo == "" ? null : JournalAccount(l.AccType, l.AccNo).Name;
            l.AccNo = no;
            // BC: the description follows the account's name while nobody typed another one; a customer / vendor brings its currency.
            if (l.Description == "" || l.Description == oldName) l.Description = name;
            if (l.AccType is JnlAccType.Customer or JnlAccType.Vendor && !v.Has("currencyCode")) l.Currency = cur;
            if (l.AccType is not (JnlAccType.Customer or JnlAccType.Vendor)) l.AppliesToDocNo = null;
            if (l.AccType != JnlAccType.GL) (l.GenPostingType, l.VatBus, l.VatProd) = (null, null, null);
        });
        Field("description", s => l.Description = s ?? "");
        Field("currencyCode", s => { Cur(s ?? ""); l.Currency = s ?? ""; });
        Field("amount", s => l.Amount = v.Dec("amount") ?? 0);
        Field("balAccountType", s =>
        {
            var t = JnlAccTypeText.Parse(s);
            if (t != l.BalType) (l.BalType, l.BalNo) = (t, null);
        });
        Field("balAccountNo", s =>
        {
            if (s == null) { (l.BalType, l.BalNo) = (null, null); return; }
            l.BalType ??= JnlAccType.GL;
            l.BalNo = JournalAccount(l.BalType.Value, s).No;
        });
        Field("appliesToDocNo", s =>
        {
            if (s != null)
            {
                if (l.AccType is not (JnlAccType.Customer or JnlAccType.Vendor)) throw new ArgumentException("只有客户、供应商行能核销到单据");
                var side = l.AccType == JnlAccType.Customer ? CvSide.Customer : CvSide.Vendor;
                var c = M.Contacts.FirstOrDefault(x => x.Name == l.AccNo) ?? throw new ArgumentException("请先填账户编号");
                var open = CvOf(side).Where(e => e.ContactId == c.Id && e.DocNo == s && e.Open).ToList();
                if (open.Count == 0) throw new ArgumentException($"{c.Name} 没有未结清的单据 {s}");
                // BC (Applies-to Doc. No.): a line without an amount takes the entry's remaining amount, opposite sign, less the
                // payment discount still possible at the line's posting date, in the entry's currency.
                if (l.Amount == 0 && !(v.Has("amount") && v.Dec("amount") is { } given && given != 0))
                {
                    var cur = open[0].Currency;
                    if (open.Any(e => e.Currency != cur)) throw new ArgumentException($"{s} 的未结分录币种不同，请用「核销分录」");
                    l.Currency = cur;
                    l.Amount = -open.Sum(e => e.Remaining - (e.PmtDiscDate is { } pd && l.Date <= pd ? e.RemPmtDiscPossible : 0));
                }
            }
            l.AppliesToDocNo = s;
            l.AppliesToEntries = [];
        });
        Field("dueDate", s => l.DueDate = v.Date("dueDate"));
        Field("shortcutDim1", s => l.Dept = s);
        Field("shortcutDim2", s => l.Project = s);
        Field("reasonCode", s =>
        {
            if (s != null && M.ReasonCodes.All(x => x.Code != s)) throw new ArgumentException($"找不到原因代码：{s}");
            l.ReasonCode = s;
        });
        Field("genPostingType", s =>
        {
            var t = VatText.ParsePostingType(s);
            if (t != null && l.AccType != JnlAccType.GL) throw new ArgumentException("只有总账科目行能带一般过账类型");
            l.GenPostingType = t;
        });
        Field("vatBusPostingGroup", s => l.VatBus = s);
        Field("vatProdPostingGroup", s => l.VatProd = s);
        if (l.GenPostingType != null && l.VatBus != null && l.VatProd != null)
            try { M.VatRow(l.VatBus, l.VatProd); }
            catch (ArgumentException e) { throw new UiFieldException(v.Has("vatProdPostingGroup") ? "vatProdPostingGroup" : "vatBusPostingGroup", e.Message); }
        if (l.Currency != "" && l.GenPostingType != null)
            throw new UiFieldException(v.Has("currencyCode") ? "currencyCode" : "genPostingType", "外币行不能带过账类型和增值税组（只在本位币日记账里拆增值税）");
    }

    /// An account typed or picked on a journal line → what the line keeps (customers / vendors by name, as the book does), its
    /// name and (customer / vendor) currency. Accepts the number shown on the page (vendor no. V0001) or the name.
    public (string No, string Name, string Currency) JournalAccount(JnlAccType t, string? s)
    {
        if (s == null) return ("", "", "");
        switch (t)
        {
            case JnlAccType.GL:
                var a = M.Accounts.FirstOrDefault(x => x.Code == s) ?? throw new ArgumentException($"找不到总账科目：{s}");
                if (InfoOf(a.Id).Type != AccType.Posting) throw new ArgumentException($"{s} {a.Name} 不是过账科目");
                return (a.Code, a.Name, "");
            case JnlAccType.Customer:
            case JnlAccType.Vendor:
                var cust = t == JnlAccType.Customer;
                var c = M.Contacts.FirstOrDefault(x => (cust ? x.IsCustomer : x.IsVendor) && ((cust ? x.Cust.No : x.Vend.No) == s || x.Name == s))
                    ?? throw new ArgumentException($"找不到{(cust ? "客户" : "供应商")}：{s}");
                return (c.Name, c.Name, c.Currency ?? "");
            default:
                var bank = M.BankAccounts.FirstOrDefault(x => x.Code == s) ?? throw new ArgumentException($"找不到银行账户：{s}");
                return (bank.Code, bank.Name, bank.Currency);
        }
    }
}

public static partial class UiData
{
    static IQueryCollection Query(params (string Key, string? Value)[] kv) =>
        new QueryCollection(kv.Where(x => x.Value != null).ToDictionary(x => x.Key, x => new StringValues(x.Value)));

    /// The lines of a batch as the journal pages read them (journal-batch-lines, plus the general journal's extra fields).
    // Through the registered source, so wrappers (UiWht.cs: 预扣税额 / 实付金额) answer writes too.
    public static object JournalLinesOf(GlBook gl, string template, string batch) => Sources["journal-lines"](gl, Query(("template", template), ("batch", batch)));

    /// journal-lines?template=&batch=: journal-batch-lines plus 一般过账类型 and the line's fields the desktop edits as the book keeps them.
    static object JournalLines(GlBook gl, IQueryCollection q)
    {
        var r = (Row)JournalBatchLines(gl, q);
        var template = Str(q, "template")!;
        var b = Str(q, "batch") is { } name ? gl.Batches.FirstOrDefault(x => x.Name == name && x.Template == template) : gl.Batches.FirstOrDefault(x => x.Template == template);
        var byNo = (b?.Lines ?? []).ToDictionary(l => l.LineNo);
        foreach (var row in (List<Row>)r["rows"]!)
            if (row["lineNo"] is int n && byNo.TryGetValue(n, out var l))
                row["genPostingType"] = l.GenPostingType?.Text();
        return r;
    }

    /// general-journal-batches: the batches of the template 一般 (the batch filter's options).
    static object GeneralJournalBatches(GlBook gl, IQueryCollection q) => BatchesOf(gl, q, GlBook.JournalTemplate);

    /// journal-accounts?type=总账科目|客户|供应商|银行账户: what a journal line's account no. can be (posting G/L accounts only).
    static object JournalAccounts(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<Row> rows = JnlAccTypeText.Parse(Str(q, "type")) switch
        {
            JnlAccType.GL => m.Accounts.Where(a => gl.InfoOf(a.Id).Type == AccType.Posting).Select(a => R(("no", a.Code), ("name", a.Name))),
            JnlAccType.Customer => m.Contacts.Where(c => c.IsCustomer).Select(c => R(("no", c.Cust.No), ("name", c.Name))),
            JnlAccType.Vendor => m.Contacts.Where(c => c.IsVendor).Select(c => R(("no", c.Vend.No), ("name", c.Name))),
            _ => m.BankAccounts.Select(x => R(("no", x.Code), ("name", $"{x.Name}{(x.Currency == "" ? "" : $"（{x.Currency}）")}")))
        };
        return List(rows, q, ["no", "name"]);
    }

    /// journal-apply-docs?accountType=&accountNo=: the open entries of a journal line's customer / vendor (核销单据编号's options).
    static object JournalApplyDocs(GlBook gl, IQueryCollection q)
    {
        var t = JnlAccTypeText.Parse(Str(q, "accountType"));
        if (t is not (JnlAccType.Customer or JnlAccType.Vendor) || Str(q, "accountNo") is not { } no) return List([], q, ["documentNo"]);
        var cust = t == JnlAccType.Customer;
        var c = gl.M.Contacts.FirstOrDefault(x => (cust ? x.IsCustomer : x.IsVendor) && ((cust ? x.Cust.No : x.Vend.No) == no || x.Name == no));
        if (c == null) return List([], q, ["documentNo"]);
        var rows = gl.CvOf(cust ? CvSide.Customer : CvSide.Vendor).Where(e => e.ContactId == c.Id && e.Open)
            .Select(e => R(("documentNo", e.DocNo), ("label", $"{e.DocType.Text()} {D(e.Date)} 剩余 {e.Remaining:N2} {(e.Currency == "" ? "" : e.Currency)}".TrimEnd())));
        return List(rows, q, ["documentNo", "label"]);
    }
}
