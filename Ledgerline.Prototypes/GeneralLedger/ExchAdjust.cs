namespace Ledgerline.Prototypes.GeneralLedger;

// 汇率调整 (Exch. Rate Adjustment), BC style. At an end date, every open customer / vendor entry in a foreign currency is valued at
// the adjustment rate of that date: remaining amount × rate − remaining amount (LCY) so far is appended as an 未实现收益 / 未实现损失
// detailed entry (G/L: receivables / payables against the currency's unrealized gains / losses account, summed per posting group).
// Foreign-currency bank accounts: balance × rate − balance (LCY) as a bank ledger entry of 0 in the currency, against the currency's
// unrealized gains / losses account too (BC: bank, customer and vendor adjustments all go to 未实现收益 / 未实现损失 on the currency
// card; a bank balance is never "realized" later, the adjustment simply stays). Nothing is changed: a later run adds only the further
// difference, and an application reverses the unrealized part it settles (see CvLedger) — there is no reversal at the next period
// start. Each run writes 汇率调整登记 rows (Exch. Rate Adjmt. Register).

public class ExchAdjRegister
{
    public int No { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime EndDate { get; set; }
    public string DocNo { get; set; } = "";
    /// 账户类型: 客户 / 供应商 / 银行账户; 过账组 (or the bank account).
    public string AccountType { get; set; } = "";
    public string Group { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; }
    /// 调整基数 / 调整基数（本位币，调整前）/ 调整金额（本位币）.
    public decimal AdjustedBase { get; set; }
    public decimal AdjustedBaseLcy { get; set; }
    public decimal AdjustedAmount { get; set; }
    public int Entries { get; set; }
    public int RegisterNo { get; set; }
}

public record ExchAdjReq(DateTime EndDate, DateTime? PostingDate = null, string? DocNo = null, List<string>? Currencies = null,
    bool Customers = true, bool Vendors = true, bool Banks = true);

/// One thing the adjustment would value: a ledger entry or a bank account.
public record ExchAdjLine(string AccountType, string Group, string Name, string Currency, string DocNo, int EntryNo, DateTime? DueDate,
    decimal Remaining, decimal RemainingLcy, decimal Rate, decimal NewLcy, decimal Diff, int ControlAccountId);

public partial class GlBook
{
    public List<ExchAdjRegister> ExchAdjRegisters { get; } = new();

    /// What the adjustment would do (every line, including those with no difference).
    public List<ExchAdjLine> ExchAdjLines(ExchAdjReq r)
    {
        var lines = new List<ExchAdjLine>();
        var curs = M.Currencies.Where(c => r.Currencies == null || r.Currencies.Contains(c.Code)).ToList();
        foreach (var c in curs)
        {
            if (!M.ExchRates.Any(x => x.Currency == c.Code && x.StartingDate <= r.EndDate)) continue;
            var rate = AdjRateAt(c.Code, r.EndDate);
            foreach (var e in CvEntries.Where(e => e.Currency == c.Code && e.Date <= r.EndDate
                         && (e.Side == CvSide.Customer ? r.Customers : r.Vendors)).OrderBy(e => e.Side).ThenBy(e => e.No))
            {
                var rem = RemainingAt(e, r.EndDate);
                if (rem == 0) continue;
                var remLcy = RemainingLcyAt(e, r.EndDate);
                var newLcy = ToLcy(rem, rate);
                lines.Add(new ExchAdjLine(e.Side.Text(), e.PostingGroup, M.ContactById(e.ContactId)?.Name ?? "", c.Code, e.DocNo, e.No, e.DueDate,
                    rem, remLcy, rate, newLcy, newLcy - remLcy, e.AccountId));
            }
            if (!r.Banks) continue;
            foreach (var b in M.BankAccounts.Where(b => b.Currency == c.Code))
            {
                var bal = BankBalance(b.Code, r.EndDate);
                var balLcy = BankBalanceLcy(b.Code, r.EndDate);
                var newLcy = ToLcy(bal, rate);
                lines.Add(new ExchAdjLine("银行账户", b.Code, b.Name, c.Code, "", 0, null, bal, balLcy, rate, newLcy, newLcy - balLcy, b.AccountId));
            }
        }
        return lines;
    }

