using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Type of a tax entry. Settlement entries are written by Calc. and Post VAT Settlement.
public enum VatEntryType { Purchase, Sale, Settlement }

public enum VatPeriodStatus { Open, Submitted, Closed }
public enum VatReturnStatus { Open, Released, Submitted }

public static class VatText
{
    public static string Text(this VatEntryType t) => t switch { VatEntryType.Sale => L.T("Sales"), VatEntryType.Purchase => L.T("Purchases"), _ => L.T("Settlement") };
    public static string Text(this VatPeriodStatus s) => s switch { VatPeriodStatus.Submitted => L.T("Submitted"), VatPeriodStatus.Closed => L.T("Closed"), _ => L.T("On") };
    public static string Text(this VatReturnStatus s) => s switch { VatReturnStatus.Released => L.T("Released"), VatReturnStatus.Submitted => L.T("Submitted"), _ => L.T("Open") };

    public static VatEntryType? ParsePostingType(string? s) => L.Norm(s) switch
    {
        null or "" => null,
        "sale" or "sales" or "Sales" => VatEntryType.Sale,
        "purchase" or "Purchases" => VatEntryType.Purchase,
        _ => throw new ArgumentException(L.T("Unknown posting type: {0} (sale / purchase)", s))
    };
}

/// Tax / VAT Entry: appended at posting, one per document, tax and repartition line.
/// Amounts carry the G/L sign: sales tax is negative (credit), purchase tax positive.
/// Carries immutable TaxId + live TaxCode and report Tags.
public class VatEntry
{
    public int No { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime VatDate { get; set; }
    public int DocId { get; set; }
    public string DocNo { get; set; } = "";
    public string DocType { get; set; } = "";
    public VatEntryType Type { get; set; }
    /// Tax base / tax amount / non-deductible tax
    public decimal Base { get; set; }
    public decimal Amount { get; set; }
    public decimal NonDeductible { get; set; }
    /// Transaction currency (blank = LCY) and tax base / tax amount / non-deductible tax in it (a foreign-currency document's tax lines): what the parallel
    /// amounts are translated from, as a G/L line's AmountFcy is.
    public string Currency { get; set; } = "";
    public decimal BaseFcy { get; set; }
    public decimal AmountFcy { get; set; }
    public decimal NonDeductibleFcy { get; set; }
    /// Parallel-currency amounts: tax base / tax amount / non-deductible tax in each parallel currency of the book, by slot, same sign as the LCY amounts;
    /// missing = 0. Translated at posting as the G/L lines are, each at its own date's rate (Parallel.cs).
    public Dictionary<int, decimal>? ParBase { get; set; }
    public Dictionary<int, decimal>? ParAmount { get; set; }
    public Dictionary<int, decimal>? ParNonDeductible { get; set; }
    public int TaxId { get; set; }
    public string TaxCode { get; set; } = "";
    public string TaxName { get; set; } = "";
    public TaxAmountType AmountType { get; set; }
    /// Which repartition line and its report tags.
    public int RepIndex { get; set; }
    public List<string> Tags { get; set; } = new();
    /// Contact and VAT registration no.
    public int ContactId { get; set; }
    public string VatRegNo { get; set; } = "";
    /// G/L account the tax posted to (or unrealized account when pending).
    public int AccountId { get; set; }
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    /// Unrealized base / amount waiting for realization (payment or tax payment).
    public decimal UnrealizedBase { get; set; }
    public decimal UnrealizedAmount { get; set; }
    public decimal RemainingUnrealizedBase { get; set; }
    public decimal RemainingUnrealizedAmount { get; set; }
    public int RealAccountId { get; set; }
    public bool RealNonDeductible { get; set; }
    public int UnrealizedEntryNo { get; set; }
    /// Tax-payment form (e.g. PP36) that closes this owed tax entry.
    public string PaidWith { get; set; } = "";
    public int CvApplicationNo { get; set; }
    public bool Closed { get; set; }
    public int ClosedByNo { get; set; }
    public bool Reversed { get; set; }
    public int ReversedByNo { get; set; }
    public int ReversalOfNo { get; set; }

    public bool IsUnrealized => UnrealizedAmount != 0 || UnrealizedBase != 0;
    /// Tax base / tax amount / non-deductible tax in one parallel currency.
    public decimal Par(VatAmountType t, int slot) =>
        (t switch { VatAmountType.Base => ParBase, VatAmountType.NonDeductible => ParNonDeductible, _ => ParAmount })?.GetValueOrDefault(slot) ?? 0;
    public VatEntry Copy() { var c = (VatEntry)MemberwiseClone(); c.Tags = Tags.ToList(); return c; }
}

/// Tax Return Period.
public class VatReturnPeriod
{
    public string No { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public DateTime Due { get; set; }
    public VatPeriodStatus Status { get; set; }
    public string? ReturnNo { get; set; }
}

/// Tax Return.
public class VatReturn
{
    public string No { get; set; } = "";
    public string PeriodNo { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Template { get; set; } = "";
    public string Statement { get; set; } = "";
    public string Selection { get; set; } = "all";
    public VatReturnStatus Status { get; set; }
    public DateTime? SuggestedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; } = 1;
    public DateTime? RateDate { get; set; }
    public string RateSource { get; set; } = "";
    public List<VatReturnLine> Lines { get; set; } = new();
}

public class VatReturnLine
{
    public string BoxNo { get; set; } = "";
    public string RowNo { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
}

public record VatStmtRow(VatStatementLine Line, decimal? Amount);
public record VatDraft(VatEntryType Type, Tax Tax, decimal Base, decimal Amount, decimal NonDeductible, int AccountId, int RepIndex, List<string> Tags,
    decimal UnrealBase = 0, decimal UnrealAmount = 0, int RealAccountId = 0, bool RealNonDeductible = false, string PaidWith = "");
public record SettleLine(int AccountId, int TaxId, string TaxCode, VatEntryType Type, TaxAmountType AmountType, decimal Base, decimal Amount, int Count);
public record SettleResult(List<SettleLine> Lines, decimal NetPayable, GlRegister? Register, string DocNo);
public record TaxPaymentReq(string Form, DateTime From, DateTime To, DateTime Date, string? Bank = null, string? DocNo = null);

public partial class GlBook
{
    public Ledgerline.Domain.Tables.IVatTable VatEntries { get; private set; } = new Ledgerline.Domain.Tables.MemVatTable();
    public Tables.IVatPeriodTable VatPeriods { get; private set; } = new Tables.MemVatPeriodTable();
    public Tables.IVatReturnTable VatReturns { get; private set; } = new Tables.MemVatReturnTable();

