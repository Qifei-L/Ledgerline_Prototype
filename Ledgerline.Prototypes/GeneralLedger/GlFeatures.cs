namespace Ledgerline.Prototypes.GeneralLedger;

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
}

public record Alloc(string Account, decimal Percent, string? Dept, string? Project);

/// A recurring journal line: posted once per month by "run recurring".
public class Recurring
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int AccountId { get; set; }
    public int BalAccountId { get; set; }
    public decimal Amount { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public List<Alloc> Allocations { get; set; } = new();
    public List<(DateTime Date, string DocNo)> Runs { get; set; } = new();
}

/// A budget amount for one account and month; optionally for one 部门.
public record BudgetEntry(int AccountId, DateTime Month, decimal Amount, string? Dept = null);

/// Business Central G/L features: chart of accounts, dimensions, reversal, recurring, allocation, year-end close, budget.
public partial class GlBook
{
    public Dictionary<int, AccInfo> Info { get; } = new();
    public Dictionary<int, (string? Dept, string? Project)> ItemDims { get; } = new();
    public Dictionary<int, (string? Dept, string? Project)> ContactDims { get; } = new();
    public List<Recurring> RecurringLines { get; } = new();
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

    /// Basic setup: extra accounts and the chart's headings and totals.
    void ResetFeatures()
    {
        Info.Clear(); ItemDims.Clear(); ContactDims.Clear(); RecurringLines.Clear(); Budget.Clear(); Notes.Clear();
        Plan = new();   // 补货计划 (Planning.cs): stockkeeping units and requisition worksheets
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
        var es = Entries.Where(e => e.Date >= from && e.Date <= to && (withClosing || !e.Closing)).GroupBy(e => e.AccountId).ToList();
        return (es.ToDictionary(g => g.Key, g => g.Sum(e => e.Debit)), es.ToDictionary(g => g.Key, g => g.Sum(e => e.Credit)));
    }

