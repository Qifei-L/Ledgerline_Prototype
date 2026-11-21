namespace Ledgerline.Prototypes.GeneralLedger;

/// 类型 of a VAT entry. 结算 entries are written by Calc. and Post VAT Settlement.
public enum VatEntryType { Purchase, Sale, Settlement }

public enum VatPeriodStatus { Open, Submitted, Closed }
/// BC: Open → Released → Submitted → Accepted → Closed (Rejected is not modelled: reopen a released return instead).
public enum VatReturnStatus { Open, Released, Submitted, Accepted, Closed }

public static class VatText
{
    public static string Text(this VatEntryType t) => t switch { VatEntryType.Sale => "销售", VatEntryType.Purchase => "采购", _ => "结算" };
    public static string Text(this VatPeriodStatus s) => s switch { VatPeriodStatus.Submitted => "已提交", VatPeriodStatus.Closed => "已关", _ => "开" };
    public static string Text(this VatReturnStatus s) => s switch
    {
        VatReturnStatus.Released => "已发布", VatReturnStatus.Submitted => "已提交", VatReturnStatus.Accepted => "已接受", VatReturnStatus.Closed => "已关闭", _ => "未结"
    };

    public static VatEntryType? ParsePostingType(string? s) => s switch
    {
        null or "" => null,
        "sale" or "sales" or "销售" => VatEntryType.Sale,
        "purchase" or "采购" => VatEntryType.Purchase,
        _ => throw new ArgumentException($"过账类型看不懂：{s}（sale / purchase）")
    };
}

/// 增值税分录 (VAT Entry): appended at posting, one per document, VAT posting setup row and repartition line. Amounts carry the
/// G/L sign: sales VAT is negative (credit), purchase VAT positive. Each carries its repartition line's report tags.
/// An unrealized entry has no base or amount yet: they wait in the Unrealized fields until a payment or a tax payment realizes them,
/// which appends a realized entry (UnrealizedEntryNo points back). Only settlement and realization change an entry.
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
    public string VatBus { get; set; } = "";
    public string VatProd { get; set; } = "";
    public string Identifier { get; set; } = "";
    public VatCalcType CalcType { get; set; }
    public int VatSetupId { get; set; }
    /// Which repartition line (index in the row's lines for this document) and its report tags.
    public int RepIndex { get; set; }
    public List<string> Tags { get; set; } = new();
    /// 税组 (TaxEngine.cs): which tax of the row's group (1, 2, ...; 0 = the row's single tax), its 税种 (VAT, PLT, CT, ...) and name.
    /// The base is that tax's own base (VAT after PLT: net + PLT).
    public int TaxNo { get; set; }
    public string TaxType { get; set; } = "";
    public string TaxName { get; set; } = "";
    /// 开票客户 / 付款供应商 and 税号.
    public int ContactId { get; set; }
    public string VatRegNo { get; set; } = "";
    /// The G/L account the VAT went to (closed by settlement); for an unrealized entry the unrealized account.
    public int AccountId { get; set; }
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    /// 未实现税基 / 税额, what is still unrealized, and where the tax goes when realized.
    public decimal UnrealizedBase { get; set; }
    public decimal UnrealizedAmount { get; set; }
    public decimal RemainingUnrealizedBase { get; set; }
    public decimal RemainingUnrealizedAmount { get; set; }
    public int RealAccountId { get; set; }
    public bool RealNonDeductible { get; set; }
    /// 未实现分录号: on a realized entry, the unrealized entry it realized.
    public int UnrealizedEntryNo { get; set; }
    /// 缴税单据 (e.g. PP36): the VAT owed on this entry is paid and closed by that tax payment, not by the periodic settlement.
    public string PaidWith { get; set; } = "";
    /// A realized entry written by a customer / vendor application (unapplying it reverses this entry).
    public int CvApplicationNo { get; set; }
    /// 已结 / 结算分录号
    public bool Closed { get; set; }
    public int ClosedByNo { get; set; }
    public bool Reversed { get; set; }
    public int ReversedByNo { get; set; }
    public int ReversalOfNo { get; set; }

    public bool IsUnrealized => UnrealizedAmount != 0 || UnrealizedBase != 0;
    public VatEntry Copy() { var c = (VatEntry)MemberwiseClone(); c.Tags = Tags.ToList(); return c; }
}

