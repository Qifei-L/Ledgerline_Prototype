namespace Ledgerline.Prototypes.GeneralLedger;

/// 建议供应商付款 (Suggest Vendor Payments): see GlBook.SuggestVendorPayments. StartingDocNo: the first line's document no.
/// (one per line, counting up); blank = the batch's number series.
public record SuggestReq(DateTime LastPaymentDate, DateTime PostingDate, string? Bank = null, bool FindPaymentDiscounts = true,
    bool SummarizePerVendor = false, List<string>? Vendors = null, decimal? AvailableAmount = null, string? StartingDocNo = null);

public partial class GlBook
{
    /// Runs inside the next document posting, after its lines (same register and transaction): ledger entries and applications.
    Action<GlDoc>? _hook;

    /// The old name (POST /api/wht/payments, the country books): now a payment applied to the invoice.
    public GlDoc PostWhtPayment(WhtPaymentReq r) => PostPayment(r);

    /// 付款 / 收款 of one invoice: a payment entry applied to the invoice's entry. The amount it settles includes WHT, which is kept
    /// back (vendor) or left with the customer (prepaid WHT) in proportion; the last payment takes what is left of the WHT.
    public GlDoc PostPayment(WhtPaymentReq r) => Atomic(() =>
    {
        // 1. The invoice's open ledger entry and how much this payment settles.
        var inv = Doc(r.Invoice) ?? throw new ArgumentException($"找不到单据：{r.Invoice}");
        if (!inv.Posted || inv.Kind is not (GlKind.PurchaseInvoice or GlKind.SalesInvoice)) throw new ArgumentException($"{inv.No} 不是已过账的采购或销售发票");
        var sale = inv.Kind == GlKind.SalesInvoice;
        var side = sale ? CvSide.Customer : CvSide.Vendor;
        var o = CvEntries.FirstOrDefault(e => e.Side == side && e.DocId == inv.Id && e.DocNo == inv.No) ?? throw new ArgumentException($"{inv.No} 没有{side.Text()}分类账分录");
        if (!o.Open) throw new ArgumentException($"{inv.No} 已经结清（{o.ClosedAt:yyyy-MM-dd}，结清分录 #{o.ClosedByNo}）");
        var contact = M.ContactById(inv.ContactId)!;
        var bank = Bank(r.Bank);
        if (bank.Currency != "" && bank.Currency != o.Currency) throw new ArgumentException($"银行账户 {bank.Code} 是 {bank.Currency} 户，发票是 {Show(o.Currency)}");
        var remO = Math.Abs(o.Remaining);
        var discAmt = Math.Abs(o.RemPmtDiscPossible);
        var discOk = discAmt != 0 && o.PmtDiscDate is { } dd && r.Date <= dd;
        var a = r.Amount ?? (discOk ? remO - discAmt : remO);
        if (a <= 0 || a > remO) throw new ArgumentException($"付款金额要在 0 ~ {remO:N2} 之间");
        var closes = a == remO || (discOk && a >= remO - discAmt) || (o.MaxPaymentTolerance > 0 && remO - a <= o.MaxPaymentTolerance);
        var settled = closes ? remO : a;

        // 2. WHT for this payment: its share of the invoice's WHT (the rest when it settles the invoice).
        var wht = new List<(WhtSetup S, TaxPart P)>();
        var all = WhtOfInvoice(inv, contact, sale);
        if (all.Count > 0 && o.Currency != "") throw new ArgumentException("外币发票的预扣税暂不支持");
        foreach (var (w, p) in all)
        {
            var done = WhtEntries.Where(x => x.InvoiceNo == inv.No && x.WhtBus == w.WhtBus && x.WhtProd == w.WhtProd && x.RepIndex == p.Index).ToList();
            var amt = closes ? p.Amount - done.Sum(x => x.Amount) : Money.Round(p.Amount * settled / Math.Abs(o.Amount));
            var bas = closes ? p.Base - done.Sum(x => x.Base) : Money.Round(p.Base * settled / Math.Abs(o.Amount));
            if (amt != 0 || bas != 0) wht.Add((w, p with { Base = bas, Amount = amt }));
        }

        // 3. The payment: the receivables / payables line, WHT, the bank gets the rest; the hook writes the payment entry and applies it.
        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.ContactId = contact.Id;
        d.Origin = PayOrigin(inv);
        d.Currency = o.Currency;
        d.Rate = RateAt(o.Currency, r.Date);
        var aLcy = ToLcy(a, d.Rate);
        var kept = wht.Sum(x => x.P.Amount);
        var memo = $"{d.Origin}{(kept == 0 ? "" : "（含预扣税）")}";
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = acc, Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        var s = sale ? -1 : 1;   // a vendor payment debits payables; a receipt credits receivables
        var control = sale ? M.Receivables(contact) : M.Payables(contact);
        d.Lines.Add(J(control.Id, s * aLcy, memo));
        (d.Lines[^1].AccType, d.Lines[^1].AccNo) = (sale ? JnlAccType.Customer : JnlAccType.Vendor, contact.Name);
        foreach (var (w, p) in wht)
        {
            if (p.Rep.AccountId == 0) throw new ArgumentException($"预扣税过账设置 {w.Code} 的分配行没有科目");
            d.Lines.Add(J(p.Rep.AccountId, -s * p.Amount, $"预扣税 {w.Code}（{w.ReturnForm} {w.RevenueType}）"));
        }
        var bankLine = J(bank.AccountId, -s * (aLcy - kept), memo);
        bankLine.BankCode = bank.Code;
        (bankLine.AccType, bankLine.AccNo) = (JnlAccType.Bank, bank.Code);
        bankLine.BankAmount = bank.Currency == "" ? -s * (aLcy - kept) : -s * (a - kept);
        d.Lines.Add(bankLine);
        _hook = doc =>
        {
            var n = NewCv(side, doc, contact, CvDocType.Payment, s * a, s * aLcy, control, memo);
            ApplySet(doc, n, [new ApplyTarget(o)], r.Date, NextApplicationNo());
        };
        if (Post(d) is { } err) throw new ArgumentException(err);

        // 4. WHT entries (one per repartition share); what we withheld gets a certificate number per form and month.
        var txn = Entries.First(e => e.DocId == d.Id).TransactionNo;
        foreach (var (w, p) in wht)
        {
            var cert = sale ? "" : WhtEntries.LastOrDefault(x => x.TransactionNo == txn && x.WhtBus == w.WhtBus && x.WhtProd == w.WhtProd)?.CertificateNo
                ?? $"{w.ReturnForm}-{r.Date:yyyyMM}-{WhtEntries.Where(x => x.Type == WhtEntryType.Purchase && x.ReturnForm == w.ReturnForm && x.Date.Year == r.Date.Year && x.Date.Month == r.Date.Month).Select(x => x.CertificateNo).Distinct().Count() + 1:000}";
            WhtEntries.Add(new WhtEntry
            {
                No = WhtEntries.Count + 1, Date = r.Date, DocNo = d.No, InvoiceNo = inv.No, Type = sale ? WhtEntryType.Sale : WhtEntryType.Purchase,
                ContactId = contact.Id, VatRegNo = contact.VatRegNo, WhtBus = w.WhtBus, WhtProd = w.WhtProd, RevenueType = w.RevenueType,
                // Withheld from us: not on our WHT return; kept apart as 被代扣 (the customer files it, we credit it).
                ReturnForm = sale ? "被代扣" : w.ReturnForm, Base = p.Base, Percent = w.Percent, Amount = p.Amount, AccountId = p.Rep.AccountId,
                RepIndex = p.Index, Tags = p.Rep.Tags.ToList(), CertificateNo = cert, TransactionNo = txn
            });
        }
        return d;
    });

