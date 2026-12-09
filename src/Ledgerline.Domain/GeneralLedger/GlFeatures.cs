using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

public enum AccType { Posting, Heading, BeginTotal, EndTotal, Total }

public static class AccTypeText
{
    public static string Text(this AccType t) => t switch
    {
        AccType.Posting => "过账", AccType.Heading => "标题", AccType.BeginTotal => "合计起",
        AccType.EndTotal => "合计止", _ => "合计"
    };
}

/// Chart-of-accounts data the inventory prototype's Account doesn't carry.
public class AccInfo
{
    public AccType Type { get; set; }
    /// e.g. "1000..1999"; several ranges with "|".
    public string Totaling { get; set; } = "";
    public bool IncomeStatement { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// 冻结 (BC Blocked): nothing posts to it — no document, voucher, reversal or closing.
    public bool Blocked { get; set; }
    /// 直接过账 (BC Direct Posting). Off on a control account (receivables, payables, inventory, bank, fixed assets):
    /// documents and subledger lines still post to it, but a G/L line a person picks (voucher, allocation, bill line,
    /// direct bill, bank match, credit memo account line) is refused, so the subledger and its account never part.
    public bool DirectPosting { get; set; } = true;
    /// 汇率重估调整科目 of a control account (receivables / payables): the month-end FX valuation of its open items goes there
    /// (shown next to it on the balance sheet), since the control account takes subledger lines only. 0 = not set.
    public int FxValuationAccountId { get; set; }
}

public record Alloc(string Account, decimal Percent, string? Dept, string? Project);

/// A budget amount for one account and month; optionally for one 部门.
public record BudgetEntry(int AccountId, DateTime Month, decimal Amount, string? Dept = null);

/// G/L features: chart of accounts, dimensions, reversal, allocation, year-end close, budget.
public partial class GlBook
{
    public Dictionary<int, AccInfo> Info { get; } = new();
    public Dictionary<int, (string? Dept, string? Project)> ItemDims { get; } = new();
    public Dictionary<int, (string? Dept, string? Project)> ContactDims { get; } = new();
    public List<BudgetEntry> Budget { get; } = new();
    /// Lists show reversed pairs (struck through) when on; hide them when off.
    public bool ShowReversed { get; set; }
    /// What the demo set up on purpose (shown on the home page).
    public List<string> Notes { get; } = new();
    public int RetainedEarningsId => M.AccByCode("4104");

    public AccInfo InfoOf(int accId) => Info.TryGetValue(accId, out var i) ? i : Info[accId] = new AccInfo
    {
        IncomeStatement = M.Acc(accId)?.Code.StartsWith('6') ?? false
    };

    /// Every G/L entry passes here: the account exists, is a posting account (合计、标题 take no entries) and is not blocked.
    void CheckPostable(int accId)
    {
        if (M.Acc(accId) == null) throw new ArgumentException($"科目 #{accId} 不存在（相关设置里的科目没有设）");
        var i = InfoOf(accId);
        if (i.Type != AccType.Posting) throw new ArgumentException($"科目 {M.AccLabel(accId)} 是{i.Type.Text()}科目，不能记账");
        if (i.Blocked) throw new ArgumentException($"科目 {M.AccLabel(accId)} 已冻结，不能过账");
    }

    /// A G/L line a person picked (tagged 总账科目): the account must take direct postings.
    void CheckDirectPosting(int accId)
    {
        if (!InfoOf(accId).DirectPosting)
            throw new ArgumentException($"科目 {M.AccLabel(accId)} 不允许直接过账：它是控制科目，只能由单据或往来、银行、存货、固定资产等子账过账");
    }

