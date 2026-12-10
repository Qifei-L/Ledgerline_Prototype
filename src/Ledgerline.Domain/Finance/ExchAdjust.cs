using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Month-end foreign-currency revaluation, SAP style (owner 2026-12-08, the Rust version's design of 2026-12-05): a run values the
// foreign-currency balances on a key date (the end date), posts the difference on the key date and reverses it on the next day, so
// every month values from the book amounts again and nothing keeps a "last valuation".
// - Customer / vendor open items: remaining × adjustment rate − remaining (LCY). The open items are not touched (no detailed entries):
//   receivables / payables take subledger lines only, so the difference goes to the control account's exchange rate revaluation adjustment account (account
//   setting, a balance sheet account shown next to receivables / payables), against the currency's unrealized gain / loss account.
//   An application later realizes the gain / loss against the original LCY.
// - Foreign-currency bank accounts: balance × rate − balance (LCY) as a bank ledger entry of 0 in the currency (the bank ledger and
//   its G/L account stay equal), against the currency's unrealized gain / loss account.
// - Run again on the same key date (a wrong month-end rate corrected): the whole valuation is computed afresh; only the change is
//   posted, on the key date and on the reversal day, so the key date shows the new valuation and the next day reverses it whole.
// Each run writes exchange rate adjustment register rows: the valuation now in effect per bucket and what this run changed.
// - Per currency type: the run values in LCY and in each parallel currency of the book (or those asked for), each on its own: in a
//   parallel currency, an open item's remaining amount at the key date's adjustment rate into it against its carrying amount in it
//   (base-currency items too; an item in that very currency is already right), a bank account's balance against its G/L account's
//   amount in it. Its lines are in that parallel currency only; the LCY valuation is 0 in every parallel currency. A base-currency
//   item or bank uses the parallel currency's own unrealized gain / loss accounts.

public class ExchAdjRegister
{
    public int No { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime EndDate { get; set; }
    public string DocNo { get; set; } = "";
    /// Account type: customer / vendor / bank account; posting group (or the bank account).
    public string AccountType { get; set; } = "";
    public string Group { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; }
    /// Adjustment base / adjustment base (LCY, before revaluation) / revaluation amount (LCY, the figure in effect from the key date after this run).
    public decimal AdjustedBase { get; set; }
    public decimal AdjustedBaseLcy { get; set; }
    public decimal AdjustedAmount { get; set; }
    public int Entries { get; set; }
    public int RegisterNo { get; set; }
    /// The control account (customers / vendors) or the bank account's G/L account the bucket belongs to.
    public int AccountId { get; set; }
    /// What this run posted for the bucket on the key date (the change against the key date's earlier runs).
    public decimal Change { get; set; }
    /// Reversal date (the day after the key date) and the register of the reversal.
    public DateTime ReversalDate { get; set; }
    public int ReversalRegisterNo { get; set; }
    /// The currency type valued: 0 = LCY, otherwise the parallel currency's slot (amounts above are then in that currency).
    public int Slot { get; set; }
    public string ValuedIn { get; set; } = "";
}

/// ValuedIn: the currency types to value (the LCY code or "base", and parallel currency codes); blank = all of them.
public record ExchAdjReq(DateTime EndDate, DateTime? PostingDate = null, string? DocNo = null, List<string>? Currencies = null,
    bool Customers = true, bool Vendors = true, bool Banks = true, List<string>? ValuedIn = null);

/// One thing the valuation values: a ledger entry or a bank account. Diff: the valuation of it on the key date. In a parallel
/// currency's line (Slot ≠ 0) RemainingLcy / NewLcy / Diff are in that currency.
public record ExchAdjLine(string AccountType, string Group, string Name, string Currency, string DocNo, int EntryNo, DateTime? DueDate,
    decimal Remaining, decimal RemainingLcy, decimal Rate, decimal NewLcy, decimal Diff, int ControlAccountId, int Slot = 0);

/// One group to be revalued: Now is the revaluation difference worked out now (local currency or parallel currency), Posted is what was posted at this cut-off date and is still in effect; what is posted is Now - Posted.
public record ExchAdjPending(int Slot, string AccountType, string Group, string Currency, int ControlAccountId, int PostAccountId,
    List<ExchAdjLine> Lines, decimal Now, decimal Posted, decimal Rate, string ValuedIn);

public partial class GlBook
{
    public Ledgerline.Domain.Tables.IExchAdjTable ExchAdjRegisters { get; private set; } = new Ledgerline.Domain.Tables.MemExchAdjTable();

    static string BankType => L.T("Bank account");

    /// The valuation in effect for a bucket on a key date: the latest run's (0 if none).
    decimal ValuationOn(DateTime keyDate, int slot, string type, string group, string currency, int accountId) =>
        ExchAdjRegisters.LastAdjustedAmount(keyDate, slot, type, group, currency, accountId);

    string ValuedInName(int slot) => slot == 0 ? M.Company.Currency : ParallelOf(slot).Currency;

    /// The currency types a run values: 0 = LCY, then the parallel currencies' slots.
    List<int> ValuedSlots(ExchAdjReq r)
    {
        var all = M.ParallelCurrencies.Select(p => p.Slot).Prepend(0).ToList();
        if (r.ValuedIn is not { Count: > 0 } asked) return all;
        var slots = new List<int>();
        foreach (var a in asked.Select(x => x.Trim().ToUpperInvariant()))
            slots.Add(a is "" or "BASE" || a == M.Company.Currency ? 0 : ParallelOf(a).Slot);
        return all.Where(slots.Contains).ToList();
    }

    /// Everything a run values, per currency type (LCY lines first, then each parallel currency's).
    public List<ExchAdjLine> ExchAdjLinesAll(ExchAdjReq r)
    {
        var slots = ValuedSlots(r);
        var lines = slots.Contains(0) ? ExchAdjLines(r) : new List<ExchAdjLine>();
        foreach (var p in M.ParallelCurrencies.Where(p => slots.Contains(p.Slot))) lines.AddRange(ParallelExchAdjLines(p, r));
        return lines;
    }

    /// What the valuation in a parallel currency values on the key date.
    List<ExchAdjLine> ParallelExchAdjLines(ParallelCurrency p, ExchAdjReq r)
    {
        var key = r.EndDate;
        var s = p.Slot;
        var lines = new List<ExchAdjLine>();
        foreach (var e in CvEntries.UpTo(key, r.Customers, r.Vendors, r.Currencies))
        {
            var rem = RemainingAt(e, key);
            if (rem == 0) continue;
            var carry = ParRemaining(e, s, key);
            var rate = CrossRate(e.Currency, p.Currency, key, adjustment: true);
            var newP = e.Currency == p.Currency ? rem : Money.Round(rem * rate, p.Decimals);
            lines.Add(new ExchAdjLine(e.Side.Text(), e.PostingGroup, M.ContactById(e.ContactId)?.Name ?? "", e.Currency, e.DocNo, e.No, e.DueDate,
                rem, carry, rate, newP, newP - carry, e.AccountId, s));
        }
        if (!r.Banks) return lines;
        foreach (var b in M.BankAccounts.Where(b => r.Currencies == null || r.Currencies.Contains(b.Currency)))
        {
            var bal = BankBalance(b.Id, key);
            // The bank's G/L account holds the bank's amounts in the parallel currency (and the key date's earlier runs, left out).
            var carry = Entries.OfAccount(b.AccountId, to: key).Sum(e => e.Par(s))
                        - ValuationOn(key, s, BankType, b.Code, b.Currency, b.AccountId);
            if (bal == 0 && carry == 0) continue;
            if (M.BankAccounts.Count(x => x.AccountId == b.AccountId) > 1)
                throw new ArgumentException(L.T("Bank account {0} shares G/L account {1} with other bank accounts; the balance of parallel currency {2} cannot be separated, so it cannot be revalued", b.Code, M.Code(b.AccountId), p.Currency));
            var rate = CrossRate(b.Currency, p.Currency, key, adjustment: true);
            var newP = b.Currency == p.Currency ? bal : Money.Round(bal * rate, p.Decimals);
            lines.Add(new ExchAdjLine(BankType, b.Code, b.Name, b.Currency, "", 0, null, bal, carry, rate, newP, newP - carry, b.AccountId, s));
        }
        return lines;
    }

    /// What the valuation on the key date values (every line, including those with no difference).
    public List<ExchAdjLine> ExchAdjLines(ExchAdjReq r)
    {
        var lines = new List<ExchAdjLine>();
        var curs = M.Currencies.Where(c => r.Currencies == null || r.Currencies.Contains(c.Code)).ToList();
        foreach (var c in curs)
        {
            if (!M.ExchRates.AnyOnOrBefore(c.Code, r.EndDate)) continue;
            var rate = AdjRateAt(c.Code, r.EndDate);
            foreach (var e in CvEntries.UpTo(r.EndDate, r.Customers, r.Vendors, new[] { c.Code }))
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
                var bal = BankBalance(b.Id, r.EndDate);
                // The bank's LCY balance holds the key date's earlier runs (posted on it); the valuation is measured without them.
                var balLcy = BankBalanceLcy(b.Id, r.EndDate) - ValuationOn(r.EndDate, 0, BankType, b.Code, c.Code, b.AccountId);
                var newLcy = ToLcy(bal, rate);
                lines.Add(new ExchAdjLine(BankType, b.Code, b.Name, c.Code, "", 0, null, bal, balLcy, rate, newLcy, newLcy - balLcy, b.AccountId));
            }
        }
        return lines;
    }

    /// The control account's exchange rate revaluation adjustment account, which takes the open items' valuation.
    int ValuationAccountOf(int controlAccountId)
    {
        var id = InfoOf(controlAccountId).FxValuationAccountId;
        if (id == 0) throw new ArgumentException(L.T("Control account {0} has no exchange rate adjustment account (set it in account setup); the revaluation difference on open foreign-currency items cannot be recorded", M.AccLabel(controlAccountId)));
        return id;
    }

    /// To be revalued: at the cut-off date for each group (currency type, account type, posting group or bank, currency, control account), the revaluation difference worked out now (Now) that differs from what earlier postings before this date
    /// that are still in effect (Posted), together with the entry lines of the group. Running foreign-currency revaluation posts Now - Posted. PostAccountId is the account the revaluation difference is recorded to:
    /// for customers / vendors the control account's exchange rate revaluation adjustment account (0 if not set), for banks the bank account.
    public List<ExchAdjPending> PendingExchAdj(ExchAdjReq r)
    {
        var key = r.EndDate.Date;
        var slots = ValuedSlots(r);
        // Buckets, per currency type: the valuation now (N) against what the key date's earlier runs left in effect (P).
        var buckets = ExchAdjLinesAll(r).GroupBy(l => (l.Slot, AccountType: L.Canon(l.AccountType), l.Group, l.Currency, l.ControlAccountId))
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (var x in ExchAdjRegisters.OfEndDate(key).Where(x => slots.Contains(x.Slot)
                     && (r.Currencies == null || r.Currencies.Contains(x.Currency))
                     && (L.Same(x.AccountType, BankType) ? r.Banks : L.Same(x.AccountType, CvSide.Customer.Text()) ? r.Customers : r.Vendors)))
            buckets.TryAdd((x.Slot, AccountType: L.Canon(x.AccountType), x.Group, x.Currency, x.AccountId), []);
        return buckets
            .Select(b => new ExchAdjPending(b.Key.Slot, b.Key.AccountType, b.Key.Group, b.Key.Currency, b.Key.ControlAccountId,
                b.Key.AccountType == BankType ? b.Key.ControlAccountId : InfoOf(b.Key.ControlAccountId).FxValuationAccountId,
                b.Value, b.Value.Sum(l => l.Diff), ValuationOn(key, b.Key.Slot, b.Key.AccountType, b.Key.Group, b.Key.Currency, b.Key.ControlAccountId),
                b.Value.FirstOrDefault()?.Rate ?? 0, b.Key.Slot == 0 ? M.Company.Currency : ValuedInName(b.Key.Slot)))
            .Where(b => b.Now != b.Posted).ToList();
    }

    /// Run the valuation on the key date: post on the key date, reverse on the next day; a rerun posts only the change.
    public List<ExchAdjRegister> AdjustExchRates(ExchAdjReq r) => Atomic(() =>
    {
        M.RequireTradeFeature(TradeFeature.MultiCurrency);
        var key = r.EndDate.Date;
        if (r.PostingDate is { } pd && pd.Date != key)
            throw new ArgumentException(L.T("Foreign currency revaluation is posted on key date {0:yyyy-MM-dd} and reversed the next day, with no separate posting date (received {1:yyyy-MM-dd})", key, pd));
        var back = key.AddDays(1);
        CheckPeriodOpen(key);
        CheckPeriodOpen(back);
        var changes = PendingExchAdj(r).Select(x => (Key: (x.Slot, x.AccountType, x.Group, x.Currency, x.ControlAccountId), x.Lines, N: x.Now, P: x.Posted)).ToList();
        if (changes.Count == 0)
            throw new ArgumentException(ExchAdjRegisters.AnyOnEndDate(key)
                ? L.T("{0:yyyy-MM-dd} has already been revalued at the current rate; no change", key)
                : L.T("No foreign-currency balances to revalue as of {0:yyyy-MM-dd}", key));

        var run = ExchAdjRegisters.RunCount(key) + 1;
        var docNo = r.DocNo ?? $"FXV-{key:yyyyMMdd}{(run == 1 ? "" : $"-{run}")}";
        var d = new GlDoc { Id = 0, No = docNo, Date = key, Kind = GlKind.Journal };
        var dr = new GlDoc { Id = 0, No = $"{docNo}-R", Date = back, Kind = GlKind.Journal };

        // One valuation amount on the bucket's account against the unrealized gain / loss account its sign picks. In LCY its lines
        // are 0 in every parallel currency; in a parallel currency its lines are in that currency only (a base-currency item or bank
        // takes that currency's own gain / loss accounts).
        void Post(GlDoc doc, DateTime date, (int Slot, string Type, string Group, string Cur, int Acc) b, decimal amount, decimal valuation, string memo)
        {
            if (amount == 0) return;
            var what = valuation > 0 ? L.T("gain") : L.T("loss");
            if (b.Slot == 0)
            {
                var offset = GainAcc(b.Cur, false, valuation > 0);
                _parExact = new();
                if (b.Type == BankType) BankGl(doc, date, Bank(b.Group), 0, amount, memo);
                else Gl(doc, date, new Cell(ValuationAccountOf(b.Acc), L.T("{0} exchange rate revaluation", M.AccLabel(b.Acc))), amount, memo);
                _parExact = new();
                Gl(doc, date, new Cell(offset, L.T("Currency {0} unrealized exchange {1}", b.Cur, what)), -amount, memo);
                return;
            }
            var pc = ParallelOf(b.Slot);
            var cur = b.Cur == "" ? pc.Currency : b.Cur;
            var acc = b.Type == BankType ? Bank(b.Group).AccountId : ValuationAccountOf(b.Acc);
            GlPar(doc, date, new Cell(acc, b.Type == BankType ? L.T("Bank account {0}", b.Group) : L.T("{0} exchange rate revaluation", M.AccLabel(b.Acc))), b.Slot, amount, memo);
            GlPar(doc, date, new Cell(GainAcc(cur, false, valuation > 0), L.T("Currency {0} unrealized exchange {1}", cur, what)), b.Slot, -amount, memo);
        }
        // The key date's postings for one bucket (sign = 1) or their reversal on the next day (sign = −1): a change of the same sign
        // goes on the same gain / loss account; otherwise the earlier valuation comes off its account and the new one goes on.
        void PostChange(GlDoc doc, DateTime date, int sign, (int, string, string, string, int) b, decimal n, decimal p, string memo)
        {
            if (p != 0 && n != 0 && Math.Sign(n) == Math.Sign(p)) { Post(doc, date, b, sign * (n - p), n, memo); return; }
            Post(doc, date, b, sign * -p, p, memo);
            Post(doc, date, b, sign * n, n, memo);
        }
        string In(int slot) => slot == 0 ? "" : L.T("(parallel currency {0})", ValuedInName(slot));

        Open(L.T("Foreign currency revaluation {0:yyyy-MM-dd}", key), "EXCHRATADJ");
        foreach (var (b, _, n, p) in changes) PostChange(d, key, 1, b, n, p, L.T("Foreign currency revaluation {0} {1:yyyy-MM-dd}{2}", Show(b.Currency), key, In(b.Slot)));
        var regNo = _reg!.No;
        CloseRegister();
        Open(L.T("Foreign currency revaluation reversal {0:yyyy-MM-dd} → {1:yyyy-MM-dd}", key, back), "EXCHRATADJ");
        foreach (var (b, _, n, p) in changes) PostChange(dr, back, -1, b, n, p, L.T("Reverse foreign currency revaluation {0} {1:yyyy-MM-dd}{2}", Show(b.Currency), key, In(b.Slot)));
        var revNo = _reg!.No;
        CloseRegister();

        var made = new List<ExchAdjRegister>();
        foreach (var (b, ls, n, p) in changes)
        {
            var x = new ExchAdjRegister
            {
                No = ExchAdjRegisters.NextNo, PostingDate = key, EndDate = key, DocNo = docNo, AccountType = b.AccountType, Group = b.Group,
                Currency = b.Currency, Rate = ls.FirstOrDefault()?.Rate ?? CrossRate(b.Currency, b.Slot == 0 ? "" : ValuedInName(b.Slot), key, true),
                AdjustedBase = ls.Sum(l => l.Remaining),
                AdjustedBaseLcy = ls.Sum(l => l.RemainingLcy), AdjustedAmount = n, Change = n - p, Entries = ls.Count, RegisterNo = regNo,
                AccountId = b.ControlAccountId, ReversalDate = back, ReversalRegisterNo = revNo, Slot = b.Slot, ValuedIn = ValuedInName(b.Slot)
            };
            ExchAdjRegisters.Add(x);
            made.Add(x);
        }
        return made;
    });

    /// Preview posting of the valuation (both the key date and the reversal).
    public PostingPreview PreviewExchAdj(ExchAdjReq r) => DryRun(L.T("Foreign currency revaluation (key date {0:yyyy-MM-dd}, reversed next day)", r.EndDate), () => AdjustExchRates(r));
}
