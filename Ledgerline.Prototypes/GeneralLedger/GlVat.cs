namespace Ledgerline.Prototypes.GeneralLedger;

/// 类型 of a VAT entry. 结算 entries are written by Calc. and Post VAT Settlement.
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

/// 增值税分录 (VAT Entry): appended at posting, one per document and VAT posting setup row. Amounts carry the G/L sign:
/// sales VAT is negative (credit), purchase VAT positive. Only settlement changes it: Closed and ClosedByNo.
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
    /// 开票客户 / 付款供应商 and 税号.
    public int ContactId { get; set; }
    public string VatRegNo { get; set; } = "";
    /// The G/L account the VAT went to (closed by settlement).
    public int AccountId { get; set; }
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    /// 已结 / 结算分录号
    public bool Closed { get; set; }
    public int ClosedByNo { get; set; }
    public bool Reversed { get; set; }
    public int ReversedByNo { get; set; }
    public int ReversalOfNo { get; set; }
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

/// 增值税申报 (VAT Return): boxes filled from the VAT statement.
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
    public List<VatReturnLine> Lines { get; set; } = new();
}

public class VatReturnLine
{
    public string BoxNo { get; set; } = "";
    public string RowNo { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
}

public record VatStmtRow(VatStatementLine Line, decimal? Amount);
public record VatDraft(VatEntryType Type, VatSetup Setup, decimal Base, decimal Amount, decimal NonDeductible, int AccountId);
public record SettleLine(int AccountId, string VatBus, string VatProd, VatEntryType Type, VatCalcType Calc, decimal Base, decimal Amount, int Count);
public record SettleResult(List<SettleLine> Lines, decimal NetPayable, GlRegister? Register, string DocNo);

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

    /// Append a VAT entry, or add to the one this posting already made for the same setup row, type and account.
    void AddVatEntry(GlDoc d, string docType, VatDraft v)
    {
        var c = M.ContactById(d.ContactId);
        var last = VatEntries.LastOrDefault(x => x.TransactionNo == _txn && x.DocId == d.Id && x.DocNo == d.No && x.Type == v.Type
            && x.VatSetupId == v.Setup.Id && x.AccountId == v.AccountId);
        if (last != null) { last.Base += v.Base; last.Amount += v.Amount; last.NonDeductible += v.NonDeductible; return; }
        VatEntries.Add(new VatEntry
        {
            No = VatEntries.Count + 1, PostingDate = d.Date, VatDate = d.VatDate ?? d.Date, DocId = d.Id, DocNo = d.No, DocType = docType,
            Type = v.Type, Base = v.Base, Amount = v.Amount, NonDeductible = v.NonDeductible,
            VatBus = v.Setup.VatBus, VatProd = v.Setup.VatProd, Identifier = v.Setup.Identifier, CalcType = v.Setup.CalcType, VatSetupId = v.Setup.Id,
            ContactId = d.ContactId, VatRegNo = c?.VatRegNo ?? "", AccountId = v.AccountId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
        });
    }

    /// VAT on one sales / purchase document line: posts the VAT G/L entries and the VAT entries.
    /// Returns the VAT the customer pays / the vendor charges on top of the net amount, and the non-deductible part (goes to cost).
    (decimal Charged, decimal NonDeductible) PostLineVat(GlDoc d, GlLine l, Item item, VatSetup? tax, decimal net, GlDoc? orig)
    {
        if (tax == null) return (0, 0);
        var sales = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo;
        // G/L sign of the base: a sales invoice is a credit (−), a purchase invoice a debit (+); credit memos the other way round.
        var s = d.Kind is GlKind.PurchaseInvoice or GlKind.SalesCreditMemo ? 1 : -1;
        var src = $"增值税过账设置 {tax.Code}{(orig == null ? "" : $"（原 {orig.No}）")}";
        var undo = d.Kind is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo ? "冲" : "";
        var type = sales ? VatEntryType.Sale : VatEntryType.Purchase;
        var docType = d.Kind.Text();
        switch (tax.CalcType)
        {
            case VatCalcType.FullVat:
            {
                if (item.Type == ItemType.Inventory) throw new ArgumentException($"{item.Name} 是库存商品，不能用全额税的增值税过账设置 {tax.Code}");
                // The whole line amount is VAT: it goes to the VAT account, not to revenue / purchases.
                var acc = sales ? tax.OutputAccountId : tax.InputAccountId;
                Gl(d, d.Date, new Cell(acc, src), s * net, $"{item.Name} {undo}全额税", 0, item.Id, l);
                AddVatEntry(d, docType, new VatDraft(type, tax, 0, s * net, 0, acc));
                return (0, 0);
            }
            case VatCalcType.ReverseCharge:
            {
                var vat = Money.Round(net * tax.Rate);
                if (sales)
                {
                    // The customer accounts for the VAT: the seller reports the base only.
                    AddVatEntry(d, docType, new VatDraft(type, tax, s * net, 0, 0, tax.OutputAccountId));
                    return (0, 0);
                }
                // The buyer owes the VAT and reclaims it at once: purchase VAT and reverse-charge VAT, nothing to the vendor.
                Gl(d, d.Date, new Cell(tax.InputAccountId, src), s * vat, $"{item.Name} {undo}进项税（反向征收）", 0, item.Id, l);
                Gl(d, d.Date, new Cell(tax.ReverseChargeAccountId, src + " · 反向征收科目"), -s * vat, $"{item.Name} {undo}反向征收应交税", 0, item.Id, l);
                AddVatEntry(d, docType, new VatDraft(VatEntryType.Purchase, tax, s * net, s * vat, 0, tax.InputAccountId));
                AddVatEntry(d, docType, new VatDraft(VatEntryType.Sale, tax, -s * net, -s * vat, 0, tax.ReverseChargeAccountId));
                return (0, 0);
            }
            default:
            {
                var vat = Money.Round(net * tax.Rate);
                if (sales)
                {
                    Gl(d, d.Date, new Cell(tax.OutputAccountId, src), s * vat, $"{item.Name} {undo}销项税", 0, item.Id, l);
                    AddVatEntry(d, docType, new VatDraft(type, tax, s * net, s * vat, 0, tax.OutputAccountId));
                    return (vat, 0);
                }
                var nd = Money.Round(vat * tax.NonDeductiblePercent / 100);
                Gl(d, d.Date, new Cell(tax.InputAccountId, src), s * (vat - nd), $"{item.Name} {undo}进项税", 0, item.Id, l);
                AddVatEntry(d, docType, new VatDraft(type, tax, s * net, s * (vat - nd), s * nd, tax.InputAccountId));
                return (vat, nd);
            }
        }
    }

