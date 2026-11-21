namespace Ledgerline.Prototypes.GeneralLedger;

// 附加报告币种 (Additional Reporting Currency, ACY), BC style.
// 总账设置 · 附加报告币种: every G/L entry also carries 附加币种金额 (Additional-Currency Amount) = its LCY amount in that currency at
// the posting date's exchange rate (BC: ExchangeAmtLCYToFCY, rounded to the currency's decimals). A reversal takes the opposite of the
// original's; a year-end closing entry closes the account's ACY balance as well. A transaction whose additional-currency amounts do
// not add up to zero (the LCY ones always do) gets one more entry, amount 0 and the opposite ACY, on the ARC currency's 残差收益科目 /
// 残差损失科目 (Residual Gains / Losses Account; BC: HandleAddCurrResidualGLEntry).
// The setting is changed through the batch 调整附加报告币种 (Adjust Add. Reporting Currency, BC report 86): it fills the ACY of every
// G/L entry posted before (in place, as BC's report does), closes the ACY of earlier year-end closings, writes the residual of each
// earlier posting date to the residual accounts, then sets the field. Preview runs the same code inside GlBook.DryRun.
// Simplified: no ACY on VAT, value (inventory) or bank entries; ACY is always derived from LCY (BC takes the source amount when a
// document is in the ARC itself; the difference, cents, ends in the residual accounts); 汇率调整 does not revalue G/L accounts for
// the ARC (BC: Adjust G/L Accounts for Add.-Reporting Currency / the G/L account's Exchange Rate Adjustment field).

public record AddCurrReq(string Currency, string? DocNo = null);

/// Result of the batch; Tables: what the preview shows besides the G/L entries it appends.
public record AddCurrResult(string Currency, int EntriesFilled, int ResidualEntries, decimal ResidualTotal, List<(string Code, string Name, decimal Lcy, decimal Acy)> Balances)
    : IPreviewExtra
{
    public List<object> Tables(GlBook gl) =>
    [
        new
        {
            title = $"试算平衡（附加报告币种 {Currency}）",
            columns = new object[] { new { key = "code", title = "科目编号", kind = "code" }, new { key = "name", title = "科目名称", kind = "text" },
                new { key = "lcy", title = "余额（本位币）", kind = "money" }, new { key = "acy", title = $"余额（{Currency}）", kind = "money" } },
            rows = Balances.Select(b => new Dictionary<string, object?> { ["code"] = b.Code, ["name"] = b.Name, ["lcy"] = b.Lcy, ["acy"] = b.Acy }).ToList()
        }
    ];
}

/// A run action's result that adds tables to the desktop preview (computed before the preview is rolled back).
public interface IPreviewExtra
{
    List<object> Tables(GlBook gl);
}

public partial class GlBook
{
    /// The additional reporting currency, or null.
    public string? Arc => string.IsNullOrEmpty(M.AddReportingCurrency) ? null : M.AddReportingCurrency;

    /// An LCY amount in the additional reporting currency on a date (null without one).
    public decimal? Acy(decimal lcy, DateTime date) => Arc is { } c ? RoundIn(c, lcy / RateAt(c, date)) : null;

    /// Set while the batch writes its own residuals (no residual of the residuals).
    bool _noAcyResidual;

    /// The next G/L entry's ACY when the posting knows it (a document's receivables / payables line: its own amount).
    decimal? _acyNext;

    /// 附加币种金额 of a G/L entry. A sales / purchase document in the additional reporting currency: its amount in that currency
    /// (BC takes the source currency amount): LCY back at the document's rate, a line whose LCY was given (a prepayment deduction at the
    /// prepayment invoices' LCY) in proportion to the line's own amount; else LCY at the posting date's rate.
    decimal? AcyOf(GlDoc d, decimal lcy, DateTime date, GlLine? line)
    {
        if (Arc is not { } c) { _acyNext = null; return null; }
        if (_acyNext is { } next) { _acyNext = null; return next; }
        if (d.Currency != c || d.Kind == GlKind.Journal || d.Rate == 0) return Acy(lcy, date);
        if (line?.LcyAmount is { } given && given != 0)
            return RoundIn(c, lcy * Money.Round(Math.Abs(line.PriceQty) * line.Price, DecimalsOf(c)) / given);
        return RoundIn(c, lcy / d.Rate);
    }

    /// Before a register closes: each transaction (and date) of it whose ACY does not add up to zero gets its residual entry.
    void AcyResiduals()
    {
        if (Arc is not { } c || _reg == null || _noAcyResidual) return;
        var groups = Entries.Skip(_reg.From - 1).GroupBy(e => (e.TransactionNo, e.Date)).ToList();
        foreach (var g in groups)
        {
            var sum = g.Sum(e => e.AddCurrAmount ?? 0);
            if (sum == 0) continue;
            var first = g.First();
            AddResidual(c, first.Date, first.DocId, first.DocNo, g.Key.TransactionNo, -sum, first.ContactId);
        }
    }