    /// Basic setup: extra accounts and the chart's headings and totals.
    void ResetFeatures()
    {
        Info.Clear(); ItemDims.Clear(); ContactDims.Clear(); Budget.Clear(); Notes.Clear();
        // Setup data: show reversed pairs by default; reversals post on the opposite side by default.
        ShowReversed = true;
        CorrectionDefault = false;
        void Total(string code, string name, AccType t, string totaling = "")
        {
            var a = new Account { Id = M.NextId(), Code = code, Name = name };
            M.Accounts.Add(a);
            Info[a.Id] = new AccInfo { Type = t, Totaling = totaling };
        }
        Total("1000", "资产", AccType.BeginTotal);
        Total("1999", "资产合计", AccType.EndTotal, "1000..1999");
        Total("2000", "负债", AccType.BeginTotal);
        Total("2999", "负债合计", AccType.EndTotal, "2000..2999");
        Total("4000", "所有者权益", AccType.BeginTotal);
        Total("4999", "所有者权益合计", AccType.EndTotal, "4000..4999");
        Total("6000", "损益", AccType.BeginTotal);
        Total("6999", "损益合计", AccType.EndTotal, "6000..6999");
        Total("9999", "总计（应为 0）", AccType.Total, "1000..6999");
        foreach (var a in M.Accounts) InfoOf(a.Id);
    }

    /// Codes compare as text, so "600101" falls in "6000..6999".
    public static bool InTotaling(string code, string totaling) => totaling.Split('|').Any(part =>
    {
        var r = part.Split("..");
        return r.Length == 2
            ? string.CompareOrdinal(code, r[0]) >= 0 && string.CompareOrdinal(code, r[1]) <= 0
            : code == part;
    });

    /// Chart in code order, with indentation from begin/end totals.
    public List<(Account Acc, AccInfo Info, int Indent)> Chart()
    {
        var list = new List<(Account, AccInfo, int)>();
        var level = 0;
        foreach (var a in M.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var i = InfoOf(a.Id);
            if (i.Type == AccType.EndTotal) level = Math.Max(0, level - 1);
            list.Add((a, i, level));
            if (i.Type == AccType.BeginTotal) level++;
        }
        return list;
    }

    /// FlowField-like sums: net change in [from, to] and balance at "to"; totals add up their range.
    public (decimal Net, decimal Balance) Amounts(Account a, DateTime from, DateTime to, bool withClosing,
        Dictionary<int, decimal> net, Dictionary<int, decimal> bal)
    {
        var i = InfoOf(a.Id);
        return i.Type switch
        {
            AccType.Posting => (net.GetValueOrDefault(a.Id), bal.GetValueOrDefault(a.Id)),
            AccType.EndTotal or AccType.Total => M.Accounts.Where(x => InfoOf(x.Id).Type == AccType.Posting && InTotaling(x.Code, i.Totaling))
                .Aggregate((0m, 0m), (s, x) => (s.Item1 + net.GetValueOrDefault(x.Id), s.Item2 + bal.GetValueOrDefault(x.Id))),
            _ => (0, 0)
        };
    }

    /// Debit and credit turnover in [from, to], per account (red-ink corrections reduce the side they sit on).
    public (Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit) Turnover(DateTime from, DateTime to, bool withClosing)
    {
        var es = Entries.Where(e => e.Date >= from && e.Date <= to && (withClosing || !e.Closing)).GroupBy(e => (int)e.AccountId).ToList();
        return (es.ToDictionary(g => g.Key, g => g.Sum(e => e.Debit)), es.ToDictionary(g => g.Key, g => g.Sum(e => e.Credit)));
    }