    /// A journal line with a 过账类型 and VAT groups: its amount includes VAT; split it into base and VAT (BC's general journal).
    /// Returns the G/L drafts (the line's own account first) and the VAT entries to write.
    public (List<(Cell Acc, decimal Amount, string Memo)> Gl, List<VatDraft> Vat) SplitJournalVat(Cell acc, decimal amount, VatEntryType type, VatSetup v, string memo)
    {
        var gl = new List<(Cell, decimal, string)>();
        var vat = new List<VatDraft>();
        var src = $"增值税过账设置 {v.Code}";
        switch (v.CalcType)
        {
            case VatCalcType.FullVat:
            {
                var a = type == VatEntryType.Sale ? v.OutputAccountId : v.InputAccountId;
                gl.Add((new Cell(a, src + " · 全额税"), amount, memo + "（全额税）"));
                vat.Add(new VatDraft(type, v, 0, amount, 0, a));
                break;
            }
            case VatCalcType.ReverseCharge when type == VatEntryType.Purchase:
            {
                var t = Money.Round(amount * v.Rate);
                gl.Add((acc, amount, memo));
                gl.Add((new Cell(v.InputAccountId, src), t, memo + "（进项税，反向征收）"));
                gl.Add((new Cell(v.ReverseChargeAccountId, src + " · 反向征收科目"), -t, memo + "（反向征收应交税）"));
                vat.Add(new VatDraft(VatEntryType.Purchase, v, amount, t, 0, v.InputAccountId));
                vat.Add(new VatDraft(VatEntryType.Sale, v, -amount, -t, 0, v.ReverseChargeAccountId));
                break;
            }
            case VatCalcType.ReverseCharge:
                gl.Add((acc, amount, memo));
                vat.Add(new VatDraft(type, v, amount, 0, 0, v.OutputAccountId));
                break;
            default:
            {
                var bas = Money.Round(amount / (1 + v.Rate));
                var t = amount - bas;
                if (type == VatEntryType.Sale)
                {
                    gl.Add((acc, bas, memo));
                    gl.Add((new Cell(v.OutputAccountId, src), t, memo + "（销项税）"));
                    vat.Add(new VatDraft(type, v, bas, t, 0, v.OutputAccountId));
                }
                else
                {
                    var nd = Money.Round(t * v.NonDeductiblePercent / 100);
                    gl.Add((acc, bas + nd, memo));
                    gl.Add((new Cell(v.InputAccountId, src), t - nd, memo + "（进项税）"));
                    vat.Add(new VatDraft(type, v, bas, t - nd, nd, v.InputAccountId));
                }
                break;
            }
        }
        return (gl, vat);
    }