    void AddResidual(string c, DateTime date, int docId, string docNo, int txn, decimal acy, int contact)
    {
        var cur = Cur(c)!;
        // A negative residual (more ACY credit) needs a debit: a loss (BC).
        var acc = acy > 0 ? cur.ResidualLossesAccId : cur.ResidualGainsAccId;
        if (acc == 0) throw new ArgumentException($"附加报告币种 {c} 的币种卡片没有填残差{(acy > 0 ? "损失" : "收益")}科目（Residual {(acy > 0 ? "Losses" : "Gains")} Account）");
        Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocId = docId, DocNo = docNo, AccountId = acc, ContactId = contact,
            Memo = $"附加报告币种 {c} 残差", Source = $"币种 {c} 残差{(acy > 0 ? "损失" : "收益")}科目", RegisterNo = _reg!.No, TransactionNo = txn,
            SourceCode = _reg.SourceCode, AddCurrAmount = acy
        });
    }

    /// The ACY balance of each account up to a date (all entries without one).
    public Dictionary<int, decimal> AcyBalances(DateTime asOf) => Entries.Where(e => e.Date <= asOf)
        .GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.AddCurrAmount ?? 0));

    /// 调整附加报告币种 (Adjust Add. Reporting Currency): set the ARC and fill the ACY of the entries posted so far.
    public AddCurrResult AdjustAddReportingCurrency(AddCurrReq r) => Atomic(() =>
    {
        var code = r.Currency.Trim().ToUpperInvariant();
        if (code == M.Company.Currency) throw new ArgumentException($"{code} 是本位币，不能做附加报告币种");
        var cur = Cur(code)!;
        if (Arc is { } now)
            throw new ArgumentException(now == code ? $"附加报告币种已经是 {code}" : $"附加报告币种已经是 {now}：本原型不支持更换（BC 换币种要再运行一次调整附加报告币种）");
        if (cur.ResidualGainsAccId == 0 || cur.ResidualLossesAccId == 0)
            throw new ArgumentException($"币种 {code} 要先填残差收益科目和残差损失科目（Residual Gains / Losses Account）");
        if (Entries.Count > 0 && !M.ExchRates.Any(x => x.Currency == code && x.StartingDate <= Entries.Min(e => e.Date)))
            throw new ArgumentException($"{code} 在最早的总账分录日期 {Entries.Min(e => e.Date):yyyy-MM-dd} 没有汇率：先在货币汇率里补上");
        var before = M.AddReportingCurrency;
        M.AddReportingCurrency = code;
        OnUndo(() => M.AddReportingCurrency = before);
        var docNo = r.DocNo is { Length: > 0 } dn ? dn : $"ACY-{code}";
        Open($"调整附加报告币种 {code}", "ADJADDCURR");
        _noAcyResidual = true;
        try
        {
            // 1. Every entry but the year-end closings: its LCY at its date's rate.
            var count = Entries.Count;
            for (var i = 0; i < count; i++)
            {
                var e = Entries[i];
                if (e.Closing) continue;
                Touch(e);
                e.AddCurrAmount = Acy(e.Debit - e.Credit, e.Date);
            }
            // 2. Closings: each income statement account's ACY of the year closed, the retained earnings entry takes the sum.
            foreach (var g in Entries.Take(count).Where(e => e.Closing).GroupBy(e => e.TransactionNo))
            {
                var year = g.First().Date.Year;
                var accs = g.Select(e => e.AccountId).ToHashSet();
                decimal total = 0;
                var re = g.Where(e => !InfoOf(e.AccountId).IncomeStatement).ToList();
                foreach (var e in g.Where(e => InfoOf(e.AccountId).IncomeStatement))
                {
                    var acy = -Entries.Take(count).Where(x => !x.Closing && x.AccountId == e.AccountId && x.Date.Year == year).Sum(x => x.AddCurrAmount ?? 0);
                    Touch(e); e.AddCurrAmount = acy; total += acy;
                }
                foreach (var e in re) { Touch(e); e.AddCurrAmount = re.Count == 1 ? -total : Acy(e.Debit - e.Credit, e.Date); }
            }
            // 3. Residuals: per posting date, what the entries of that date leave over in ACY (BC's report posts one per date).
            var residuals = 0; decimal resTotal = 0;
            foreach (var g in Entries.Take(count).GroupBy(e => e.Date).OrderBy(g => g.Key))
            {
                var sum = g.Sum(e => e.AddCurrAmount ?? 0);
                if (sum == 0) continue;
                AddResidual(code, g.Key, 0, docNo, _txn, -sum, 0);
                residuals++; resTotal += -sum;
            }
            M.Log("总账设置", "总账设置", "附加报告币种", before, code);
            CloseRegister();
            var (lcyBal, acyBal) = (Balances(DateTime.MaxValue), AcyBalances(DateTime.MaxValue));
            var tb = acyBal.Keys.Union(lcyBal.Keys)
                .Select(a => (Code: M.Acc(a)?.Code ?? "", Name: M.Acc(a)?.Name ?? "", Lcy: lcyBal.GetValueOrDefault(a), Acy: acyBal.GetValueOrDefault(a)))
                .Where(x => x.Lcy != 0 || x.Acy != 0).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
            return new AddCurrResult(code, count, residuals, resTotal, tb);
        }
        finally { _noAcyResidual = false; }
    });

    /// 预览 of the batch: what it would append, nothing kept.
    public PostingPreview PreviewAddReportingCurrency(AddCurrReq r) => DryRun($"调整附加报告币种 {r.Currency}", () => AdjustAddReportingCurrency(r));
}
