using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 核销供应商分录 (Apply Vendor Entries, BC page 233) and what goes with it on the desktop (docs/ui-skeleton.md §6):
// - from a vendor ledger entry (the applying entry): mark open entries of the same vendor and currency with 核销 ID (Applies-to ID,
//   BC: the user ID), set 核销金额 (Amount to Apply), then 过账核销 (Post Application) — GlBook.PostApplication;
// - from a payment journal line: the same page marks entries for the line (核销 ID = the line's document no., kept on the line as
//   AppliesToEntries); the journal applies them, each by its 核销金额, when it posts (GlJournal.cs);
// - 撤销核销 (Unapply Entries) of an entry's latest application or of one application (from a detailed entry) — GlBook.Unapply;
// - 冲销交易 (Reverse Transaction) of a journal-posted entry — GlBook.ReverseEntries (documents are corrected with credit memos);
// - 已核销分录 (Applied Vendor Entries): the entries an entry was applied with.
// 核销 ID and 核销金额 are working fields on the vendor ledger entry, as in BC; posting the application clears them.
//
//   data vendor-apply-entries?entry=      | ?template=&batch=&lineNo=    the worksheet: open entries + footer record
//   data vendor-applied-entries?entry=
//   write vendor-apply-entry   key { entryNo }, values { amountToApply }, params as the source's
//   run vendor-apply-set-id    { entryNo, entry | template, batch, lineNo, user }   (BC: Set Applies-to ID, toggles)
//   run vendor-post-application { entry, user, postingDate? }                    (preview supported)
//   run vendor-unapply         { entryNo, application? , postingDate? }          (preview supported)
//   run vendor-reverse-transaction { entryNo }                                    (preview supported)

public partial class GlBook
{
    /// The 核销 ID a ledger-entry application uses (BC: USERID); without a desktop user one shared ID.
    public static string ApplId(string? user) => string.IsNullOrWhiteSpace(user) ? "DEFAULT" : user.Trim().ToUpperInvariant();

    /// Where an Apply Vendor Entries page applies from: a vendor ledger entry, or an unposted payment journal line.
    public record ApplyFrom(CvEntry? Entry, JournalBatch? Batch, JournalLine? Line, string Id, Contact Vendor, string Currency, DateTime Date, PurchDraft? Draft = null);

    public ApplyFrom ApplyContext(JsonObject? p)
    {
        // An unposted credit memo / return order (BC: Apply Entries on the purchase document): 核销 ID = the document no.; the entries
        // marked with it are applied when the document posts (PurchTracking.cs).
        if (p.Str("doc") is { Length: > 0 } docNo)
        {
            var d = Draft(docNo);
            if (d.Type is not (PurchDocType.CreditMemo or PurchDocType.ReturnOrder)) throw new UiFieldException("doc", "只有采购贷项通知单和退货订单能在这里核销分录");
            if (d.AppliesToDocNo != "") throw new UiFieldException("appliesToDocNo", $"{d.No} 已经填了核销到单据编号 {d.AppliesToDocNo}：先清空它再用核销 ID（BC 两者只能用一个）");
            var v = PayToOf(d);
            return new(null, null, null, d.No, v, d.Currency, d.PostingDate, d);
        }
        if (p.Int("entry") is int no && no != 0)
        {
            var e = Cv(CvSide.Vendor, no);
            return new(e, null, null, ApplId(p.Str("user")), M.ContactById(e.ContactId)!, e.Currency, e.Date);
        }
        var template = p.Str("template") ?? "付款";
        var name = p.Str("batch");
        var b = Batches.FirstOrDefault(x => x.Template == template && (name == null || x.Name == name))
            ?? throw new UiFieldException("batch", $"模板 {template} 没有日记账批：{name}");
        var lineNo = p.Int("lineNo") ?? throw new UiFieldException("lineNo", "请从日记账的一行打开「核销分录」");
        var l = b.Lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new UiFieldException("lineNo", $"日记账批 {b.Name} 没有第 {lineNo} 行");
        if (l.AccType != JnlAccType.Vendor) throw new UiFieldException("accountType", "这一行的账户类型不是供应商：核销供应商分录要先选供应商");
        var c = M.Contacts.FirstOrDefault(x => x.Name == l.AccNo && x.IsVendor) ?? throw new UiFieldException("accountNo", $"找不到供应商：{l.AccNo}");
        if (string.IsNullOrEmpty(l.DocNo)) throw new UiFieldException("documentNo", "这一行还没有单据编号（核销 ID 用它）");
        return new(null, b, l, l.DocNo, c, l.Currency, l.Date);
    }