    /// Reversing a journal transaction reverses its VAT entries too (not once they are settled).
    void CheckVatReversible(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && v.Type != VatEntryType.Settlement))
        {
            if (v.Closed) throw new ArgumentException($"增值税分录 #{v.No} 已经结算（结算分录 #{v.ClosedByNo}），不能冲销");
            CheckVatPeriod(v.VatDate);
        }
    }

    void ReverseVat(HashSet<int> txns)
    {
        foreach (var v in VatEntries.Where(v => txns.Contains(v.TransactionNo) && v.Type != VatEntryType.Settlement && !v.Reversed).ToList())
        {
            VatEntries.Add(new VatEntry
            {
                No = VatEntries.Count + 1, PostingDate = v.PostingDate, VatDate = v.VatDate, DocId = v.DocId, DocNo = v.DocNo, DocType = v.DocType,
                Type = v.Type, Base = -v.Base, Amount = -v.Amount, NonDeductible = -v.NonDeductible, VatBus = v.VatBus, VatProd = v.VatProd,
                Identifier = v.Identifier, CalcType = v.CalcType, VatSetupId = v.VatSetupId, ContactId = v.ContactId, VatRegNo = v.VatRegNo,
                AccountId = v.AccountId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0, Reversed = true, ReversalOfNo = v.No
            });
            v.Reversed = true;
            v.ReversedByNo = VatEntries.Count;
        }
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

    /// The VAT entries a 增值税分录汇总 line adds up (blank groups = any).
    public IEnumerable<VatEntry> LineEntries(VatStatementLine l, DateTime from, DateTime to, string selection) =>
        VatEntries.Where(v => v.Type != VatEntryType.Settlement && v.VatDate >= from && v.VatDate <= to && Selected(v, selection)
            && (l.PostingType == null || v.Type == l.PostingType)
            && (l.VatBus == "" || v.VatBus == l.VatBus) && (l.VatProd == "" || v.VatProd == l.VatProd));

    /// Every line's amount for the period. 行合计 adds the referenced lines' amounts (after their own sign).
    public List<VatStmtRow> CalcStatement(string template, string name, DateTime from, DateTime to, string selection)
    {
        var lines = StatementLines(template, name);
        if (lines.Count == 0) throw new ArgumentException($"没有增值税报表：{template} / {name}");
        var memo = new Dictionary<int, decimal>();
        decimal Calc(VatStatementLine l, int depth)
        {
            if (memo.TryGetValue(l.LineNo, out var m)) return m;
            if (depth > 20) throw new ArgumentException($"增值税报表行 {l.RowNo} 的行合计循环引用");
            decimal raw = l.Type switch
            {
                VatStmtLineType.VatEntryTotaling => LineEntries(l, from, to, selection).Sum(v => l.AmountType switch
                {
                    VatAmountType.Base => v.Base, VatAmountType.NonDeductible => v.NonDeductible, _ => v.Amount
                }),
                VatStmtLineType.AccountTotaling => Entries.Where(e => !e.Closing && e.Date >= from && e.Date <= to && AccountMatches(e, l.AccountTotaling)).Sum(e => e.Debit - e.Credit),
                VatStmtLineType.RowTotaling => lines.Where(x => x != l && x.RowNo != "" && RowMatch(x.RowNo, l.RowTotaling)).Sum(x => Calc(x, depth + 1)),
                _ => 0
            };
            return memo[l.LineNo] = l.CalcOpposite ? -raw : raw;
        }
        return lines.Select(l => new VatStmtRow(l, l.Type == VatStmtLineType.Description ? null : Calc(l, 0))).ToList();
    }

    /// The VAT entries behind a line (行合计: behind every VAT-entry line it adds up).
    public List<VatEntry> DrillStatement(string template, string name, int lineNo, DateTime from, DateTime to, string selection)
    {
        var lines = StatementLines(template, name);
        var seen = new HashSet<int>();
        var result = new List<VatEntry>();
        void Walk(VatStatementLine l)
        {
            if (!seen.Add(l.LineNo)) return;
            if (l.Type == VatStmtLineType.VatEntryTotaling) result.AddRange(LineEntries(l, from, to, selection));
            if (l.Type == VatStmtLineType.RowTotaling)
                foreach (var x in lines.Where(x => x != l && x.RowNo != "" && RowMatch(x.RowNo, l.RowTotaling))) Walk(x);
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

    /// 建议行: one line per statement line with a 栏号, amounts for the period.
    public VatReturn SuggestReturnLines(string no)
    {
        var r = Return(no);
        if (r.Status != VatReturnStatus.Open) throw new ArgumentException($"{r.No} 状态是{r.Status.Text()}，只有未结的申报能建议行");
        r.Lines = CalcStatement(r.Template, r.Statement, r.Start, r.End, r.Selection)
            .Where(x => x.Line.BoxNo != "")
            .Select(x => new VatReturnLine { BoxNo = x.Line.BoxNo, RowNo = x.Line.RowNo, Description = x.Line.Description, Amount = x.Amount ?? 0 }).ToList();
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

    // ---------- Calc. and Post VAT Settlement ----------
    /// Close the open VAT entries of [from, to]: each VAT account is cleared and the net goes to the VAT settlement account.
    /// post = false only calculates (the test report).
    public SettleResult SettleVat(DateTime from, DateTime to, DateTime postingDate, string? docNo, bool post)
    {
        var open = VatEntries.Where(v => !v.Closed && v.Type != VatEntryType.Settlement && v.VatDate >= from && v.VatDate <= to).ToList();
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
            foreach (var v in g) { v.Closed = true; v.ClosedByNo = s.No; }
        }
        foreach (var p in VatPeriods.Where(p => p.Start >= from && p.End <= to)) p.Status = VatPeriodStatus.Closed;
        Close();
        return new(lines, net, reg, no);
    }
}
