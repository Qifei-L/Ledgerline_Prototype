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
    public List<CvEntry> ApplyCandidates(ApplyFrom a) => OppositeFirst(CvSide.Vendor, a, CvOf(CvSide.Vendor)
        .Where(e => e.ContactId == a.Vendor.Id && e.Open && CanApplyBetween(CvSide.Vendor, a.Currency, e.Currency) && e != a.Entry));

    /// The applying side's G/L sign: the entry's remaining, the journal line's amount, else what the line's document type will
    /// post (a payment or credit memo pays what is owed: negative for a customer, positive for a vendor); an unposted purchase
    /// credit memo / return order will be positive. 0: not known.
    public static int ApplyingSign(CvSide side, ApplyFrom a)
    {
        if (a.Entry is { } x) return Math.Sign(x.Remaining);
        if (a.Draft != null) return 1;
        if (a.Line is not { } l) return 0;
        if (l.Amount != 0) return Math.Sign(l.Amount);
        CvDocType t;
        try { t = CvText.ParseDocType(l.DocType); } catch (ArgumentException) { t = CvDocType.None; }
        var pays = t is CvDocType.None or CvDocType.Payment or CvDocType.CreditMemo;
        return (side == CvSide.Customer) == pays ? -1 : 1;
    }

    /// Is the entry of the applying side's direction? BC applies the applying entry together with marked entries of its sign
    /// against the marked entries of the other sign (CvLedger.cs ApplySet), so both can be marked; the other direction is what
    /// gets paid.
    public static bool SameDirection(CvSide side, ApplyFrom a, CvEntry e) => ApplyingSign(side, a) is var s && s != 0 && Math.Sign(e.Remaining) == s;

    /// The other direction first (what the applying side can pay), then the same direction; each by entry no.
    static List<CvEntry> OppositeFirst(CvSide side, ApplyFrom a, IEnumerable<CvEntry> open) =>
        open.OrderBy(e => SameDirection(side, a, e)).ThenBy(e => e.No).ToList();

    /// The apply pages' footer warning: entries are marked but none of the other direction, so posting has nothing to apply.
    public static string ApplyWarning(CvSide side, ApplyFrom a, List<CvEntry> marked)
    {
        var s = ApplyingSign(side, a);
        if (marked.Count == 0 || s == 0 || marked.Any(e => Math.Sign(e.Remaining) == -s)) return "";
        return side == CvSide.Customer ? "还没有选方向相反的分录（例如发票），过账时不能核销" : "还没有选方向相反的分录（例如采购发票），过账时不能核销";
    }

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