/// 增值税申报期间 (VAT Return Period).
public class VatReturnPeriod
{
    public string No { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public DateTime Due { get; set; }
    public VatPeriodStatus Status { get; set; }
    public string? ReturnNo { get; set; }
}

/// 增值税申报 (VAT Return): boxes filled from the VAT statement, in the return currency (and in LCY beside it).
public class VatReturn
{
    public string No { get; set; } = "";
    public string PeriodNo { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Template { get; set; } = "";
    public string Statement { get; set; } = "";
    /// open / closed / all: which VAT entries the suggested lines counted.
    public string Selection { get; set; } = "all";
    public VatReturnStatus Status { get; set; }
    public DateTime? SuggestedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    /// 申报币种 and the rate used (1 LCY = Rate); blank currency = LCY.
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
    /// In the return currency; AmountLcy in the books' currency.
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
}

public record VatStmtRow(VatStatementLine Line, decimal? Amount);
/// What one repartition share writes to the VAT ledger (amounts already carry the G/L sign).
public record VatDraft(VatEntryType Type, VatSetup Setup, decimal Base, decimal Amount, decimal NonDeductible, int AccountId, int RepIndex, List<string> Tags,
    decimal UnrealBase = 0, decimal UnrealAmount = 0, int RealAccountId = 0, bool RealNonDeductible = false, string PaidWith = "", int TaxNo = 0);
public record SettleLine(int AccountId, string VatBus, string VatProd, VatEntryType Type, VatCalcType Calc, decimal Base, decimal Amount, int Count);
public record SettleResult(List<SettleLine> Lines, decimal NetPayable, GlRegister? Register, string DocNo);
/// Return currency conversion: each entry's amount × Rate, rounded to Decimals (half away from zero).
public record ReturnConv(string Currency, decimal Rate, int Decimals, DateTime RateDate, string Source);
/// 缴税 (tax payment, e.g. PP36): pays the VAT owed on the form's entries in [From, To] and realizes their unrealized input VAT.
public record TaxPaymentReq(string Form, DateTime From, DateTime To, DateTime Date, string? Bank = null, string? DocNo = null);

public partial class GlBook
{
    public List<VatEntry> VatEntries { get; } = new();
    public List<VatReturnPeriod> VatPeriods { get; } = new();
    public List<VatReturn> VatReturns { get; } = new();

    DateTime Now => M.Clock ?? DateTime.Now;

    // ---------- posting ----------
    /// No posting with a VAT date in a closed VAT return period (BC: 控制增值税期间 = 阻止在已关期间过账).
    public void CheckVatPeriod(DateTime vatDate)
    {
        var p = VatPeriods.FirstOrDefault(x => x.Start <= vatDate && vatDate <= x.End);
        if (p is { Status: VatPeriodStatus.Closed }) throw new ArgumentException($"增值税日期 {vatDate:yyyy-MM-dd} 所在的申报期间 {p.No} 已关，不能再过账");
    }

    /// Append a VAT entry, or add to the one this posting already made for the same setup row, repartition line, type and account.
    void AddVatEntry(GlDoc d, string docType, VatDraft v, DateTime? vatDate = null)
    {
        var c = M.ContactById(d.ContactId);
        var unreal = v.UnrealAmount != 0 || v.UnrealBase != 0;
        var last = VatEntries.LastOrDefault(x => x.TransactionNo == _txn && x.DocId == d.Id && x.DocNo == d.No && x.Type == v.Type
            && x.VatSetupId == v.Setup.Id && x.AccountId == v.AccountId && x.RepIndex == v.RepIndex && x.TaxNo == v.TaxNo && x.IsUnrealized == unreal && x.UnrealizedEntryNo == 0);
        if (last != null)
        {
            last.Base += v.Base; last.Amount += v.Amount; last.NonDeductible += v.NonDeductible;
            last.UnrealizedBase += v.UnrealBase; last.UnrealizedAmount += v.UnrealAmount;
            last.RemainingUnrealizedBase += v.UnrealBase; last.RemainingUnrealizedAmount += v.UnrealAmount;
            return;
        }
        var tax = v.Setup.TaxAt(v.TaxNo);
        VatEntries.Add(new VatEntry
        {
            TaxNo = v.TaxNo, TaxType = tax?.TaxType ?? "", TaxName = tax?.Name ?? "",
            No = VatEntries.Count + 1, PostingDate = d.Date, VatDate = vatDate ?? d.VatDate ?? d.Date, DocId = d.Id, DocNo = d.No, DocType = docType,
            Type = v.Type, Base = v.Base, Amount = v.Amount, NonDeductible = v.NonDeductible,
            VatBus = v.Setup.VatBus, VatProd = v.Setup.VatProd, Identifier = tax == null ? v.Setup.Identifier : tax.Identifier != "" ? tax.Identifier : v.Setup.Identifier != "" ? v.Setup.Identifier : tax.TaxType, CalcType = v.Setup.CalcType, VatSetupId = v.Setup.Id,
            RepIndex = v.RepIndex, Tags = v.Tags.ToList(),
            UnrealizedBase = v.UnrealBase, UnrealizedAmount = v.UnrealAmount, RemainingUnrealizedBase = v.UnrealBase, RemainingUnrealizedAmount = v.UnrealAmount,
            RealAccountId = v.RealAccountId, RealNonDeductible = v.RealNonDeductible, PaidWith = v.PaidWith,
            ContactId = d.ContactId, VatRegNo = c?.VatRegNo ?? "", AccountId = v.AccountId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
        });
    }

