using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Direct customer receipt or vendor payment voucher (replaces Cash Receipt / Payment Journals).
/// Amount is always positive: cash received from customer (credits receivables, debits bank)
/// or cash paid to vendor (debits payables, credits bank).
public record DirectPaymentReq(string Side, string Contact, DateTime Date, decimal Amount, string? Bank = null,
    string? Description = null, string? DocNo = null, string? CurrencyCode = null, string? AppliesToDocNo = null,
    List<int>? AppliesToEntries = null, string? Dept = null, string? Project = null, string? ReasonCode = null, decimal? CurrencyRate = null);

/// One line of a receipt / payment document: Side = the customer / vendor it pays (Code = its code or name), or null for a G/L account
/// (Code = the account code). Amount is in the document's currency, positive. AppliesTo (party lines only): apply to, the
/// party's open entries the line's payment entry is applied to in the same posting (amount = how much of each; blank = all).
public record PaymentVoucherLine(CvSide? Side, string Code, decimal Amount, string? Description = null, string? Dept = null, string? Project = null,
    List<ApplyEntryReq>? AppliesTo = null);

/// Receipt document (money in) or payment document (money out) with lines, all against one bank account in one currency.
public record PaymentVoucherReq(bool Receipt, DateTime Date, string Bank, string? CurrencyCode, List<PaymentVoucherLine> Lines,
    string? Description = null, string? ExtDocNo = null, string? DocNo = null, string? ReasonCode = null, DateTime? DocumentDate = null,
    decimal? CurrencyRate = null);

/// The posted document and, per line in order, the customer / vendor ledger entry it wrote (0 on a G/L account line).
public record PaymentVoucherPosted(GlDoc Doc, IReadOnlyList<int> EntryNos);

/// Direct G/L expense bill (vendor) or non-item invoice (customer), posting directly to a G/L account + AR/AP ledger.
public record DirectBillReq(string Side, string Contact, DateTime Date, string Account, decimal Amount,
    string? Description = null, string? ExternalDocNo = null, string? DocNo = null, string? CurrencyCode = null,
    DateTime? DueDate = null, string? Dept = null, string? Project = null, string? ReasonCode = null, DateTime? DocumentDate = null,
    decimal? CurrencyRate = null, string? Salesperson = null);

public partial class GlBook
{
    /// Runs inside the next document posting, after its lines (same register and transaction): ledger entries and applications.
    Action<GlDoc>? _hook;

    /// The old name (POST /api/wht/payments, the country books): now a payment applied to the invoice.
    public GlDoc PostWhtPayment(WhtPaymentReq r) => PostPayment(r);