    public (Dictionary<int, decimal> Net, Dictionary<int, decimal> Bal) Sums(DateTime from, DateTime to, bool withClosing) =>
        (Entries.Where(e => e.Date >= from && e.Date <= to && (withClosing || !e.Closing)).GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit)),
         Entries.Where(e => e.Date <= to).GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit)));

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
        return ReverseEntries(Entries.Skip(r.From - 1).Take(r.To - r.From + 1).ToList(), $"冲销过账记录 #{regNo}", correction ?? CorrectionDefault, reason);
    }

    GlRegister ReverseEntries(List<GlEntry> es, string what, bool correction, string? reason) => Atomic(() =>
    {
        if (reason != null && M.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException($"找不到原因代码：{reason}");
        if (es.Count == 0) throw new ArgumentException("没有可冲的分录");
        if (es.Any(x => x.Reversed)) throw new ArgumentException("其中有分录已经冲销过");
        if (es.Any(x => x.ReversalOfNo != 0)) throw new ArgumentException("冲销分录本身不能再冲");
        if (es.Any(x => x.Closing)) throw new ArgumentException("结转分录不能冲销");
        var kinds = es.Select(x => Doc(x.DocId)?.Kind).Distinct().ToList();
        if (kinds.Any(k => k != GlKind.Journal))
            throw new ArgumentException("只有凭证（日记账）过的分录能冲销；销售、采购单据要开贷项，成本调整不能冲");
        foreach (var dt in es.Select(x => x.Date).Distinct())
            if (!InRange(dt)) throw new ArgumentException($"{dt:yyyy-MM-dd} 不在允许过账期间，不能按原日期冲销");
        var txns = es.Select(x => x.TransactionNo).ToHashSet();
        CheckVatReversible(txns);
        CheckCvReversible(txns);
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
                // 附加币种金额: the opposite of the original's (BC).
                AddCurrAmount = x.AddCurrAmount is { } acy ? -acy : Acy(x.Credit - x.Debit, x.Date)
            });
            // Both sides of the pair are marked reversed.
            Touch(x);
            x.Reversed = true;
            x.ReversedByNo = Entries.Count;
        }
        ReverseVat(txns);
        ReverseCv(txns);
        ReverseBank(txns);
        Close();
        return reg;
    });

    // ---------- hiding reversed pairs ----------
    /// Documents that cancel out: a correction that fully cancels its original (all lines, full quantity), and that original.
    public HashSet<int> CancelledDocs()
    {
        var set = new HashSet<int>();
        var fixesOf = Docs.Where(x => x.Posted && x.AppliesToDocId != 0).ToLookup(x => x.AppliesToDocId);
        foreach (var o in Docs.Where(d => d.Posted && d.AppliesToDocId == 0))
        {
            var fixes = fixesOf[o.Id].ToList();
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

    // ---------- recurring ----------
    /// Post every recurring line not yet run in that month, dated on the given date.
    public List<GlDoc> RunRecurring(DateTime date)
    {
        var posted = new List<GlDoc>();
        foreach (var r in RecurringLines.Where(r => !r.Runs.Any(x => x.Date.Year == date.Year && x.Date.Month == date.Month)))
        {
            var d = NewDoc(GlKind.Journal, date);
            d.Origin = $"定期日记账「{r.Name}」";
            if (r.Allocations.Count == 0)
                d.Lines.Add(new GlLine { AccountId = r.AccountId, Debit = r.Amount, Memo = r.Name, Dept = r.Dept, Project = r.Project });
            else
                foreach (var (a, amt) in Allocate(r.Amount, r.Allocations))
                    d.Lines.Add(new GlLine { AccountId = M.AccByCode(a.Account), Debit = amt, Memo = $"{r.Name}（分摊 {a.Percent}%）", Dept = a.Dept, Project = a.Project });
            d.Lines.Add(new GlLine { AccountId = r.BalAccountId, Credit = r.Amount, Memo = r.Name });
            if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException($"「{r.Name}」：{err}"); }
            r.Runs.Add((date, d.No));
            posted.Add(d);
        }
        return posted;
    }

    // ---------- year-end close ----------
    /// Close the income statement: zero every P&L account into retained earnings on the closing date.
    public GlRegister CloseYear(int year, int retainedEarningsId)
    {
        var date = new DateTime(year, 12, 31);
        if (!InRange(date)) throw new ArgumentException($"结转日期 C{date:yyyy-MM-dd} 不在允许过账期间");
        if (Entries.Any(e => e.Closing && e.Date.Year == year)) throw new ArgumentException($"{year} 年已经结转过");
        // With an additional reporting currency the ACY balances close too (an account can have one without an LCY balance).
        var bal = Entries.Where(e => e.Date.Year == year && InfoOf(e.AccountId).IncomeStatement)
            .GroupBy(e => e.AccountId).Select(g => (Acc: g.Key, Bal: g.Sum(e => e.Debit - e.Credit), Acy: g.Sum(e => e.AddCurrAmount ?? 0)))
            .Where(x => x.Bal != 0 || Arc != null && x.Acy != 0).ToList();
        if (bal.Count == 0) throw new ArgumentException("没有损益余额");
        var reg = Open($"结转损益 C{date:yyyy-MM-dd}", "CLOSEINC");
        var doc = new GlDoc { Id = 0, No = $"结转{year}" };
        void Add(int acc, decimal dmc, decimal? acy, string memo) => Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocNo = doc.No, AccountId = acc, Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0,
            Memo = memo, Source = "结转损益", RegisterNo = reg.No, TransactionNo = _txn, Closing = true, SourceCode = "CLOSEINC", AddCurrAmount = acy
        });
        foreach (var (acc, b, acy) in bal) Add(acc, -b, Arc == null ? null : -acy, "结转损益");
        Add(retainedEarningsId, bal.Sum(x => x.Bal), Arc == null ? null : bal.Sum(x => x.Acy), "本年利润转入未分配利润");
        Close();
        return reg;
    }

    // ---------- budget ----------
    public void SetBudget(int accountId, DateTime month, decimal amount, string? dept = null)
    {
        var m = new DateTime(month.Year, month.Month, 1);
        Budget.RemoveAll(b => b.AccountId == accountId && b.Month == m && b.Dept == dept);
        Budget.Add(new BudgetEntry(accountId, m, amount, dept));
    }
}