    /// The tax on one document line (null when the line has no VAT posting setup row).
    /// qty: the line's quantity (a 固定金额 tax of a group needs it).
    public static TaxCalc? LineTax(GlDoc d, VatSetup? tax, decimal amount, decimal? fullVatBase = null, decimal qty = 0)
    {
        if (tax == null) return fullVatBase == null ? null : throw new ArgumentException("增值税基数只能填在有增值税过账设置的全额税行上");
        var use = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo ? TaxUse.Sale : TaxUse.Purchase;
        var doc = d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo ? TaxDoc.CreditMemo : TaxDoc.Invoice;
        return TaxEngine.Compute(tax, use, doc, amount, fullVatBase: fullVatBase, qty: qty);
    }

    /// The line's amount excluding tax (what goes to revenue / purchases): 0 for a full-VAT line.
    public static decimal NetOf(TaxCalc? c, decimal amount) => c == null ? amount : c.FullVat ? 0 : c.Base;

    /// The repartition shares of one line as G/L drafts and VAT drafts. g = the G/L sign of a positive share
    /// (+1: purchase invoice, sales credit memo, a debit journal line; −1 the other way round). lineAccount = the line's own account
    /// (non-deductible shares with no account of their own end up there; the caller adds them to the line).
    public static void Distribute(VatSetup v, TaxCalc c, int g, int lineAccount, string memo, List<(Cell Acc, decimal Amount, string Memo)> gl, List<VatDraft> vat)
    {
        var undo = c.Doc == TaxDoc.CreditMemo ? "冲" : "";
        foreach (var p in c.Parts)
        {
            var r = p.Rep;
            // 税组: each tax names itself (公共照明税, 消费税 ...) on the G/L lines and its source.
            var gt = v.TaxAt(p.TaxNo);
            var src = $"增值税过账设置 {v.Code} · {(gt == null ? "" : $"税 {p.TaxNo} {gt.Label} · ")}{c.Use.Text()}{c.Doc.Text()}分配行 {p.Index + 1}";
            var what = r.Percent < 0 ? "应交税（反向征收）" : r.IsNonDeductible ? "不可抵扣进项税" : c.Use == TaxUse.Sale ? "销项税" : "进项税";
            if (gt != null && gt.TaxType != "VAT") what = r.IsNonDeductible ? $"{gt.Name}（不可抵扣，计入成本）" : gt.Name;
            if (c.FullVat) what += "（全额税）";
            var amt = g * p.Amount;
            var bas = g * p.Base;
            var paidWith = v.Unrealized == UnrealizedType.TaxPayment && p.EntryType == VatEntryType.Sale ? v.TaxPaymentForm : "";
            if (v.Unrealized != UnrealizedType.None && r.Unrealized)
            {
                var interim = c.Use == TaxUse.Sale ? v.UnrealizedSalesAccountId : v.UnrealizedPurchAccountId;
                if (interim == 0) throw new ArgumentException($"增值税过账设置 {v.Code} 没有填{c.Use.Text()}未实现增值税科目");
                gl.Add((new Cell(interim, src + " · 未实现"), amt, $"{memo} {undo}{what}（未实现）"));
                vat.Add(new VatDraft(p.EntryType, v, 0, 0, 0, interim, p.Index, r.Tags, bas, amt, r.AccountId == 0 ? lineAccount : r.AccountId, r.IsNonDeductible, paidWith, p.TaxNo));
                continue;
            }
            if (r.IsNonDeductible)
            {
                if (r.AccountId != 0) gl.Add((new Cell(r.AccountId, src), amt, $"{memo} {undo}{what}"));
                vat.Add(new VatDraft(p.EntryType, v, bas, 0, amt, r.AccountId == 0 ? lineAccount : r.AccountId, p.Index, r.Tags, TaxNo: p.TaxNo));
                continue;
            }
            gl.Add((new Cell(r.AccountId, src), amt, $"{memo} {undo}{what}"));
            vat.Add(new VatDraft(p.EntryType, v, bas, amt, 0, r.AccountId, p.Index, r.Tags, PaidWith: paidWith, TaxNo: p.TaxNo));
        }
        // A row with no repartition lines still reports its base.
        if (c.Parts.Count == 0 && !v.IsGroup)
            vat.Add(new VatDraft(c.Use == TaxUse.Sale ? VatEntryType.Sale : VatEntryType.Purchase, v, g * c.Base, 0, 0, lineAccount, 0, []));
    }

