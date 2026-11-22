using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// Sources of 核销供应商分录 / 已核销分录 (VendorApply.cs): vendor-apply-entries?entry= | ?template=&batch=&lineNo=, vendor-applied-entries?entry=.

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
            ("appliesToId", e.AppliesToId), ("marked", GlBook.Marked(a, e)), ("sameDirection", GlBook.SameDirection(CvSide.Vendor, a, e)),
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
            ("markedCount", marked.Count), ("applyWarning", GlBook.ApplyWarning(CvSide.Vendor, a, marked)));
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