    DateTime Now => BookNow;

    /// Display code of a VAT entry (reads live Tax.Code via TaxId so renaming a Tax Code reflects everywhere).
    public string TaxCodeOf(VatEntry v) => v.TaxId != 0 ? (M.Tax(v.TaxId)?.Code ?? v.TaxCode) : v.TaxCode;

    // ---------- posting ----------
    public void CheckVatPeriod(DateTime vatDate)
    {
        var p = VatPeriods.ForDate(vatDate);
        if (p is { Status: VatPeriodStatus.Closed }) throw new ArgumentException(L.T("The return period {1} containing VAT date {0:yyyy-MM-dd} is closed; posting is no longer possible", vatDate, p.No));
    }

    /// A tax entry (merged into the transaction's entry with the same tax, account and repartition line). vatDate: a realization's
    /// date, which its G/L lines are posted on too. f: the same draft in the document's currency (a foreign-currency document).
    void AddVatEntry(GlDoc d, string docType, VatDraft v, DateTime? vatDate = null, VatDraft? f = null)
    {
        var c = M.ContactById(d.ContactId);
        var unreal = v.UnrealAmount != 0 || v.UnrealBase != 0;
        var cur = f != null ? d.Currency : "";
        var (fb, fa, fn) = f != null ? (f.Base, f.Amount, f.NonDeductible) : (v.Base, v.Amount, v.NonDeductible);
        var par = VatParallel(M.ParallelCurrencies, d, vatDate ?? d.Date, cur, (fb, fa, fn), (v.Base, v.Amount, v.NonDeductible));
        var last = VatEntries.OfTransaction(_txn).LastOrDefault(x => x.DocId == d.Id && x.DocNo == d.No && x.Type == v.Type
            && x.TaxId == v.Tax.Id && x.AccountId == v.AccountId && x.RepIndex == v.RepIndex && x.IsUnrealized == unreal && x.UnrealizedEntryNo == 0
            && x.Currency == cur);
        if (last != null)
        {
            Dirty(last);
            last.Base += v.Base; last.Amount += v.Amount; last.NonDeductible += v.NonDeductible;
            last.BaseFcy += fb; last.AmountFcy += fa; last.NonDeductibleFcy += fn;
            last.ParBase = ParPlus(last.ParBase, par.Base); last.ParAmount = ParPlus(last.ParAmount, par.Amount);
            last.ParNonDeductible = ParPlus(last.ParNonDeductible, par.NonDeductible);
            last.UnrealizedBase += v.UnrealBase; last.UnrealizedAmount += v.UnrealAmount;
            last.RemainingUnrealizedBase += v.UnrealBase; last.RemainingUnrealizedAmount += v.UnrealAmount;
            return;
        }
        VatEntries.Add(new VatEntry
        {
            No = VatEntries.NextNo, PostingDate = d.Date, VatDate = vatDate ?? d.VatDate ?? d.Date, DocId = d.Id, DocNo = d.No, DocType = docType,
            Type = v.Type, Base = v.Base, Amount = v.Amount, NonDeductible = v.NonDeductible,
            Currency = cur, BaseFcy = fb, AmountFcy = fa, NonDeductibleFcy = fn, ParBase = par.Base, ParAmount = par.Amount, ParNonDeductible = par.NonDeductible,
            TaxId = v.Tax.Id, TaxCode = v.Tax.Code, TaxName = v.Tax.Name, AmountType = v.Tax.AmountType,
            RepIndex = v.RepIndex, Tags = v.Tags.ToList(),
            UnrealizedBase = v.UnrealBase, UnrealizedAmount = v.UnrealAmount, RemainingUnrealizedBase = v.UnrealBase, RemainingUnrealizedAmount = v.UnrealAmount,
            RealAccountId = v.RealAccountId, RealNonDeductible = v.RealNonDeductible, PaidWith = v.PaidWith,
            ContactId = d.ContactId, VatRegNo = c?.VatRegNo ?? "", AccountId = v.AccountId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
        });
    }