    /// VAT on one sales / purchase document line: posts the tax shares and the VAT entries.
    /// Returns what the customer pays / the vendor charges on top of the net amount, and the non-deductible part that goes into the line.
    (decimal Charged, decimal IntoLine) PostLineVat(GlDoc d, GlLine l, Item item, VatSetup? tax, TaxCalc? c, int lineAccount)
    {
        if (tax == null || c == null) return (0, 0);
        if (c.FullVat && item.Type == ItemType.Inventory) throw new ArgumentException($"{item.Name} 是库存商品，不能用全额税的增值税过账设置 {tax.Code}");
        // G/L sign of a positive share: a purchase invoice debits input VAT, a sales invoice credits output VAT; credit memos the other way.
        var g = d.Kind is GlKind.PurchaseInvoice or GlKind.SalesCreditMemo ? 1 : -1;
        var gl = new List<(Cell Acc, decimal Amount, string Memo)>();
        var vat = new List<VatDraft>();
        Distribute(tax, c, g, lineAccount, item.Name, gl, vat);
        foreach (var (acc, amt, memo) in gl) Gl(d, d.Date, acc, amt, memo, 0, item.Id, l);
        foreach (var v in vat) AddVatEntry(d, d.Kind.Text(), v);
        return (c.Charged, c.IntoLine);
    }

    /// A journal line with a 过账类型 and VAT groups: its amount includes VAT (reverse charge: the amount is the base);
    /// split it into base and VAT (BC's general journal). Returns the G/L drafts (the line's own account first) and the VAT entries.
    public (List<(Cell Acc, decimal Amount, string Memo)> Gl, List<VatDraft> Vat) SplitJournalVat(Cell acc, decimal amount, VatEntryType type, VatSetup v, string memo)
    {
        var gl = new List<(Cell, decimal, string)>();
        var vat = new List<VatDraft>();
        var g = amount < 0 ? -1 : 1;
        var c = TaxEngine.Compute(v, type == VatEntryType.Sale ? TaxUse.Sale : TaxUse.Purchase, TaxDoc.Invoice, Math.Abs(amount),
            amountIncludesTax: v.CalcType == VatCalcType.Normal);
        var shares = new List<(Cell, decimal, string)>();
        Distribute(v, c, g, acc.Id, memo, shares, vat);
        if (!c.FullVat) gl.Add((acc, g * (c.Base + c.IntoLine), memo));
        gl.AddRange(shares);
        return (gl, vat);
    }

    /// Reversing a journal transaction reverses its VAT entries too (not once they are settled or realized).
    void CheckVatReversible(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && v.Type != VatEntryType.Settlement))
        {
            if (v.Closed) throw new ArgumentException($"增值税分录 #{v.No} 已经结算（结算分录 #{v.ClosedByNo}），不能冲销");
            if (v.IsUnrealized && v.RemainingUnrealizedAmount != v.UnrealizedAmount) throw new ArgumentException($"增值税分录 #{v.No} 的未实现增值税已经实现，不能冲销");
            if (v.UnrealizedEntryNo != 0) throw new ArgumentException($"增值税分录 #{v.No} 是实现未实现增值税的分录，不能单独冲销");
            CheckVatPeriod(v.VatDate);
        }
    }

