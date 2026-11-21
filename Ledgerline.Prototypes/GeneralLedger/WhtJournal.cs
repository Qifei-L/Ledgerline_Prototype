namespace Ledgerline.Prototypes.GeneralLedger;

// 预扣税 in the payment and cash receipt journals (BC APAC: WHT is realized when the payment posts).
//
// A journal line paying a vendor (or receiving from a customer) that applies to posted invoices carrying WHT — by Applies-to Doc. No.
// or Applies-to ID — withholds that payment's share of each invoice's WHT, exactly as GlBook.PostPayment does: the line's amount is
// what it settles of the invoice, WHT included; the vendor's (customer's) entry takes the whole amount, the WHT goes to the WHT
// setup's repartition accounts (应交预扣税 for a vendor, 预付预扣税 for a customer), and the bank gets the rest:
//   vendor payment 1,000, WHT 15%:  Dr 应付账款 1,000 / Cr 应交预扣税 150 / Cr 银行 850
//   customer receipt 1,000, WHT 3%: Dr 银行 970 / Dr 预付预扣税 30 / Cr 应收账款 1,000
// With a balancing account on the line, that account (the bank) is reduced by the WHT. Without one, the document's other lines
// must add up to the net amount (the batch balance counts the WHT). Applying to the oldest entries (核销方法 = 核销到最早) does not
// withhold: WHT needs the invoice named. One WHT entry per repartition share, with the journal line no. and a certificate number
// (per form and month) on what we withheld.
public partial class GlBook
{
    /// One WHT share a journal line withholds.
    public record WhtShare(JournalLine Line, GlDoc Invoice, Contact Contact, bool Sale, WhtSetup Setup, TaxPart Part);

    /// A payment's share of an invoice's WHT: in proportion to what it settles of the invoice, the rest when it closes the invoice.
    internal List<(WhtSetup S, TaxPart P)> WhtShareOf(GlDoc inv, CvEntry o, Contact contact, bool sale, decimal settled, bool closes)
    {
        var res = new List<(WhtSetup S, TaxPart P)>();
        var all = WhtOfInvoice(inv, contact, sale);
        if (all.Count > 0 && o.Currency != "") throw new ArgumentException("外币发票的预扣税暂不支持");
        foreach (var (w, p) in all)
        {
            var done = WhtEntries.Where(x => x.InvoiceNo == inv.No && x.WhtBus == w.WhtBus && x.WhtProd == w.WhtProd && x.RepIndex == p.Index).ToList();
            var amt = closes ? p.Amount - done.Sum(x => x.Amount) : Money.Round(p.Amount * settled / Math.Abs(o.Amount));
            var bas = closes ? p.Base - done.Sum(x => x.Base) : Money.Round(p.Base * settled / Math.Abs(o.Amount));
            if (amt != 0 || bas != 0) res.Add((w, p with { Base = bas, Amount = amt }));
        }
        return res;
    }

    /// Write the WHT entry of one share of a posted payment; what we withheld gets a certificate number per form and month
    /// (one per transaction and WHT posting setup row).
    internal WhtEntry AddWhtEntry(GlDoc d, GlDoc inv, Contact contact, bool sale, WhtSetup w, TaxPart p, int txn, int journalLineNo = 0)
    {
        var cert = sale ? "" : WhtEntries.LastOrDefault(x => x.TransactionNo == txn && x.WhtBus == w.WhtBus && x.WhtProd == w.WhtProd)?.CertificateNo
            ?? $"{w.ReturnForm}-{d.Date:yyyyMM}-{WhtEntries.Where(x => x.Type == WhtEntryType.Purchase && x.ReturnForm == w.ReturnForm && x.Date.Year == d.Date.Year && x.Date.Month == d.Date.Month).Select(x => x.CertificateNo).Distinct().Count() + 1:000}";
        var e = new WhtEntry
        {
            No = WhtEntries.Count + 1, Date = d.Date, DocNo = d.No, InvoiceNo = inv.No, Type = sale ? WhtEntryType.Sale : WhtEntryType.Purchase,
            ContactId = contact.Id, VatRegNo = contact.VatRegNo, WhtBus = w.WhtBus, WhtProd = w.WhtProd, RevenueType = w.RevenueType,
            // Withheld from us: not on our WHT return; kept apart as 被代扣 (the customer files it, we credit it).
            ReturnForm = sale ? "被代扣" : w.ReturnForm, Base = p.Base, Percent = w.Percent, Amount = p.Amount, AccountId = p.Rep.AccountId,
            RepIndex = p.Index, Tags = p.Rep.Tags.ToList(), CertificateNo = cert, TransactionNo = txn, JournalLineNo = journalLineNo
        };
        WhtEntries.Add(e);
        return e;
    }