    /// The entries the page can apply: open entries of the vendor in the applying currency, or in any currency 采购和应付设置 ·
    /// 币种间核销 allows (not the applying entry itself).
    public List<CvEntry> ApplyCandidates(ApplyFrom a) => CvOf(CvSide.Vendor)
        .Where(e => e.ContactId == a.Vendor.Id && e.Open && CanApplyBetween(CvSide.Vendor, a.Currency, e.Currency) && e != a.Entry).OrderBy(e => e.No).ToList();

    /// Is the entry marked for this application (ledger: 核销 ID = the user's; journal: on the line's list)?
    public static bool Marked(ApplyFrom a, CvEntry e) => a.Line != null ? a.Line.AppliesToEntries.Contains(e.No) : e.AppliesToId == a.Id;

    /// 核销金额 of a marked entry, with the entry's sign (0 stored = its remaining amount).
    public static decimal ToApply(CvEntry e) => e.AmountToApply != 0 ? e.AmountToApply : e.Remaining;

    /// What the marked entries apply, with the applying side's sign turned around: the journal line's amount it calls for.
    decimal AppliedSum(ApplyFrom a) => ApplyCandidates(a).Where(e => Marked(a, e)).Sum(e => Exchange(ToApply(e), e.Currency, a.Currency, a.Date));

    /// BC's Set Applies-to ID: mark the entry (核销金额 = its remaining amount) or, when it is marked, unmark it.
    public void ToggleAppliesToId(ApplyFrom a, CvEntry e)
    {
        if (!ApplyCandidates(a).Contains(e)) throw new UiFieldException("entryNo", $"分录 #{e.No} 不能核销到这里（要同一供应商、未结清，币种相同或采购和应付设置的币种间核销允许）");
        SetMark(a, e, !Marked(a, e), 0);
    }

    /// 核销金额 typed on an entry: marks it (0 unmarks it), as BC's page does. amount is positive, at most the remaining amount.
    public void SetAmountToApply(ApplyFrom a, CvEntry e, decimal amount)
    {
        if (!ApplyCandidates(a).Contains(e)) throw new UiFieldException("entryNo", $"分录 #{e.No} 不能核销到这里（要同一供应商、未结清，币种相同或采购和应付设置的币种间核销允许）");
        amount = Math.Abs(amount);
        if (amount > Math.Abs(e.Remaining))
            throw new UiFieldException("amountToApply", $"核销金额 {amount:N2} 不能大于分录 #{e.No} 的剩余金额 {Math.Abs(e.Remaining):N2}（BC：Amount to Apply must not be larger than Remaining Amount）");
        SetMark(a, e, amount != 0, Math.Sign(e.Remaining) * amount);
    }

    void SetMark(ApplyFrom a, CvEntry e, bool on, decimal amount)
    {
        if (on && e.AppliesToId is { Length: > 0 } other && other != a.Id && (a.Line != null || Batches.Any(b => b.Lines.Any(l => l.DocNo == other && l.AppliesToEntries.Contains(e.No)))))
            throw new UiFieldException("entryNo", $"分录 #{e.No} 已被核销 ID {other} 选中（日记账行或别的用户），先在那里取消");
        var before = a.Line != null ? AppliedSum(a) : 0;
        e.AppliesToId = on ? a.Id : null;
        e.AmountToApply = on && amount != e.Remaining ? amount : 0;
        if (a.Line is { } l)
        {
            l.AppliesToEntries.Remove(e.No);
            if (on) { l.AppliesToEntries.Add(e.No); l.AppliesToEntries.Sort(); l.AppliesToDocNo = null; }
            // BC fills an empty line's amount with what is applied; the line follows the marks until another amount is typed.
            if (l.Amount == -before) l.Amount = -AppliedSum(a);
        }
    }