    public static LineTaxResult LineTaxes(GlDoc d, IEnumerable<Tax> taxes, decimal amount, decimal qty = 1, decimal? fullTaxBase = null)
    {
        var use = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesDebitNote ? TaxUse.Sale : TaxUse.Purchase;
        var doc = d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo ? TaxDoc.CreditMemo : TaxDoc.Invoice;
        if (!d.PricesIncludeTax) return TaxEngine.ComputeAll(taxes, use, doc, amount, qty, fullTaxBase: fullTaxBase);
        var list = taxes.ToList();
        CheckIncludedTaxes(list);
        return TaxEngine.ComputeAll(list, use, doc, amount, qty, amountIncludesTax: true, fullTaxBase: fullTaxBase);
    }

    /// A document with prices including tax can only work back proportional taxes: fixed-amount tax and full-amount tax cannot be worked back out of a price including tax, and posting refuses them.
    public static void CheckIncludedTaxes(IEnumerable<Tax> taxes)
    {
        if (taxes.FirstOrDefault(t => t.AmountType is TaxAmountType.Fixed or TaxAmountType.FullTax) is { } bad)
            throw new ArgumentException(L.T("The prices on this document include tax: tax type {0} is {1} and cannot be backed out of a tax-inclusive price; change to prices excluding tax or use another tax type", bad.Code, bad.AmountType.Text()));
    }

    public static void Distribute(Tax t, TaxCalc c, int g, int lineAccount, string memo, List<(Cell Acc, decimal Amount, string Memo)> gl, List<VatDraft> vat)
    {
        var undo = c.Doc == TaxDoc.CreditMemo ? L.T("Rev.") : "";
        foreach (var p in c.Parts)
        {
            var r = p.Rep;
            var src = L.T("Tax type {0} · {1}{2} allocation line {3}", t.Code, c.Use.Text(), c.Doc.Text(), p.Index + 1);
            var what = r.Percent < 0 ? L.T("Tax payable (reverse charge)") : r.IsNonDeductible ? L.T("Non-deductible input tax") : c.Use == TaxUse.Sale ? L.T("Output tax") : L.T("Input tax");
            if (c.FullTax) what += L.T("(full tax)");
            var amt = g * p.Amount;
            var bas = g * p.Base;
            var paidWith = t.Trigger == TaxTrigger.TaxPayment && p.EntryType == VatEntryType.Sale ? t.TaxPaymentForm : "";
            if (t.Trigger != TaxTrigger.Invoice && r.Unrealized)
            {
                var interim = c.Use == TaxUse.Sale ? t.UnrealizedSalesAccountId : t.UnrealizedPurchAccountId;
                if (interim == 0) throw new ArgumentException(L.T("Tax type {0} has no {1} unrealized tax account", t.Code, c.Use.Text()));
                gl.Add((new Cell(interim, L.T("{0} · Unrealized", src)), amt, L.T("{0} {1}{2} (unrealized)", memo, undo, what)));
                vat.Add(new VatDraft(p.EntryType, t, 0, 0, 0, interim, p.Index, r.Tags, bas, amt, r.AccountId == 0 ? lineAccount : r.AccountId, r.IsNonDeductible, paidWith));
                continue;
            }
            if (r.IsNonDeductible)
            {
                if (r.AccountId != 0) gl.Add((new Cell(r.AccountId, src), amt, $"{memo} {undo}{what}"));
                vat.Add(new VatDraft(p.EntryType, t, bas, 0, amt, r.AccountId == 0 ? lineAccount : r.AccountId, p.Index, r.Tags));
                continue;
            }
            gl.Add((new Cell(r.AccountId, src), amt, $"{memo} {undo}{what}"));
            vat.Add(new VatDraft(p.EntryType, t, bas, amt, 0, r.AccountId, p.Index, r.Tags, PaidWith: paidWith));
        }
        if (c.Parts.Count == 0)
            vat.Add(new VatDraft(c.Use == TaxUse.Sale ? VatEntryType.Sale : VatEntryType.Purchase, t, g * c.Base, 0, 0, lineAccount, 0, []));
    }

    /// Post all invoice-time taxes on one sales / purchase document line.
    (decimal Charged, decimal IntoLine) PostLineTaxes(GlDoc d, GlLine l, Item item, LineTaxResult res, int lineAccount) =>
        PostLineTaxesCore(d, l, item.Name, item.Type == ItemType.Inventory, item.Id, res, lineAccount);

    /// Post all invoice-time taxes on a standalone G/L account line (Credit Memo / Debit Note).
    (decimal Charged, decimal IntoLine) PostAccountLineTaxes(GlDoc d, GlLine l, string label, LineTaxResult res, int lineAccount) =>
        PostLineTaxesCore(d, l, label, false, 0, res, lineAccount);

    (decimal Charged, decimal IntoLine) PostLineTaxesCore(GlDoc d, GlLine l, string label, bool isInventory, int itemId, LineTaxResult res, int lineAccount)
    {
        if (res.Calcs.Count == 0) return (0, 0);
        if (res.FullTax && isInventory)
            throw new ArgumentException(L.T("{0} is an inventory item and cannot use full tax", label));
        var g = d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote or GlKind.SalesCreditMemo ? 1 : -1;
        var gl = new List<(Cell Acc, decimal Amount, string Memo)>();
        var vat = new List<VatDraft>();
        foreach (var c in res.Calcs) Distribute(c.Tax, c, g, lineAccount, label, gl, vat);
        // A foreign-currency document: the same distribution in the document's currency gives each tax line its own amount in it.
        List<(Cell Acc, decimal Amount, string Memo)>? glF = null;
        List<VatDraft>? vatF = null;
        if (_calcF is { } calcF)
        {
            glF = new();
            vatF = new();
            foreach (var c in calcF.Calcs) Distribute(c.Tax, c, g, lineAccount, label, glF, vatF);
            if (glF.Count != gl.Count || glF.Where((x, i) => x.Acc.Id != gl[i].Acc.Id).Any()) glF = null;
            if (glF == null || vatF.Count != vat.Count || vatF.Where((x, i) => x.Tax.Id != vat[i].Tax.Id || x.AccountId != vat[i].AccountId).Any()) vatF = null;
        }
        for (var i = 0; i < gl.Count; i++) Gl(d, d.Date, gl[i].Acc, gl[i].Amount, gl[i].Memo, 0, itemId, l, glF?[i].Amount);
        for (var i = 0; i < vat.Count; i++) AddVatEntry(d, d.Kind.Text(), vat[i], null, vatF?[i]);
        return (res.Charged, res.IntoLine);
    }