    void ReverseVat(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && v.Type != VatEntryType.Settlement && !v.Reversed).ToList())
        {
            var r = v.Copy();
            r.No = VatEntries.Count + 1; r.Base = -v.Base; r.Amount = -v.Amount; r.NonDeductible = -v.NonDeductible;
            r.UnrealizedBase = -v.UnrealizedBase; r.UnrealizedAmount = -v.UnrealizedAmount;
            r.RemainingUnrealizedBase = 0; r.RemainingUnrealizedAmount = 0; v.RemainingUnrealizedBase = 0; v.RemainingUnrealizedAmount = 0;
            r.TransactionNo = _txn; r.RegisterNo = _reg?.No ?? 0; r.Reversed = true; r.ReversalOfNo = v.No; r.ReversedByNo = 0; r.Closed = false; r.ClosedByNo = 0;
            VatEntries.Add(r);
            v.Reversed = true;
            v.ReversedByNo = r.No;
        }
    }

    // ---------- unrealized VAT ----------
    /// G/L lines that realize unrealized entries: the tax moves from the unrealized account to its real account.
    public static List<(int Acc, decimal Amount, string Memo)> RealizeLines(IEnumerable<VatEntry> pending) => pending.SelectMany(u => new[]
    {
        (u.RealAccountId, u.RemainingUnrealizedAmount, $"实现增值税（分录 #{u.No} {u.DocNo}）"),
        (u.AccountId, -u.RemainingUnrealizedAmount, $"转出未实现增值税（分录 #{u.No} {u.DocNo}）")
    }).ToList();

    /// After the realizing document is posted: one realized VAT entry per unrealized entry, dated the realization date.
    void Realize(GlDoc d, string docType, List<VatEntry> pending, DateTime date)
    {
        foreach (var u in pending)
        {
            var setup = M.Tax(u.VatSetupId)!;
            AddVatEntry(d, docType, new VatDraft(u.Type, setup, u.RemainingUnrealizedBase, u.RealNonDeductible ? 0 : u.RemainingUnrealizedAmount,
                u.RealNonDeductible ? u.RemainingUnrealizedAmount : 0, u.RealAccountId, u.RepIndex, u.Tags, TaxNo: u.TaxNo), date);
            var e = VatEntries[^1];
            e.UnrealizedEntryNo = u.No; e.ContactId = u.ContactId; e.VatRegNo = u.VatRegNo;
            u.RemainingUnrealizedBase = 0; u.RemainingUnrealizedAmount = 0;
        }
    }

    /// Unrealized entries of an invoice that its payment realizes (未实现增值税类型 = 收付款时实现).
    public List<VatEntry> PendingAtPayment(GlDoc inv) => VatEntries.Where(v => v.DocId == inv.Id && v.DocNo == inv.No && v.RemainingUnrealizedAmount != 0
        && M.Tax(v.VatSetupId)?.Unrealized == UnrealizedType.Payment).ToList();

    /// 缴税 (e.g. PP36): pay the VAT owed on the form's entries of [From, To] to the tax office and realize the matching unrealized
    /// input VAT, dated the payment date (so it is credited on that month's return).
    public GlDoc PostTaxPayment(TaxPaymentReq r)
    {
        // 1. What the form owes, and what it realizes.
        var owed = VatEntries.Where(v => v.PaidWith == r.Form && !v.IsUnrealized && !v.Closed && v.Type != VatEntryType.Settlement
            && v.VatDate >= r.From && v.VatDate <= r.To).ToList();
        var pending = VatEntries.Where(v => v.RemainingUnrealizedAmount != 0 && v.VatDate >= r.From && v.VatDate <= r.To
            && M.Tax(v.VatSetupId) is { Unrealized: UnrealizedType.TaxPayment } s && s.TaxPaymentForm == r.Form).ToList();
        if (owed.Count == 0 && pending.Count == 0) throw new ArgumentException($"{r.From:yyyy-MM-dd} ~ {r.To:yyyy-MM-dd} 没有要用 {r.Form} 缴的增值税");
        CheckVatPeriod(r.Date);
        var bank = (r.Bank == null ? M.BankAccounts.FirstOrDefault() : M.BankAccounts.FirstOrDefault(b => b.Code == r.Bank))
            ?? throw new ArgumentException($"找不到银行账户：{r.Bank}");

        // 2. The document: the owed VAT accounts are cleared against the bank; unrealized input VAT moves to its real account.
        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.Origin = $"缴税 {r.Form} {r.From:yyyy-MM}";
        GlLine J(int acc, decimal dmc, string m) => new() { AccountId = acc, Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, Memo = m };
        foreach (var g in owed.GroupBy(v => v.AccountId)) d.Lines.Add(J(g.Key, -g.Sum(v => v.Amount), $"缴纳 {r.Form} 增值税"));
        var paid = -owed.Sum(v => v.Amount);
        if (paid != 0) d.Lines.Add(J(bank.AccountId, -paid, $"缴纳 {r.Form} 增值税"));
        foreach (var (acc, amt, memo) in RealizeLines(pending)) d.Lines.Add(J(acc, amt, memo));
        if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException(err); }

        // 3. The owed entries are closed by this payment (like a settlement); the input VAT is realized.
        if (owed.Count > 0)
        {
            var s = new VatEntry
            {
                No = VatEntries.Count + 1, PostingDate = r.Date, VatDate = r.Date, DocId = d.Id, DocNo = d.No, DocType = "缴税", Type = VatEntryType.Settlement,
                Base = -owed.Sum(v => v.Base), Amount = -owed.Sum(v => v.Amount), VatBus = owed[0].VatBus, VatProd = owed[0].VatProd,
                Identifier = owed[0].Identifier, CalcType = owed[0].CalcType, VatSetupId = owed[0].VatSetupId, AccountId = owed[0].AccountId,
                TransactionNo = _txn, RegisterNo = _reg?.No ?? 0, Closed = true, PaidWith = r.Form
            };
            VatEntries.Add(s);
            foreach (var v in owed) { v.Closed = true; v.ClosedByNo = s.No; }
        }
        Realize(d, "缴税", pending, r.Date);
        return d;
    }

    // ---------- VAT statement ----------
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

    /// The VAT entries a 增值税分录汇总 or 标签汇总 line adds up (blank groups = any).
    public IEnumerable<VatEntry> LineEntries(VatStatementLine l, DateTime from, DateTime to, string selection) =>
        VatEntries.Where(v => v.Type != VatEntryType.Settlement && v.VatDate >= from && v.VatDate <= to && Selected(v, selection)
            && (l.PostingType == null || v.Type == l.PostingType)
            && (l.Type == VatStmtLineType.TagTotaling
                ? TagMatch(v.Tags, l.Tags)
                : (l.VatBus == "" || v.VatBus == l.VatBus) && (l.VatProd == "" || v.VatProd == l.VatProd)));

    /// The WHT entries a 标签汇总 line adds up (WHT uses the same repartition lines and tags).
    public IEnumerable<WhtEntry> LineWhtEntries(VatStatementLine l, DateTime from, DateTime to) => l.Type != VatStmtLineType.TagTotaling ? [] :
        WhtEntries.Where(w => w.Date >= from && w.Date <= to && TagMatch(w.Tags, l.Tags)
            && (l.PostingType == null || (l.PostingType == VatEntryType.Sale) == (w.Type == WhtEntryType.Sale)));

    /// The return currency for a period (null = the books' currency): the company's return currency at the rate dated the
    /// period's last day, or the last one before it.
    public ReturnConv? ReturnConversion(DateTime periodEnd)
    {
        var cur = M.Company.ReturnCurrency;
        if (cur == "" || cur == M.Company.Currency) return null;
        var rate = M.ReturnRates.Where(x => x.Currency == cur && x.Date <= periodEnd && (M.Company.ReturnRateSource == "" || x.Source == M.Company.ReturnRateSource))
            .OrderByDescending(x => x.Date).FirstOrDefault()
            ?? throw new ArgumentException($"没有 {periodEnd:yyyy-MM-dd} 或之前的 {cur} 申报汇率（来源 {M.Company.ReturnRateSource}），先录汇率");
        return new ReturnConv(cur, rate.Rate, M.Company.ReturnCurrencyDecimals, rate.Date, rate.Source);
    }

    /// Every line's amount for the period, in the books' currency, or converted when conv is given (each entry converted and rounded).
    /// 行合计 adds the referenced lines' amounts (after their own sign); 公式 evaluates; 上期结转 takes the previous return's box.
    public List<VatStmtRow> CalcStatement(string template, string name, DateTime from, DateTime to, string selection, ReturnConv? conv = null)
    {
        var lines = StatementLines(template, name);
        if (lines.Count == 0) throw new ArgumentException($"没有增值税报表：{template} / {name}");
        var dec = conv?.Decimals ?? Money.Decimals;
        decimal X(decimal v) => conv == null ? v : Math.Round(v * conv.Rate, dec, MidpointRounding.AwayFromZero);
        var memo = new Dictionary<int, decimal>();
        decimal Calc(VatStatementLine l, int depth)
        {
            if (memo.TryGetValue(l.LineNo, out var m)) return m;
            if (depth > 30) throw new ArgumentException($"增值税报表行 {l.RowNo} 循环引用");
            decimal Pick(VatEntry v) => l.AmountType switch { VatAmountType.Base => v.Base, VatAmountType.NonDeductible => v.NonDeductible, _ => v.Amount };
            decimal raw = l.Type switch
            {
                VatStmtLineType.VatEntryTotaling or VatStmtLineType.TagTotaling =>
                    LineEntries(l, from, to, selection).Sum(v => X(Pick(v)))
                    + LineWhtEntries(l, from, to).Sum(w => X(l.AmountType switch { VatAmountType.Base => w.Base, VatAmountType.Amount => w.Amount, _ => 0 })),
                VatStmtLineType.AccountTotaling => X(Entries.Where(e => !e.Closing && e.Date >= from && e.Date <= to && AccountMatches(e, l.AccountTotaling)).Sum(e => e.Debit - e.Credit)),
                VatStmtLineType.RowTotaling => lines.Where(x => x != l && x.RowNo != "" && RowMatch(x.RowNo, l.RowTotaling)).Sum(x => Calc(x, depth + 1)),
                VatStmtLineType.Formula => Math.Round(new FormulaEval(l.Formula, row =>
                    Calc(lines.FirstOrDefault(x => x.RowNo == row && x != l) ?? throw new ArgumentException($"公式 {l.Formula} 引用了没有的行 [{row}]"), depth + 1)).Run(),
                    dec, MidpointRounding.AwayFromZero),
                VatStmtLineType.CarryForward => CarriedBox(template, name, from, l.CarryBox, conv != null),
                _ => 0
            };
            return memo[l.LineNo] = l.CalcOpposite ? -raw : raw;
        }
        return lines.Select(l => new VatStmtRow(l, l.Type == VatStmtLineType.Description ? null : Calc(l, 0))).ToList();
    }

    /// 上期结转: the box on the latest submitted return of the same statement that ended before this period.
    decimal CarriedBox(string template, string name, DateTime from, string box, bool returnCurrency)
    {
        var prev = VatReturns.Where(r => r.Template == template && r.Statement == name && r.Status >= VatReturnStatus.Submitted && r.End < from)
            .OrderByDescending(r => r.End).FirstOrDefault();
        var line = prev?.Lines.FirstOrDefault(x => x.BoxNo == box);
        return line == null ? 0 : returnCurrency ? line.Amount : line.AmountLcy;
    }

    /// The VAT entries behind a line (行合计 / 公式: behind every line it refers to).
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

    // ---------- VAT return periods and returns ----------
    public List<VatReturnPeriod> CreateVatPeriods(int year)
    {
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

    /// 建议行: one line per statement line with a 栏号, amounts for the period in the return currency and in LCY.
    public VatReturn SuggestReturnLines(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Open) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，只有未结的申报能建议行");
        var conv = ReturnConversion(r.End);
        var lcy = CalcStatement(r.Template, r.Statement, r.Start, r.End, r.Selection);
        var fx = conv == null ? lcy : CalcStatement(r.Template, r.Statement, r.Start, r.End, r.Selection, conv);
        r.Currency = conv?.Currency ?? M.Company.Currency;
        r.Rate = conv?.Rate ?? 1; r.RateDate = conv?.RateDate; r.RateSource = conv?.Source ?? "";
        r.Lines = lcy.Zip(fx).Where(x => x.First.Line.BoxNo != "")
            .Select(x => new VatReturnLine { BoxNo = x.First.Line.BoxNo, RowNo = x.First.Line.RowNo, Description = x.First.Line.Description,
                Amount = x.Second.Amount ?? 0, AmountLcy = x.First.Amount ?? 0 }).ToList();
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

    /// 提交 (simulated): nothing is sent anywhere; the return and its period are marked submitted.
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

    /// 已接受 (manual): the tax authority accepted the submitted return (no connection to it: the user records it).
    public VatReturn AcceptReturn(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Submitted) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，只有已提交的申报能标为已接受");
        r.Status = VatReturnStatus.Accepted;
        return r;
    }

    /// 关闭: the period's VAT is settled (no open settleable entries left), so the return and its period are closed.
    public VatReturn CloseReturn(string no)
    {
        var r = Return(no);
        if (r.Status is not (VatReturnStatus.Submitted or VatReturnStatus.Accepted)) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，要先提交（或标为已接受）再关闭");
        if (Settleable(r.Start, r.End).Count() is > 0 and var n)
            throw new ArgumentException($"{r.Start:yyyy-MM-dd} ~ {r.End:yyyy-MM-dd} 还有 {n} 条未结的增值税分录：先计算并过账增值税结算");
        r.Status = VatReturnStatus.Closed;
        VatPeriod(r.PeriodNo).Status = VatPeriodStatus.Closed;
        return r;
    }

    // ---------- Calc. and Post VAT Settlement ----------
    /// The entries a settlement closes: realized, open, in [from, to]; VAT owed that a tax payment (e.g. PP36) pays stays out.
    IEnumerable<VatEntry> Settleable(DateTime from, DateTime to) => VatEntries.Where(v => !v.Closed && v.Type != VatEntryType.Settlement
        && !v.IsUnrealized && v.PaidWith == "" && v.VatDate >= from && v.VatDate <= to);

    /// Close the open VAT entries of [from, to]: each VAT account is cleared and the net goes to the VAT settlement account.
    /// post = false only calculates (the test report).
    public SettleResult SettleVat(DateTime from, DateTime to, DateTime postingDate, string? docNo, bool post)
    {
        var open = Settleable(from, to).ToList();
        var lines = open.GroupBy(v => (v.AccountId, v.VatBus, v.VatProd, v.Type, v.CalcType))
            .Select(g => new SettleLine(g.Key.AccountId, g.Key.VatBus, g.Key.VatProd, g.Key.Type, g.Key.CalcType, g.Sum(v => v.Base), g.Sum(v => v.Amount), g.Count()))
            .OrderBy(x => x.Type).ThenBy(x => x.VatBus).ThenBy(x => x.VatProd).ToList();
        var net = -lines.Sum(x => x.Amount);
        var no = docNo ?? $"VATSET-{from:yyyyMM}{(from.Month == to.Month && from.Year == to.Year ? "" : $"-{to:yyyyMM}")}";
        if (!post) return new(lines, net, null, no);

        if (open.Count == 0) throw new ArgumentException($"{from:yyyy-MM-dd} ~ {to:yyyy-MM-dd} 没有未结的增值税分录");
        if (M.Vat.SettlementAccountId == 0) throw new ArgumentException("总账设置里没有填增值税结算科目");
        if (!InRange(postingDate)) throw new ArgumentException($"过账日期 {postingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        var reg = Open($"计算并过账增值税结算 {from:yyyy-MM-dd} ~ {to:yyyy-MM-dd}", "VATSTMT");
        var pseudo = new GlDoc { Id = 0, No = no, Date = postingDate };
        foreach (var g in lines.Where(x => x.Amount != 0))
            Gl(pseudo, postingDate, new Cell(g.AccountId, $"增值税结算 {g.VatBus}×{g.VatProd} {g.Type.Text()}"), -g.Amount,
                $"结转{g.Type.Text()}增值税 {g.VatBus}×{g.VatProd}（{g.Calc.Text()}）");
        Gl(pseudo, postingDate, new Cell(M.Vat.SettlementAccountId, "总账设置 · 增值税结算科目"), lines.Sum(x => x.Amount),
            net >= 0 ? $"应交增值税 {from:yyyy-MM}" : $"留抵增值税 {from:yyyy-MM}");
        foreach (var g in open.GroupBy(v => (v.AccountId, v.VatBus, v.VatProd, v.Type, v.CalcType)))
        {
            var first = g.First();
            var s = new VatEntry
            {
                No = VatEntries.Count + 1, PostingDate = postingDate, VatDate = postingDate, DocNo = no, DocType = "结算", Type = VatEntryType.Settlement,
                Base = -g.Sum(v => v.Base), Amount = -g.Sum(v => v.Amount), VatBus = first.VatBus, VatProd = first.VatProd, Identifier = first.Identifier,
                CalcType = first.CalcType, VatSetupId = first.VatSetupId, AccountId = first.AccountId, TransactionNo = _txn, RegisterNo = reg.No, Closed = true
            };
            VatEntries.Add(s);
            // Touch: a preview (DryRun) puts the entries and periods back.
            foreach (var v in g) { Touch(v); v.Closed = true; v.ClosedByNo = s.No; }
        }
        foreach (var p in VatPeriods.Where(p => p.Start >= from && p.End <= to)) { Touch(p); p.Status = VatPeriodStatus.Closed; }
        Close();
        return new(lines, net, reg, no);
    }
}

/// A small formula evaluator for statement lines: [row] references, numbers, + − × ÷ (also * /), parentheses, max(…), min(…), abs(…).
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
        throw Err(_i < _s.Length ? $"「{_s[_i]}」" : "意外结束");
    }
}
