using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 收款日记账 (Cash Receipt Journal, BC page 255) and 核销客户分录 (Apply Customer Entries, BC page 232) on the desktop.
// The journal is the general journal machinery (GlJournal.cs, UiWriteJournals.cs) with the template 收款, as the payment journal is
// with 付款: customer lines with 核销单据编号 (Applies-to Doc. No.) or 核销分录 (Apply Entries → Applies-to ID), the bank as the
// balancing account, payment discounts and realized FX gains / losses written by the application at posting (CvLedger.cs ApplySet).
// Document type: BC's Payment, stored 付款 like every other journal; the page shows it as 收款 (BC zh-CN: 收款 on receipts).
//
//   data cash-receipt-journal-batches
//   data cash-receipt-lines?batch=                 journal-lines of 收款 + isCustomerLine; documentType 付款 shown as 收款
//   write cash-receipt-lines   as journal-lines (key lineNo, params batch, bank); 收款 → 付款; a new line takes the
//                              page's 对方账户（银行） (BC: the batch's Bal. Account No.) when one is chosen
//   data customer-apply-entries?entry=  | ?template=&batch=&lineNo=
//   write customer-apply-entry  key { entryNo }, values { amountToApply }
//   run customer-apply-set-id   { entryNo, entry | template, batch, lineNo, user }
//   run customer-post-application { entry, user, postingDate? }   (preview supported)

public partial class GlBook
{
    public const string CashReceiptTemplate = "收款";

    /// Where an Apply Customer Entries page applies from: a customer ledger entry, or an unposted cash receipt journal line.
    /// (ApplyFrom.Vendor holds the customer here.)
    public ApplyFrom CustApplyContext(JsonObject? p)
    {
        if (p.Int("entry") is int no && no != 0)
        {
            var e = Cv(CvSide.Customer, no);
            return new(e, null, null, ApplId(p.Str("user")), M.ContactById(e.ContactId)!, e.Currency, e.Date);
        }
        var template = p.Str("template") is { Length: > 0 } t ? t : CashReceiptTemplate;
        var name = p.Str("batch");
        var b = Batches.FirstOrDefault(x => x.Template == template && (string.IsNullOrEmpty(name) || x.Name == name))
            ?? throw new UiFieldException("batch", $"模板 {template} 没有日记账批：{name}");
        var lineNo = p.Int("lineNo") ?? throw new UiFieldException("lineNo", "请从日记账的一行打开「核销分录」");
        var l = b.Lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new UiFieldException("lineNo", $"日记账批 {b.Name} 没有第 {lineNo} 行");
        if (l.AccType != JnlAccType.Customer) throw new UiFieldException("accountType", "这一行的账户类型不是客户：核销客户分录要先选客户");
        var c = M.Contacts.FirstOrDefault(x => x.Name == l.AccNo && x.IsCustomer) ?? throw new UiFieldException("accountNo", $"找不到客户：{l.AccNo}");
        if (string.IsNullOrEmpty(l.DocNo)) throw new UiFieldException("documentNo", "这一行还没有单据编号（核销 ID 用它）");
        return new(null, b, l, l.DocNo, c, l.Currency, l.Date);
    }

    /// Open entries of the customer in the applying currency (or one 销售和应收设置 · 币种间核销 allows), not the applying entry.
    public List<CvEntry> CustApplyCandidates(ApplyFrom a) => CvOf(CvSide.Customer)
        .Where(e => e.ContactId == a.Vendor.Id && e.Open && CanApplyBetween(CvSide.Customer, a.Currency, e.Currency) && e != a.Entry).OrderBy(e => e.No).ToList();

    /// A marked entry's payment discount still possible on the applying date (whole remaining applied, same currency); entry sign.
    public static decimal DiscOf(ApplyFrom a, CvEntry e) =>
        e.AmountToApply == 0 && e.PmtDiscDate is { } dd && a.Date <= dd && e.Currency == a.Currency ? e.RemPmtDiscPossible : 0;

    /// What the marked entries call for on the journal line, in the line's currency: what they apply less the discount (BC fills an
    /// empty line's amount with this, opposite sign).
    decimal CustDue(ApplyFrom a) => CustApplyCandidates(a).Where(e => Marked(a, e)).Sum(e => Exchange(ToApply(e), e.Currency, a.Currency, a.Date) - DiscOf(a, e));