    /// Payment / receipt of one invoice: a payment entry applied to the invoice's entry. The amount it settles includes WHT, which is kept
    /// back (vendor) or left with the customer (prepaid WHT) in proportion; the last payment takes what is left of the WHT.
    public GlDoc PostPayment(WhtPaymentReq r) => Atomic(() =>
    {
        // 1. The invoice's open ledger entry and how much this payment settles.
        var inv = Doc(r.Invoice) ?? throw new ArgumentException(L.T("Document not found: {0}", r.Invoice));
        if (!inv.Posted || (inv.Kind is not (GlKind.PurchaseInvoice or GlKind.SalesInvoice) && !IsBill(inv))) throw new ArgumentException(L.T("{0} is not a posted purchase or sales invoice or expense document", inv.No));
        var sale = inv.Kind == GlKind.SalesInvoice || IsCustomerBill(inv);
        var side = sale ? CvSide.Customer : CvSide.Vendor;
        var o = CvEntries.OfDoc(inv.Id, inv.No, side).FirstOrDefault() ?? throw new ArgumentException(L.T("{0} has no {1} ledger entry", inv.No, side.Text()));
        if (!o.Open) throw new ArgumentException(L.T("{0} is already settled ({1:yyyy-MM-dd}, settling entry #{2})", inv.No, o.ClosedAt, o.ClosedByNo));
        var contact = M.PostingContact(inv)!;
        var bank = Bank(r.Bank);
        if (bank.Currency != "" && bank.Currency != o.Currency) throw new ArgumentException(L.T("Bank account {0} is a {1} account, the invoice is {2}", bank.Code, bank.Currency, Show(o.Currency)));
        var remO = Math.Abs(o.Remaining);
        var discAmt = Math.Abs(o.RemPmtDiscPossible);
        var discOk = discAmt != 0 && o.PmtDiscDate is { } dd && r.Date <= dd;
        var a = r.Amount ?? (discOk ? remO - discAmt : remO);
        if (a <= 0 || a > remO) throw new ArgumentException(L.T("Payment amount must be between 0 and {0:N2}", remO));
        var closes = a == remO || (discOk && a >= remO - discAmt) || (o.MaxPaymentTolerance > 0 && remO - a <= o.MaxPaymentTolerance);
        var settled = closes ? remO : a;

        // 2. WHT for this payment: its share of the invoice's WHT (the rest when it settles the invoice).
        var wht = new List<(Tax T, TaxPart P)>();
        var all = WhtOfInvoice(inv, sale);
        if (all.Count > 0 && o.Currency != "") throw new ArgumentException(L.T("Withholding tax on foreign-currency invoices is not supported yet"));
        foreach (var (w, p) in all)
        {
            var done = WhtEntries.OfInvoice(inv.No, w.Id, p.Index).ToList();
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
        var memo = $"{d.Origin}{(kept == 0 ? "" : L.T("(including withholding tax)"))}";
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        var s = sale ? -1 : 1;   // a vendor payment debits payables; a receipt credits receivables
        var control = sale ? M.Receivables(contact) : M.Payables(contact);
        d.Lines.Add(J(control.Id, s * aLcy, memo));
        (d.Lines[^1].AccType, d.Lines[^1].AccNo) = (sale ? LineAccountType.Customer : LineAccountType.Vendor, contact.Name);
        d.Lines[^1].AmountFcy = s * a;
        foreach (var (w, p) in wht)
        {
            if (p.Rep.AccountId == 0) throw new ArgumentException(L.T("The allocation line of withholding tax {0} has no account", w.Code));
            d.Lines.Add(J(p.Rep.AccountId, -s * p.Amount, L.T("Withholding tax {0} ({1} {2})", w.Code, w.ReturnForm, w.RevenueType)));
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
        var txn = Entries.OfDoc(d.Id).First().TransactionNo;
        foreach (var (w, p) in wht)
        {
            var cert = sale ? "" : WhtEntries.LastOfTransaction(txn, w.Id)?.CertificateNo
                ?? $"{w.ReturnForm}-{r.Date:yyyyMM}-{WhtEntries.PurchaseCertificateCount(w.ReturnForm, r.Date.Year, r.Date.Month) + 1:000}";
            WhtEntries.Add(new WhtEntry
            {
                No = WhtEntries.NextNo, Date = r.Date, DocNo = d.No, InvoiceNo = inv.No, Type = sale ? WhtEntryType.Sale : WhtEntryType.Purchase,
                ContactId = contact.Id, VatRegNo = contact.VatRegNo, TaxId = w.Id, TaxCode = w.Code, RevenueType = w.RevenueType,
                ReturnForm = sale ? L.T("Withheld") : w.ReturnForm, Base = p.Base, Percent = w.Rate * 100, Amount = p.Amount, AccountId = p.Rep.AccountId,
                RepIndex = p.Index, Tags = p.Rep.Tags.ToList(), CertificateNo = cert, TransactionNo = txn
            });
        }
        return d;
    });

    /// Direct customer receipt or vendor payment voucher (supports prepayment, single-document or multi-entry application, and FX).
    public GlDoc PostDirectPayment(DirectPaymentReq r) => Atomic(() =>
    {
        if (r.Amount <= 0) throw new ArgumentException(L.T("Receipt/payment amount must be greater than 0"));
        var side = CvText.ParseSide(r.Side);
        var contact = M.Contacts.ByNameOrCode(r.Contact)
            ?? throw new ArgumentException(L.T("{0} not found: {1}", side.Text(), r.Contact));
        if (side == CvSide.Customer && !contact.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", contact.Name));
        if (side == CvSide.Vendor && !contact.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", contact.Name));
        var bank = Bank(r.Bank);
        var cur = r.CurrencyCode ?? contact.Currency;
        if (cur != "") Cur(cur);
        if (bank.Currency != "" && bank.Currency != cur)
            throw new ArgumentException(L.T("Bank account {0} is a {1} account and cannot post a {2} receipt/payment", bank.Code, bank.Currency, Show(cur)));

        var targets = new List<ApplyTarget>();
        if (r.AppliesToDocNo is { Length: > 0 } docNo)
        {
            var o = CvEntries.OfParty(side, contact.Id).FirstOrDefault(e => e.Open && e.DocNo == docNo)
                ?? throw new ArgumentException(L.T("{0} has no open document {1}", contact.Name, docNo));
            targets.Add(new ApplyTarget(o));
        }
        if (r.AppliesToEntries is { Count: > 0 } nos)
            foreach (var no in nos)
            {
                var o = Cv(side, no);
                if (o.ContactId != contact.Id || !o.Open) throw new ArgumentException(L.T("{0} entry #{1} is not an open entry of {2}", side.Text(), no, contact.Name));
                targets.Add(new ApplyTarget(o));
            }
        if (targets.Count == 0 && contact.ApplyToOldest)
            targets.AddRange(CvEntries.OfParty(side, contact.Id).Where(e => e.Open && e.Currency == cur
                && Math.Sign(e.Remaining) == (side == CvSide.Customer ? 1 : -1)).OrderBy(e => e.DueDate).ThenBy(e => e.No).Select(e => new ApplyTarget(e)));

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.ContactId = ContactId.From(contact.Id);
        d.Origin = side == CvSide.Customer ? L.T("Receipt voucher {0}", contact.Name) : L.T("Payment voucher {0}", contact.Name);
        d.Currency = cur;
        d.EnteredRate = EnteredRate(r.CurrencyRate, cur);
        d.Rate = DocRate(cur, r.Date, d.EnteredRate);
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

    /// Receipt / payment document with lines: one bank account, one currency, one posted document. Each line is a customer (receipt document) or
    /// vendor (payment document) payment, written like PostDirectPayment writes one (receivables / payables line, a payment ledger entry
    /// in the document's currency, applied to the entries the line names (apply to), else - the party set to apply automatically to the oldest - to its
    /// oldest open entries), or an amount straight to a G/L account the accountant chose (no tax). The bank account gets ONE
    /// line, the total, so one bank ledger entry. An apply to that the engine refuses fails the whole posting.
    /// EntryNos: the ledger entry each line wrote (0 on an account line), in line order.
    public PaymentVoucherPosted PostPaymentVoucher(PaymentVoucherReq r) => Atomic(() =>
    {
        if (r.Lines.Count == 0) throw new ArgumentException(L.T("At least one line is required"));
        var bank = Bank(r.Bank);
        var cur = r.CurrencyCode ?? bank.Currency;
        if (cur != "") Cur(cur);
        if (bank.Currency != "" && bank.Currency != cur)
            throw new ArgumentException(L.T("Bank account {0} is a {1} account and cannot post a {2} receipt/payment", bank.Code, bank.Currency, Show(cur)));
        if (r.ReasonCode != null && M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        var partySide = r.Receipt ? CvSide.Customer : CvSide.Vendor;
        var table = r.Receipt ? L.T("Receipt document") : L.T("Payment document");

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.Currency = cur;
        d.EnteredRate = EnteredRate(r.CurrencyRate, cur);
        d.Rate = DocRate(cur, r.Date, d.EnteredRate);
        d.ExtDocNo = r.ExtDocNo ?? "";
        d.ReasonCode = r.ReasonCode;
        d.DocumentDate = DocDate(r.DocumentDate, r.Date);
        var s = r.Receipt ? -1 : 1; // a receipt credits AR / the account and debits the bank; a payment the other way round

        // 1. The lines: a party line as the direct payment writes it, an account line as a plain amount.
        var parties = new List<(int Index, Contact Contact, Cell Control, decimal A, decimal ALcy, string Memo, List<ApplyEntryReq>? Applies)>();
        decimal totalA = 0, totalLcy = 0;
        foreach (var (l, n) in r.Lines.Select((l, i) => (l, i + 1)))
        {
            if (l.Amount <= 0) throw new ArgumentException(L.T("Line {0}: amount must be greater than 0", n));
            var a = RoundIn(cur, l.Amount);
            var aLcy = ToLcy(a, d.Rate);
            totalA += a;
            totalLcy += aLcy;
            if (l.Side is { } side)
            {
                if (side != partySide) throw new ArgumentException(L.T("Line {0}: a customer/vendor line of a {1} can only be {2}", n, table, partySide.Text()));
                var contact = M.Contacts.ByNameOrCode(l.Code)
                    ?? throw new ArgumentException(L.T("Line {0}: {1} not found: {2}", n, side.Text(), l.Code));
                if (side == CvSide.Customer && !contact.IsCustomer) throw new ArgumentException(L.T("Line {0}: {1} is not a customer", n, contact.Name));
                if (side == CvSide.Vendor && !contact.IsVendor) throw new ArgumentException(L.T("Line {0}: {1} is not a vendor", n, contact.Name));
                var control = side == CvSide.Customer ? M.Receivables(contact) : M.Payables(contact);
                var memo = l.Description ?? r.Description ?? $"{table} {contact.Name}";
                // The party's own department / project when the line has none (the direct payment gets them through its document's party).
                var cd = ContactDims.Get(contact.Id);
                d.Lines.Add(new GlLine
                {
                    AccountId = AccountId.From(control.Id), Debit = s * aLcy > 0 ? s * aLcy : 0, Credit = s * aLcy < 0 ? -s * aLcy : 0,
                    Memo = memo, Dept = l.Dept ?? cd.Dept, Project = l.Project ?? cd.Project, ReasonCode = r.ReasonCode,
                    AccType = side == CvSide.Customer ? LineAccountType.Customer : LineAccountType.Vendor, AccNo = contact.Name, AmountFcy = s * a
                });
                parties.Add((n - 1, contact, control, a, aLcy, memo, l.AppliesTo));
            }
            else
            {
                if (string.IsNullOrWhiteSpace(l.Code)) throw new ArgumentException(L.T("Line {0}: select an account", n));
                if (l.AppliesTo is { Count: > 0 }) throw new ArgumentException(L.T("Line {0}: account lines cannot be applied", n));
                var accId = M.AccByCode(l.Code);
                if (BankOfAccount(accId) is { } ba)
                    throw new ArgumentException(L.T("Line {0}: account {1} belongs to bank account {2}: use a transfer voucher to move money between bank accounts", n, M.AccLabel(accId), ba.Code));
                if (InfoOf(accId).Type != AccType.Posting) throw new ArgumentException(L.T("Line {0}: account {1} is not a posting account", n, M.AccLabel(accId)));
                CheckDirectPosting(accId);
                d.Lines.Add(new GlLine
                {
                    AccountId = AccountId.From(accId), Debit = s * aLcy > 0 ? s * aLcy : 0, Credit = s * aLcy < 0 ? -s * aLcy : 0,
                    Memo = l.Description ?? r.Description ?? table, Dept = l.Dept, Project = l.Project, ReasonCode = r.ReasonCode,
                    AccType = LineAccountType.GL, AccNo = M.Code(accId), AmountFcy = s * a
                });
            }
        }

        // One party on the whole document: it is the document's party, as on the direct payment.
        var only = parties.Select(p => p.Contact).DistinctBy(c => c.Id).ToList();
        if (only.Count == 1) d.ContactId = ContactId.From(only[0].Id);
        d.Origin = only.Count == 1 ? $"{table} {only[0].Name}" : table;

        // 2. The bank: one line for the total (in the bank's currency on its bank ledger entry).
        // Department / project only when every line has the same.
        var depts = d.Lines.Select(x => x.Dept).Distinct().ToList();
        var projects = d.Lines.Select(x => x.Project).Distinct().ToList();
        d.Lines.Add(new GlLine
        {
            AccountId = AccountId.From(bank.AccountId), Debit = -s * totalLcy > 0 ? -s * totalLcy : 0, Credit = -s * totalLcy < 0 ? s * totalLcy : 0,
            Memo = r.Description ?? d.Origin, Dept = depts.Count == 1 ? depts[0] : null, Project = projects.Count == 1 ? projects[0] : null,
            ReasonCode = r.ReasonCode,
            BankAccountId = BankAccountId.From(bank.Id), BankCode = bank.Code, BankAmount = bank.Currency == "" ? -s * totalLcy : -s * totalA,
            AccType = LineAccountType.Bank, AccNo = bank.Code
        });

        // 3. After the lines: each party line's payment entry, applied to the entries the line names (apply to), each up to its
        // amount; a line naming none is applied to the oldest open entries when its party says so.
        var entryNos = new int[r.Lines.Count];
        _hook = doc =>
        {
            foreach (var p in parties)
            {
                var n = NewCv(partySide, doc, p.Contact, CvDocType.Payment, s * p.A, s * p.ALcy, p.Control, p.Memo);
                entryNos[p.Index] = n.No;
                if (p.Applies is { Count: > 0 } chosen)
                {
                    // The engine checks each entry (this party's, same currency, open, posted on or before the date).
                    ApplySet(doc, n, chosen.Select(x => new ApplyTarget(Cv(partySide, x.EntryNo), x.Amount)).ToList(), r.Date, NextApplicationNo());
                    continue;
                }
                if (!p.Contact.ApplyToOldest) continue;
                var targets = CvEntries.OfParty(partySide, p.Contact.Id).Where(e => e.Open && e.Currency == cur
                    && Math.Sign(e.Remaining) == (partySide == CvSide.Customer ? 1 : -1)).OrderBy(e => e.DueDate).ThenBy(e => e.No)
                    .Select(e => new ApplyTarget(e)).ToList();
                if (targets.Count > 0) ApplySet(doc, n, targets, r.Date, NextApplicationNo());
            }
        };
        if (Post(d) is { } err) throw new ArgumentException(err);
        return new PaymentVoucherPosted(d, entryNos);
    });

    /// Direct G/L expense bill (vendor) or non-item invoice (customer), writing the G/L entries and AR/AP ledger entry.
    public GlDoc PostDirectBill(DirectBillReq r) => Atomic(() =>
    {
        if (r.Amount <= 0) throw new ArgumentException(L.T("Amount must be greater than 0"));
        var side = CvText.ParseSide(r.Side);
        var contact = M.Contacts.ByNameOrCode(r.Contact)
            ?? throw new ArgumentException(L.T("{0} not found: {1}", side.Text(), r.Contact));
        var accId = M.AccByCode(r.Account);
        if (InfoOf(accId).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", r.Account));
        var cur = r.CurrencyCode ?? contact.Currency;
        if (cur != "") Cur(cur);

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.ContactId = ContactId.From(contact.Id);
        d.ExtDocNo = r.ExternalDocNo ?? "";
        d.Origin = side == CvSide.Vendor ? L.T("Expense bill {0}", contact.Name) : L.T("Expense invoice {0}", contact.Name);
        d.Currency = cur;
        d.EnteredRate = EnteredRate(r.CurrencyRate, cur);
        d.Rate = DocRate(cur, r.Date, d.EnteredRate);
        d.PaymentTerms = contact.PaymentTerms;
        d.Dept = r.Dept;
        d.Project = r.Project;
        d.ReasonCode = r.ReasonCode;
        d.DocumentDate = DocDate(r.DocumentDate, r.Date);
        d.Salesperson = PersonCode(M, r.Salesperson);

        DateTime? due = r.DueDate;
        DateTime? discDate = null;
        decimal discPct = 0;
        if (due == null && Terms(contact.PaymentTerms) is { } t)
        {
            var from = d.DocumentDate ?? r.Date;
            due = DateFormula.Calc(t.DueDateCalc, from);
            if (t.DiscountPct != 0) { discDate = DateFormula.Calc(t.DiscountDateCalc, from); discPct = t.DiscountPct; }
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

    /// Work Date: book today, kept inside the allowed posting period (the pages' default "as of" date).
    public DateTime WorkDate => Today() > AllowTo ? AllowTo : Today() < AllowFrom ? AllowFrom : Today();
}