    /// The WHT a journal line withholds: a payment (单据类型 付款) to a vendor or from a customer, applied by Applies-to Doc. No. or
    /// Applies-to ID to posted invoices whose lines carry a WHT prod. group and whose contact has a WHT bus. group. Each applied
    /// invoice takes what is left of the line's amount, up to what is due on it (by its 核销金额 when marked by Applies-to ID).
    public List<WhtShare> WhtOfJournalLine(JournalLine l)
    {
        var res = new List<WhtShare>();
        JnlAccType t; string no; decimal amount;
        if (l.AccType is JnlAccType.Vendor or JnlAccType.Customer) (t, no, amount) = (l.AccType, l.AccNo, l.Amount);
        else if (l.BalType is JnlAccType.Vendor or JnlAccType.Customer) (t, no, amount) = (l.BalType.Value, l.BalNo ?? "", -l.Amount);
        else return res;
        CvDocType type;
        try { type = CvText.ParseDocType(l.DocType); } catch (ArgumentException) { return res; }
        if (type != CvDocType.Payment) return res;
        var sale = t == JnlAccType.Customer;
        // A vendor payment debits payables (amount > 0); a customer receipt credits receivables (amount < 0).
        if (sale ? amount >= 0 : amount <= 0) return res;
        var side = sale ? CvSide.Customer : CvSide.Vendor;
        var c = M.Contacts.FirstOrDefault(x => x.Name == no && (sale ? x.IsCustomer : x.IsVendor));
        if (c == null || c.WhtBus == "") return res;
        var byId = l.AppliesToEntries.Count > 0;
        var targets = byId ? l.AppliesToEntries.Select(n => CvEntries.FirstOrDefault(e => e.Side == side && e.No == n)).OfType<CvEntry>().ToList()
            : l.AppliesToDocNo is { Length: > 0 } adn ? CvEntries.Where(e => e.Side == side && e.ContactId == c.Id && e.DocNo == adn && e.Open).ToList()
            : [];
        var left = Math.Abs(amount);
        foreach (var o in targets.Where(o => o.Open && o.DocType == CvDocType.Invoice))
        {
            if (left <= 0) break;
            var inv = Doc(o.DocId);
            if (inv == null || !inv.Posted || inv.No != o.DocNo || inv.Kind != (sale ? GlKind.SalesInvoice : GlKind.PurchaseInvoice)) continue;
            var remO = Math.Abs(o.Remaining);
            var due = DueOn(o, l.Date);
            var cap = byId && o.AppliesToId == l.DocNo && o.AmountToApply != 0 ? Math.Min(Math.Abs(o.AmountToApply), remO) : due;
            var take = Math.Min(cap, left);
            left -= take;
            var closes = take >= due || take == remO || (o.MaxPaymentTolerance > 0 && remO - take <= o.MaxPaymentTolerance);
            foreach (var (w, p) in WhtShareOf(inv, o, c, sale, closes ? remO : take, closes))
                res.Add(new WhtShare(l, inv, c, sale, w, p));
        }
        return res;
    }

    /// The WHT the journal lines of one document keep back without a balancing account to take it from (vendor +, customer −):
    /// the document balances when its other lines add up to the net amount.
    public decimal WhtUnbalanced(IEnumerable<JournalLine> lines) =>
        lines.Where(l => !l.HasBal).SelectMany(WhtOfJournalLine).Sum(s => s.Sale ? -s.Part.Amount : s.Part.Amount);