    /// What a payment made on a date would settle of an entry: the remaining amount less the payment discount still possible.
    public decimal DueOn(CvEntry e, DateTime date) =>
        Math.Abs(e.Remaining) - (e.PmtDiscDate is { } dd && date <= dd ? Math.Abs(e.RemPmtDiscPossible) : 0);

    /// The vendor / customer ledger entries the unposted journal lines will apply to: marked entries (Applies-to ID) and the open
    /// entries of an Applies-to Doc. No. of the line's account.
    public HashSet<(CvSide, int)> AppliedInJournals()
    {
        var set = new HashSet<(CvSide, int)>();
        foreach (var l in Batches.SelectMany(b => b.Lines).Where(l => l.AccType is JnlAccType.Customer or JnlAccType.Vendor))
        {
            var side = l.AccType == JnlAccType.Customer ? CvSide.Customer : CvSide.Vendor;
            foreach (var n in l.AppliesToEntries) set.Add((side, n));
            if (l.AppliesToDocNo is { Length: > 0 } adn && M.Contacts.FirstOrDefault(c => c.Name == l.AccNo) is { } c)
                foreach (var e in CvEntries.Where(e => e.Side == side && e.ContactId == c.Id && e.DocNo == adn && e.Open)) set.Add((side, e.No));
        }
        return set;
    }

