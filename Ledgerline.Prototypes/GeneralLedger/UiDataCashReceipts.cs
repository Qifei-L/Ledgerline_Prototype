namespace Ledgerline.Prototypes.GeneralLedger;

// Sources of 收款日记账 and 核销客户分录 (CashReceipts.cs): cash-receipt-journal-batches, cash-receipt-lines?batch=,
// customer-apply-entries?entry= | ?template=&batch=&lineNo=.

public static partial class UiData
{
    public static void RegisterCashReceipts()
    {
        Sources["cash-receipt-journal-batches"] = (gl, q) => BatchesOf(gl, q, GlBook.CashReceiptTemplate);
        Sources["cash-receipt-lines"] = (gl, q) => CashReceiptLines(gl, Str(q, "batch") ?? gl.Batches.FirstOrDefault(b => b.Template == GlBook.CashReceiptTemplate)?.Name);
        Sources["customer-apply-entries"] = (gl, q) => CustApplyOut(gl, gl.CustApplyContext(QueryJson(q)));
    }

    /// BC's Payment reads 收付款 everywhere; old 付款 / 收款 still read and write as Payment.
    public static string ReceiptDocTypeOut(string? t) => CvText.DocTypeText(t);
    public static string? ReceiptDocTypeIn(string? t) => t;

    public static Row CashReceiptLines(GlBook gl, string? batch)
    {
        var r = batch == null ? R(("total", 0), ("rows", new List<Row>()), ("totals", new Row()), ("record", R(("template", GlBook.CashReceiptTemplate), ("lineCount", 0))))
            : (Row)JournalLines(gl, Query(("template", GlBook.CashReceiptTemplate), ("batch", batch)));
        DecorateReceipts(gl, r);
        // The next number of the template's series, without taking it (the Qt sheet numbers new lines locally).
        var series = gl.Batches.Where(b => b.Template == GlBook.CashReceiptTemplate).ToList();
        var prefix = series.FirstOrDefault()?.Prefix ?? "CR";
        if (r["record"] is Row rec) rec["nextDocumentNo"] = $"{prefix}{series.Select(b => b.LastNo).DefaultIfEmpty(0).Max() + 1:00000}";
        return r;
    }

    /// The journal rows as the cash receipt journal shows them: 收款, and which lines can open Apply Customer Entries.
    public static Row DecorateReceipts(GlBook gl, Row r)
    {
        foreach (var row in (List<Row>)r["rows"]!)
        {
            row["documentType"] = ReceiptDocTypeOut(row.GetValueOrDefault("documentType") as string);
            row["isCustomerLine"] = row.GetValueOrDefault("accountType") as string == JnlAccType.Customer.Text() && row.GetValueOrDefault("accountName") != null
                && !string.IsNullOrEmpty(row.GetValueOrDefault("documentNo") as string);
            // The marked entries (Applies-to ID) with what each applies, so a sheet edited locally can send them back on save.
            var b = gl.Batches.FirstOrDefault(x => x.Template == GlBook.CashReceiptTemplate && x.Lines.Any(l => l.LineNo == (row.GetValueOrDefault("lineNo") as int? ?? -1))
                && (r.GetValueOrDefault("record") as Row)?.GetValueOrDefault("batch") as string == x.Name);
            var line = b?.Lines.FirstOrDefault(l => l.LineNo == (row["lineNo"] as int? ?? -1));
            // A vendor line's marks are vendor entries. sameDirection: netted against the others (a credit memo); applyCash: what the
            // entry takes of the line's amount (核销金额 less the payment discount it still gets).
            var side = line?.AccType == JnlAccType.Vendor ? CvSide.Vendor : CvSide.Customer;
            var a = line == null ? null : new GlBook.ApplyFrom(null, b, line, line.DocNo, null!, line.Currency, line.Date);
            row["appliesToEntryList"] = line == null ? new List<Row>() : line.AppliesToEntries
                .Select(no => gl.CvOf(side).FirstOrDefault(e => e.No == no)).OfType<CvEntry>()
                .Select(e => R(("entryNo", e.No), ("documentNo", e.DocNo), ("amountToApply", Math.Abs(e.AmountToApply)), ("remaining", Math.Abs(e.Remaining)),
                    ("sameDirection", GlBook.SameDirection(side, a!, e)), ("applyCash", Math.Abs(GlBook.ToApply(e) - GlBook.DiscOf(a!, e))))).ToList();
        }
        return r;
    }

    /// Apply Customer Entries: like Apply Vendor Entries (VendorApply.cs ApplyOut), with the customer's sign: an invoice positive
    /// (the customer owes us), a payment negative; 核销金额 typed positive.
    public static Row CustApplyOut(GlBook gl, GlBook.ApplyFrom a)
    {
        var cands = gl.CustApplyCandidates(a);
        var rows = cands.Select(e => R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", e.DocType.Text()),
            ("documentNo", e.DocNo), ("externalDocNo", e.ExtDocNo), ("description", e.Description), ("currency", e.Currency), ("amount", e.Amount),
            ("remaining", e.Remaining), ("remainingLcy", e.RemainingLcy), ("dueDate", e.DocType == CvDocType.Payment ? "" : D(e.DueDate)),
            ("pmtDiscDate", D(e.PmtDiscDate)), ("remPmtDisc", e.PmtDiscDate >= a.Date ? e.RemPmtDiscPossible : 0m),
            ("appliesToId", e.AppliesToId), ("marked", GlBook.Marked(a, e)), ("sameDirection", GlBook.SameDirection(CvSide.Customer, a, e)),
            ("amountToApply", GlBook.Marked(a, e) ? Math.Abs(GlBook.ToApply(e)) : 0m))).ToList();
        var r = List(rows, new QueryCollection(), ["documentNo", "description", "externalDocNo"], "amountToApply");
        var marked = cands.Where(e => GlBook.Marked(a, e)).ToList();
        var available = a.Entry?.Remaining ?? a.Line?.Amount ?? 0;
        var applied = marked.Sum(e => gl.Exchange(GlBook.ToApply(e), e.Currency, a.Currency, a.Date));
        var disc = marked.Sum(e => GlBook.DiscOf(a, e));
        var sgn = available != 0 ? Math.Sign(available) : applied != 0 ? -Math.Sign(applied) : 1;
        r["record"] = R(("entry", a.Entry?.No), ("template", a.Batch?.Template), ("batch", a.Batch?.Name), ("lineNo", a.Line?.LineNo),
            ("isLedger", a.Entry != null), ("isJournal", a.Line != null), ("canPost", a.Entry is { Open: true } && marked.Count > 0),
            ("applyingDoc", a.Entry is { } x ? $"#{x.No} {x.DocType.Text()} {x.DocNo}（{D(x.Date)}）"
                : $"日记账 {a.Batch!.Name} 第 {a.Line!.LineNo} 行 {ReceiptDocTypeOut(a.Line.DocType)} {a.Line.DocNo}（{D(a.Line.Date)}）"),
            ("customerNo", a.Vendor.Cust.No), ("customerName", a.Vendor.Name), ("applnCurrency", a.Currency == "" ? "本位币" : a.Currency),
            ("appliesToIdValue", a.Id),
            ("availableAmount", available * sgn), ("appliedAmount", -applied * sgn), ("pmtDiscAmount", -disc * sgn),
            ("balance", available * sgn + applied * sgn - disc * sgn),
            ("markedCount", marked.Count), ("applyWarning", GlBook.ApplyWarning(CvSide.Customer, a, marked)));
        return r;
    }
}