    /// WHT G/L drafts of a previewed batch (keyed by draft), written as WHT entries when the draft posts.
    readonly Dictionary<GlEntry, WhtShare> _whtDrafts = new(ReferenceEqualityComparer.Instance);

    /// Called by PreviewJournal: after each line's drafts, one draft per WHT share (credit 应交预扣税 / debit 预付预扣税); the line's
    /// other side (the balancing account, or the bank on the main side) is reduced by the WHT.
    void AddWhtDrafts(JournalBatch b, List<GlEntry> preview, string src)
    {
        _whtDrafts.Clear();
        foreach (var l in b.Lines)
        {
            var shares = WhtOfJournalLine(l);
            if (shares.Count == 0) continue;
            if (l.Currency != "") throw new ArgumentException($"行 {l.LineNo}（单据 {l.DocNo}）：外币付款的预扣税暂不支持");
            var s = shares[0].Sale ? -1 : 1;
            var total = shares.Sum(x => x.Part.Amount);
            var mine = _draftInfo.Where(kv => kv.Value.Line == l).ToList();
            var other = mine.FirstOrDefault(kv => kv.Value.Type is not (JnlAccType.Vendor or JnlAccType.Customer));
            if (other.Key != null && (l.HasBal || l.BalType is JnlAccType.Vendor or JnlAccType.Customer))
            {
                var e = other.Key;
                var dmc = e.Debit - e.Credit + s * total;
                (e.Debit, e.Credit) = (dmc > 0 ? dmc : 0, dmc < 0 ? -dmc : 0);
                _draftInfo[e] = other.Value with { Amount = other.Value.Amount + s * total };
            }
            var at = mine.Count == 0 ? preview.Count : mine.Max(kv => preview.IndexOf(kv.Key)) + 1;
            foreach (var x in shares)
            {
                if (x.Part.Rep.AccountId == 0) throw new ArgumentException($"预扣税过账设置 {x.Setup.Code} 的分配行没有科目");
                var amt = -s * x.Part.Amount;
                var e = new GlEntry
                {
                    Date = l.Date, DocNo = l.DocNo, AccountId = x.Part.Rep.AccountId, Debit = amt > 0 ? amt : 0, Credit = amt < 0 ? -amt : 0,
                    ContactId = x.Contact.Id, Memo = $"预扣税 {x.Setup.Code}（{x.Setup.ReturnForm} {x.Setup.RevenueType}）· {x.Invoice.No}",
                    Source = "预扣税", Dept = l.Dept, Project = l.Project, SourceCode = src, ReasonCode = l.ReasonCode
                };
                _whtDrafts[e] = x;
                preview.Insert(at++, e);
            }
        }
    }

    /// Called by PostJournal after a draft posted: its WHT entry.
    void PostWhtDraft(GlDoc d, GlEntry draft)
    {
        if (!_whtDrafts.TryGetValue(draft, out var x)) return;
        var txn = Entries.Last(e => e.DocId == d.Id).TransactionNo;
        AddWhtEntry(d, x.Invoice, x.Contact, x.Sale, x.Setup, x.Part, txn, x.Line.LineNo);
    }

    /// For a posted journal document's entered lines (DocLines.cs): what the WHT of a posted journal line took off its other side
    /// (vendor +, customer −), so the bank row shows what the bank was paid.
    public decimal WhtOnPostedLine(GlDoc d, PostedJournalLine p)
    {
        if (p.LineNo == 0) return 0;
        var txns = Entries.Where(e => e.DocId == d.Id).Select(e => e.TransactionNo).ToHashSet();
        return WhtEntries.Where(w => w.DocNo == d.No && w.JournalLineNo == p.LineNo && txns.Contains(w.TransactionNo))
            .Sum(w => w.Type == WhtEntryType.Sale ? -w.Amount : w.Amount);
    }
}