    /// 过账核销 (Post Application) from the Apply Vendor Entries page: the applying entry against the entries marked with the user's
    /// 核销 ID, each by its 核销金额; on the latest posting date of them (BC's default). The marks are cleared.
    public int PostApplyWorksheet(ApplyFrom a, DateTime? date) => Atomic(() =>
    {
        var applying = a.Entry ?? throw new ArgumentException("从日记账行打开的「核销分录」在日记账过账时核销（BC 也是）");
        var marked = ApplyCandidates(a).Where(e => Marked(a, e)).ToList();
        if (marked.Count == 0) throw new ArgumentException("没有选中要核销的分录：先在分录上「设置核销 ID」或填核销金额（BC：No entries have been marked with an Applies-to ID）");
        var req = new ApplyReq("vendor", applying.No,
            marked.Select(e => new ApplyEntryReq(e.No, e.AmountToApply == 0 ? null : Math.Abs(e.AmountToApply))).ToList(), date);
        var app = PostApplication(req);
        foreach (var e in marked.Append(applying).Where(e => e.AppliesToId != null || e.AmountToApply != 0))
        {
            Touch(e);
            e.AppliesToId = null; e.AmountToApply = 0;
        }
        return app;
    });

    /// 冲销交易 (Reverse Transaction) from a vendor ledger entry: every G/L, vendor, bank and VAT entry of its transaction, on the
    /// original dates. Only journal postings; an entry posted from a purchase document is corrected with a credit memo (BC refuses).
    public GlRegister ReverseVendorEntry(int entryNo)
    {
        var e = Cv(CvSide.Vendor, entryNo);
        if (e.Reversed) throw new ArgumentException($"供应商分类账分录 #{e.No} 已冲销");
        if (e.ReversalOfNo != 0) throw new ArgumentException($"供应商分类账分录 #{e.No} 本身是冲销分录，不能再冲");
        var doc = e.DocId == 0 ? null : Doc(e.DocId);
        if (doc == null || doc.Kind != GlKind.Journal)
            throw new ArgumentException($"供应商分类账分录 #{e.No}（{e.DocNo}）是从{(doc == null ? "单据" : doc.Kind.Text())}过账的，不能冲销交易：采购发票请开贷项通知单更正（BC：You cannot reverse ... because the entry was posted from a document; use Correct or Create Corrective Credit Memo）");
        var es = Entries.Where(x => x.TransactionNo == e.TransactionNo).ToList();
        return ReverseEntries(es, $"冲销交易 #{e.TransactionNo}（供应商分录 #{e.No} {e.DocNo}）", CorrectionDefault, null);
    }
}

public static partial class UiData
{
    public static void RegisterVendorApply()
    {
        Sources["vendor-apply-entries"] = (gl, q) => ApplyOut(gl, gl.ApplyContext(QueryJson(q)));
        Sources["vendor-applied-entries"] = VendorAppliedEntries;
    }

    static JsonObject QueryJson(IQueryCollection q)
    {
        var o = new JsonObject();
        foreach (var (k, v) in q) if (!string.IsNullOrWhiteSpace(v)) o[k] = v.ToString();
        return o;
    }

