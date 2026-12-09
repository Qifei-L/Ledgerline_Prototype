using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Direct customer receipt or vendor payment voucher (replaces Cash Receipt / Payment Journals).
/// Amount is always positive: cash received from customer (credits receivables, debits bank)
/// or cash paid to vendor (debits payables, credits bank).
public record DirectPaymentReq(string Side, string Contact, DateTime Date, decimal Amount, string? Bank = null,
    string? Description = null, string? DocNo = null, string? CurrencyCode = null, string? AppliesToDocNo = null,
    List<int>? AppliesToEntries = null, string? Dept = null, string? Project = null, string? ReasonCode = null);

/// Direct G/L expense bill (vendor) or non-item invoice (customer), posting directly to a G/L account + AR/AP ledger.
public record DirectBillReq(string Side, string Contact, DateTime Date, string Account, decimal Amount,
    string? Description = null, string? ExternalDocNo = null, string? DocNo = null, string? CurrencyCode = null,
    DateTime? DueDate = null, string? Dept = null, string? Project = null, string? ReasonCode = null);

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
        if (!inv.Posted || (inv.Kind is not (GlKind.PurchaseInvoice or GlKind.SalesInvoice) && !IsBill(inv))) throw new ArgumentException($"{inv.No} 不是已过账的采购或销售发票、费用单");
        var sale = inv.Kind == GlKind.SalesInvoice || IsCustomerBill(inv);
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
        var wht = new List<(Tax T, TaxPart P)>();
        var all = WhtOfInvoice(inv, sale);
        if (all.Count > 0 && o.Currency != "") throw new ArgumentException("外币发票的预扣税暂不支持");
        foreach (var (w, p) in all)
        {
            var done = WhtEntries.Where(x => x.InvoiceNo == inv.No && x.TaxId == w.Id && x.RepIndex == p.Index).ToList();
            var amt = closes ? p.Amount - done.Sum(x => x.Amount) : Money.Round(p.Amount * settled / Math.Abs(o.Amount));
            var bas = closes ? p.Base - done.Sum(x => x.Base) : Money.Round(p.Base * settled / Math.Abs(o.Amount));
            if (amt != 0 || bas != 0) wht.Add((w, p with { Base = bas, Amount = amt }));
        }

        // 3. The payment: the receivables / payables line, WHT, the bank gets the rest; the hook writes the payment entry and applies it.
        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.ContactId = ContactId.From(contact.Id);
        d.Origin = PayOrigin(inv);
        d.Currency = o.Currency;
        d.Rate = RateAt(o.Currency, r.Date);
        var aLcy = ToLcy(a, d.Rate);
        var kept = wht.Sum(x => x.P.Amount);
        var memo = $"{d.Origin}{(kept == 0 ? "" : "（含预扣税）")}";
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        var s = sale ? -1 : 1;   // a vendor payment debits payables; a receipt credits receivables
        var control = sale ? M.Receivables(contact) : M.Payables(contact);
        d.Lines.Add(J(control.Id, s * aLcy, memo));
        (d.Lines[^1].AccType, d.Lines[^1].AccNo) = (sale ? LineAccountType.Customer : LineAccountType.Vendor, contact.Name);
        d.Lines[^1].AmountFcy = s * a;
        foreach (var (w, p) in wht)
        {
            if (p.Rep.AccountId == 0) throw new ArgumentException($"预扣税种 {w.Code} 的分配行没有科目");
            d.Lines.Add(J(p.Rep.AccountId, -s * p.Amount, $"预扣税 {w.Code}（{w.ReturnForm} {w.RevenueType}）"));
        }
        var bankLine = J(bank.AccountId, -s * (aLcy - kept), memo);
        bankLine.BankAccountId = BankAccountId.From(bank.Id);
        bankLine.BankCode = bank.Code;
        (bankLine.AccType, bankLine.AccNo) = (LineAccountType.Bank, bank.Code);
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
            var cert = sale ? "" : WhtEntries.LastOrDefault(x => x.TransactionNo == txn && x.TaxId == w.Id)?.CertificateNo
                ?? $"{w.ReturnForm}-{r.Date:yyyyMM}-{WhtEntries.Where(x => x.Type == WhtEntryType.Purchase && x.ReturnForm == w.ReturnForm && x.Date.Year == r.Date.Year && x.Date.Month == r.Date.Month).Select(x => x.CertificateNo).Distinct().Count() + 1:000}";
            WhtEntries.Add(new WhtEntry
            {
                No = WhtEntries.Count + 1, Date = r.Date, DocNo = d.No, InvoiceNo = inv.No, Type = sale ? WhtEntryType.Sale : WhtEntryType.Purchase,
                ContactId = contact.Id, VatRegNo = contact.VatRegNo, TaxId = w.Id, TaxCode = w.Code, RevenueType = w.RevenueType,
                ReturnForm = sale ? "被代扣" : w.ReturnForm, Base = p.Base, Percent = w.Rate * 100, Amount = p.Amount, AccountId = p.Rep.AccountId,
                RepIndex = p.Index, Tags = p.Rep.Tags.ToList(), CertificateNo = cert, TransactionNo = txn
            });
        }
        return d;
    });

    /// Direct customer receipt or vendor payment voucher (supports prepayment, single-document or multi-entry application, and FX).
    public GlDoc PostDirectPayment(DirectPaymentReq r) => Atomic(() =>
    {
        if (r.Amount <= 0) throw new ArgumentException("收付款金额必须大于 0");
        var side = CvText.ParseSide(r.Side);
        var contact = M.Contacts.FirstOrDefault(c => c.Name == r.Contact || c.Code == r.Contact)
            ?? throw new ArgumentException($"找不到{side.Text()}：{r.Contact}");
        if (side == CvSide.Customer && !contact.IsCustomer) throw new ArgumentException($"{contact.Name} 不是客户");
        if (side == CvSide.Vendor && !contact.IsVendor) throw new ArgumentException($"{contact.Name} 不是供应商");
        var bank = Bank(r.Bank);
        var cur = r.CurrencyCode ?? contact.Currency;
        if (cur != "") Cur(cur);
        if (bank.Currency != "" && bank.Currency != cur)
            throw new ArgumentException($"银行账户 {bank.Code} 是 {bank.Currency} 户，不能过 {Show(cur)} 收付款");

        var targets = new List<ApplyTarget>();
        if (r.AppliesToDocNo is { Length: > 0 } docNo)
        {
            var o = CvEntries.FirstOrDefault(e => e.Side == side && e.ContactId == contact.Id && e.Open && e.DocNo == docNo)
                ?? throw new ArgumentException($"{contact.Name} 没有未结清的单据 {docNo}");
            targets.Add(new ApplyTarget(o));
        }
        if (r.AppliesToEntries is { Count: > 0 } nos)
            foreach (var no in nos)
            {
                var o = Cv(side, no);
                if (o.ContactId != contact.Id || !o.Open) throw new ArgumentException($"{side.Text()}分录 #{no} 不是 {contact.Name} 的未结清分录");
                targets.Add(new ApplyTarget(o));
            }
        if (targets.Count == 0 && contact.ApplyToOldest)
            targets.AddRange(CvEntries.Where(e => e.Side == side && e.ContactId == contact.Id && e.Open && e.Currency == cur
                && Math.Sign(e.Remaining) == (side == CvSide.Customer ? 1 : -1)).OrderBy(e => e.DueDate).ThenBy(e => e.No).Select(e => new ApplyTarget(e)));

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.ContactId = ContactId.From(contact.Id);
        d.Origin = side == CvSide.Customer ? $"收款单 {contact.Name}" : $"付款单 {contact.Name}";
        d.Currency = cur;
        d.Rate = RateAt(cur, r.Date);
        d.Dept = r.Dept;
        d.Project = r.Project;
        d.ReasonCode = r.ReasonCode;

        var a = RoundIn(cur, r.Amount);
        var aLcy = ToLcy(a, d.Rate);
        var memo = r.Description ?? d.Origin;
        var s = side == CvSide.Customer ? -1 : 1; // customer receipt credits AR, debits bank; vendor payment debits AP, credits bank
        var control = side == CvSide.Customer ? M.Receivables(contact) : M.Payables(contact);

        var partyLine = new GlLine
        {
            AccountId = AccountId.From(control.Id), Debit = s * aLcy > 0 ? s * aLcy : 0, Credit = s * aLcy < 0 ? -s * aLcy : 0,
            Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            AccType = side == CvSide.Customer ? LineAccountType.Customer : LineAccountType.Vendor, AccNo = contact.Name, AmountFcy = s * a
        };
        var bankLine = new GlLine
        {
            AccountId = AccountId.From(bank.AccountId), Debit = -s * aLcy > 0 ? -s * aLcy : 0, Credit = -s * aLcy < 0 ? s * aLcy : 0,
            Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            BankAccountId = BankAccountId.From(bank.Id), BankCode = bank.Code, BankAmount = bank.Currency == "" ? -s * aLcy : -s * a,
            AccType = LineAccountType.Bank, AccNo = bank.Code
        };
        d.Lines.Add(partyLine);
        d.Lines.Add(bankLine);

        _hook = doc =>
        {
            var n = NewCv(side, doc, contact, CvDocType.Payment, s * a, s * aLcy, control, memo);
            if (targets.Count > 0) ApplySet(doc, n, targets, r.Date, NextApplicationNo());
        };
        if (Post(d) is { } err) throw new ArgumentException(err);
        return d;
    });

    /// Direct G/L expense bill (vendor) or non-item invoice (customer), writing the G/L entries and AR/AP ledger entry.
    public GlDoc PostDirectBill(DirectBillReq r) => Atomic(() =>
    {
        if (r.Amount <= 0) throw new ArgumentException("金额必须大于 0");
        var side = CvText.ParseSide(r.Side);
        var contact = M.Contacts.FirstOrDefault(c => c.Name == r.Contact || c.Code == r.Contact)
            ?? throw new ArgumentException($"找不到{side.Text()}：{r.Contact}");
        var accId = M.AccByCode(r.Account);
        if (InfoOf(accId).Type != AccType.Posting) throw new ArgumentException($"{r.Account} 不是过账科目");
        var cur = r.CurrencyCode ?? contact.Currency;
        if (cur != "") Cur(cur);

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.ContactId = ContactId.From(contact.Id);
        d.ExtDocNo = r.ExternalDocNo ?? "";
        d.Origin = side == CvSide.Vendor ? $"费用账单 {contact.Name}" : $"费用发票 {contact.Name}";
        d.Currency = cur;
        d.Rate = RateAt(cur, r.Date);
        d.PaymentTerms = contact.PaymentTerms;
        d.Dept = r.Dept;
        d.Project = r.Project;
        d.ReasonCode = r.ReasonCode;

        DateTime? due = r.DueDate;
        DateTime? discDate = null;
        decimal discPct = 0;
        if (due == null && Terms(contact.PaymentTerms) is { } t)
        {
            due = DateFormula.Calc(t.DueDateCalc, r.Date);
            if (t.DiscountPct != 0) { discDate = DateFormula.Calc(t.DiscountDateCalc, r.Date); discPct = t.DiscountPct; }
        }
        d.DueDate = due;
        d.PmtDiscDate = discDate;
        d.PmtDiscPct = discPct;

        var a = RoundIn(cur, r.Amount);
        var aLcy = ToLcy(a, d.Rate);
        var memo = r.Description ?? d.Origin;
        var s = side == CvSide.Customer ? 1 : -1; // customer invoice debits AR; vendor bill credits AP
        var control = side == CvSide.Customer ? M.Receivables(contact) : M.Payables(contact);

        d.Lines.Add(new GlLine
        {
            AccountId = AccountId.From(accId), Debit = -s * aLcy > 0 ? -s * aLcy : 0, Credit = -s * aLcy < 0 ? s * aLcy : 0,
            Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            AccType = LineAccountType.GL, AccNo = M.Code(accId), AmountFcy = -s * a
        });
        d.Lines.Add(new GlLine
        {
            AccountId = AccountId.From(control.Id), Debit = s * aLcy > 0 ? s * aLcy : 0, Credit = s * aLcy < 0 ? -s * aLcy : 0,
            Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            AccType = side == CvSide.Customer ? LineAccountType.Customer : LineAccountType.Vendor, AccNo = contact.Name, AmountFcy = s * a
        });

        _hook = doc => NewCv(side, doc, contact, CvDocType.Invoice, s * a, s * aLcy, control, memo, due, discDate, discPct);
        if (Post(d) is { } err) throw new ArgumentException(err);
        return d;
    });

    /// What a payment made on a date would settle of an entry: the remaining amount less the payment discount still possible.
    public decimal DueOn(CvEntry e, DateTime date) =>
        Math.Abs(e.Remaining) - (e.PmtDiscDate is { } dd && date <= dd ? Math.Abs(e.RemPmtDiscPossible) : 0);

    /// 工作日期 (Work Date): book today, kept inside the allowed posting period (the pages' default "as of" date).
    public DateTime WorkDate => Today() > AllowTo ? AllowTo : Today() < AllowFrom ? AllowFrom : Today();
}