    void CheckVatReversible(HashSet<int> txns)
    {
        foreach (var v in VatEntries.OfTransactions(txns).Where(v => v.Type != VatEntryType.Settlement))
        {
            if (v.Closed) throw new ArgumentException(L.T("Tax entry #{0} is already settled (settlement entry #{1}) and cannot be reversed", v.No, v.ClosedByNo));
            if (v.IsUnrealized && v.RemainingUnrealizedAmount != v.UnrealizedAmount) throw new ArgumentException(L.T("The unrealized tax of tax entry #{0} has been realized and cannot be reversed", v.No));
            if (v.UnrealizedEntryNo != 0) throw new ArgumentException(L.T("Tax entry #{0} is an entry that realizes unrealized tax and cannot be reversed on its own", v.No));
            CheckVatPeriod(v.VatDate);
        }
    }

    void ReverseVat(HashSet<int> txns)
    {
        foreach (var v in VatEntries.OfTransactions(txns).Where(v => v.Type != VatEntryType.Settlement && !v.Reversed).ToList())
        {
            var r = v.Copy();
            r.No = VatEntries.NextNo; r.Base = -v.Base; r.Amount = -v.Amount; r.NonDeductible = -v.NonDeductible;
            NegateFcyAndPar(r);
            r.UnrealizedBase = -v.UnrealizedBase; r.UnrealizedAmount = -v.UnrealizedAmount;
            r.RemainingUnrealizedBase = 0; r.RemainingUnrealizedAmount = 0; v.RemainingUnrealizedBase = 0; v.RemainingUnrealizedAmount = 0;
            r.TransactionNo = _txn; r.RegisterNo = _reg?.No ?? 0; r.Reversed = true; r.ReversalOfNo = v.No; r.ReversedByNo = 0; r.Closed = false; r.ClosedByNo = 0;
            VatEntries.Add(r);
            v.Reversed = true;
            v.ReversedByNo = r.No;
        }
    }

    /// Reversal of a tax payment: the settlement entry it wrote and the unrealized tax it realized are its tax entries.
    void CheckTaxPaymentReversible(HashSet<int> txns)
    {
        foreach (var v in VatEntries.OfTransactions(txns))
        {
            if (v.Reversed) throw new ArgumentException(L.T("Tax entry #{0} is reversed", v.No));
            if (v.Type != VatEntryType.Settlement && v.UnrealizedEntryNo == 0) throw new ArgumentException(L.T("Tax entry #{0} was not written by a tax payment and cannot be reversed this way", v.No));
            CheckVatPeriod(v.VatDate);
        }
    }

    /// The tax entries of a reversed tax payment: its settlement entry reversed and the entries it closed open again (to be paid
    /// again); the tax it realized mirrored, and the unrealized entries it came from unrealized again.
    void ReverseTaxPaymentVat(HashSet<int> txns)
    {
        foreach (var v in VatEntries.OfTransactions(txns).Where(v => !v.Reversed).ToList())
        {
            var r = v.Copy();
            r.No = VatEntries.NextNo; r.Base = -v.Base; r.Amount = -v.Amount; r.NonDeductible = -v.NonDeductible;
            NegateFcyAndPar(r);
            r.TransactionNo = _txn; r.RegisterNo = _reg?.No ?? 0; r.Reversed = true; r.ReversalOfNo = v.No; r.ReversedByNo = 0;
            VatEntries.Add(r);
            Touch(v); v.Reversed = true; v.ReversedByNo = r.No;
            if (v.Type == VatEntryType.Settlement)
                foreach (var o in VatEntries.ClosedBy(v.No).ToList()) { Touch(o); o.Closed = false; o.ClosedByNo = 0; }
            else if (v.UnrealizedEntryNo != 0)
            {
                var u = VatEntries.Get(v.UnrealizedEntryNo);
                Touch(u); u.RemainingUnrealizedBase += v.Base; u.RemainingUnrealizedAmount += v.Amount + v.NonDeductible;
            }
        }
    }

    // ---------- unrealized VAT ----------
    public static List<(int Acc, decimal Amount, string Memo)> RealizeLines(IEnumerable<VatEntry> pending) => pending.SelectMany(u => new[]
    {
        (u.RealAccountId, u.RemainingUnrealizedAmount, L.T("Realize tax (entry #{0} {1})", u.No, u.DocNo)),
        (u.AccountId, -u.RemainingUnrealizedAmount, L.T("Transfer out unrealized tax (entry #{0} {1})", u.No, u.DocNo))
    }).ToList();