    /// The worksheet: one row per open entry of the vendor in the applying currency; the record (the footer) is the applying side
    /// and BC's totals: 核销金额 (Applied Amount), 可用金额 (Available Amount), 付款折扣金额, 余额 (Balance = available − applied +
    /// discount; 0 = the applying amount is used up exactly), on the applying side's sign. The rows' amounts are "we owe" positive
    /// (an invoice positive, a payment negative), as on the vendor ledger entries page; 核销金额 is typed positive.
    public static Row ApplyOut(GlBook gl, GlBook.ApplyFrom a)
    {
        var m = gl.M;
        var cands = gl.ApplyCandidates(a);
        var rows = cands.Select(e => R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", e.DocType.Text()), ("documentNo", e.DocNo),
            ("externalDocNo", e.ExtDocNo), ("description", e.Description), ("currency", e.Currency), ("amount", -e.Amount), ("remaining", -e.Remaining),
            ("remainingLcy", -e.RemainingLcy), ("dueDate", e.DocType == CvDocType.Payment ? "" : D(e.DueDate)),
            ("pmtDiscDate", D(e.PmtDiscDate)), ("remPmtDisc", e.PmtDiscDate >= a.Date ? -e.RemPmtDiscPossible : 0m), ("onHold", e.OnHold),
            ("appliesToId", e.AppliesToId), ("marked", GlBook.Marked(a, e)),
            ("amountToApply", GlBook.Marked(a, e) ? Math.Abs(GlBook.ToApply(e)) : 0m))).ToList();
        var r = List(rows, new QueryCollection(), ["documentNo", "description", "externalDocNo"], "amountToApply");
        var marked = cands.Where(e => GlBook.Marked(a, e)).ToList();
        // Applying side, BC's sign: a payment positive.
        // A credit memo's entry will be positive (we owe less): its amount incl. VAT.
        var available = a.Entry?.Remaining ?? a.Line?.Amount ?? (a.Draft != null ? DraftAmountInclVat(gl, a.Draft) : 0);
        // Entries in another currency count in the applying currency at the application date's rates (BC: Appln. Currency).
        var applied = marked.Sum(e => gl.Exchange(GlBook.ToApply(e), e.Currency, a.Currency, a.Date));
        // A payment discount counts when the whole remaining amount is applied by the discount date (as posting will do; same currency only).
        var disc = marked.Where(e => e.AmountToApply == 0 && e.PmtDiscDate >= a.Date && e.Currency == a.Currency).Sum(e => e.RemPmtDiscPossible);
        // Footer amounts on the applying side's sign (BC shows them so): 可用 positive, what the marked entries take positive.
        var sgn = available != 0 ? Math.Sign(available) : applied != 0 ? -Math.Sign(applied) : 1;
        r["record"] = R(("entry", a.Entry?.No), ("template", a.Batch?.Template), ("batch", a.Batch?.Name), ("lineNo", a.Line?.LineNo),
            ("isLedger", a.Entry != null), ("isJournal", a.Line != null), ("canPost", a.Entry is { Open: true } && marked.Count > 0),
            ("applyingDoc", a.Entry is { } x ? $"#{x.No} {x.DocType.Text()} {x.DocNo}（{D(x.Date)}）" : a.Draft is { } dr ? $"{dr.Type.Text()} {dr.No}（未过账，过账时核销）" : $"日记账 {a.Batch!.Name} 第 {a.Line!.LineNo} 行 {a.Line.DocType} {a.Line.DocNo}（{D(a.Line.Date)}）"),
            ("doc", a.Draft?.No), ("isDoc", a.Draft != null), ("docPage", a.Draft?.Type.Page()),
            ("vendorNo", a.Vendor.Vend.No), ("vendorName", a.Vendor.Name), ("applnCurrency", a.Currency == "" ? "本位币" : a.Currency),
            ("appliesToIdValue", a.Id),
            ("availableAmount", available * sgn), ("appliedAmount", -applied * sgn), ("pmtDiscAmount", -disc * sgn),
            ("balance", available * sgn + applied * sgn - disc * sgn),
            ("markedCount", marked.Count));
        return r;
    }

    /// 已核销分录 (Applied Vendor Entries): the entries the given entry was applied with (applications not unapplied), with the amount
    /// applied between them (positive) and the date.
    static object VendorAppliedEntries(GlBook gl, IQueryCollection q)
    {
        var no = int.TryParse(Str(q, "entry"), out var n) ? n : throw new ArgumentException("请指定供应商分类账分录号（entry）");
        var e = gl.Cv(CvSide.Vendor, no);
        var docs = DocsById(gl);
        var rows = gl.DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied && x.AppliedEntryNo != 0)
            .GroupBy(x => x.AppliedEntryNo).Select(g =>
            {
                var o = gl.Cv(CvSide.Vendor, g.Key);
                return R(("entryNo", o.No), ("postingDate", D(o.Date)), ("documentType", o.DocType.Text()), ("documentNo", o.DocNo),
                    ("docPage", DocPage(docs.GetValueOrDefault(o.DocId))), ("externalDocNo", o.ExtDocNo), ("description", o.Description),
                    ("currency", o.Currency), ("amount", -o.Amount), ("remaining", -o.Remaining), ("appliedAmount", Math.Abs(g.Sum(x => x.Amount))),
                    ("appliedAmountLcy", Math.Abs(g.Sum(x => x.AmountLcy))), ("applicationDate", D(g.Max(x => x.Date))),
                    ("applicationNo", string.Join("、", g.Select(x => x.ApplicationNo).Distinct())), ("open", o.Open ? "未结清" : "已结清"),
                    ("vendorNo", gl.M.ContactById(o.ContactId)?.Vend.No));
            }).ToList();
        var r = List(rows, q, ["documentNo", "description", "externalDocNo"], "appliedAmount", "appliedAmountLcy");
        r["record"] = R(("entry", e.No), ("entryText", $"#{e.No} {e.DocType.Text()} {e.DocNo}"), ("amount", -e.Amount), ("remaining", -e.Remaining));
        return r;
    }
}