    public (Dictionary<int, decimal> Net, Dictionary<int, decimal> Bal) Sums(DateTime from, DateTime to, bool withClosing) =>
        (Entries.Where(e => e.Date >= from && e.Date <= to && (withClosing || !e.Closing)).GroupBy(e => (int)e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit)),
         Entries.Where(e => e.Date <= to).GroupBy(e => (int)e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit)));

    /// Entries whose account matches a code, a "a..b" range or "a|b".
    public bool AccountMatches(GlEntry e, string filter)
    {
        var code = M.Acc(e.AccountId)?.Code ?? "";
        return filter.Contains("..") || filter.Contains('|') ? InTotaling(code, filter) : code == filter;
    }

    // ---------- dimensions ----------
    /// Line, then document, then contact, then item, then account default.
    (string?, string?) Dims(GlDoc d, GlLine? l, int item, int acc)
    {
        var c = ContactDims.GetValueOrDefault(d.ContactId);
        var it = ItemDims.GetValueOrDefault(item);
        var a = Info.TryGetValue(acc, out var ai) ? (ai.Dept, ai.Project) : (null, null);
        return (l?.Dept ?? d.Dept ?? c.Dept ?? it.Dept ?? a.Item1,
                l?.Project ?? d.Project ?? c.Project ?? it.Project ?? a.Item2);
    }

    // ---------- reversal ----------
    /// Reverse a whole transaction (from one of its entries). Only journal postings can be reversed;
    /// sales and purchase documents are corrected with credit memos.
    /// Default for reversals: red ink (更正) or the opposite side. Each reversal can override it.
    public bool CorrectionDefault { get; set; }

    public GlRegister ReverseTransaction(int entryNo, bool? correction = null, string? reason = null)
    {
        var e = Entries.ElementAtOrDefault(entryNo - 1) ?? throw new ArgumentException($"没有分录 #{entryNo}");
        return ReverseEntries(Entries.Where(x => x.TransactionNo == e.TransactionNo).ToList(), $"冲销交易 #{e.TransactionNo}", correction ?? CorrectionDefault, reason);
    }

    public GlRegister ReverseRegister(int regNo, bool? correction = null, string? reason = null)
    {
        var r = Registers.FirstOrDefault(x => x.No == regNo) ?? throw new ArgumentException($"没有过账记录 #{regNo}");
        // Lines a parallel currency added later gave the register are kept after it (same register no.).
        var es = Entries.Skip(r.From - 1).Take(r.To - r.From + 1).Concat(Entries.Skip(r.To).Where(e => e.RegisterNo == regNo)).ToList();
        return ReverseEntries(es, $"冲销过账记录 #{regNo}", correction ?? CorrectionDefault, reason);
    }

    /// notes: a credit memo / debit note's own transaction may be reversed too (ReverseNote); taxPayment: the tax entries are a
    /// tax payment's (ReverseTaxPayment checks and mirrors them); after: more mirroring inside the same register (value entries).
    GlRegister ReverseEntries(List<GlEntry> es, string what, bool correction, string? reason, bool notes = false, bool taxPayment = false, Action? after = null) => Atomic(() =>
    {
        if (reason != null && M.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException($"找不到原因代码：{reason}");
        if (es.Count == 0) throw new ArgumentException("没有可冲的分录");
        if (es.Any(x => x.Reversed)) throw new ArgumentException("其中有分录已经冲销过");
        if (es.Any(x => x.ReversalOfNo != 0)) throw new ArgumentException("冲销分录本身不能再冲");
        if (es.Any(x => x.Closing)) throw new ArgumentException("结转分录不能冲销");
        var kinds = es.Select(x => Doc(x.DocId)?.Kind).Distinct().ToList();
        if (kinds.Any(k => k != GlKind.Journal && !(notes && k is GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo or GlKind.SalesDebitNote or GlKind.PurchaseDebitNote)))
            throw new ArgumentException("只有普通凭证或收付款单产生的分录能冲销；销售、采购单据要开贷项，成本调整不能冲");
        foreach (var dt in es.Select(x => x.Date).Distinct())
            CheckPeriodOpen(dt);
        foreach (var acc in es.Select(x => (int)x.AccountId).Distinct()) CheckPostable(acc);
        var txns = es.Select(x => x.TransactionNo).ToHashSet();
        if (taxPayment) CheckTaxPaymentReversible(txns); else CheckVatReversible(txns);
        CheckCvReversible(txns);
        CheckWhtReversible(txns);
        var reg = Open(what, "REVERSAL");
        foreach (var x in es)
        {
            // Opposite side (credit 500 for a debit 500), or red ink: the same side, negative (debit −500).
            var (debit, credit) = correction ? (-x.Debit, -x.Credit) : (x.Credit, x.Debit);
            Entries.Add(new GlEntry
            {
                No = Entries.Count + 1, Date = x.Date, DocId = x.DocId, DocNo = x.DocNo, AccountId = x.AccountId,
                Debit = debit, Credit = credit, ContactId = x.ContactId, LocationId = x.LocationId,
                Memo = "冲销 " + x.Memo, Source = $"冲销分录 #{x.No}", RegisterNo = reg.No, TransactionNo = _txn,
                Dept = x.Dept, Project = x.Project, ReversalOfNo = x.No, Reversed = true,
                SourceCode = "REVERSAL", ReasonCode = reason ?? x.ReasonCode, Correction = correction,
                Currency = x.Currency, AmountFcy = -x.AmountFcy, Parallel = Neg(x.Parallel), ParallelOnly = x.ParallelOnly
            });
            // Both sides of the pair are marked reversed.
            Touch(x);
            x.Reversed = true;
            x.ReversedByNo = Entries.Count;
        }
        if (taxPayment) ReverseTaxPaymentVat(txns); else ReverseVat(txns);
        ReverseCv(txns);
        ReverseBank(txns);
        ReverseWht(txns);
        after?.Invoke();
        Close();
        return reg;
    });

    /// 冲销 of a posted credit memo / debit note (BC has none: it is corrected by the opposite document; here, as a journal
    /// transaction): its transaction reversed entry for entry on their own dates (G/L, tax, the customer / vendor entry), and the
    /// item charges a purchase debit note assigned taken back off the entries they went to (value entries of the same kind and
    /// accounts, opposite amount; Adjust Cost carries it on). A note that moved goods in or out is not reversed this way.
    public GlRegister ReverseNote(string no, string? reason = null)
    {
        var d = Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        var title = $"{d.Kind.Text()} {d.No}";
        if (d.Kind is not (GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo or GlKind.SalesDebitNote or GlKind.PurchaseDebitNote) || !d.Posted)
            throw new ArgumentException($"{no} 不是已过账的贷项通知单或借项通知单");
        if (Iles.Any(i => i.DocId == d.Id))
            throw new ArgumentException($"{title} 有商品退回入库 / 出库：没有一种单据能按原成本把这些商品反向出入库，请录一张反向的单据");
        if (Values.Any(v => v.DocNo == d.No && v.ChargeNo == null && !v.IsAdjustment))
            throw new ArgumentException($"{title} 动过存货价值：没有现成的冲销");
        var mine = Entries.Where(e => e.DocId.Value == d.Id && e.ReversalOfNo == 0).ToList();
        if (mine.Count == 0) throw new ArgumentException($"{title} 没有分录");
        var txns = mine.Select(e => e.TransactionNo).Distinct().ToList();
        if (txns.Count != 1 || Entries.Any(e => e.TransactionNo == txns[0] && e.DocId.Value != d.Id))
            throw new ArgumentException($"{title} 和别的单据在同一笔交易里过账：不能单独冲销");
        var charges = Values.Where(v => v.DocNo == d.No && v.ChargeNo != null && !v.IsAdjustment).ToList();
        return ReverseEntries(mine, $"冲销 {d.No}", CorrectionDefault, reason, notes: true, after: () =>
        {
            foreach (var ve in charges)
            {
                var rv = AddValue(d, Iles[ve.IleNo - 1], ve.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
                rv.EntryType = ve.EntryType;
                rv.ChargeNo = ve.ChargeNo;
            }
        });
    }

    /// Every entry a document posted (not its reversals) is reversed: a 冲销 by transaction (ReverseTransaction / ReverseNote) did it.
    public bool EntriesReversed(GlDoc d)
    {
        var es = Entries.Where(e => e.DocId.Value == d.Id && e.ReversalOfNo == 0).ToList();
        return es.Count > 0 && es.All(e => e.Reversed);
    }

    // ---------- hiding reversed pairs ----------
    /// Documents that cancel out: a correction that fully cancels its original (all lines, full quantity), and that original.
    public HashSet<int> CancelledDocs()
    {
        var set = new HashSet<int>();
        // A credit memo that was itself reversed (ReverseNote) corrects nothing any more.
        var fixesOf = Docs.Where(x => x.Posted && x.AppliesToDocId != 0 && !EntriesReversed(x)).ToLookup(x => x.AppliesToDocId);
        foreach (var o in Docs.Where(d => d.Posted && d.AppliesToDocId == 0))
        {
            var fixes = fixesOf[DocId.From(o.Id)].ToList();
            if (fixes.Count == 0) continue;
            var full = o.Kind == GlKind.Journal || o.Lines.Select((l, i) =>
                fixes.SelectMany(f => f.Lines).Where(x => x.OrigLine == i).Sum(x => Math.Abs(x.Qty)) >= Math.Abs(l.Qty)).All(b => b);
            if (!full) continue;
            set.Add(o.Id);
            foreach (var f in fixes) set.Add(f.Id);
        }
        // Journals reversed entry by entry ("冲销交易" / "冲销过账记录"): every entry of the document reversed.
        foreach (var g in Entries.Where(e => e.DocId != 0).GroupBy(e => e.DocId))
            if (g.All(e => e.Reversed)) set.Add(g.Key);
        return set;
    }

    /// Hidden by default: entries marked reversed, and entries of documents that cancel out.
    public bool Hidden(GlEntry e, HashSet<int> cancelled) => e.Reversed || (e.DocId != 0 && cancelled.Contains(e.DocId));
    public bool Hidden(Ile e, HashSet<int> cancelled) => cancelled.Contains(e.DocId);
    public bool Hidden(ValueEntry v, HashSet<int> cancelled) => v.IleNo >= 1 && v.IleNo <= Iles.Count && cancelled.Contains(Iles[v.IleNo - 1].DocId);

    // ---------- allocation ----------
    /// Split an amount by percentages; the rounding remainder goes to the last share.
    public static List<(Alloc A, decimal Amount)> Allocate(decimal amount, List<Alloc> parts)
    {
        if (parts.Sum(p => p.Percent) != 100) throw new ArgumentException("分摊比例合计要等于 100");
        var list = parts.Select(p => (p, Money.Round(amount * p.Percent / 100))).ToList();
        var diff = amount - list.Sum(x => x.Item2);
        list[^1] = (list[^1].p, list[^1].Item2 + diff);
        return list;
    }

    // ---------- year-end close ----------
    /// Close the income statement: zero every P&L account into retained earnings on the closing date.
    public GlRegister CloseYear(int year, int retainedEarningsId) => Atomic(() =>
    {
        var date = new DateTime(year, 12, 31);
        CheckPeriodOpen(date);
        if (Entries.Any(e => e.Closing && e.Date.Year == year)) throw new ArgumentException($"{year} 年已经结转过");
        // In LCY and in each parallel currency: an account with a balance in either is closed.
        var slots = M.ParallelCurrencies.Select(p => p.Slot).ToList();
        var bal = Entries.Where(e => e.Date.Year == year && InfoOf(e.AccountId).IncomeStatement)
            .GroupBy(e => e.AccountId)
            .Select(g => (Acc: g.Key, Bal: g.Sum(e => e.Debit - e.Credit), Par: slots.ToDictionary(s => s, s => g.Sum(e => e.Par(s)))))
            .Where(x => x.Bal != 0 || x.Par.Values.Any(v => v != 0)).ToList();
        if (bal.Count == 0) throw new ArgumentException("没有损益余额");
        foreach (var (acc, _, _) in bal) CheckPostable(acc);
        CheckPostable(retainedEarningsId);
        var reg = Open($"结转损益 C{date:yyyy-MM-dd}", "CLOSEINC");
        var doc = new GlDoc { Id = 0, No = $"结转{year}" };
        void Add(int acc, decimal dmc, Dictionary<int, decimal> par, string memo) => Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocNo = doc.No, AccountId = AccountId.From(acc), Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0,
            Memo = memo, Source = "结转损益", RegisterNo = reg.No, TransactionNo = _txn, Closing = true, SourceCode = "CLOSEINC",
            AmountFcy = dmc, Parallel = Clean(par), ParallelOnly = dmc == 0
        });
        foreach (var (acc, b, par) in bal) Add(acc, -b, Neg(par) ?? new(), "结转损益");
        Add(retainedEarningsId, bal.Sum(x => x.Bal), slots.ToDictionary(s => s, s => bal.Sum(x => x.Par[s])), "本年利润转入未分配利润");
        Close();
        return reg;
    });

    // ---------- budget ----------
    public void SetBudget(int accountId, DateTime month, decimal amount, string? dept = null)
    {
        M.RequireModuleFeature(ModuleFeature.Budget);
        var m = new DateTime(month.Year, month.Month, 1);
        Budget.RemoveAll(b => b.AccountId == accountId && b.Month == m && b.Dept == dept);
        Budget.Add(new BudgetEntry(accountId, m, amount, dept));
    }
}