    public void CustToggleAppliesToId(ApplyFrom a, CvEntry e)
    {
        if (!CustApplyCandidates(a).Contains(e)) throw new UiFieldException("entryNo", $"分录 #{e.No} 不能核销到这里（要同一客户、未结清，币种相同或销售和应收设置的币种间核销允许）");
        CustSetMark(a, e, !Marked(a, e), 0);
    }

    public void CustSetAmountToApply(ApplyFrom a, CvEntry e, decimal amount)
    {
        if (!CustApplyCandidates(a).Contains(e)) throw new UiFieldException("entryNo", $"分录 #{e.No} 不能核销到这里（要同一客户、未结清，币种相同或销售和应收设置的币种间核销允许）");
        amount = Math.Abs(amount);
        if (amount > Math.Abs(e.Remaining))
            throw new UiFieldException("amountToApply", $"核销金额 {amount:N2} 不能大于分录 #{e.No} 的剩余金额 {Math.Abs(e.Remaining):N2}（BC：Amount to Apply must not be larger than Remaining Amount）");
        CustSetMark(a, e, amount != 0, Math.Sign(e.Remaining) * amount);
    }

    void CustSetMark(ApplyFrom a, CvEntry e, bool on, decimal amount)
    {
        if (on && e.AppliesToId is { Length: > 0 } other && other != a.Id && (a.Line != null || Batches.Any(b => b.Lines.Any(l => l.DocNo == other && l.AppliesToEntries.Contains(e.No)))))
            throw new UiFieldException("entryNo", $"分录 #{e.No} 已被核销 ID {other} 选中（日记账行或别的用户），先在那里取消");
        var before = a.Line != null ? CustDue(a) : 0;
        e.AppliesToId = on ? a.Id : null;
        e.AmountToApply = on && amount != e.Remaining ? amount : 0;
        if (a.Line is { } l)
        {
            l.AppliesToEntries.Remove(e.No);
            if (on) { l.AppliesToEntries.Add(e.No); l.AppliesToEntries.Sort(); l.AppliesToDocNo = null; }
            // BC fills an empty line's amount with what is applied less the payment discount; it follows the marks until another amount is typed.
            if (l.Amount == -before) l.Amount = -CustDue(a);
        }
    }

    /// 过账核销 from Apply Customer Entries opened on a customer ledger entry: the entry against the marked ones; marks cleared.
    public int CustPostApplyWorksheet(ApplyFrom a, DateTime? date) => Atomic(() =>
    {
        var applying = a.Entry ?? throw new ArgumentException("从日记账行打开的「核销分录」在日记账过账时核销（BC 也是）");
        var marked = CustApplyCandidates(a).Where(e => Marked(a, e)).ToList();
        if (marked.Count == 0) throw new ArgumentException("没有选中要核销的分录：先在分录上「设置核销 ID」或填核销金额（BC：No entries have been marked with an Applies-to ID）");
        var app = PostApplication(new ApplyReq("customer", applying.No,
            marked.Select(e => new ApplyEntryReq(e.No, e.AmountToApply == 0 ? null : Math.Abs(e.AmountToApply))).ToList(), date));
        foreach (var e in marked.Append(applying).Where(e => e.AppliesToId != null || e.AmountToApply != 0))
        {
            Touch(e);
            e.AppliesToId = null; e.AmountToApply = 0;
        }
        return app;
    });
}

public static partial class UiData
{
    public static void RegisterCashReceipts()
    {
        Sources["cash-receipt-journal-batches"] = (gl, q) => BatchesOf(gl, q, GlBook.CashReceiptTemplate);
        Sources["cash-receipt-lines"] = (gl, q) => CashReceiptLines(gl, Str(q, "batch") ?? gl.Batches.FirstOrDefault(b => b.Template == GlBook.CashReceiptTemplate)?.Name);
        Sources["customer-apply-entries"] = (gl, q) => CustApplyOut(gl, gl.CustApplyContext(QueryJson(q)));
    }

    /// 付款 is BC's Payment; on a cash receipt it reads 收款.
    public static string ReceiptDocTypeOut(string? t) => t == "付款" ? "收款" : t ?? "";
    public static string? ReceiptDocTypeIn(string? t) => t == "收款" ? "付款" : t;