public static class UiWriteVendorApply
{
    public static void Register()
    {
        UiData.RegisterVendorApply();
        // 付款供应商编号 (Pay-to Vendor No.) on the vendor card: new purchase documents of this vendor are paid to and posted to that
        // vendor (PurchaseDocs.cs). A vendor no. or name; blank = itself. It must exist and cannot be the vendor itself.
        UiWriteVendorCard.Fields["payToVendorNo"] = (gl, c, values) =>
        {
            var s = values.Str("payToVendorNo") ?? "";
            var to = s == "" ? null : gl.M.Contacts.FirstOrDefault(x => x.IsVendor && (x.Vend.No == s || x.Name == s))
                ?? throw new UiFieldException("payToVendorNo", $"找不到供应商：{s}");
            if (to != null && to.Id == c.Id) throw new UiFieldException("payToVendorNo", $"付款供应商不能是供应商 {c.Vend.No} 自己（不填就是付给自己）");
            PartyCardOps.SetCard(gl, c, new PartyCardReq(Vendor: new PartySideReq(BillPayToNo: to?.Vend.No ?? "")));
        };
        UiWrite.Writes["vendor-apply-entry"] = (gl, r) =>
        {
            if (r.Op != "update") throw new UiFieldException("op", "核销分录页只能修改核销金额");
            var a = gl.ApplyContext(r.Params);
            var e = gl.Cv(CvSide.Vendor, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请指定分录号（entryNo）"));
            foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
                switch (k)
                {
                    case "amountToApply": gl.SetAmountToApply(a, e, r.Values.Dec(k) ?? 0); break;
                    default: throw new UiFieldException(k, $"核销分录页上只能改核销金额（{k} 不能改）");
                }
            return UiData.ApplyOut(gl, gl.ApplyContext(r.Params));
        };
        UiWrite.Runs["vendor-apply-set-id"] = (gl, r) =>
        {
            var a = gl.ApplyContext(r.Params);
            var e = gl.Cv(CvSide.Vendor, r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行"));
            gl.ToggleAppliesToId(a, e);
            var on = GlBook.Marked(a, e);
            return new { message = on ? $"分录 #{e.No} {e.DocNo} 已设置核销 ID {a.Id}，核销金额 {Math.Abs(GlBook.ToApply(e)):N2}" : $"分录 #{e.No} {e.DocNo} 已取消核销 ID" };
        };
        UiWrite.Runs["vendor-post-application"] = (gl, r) =>
        {
            var a = gl.ApplyContext(r.Params);
            var app = gl.PostApplyWorksheet(a, r.Params.Date("postingDate"));
            var n = gl.DtlEntries.Count(x => x.Side == CvSide.Vendor && x.ApplicationNo == app);
            return new { message = $"已过账核销 #{app}（{n} 条明细分录）", open = new { page = "ap.applied-entries", @params = new Dictionary<string, string> { ["entry"] = a.Entry!.No.ToString() } } };
        };
        UiWrite.Runs["vendor-unapply"] = (gl, r) =>
        {
            var no = r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行");
            var app = gl.Unapply(CvSide.Vendor, no, new UnapplyReq(r.Params.Date("postingDate")), r.Params.Int("application") is int x && x != 0 ? x : null);
            return new { message = $"已撤销核销 #{app}（分录重新打开）" };
        };
        UiWrite.Runs["vendor-reverse-transaction"] = (gl, r) =>
        {
            var no = r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行");
            var reg = gl.ReverseVendorEntry(no);
            return new { message = $"已冲销：过账记录 #{reg.No}（{reg.What}）" };
        };
    }
}
