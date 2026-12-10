using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Type of a tax entry. Settlement entries are written by Calc. and Post VAT Settlement.
public enum VatEntryType { Purchase, Sale, Settlement }

public enum VatPeriodStatus { Open, Submitted, Closed }
public enum VatReturnStatus { Open, Released, Submitted }

public static class VatText
{
    public static string Text(this VatEntryType t) => t switch { VatEntryType.Sale => "销售", VatEntryType.Purchase => "采购", _ => "结算" };
    public static string Text(this VatPeriodStatus s) => s switch { VatPeriodStatus.Submitted => "已提交", VatPeriodStatus.Closed => "已关", _ => "开" };
    public static string Text(this VatReturnStatus s) => s switch { VatReturnStatus.Released => "已发布", VatReturnStatus.Submitted => "已提交", _ => "未结" };

    public static VatEntryType? ParsePostingType(string? s) => s switch
    {
        null or "" => null,
        "sale" or "sales" or "销售" => VatEntryType.Sale,
        "purchase" or "采购" => VatEntryType.Purchase,
        _ => throw new ArgumentException($"过账类型看不懂：{s}（sale / purchase）")
    };
}

/// 税务分录 (Tax / VAT Entry): appended at posting, one per document, tax and repartition line.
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
    /// 税基 / 税额 / 不可抵扣税额
    public decimal Base { get; set; }
    public decimal Amount { get; set; }
    public decimal NonDeductible { get; set; }
    /// 交易币种 (blank = LCY) and 税基 / 税额 / 不可抵扣税额 in it (a foreign-currency document's tax lines): what the parallel
    /// amounts are translated from, as a G/L line's AmountFcy is.
    public string Currency { get; set; } = "";
    public decimal BaseFcy { get; set; }
    public decimal AmountFcy { get; set; }
    public decimal NonDeductibleFcy { get; set; }
    /// 平行币种金额: 税基 / 税额 / 不可抵扣税额 in each parallel currency of the book, by slot, same sign as the LCY amounts;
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
    /// 税基 / 税额 / 不可抵扣税额 in one parallel currency.
    public decimal Par(VatAmountType t, int slot) =>
        (t switch { VatAmountType.Base => ParBase, VatAmountType.NonDeductible => ParNonDeductible, _ => ParAmount })?.GetValueOrDefault(slot) ?? 0;
    public VatEntry Copy() { var c = (VatEntry)MemberwiseClone(); c.Tags = Tags.ToList(); return c; }
}

/// 税务申报期间 (Tax Return Period).
public class VatReturnPeriod
{
    public string No { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public DateTime Due { get; set; }
    public VatPeriodStatus Status { get; set; }
    public string? ReturnNo { get; set; }
}

/// 税务申报单 (Tax Return).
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
    public List<VatEntry> VatEntries { get; } = new();
    public List<VatReturnPeriod> VatPeriods { get; } = new();
    public List<VatReturn> VatReturns { get; } = new();

    DateTime Now => BookNow;

    /// Display code of a VAT entry (reads live Tax.Code via TaxId so renaming a Tax Code reflects everywhere).
    public string TaxCodeOf(VatEntry v) => v.TaxId != 0 ? (M.Tax(v.TaxId)?.Code ?? v.TaxCode) : v.TaxCode;