    public static Row CashReceiptLines(GlBook gl, string? batch)
    {
        var r = batch == null ? R(("total", 0), ("rows", new List<Row>()), ("totals", new Row()), ("record", R(("template", GlBook.CashReceiptTemplate), ("lineCount", 0))))
            : (Row)JournalLines(gl, Query(("template", GlBook.CashReceiptTemplate), ("batch", batch)));
        return DecorateReceipts(gl, r);
    }

    /// The journal rows as the cash receipt journal shows them: 收款, and which lines can open Apply Customer Entries.
    public static Row DecorateReceipts(GlBook gl, Row r)
    {
        foreach (var row in (List<Row>)r["rows"]!)
        {
            row["documentType"] = ReceiptDocTypeOut(row.GetValueOrDefault("documentType") as string);
            row["isCustomerLine"] = row.GetValueOrDefault("accountType") as string == JnlAccType.Customer.Text() && row.GetValueOrDefault("accountName") != null
                && !string.IsNullOrEmpty(row.GetValueOrDefault("documentNo") as string);
        }
        return r;
    }

    /// Apply Customer Entries: like Apply Vendor Entries (VendorApply.cs ApplyOut), with the customer's sign: an invoice positive
    /// (the customer owes us), a payment negative; 核销金额 typed positive.
    public static Row CustApplyOut(GlBook gl, GlBook.ApplyFrom a)
    {
        var cands = gl.CustApplyCandidates(a);
        var rows = cands.Select(e => R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", e.DocType == CvDocType.Payment ? "收款" : e.DocType.Text()),
            ("documentNo", e.DocNo), ("externalDocNo", e.ExtDocNo), ("description", e.Description), ("currency", e.Currency), ("amount", e.Amount),
            ("remaining", e.Remaining), ("remainingLcy", e.RemainingLcy), ("dueDate", e.DocType == CvDocType.Payment ? "" : D(e.DueDate)),
            ("pmtDiscDate", D(e.PmtDiscDate)), ("remPmtDisc", e.PmtDiscDate >= a.Date ? e.RemPmtDiscPossible : 0m),
            ("appliesToId", e.AppliesToId), ("marked", GlBook.Marked(a, e)),
            ("amountToApply", GlBook.Marked(a, e) ? Math.Abs(GlBook.ToApply(e)) : 0m))).ToList();
        var r = List(rows, new QueryCollection(), ["documentNo", "description", "externalDocNo"], "amountToApply");
        var marked = cands.Where(e => GlBook.Marked(a, e)).ToList();
        var available = a.Entry?.Remaining ?? a.Line?.Amount ?? 0;
        var applied = marked.Sum(e => gl.Exchange(GlBook.ToApply(e), e.Currency, a.Currency, a.Date));
        var disc = marked.Sum(e => GlBook.DiscOf(a, e));
        var sgn = available != 0 ? Math.Sign(available) : applied != 0 ? -Math.Sign(applied) : 1;
        r["record"] = R(("entry", a.Entry?.No), ("template", a.Batch?.Template), ("batch", a.Batch?.Name), ("lineNo", a.Line?.LineNo),
            ("isLedger", a.Entry != null), ("isJournal", a.Line != null), ("canPost", a.Entry is { Open: true } && marked.Count > 0),
            ("applyingDoc", a.Entry is { } x ? $"#{x.No} {(x.DocType == CvDocType.Payment ? "收款" : x.DocType.Text())} {x.DocNo}（{D(x.Date)}）"
                : $"日记账 {a.Batch!.Name} 第 {a.Line!.LineNo} 行 {ReceiptDocTypeOut(a.Line.DocType)} {a.Line.DocNo}（{D(a.Line.Date)}）"),
            ("customerNo", a.Vendor.Cust.No), ("customerName", a.Vendor.Name), ("applnCurrency", a.Currency == "" ? "本位币" : a.Currency),
            ("appliesToIdValue", a.Id),
            ("availableAmount", available * sgn), ("appliedAmount", -applied * sgn), ("pmtDiscAmount", -disc * sgn),
            ("balance", available * sgn + applied * sgn - disc * sgn),
            ("markedCount", marked.Count));
        return r;
    }
}

public static class UiWriteCashReceipts
{
    public static void Register()
    {
        UiData.RegisterCashReceipts();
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
        var res = UiWrite.Writes["journal-lines"](gl, req with { Params = p, Values = values });
        var row = new UiData.Row();
        foreach (var (k, v) in (Dictionary<string, object?>)res) row[k] = v;
        return UiData.DecorateReceipts(gl, row);
    }
}