    void Realize(GlDoc d, string docType, List<VatEntry> pending, DateTime date)
    {
        foreach (var u in pending)
        {
            var tax = M.Tax(u.TaxId)!;
            AddVatEntry(d, docType, new VatDraft(u.Type, tax, u.RemainingUnrealizedBase, u.RealNonDeductible ? 0 : u.RemainingUnrealizedAmount,
                u.RealNonDeductible ? u.RemainingUnrealizedAmount : 0, u.RealAccountId, u.RepIndex, u.Tags), date);
            var e = VatEntries.Last()!;
            e.UnrealizedEntryNo = u.No; e.ContactId = u.ContactId; e.VatRegNo = u.VatRegNo;
            u.RemainingUnrealizedBase = 0; u.RemainingUnrealizedAmount = 0;
        }
    }

    public List<VatEntry> PendingAtPayment(GlDoc inv) => VatEntries.OfDoc(inv.Id, inv.No).Where(v => v.RemainingUnrealizedAmount != 0
        && M.Tax(v.TaxId)?.Trigger == TaxTrigger.Payment).ToList();

    public GlDoc PostTaxPayment(TaxPaymentReq r)
    {
        var owed = VatEntries.VatDateBetween(r.From, r.To).Where(v => v.PaidWith == r.Form && !v.IsUnrealized && !v.Closed && v.Type != VatEntryType.Settlement).ToList();
        var pending = VatEntries.VatDateBetween(r.From, r.To).Where(v => v.RemainingUnrealizedAmount != 0
            && M.Tax(v.TaxId) is { Trigger: TaxTrigger.TaxPayment } t && t.TaxPaymentForm == r.Form).ToList();
        if (owed.Count == 0 && pending.Count == 0) throw new ArgumentException(L.T("{0:yyyy-MM-dd} ~ {1:yyyy-MM-dd} has no tax to pay with {2}", r.From, r.To, r.Form));
        CheckVatPeriod(r.Date);
        var bank = Bank(r.Bank);

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.Origin = L.T("Tax payment {0} {1:yyyy-MM}", r.Form, r.From);
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        foreach (var g in owed.GroupBy(v => v.AccountId)) d.Lines.Add(J(g.Key, -g.Sum(v => v.Amount), L.T("Pay {0} VAT", r.Form)));
        var paid = -owed.Sum(v => v.Amount);
        if (paid != 0)
        {
            var bl = J(bank.AccountId, -paid, L.T("Pay {0} VAT", r.Form));
            bl.BankAccountId = BankAccountId.From(bank.Id); bl.BankCode = bank.Code; bl.BankAmount = -paid;
            bl.AccType = LineAccountType.Bank; bl.AccNo = bank.Code;
            d.Lines.Add(bl);
        }
        foreach (var (acc, amt, memo) in RealizeLines(pending)) d.Lines.Add(J(acc, amt, memo));
        if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException(err); }

        if (owed.Count > 0)
        {
            var s = new VatEntry
            {
                No = VatEntries.NextNo, PostingDate = r.Date, VatDate = r.Date, DocId = d.Id, DocNo = d.No, DocType = L.T("Tax payment"), Type = VatEntryType.Settlement,
                Base = -owed.Sum(v => v.Base), Amount = -owed.Sum(v => v.Amount), TaxId = owed[0].TaxId, TaxCode = TaxCodeOf(owed[0]), TaxName = owed[0].TaxName,
                AmountType = owed[0].AmountType, AccountId = owed[0].AccountId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0, Closed = true, PaidWith = r.Form
            };
            SettlementPar(s, owed);
            VatEntries.Add(s);
            foreach (var v in owed) { v.Closed = true; v.ClosedByNo = s.No; }
        }
        Realize(d, L.T("Tax payment"), pending, r.Date);
        return d;
    }

    /// Reversal of a tax payment: its G/L and bank entries reversed entry for entry on their own dates; the tax entries it paid
    /// open again and the tax it realized unrealized again (ReverseTaxPaymentVat).
    public GlRegister ReverseTaxPayment(string no, string? reason = null)
    {
        var d = Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (d.Kind != GlKind.Journal || !d.Posted || !L.StartsWithText(d.Origin, "Tax payment")) throw new ArgumentException(L.T("{0} is not a posted tax payment", no));
        var mine = Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).ToList();
        var txns = mine.Select(e => e.TransactionNo).Distinct().ToList();
        if (txns.Count != 1 || Entries.AnyOtherDocInTransaction(txns[0], d.Id))
            throw new ArgumentException(L.T("Tax payment {0} was posted in the same transaction as other documents: it cannot be reversed on its own", no));
        return ReverseEntries(mine, L.T("Reverse {0}", d.No), CorrectionDefault, reason, taxPayment: true);
    }

    // ---------- tax statement ----------
    public List<VatStatementLine> StatementLines(string template, string name) =>
        M.VatStatementLines.Where(l => l.Template == template && l.Statement == name).OrderBy(l => l.LineNo).ToList();

    static int CmpRow(string a, string b) =>
        int.TryParse(a, out var x) && int.TryParse(b, out var y) ? x.CompareTo(y) : string.CompareOrdinal(a, b);

    public static bool RowMatch(string row, string filter) => filter.Split('|').Any(p =>
    {
        var r = p.Trim().Split("..");
        return r.Length == 2 ? CmpRow(row, r[0].Trim()) >= 0 && CmpRow(row, r[1].Trim()) <= 0 : row == p.Trim();
    });