    // ---------- posting ----------
    public void CheckVatPeriod(DateTime vatDate)
    {
        var p = VatPeriods.FirstOrDefault(x => x.Start <= vatDate && vatDate <= x.End);
        if (p is { Status: VatPeriodStatus.Closed }) throw new ArgumentException($"增值税日期 {vatDate:yyyy-MM-dd} 所在的申报期间 {p.No} 已关，不能再过账");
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
        var last = VatEntries.LastOrDefault(x => x.TransactionNo == _txn && x.DocId == d.Id && x.DocNo == d.No && x.Type == v.Type
            && x.TaxId == v.Tax.Id && x.AccountId == v.AccountId && x.RepIndex == v.RepIndex && x.IsUnrealized == unreal && x.UnrealizedEntryNo == 0
            && x.Currency == cur);
        if (last != null)
        {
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
            No = VatEntries.Count + 1, PostingDate = d.Date, VatDate = vatDate ?? d.VatDate ?? d.Date, DocId = d.Id, DocNo = d.No, DocType = docType,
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

    /// 价格含税的单据只能倒算按比例的税：定额税、全额税没法从含税价里倒算，过账时拒绝。
    public static void CheckIncludedTaxes(IEnumerable<Tax> taxes)
    {
        if (taxes.FirstOrDefault(t => t.AmountType is TaxAmountType.Fixed or TaxAmountType.FullTax) is { } bad)
            throw new ArgumentException($"这张单据的价格含税：税种 {bad.Code} 是{bad.AmountType.Text()}，不能从含税价里倒算，请改成价格不含税或换税种");
    }

    public static void Distribute(Tax t, TaxCalc c, int g, int lineAccount, string memo, List<(Cell Acc, decimal Amount, string Memo)> gl, List<VatDraft> vat)
    {
        var undo = c.Doc == TaxDoc.CreditMemo ? "冲" : "";
        foreach (var p in c.Parts)
        {
            var r = p.Rep;
            var src = $"税种 {t.Code} · {c.Use.Text()}{c.Doc.Text()}分配行 {p.Index + 1}";
            var what = r.Percent < 0 ? "应交税（反向征收）" : r.IsNonDeductible ? "不可抵扣进项税" : c.Use == TaxUse.Sale ? "销项税" : "进项税";
            if (c.FullTax) what += "（全额税）";
            var amt = g * p.Amount;
            var bas = g * p.Base;
            var paidWith = t.Trigger == TaxTrigger.TaxPayment && p.EntryType == VatEntryType.Sale ? t.TaxPaymentForm : "";
            if (t.Trigger != TaxTrigger.Invoice && r.Unrealized)
            {
                var interim = c.Use == TaxUse.Sale ? t.UnrealizedSalesAccountId : t.UnrealizedPurchAccountId;
                if (interim == 0) throw new ArgumentException($"税种 {t.Code} 没有填{c.Use.Text()}未实现税额科目");
                gl.Add((new Cell(interim, src + " · 未实现"), amt, $"{memo} {undo}{what}（未实现）"));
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
            throw new ArgumentException($"{label} 是库存商品，不能用全额税");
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
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && v.Type != VatEntryType.Settlement))
        {
            if (v.Closed) throw new ArgumentException($"税务分录 #{v.No} 已经结算（结算分录 #{v.ClosedByNo}），不能冲销");
            if (v.IsUnrealized && v.RemainingUnrealizedAmount != v.UnrealizedAmount) throw new ArgumentException($"税务分录 #{v.No} 的未实现税额已经实现，不能冲销");
            if (v.UnrealizedEntryNo != 0) throw new ArgumentException($"税务分录 #{v.No} 是实现未实现税额的分录，不能单独冲销");
            CheckVatPeriod(v.VatDate);
        }
    }

    void ReverseVat(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && v.Type != VatEntryType.Settlement && !v.Reversed).ToList())
        {
            var r = v.Copy();
            r.No = VatEntries.Count + 1; r.Base = -v.Base; r.Amount = -v.Amount; r.NonDeductible = -v.NonDeductible;
            NegateFcyAndPar(r);
            r.UnrealizedBase = -v.UnrealizedBase; r.UnrealizedAmount = -v.UnrealizedAmount;
            r.RemainingUnrealizedBase = 0; r.RemainingUnrealizedAmount = 0; v.RemainingUnrealizedBase = 0; v.RemainingUnrealizedAmount = 0;
            r.TransactionNo = _txn; r.RegisterNo = _reg?.No ?? 0; r.Reversed = true; r.ReversalOfNo = v.No; r.ReversedByNo = 0; r.Closed = false; r.ClosedByNo = 0;
            VatEntries.Add(r);
            v.Reversed = true;
            v.ReversedByNo = r.No;
        }
    }

