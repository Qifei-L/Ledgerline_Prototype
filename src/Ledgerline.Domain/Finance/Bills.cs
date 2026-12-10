using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Expense document (vendor bill / customer non-item invoice) with several G/L lines and taxes, its cancellation, and Update Document
// for posted invoices (BC: Purchase Invoice with G/L Account lines, Cancel / Correct, Update Document).

public enum BillDocType { Invoice, CreditMemo }

/// A bill line: G/L account, amount and the taxes the accountant picked (VAT and / or WHT codes, including Full Tax & Reverse Charge).
public record BillLineReq(string Account, decimal Amount, List<string>? Taxes = null, string? Description = null,
    string? Dept = null, string? Project = null, decimal? VatBaseAmount = null);
/// AmountsIncludeTax: the line amounts include VAT (as on a receipt); otherwise VAT is added on top.
/// WHT on a vendor bill is withheld when the bill is paid (as on a purchase invoice).
public record BillReq(string Side, string Contact, DateTime Date, List<BillLineReq> Lines, string? DocType = null,
    bool AmountsIncludeTax = false, string? CurrencyCode = null, DateTime? DueDate = null, string? ExternalDocNo = null,
    string? Description = null, string? Dept = null, string? Project = null, string? ReasonCode = null, DateTime? DocumentDate = null,
    decimal? CurrencyRate = null, string? Salesperson = null, DocAddress? ShipTo = null, DocAddress? BillTo = null,
    Dictionary<string, decimal>? ParallelRates = null, string? PartyGroup = null);
/// BC Update Document: the fields of a posted invoice that can still change (and its open ledger entry with them).
public record UpdateDocReq(string? ExternalDocNo = null, DateTime? DueDate = null, DateTime? PmtDiscountDate = null);
public record CancelReq(DateTime? Date = null, string? ReasonCode = null);

public partial class GlBook
{
    static string BillOrigin => L.T("Expense bill");
    static string CustBillOrigin => L.T("Expense invoice");
    static string BillCreditOrigin => L.T("Expense bill credit");
    static string CustBillCreditOrigin => L.T("Expense invoice credit");

    /// A bill posted by PostBill / PostDirectBill (a journal document with a customer / vendor ledger entry).
    public static bool IsBill(GlDoc d) => d.Kind == GlKind.Journal && (L.StartsWithText(d.Origin, "Expense bill") || L.StartsWithText(d.Origin, "Expense invoice"));
    public static bool IsCustomerBill(GlDoc d) => d.Kind == GlKind.Journal && L.StartsWithText(d.Origin, "Expense invoice");