    static bool Selected(VatEntry v, string selection) => L.Norm(selection) switch
    {
        "open" or "Open" => !v.Closed, "closed" or "Settled (alias)" => v.Closed, _ => true
    };

    static bool TagMatch(List<string> tags, string filter) => filter.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(tags.Contains);
    static bool CodeMatch(string code, string filter) => filter == "" || filter.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(code);

    public IEnumerable<VatEntry> LineEntries(VatStatementLine l, DateTime from, DateTime to, string selection) =>
        VatEntries.VatDateBetween(from, to).Where(v => v.Type != VatEntryType.Settlement && Selected(v, selection)
            && (l.PostingType == null || v.Type == l.PostingType)
            && (l.Type == VatStmtLineType.TagTotaling
                ? TagMatch(v.Tags, l.Tags)
                : CodeMatch(TaxCodeOf(v), l.TaxCodes)));

    public IEnumerable<WhtEntry> LineWhtEntries(VatStatementLine l, DateTime from, DateTime to) => l.Type != VatStmtLineType.TagTotaling ? [] :
        WhtEntries.Between(from, to).Where(w => TagMatch(w.Tags, l.Tags)
            && (l.PostingType == null || (l.PostingType == VatEntryType.Sale) == (w.Type == WhtEntryType.Sale)));

    /// VAT report in LCY (slot null) or in one parallel currency: then each tax entry's own amount in it (translated at posting, at
    /// its own date's rate), the G/L lines' amounts in it, and a withholding entry translated as a line of its date would be.
    public List<VatStmtRow> CalcStatement(string template, string name, DateTime from, DateTime to, string selection, int? slot = null)
    {
        var lines = StatementLines(template, name);
        if (lines.Count == 0) throw new ArgumentException(L.T("No VAT statement: {0} / {1}", template, name));
        var par = slot is { } s ? ParallelOf(s) : null;
        var dec = par?.Decimals ?? Money.Decimals;
        var memo = new Dictionary<int, decimal>();
        decimal Calc(VatStatementLine l, int depth)
        {
            if (memo.TryGetValue(l.LineNo, out var m)) return m;
            if (depth > 30) throw new ArgumentException(L.T("Circular reference in VAT statement row {0}", l.RowNo));
            decimal Pick(VatEntry v) => par != null ? v.Par(l.AmountType, par.Slot)
                : l.AmountType switch { VatAmountType.Base => v.Base, VatAmountType.NonDeductible => v.NonDeductible, _ => v.Amount };
            decimal PickWht(WhtEntry w)
            {
                var v = l.AmountType switch { VatAmountType.Base => w.Base, VatAmountType.Amount => w.Amount, _ => 0 };
                return par == null ? v : ParallelOfLcy(par.Slot, v, w.Date);
            }
            decimal raw = l.Type switch
            {
                VatStmtLineType.VatEntryTotaling or VatStmtLineType.TagTotaling =>
                    LineEntries(l, from, to, selection).Sum(Pick) + LineWhtEntries(l, from, to).Sum(PickWht),
                VatStmtLineType.AccountTotaling => Entries.Between(from, to, withClosing: false).Where(e => AccountMatches(e, l.AccountTotaling))
                    .Sum(e => par != null ? e.Par(par.Slot) : e.Debit - e.Credit),
                VatStmtLineType.RowTotaling => lines.Where(x => x != l && x.RowNo != "" && RowMatch(x.RowNo, l.RowTotaling)).Sum(x => Calc(x, depth + 1)),
                VatStmtLineType.Formula => Math.Round(new FormulaEval(l.Formula, row =>
                    Calc(lines.FirstOrDefault(x => x.RowNo == row && x != l) ?? throw new ArgumentException(L.T("Formula {0} refers to a row that does not exist [{1}]", l.Formula, row)), depth + 1)).Run(),
                    dec, MidpointRounding.AwayFromZero),
                VatStmtLineType.CarryForward => CarriedBox(template, name, from, l.CarryBox, par?.Currency),
                _ => 0
            };
            return memo[l.LineNo] = l.CalcOpposite ? -raw : raw;
        }
        return lines.Select(l => new VatStmtRow(l, l.Type == VatStmtLineType.Description ? null : Calc(l, 0))).ToList();
    }

    /// The box of the last submitted return before `from`, in LCY or (currency given) in that currency: a return keeps its
    /// amounts in LCY, and in another currency only when it was filed in it (returns made before the filing currency was removed).
    decimal CarriedBox(string template, string name, DateTime from, string box, string? currency)
    {
        var prev = VatReturns.LastSubmittedBefore(template, name, from);
        var line = prev?.Lines.FirstOrDefault(x => x.BoxNo == box);
        if (line == null) return 0;
        if (currency == null || line.AmountLcy == 0) return line.AmountLcy;
        if (prev!.Currency == currency) return line.Amount;
        throw new ArgumentException(L.T("The previous return {0} only has {1} amounts and no column {3} of {2}, so the carry-forward cannot be found", prev.No, M.Company.Currency, currency, box));
    }

