using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Parallel currencies (SAP: the currency types of the ledger; the owner's design of 2026-12-05 for the Rust version).
// Every G/L line carries its amount in its transaction currency (GlEntry.Currency / AmountFcy), in LCY (Debit / Credit) and in each
// parallel currency of the book (GlEntry.Parallel, by slot 1–8). Each currency balances on its own in every posting register: a
// difference no larger than its translated lines' rounding can cause goes to that currency's rounding account (a line in that
// parallel currency only), anything larger is refused and the posting rolled back.
// - A parallel amount is translated from the line's transaction amount or from its LCY amount (the currency's source), at the
//   rate of the posting date or of the document date. A line already in the parallel currency keeps its amount.
// - A realized gain / loss at an application is worked out in LCY and in each parallel currency on its own: the items' carrying
//   amounts in that currency against what the payment gave in it. A base-currency item uses the parallel currency's own FX accounts.
// - The month-end valuation runs per currency type, LCY and each parallel currency (ExchAdjust.cs).
// - Adding a parallel currency to a book with history gives every posted line its amount in it (AddParallelCurrency).
// - A document may carry its own parallel currency rate (GlDoc.ParallelRates, 1 LCY = ? units): its lines and tax entries go into that
//   parallel currency at it instead of the rate table's; posting writes it into the rate table's manual column of that day when
//   the column is still empty (GlBook.NoteEnteredRate), as a typed document rate does.
// - A tax entry carries its tax base / tax amount / non-deductible tax in each parallel currency, translated as its G/L lines are (each at its own
//   date's rate); the VAT statement in a parallel currency adds them up (GlVat.cs CalcStatement).

public enum ParallelSource { TransactionCurrency, BaseCurrency }
public enum ParallelDate { PostingDate, DocumentDate }

public static class ParallelText
{
    public static string Text(this ParallelSource s) => s == ParallelSource.BaseCurrency ? L.T("Amount in local currency") : L.T("Amount in transaction currency");
    public static string Text(this ParallelDate d) => d == ParallelDate.DocumentDate ? L.T("Document date") : L.T("Posting date");

    public static ParallelSource ParseSource(string? s) => L.Norm(s) switch
    {
        null or "" or "transaction" or "Transaction currency" or "Amount in transaction currency" => ParallelSource.TransactionCurrency,
        "base" or "Local currency" or "Amount in local currency" => ParallelSource.BaseCurrency,
        _ => throw new ArgumentException(L.T("Unknown conversion source: {0} (transaction = amount in transaction currency / base = amount in local currency)", s))
    };

    public static ParallelDate ParseDate(string? s) => L.Norm(s) switch
    {
        null or "" or "posting" or ("Posting date" or "Posting date (alias)") => ParallelDate.PostingDate,
        "document" or "Document date" => ParallelDate.DocumentDate,
        _ => throw new ArgumentException(L.T("Unknown conversion date: {0} (posting = posting date / document = document date)", s))
    };
}

/// Parallel currency: one currency type of the ledger besides LCY.
public class ParallelCurrency
{
    /// Slot (1-8).
    public int Slot { get; set; }
    public string Currency { get; set; } = "";
    /// Amount decimals.
    public int Decimals { get; set; } = 2;
    /// Translation source (the line's transaction amount or its LCY amount) and translation date (whose date's rate).
    public ParallelSource Source { get; set; }
    public ParallelDate Date { get; set; }
    /// Rounding difference account: where a translation rounding difference goes, a gain when the register needs a credit, a loss when a debit.
    public int RoundingGainAccountId { get; set; }
    public int RoundingLossAccountId { get; set; }
}

public record ParallelCurrencyReq(int Slot, string Currency, int? Decimals = null, string? Source = null, string? Date = null,
    string? RoundingGainAccount = null, string? RoundingLossAccount = null);

/// Parallel currency trial balance: one account's opening, movements and closing in a parallel currency.
public record ParallelBalanceRow(string Code, string Name, decimal Opening, decimal Debit, decimal Credit, decimal Closing);

public partial class BcMaster
{
    /// Parallel currencies of the book (up to 8 currency types besides LCY).
    public List<ParallelCurrency> ParallelCurrencies { get; set; } = new();
}

public partial class GlBook
{
    public const int MaxParallel = 8;

    /// Exact parallel amounts for the next Gl() line (a realized gain / loss, a valuation, a discount): taken instead of translating.
    Dictionary<int, decimal>? _parExact;
    /// Per slot, how far the open register's translated lines can be off by rounding (the most its rounding line may be).
    readonly Dictionary<int, decimal> _parBudget = new();
    /// The document line being posted, in the document's currency (a foreign-currency sales / purchase document).
    LineTaxResult? _calcF;
    /// A foreign-currency purchase invoice's inventory lines: their amount in the document's currency, by item ledger entry.
    readonly Dictionary<int, decimal> _ileFcy = new();
    /// G/L lines of the open register a customer / vendor ledger entry already took its parallel amounts from.
    readonly HashSet<int> _cvGlUsed = new();

    public ParallelCurrency ParallelOf(int slot) => M.ParallelCurrencies.FirstOrDefault(p => p.Slot == slot)
        ?? throw new ArgumentException(L.T("No parallel currency slot {0}", slot));

    public ParallelCurrency ParallelOf(string currency) => M.ParallelCurrencies.FirstOrDefault(p => p.Currency == currency)
        ?? throw new ArgumentException(L.T("{0} is not a parallel currency of this book", currency));

    /// The line's net amount (with its non-deductible tax) in the document's currency, signed; blank on a LCY document.
    decimal? NetF(int sign, bool withNonDeductible = false) =>
        _calcF is { } c ? sign * (c.NetAmount + (withNonDeductible ? c.IntoLine : 0)) : null;

    /// The line's transaction currency and its amount in it: a bank line in the bank's currency, a foreign-currency document's
    /// line in the document's currency when its amount is given; otherwise LCY.
    (string Currency, decimal Amount) TxAmount(GlDoc d, int accId, decimal dmc, decimal? fcy)
    {
        if (_bankCtx is { } ctx && BankById(ctx.BankId) is { Currency: not "" } b && b.AccountId == accId) return (b.Currency, ctx.Amount);
        if (fcy is { } f && d.Currency != "") return (d.Currency, f);
        return ("", dmc);
    }

    /// 1 unit of `from` in `to` on a date (blank = LCY), at the exchange rate or at the adjustment rate.
    decimal CrossRate(string from, string to, DateTime date, bool adjustment = false)
    {
        if (from == to) return 1;
        decimal R(string c) => c == "" ? 1 : adjustment ? AdjRateAt(c, date) : RateAt(c, date);
        return R(from) / R(to);
    }

    static decimal Unit(int decimals)
    {
        var u = 1m;
        for (var i = 0; i < decimals; i++) u /= 10;
        return u;
    }

    /// A line's amount in one parallel currency, and how far it can be off by rounding: half a unit of the parallel currency plus
    /// half a unit of the currency it came from at the rate (0 when the line is in the parallel currency already).
    /// entered: the document's own parallel currency rate (1 LCY = entered units of the parallel currency), taken instead of the rate table's
    /// for the parallel currency. A line in a foreign currency then goes into LCY at the document's own typed exchange rate when it is in
    /// the document's currency (own), else at the rate table's.
    (decimal Amount, decimal Budget) Translate(ParallelCurrency p, string cur, decimal amountF, decimal lcy, DateTime date, decimal? entered = null,
        decimal? own = null)
    {
        var (from, value) = p.Source == ParallelSource.BaseCurrency ? ("", lcy) : (cur, amountF);
        if (from == p.Currency) return (value, 0);
        var rate = entered is { } e ? (from == "" ? 1 : own ?? RateAt(from, date)) * e : CrossRate(from, p.Currency, date);
        return (Money.Round(value * rate, p.Decimals), Unit(p.Decimals) / 2 + rate * Unit(DecimalsOf(from)) / 2);
    }

    DateTime TranslationDate(ParallelCurrency p, GlDoc d, DateTime posting) =>
        p.Date == ParallelDate.DocumentDate ? (d.DocumentDate ?? posting) : posting;

    /// The parallel currency rate typed on a document for one parallel currency (1 LCY = ? units of it); null = the rate table's.
    static decimal? ParRateOf(GlDoc? d, ParallelCurrency p) =>
        d?.ParallelRates != null && d.ParallelRates.TryGetValue(p.Currency, out var r) && r > 0 ? r : null;

    /// The exchange rate typed on a document (1 unit of its currency = ? LCY) for a line in that currency; null = the rate table's.
    static decimal? OwnRate(GlDoc? d, string cur) =>
        d != null && cur != "" && cur == d.Currency && d.EnteredRate is { } r && r > 0 ? r : null;

    /// Parallel currency rates typed on a document or draft, checked: only the book's parallel currencies, each above 0; none = null.
    public static Dictionary<string, decimal>? ParallelRatesOf(BcMaster m, IReadOnlyDictionary<string, decimal>? rates)
    {
        if (rates == null || rates.Count == 0) return null;
        var map = new Dictionary<string, decimal>();
        foreach (var (k, v) in rates)
        {
            var code = k.Trim().ToUpperInvariant();
            if (m.ParallelCurrencies.All(p => p.Currency != code)) throw new ArgumentException(L.T("{0} is not a parallel currency of this book; its rate cannot be entered", code));
            if (v <= 0) throw new ArgumentException(L.T("{0} rate must be greater than 0", code));
            map[code] = v;
        }
        return map;
    }

    /// The rate table's 1 LCY = ? units of a parallel currency on a date (what a document shows before the accountant types one);
    /// null when the table has no rate on or before it.
    public decimal? ParallelTableRate(string currency, DateTime date)
    {
        var row = M.ExchRates.LatestOnOrBefore(currency, date);
        return row is { Rate: > 0 } ? Math.Round(1m / row.Rate, 6) : null;
    }

    /// The date a document's lines go into a parallel currency at (its posting date, or its document date as the currency says).
    public DateTime ParallelDateOf(string currency, DateTime posting, DateTime? documentDate) =>
        ParallelOf(currency).Date == ParallelDate.DocumentDate ? (documentDate ?? posting) : posting;

    /// A new line's parallel amounts: the exact ones given, or each translated (and its rounding counted for the register).
    Dictionary<int, decimal>? ParallelFor(GlDoc d, DateTime date, string cur, decimal amountF, decimal lcy, Dictionary<int, decimal>? exact)
    {
        if (M.ParallelCurrencies.Count == 0) return null;
        var map = new Dictionary<int, decimal>();
        foreach (var p in M.ParallelCurrencies)
        {
            decimal v;
            if (exact != null) v = exact.GetValueOrDefault(p.Slot);
            else
            {
                (v, var budget) = Translate(p, cur, amountF, lcy, TranslationDate(p, d, date), ParRateOf(d, p), OwnRate(d, cur));
                _parBudget[p.Slot] = _parBudget.GetValueOrDefault(p.Slot) + budget;
            }
            if (v != 0) map[p.Slot] = v;
        }
        return map.Count == 0 ? null : map;
    }

    static Dictionary<int, decimal>? Clean(Dictionary<int, decimal>? m)
    {
        if (m == null) return null;
        var c = m.Where(kv => kv.Value != 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        return c.Count == 0 ? null : c;
    }

    static Dictionary<int, decimal>? Neg(Dictionary<int, decimal>? m) => Clean(m?.ToDictionary(kv => kv.Key, kv => -kv.Value));

    /// A line in parallel currencies only (no LCY amount), in the open register.
    void AddParOnly(GlDoc d, DateTime date, Cell acc, Dictionary<int, decimal> par, string memo, string cur = "", decimal amountF = 0)
    {
        if (Clean(par) is not { } p) return;
        CheckPostable(acc.Id);
        var (dept, proj) = Dims(d, null, 0, acc.Id);
        Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocId = DocId.From(d.Id), DocNo = d.No, AccountId = AccountId.From(acc.Id),
            ContactId = d.ContactId, Memo = memo, Source = acc.Source, RegisterNo = _reg!.No, TransactionNo = _txn, Dept = dept, Project = proj,
            SourceCode = _reg.SourceCode, ReasonCode = d.ReasonCode, Currency = cur, AmountFcy = amountF, Parallel = p, ParallelOnly = true
        });
    }

    void GlPar(GlDoc d, DateTime date, Cell acc, int slot, decimal amount, string memo) =>
        AddParOnly(d, date, acc, new() { [slot] = amount }, memo);

    int RoundingAccountOf(ParallelCurrency p, decimal missing)
    {
        var id = missing > 0 ? p.RoundingLossAccountId : p.RoundingGainAccountId;
        if (id == 0) throw new ArgumentException(L.T("Parallel currency {0} has no rounding difference {1} account", p.Currency, (missing > 0 ? L.T("loss") : L.T("gain"))));
        return id;
    }

    /// Before a register closes: each parallel currency must balance; a translation rounding difference goes to its rounding account.
    void BalanceParallel()
    {
        var reg = _reg!;
        if (M.ParallelCurrencies.Count == 0 || Entries.Count < reg.From) { _parBudget.Clear(); return; }
        var last = Entries.Last()!;
        var d = new GlDoc { Id = last.DocId, No = last.DocNo, Date = last.Date, ReasonCode = last.ReasonCode };
        foreach (var p in M.ParallelCurrencies)
        {
            decimal sum = 0;
            foreach (var e in Entries.RangeByNo(reg.From, Entries.Count)) sum += e.Par(p.Slot);
            if (sum == 0) continue;
            var tolerance = _parBudget.GetValueOrDefault(p.Slot);
            if (Math.Abs(sum) > tolerance)
                throw new Ledgerline.Domain.Platform.UnbalancedEntryDomainException(
                    L.T("Posting batch #{0} ({1}) is unbalanced in parallel currency {2}: difference {3} exceeds the maximum conversion rounding difference {4:0.######}; rolled back as a whole", reg.No, reg.What, p.Currency, sum, tolerance),
                    sum > 0 ? sum : 0, sum < 0 ? -sum : 0);
            AddParOnly(d, last.Date, new Cell(RoundingAccountOf(p, -sum), L.T("Parallel currency {0} rounding difference account", p.Currency)), new() { [p.Slot] = -sum },
                L.T("Parallel currency {0} conversion rounding difference", p.Currency));
        }
        _parBudget.Clear();
    }

    // ---------- tax entries ----------
    /// A tax entry's tax base / tax amount / non-deductible tax in parallel currencies: each translated by itself as a G/L line in `cur` dated
    /// `posting` would be (so a tax amount agrees with its tax account's line), from the amounts in `cur` or from LCY as each
    /// currency's setup says, at the posting date's or the document date's rate.
    (Dictionary<int, decimal>? Base, Dictionary<int, decimal>? Amount, Dictionary<int, decimal>? NonDeductible) VatParallel(
        IEnumerable<ParallelCurrency> currencies, GlDoc? d, DateTime posting, string cur,
        (decimal Base, decimal Amount, decimal NonDeductible) f, (decimal Base, decimal Amount, decimal NonDeductible) lcy)
    {
        Dictionary<int, decimal> b = new(), a = new(), n = new();
        foreach (var p in currencies)
        {
            var date = d == null ? posting : TranslationDate(p, d, posting);
            decimal T(decimal amountF, decimal amountLcy) => amountF == 0 && amountLcy == 0 ? 0 : Translate(p, cur, amountF, amountLcy, date, ParRateOf(d, p), OwnRate(d, cur)).Amount;
            b[p.Slot] = T(f.Base, lcy.Base);
            a[p.Slot] = T(f.Amount, lcy.Amount);
            n[p.Slot] = T(f.NonDeductible, lcy.NonDeductible);
        }
        return (Clean(b), Clean(a), Clean(n));
    }

    /// An LCY amount in a parallel currency, as an LCY line dated `date` is translated (a withholding entry keeps no parallel
    /// amounts of its own).
    public decimal ParallelOfLcy(int slot, decimal lcy, DateTime date) => lcy == 0 ? 0 : Translate(ParallelOf(slot), "", lcy, lcy, date).Amount;

    static Dictionary<int, decimal>? ParPlus(Dictionary<int, decimal>? a, Dictionary<int, decimal>? b)
    {
        if (a == null) return b;
        if (b == null) return a;
        var m = new Dictionary<int, decimal>(a);
        foreach (var (k, v) in b) m[k] = m.GetValueOrDefault(k) + v;
        return Clean(m);
    }

    /// A reversing tax entry (a copy of its original): its transaction-currency and parallel amounts the other way round.
    static void NegateFcyAndPar(VatEntry r)
    {
        r.BaseFcy = -r.BaseFcy; r.AmountFcy = -r.AmountFcy; r.NonDeductibleFcy = -r.NonDeductibleFcy;
        r.ParBase = Neg(r.ParBase); r.ParAmount = Neg(r.ParAmount); r.ParNonDeductible = Neg(r.ParNonDeductible);
    }

    /// A settlement tax entry: the parallel amounts of the entries it closes, the other way round.
    static void SettlementPar(VatEntry s, IEnumerable<VatEntry> closed)
    {
        Dictionary<int, decimal>? b = null, a = null, n = null;
        foreach (var v in closed) { b = ParPlus(b, v.ParBase); a = ParPlus(a, v.ParAmount); n = ParPlus(n, v.ParNonDeductible); }
        s.ParBase = Neg(b); s.ParAmount = Neg(a); s.ParNonDeductible = Neg(n);
    }

    static Dictionary<int, decimal>? WithPar(Dictionary<int, decimal>? m, int slot, decimal v)
    {
        var c = m == null ? new Dictionary<int, decimal>() : new Dictionary<int, decimal>(m);
        c[slot] = v;
        return Clean(c);
    }

    void SetVatPar(VatEntry e, int slot, decimal b, decimal a, decimal n)
    {
        if (e.Par(VatAmountType.Base, slot) == b && e.Par(VatAmountType.Amount, slot) == a && e.Par(VatAmountType.NonDeductible, slot) == n) return;
        Touch(e);
        e.ParBase = WithPar(e.ParBase, slot, b);
        e.ParAmount = WithPar(e.ParAmount, slot, a);
        e.ParNonDeductible = WithPar(e.ParNonDeductible, slot, n);
    }

    // ---------- customer / vendor entries ----------
    static decimal DtlPar(DtlEntry x, int slot) => x.Parallel?.GetValueOrDefault(slot) ?? 0;

    /// Remaining amount in a parallel currency (the sum of the detailed entries), all or up to a date.
    public decimal ParRemaining(CvEntry e, int slot, DateTime? asOf = null) =>
        DtlOf(e).Where(x => asOf == null || x.Date <= asOf).Sum(x => DtlPar(x, slot));

    decimal ParInitial(CvEntry e, int slot) => DtlOf(e).Where(x => x.Type == DtlType.InitialEntry).Sum(x => DtlPar(x, slot));

    /// A new ledger entry's parallel amounts: those of its receivables / payables line in the open register, so the subledger and
    /// the control account agree; with no G/L line of its own, translated as such a line would be.
    Dictionary<int, decimal>? CvInitialParallel(GlDoc d, int controlId, decimal amount, decimal amountLcy)
    {
        if (M.ParallelCurrencies.Count == 0) return null;
        if (_reg != null && amountLcy != 0)
        {
            var inReg = Entries.RangeByNo(_reg.From, Entries.Count);
            for (var i = inReg.Count - 1; i >= 0; i--)
            {
                var g = inReg[i];
                if (g.AccountId == controlId && !g.ParallelOnly && g.Debit - g.Credit == amountLcy && g.DocId == d.Id && _cvGlUsed.Add(g.No))
                    return Clean(g.Parallel);
            }
        }
        var map = new Dictionary<int, decimal>();
        foreach (var p in M.ParallelCurrencies) map[p.Slot] = Translate(p, d.Currency, amount, amountLcy, TranslationDate(p, d, d.Date), ParRateOf(d, p), OwnRate(d, d.Currency)).Amount;
        return Clean(map);
    }

    // ---------- adding a parallel currency ----------
    /// Add a parallel currency and give the whole history its amounts in it (SAP: subsequent implementation of a currency type):
    /// - every posted line translated as the currency's setup says, at its posting date's rate (a document's date is not kept on
    ///   older lines); a register left unbalanced by the rounding gets a line in the new currency only on its rounding account;
    /// - a reversal mirrors its original's amounts (and its rounding line);
    /// - a year-end closing closes what the year's income statement accounts hold in the new currency into retained earnings;
    /// - the month-end valuations of the other currency types are 0 in it, and its own past valuations are not made (each was
    ///   reversed the next day; the next month-end run values it like the others);
    /// - customer / vendor detailed entries get their amounts at their ledger entry's date, so open items carry their original value.
    public ParallelCurrency AddParallelCurrency(ParallelCurrencyReq r) => Atomic(() =>
    {
        M.RequireModuleFeature(ModuleFeature.ParallelCurrency);
        if (r.Slot < 1 || r.Slot > MaxParallel) throw new ArgumentException(L.T("Parallel currency slot must be between 1 and {0}", MaxParallel));
        var code = (r.Currency ?? "").Trim().ToUpperInvariant();
        if (code == "") throw new ArgumentException(L.T("Enter a currency"));
        if (code == M.Company.Currency) throw new ArgumentException(L.T("{0} is the local currency and cannot be set as a parallel currency", code));
        var card = Cur(code)!;
        if (M.ParallelCurrencies.Any(p => p.Slot == r.Slot)) throw new ArgumentException(L.T("Parallel currency slot {0} is already used ({1})", r.Slot, ParallelOf(r.Slot).Currency));
        if (M.ParallelCurrencies.Any(p => p.Currency == code)) throw new ArgumentException(L.T("{0} is already a parallel currency", code));
        var decimals = r.Decimals ?? card.Decimals;
        if (decimals < 0 || decimals > 6) throw new ArgumentException(L.T("Amount decimal places must be between 0 and 6"));
        int Account(string? accCode, string what)
        {
            if (string.IsNullOrWhiteSpace(accCode)) throw new ArgumentException(L.T("Enter the {0} of the parallel currency", what));
            var id = M.AccByCode(accCode);
            CheckPostable(id);
            CheckDirectPosting(id);
            return id;
        }
        var p = new ParallelCurrency
        {
            Slot = r.Slot, Currency = code, Decimals = decimals, Source = ParallelText.ParseSource(r.Source), Date = ParallelText.ParseDate(r.Date),
            RoundingGainAccountId = Account(r.RoundingGainAccount, L.T("Rounding gain account")), RoundingLossAccountId = Account(r.RoundingLossAccount, L.T("Rounding loss account"))
        };
        var list = M.ParallelCurrencies;
        var at = list.Count(x => x.Slot < p.Slot);
        list.Insert(at, p);
        OnUndo(() => list.Remove(p));
        Backfill(p);
        M.Log(L.T("Parallel currency"), code, L.T("Created"), null,
            L.T("Slot {0}, {1} decimal places, converted at {2}, {3} rate, rounding difference {4} / {5}", p.Slot, p.Decimals, p.Source.Text(), p.Date.Text(), M.Code(p.RoundingGainAccountId), M.Code(p.RoundingLossAccountId)), L.T("Created"));
        return p;
    });

    void SetPar(GlEntry e, int slot, decimal v)
    {
        if (e.Par(slot) == v) return;
        Touch(e);
        var m = e.Parallel == null ? new Dictionary<int, decimal>() : new Dictionary<int, decimal>(e.Parallel);
        m[slot] = v;
        e.Parallel = Clean(m);
    }

    void Backfill(ParallelCurrency p)
    {
        var s = p.Slot;
        // Full table scan (remaining): adding a parallel currency must fill in amounts for all the history.
        var original = Entries.ScanAll().ToList();
        // 1. Lines: translated, a reversal mirrored, a valuation 0; closings come last.
        foreach (var e in original)
        {
            if (e.Closing) continue;
            decimal v;
            if (e.ReversalOfNo != 0) v = -Entries.Find(e.ReversalOfNo)!.Par(s);
            else if (e.ParallelOnly || e.SourceCode == "EXCHRATADJ") v = 0;
            else
            {
                var lcy = e.Debit - e.Credit;
                v = Translate(p, e.Currency, e.Currency == "" ? lcy : e.AmountFcy, lcy, e.Date).Amount;
            }
            SetPar(e, s, v);
        }
        // 2. Rounding lines, register by register; a reversal register mirrors its originals' rounding lines when they account for it.
        var rounding = new Dictionary<int, List<GlEntry>>();
        foreach (var g in original.Where(e => !e.Closing).GroupBy(e => e.RegisterNo).OrderBy(g => g.Key))
        {
            var sum = g.Sum(e => e.Par(s));
            if (sum == 0) continue;
            var last = g.Last();
            var made = new List<GlEntry>();
            var origRegs = g.Where(e => e.ReversalOfNo != 0).Select(e => Entries.Find(e.ReversalOfNo)!.RegisterNo).Distinct().ToList();
            var mirror = origRegs.SelectMany(no => rounding.GetValueOrDefault(no) ?? []).ToList();
            if (mirror.Count > 0 && mirror.Sum(x => x.Par(s)) == sum)
                foreach (var x in mirror) made.Add(BackfillLine(last, x.AccountId, -x.Par(s), s, L.T("Reverse {0}", x.Memo)));
            else
                made.Add(BackfillLine(last, AccountId.From(RoundingAccountOf(p, -sum)), -sum, s, L.T("Parallel currency {0} conversion rounding difference (backfill)", p.Currency)));
            rounding[g.Key] = made;
        }
        // 3. Year-end closings: what each year's income statement accounts hold in the new currency, into retained earnings.
        // A year closed more than once (closed again): a later closing counts what the year's earlier closings (already filled in) took out.
        foreach (var g in original.Where(e => e.Closing).GroupBy(e => e.RegisterNo).OrderBy(g => g.First().Date).ThenBy(g => g.Key))
        {
            var date = g.First().Date;
            var held = Entries.Between(new DateTime(date.Year, 1, 1), date).Where(e => (!e.Closing || e.RegisterNo < g.Key) && InfoOf(e.AccountId).IncomeStatement)
                .GroupBy(e => (int)e.AccountId).ToDictionary(x => x.Key, x => x.Sum(e => e.Par(s)));
            var total = held.Values.Sum();
            var retained = g.FirstOrDefault(e => !InfoOf(e.AccountId).IncomeStatement);
            foreach (var e in g)
            {
                if (e == retained) continue;
                SetPar(e, s, -held.GetValueOrDefault(e.AccountId));
                held.Remove(e.AccountId);
            }
            if (retained != null) SetPar(retained, s, total);
            foreach (var (acc, v) in held.Where(kv => kv.Value != 0))
            {
                var x = BackfillLine(g.Last(), AccountId.From(acc), -v, s, L.T("Close profit and loss (parallel currency backfill)"));
                x.Closing = true;
            }
        }
        // 4. Customer / vendor detailed entries, at their ledger entry's date.
        var cv = CvEntries.ScanAll().ToDictionary(e => (e.Side, e.No));
        foreach (var x in DtlEntries.ScanAll())
        {
            var e = cv[(x.Side, x.EntryNo)];
            var v = Translate(p, e.Currency, x.Amount, x.AmountLcy, e.Date).Amount;
            if (v == DtlPar(x, s)) continue;
            Touch(x);
            var m = x.Parallel == null ? new Dictionary<int, decimal>() : new Dictionary<int, decimal>(x.Parallel);
            m[s] = v;
            x.Parallel = Clean(m);
        }
        // 5. Tax entries, as their G/L lines are: translated from their transaction-currency amounts (or LCY) at their posting date
        //    (a realization at its own date, which its G/L lines are on); a reversal mirrors its original, a settlement is what
        //    it closed the other way round.
        foreach (var v in VatEntries.ScanAll())
        {
            if (v.ReversalOfNo != 0)
            {
                var o = VatEntries.Get(v.ReversalOfNo);
                SetVatPar(v, s, -o.Par(VatAmountType.Base, s), -o.Par(VatAmountType.Amount, s), -o.Par(VatAmountType.NonDeductible, s));
                continue;
            }
            if (v.Type == VatEntryType.Settlement)
            {
                var closed = VatEntries.ClosedBy(v.No).ToList();
                SetVatPar(v, s, -closed.Sum(o => o.Par(VatAmountType.Base, s)), -closed.Sum(o => o.Par(VatAmountType.Amount, s)),
                    -closed.Sum(o => o.Par(VatAmountType.NonDeductible, s)));
                continue;
            }
            var date = v.UnrealizedEntryNo != 0 ? v.VatDate : v.PostingDate;
            var f = v.Currency == "" ? (v.Base, v.Amount, v.NonDeductible) : (v.BaseFcy, v.AmountFcy, v.NonDeductibleFcy);
            var (b, a, n) = VatParallel([p], null, date, v.Currency, f, (v.Base, v.Amount, v.NonDeductible));
            SetVatPar(v, s, b?.GetValueOrDefault(s) ?? 0, a?.GetValueOrDefault(s) ?? 0, n?.GetValueOrDefault(s) ?? 0);
        }
    }

    /// A backfilled line in the new parallel currency only, belonging to an earlier register (kept with its transaction).
    GlEntry BackfillLine(GlEntry like, AccountId acc, decimal amount, int slot, string memo)
    {
        CheckPostable(acc);
        var e = new GlEntry
        {
            No = Entries.Count + 1, Date = like.Date, DocId = like.DocId, DocNo = like.DocNo, AccountId = acc, Memo = memo,
            Source = L.T("Parallel currency backfill"), RegisterNo = like.RegisterNo, TransactionNo = like.TransactionNo, SourceCode = like.SourceCode,
            Parallel = Clean(new() { [slot] = amount }), ParallelOnly = true
        };
        Entries.Add(e);
        return e;
    }

    // ---------- reports ----------
    /// Parallel currency trial balance: each posting account's opening balance, debits, credits and closing balance in a parallel currency.
    public List<ParallelBalanceRow> ParallelTrialBalance(int slot, DateTime from, DateTime to)
    {
        ParallelOf(slot);
        var rows = new List<ParallelBalanceRow>();
        foreach (var g in Entries.Between(null, to).Where(e => e.Par(slot) != 0).GroupBy(e => (int)e.AccountId))
        {
            var open = g.Where(e => e.Date < from).Sum(e => e.Par(slot));
            var period = g.Where(e => e.Date >= from).Select(e => e.Par(slot)).ToList();
            var dr = period.Where(v => v > 0).Sum();
            var cr = -period.Where(v => v < 0).Sum();
            if (open == 0 && dr == 0 && cr == 0) continue;
            rows.Add(new ParallelBalanceRow(M.Code(g.Key), M.Acc(g.Key)?.Name ?? "", open, dr, cr, open + dr - cr));
        }
        return rows.OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }
}