    /// 冲销 of a tax payment (缴税): the settlement entry it wrote and the unrealized tax it realized are its tax entries.
    void CheckTaxPaymentReversible(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo)))
        {
            if (v.Reversed) throw new ArgumentException($"税务分录 #{v.No} 已冲销");
            if (v.Type != VatEntryType.Settlement && v.UnrealizedEntryNo == 0) throw new ArgumentException($"税务分录 #{v.No} 不是缴税写的分录，不能这样冲销");
            CheckVatPeriod(v.VatDate);
        }
    }

    /// The tax entries of a reversed tax payment: its settlement entry reversed and the entries it closed open again (to be paid
    /// again); the tax it realized mirrored, and the unrealized entries it came from unrealized again.
    void ReverseTaxPaymentVat(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && !v.Reversed).ToList())
        {
            var r = v.Copy();
            r.No = VatEntries.Count + 1; r.Base = -v.Base; r.Amount = -v.Amount; r.NonDeductible = -v.NonDeductible;
            NegateFcyAndPar(r);
            r.TransactionNo = _txn; r.RegisterNo = _reg?.No ?? 0; r.Reversed = true; r.ReversalOfNo = v.No; r.ReversedByNo = 0;
            VatEntries.Add(r);
            Touch(v); v.Reversed = true; v.ReversedByNo = r.No;
            if (v.Type == VatEntryType.Settlement)
                foreach (var o in VatEntries.Where(o => o.ClosedByNo == v.No && o.No != v.No).ToList()) { Touch(o); o.Closed = false; o.ClosedByNo = 0; }
            else if (v.UnrealizedEntryNo != 0)
            {
                var u = VatEntries[v.UnrealizedEntryNo - 1];
                Touch(u); u.RemainingUnrealizedBase += v.Base; u.RemainingUnrealizedAmount += v.Amount + v.NonDeductible;
            }
        }
    }

    // ---------- unrealized VAT ----------
    public static List<(int Acc, decimal Amount, string Memo)> RealizeLines(IEnumerable<VatEntry> pending) => pending.SelectMany(u => new[]
    {
        (u.RealAccountId, u.RemainingUnrealizedAmount, $"实现税额（分录 #{u.No} {u.DocNo}）"),
        (u.AccountId, -u.RemainingUnrealizedAmount, $"转出未实现税额（分录 #{u.No} {u.DocNo}）")
    }).ToList();

    void Realize(GlDoc d, string docType, List<VatEntry> pending, DateTime date)
    {
        foreach (var u in pending)
        {
            var tax = M.Tax(u.TaxId)!;
            AddVatEntry(d, docType, new VatDraft(u.Type, tax, u.RemainingUnrealizedBase, u.RealNonDeductible ? 0 : u.RemainingUnrealizedAmount,
                u.RealNonDeductible ? u.RemainingUnrealizedAmount : 0, u.RealAccountId, u.RepIndex, u.Tags), date);
            var e = VatEntries[^1];
            e.UnrealizedEntryNo = u.No; e.ContactId = u.ContactId; e.VatRegNo = u.VatRegNo;
            u.RemainingUnrealizedBase = 0; u.RemainingUnrealizedAmount = 0;
        }
    }

    public List<VatEntry> PendingAtPayment(GlDoc inv) => VatEntries.Where(v => v.DocId == inv.Id && v.DocNo == inv.No && v.RemainingUnrealizedAmount != 0
        && M.Tax(v.TaxId)?.Trigger == TaxTrigger.Payment).ToList();

    public GlDoc PostTaxPayment(TaxPaymentReq r)
    {
        var owed = VatEntries.Where(v => v.PaidWith == r.Form && !v.IsUnrealized && !v.Closed && v.Type != VatEntryType.Settlement
            && v.VatDate >= r.From && v.VatDate <= r.To).ToList();
        var pending = VatEntries.Where(v => v.RemainingUnrealizedAmount != 0 && v.VatDate >= r.From && v.VatDate <= r.To
            && M.Tax(v.TaxId) is { Trigger: TaxTrigger.TaxPayment } t && t.TaxPaymentForm == r.Form).ToList();
        if (owed.Count == 0 && pending.Count == 0) throw new ArgumentException($"{r.From:yyyy-MM-dd} ~ {r.To:yyyy-MM-dd} 没有要用 {r.Form} 缴的税");
        CheckVatPeriod(r.Date);
        var bank = Bank(r.Bank);

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.Origin = $"缴税 {r.Form} {r.From:yyyy-MM}";
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        foreach (var g in owed.GroupBy(v => v.AccountId)) d.Lines.Add(J(g.Key, -g.Sum(v => v.Amount), $"缴纳 {r.Form} 增值税"));
        var paid = -owed.Sum(v => v.Amount);
        if (paid != 0)
        {
            var bl = J(bank.AccountId, -paid, $"缴纳 {r.Form} 增值税");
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
                No = VatEntries.Count + 1, PostingDate = r.Date, VatDate = r.Date, DocId = d.Id, DocNo = d.No, DocType = "缴税", Type = VatEntryType.Settlement,
                Base = -owed.Sum(v => v.Base), Amount = -owed.Sum(v => v.Amount), TaxId = owed[0].TaxId, TaxCode = TaxCodeOf(owed[0]), TaxName = owed[0].TaxName,
                AmountType = owed[0].AmountType, AccountId = owed[0].AccountId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0, Closed = true, PaidWith = r.Form
            };
            SettlementPar(s, owed);
            VatEntries.Add(s);
            foreach (var v in owed) { v.Closed = true; v.ClosedByNo = s.No; }
        }
        Realize(d, "缴税", pending, r.Date);
        return d;
    }

    /// 冲销 of a tax payment (缴税): its G/L and bank entries reversed entry for entry on their own dates; the tax entries it paid
    /// open again and the tax it realized unrealized again (ReverseTaxPaymentVat).
    public GlRegister ReverseTaxPayment(string no, string? reason = null)
    {
        var d = Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (d.Kind != GlKind.Journal || !d.Posted || !d.Origin.StartsWith("缴税")) throw new ArgumentException($"{no} 不是已过账的缴税单");
        var mine = Entries.Where(e => e.DocId.Value == d.Id && e.ReversalOfNo == 0).ToList();
        var txns = mine.Select(e => e.TransactionNo).Distinct().ToList();
        if (txns.Count != 1 || Entries.Any(e => e.TransactionNo == txns[0] && e.DocId.Value != d.Id))
            throw new ArgumentException($"缴税 {no} 和别的单据在同一笔交易里过账：不能单独冲销");
        return ReverseEntries(mine, $"冲销 {d.No}", CorrectionDefault, reason, taxPayment: true);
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

    static bool Selected(VatEntry v, string selection) => selection switch
    {
        "open" or "未结" => !v.Closed, "closed" or "已结" => v.Closed, _ => true
    };

    static bool TagMatch(List<string> tags, string filter) => filter.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(tags.Contains);
    static bool CodeMatch(string code, string filter) => filter == "" || filter.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(code);

    public IEnumerable<VatEntry> LineEntries(VatStatementLine l, DateTime from, DateTime to, string selection) =>
        VatEntries.Where(v => v.Type != VatEntryType.Settlement && v.VatDate >= from && v.VatDate <= to && Selected(v, selection)
            && (l.PostingType == null || v.Type == l.PostingType)
            && (l.Type == VatStmtLineType.TagTotaling
                ? TagMatch(v.Tags, l.Tags)
                : CodeMatch(TaxCodeOf(v), l.TaxCodes)));

    public IEnumerable<WhtEntry> LineWhtEntries(VatStatementLine l, DateTime from, DateTime to) => l.Type != VatStmtLineType.TagTotaling ? [] :
        WhtEntries.Where(w => w.Date >= from && w.Date <= to && TagMatch(w.Tags, l.Tags)
            && (l.PostingType == null || (l.PostingType == VatEntryType.Sale) == (w.Type == WhtEntryType.Sale)));

    /// 增值税报表 in LCY (slot null) or in one parallel currency: then each tax entry's own amount in it (translated at posting, at
    /// its own date's rate), the G/L lines' amounts in it, and a withholding entry translated as a line of its date would be.
    public List<VatStmtRow> CalcStatement(string template, string name, DateTime from, DateTime to, string selection, int? slot = null)
    {
        var lines = StatementLines(template, name);
        if (lines.Count == 0) throw new ArgumentException($"没有增值税报表：{template} / {name}");
        var par = slot is { } s ? ParallelOf(s) : null;
        var dec = par?.Decimals ?? Money.Decimals;
        var memo = new Dictionary<int, decimal>();
        decimal Calc(VatStatementLine l, int depth)
        {
            if (memo.TryGetValue(l.LineNo, out var m)) return m;
            if (depth > 30) throw new ArgumentException($"增值税报表行 {l.RowNo} 循环引用");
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
                VatStmtLineType.AccountTotaling => Entries.Where(e => !e.Closing && e.Date >= from && e.Date <= to && AccountMatches(e, l.AccountTotaling))
                    .Sum(e => par != null ? e.Par(par.Slot) : e.Debit - e.Credit),
                VatStmtLineType.RowTotaling => lines.Where(x => x != l && x.RowNo != "" && RowMatch(x.RowNo, l.RowTotaling)).Sum(x => Calc(x, depth + 1)),
                VatStmtLineType.Formula => Math.Round(new FormulaEval(l.Formula, row =>
                    Calc(lines.FirstOrDefault(x => x.RowNo == row && x != l) ?? throw new ArgumentException($"公式 {l.Formula} 引用了没有的行 [{row}]"), depth + 1)).Run(),
                    dec, MidpointRounding.AwayFromZero),
                VatStmtLineType.CarryForward => CarriedBox(template, name, from, l.CarryBox, par?.Currency),
                _ => 0
            };
            return memo[l.LineNo] = l.CalcOpposite ? -raw : raw;
        }
        return lines.Select(l => new VatStmtRow(l, l.Type == VatStmtLineType.Description ? null : Calc(l, 0))).ToList();
    }

    /// The box of the last submitted return before `from`, in LCY or (currency given) in that currency: a return keeps its
    /// amounts in LCY, and in another currency only when it was filed in it (returns made before the 申报币种 was removed).
    decimal CarriedBox(string template, string name, DateTime from, string box, string? currency)
    {
        var prev = VatReturns.Where(r => r.Template == template && r.Statement == name && r.Status == VatReturnStatus.Submitted && r.End < from)
            .OrderByDescending(r => r.End).FirstOrDefault();
        var line = prev?.Lines.FirstOrDefault(x => x.BoxNo == box);
        if (line == null) return 0;
        if (currency == null || line.AmountLcy == 0) return line.AmountLcy;
        if (prev!.Currency == currency) return line.Amount;
        throw new ArgumentException($"上期申报 {prev.No} 只有 {M.Company.Currency} 金额，没有 {currency} 的第 {box} 栏，结转数取不到");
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
        Walk(lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new ArgumentException($"没有报表行 {lineNo}"));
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
            if (VatPeriods.Any(p => p.No == no)) continue;
            var start = new DateTime(year, m, 1);
            var p = new VatReturnPeriod { No = no, Start = start, End = start.AddMonths(1).AddDays(-1), Due = start.AddMonths(1).AddDays(M.Company.VatDueDay - 1) };
            VatPeriods.Add(p);
            made.Add(p);
        }
        VatPeriods.Sort((a, b) => a.Start.CompareTo(b.Start));
        return made;
    }

    public VatReturnPeriod VatPeriod(string no) => VatPeriods.FirstOrDefault(p => p.No == no) ?? throw new ArgumentException($"没有增值税申报期间：{no}");
    public VatReturn Return(string no) => VatReturns.FirstOrDefault(r => r.No == no) ?? throw new ArgumentException($"没有增值税申报：{no}");

    public VatReturn CreateVatReturn(string periodNo, string? template = null, string? statement = null)
    {
        M.RequireModuleFeature(ModuleFeature.VatReturns);
        var p = VatPeriod(periodNo);
        if (p.ReturnNo != null) throw new ArgumentException($"申报期间 {p.No} 已经有申报 {p.ReturnNo}");
        var name = statement != null
            ? M.VatStatementNames.FirstOrDefault(n => n.Name == statement && (template == null || n.Template == template))
            : M.VatStatementNames.FirstOrDefault();
        if (name == null) throw new ArgumentException("没有增值税报表，先建报表");
        var r = new VatReturn { No = $"VATR-{p.No}", PeriodNo = p.No, Start = p.Start, End = p.End, Template = name.Template, Statement = name.Name };
        VatReturns.Add(r);
        p.ReturnNo = r.No;
        return r;
    }

    public VatReturn SuggestReturnLines(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Open) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，只有未结的申报能建议行");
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
        if (r.Status != VatReturnStatus.Open) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，不能发布");
        if (r.Lines.Count == 0) throw new ArgumentException($"{r.No} 还没有行，先建议行");
        r.Status = VatReturnStatus.Released;
        r.ReleasedAt = Now;
        return r;
    }

    public VatReturn ReopenReturn(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Released) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，只有已发布的能重新打开");
        r.Status = VatReturnStatus.Open;
        return r;
    }

    public VatReturn SubmitReturn(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Released) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，要先发布再提交");
        r.Status = VatReturnStatus.Submitted;
        r.SubmittedAt = Now;
        var p = VatPeriod(r.PeriodNo);
        if (p.Status == VatPeriodStatus.Open) p.Status = VatPeriodStatus.Submitted;
        return r;
    }

    // ---------- Calc. and Post VAT Settlement ----------
    IEnumerable<VatEntry> Settleable(DateTime from, DateTime to) => VatEntries.Where(v => !v.Closed && v.Type != VatEntryType.Settlement
        && !v.IsUnrealized && v.PaidWith == "" && v.VatDate >= from && v.VatDate <= to);

    public SettleResult SettleVat(DateTime from, DateTime to, DateTime postingDate, string? docNo, bool post)
    {
        if (post) M.RequireModuleFeature(ModuleFeature.VatReturns, "不能过账增值税结算");
        var open = Settleable(from, to).ToList();
        var lines = open.GroupBy(v => (v.AccountId, v.TaxId, Code: TaxCodeOf(v), v.Type, v.AmountType))
            .Select(g => new SettleLine(g.Key.AccountId, g.Key.TaxId, g.Key.Code, g.Key.Type, g.Key.AmountType, g.Sum(v => v.Base), g.Sum(v => v.Amount), g.Count()))
            .OrderBy(x => x.Type).ThenBy(x => x.TaxCode).ToList();
        var net = -lines.Sum(x => x.Amount);
        var no = docNo ?? $"VATSET-{from:yyyyMM}{(from.Month == to.Month && from.Year == to.Year ? "" : $"-{to:yyyyMM}")}";
        if (!post) return new(lines, net, null, no);

        if (open.Count == 0) throw new ArgumentException($"{from:yyyy-MM-dd} ~ {to:yyyy-MM-dd} 没有未结的增值税分录");
        if (M.Vat.SettlementAccountId == 0) throw new ArgumentException("总账设置里没有填增值税结算科目");
        return Atomic(() =>
        {
            CheckPeriodOpen(postingDate);
            var reg = Open($"计算并过账增值税结算 {from:yyyy-MM-dd} ~ {to:yyyy-MM-dd}", "VATSTMT");
            var pseudo = new GlDoc { Id = 0, No = no, Date = postingDate };
            foreach (var g in lines.Where(x => x.Amount != 0))
                Gl(pseudo, postingDate, new Cell(g.AccountId, $"增值税结算 {g.TaxCode} {g.Type.Text()}"), -g.Amount,
                    $"结转{g.Type.Text()}增值税 {g.TaxCode}（{g.AmountType.Text()}）");
            Gl(pseudo, postingDate, new Cell(M.Vat.SettlementAccountId, "总账设置 · 增值税结算科目"), lines.Sum(x => x.Amount),
                net >= 0 ? $"应交增值税 {from:yyyy-MM}" : $"留抵增值税 {from:yyyy-MM}");
            foreach (var g in open.GroupBy(v => (v.AccountId, v.TaxId, Code: TaxCodeOf(v), v.Type, v.AmountType)))
            {
                var first = g.First();
                var s = new VatEntry
                {
                    No = VatEntries.Count + 1, PostingDate = postingDate, VatDate = postingDate, DocNo = no, DocType = "结算", Type = VatEntryType.Settlement,
                    Base = -g.Sum(v => v.Base), Amount = -g.Sum(v => v.Amount), TaxId = first.TaxId, TaxCode = g.Key.Code, TaxName = first.TaxName,
                    AmountType = first.AmountType, AccountId = first.AccountId, TransactionNo = _txn, RegisterNo = reg.No, Closed = true
                };
                SettlementPar(s, g);
                VatEntries.Add(s);
                foreach (var v in g) { Touch(v); v.Closed = true; v.ClosedByNo = s.No; }
            }
            foreach (var p in VatPeriods.Where(p => p.Start >= from && p.End <= to)) { Touch(p); p.Status = VatPeriodStatus.Closed; }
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
        if (_i < _s.Length) throw Err($"多余的「{_s[_i..]}」");
        return v;
    }

    ArgumentException Err(string why) => new($"公式 {text} 看不懂：{why}");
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
        if (Eat('(')) { var v = Expr(); if (!Eat(')')) throw Err("缺「)」"); return v; }
        if (Eat('['))
        {
            var end = _s.IndexOf(']', _i);
            if (end < 0) throw Err("缺「]」");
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
            if (!Eat('(')) throw Err($"{fn} 后面要有「(」");
            var args = new List<decimal> { Expr() };
            while (Eat(',')) args.Add(Expr());
            if (!Eat(')')) throw Err("缺「)」");
            return fn switch
            {
                "max" => args.Max(), "min" => args.Min(), "abs" when args.Count == 1 => Math.Abs(args[0]),
                _ => throw Err($"不认识的函数 {fn}（max / min / abs）")
            };
        }
        throw Err("缺数或 [行号]");
    }
}