    public List<VatEntry> DrillStatement(string template, string name, int lineNo, DateTime from, DateTime to, string selection)
    {
        var lines = StatementLines(template, name);
        var seen = new HashSet<int>();
        var result = new List<VatEntry>();
        void Walk(VatStatementLine l)
        {
            if (!seen.Add(l.LineNo)) return;
            if (l.Type is VatStmtLineType.VatEntryTotaling or VatStmtLineType.TagTotaling) result.AddRange(LineEntries(l, from, to, selection));
            if (l.Type == VatStmtLineType.RowTotaling)
                foreach (var x in lines.Where(x => x != l && x.RowNo != "" && RowMatch(x.RowNo, l.RowTotaling))) Walk(x);
            if (l.Type == VatStmtLineType.Formula)
                foreach (System.Text.RegularExpressions.Match mt in System.Text.RegularExpressions.Regex.Matches(l.Formula, @"\[([^\]]+)\]"))
                    if (lines.FirstOrDefault(x => x.RowNo == mt.Groups[1].Value) is { } x) Walk(x);
        }
        Walk(lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new ArgumentException(L.T("No statement row {0}", lineNo)));
        return result.DistinctBy(v => v.No).OrderBy(v => v.No).ToList();
    }

    // ---------- periods and returns ----------
    public List<VatReturnPeriod> CreateVatPeriods(int year)
    {
        M.RequireModuleFeature(ModuleFeature.VatReturns);
        var made = new List<VatReturnPeriod>();
        for (var m = 1; m <= 12; m++)
        {
            var no = $"{year}-{m:00}";
            if (VatPeriods.ByNo(no) != null) continue;
            var start = new DateTime(year, m, 1);
            var p = new VatReturnPeriod { No = no, Start = start, End = start.AddMonths(1).AddDays(-1), Due = start.AddMonths(1).AddDays(M.Company.VatDueDay - 1) };
            VatPeriods.Add(p);
            made.Add(p);
        }
        VatPeriods.SortByStart();
        return made;
    }

    public VatReturnPeriod VatPeriod(string no) => VatPeriods.ByNo(no) ?? throw new ArgumentException(L.T("No VAT return period: {0}", no));
    public VatReturn Return(string no) => VatReturns.ByNo(no) ?? throw new ArgumentException(L.T("No VAT return: {0}", no));

    public VatReturn CreateVatReturn(string periodNo, string? template = null, string? statement = null)
    {
        M.RequireModuleFeature(ModuleFeature.VatReturns);
        var p = VatPeriod(periodNo);
        if (p.ReturnNo != null) throw new ArgumentException(L.T("Return period {0} already has return {1}", p.No, p.ReturnNo));
        var name = statement != null
            ? M.VatStatementNames.FirstOrDefault(n => n.Name == statement && (template == null || n.Template == template))
            : M.VatStatementNames.FirstOrDefault();
        if (name == null) throw new ArgumentException(L.T("There is no VAT statement; create a statement first"));
        var r = new VatReturn { No = $"VATR-{p.No}", PeriodNo = p.No, Start = p.Start, End = p.End, Template = name.Template, Statement = name.Name };
        VatReturns.Add(r);
        p.ReturnNo = r.No;
        return r;
    }

    public VatReturn SuggestReturnLines(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Open) throw new ArgumentException(L.T("{0} is {1}; only open returns can have lines suggested", r.No, r.Status.Text()));
        var lcy = CalcStatement(r.Template, r.Statement, r.Start, r.End, r.Selection);
        r.Currency = M.Company.Currency;
        r.Rate = 1; r.RateDate = null; r.RateSource = "";
        r.Lines = lcy.Where(x => x.Line.BoxNo != "")
            .Select(x => new VatReturnLine { BoxNo = x.Line.BoxNo, RowNo = x.Line.RowNo, Description = x.Line.Description,
                Amount = x.Amount ?? 0, AmountLcy = x.Amount ?? 0 }).ToList();
        r.SuggestedAt = Now;
        return r;
    }

    public VatReturn ReleaseReturn(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Open) throw new ArgumentException(L.T("{0} is {1} and cannot be released", r.No, r.Status.Text()));
        if (r.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines yet; suggest lines first", r.No));
        r.Status = VatReturnStatus.Released;
        r.ReleasedAt = Now;
        return r;
    }