    /// BC's IncStr: the number at the end of a code plus one, keeping its width (PV00009 → PV00010).
    static string IncStr(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^(.*?)(\d+)$");
        if (!m.Success) throw new UiFieldException("startingDocNo", $"起始单据号 {s} 末尾要有数字（BC：IncStr）");
        var n = (long.Parse(m.Groups[2].Value) + 1).ToString();
        return m.Groups[1].Value + n.PadLeft(m.Groups[2].Value.Length, '0');
    }

    /// 建议供应商付款 (Suggest Vendor Payments, BC report 393): fills a payment journal batch with lines applied to open vendor
    /// invoices (and other entries we owe) due by the last payment date, or, with 发现付款折扣, whose payment discount date falls
    /// between the posting date and the last payment date. Skipped: entries on hold (暂挂), entries another unposted journal line
    /// already applies to, entries posted after the posting date, and (with a foreign-currency bank) other currencies. Each line is
    /// in the entry's currency, its amount the remaining amount less the discount still possible on the posting date, balanced by
    /// the bank. Per entry the line applies by Applies-to Doc. No.; 汇总每个供应商 makes one line per vendor and currency that applies
    /// by Applies-to ID to the entries and to the vendor's open credits (payments, credit memos), netted. Lines go by vendor no., then
    /// due date. Document numbers: one per line (BC with New Doc. No. per Line), from the starting document no. counting up (blank =
    /// the batch's number series). Oldest due first within the available amount (LCY) when one is given.
    public List<JournalLine> SuggestVendorPayments(string batch, SuggestReq r) => Atomic(() =>
    {
        var b = Batch(batch, create: true, template: "付款");
        if (b.Template != "付款") throw new ArgumentException($"日记账批 {batch} 不是付款日记账（模板 {b.Template}）");
        if (!InRange(r.PostingDate)) throw new UiFieldException("postingDate", $"过账日期 {r.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        var bank = Bank(r.Bank);
        var already = AppliedInJournals();
        bool Free(CvEntry e) => e.OnHold == "" && !already.Contains((CvSide.Vendor, e.No)) && e.Date <= r.PostingDate;
        var due = CvEntries.Where(e => e.Side == CvSide.Vendor && e.Open && e.Remaining < 0 && Free(e)
                && (r.Vendors == null || r.Vendors.Count == 0 || r.Vendors.Contains(M.ContactById(e.ContactId)!.Name))
                && M.ContactById(e.ContactId)!.Vend.Blocked is not (PartyBlocked.All or PartyBlocked.Payment)
                && (bank.Currency == "" || bank.Currency == e.Currency)
                && (e.DueDate <= r.LastPaymentDate
                    || r.FindPaymentDiscounts && e.PmtDiscDate is { } dd && dd >= r.PostingDate && dd <= r.LastPaymentDate && e.RemPmtDiscPossible != 0))
            .OrderBy(e => e.DueDate).ThenBy(e => e.No).ToList();
        var left = r.AvailableAmount;
        var picked = new List<(CvEntry E, decimal Amount)>();
        foreach (var e in due)
        {
            var amt = DueOn(e, r.PostingDate);
            var lcy = ToLcy(amt, RateAt(e.Currency, r.PostingDate));
            if (left is { } l && lcy > l) continue;
            left -= lcy;
            picked.Add((e, amt));
        }
        var saved = b.Lines.ToList();
        var counters = Batches.Where(x => x.Template == b.Template).Select(x => (x, x.LastNo, x.LastLineNo)).ToList();
        OnUndo(() => { b.Lines.Clear(); b.Lines.AddRange(saved); foreach (var (x, no, line) in counters) { x.LastNo = no; x.LastLineNo = line; } });
        var added = new List<JournalLine>();
        string? docNo = null;
        string NextDoc() => docNo = docNo == null ? (string.IsNullOrWhiteSpace(r.StartingDocNo) ? NextJournalNo(b) : r.StartingDocNo.Trim())
            : string.IsNullOrWhiteSpace(r.StartingDocNo) ? NextJournalNo(b) : IncStr(docNo);
        var groups = picked.GroupBy(p => p.E.ContactId).OrderBy(g => M.ContactById(g.Key)!.Vend.No, StringComparer.Ordinal);
        foreach (var vg in groups)
        {
            var c = M.ContactById(vg.Key)!;
            var lines = r.SummarizePerVendor ? vg.GroupBy(p => p.E.Currency).Select(g => g.ToList()).ToList() : vg.Select(p => new List<(CvEntry E, decimal Amount)> { p }).ToList();
            foreach (var g in lines)
            {
                var e0 = g[0].E;
                var nos = g.Select(x => x.E.No).ToList();
                var amount = g.Sum(x => x.Amount);
                if (r.SummarizePerVendor)
                {
                    // Open credit entries (prepayments, credit memos) of the vendor in the currency are netted.
                    var credits = CvEntries.Where(e => e.Side == CvSide.Vendor && e.ContactId == c.Id && e.Open && e.Remaining > 0 && e.Currency == e0.Currency && Free(e)).ToList();
                    nos.AddRange(credits.Select(e => e.No));
                    amount -= credits.Sum(e => e.Remaining);
                    if (amount <= 0) continue;
                }
                var single = g.Count == 1 && !r.SummarizePerVendor;
                var l = AddJournalLine(batch, new JournalLineReq(r.PostingDate, "付款", NextDoc(), null, "vendor", c.Name,
                    g.Count == 1 ? $"付 {e0.DocNo}" : $"付 {c.Name} {g.Count} 张发票", amount, "bank", bank.Code, CurrencyCode: e0.Currency,
                    AppliesToDocNo: single ? e0.DocNo : null, AppliesToEntries: single ? null : nos));
                added.Add(l);
            }
        }
        return added;
    });

    /// 工作日期 (Work Date): today, kept inside the allowed posting period (the pages' default "as of" date).
    public DateTime WorkDate => DateTime.Today > AllowTo ? AllowTo : DateTime.Today < AllowFrom ? AllowFrom : DateTime.Today;

    /// What 建议供应商付款 would add to a batch, without keeping it.
    public (List<JournalLine> Lines, string? Error) PreviewSuggest(string batch, SuggestReq r)
    {
        var counters = Batches.ToDictionary(b => b, b => (b.LastNo, b.LastLineNo));
        var mark = MarkNow();
        _depth++;
        try { return (SuggestVendorPayments(batch, r).ToList(), null); }
        catch (ArgumentException e) { return ([], e.Message); }
        finally
        {
            Rollback(mark, true);
            foreach (var (b, (no, line)) in counters) { b.LastNo = no; b.LastLineNo = line; }
            _depth--;
            if (_depth == 0) _undo.Clear();
        }
    }
}