    /// Post a bill: each line's net amount to its account, VAT through the tax engine, the gross to receivables / payables
    /// and one customer / vendor ledger entry. Credit memo = the same with the signs turned.
    public GlDoc PostBill(BillReq r) => Atomic(() =>
    {
        var side = CvText.ParseSide(r.Side);
        var type = r.DocType switch
        {
            null or "invoice" => BillDocType.Invoice,
            "credit" or "creditMemo" => BillDocType.CreditMemo,
            _ => throw new ArgumentException(L.T("Unknown document type: {0} (invoice / credit)", r.DocType))
        };
        var contact = M.Contacts.ByNameOrCode(r.Contact)
            ?? throw new ArgumentException(L.T("{0} not found: {1}", side.Text(), r.Contact));
        if (side == CvSide.Customer && !contact.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", contact.Name));
        if (side == CvSide.Vendor && !contact.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", contact.Name));
        if (r.Lines.Count == 0) throw new ArgumentException(L.T("The expense document has no lines"));
        var cur = r.CurrencyCode ?? contact.Currency;
        if (cur != "") Cur(cur);
        var use = side == CvSide.Customer ? TaxUse.Sale : TaxUse.Purchase;
        var pt = side == CvSide.Customer ? VatEntryType.Sale : VatEntryType.Purchase;

        var d = NewDoc(GlKind.Journal, r.Date);
        d.ContactId = ContactId.From(contact.Id);
        d.ExtDocNo = r.ExternalDocNo ?? "";
        d.DocumentDate = DocDate(r.DocumentDate, r.Date);
        d.Salesperson = PersonCode(M, r.Salesperson);
        d.ShipTo = AddressText(r.ShipTo); d.BillTo = AddressText(r.BillTo);
        d.Origin = (side, type) switch
        {
            (CvSide.Vendor, BillDocType.Invoice) => $"{BillOrigin} {contact.Name}",
            (CvSide.Customer, BillDocType.Invoice) => $"{CustBillOrigin} {contact.Name}",
            (CvSide.Vendor, _) => $"{BillCreditOrigin} {contact.Name}",
            _ => $"{CustBillCreditOrigin} {contact.Name}"
        };
        d.Currency = cur;
        d.EnteredRate = EnteredRate(r.CurrencyRate, cur);
        d.Rate = DocRate(cur, r.Date, d.EnteredRate);
        d.ParallelRates = ParallelRatesOf(M, r.ParallelRates);
        d.PaymentTerms = contact.PaymentTerms;
        d.Dept = r.Dept; d.Project = r.Project; d.ReasonCode = r.ReasonCode;
        // The customer / vendor posting group changed on the document (only account lines, the general business posting group is not used): the receivable / payable and the party entry both follow it.
        d.PartyGroup = GlOps.DocGroups(M, contact, side == CvSide.Customer, null, r.PartyGroup).Party;
        contact = M.PostingContact(d)!;

        // Signs: a customer invoice debits receivables, a vendor bill credits payables; a credit memo the other way.
        var s = (side == CvSide.Customer ? 1 : -1) * (type == BillDocType.Invoice ? 1 : -1);
        decimal total = 0, totalF = 0;
        foreach (var l in r.Lines)
        {
            if (l.Amount <= 0) throw new ArgumentException(L.T("Line amount must be greater than 0"));
            var accId = M.AccByCode(l.Account);
            if (InfoOf(accId).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", l.Account));
            var taxes = (l.Taxes ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => M.TaxByCode(x.Trim())).DistinctBy(t => t.Id).ToList();
            foreach (var t in taxes)
            {
                if (t.Blocked) throw new ArgumentException(L.T("Tax {0} is frozen", t.Code));
                if (!t.Repartition.Any(x => x.Use == use)) throw new ArgumentException(L.T("Tax {0} has no split line for {1}", t.Code, use.Text()));
            }
            var vat = taxes.Where(t => !t.IsWithholding).ToList();
            var amountF = RoundIn(cur, l.Amount);
            decimal grossF, netF, gross, net;
            decimal? vatBaseLcy = l.VatBaseAmount is decimal vb ? (cur == "" ? RoundLcy(vb) : ToLcy(RoundIn(cur, vb), d.Rate)) : null;

            if (vat.Count == 0)
            {
                grossF = netF = amountF;
                gross = net = cur == "" ? amountF : ToLcy(amountF, d.Rate);
            }
            else if (vat.Any(t => t.AmountType == TaxAmountType.FullTax))
            {
                // Full VAT line: entire amount is VAT; base comes from VatBaseAmount
                grossF = amountF;
                netF = 0m;
                gross = cur == "" ? amountF : ToLcy(amountF, d.Rate);
                net = 0m;
            }
            else if (r.AmountsIncludeTax)
            {
                grossF = amountF;
                using (Money.Scope(DecimalsOf(cur)))
                    netF = TaxEngine.ComputeAll(vat, use, TaxDoc.Invoice, grossF, 1, amountIncludesTax: true).NetAmount;
                gross = cur == "" ? grossF : ToLcy(grossF, d.Rate);
                net = cur == "" ? netF : ToLcy(netF, d.Rate);
            }
            else
            {
                // Tax on top of net (works for normal VAT, reverse charge where Charged = 0, and foreign currency!)
                netF = amountF;
                decimal chargedF;
                using (Money.Scope(DecimalsOf(cur)))
                    chargedF = TaxEngine.ComputeAll(vat, use, TaxDoc.Invoice, netF, 1).Charged;
                grossF = RoundIn(cur, netF + chargedF);
                gross = cur == "" ? grossF : ToLcy(grossF, d.Rate);
                net = cur == "" ? netF : ToLcy(netF, d.Rate);
                if (cur == "" && chargedF != 0m)
                {
                    var back = TaxEngine.ComputeAll(vat, use, TaxDoc.Invoice, gross, 1, amountIncludesTax: true).NetAmount;
                    if (back != net) throw new ArgumentException(L.T("On line {0} the tax amount is off by one cent when recomputed ({1:N2} → {2:N2}); enter amounts including tax instead", l.Account, net, back));
                }
            }
            var dmc = -s * gross; // the line's side is opposite to receivables / payables
            d.Lines.Add(new GlLine
            {
                AccountId = AccountId.From(accId), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0,
                Memo = l.Description ?? r.Description ?? d.Origin, Dept = l.Dept ?? r.Dept, Project = l.Project ?? r.Project, ReasonCode = r.ReasonCode,
                AccType = LineAccountType.GL, AccNo = M.Code(accId),
                VatPostingType = vat.Count > 0 ? pt : null,
                VatBaseOnLine = vatBaseLcy,
                // All the line's taxes stay on it: the journal posting computes VAT (including full tax & reverse charge); WHT is read from here at payment.
                TaxIds = taxes.Select(t => t.Id).ToList(),
                NetAmount = net,
                AmountFcy = cur == "" ? null : -s * grossF
            });
            total += gross;
            totalF += grossF;
        }
        var control = side == CvSide.Customer ? M.Receivables(contact) : M.Payables(contact);
        var memo = r.Description ?? d.Origin;
        var c = s * total;
        d.Lines.Add(new GlLine
        {
            AccountId = AccountId.From(control.Id), Debit = c > 0 ? c : 0, Credit = c < 0 ? -c : 0, Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            AccType = side == CvSide.Customer ? LineAccountType.Customer : LineAccountType.Vendor, AccNo = contact.Name,
            AmountFcy = cur == "" ? null : s * totalF
        });

        DateTime? due = r.DueDate, discDate = null;
        decimal discPct = 0;
        if (type == BillDocType.Invoice && due == null && Terms(contact.PaymentTerms) is { } t2)
        {
            var from = d.DocumentDate ?? r.Date;
            due = DateFormula.Calc(t2.DueDateCalc, from);
            if (t2.DiscountPct != 0) { discDate = DateFormula.Calc(t2.DiscountDateCalc, from); discPct = t2.DiscountPct; }
        }
        d.DueDate = due; d.PmtDiscDate = discDate; d.PmtDiscPct = discPct;
        var cvType = type == BillDocType.Invoice ? CvDocType.Invoice : CvDocType.CreditMemo;
        _hook = doc => NewCv(side, doc, contact, cvType, s * totalF, s * total, control, memo, due, discDate, discPct);
        if (Post(d) is { } err) throw new ArgumentException(err);
        return d;
    });

    /// Cancel a posted bill (BC: Cancel): a credit memo with the same lines, applied to the bill's open entry.
    public GlDoc CancelBill(string no, CancelReq? r) => Atomic(() =>
    {
        var orig = Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (!IsBill(orig) || !orig.Posted) throw new ArgumentException(L.T("{0} is not a posted expense document", no));
        if (L.StartsWithText(orig.Origin, "Expense bill credit", "Expense invoice credit")) throw new ArgumentException(L.T("{0} is itself a credit memo", no));
        if (CorrectedBy(orig) is { } by) throw new ArgumentException(L.T("{0} has already been cancelled by {1}", no, by.No));
        var side = IsCustomerBill(orig) ? CvSide.Customer : CvSide.Vendor;
        var entry = CvEntries.OfDoc(orig.Id, orig.No, side).FirstOrDefault()
            ?? throw new ArgumentException(L.T("{0} has no {1} ledger entry", no, side.Text()));
        if (Math.Abs(entry.Remaining) != Math.Abs(entry.Amount)) throw new ArgumentException(L.T("{0} has already been applied (remaining {1:N2}); reverse the application before cancelling", no, entry.Remaining));
        var contact = M.ContactById(orig.ContactId)!;
        var lines = orig.Lines.Where(l => l.AccType == LineAccountType.GL).Select(l =>
        {
            var lcyAmt = Math.Abs(l.Debit - l.Credit);
            var docAmt = orig.Currency == "" ? lcyAmt : RoundIn(orig.Currency, lcyAmt / orig.Rate);
            return new BillLineReq(
                M.Code(l.AccountId)!, docAmt, l.TaxIds.Select(id => M.Tax(id)!.Code).ToList(), L.T("Cancel {0}", orig.No), l.Dept, l.Project,
                l.VatBaseOnLine is decimal vb ? (orig.Currency == "" ? vb : RoundIn(orig.Currency, vb / orig.Rate)) : null);
        }).ToList();
        var cm = PostBill(new BillReq(side == CvSide.Customer ? "customer" : "vendor", contact.Name, r?.Date ?? orig.Date, lines, "credit",
            AmountsIncludeTax: true, CurrencyCode: orig.Currency, ExternalDocNo: orig.ExtDocNo == "" ? null : orig.ExtDocNo,
            Description: L.T("Cancel {0}", orig.No), Dept: orig.Dept, Project: orig.Project, ReasonCode: r?.ReasonCode, CurrencyRate: orig.EnteredRate, Salesperson: orig.Salesperson, ShipTo: orig.ShipTo, BillTo: orig.BillTo,
            ParallelRates: orig.ParallelRates, PartyGroup: orig.PartyGroup));
        cm.AppliesToDocId = DocId.From(orig.Id);
        var e = CvEntries.OfDoc(cm.Id, cm.No, side).First();
        ApplySet(cm, e, [new ApplyTarget(entry)], cm.Date, NextApplicationNo());
        return cm;
    });

    /// BC Update Document: external document no., due date and payment discount date of a posted invoice / bill, carried
    /// to its customer / vendor ledger entry while it is open. Amounts, accounts and dates that posted never change.
    public GlDoc UpdateDocument(string no, UpdateDocReq r)
    {
        var d = Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (!d.Posted) throw new ArgumentException(L.T("{0} is not posted yet", no));
        var entries = CvEntries.OfDoc(d.Id, d.No).ToList();
        if (entries.Count == 0) throw new ArgumentException(L.T("{0} is not an invoice or expense document: no fields to update", no));
        if ((r.DueDate != null || r.PmtDiscountDate != null) && entries.Any(e => !e.Open))
            throw new ArgumentException(L.T("{0} is already settled: due date and discount date can no longer be changed", no));
        if (r.PmtDiscountDate is { } pd && pd < (d.DocumentDate ?? d.Date)) throw new ArgumentException(L.T("Payment discount date is before the document date"));
        if (r.DueDate is { } due && due < (d.DocumentDate ?? d.Date)) throw new ArgumentException(L.T("Due date is before the document date"));
        if (r.ExternalDocNo != null) { d.ExtDocNo = r.ExternalDocNo; foreach (var e in entries) e.ExtDocNo = r.ExternalDocNo; }
        if (r.DueDate is { } dd) { d.DueDate = dd; foreach (var e in entries) e.DueDate = dd; }
        if (r.PmtDiscountDate is { } p) { d.PmtDiscDate = p; foreach (var e in entries) e.PmtDiscDate = p; }
        _version++;
        return d;
    }
}

public static class BillOps
{
    /// BC Correct: cancel the posted invoice with a credit memo applied to it, and hand back a new invoice with the same
    /// lines to change and post. Item invoices only; a bill is cancelled and entered again.
    public static (GlDoc CreditMemo, DocReq NewInvoice) Correct(GlBook gl, string no, CancelReq? r)
    {
        var m = gl.M;
        var orig = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (orig.Kind is not (GlKind.SalesInvoice or GlKind.PurchaseInvoice)) throw new ArgumentException(L.T("{0} is not a sales or purchase invoice", no));
        if (orig.Lines.Any(l => l.ChargeNo != null)) throw new ArgumentException(L.T("{0} has item charge lines: this prototype does not correct such invoices", no));
        var cm = GlOps.Reverse(gl, no, new ReverseReq(r?.Date, null, r?.ReasonCode));
        var draft = new DocReq(orig.Kind == GlKind.SalesInvoice ? "sale" : "purchase", r?.Date ?? orig.Date,
            m.ContactById(orig.ContactId)?.Name, m.LocName(orig.LocationId), null,
            orig.Lines.Select(l => l.ItemId == 0 && l.AccountId != 0
                // A purchase invoice's G/L account line comes back as an account line (account, amount with its sign, taxes, description).
                ? new LineReq(null, l.Qty, l.Price, null, m.Code(l.AccountId), 0, 0, l.Memo == "" ? null : l.Memo,
                    l.Dept, l.Project, Taxes: l.TaxIds.Select(id => m.Tax(id)!.Code).ToList(), LineDiscountPct: l.LineDiscountPct)
                : new LineReq(m.ItemById(l.ItemId)!.Name, l.Qty, l.Price, null, null, 0, 0, null,
                l.Dept, l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry,
                Taxes: l.TaxIds.Select(id => m.Tax(id)!.Code).ToList(), LineDiscountPct: l.LineDiscountPct)).ToList(),
            orig.Dept, orig.Project, null, null, orig.Currency == "" ? null : orig.Currency, orig.PaymentTerms == "" ? null : orig.PaymentTerms,
            null, orig.ExtDocNo == "" ? null : orig.ExtDocNo, DocumentDate: orig.DocumentDate, CurrencyRate: orig.EnteredRate,
            PricesIncludeTax: orig.PricesIncludeTax, Salesperson: orig.Salesperson, ShipTo: orig.ShipTo, BillTo: orig.BillTo,
            ParallelRates: orig.ParallelRates, GenBus: orig.GenBus, PartyGroup: orig.PartyGroup);
        return (cm, draft);
    }
}