    public VatReturn ReopenReturn(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Released) throw new ArgumentException(L.T("{0} is {1}; only released returns can be reopened", r.No, r.Status.Text()));
        r.Status = VatReturnStatus.Open;
        return r;
    }

    public VatReturn SubmitReturn(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Released) throw new ArgumentException(L.T("{0} is {1}; release it before submitting", r.No, r.Status.Text()));
        r.Status = VatReturnStatus.Submitted;
        r.SubmittedAt = Now;
        var p = VatPeriod(r.PeriodNo);
        if (p.Status == VatPeriodStatus.Open) p.Status = VatPeriodStatus.Submitted;
        return r;
    }

    // ---------- Calc. and Post VAT Settlement ----------
    IEnumerable<VatEntry> Settleable(DateTime from, DateTime to) => VatEntries.VatDateBetween(from, to).Where(v => !v.Closed && v.Type != VatEntryType.Settlement
        && !v.IsUnrealized && v.PaidWith == "");

    public SettleResult SettleVat(DateTime from, DateTime to, DateTime postingDate, string? docNo, bool post)
    {
        if (post) M.RequireModuleFeature(ModuleFeature.VatReturns, L.T("VAT settlement cannot be posted"));
        var open = Settleable(from, to).ToList();
        var lines = open.GroupBy(v => (v.AccountId, v.TaxId, Code: TaxCodeOf(v), v.Type, v.AmountType))
            .Select(g => new SettleLine(g.Key.AccountId, g.Key.TaxId, g.Key.Code, g.Key.Type, g.Key.AmountType, g.Sum(v => v.Base), g.Sum(v => v.Amount), g.Count()))
            .OrderBy(x => x.Type).ThenBy(x => x.TaxCode).ToList();
        var net = -lines.Sum(x => x.Amount);
        var no = docNo ?? $"VATSET-{from:yyyyMM}{(from.Month == to.Month && from.Year == to.Year ? "" : $"-{to:yyyyMM}")}";
        if (!post) return new(lines, net, null, no);

        if (open.Count == 0) throw new ArgumentException(L.T("{0:yyyy-MM-dd} ~ {1:yyyy-MM-dd} has no open VAT entries", from, to));
        if (M.Vat.SettlementAccountId == 0) throw new ArgumentException(L.T("The VAT settlement account is not set in general ledger setup"));
        return Atomic(() =>
        {
            CheckPeriodOpen(postingDate);
            var reg = Open(L.T("Calculate and post VAT settlement {0:yyyy-MM-dd} ~ {1:yyyy-MM-dd}", from, to), "VATSTMT");
            var pseudo = new GlDoc { Id = 0, No = no, Date = postingDate };
            foreach (var g in lines.Where(x => x.Amount != 0))
                Gl(pseudo, postingDate, new Cell(g.AccountId, L.T("VAT settlement {0} {1}", g.TaxCode, g.Type.Text())), -g.Amount,
                    L.T("Carry forward {0} VAT {1} ({2})", g.Type.Text(), g.TaxCode, g.AmountType.Text()));
            Gl(pseudo, postingDate, new Cell(M.Vat.SettlementAccountId, L.T("General ledger setup · VAT settlement account")), lines.Sum(x => x.Amount),
                net >= 0 ? L.T("VAT payable {0:yyyy-MM}", from) : L.T("VAT credit carried forward {0:yyyy-MM}", from));
            foreach (var g in open.GroupBy(v => (v.AccountId, v.TaxId, Code: TaxCodeOf(v), v.Type, v.AmountType)))
            {
                var first = g.First();
                var s = new VatEntry
                {
                    No = VatEntries.NextNo, PostingDate = postingDate, VatDate = postingDate, DocNo = no, DocType = L.T("Settlement"), Type = VatEntryType.Settlement,
                    Base = -g.Sum(v => v.Base), Amount = -g.Sum(v => v.Amount), TaxId = first.TaxId, TaxCode = g.Key.Code, TaxName = first.TaxName,
                    AmountType = first.AmountType, AccountId = first.AccountId, TransactionNo = _txn, RegisterNo = reg.No, Closed = true
                };
                SettlementPar(s, g);
                VatEntries.Add(s);
                foreach (var v in g) { Touch(v); v.Closed = true; v.ClosedByNo = s.No; }
            }
            foreach (var p in VatPeriods.Within(from, to)) { Touch(p); p.Status = VatPeriodStatus.Closed; }
            Close();
            return new SettleResult(lines, net, reg, no);
        });
    }
}

/// Small formula evaluator for statement lines: [row], numbers, + − × ÷ (* /), parentheses, max(...), min(...), abs(...).
public class FormulaEval(string text, Func<string, decimal> row)
{
    int _i;
    readonly string _s = text.Replace('×', '*').Replace('÷', '/').Replace('−', '-');

    public decimal Run()
    {
        var v = Expr();
        Skip();
        if (_i < _s.Length) throw Err(L.T("Extra \"{0}\"", _s[_i..]));
        return v;
    }

    ArgumentException Err(string why) => new(L.T("Cannot understand formula {0}: {1}", text, why));
    void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
    bool Eat(char c) { Skip(); if (_i < _s.Length && _s[_i] == c) { _i++; return true; } return false; }

    decimal Expr()
    {
        var v = Term();
        while (true)
        {
            if (Eat('+')) v += Term();
            else if (Eat('-')) v -= Term();
            else return v;
        }
    }

    decimal Term()
    {
        var v = Factor();
        while (true)
        {
            if (Eat('*')) v *= Factor();
            else if (Eat('/')) { var d = Factor(); v = d == 0 ? 0 : v / d; }
            else return v;
        }
    }

    decimal Factor()
    {
        Skip();
        if (Eat('-')) return -Factor();
        if (Eat('(')) { var v = Expr(); if (!Eat(')')) throw Err(L.T("Missing \")\"")); return v; }
        if (Eat('['))
        {
            var end = _s.IndexOf(']', _i);
            if (end < 0) throw Err(L.T("Missing \"]\""));
            var r = _s[_i..end].Trim();
            _i = end + 1;
            return row(r);
        }
        if (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.'))
        {
            var st = _i;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
            return decimal.Parse(_s[st.._i], System.Globalization.CultureInfo.InvariantCulture);
        }
        if (_i < _s.Length && char.IsLetter(_s[_i]))
        {
            var st = _i;
            while (_i < _s.Length && char.IsLetter(_s[_i])) _i++;
            var fn = _s[st.._i].ToLowerInvariant();
            if (!Eat('(')) throw Err(L.T("\"(\" is required after {0}", fn));
            var args = new List<decimal> { Expr() };
            while (Eat(',')) args.Add(Expr());
            if (!Eat(')')) throw Err(L.T("Missing \")\""));
            return fn switch
            {
                "max" => args.Max(), "min" => args.Min(), "abs" when args.Count == 1 => Math.Abs(args[0]),
                _ => throw Err(L.T("Unknown function {0} (max / min / abs)", fn))
            };
        }
        throw Err(L.T("Missing a number or [row no.]"));
    }
}