    /// Post the adjustment: detailed entries per ledger entry, bank ledger entries, G/L summed per account pair, register rows.
    public List<ExchAdjRegister> AdjustExchRates(ExchAdjReq r) => Atomic(() =>
    {
        var date = r.PostingDate ?? r.EndDate;
        if (!InRange(date)) throw new ArgumentException($"过账日期 {date:yyyy-MM-dd} 不在允许过账期间");
        var lines = ExchAdjLines(r).Where(l => l.Diff != 0).ToList();
        if (lines.Count == 0) throw new ArgumentException($"截至 {r.EndDate:yyyy-MM-dd} 没有要调整的外币余额");
        var docNo = r.DocNo ?? $"EXCH-{r.EndDate:yyyyMMdd}";
        Open($"汇率调整 {r.EndDate:yyyy-MM-dd}", "EXCHRATADJ");
        var d = new GlDoc { Id = 0, No = docNo, Date = date, Kind = GlKind.Journal };
        var gl = new Dictionary<(int Control, int Offset, string Cur), decimal>();
        foreach (var l in lines.Where(l => l.EntryNo != 0))
        {
            var e = Cv(l.AccountType == CvSide.Customer.Text() ? CvSide.Customer : CvSide.Vendor, l.EntryNo);
            var acc = GainAcc(e.Currency, false, l.Diff > 0);
            AddDtl(e, l.Diff > 0 ? DtlType.UnrealizedGain : DtlType.UnrealizedLoss, date, 0, l.Diff, docNo, CvDocType.None, 0, 0, acc);
            Touch(e); e.AdjustedRate = l.Rate;
            gl[(e.AccountId, acc, e.Currency)] = gl.GetValueOrDefault((e.AccountId, acc, e.Currency)) + l.Diff;
        }
        foreach (var ((control, offset, cur), amt) in gl)
        {
            Gl(d, date, new Cell(control, "应收/应付科目"), amt, $"汇率调整 {cur} {r.EndDate:yyyy-MM-dd}");
            Gl(d, date, new Cell(offset, $"币种 {cur} 未实现{(amt > 0 ? "收益" : "损失")}科目"), -amt, $"汇率调整 {cur} {r.EndDate:yyyy-MM-dd}");
        }
        foreach (var l in lines.Where(l => l.EntryNo == 0))
        {
            var b = Bank(l.Group);
            var acc = GainAcc(b.Currency, false, l.Diff > 0);
            BankGl(d, date, b, 0, l.Diff, $"汇率调整 {b.Currency} {r.EndDate:yyyy-MM-dd}");
            Gl(d, date, new Cell(acc, $"币种 {b.Currency} 未实现{(l.Diff > 0 ? "收益" : "损失")}科目"), -l.Diff, $"汇率调整 {b.Code} {r.EndDate:yyyy-MM-dd}");
        }
        var made = new List<ExchAdjRegister>();
        foreach (var g in lines.GroupBy(l => (l.AccountType, l.Group, l.Currency)))
        {
            var x = new ExchAdjRegister
            {
                No = ExchAdjRegisters.Count + 1, PostingDate = date, EndDate = r.EndDate, DocNo = docNo, AccountType = g.Key.AccountType, Group = g.Key.Group,
                Currency = g.Key.Currency, Rate = g.First().Rate, AdjustedBase = g.Sum(l => l.Remaining), AdjustedBaseLcy = g.Sum(l => l.RemainingLcy),
                AdjustedAmount = g.Sum(l => l.Diff), Entries = g.Count(), RegisterNo = _reg!.No
            };
            ExchAdjRegisters.Add(x);
            made.Add(x);
        }
        CloseRegister();
        return made;
    });

    /// 预览过账 of the adjustment.
    public PostingPreview PreviewExchAdj(ExchAdjReq r) => DryRun($"汇率调整（截至 {r.EndDate:yyyy-MM-dd}）", () => AdjustExchRates(r));
}
