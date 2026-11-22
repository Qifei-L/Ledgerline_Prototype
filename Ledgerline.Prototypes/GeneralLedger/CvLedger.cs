using System.Reflection;

namespace Ledgerline.Prototypes.GeneralLedger;

// 客户分类账 / 供应商分类账 (Customer / Vendor Ledger Entries) and their 明细分录 (Detailed Ledger Entries), BC style.
// A ledger entry is written once, when its document or journal line posts; what happens to it afterwards (applications,
// payment discounts, exchange rate adjustments, realized gains and losses, unapplications) is appended as detailed entries.
// Remaining Amount and Remaining Amt. (LCY) are the sums of the detailed entries (FlowFields in BC).
//
// Application of an amount A between an entry being paid (O, the old entry, e.g. an invoice) and the applying entry (N, the new entry,
// e.g. a payment), BC codeunit 12 (CalcApplication, CalcCurrencyUnrealizedGainLoss, CalcCurrencyRealizedGainLoss):
//   O and N: the unrealized gain / loss earlier exchange rate adjustments put on them is reversed in proportion to what is applied
//            (未实现收益 / 未实现损失 detailed entries with the opposite amount, G/L: receivables / payables ↔ the currency's unrealized
//            account). Nothing is reversed at a period start: only an application (or unapplication) moves unrealized amounts;
//   N: 核销 +A at N's original rate (BC: Applied Amount (LCY) = Applied Amount / N's Original Currency Factor);
//   O: 核销 −A at that same LCY amount (applications post nothing to the G/L);
//   O: 付款折扣 / 付款容差 (the rest of O that is let go), at N's rate, to the posting group's discount / tolerance account;
//   O: 已实现收益/损失 = what N gave in LCY − what O was booked at (A at O's original rate), to O's currency's realized account.
// Entries in different currencies (币种间核销 = 全部 / 欧洲货币联盟 in 销售和应收设置 / 采购和应付设置): O's remaining is converted to
// N's currency at the application date's exchange rates (BC: ExchangeAmount); a payment within 核销舍入精度 of it writes the
// difference off as 核销舍入 (Appln. Rounding, to the posting group's 币种核销舍入科目) so both close. An LCY entry has no gain or loss:
// when O is in LCY the realized gain / loss is N's (what O was worth in LCY − N's part at N's original rate).
// Positive LCY on a gain / loss detailed entry = more receivable or less payable = a gain.

public enum CvSide { Customer, Vendor }
public enum CvDocType { None, Payment, Invoice, CreditMemo, FinanceChargeMemo, Reminder, Refund }
public enum DtlType { InitialEntry, Application, UnrealizedLoss, UnrealizedGain, RealizedLoss, RealizedGain, PaymentDiscount, PaymentTolerance, ApplnRounding }

public static class CvText
{
    public static string Text(this CvSide s) => s == CvSide.Customer ? "客户" : "供应商";
    public static string Text(this CvDocType t) => t switch
    {
        CvDocType.Payment => "收付款", CvDocType.Invoice => "发票", CvDocType.CreditMemo => "贷项通知单",
        CvDocType.FinanceChargeMemo => "财务费用通知单", CvDocType.Reminder => "催款单", CvDocType.Refund => "退款", _ => ""
    };
    public static string Text(this DtlType t) => t switch
    {
        DtlType.InitialEntry => "初始分录", DtlType.Application => "核销", DtlType.UnrealizedLoss => "未实现损失", DtlType.UnrealizedGain => "未实现收益",
        DtlType.RealizedLoss => "已实现损失", DtlType.RealizedGain => "已实现收益", DtlType.PaymentDiscount => "付款折扣",
        DtlType.ApplnRounding => "核销舍入", _ => "付款容差"
    };
    public static CvDocType ParseDocType(string? s) => s switch
    {
        null or "" => CvDocType.None,
        "payment" or "收付款" or "付款" or "收款" => CvDocType.Payment, "invoice" or "发票" => CvDocType.Invoice,
        "credit-memo" or "贷项" or "贷项通知单" => CvDocType.CreditMemo, "refund" or "退款" => CvDocType.Refund,
        "finance-charge-memo" or "财务费用通知单" => CvDocType.FinanceChargeMemo, "reminder" or "催款单" => CvDocType.Reminder,
        _ => throw new ArgumentException($"凭证类型看不懂：{s}（payment / invoice / credit-memo / refund）")
    };
    /// A stored document type string (also old 付款 / 收款) as shown today; unknown text stays as it is.
    public static string DocTypeText(string? s)
    {
        try { return ParseDocType(s).Text(); } catch (ArgumentException) { return s ?? ""; }
    }
    public static CvSide ParseSide(string? s) => s switch
    {
        "customer" or "客户" => CvSide.Customer, "vendor" or "供应商" => CvSide.Vendor,
        _ => throw new ArgumentException($"看不懂：{s}（customer / vendor）")
    };
}

/// 客户分类账分录 / 供应商分类账分录. Amounts carry the G/L sign: a customer invoice and a vendor payment are positive.
public class CvEntry
{
    public int No { get; set; }
    public CvSide Side { get; set; }
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    public CvDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public int DocId { get; set; }
    public string ExtDocNo { get; set; } = "";
    public string Description { get; set; } = "";
    /// 币种 (blank = LCY), 原始汇率 (the rate it posted at) and 调整后汇率 (the last exchange rate adjustment's).
    public string Currency { get; set; } = "";
    public decimal Rate { get; set; } = 1;
    public decimal AdjustedRate { get; set; } = 1;
    /// 原始金额 / 原始金额（本位币）: the initial entry.
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    /// 剩余金额 / 剩余金额（本位币）: the sums of the detailed entries (recomputed when the book is loaded).
    public decimal Remaining { get; set; }
    public decimal RemainingLcy { get; set; }
    public DateTime DueDate { get; set; }
    public string PaymentTerms { get; set; } = "";
    /// 付款折扣日期, 原始可享付款折扣, 剩余可享付款折扣 (in the entry's currency, with the entry's sign).
    public DateTime? PmtDiscDate { get; set; }
    public decimal OrigPmtDiscPossible { get; set; }
    public decimal RemPmtDiscPossible { get; set; }
    /// 最大付款容差 (positive, in the entry's currency).
    public decimal MaxPaymentTolerance { get; set; }
    public bool Open { get; set; } = true;
    /// 结清分录号 / 结清日期 / 结清金额 (Closed by Entry No., Closed at Date, Closed by Amount).
    public int ClosedByNo { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal ClosedByAmount { get; set; }
    /// The receivables / payables account and the posting group it came from.
    public int AccountId { get; set; }
    public string PostingGroup { get; set; } = "";
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    /// 上次催款级别 and the issued reminder's due date (the next level's grace period counts from it); last finance charge date.
    public int LastReminderLevel { get; set; }
    public DateTime? LastReminderDue { get; set; }
    public DateTime? LastFinChargeDate { get; set; }
    public bool Reversed { get; set; }
    public int ReversalOfNo { get; set; }
    /// 暂挂 (On Hold): a code (up to 3 characters, e.g. DSP); blank = not on hold. 建议供应商付款 skips entries on hold.
    public string OnHold { get; set; } = "";
    /// 核销 ID / 核销金额 (Applies-to ID, Amount to Apply): working fields of 核销分录 (Apply Entries), as BC keeps them on the entry:
    /// the entries marked for the next application and how much of each (with the entry's sign; 0 = its remaining amount).
    /// Cleared when the application (or the journal line that applies them) posts; null = not marked.
    public string? AppliesToId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AmountToApply { get; set; }
}

/// 明细客户 / 供应商分类账分录 (Detailed Cust. / Vendor Ledg. Entry): appended, never changed (an unapplication appends the opposite).
public class DtlEntry
{
    public int No { get; set; }
    public CvSide Side { get; set; }
    public int EntryNo { get; set; }
    public DtlType Type { get; set; }
    public DateTime Date { get; set; }
    public CvDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    public int ContactId { get; set; }
    /// 已核销分录号 (Applied Cust./Vend. Ledger Entry No.) and the application this belongs to.
    public int AppliedEntryNo { get; set; }
    public int ApplicationNo { get; set; }
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    public bool Unapplied { get; set; }
    public int UnappliedByNo { get; set; }
    public DateTime InitialDueDate { get; set; }
    public CvDocType InitialDocType { get; set; }
    /// The receivables / payables account and the account on the other side (discount, tolerance, gains / losses); 0 = no G/L.
    public int ControlAccountId { get; set; }
    public int OffsetAccountId { get; set; }
    /// On the paid entry's application: the payment discount it still had (restored by an unapplication).
    public decimal? RemPmtDiscBefore { get; set; }
}

public record ApplyTarget(CvEntry Entry, decimal? Max = null);
public record ApplyEntryReq(int EntryNo, decimal? Amount = null);
/// 过账核销 (Post Application): the applying entry and the entries it is applied to (amount = how much of each; blank = all).
public record ApplyReq(string Side, int EntryNo, List<ApplyEntryReq> Entries, DateTime? Date = null);
public record UnapplyReq(DateTime? Date = null);

public partial class GlBook
{
    public List<CvEntry> CvEntries { get; } = new();
    public List<DtlEntry> DtlEntries { get; } = new();

    // ---------- undo: everything a posting changes in place can be put back if it fails (or was only a preview) ----------
    readonly List<Action> _undo = new();
    int _depth;
    static readonly MethodInfo Mwc = typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// Remember an object's fields before changing them.
    internal void Touch<T>(T o) where T : class
    {
        var copy = (T)Mwc.Invoke(o, null)!;
        _undo.Add(() =>
        {
            foreach (var p in typeof(T).GetProperties())
                if (p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0) p.SetValue(o, p.GetValue(copy));
        });
    }

    internal void OnUndo(Action a) => _undo.Add(a);

    System.Collections.IList[] Appendable() =>
        [Docs, Entries, Iles, Values, Registers, VatEntries, CvEntries, DtlEntries, BankEntries, WhtEntries, PostedJournals, Reminders, FinChargeMemos, BankRecs, ExchAdjRegisters, Whse.Entries, GlItemRelations];

    public record BookMark(int[] Counts, int Undo, int Id, Dictionary<GlKind, int> Seq, int Txn, int LastTxn);

    public BookMark MarkNow() => new(Appendable().Select(l => l.Count).ToArray(), _undo.Count, _id, new(_seq), _txn, _lastTxn);

    /// Cut every list back to the mark and undo every change since; with scalars, the number series too (a preview).
    public void Rollback(BookMark m, bool scalars)
    {
        var lists = Appendable();
        for (var i = 0; i < lists.Length; i++) while (lists[i].Count > m.Counts[i]) lists[i].RemoveAt(lists[i].Count - 1);
        foreach (var list in _byItem.Values) list.RemoveAll(x => x.No > m.Counts[2]);
        for (var i = _undo.Count - 1; i >= m.Undo; i--) _undo[i]();
        _undo.RemoveRange(m.Undo, _undo.Count - m.Undo);
        if (scalars) { _id = m.Id; _seq.Clear(); foreach (var (k, v) in m.Seq) _seq[k] = v; _txn = m.Txn; _lastTxn = m.LastTxn; }
        _dtlIdx = null;
        _version++;
    }

    /// Run a write as one unit: if it throws, nothing it did stays behind.
    public T Atomic<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try { return f(); }
        catch (ArgumentException) { Rollback(mark, false); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    // ---------- lookups ----------
    Dictionary<(CvSide, int), List<DtlEntry>>? _dtlIdx;
    int _dtlIdxCount;

    public List<DtlEntry> DtlOf(CvEntry e)
    {
        if (_dtlIdx == null || _dtlIdxCount > DtlEntries.Count) { _dtlIdx = new(); _dtlIdxCount = 0; }
        for (; _dtlIdxCount < DtlEntries.Count; _dtlIdxCount++)
        {
            var x = DtlEntries[_dtlIdxCount];
            if (!_dtlIdx.TryGetValue((x.Side, x.EntryNo), out var l)) _dtlIdx[(x.Side, x.EntryNo)] = l = new();
            l.Add(x);
        }
        return _dtlIdx.GetValueOrDefault((e.Side, e.No)) ?? [];
    }

    public CvEntry Cv(CvSide side, int no) => CvEntries.FirstOrDefault(e => e.Side == side && e.No == no)
        ?? throw new ArgumentException($"没有{side.Text()}分类账分录 #{no}");

    public IEnumerable<CvEntry> CvOf(CvSide side) => CvEntries.Where(e => e.Side == side);

    public decimal RemainingAt(CvEntry e, DateTime asOf) => DtlOf(e).Where(x => x.Date <= asOf).Sum(x => x.Amount);
    public decimal RemainingLcyAt(CvEntry e, DateTime asOf) => DtlOf(e).Where(x => x.Date <= asOf).Sum(x => x.AmountLcy);

    /// After loading: Remaining amounts from the detailed entries.
    void RecalcRemaining()
    {
        _dtlIdx = null;
        foreach (var e in CvEntries)
        {
            var d = DtlOf(e);
            e.Remaining = d.Sum(x => x.Amount);
            e.RemainingLcy = d.Sum(x => x.AmountLcy);
        }
    }

    PartyGroup GroupOf(CvEntry e) => (e.Side == CvSide.Customer ? M.CustomerGroups : M.VendorGroups).FirstOrDefault(g => g.Code == e.PostingGroup)
        ?? throw new ArgumentException($"找不到{e.Side.Text()}过账组：{e.PostingGroup}");

    int GroupAcc(CvEntry e, decimal offsetDmc, Func<PartyGroup, int> debit, Func<PartyGroup, int> credit, string what)
    {
        var g = GroupOf(e);
        var id = offsetDmc > 0 ? debit(g) : credit(g);
        if (id == 0) throw new ArgumentException($"{e.Side.Text()}过账组 {g.Code} 没有填{what}{(offsetDmc > 0 ? "借方" : "贷方")}科目");
        return id;
    }

    int GainAcc(string currency, bool realized, bool gain)
    {
        var c = Cur(currency) ?? throw new ArgumentException("本位币分录没有汇兑损益");
        var id = (realized, gain) switch
        {
            (true, true) => c.RealizedGainsAccId, (true, false) => c.RealizedLossesAccId,
            (false, true) => c.UnrealizedGainsAccId, _ => c.UnrealizedLossesAccId
        };
        if (id == 0) throw new ArgumentException($"币种 {c.Code} 没有填{(realized ? "已实现" : "未实现")}{(gain ? "收益" : "损失")}科目");
        return id;
    }

    // ---------- writing entries ----------
    /// A new ledger entry and its initial detailed entry. Discount and tolerance come from the document's payment terms.
    internal CvEntry NewCv(CvSide side, GlDoc d, Contact c, CvDocType type, decimal amount, decimal amountLcy, Cell control, string description,
        DateTime? due = null, DateTime? discDate = null, decimal discPct = 0)
    {
        var group = side == CvSide.Customer ? c.CustomerGroup ?? "" : c.VendorGroup ?? "";
        var e = new CvEntry
        {
            No = CvEntries.Count(x => x.Side == side) + 1, Side = side, ContactId = c.Id, Date = d.Date, DocType = type, DocNo = d.No, DocId = d.Id,
            ExtDocNo = d.ExtDocNo, Description = description, Currency = d.Currency, Rate = d.Rate, AdjustedRate = d.Rate,
            Amount = amount, AmountLcy = amountLcy, DueDate = due ?? d.Date, PmtDiscDate = discDate, PaymentTerms = d.PaymentTerms,
            AccountId = control.Id, PostingGroup = group, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
        };
        if (discPct != 0 && discDate != null) e.OrigPmtDiscPossible = e.RemPmtDiscPossible = RoundIn(e.Currency, amount * discPct / 100);
        if (type is CvDocType.Invoice or CvDocType.CreditMemo && (M.PaymentTolerancePct > 0 || M.MaxPaymentTolerance > 0))
        {
            var byPct = M.PaymentTolerancePct > 0 ? RoundIn(e.Currency, Math.Abs(amount) * M.PaymentTolerancePct / 100) : decimal.MaxValue;
            var byMax = M.MaxPaymentTolerance > 0 ? RoundIn(e.Currency, M.MaxPaymentTolerance / d.Rate) : decimal.MaxValue;
            e.MaxPaymentTolerance = Math.Min(byPct, byMax);
        }
        CvEntries.Add(e);
        AddDtl(e, DtlType.InitialEntry, d.Date, amount, amountLcy, d.No, type);
        return e;
    }

    DtlEntry AddDtl(CvEntry e, DtlType t, DateTime date, decimal amount, decimal lcy, string docNo, CvDocType docType,
        int applied = 0, int app = 0, int offset = 0)
    {
        Touch(e);
        e.Remaining += amount;
        e.RemainingLcy += lcy;
        var x = new DtlEntry
        {
            No = DtlEntries.Count + 1, Side = e.Side, EntryNo = e.No, Type = t, Date = date, DocType = docType, DocNo = docNo, Currency = e.Currency,
            Amount = amount, AmountLcy = lcy, ContactId = e.ContactId, AppliedEntryNo = applied, ApplicationNo = app, TransactionNo = _txn,
            RegisterNo = _reg?.No ?? 0, InitialDueDate = e.DueDate, InitialDocType = e.DocType, ControlAccountId = e.AccountId, OffsetAccountId = offset
        };
        DtlEntries.Add(x);
        return x;
    }

    /// The G/L side of a detailed entry: the receivables / payables account and the account on the other side.
    void DtlGl(GlDoc d, DateTime date, CvEntry e, decimal lcy, int offset, string memo)
    {
        if (lcy == 0) return;
        var keep = d.ContactId;
        d.ContactId = e.ContactId;
        Gl(d, date, new Cell(e.AccountId, $"{e.Side.Text()}过账组 {e.PostingGroup}"), lcy, memo);
        Gl(d, date, new Cell(offset, memo), -lcy, memo);
        d.ContactId = keep;
    }

    decimal UnrealizedOf(CvEntry e) => DtlOf(e).Where(x => x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss).Sum(x => x.AmountLcy);

    int NextApplicationNo() => DtlEntries.Select(x => x.ApplicationNo).DefaultIfEmpty(0).Max() + 1;

    // ---------- application ----------
    /// Apply the applying entry (and other entries of its sign) to entries of the opposite sign, oldest first.
    /// Called while a posting is open (a payment, a journal, a credit memo) or by PostApplication. Returns the amount applied.
    internal decimal ApplySet(GlDoc d, CvEntry applying, List<ApplyTarget> targets, DateTime date, int appNo)
    {
        var all = targets.Select(t => t.Entry).Append(applying).Distinct().ToList();
        foreach (var e in all)
        {
            if (e.Side != applying.Side || e.ContactId != applying.ContactId) throw new ArgumentException($"分录 #{e.No} 不是同一个{applying.Side.Text()}的");
            if (!CanApplyBetween(applying.Side, applying.Currency, e.Currency))
                throw new ArgumentException($"分录 #{e.No} 的币种 {Show(e.Currency)} 和 #{applying.No} 的 {Show(applying.Currency)} 不同：{(applying.Side == CvSide.Customer ? "销售和应收设置" : "采购和应付设置")}的「币种间核销」是「{ApplnBetweenText(applying.Side == CvSide.Customer ? M.SalesApplnBetweenCurrencies : M.PurchApplnBetweenCurrencies)}」（BC：Appln. between Currencies）");
            if (!e.Open) throw new ArgumentException($"{e.Side.Text()}分类账分录 #{e.No}（{e.DocNo}）已经结清");
            if (e.Date > date) throw new ArgumentException($"核销日期 {date:yyyy-MM-dd} 早于分录 #{e.No} 的过账日期 {e.Date:yyyy-MM-dd}");
        }
        var left = targets.Where(t => t.Max != null).ToDictionary(t => t.Entry.No, t => t.Max!.Value);
        var sign = Math.Sign(applying.Remaining);
        var opposite = targets.Select(t => t.Entry).Where(e => Math.Sign(e.Remaining) == -sign).OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
        var same = targets.Select(t => t.Entry).Where(e => e != applying && Math.Sign(e.Remaining) == sign).OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
        same.Add(applying);
        decimal total = 0;
        foreach (var o in opposite)
            foreach (var n in same)
            {
                if (o.Remaining == 0) break;
                if (n.Remaining == 0) continue;
                var avail = left.TryGetValue(n.No, out var ln) ? ln : Math.Abs(n.Remaining);
                decimal? cap = left.TryGetValue(o.No, out var lo) ? lo : null;
                if (avail <= 0 || cap <= 0) continue;
                var (a, taken) = ApplyPair(d, n, o, avail, cap, date, appNo);
                if (left.ContainsKey(n.No)) left[n.No] -= a;
                if (left.ContainsKey(o.No)) left[o.No] -= taken;
                if (n == applying) total += a;
                else if (o == applying) total += taken;
            }
        if (total == 0 && DtlEntries.All(x => x.ApplicationNo != appNo)) throw new ArgumentException("没有可以核销的金额（方向相反、未结清的分录才能互相核销）");
        return total;
    }

    static string Show(string cur) => cur == "" ? "本位币" : cur;

    public static string ApplnBetweenText(ApplnBetweenCurrencies v) => v switch { ApplnBetweenCurrencies.All => "全部", ApplnBetweenCurrencies.Emu => "欧洲货币联盟", _ => "无" };

    /// BC CheckAgainstApplnCurrency: may entries in these two currencies be applied to each other (币种间核销 of the side's setup)?
    public bool CanApplyBetween(CvSide side, string a, string b)
    {
        if (a == b) return true;
        var s = side == CvSide.Customer ? M.SalesApplnBetweenCurrencies : M.PurchApplnBetweenCurrencies;
        if (s == ApplnBetweenCurrencies.All) return true;
        bool Emu(string c) => c == "" ? M.LcyEmuCurrency : Cur(c)!.EmuCurrency;
        return s == ApplnBetweenCurrencies.Emu && Emu(a) && Emu(b);
    }

    /// An amount in one currency in another, at the exchange rates of a date (BC: CurrExchRate.ExchangeAmount), rounded to the
    /// target currency's decimals.
    public decimal Exchange(decimal amount, string from, string to, DateTime date) =>
        from == to || amount == 0 ? amount : RoundIn(to, amount * RateAt(from, date) / RateAt(to, date));

    /// 核销舍入精度 used when N is applied to an entry in another currency: N's currency's; for an LCY N, the G/L setup's (BC).
    decimal ApplnRoundingPrecisionOf(CvEntry n) => n.Currency != "" ? Cur(n.Currency)!.ApplnRoundingPrecision : M.ApplnRoundingPrecision;

    /// One application between N (the applying side) and O (the entry applied to). Returns what N gave (in N's currency) and what O
    /// let go (applied, discount and tolerance, in O's currency).
    (decimal A, decimal Taken) ApplyPair(GlDoc d, CvEntry n, CvEntry o, decimal avail, decimal? cap, DateTime date, int appNo)
    {
        int sO = Math.Sign(o.Remaining), sN = Math.Sign(n.Remaining);
        if (sO == 0 || sN == 0 || sO == sN) return (0, 0);
        decimal remO = Math.Abs(o.Remaining), remN = Math.Abs(n.Remaining);
        avail = Math.Min(avail, remN);
        var capO = Math.Min(remO, cap ?? remO);
        var cross = n.Currency != o.Currency;
        var paying = n.DocType is CvDocType.Payment or CvDocType.Refund;
        var docNo = d.No; var dt = n.DocType;

        // 0. Different currencies: a payment / refund whose remaining differs from O's (in N's currency) by no more than the
        //    核销舍入精度 takes the difference as 核销舍入 (BC CalcCurrencyApplnRounding), at N's adjusted rate.
        if (cross && paying && cap == null && avail == remN)
        {
            var diff = Math.Abs(Exchange(o.Remaining, o.Currency, n.Currency, date)) - remN;
            if (diff != 0 && Math.Abs(diff) <= ApplnRoundingPrecisionOf(n))
            {
                var lcy = n.Currency == "" ? sN * diff : Money.Round(sN * diff * n.AdjustedRate);
                var acc = GroupAcc(n, -lcy, g => g.CurrApplnRndgDebitAccId, g => g.CurrApplnRndgCreditAccId, "币种核销舍入");
                AddDtl(n, DtlType.ApplnRounding, date, sN * diff, lcy, docNo, dt, o.No, appNo, acc);
                DtlGl(d, date, n, lcy, acc, $"核销舍入 {n.DocNo}↔{o.DocNo}");
                avail = remN = Math.Abs(n.Remaining);
            }
        }

        // 1. How much: payment discount if paid in full by the discount date; tolerance if the payment falls short by no more than allowed.
        // (Only a payment or a refund earns a discount or a tolerance; a credit memo just applies its amount. Not between currencies.)
        decimal disc = 0, tol = 0, a, aO;
        if (!cross)
        {
            var discAmt = paying ? Math.Abs(o.RemPmtDiscPossible) : 0;
            if (discAmt != 0 && o.PmtDiscDate is { } dd && date <= dd && capO == remO && avail >= remO - discAmt) { disc = discAmt; a = remO - disc; }
            else
            {
                a = Math.Min(avail, capO);
                if (paying && capO == remO && a == remN && a < remO && o.MaxPaymentTolerance > 0 && remO - a <= o.MaxPaymentTolerance) tol = remO - a;
            }
            aO = a;
        }
        else
        {
            // BC: O's remaining (or what is to be applied of it) in N's currency at the date; all of it if N covers it, else what N has.
            var capInN = Math.Abs(Exchange(capO, o.Currency, n.Currency, date));
            if (capInN <= avail) { a = capInN; aO = capO; }
            else { a = avail; aO = Math.Min(capO, Math.Abs(Exchange(a, n.Currency, o.Currency, date))); }
        }
        var x = disc + tol;
        if (a <= 0 && aO <= 0 && x == 0) return (0, 0);
        bool closeO = aO + x == remO, closeN = a == remN;

        // 2. Unrealized gains / losses from earlier adjustments, reversed in proportion (BC: Unrealized Gain / Loss × applied / remaining).
        var uO = UnrealizedOf(o); var uN = UnrealizedOf(n);
        var revO = uO == 0 ? 0 : closeO ? -uO : -Money.Round(uO * (aO + x) / remO);
        var revN = uN == 0 ? 0 : closeN ? -uN : -Money.Round(uN * a / remN);

        // 3. LCY: what each side is booked at (its original rate; all that is left when it closes); the discount / tolerance at N's rate.
        var extras = new List<(DtlType T, decimal F, decimal L)>();
        if (disc != 0) extras.Add((DtlType.PaymentDiscount, disc, -sO * Money.Round(disc * n.Rate)));
        if (tol != 0) extras.Add((DtlType.PaymentTolerance, tol, -sO * Money.Round(tol * n.Rate)));
        var extrasL = extras.Sum(e => e.L);
        var bookO = closeO ? o.RemainingLcy + revO : sO * Money.Round((aO + x) * o.Rate);
        var bookN = closeN ? n.RemainingLcy + revN : sN * Money.Round(a * n.Rate);
        // The application's LCY is N's (BC); the gain / loss lands on O. An LCY O leaves at its own amount; the gain / loss is N's.
        decimal appLcyO, realO = 0, realN = 0;
        if (o.Currency != "" || !cross) { appLcyO = bookN; realO = -bookO - appLcyO - extrasL; }
        else { appLcyO = -bookO - extrasL; realN = appLcyO - bookN; }

        // 4. Write the detailed entries (and the G/L for those that have an account on the other side).
        if (revO != 0) Unreal(d, o, n, revO, uO > 0, date, appNo);
        if (revN != 0) Unreal(d, n, o, revN, uN > 0, date, appNo);
        var discBefore = o.RemPmtDiscPossible;
        AddDtl(o, DtlType.Application, date, -sO * aO, appLcyO, docNo, dt, n.No, appNo).RemPmtDiscBefore = discBefore;
        AddDtl(n, DtlType.Application, date, sO * a, -appLcyO, docNo, dt, o.No, appNo);
        foreach (var (t, f, l) in extras)
        {
            var acc = t == DtlType.PaymentDiscount
                ? GroupAcc(o, -l, g => g.PmtDiscDebitAccId, g => g.PmtDiscCreditAccId, "付款折扣")
                : GroupAcc(o, -l, g => g.PmtTolDebitAccId, g => g.PmtTolCreditAccId, "付款容差");
            AddDtl(o, t, date, -sO * f, l, docNo, dt, n.No, appNo, acc);
            DtlGl(d, date, o, l, acc, $"{t.Text()} {o.DocNo}");
        }
        Realized(d, o, n, realO, date, appNo, dt, $"{n.DocNo}↔{o.DocNo}");
        Realized(d, n, o, realN, date, appNo, dt, $"{n.DocNo}↔{o.DocNo}");

        // 5. Unrealized VAT of either document is realized in proportion (BC: 未实现增值税 on partial payments).
        RealizeVatPart(d, o, aO + x, closeO, date, appNo);
        RealizeVatPart(d, n, a, closeN, date, appNo);

        // 6. Closed?
        CloseIfZero(o, n, date, aO + x);
        CloseIfZero(n, o, date, a);
        if (o.Remaining == 0 && o.RemPmtDiscPossible != 0) { Touch(o); o.RemPmtDiscPossible = 0; }
        return (a, aO + x);
    }

    /// 已实现收益 / 已实现损失 on an entry of the application (amount 0, LCY = the gain or loss), G/L to its currency's realized account.
    void Realized(GlDoc d, CvEntry e, CvEntry other, decimal lcy, DateTime date, int appNo, CvDocType dt, string what)
    {
        if (lcy == 0) return;
        var acc = GainAcc(e.Currency, true, lcy > 0);
        AddDtl(e, lcy > 0 ? DtlType.RealizedGain : DtlType.RealizedLoss, date, 0, lcy, d.No, dt, other.No, appNo, acc);
        DtlGl(d, date, e, lcy, acc, $"已实现汇兑{(lcy > 0 ? "收益" : "损失")} {what}");
    }

    void Unreal(GlDoc d, CvEntry e, CvEntry other, decimal lcy, bool wasGain, DateTime date, int appNo)
    {
        var acc = GainAcc(e.Currency, false, wasGain);
        AddDtl(e, wasGain ? DtlType.UnrealizedGain : DtlType.UnrealizedLoss, date, 0, lcy, d.No, other.DocType, other.No, appNo, acc);
        DtlGl(d, date, e, lcy, acc, $"冲回未实现汇兑{(wasGain ? "收益" : "损失")} {e.DocNo}");
    }

    void CloseIfZero(CvEntry e, CvEntry by, DateTime date, decimal amount)
    {
        if (e.Remaining != 0) return;
        Touch(e);
        e.Open = false; e.ClosedByNo = by.No; e.ClosedAt = date; e.ClosedByAmount = amount;
    }

    /// Unrealized VAT (收付款时实现) of the entry's document: realized in proportion to what was applied (all of what is left when it closes).
    void RealizeVatPart(GlDoc d, CvEntry e, decimal applied, bool closing, DateTime date, int appNo)
    {
        if (e.DocId == 0 || e.Amount == 0) return;
        var pending = VatEntries.Where(v => v.DocId == e.DocId && v.DocNo == e.DocNo && v.RemainingUnrealizedAmount != 0 && v.UnrealizedEntryNo == 0
            && M.Tax(v.VatSetupId)?.Unrealized == UnrealizedType.Payment).ToList();
        if (pending.Count == 0) return;
        CheckVatPeriod(date);
        var share = applied / Math.Abs(e.Amount);
        foreach (var u in pending)
        {
            decimal amt = closing ? u.RemainingUnrealizedAmount : Money.Round(u.UnrealizedAmount * share);
            decimal bas = closing ? u.RemainingUnrealizedBase : Money.Round(u.UnrealizedBase * share);
            if (Math.Abs(amt) > Math.Abs(u.RemainingUnrealizedAmount)) amt = u.RemainingUnrealizedAmount;
            if (Math.Abs(bas) > Math.Abs(u.RemainingUnrealizedBase)) bas = u.RemainingUnrealizedBase;
            if (amt == 0 && bas == 0) continue;
            var keep = d.ContactId; d.ContactId = e.ContactId;
            Gl(d, date, new Cell(u.RealAccountId, "实现增值税"), amt, $"实现增值税（分录 #{u.No} {u.DocNo}）");
            Gl(d, date, new Cell(u.AccountId, "未实现增值税"), -amt, $"转出未实现增值税（分录 #{u.No} {u.DocNo}）");
            d.ContactId = keep;
            Touch(u);
            u.RemainingUnrealizedAmount -= amt; u.RemainingUnrealizedBase -= bas;
            AddVatEntry(d, "收付款", new VatDraft(u.Type, M.Tax(u.VatSetupId)!, bas, u.RealNonDeductible ? 0 : amt, u.RealNonDeductible ? amt : 0,
                u.RealAccountId, u.RepIndex, u.Tags, TaxNo: u.TaxNo), date);
            var r = VatEntries[^1];
            r.UnrealizedEntryNo = u.No; r.ContactId = u.ContactId; r.VatRegNo = u.VatRegNo; r.CvApplicationNo = appNo;
        }
    }

    // ---------- 过账核销 / 撤销核销 ----------
    /// Post Application: apply posted entries to each other (no new document). Gains / losses and discounts post on the application date.
    public int PostApplication(ApplyReq r) => Atomic(() =>
    {
        var side = CvText.ParseSide(r.Side);
        var applying = Cv(side, r.EntryNo);
        var targets = r.Entries.Where(x => x.EntryNo != r.EntryNo).Select(x => new ApplyTarget(Cv(side, x.EntryNo), x.Amount)).ToList();
        if (targets.Count == 0) throw new ArgumentException("要选至少一条要核销的分录");
        var date = r.Date ?? targets.Select(t => t.Entry.Date).Append(applying.Date).Max();
        if (!InRange(date)) throw new ArgumentException($"核销日期 {date:yyyy-MM-dd} 不在允许过账期间");
        Open($"核销{side.Text()}分录 #{applying.No} {applying.DocNo}", side == CvSide.Customer ? "SALESAPPL" : "PURCHAPPL");
        var d = new GlDoc { Id = 0, No = applying.DocNo, Date = date, ContactId = applying.ContactId, Kind = GlKind.Journal };
        var app = NextApplicationNo();
        ApplySet(d, applying, targets, date, app);
        CloseRegister();
        return app;
    });

    /// The latest application an entry took part in (the one Unapply undoes).
    public int LatestApplication(CvEntry e) => DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied).Select(x => x.ApplicationNo).DefaultIfEmpty(0).Max();

    /// Unapply: append the opposite of every detailed entry of the application, reverse its G/L and realized VAT, reopen the entries.
    /// application: one given application of the entry (from a detailed entry), else its latest.
    public int Unapply(CvSide side, int entryNo, UnapplyReq? r, int? application = null) => Atomic(() =>
    {
        var e0 = Cv(side, entryNo);
        var app = application ?? LatestApplication(e0);
        if (app == 0) throw new ArgumentException($"{side.Text()}分类账分录 #{entryNo} 没有可撤销的核销");
        if (!DtlOf(e0).Any(x => x.ApplicationNo == app && x.Type == DtlType.Application && !x.Unapplied))
            throw new ArgumentException($"{side.Text()}分类账分录 #{entryNo} 没有未撤销的核销 #{app}");
        var dtl = DtlEntries.Where(x => x.Side == side && x.ApplicationNo == app && !x.Unapplied).ToList();
        var entries = dtl.Select(x => x.EntryNo).Distinct().Select(no => Cv(side, no)).ToList();
        var last = dtl.Max(x => x.No);
        foreach (var e in entries)
        {
            if (DtlOf(e).FirstOrDefault(x => x.ApplicationNo > app && x.Type == DtlType.Application && !x.Unapplied) is { } later)
                throw new ArgumentException($"分录 #{e.No} 之后又核销过（核销 #{later.ApplicationNo}），要先撤销后来的那次");
            if (DtlOf(e).Any(x => x.No > last && x.ApplicationNo == 0 && x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss))
                throw new ArgumentException($"分录 #{e.No} 在这次核销之后做过汇率调整，不能撤销这次核销");
            if (e.Reversed) throw new ArgumentException($"分录 #{e.No} 已冲销");
        }
        var date = r?.Date ?? dtl.Max(x => x.Date);
        if (date < dtl.Max(x => x.Date)) throw new ArgumentException("撤销日期不能早于核销日期");
        if (!InRange(date)) throw new ArgumentException($"撤销日期 {date:yyyy-MM-dd} 不在允许过账期间");
        Open($"撤销核销 #{app}（{side.Text()}）", side == CvSide.Customer ? "UNAPPSALES" : "UNAPPPURCH");
        var d = new GlDoc { Id = 0, No = dtl[0].DocNo, Date = date, ContactId = e0.ContactId, Kind = GlKind.Journal };
        foreach (var x in dtl.AsEnumerable().Reverse())
        {
            var e = entries.First(y => y.No == x.EntryNo);
            var back = AddDtl(e, x.Type, date, -x.Amount, -x.AmountLcy, d.No, x.DocType, x.AppliedEntryNo, app, x.OffsetAccountId);
            back.Unapplied = true; back.UnappliedByNo = back.No;
            Touch(x); x.Unapplied = true; x.UnappliedByNo = back.No;
            if (x.OffsetAccountId != 0) DtlGl(d, date, e, -x.AmountLcy, x.OffsetAccountId, $"撤销核销：{x.Type.Text()} {e.DocNo}");
            if (x.RemPmtDiscBefore is { } before) { Touch(e); e.RemPmtDiscPossible = before; }
        }
        foreach (var v in VatEntries.Where(v => v.CvApplicationNo == app && !v.Reversed).ToList())
        {
            if (v.Closed) throw new ArgumentException($"核销时实现的增值税分录 #{v.No} 已经结算，不能撤销核销");
            CheckVatPeriod(date);
            var u = VatEntries[v.UnrealizedEntryNo - 1];
            var amt = v.Amount + v.NonDeductible;
            Gl(d, date, new Cell(v.AccountId, "撤销实现增值税"), -amt, $"撤销实现增值税（分录 #{u.No}）");
            Gl(d, date, new Cell(u.AccountId, "未实现增值税"), amt, $"转回未实现增值税（分录 #{u.No}）");
            var rv = v.Copy();
            rv.No = VatEntries.Count + 1; rv.Base = -v.Base; rv.Amount = -v.Amount; rv.NonDeductible = -v.NonDeductible; rv.PostingDate = date; rv.VatDate = date;
            rv.TransactionNo = _txn; rv.RegisterNo = _reg!.No; rv.Reversed = true; rv.ReversalOfNo = v.No; rv.DocNo = d.No; rv.DocId = 0;
            VatEntries.Add(rv);
            Touch(v); v.Reversed = true; v.ReversedByNo = rv.No;
            Touch(u); u.RemainingUnrealizedAmount += amt; u.RemainingUnrealizedBase += v.Base;
        }
        foreach (var e in entries)
            if (e.Remaining != 0 && !e.Open) { Touch(e); e.Open = true; e.ClosedByNo = 0; e.ClosedAt = null; e.ClosedByAmount = 0; }
        CloseRegister();
        return app;
    });

    /// Close the open register; a register that appended no G/L entry is not kept (only detailed entries were written).
    void CloseRegister()
    {
        AcyResiduals();
        _reg!.To = Entries.Count;
        if (_reg.To >= _reg.From) Registers.Add(_reg);
    }

    // ---------- reversal of journal transactions ----------
    /// 冲销交易 of a payment or journal line with customer / vendor / bank entries: must be unapplied first; the reversing entries
    /// close the originals (BC).
    void CheckCvReversible(HashSet<int> txns)
    {
        foreach (var e in CvEntries.Where(e => txns.Contains(e.TransactionNo)))
            if (e.Reversed) throw new ArgumentException($"{e.Side.Text()}分类账分录 #{e.No} 已冲销");
            else if (DtlOf(e).Any(x => x.Type != DtlType.InitialEntry && !x.Unapplied && x.ApplicationNo != 0 || x.Type is DtlType.UnrealizedGain or DtlType.UnrealizedLoss && x.ApplicationNo == 0))
                throw new ArgumentException($"{e.Side.Text()}分类账分录 #{e.No}（{e.DocNo}）已核销或调整过汇率：先撤销核销（Unapply）再冲销");
        foreach (var b in BankEntries.Where(b => txns.Contains(b.TransactionNo)))
            // BC: Statement Status must be Open, also while the entry is only matched to a line of an unposted statement.
            if (b.StatementStatus == BankStmtStatus.Closed) throw new ArgumentException($"银行分类账分录 #{b.No} 已对账（对账单 {b.StatementNo}），不能冲销");
            else if (b.StatementStatus == BankStmtStatus.Applied) throw new ArgumentException($"银行分类账分录 #{b.No} 已匹配到对账单 {b.StatementNo} 的行：先删除匹配再冲销");
    }

    void ReverseCv(HashSet<int> txns, DateTime? onDate = null)
    {
        foreach (var e in CvEntries.Where(e => txns.Contains(e.TransactionNo) && !e.Reversed).ToList())
        {
            var r = new CvEntry
            {
                No = CvEntries.Count(x => x.Side == e.Side) + 1, Side = e.Side, ContactId = e.ContactId, Date = onDate ?? e.Date, DocType = e.DocType, DocNo = e.DocNo,
                DocId = e.DocId, Description = "冲销 " + e.Description, Currency = e.Currency, Rate = e.Rate, AdjustedRate = e.Rate, Amount = -e.Amount,
                AmountLcy = -e.AmountLcy, DueDate = e.DueDate, AccountId = e.AccountId, PostingGroup = e.PostingGroup, TransactionNo = _txn,
                RegisterNo = _reg!.No, Reversed = true, ReversalOfNo = e.No
            };
            CvEntries.Add(r);
            AddDtl(r, DtlType.InitialEntry, r.Date, r.Amount, r.AmountLcy, r.DocNo, r.DocType);
            var app = NextApplicationNo();
            var rem = e.Remaining; var remL = e.RemainingLcy;
            AddDtl(e, DtlType.Application, r.Date, -rem, -remL, r.DocNo, r.DocType, r.No, app);
            AddDtl(r, DtlType.Application, r.Date, rem, remL, r.DocNo, r.DocType, e.No, app);
            Touch(e); e.Reversed = true; e.RemPmtDiscPossible = 0;
            CloseIfZero(e, r, r.Date, rem); CloseIfZero(r, e, r.Date, rem);
        }
    }

    // ---------- reports ----------
    public record AgingItem(CvEntry Entry, decimal Remaining, decimal RemainingLcy, int DaysOverdue, int Bucket);
    public record AgingRow(Contact Contact, decimal[] Buckets, decimal Total, decimal TotalFcy, string Currency, List<AgingItem> Items);

    /// 账龄 (Aged Accounts Receivable / Payable) by due date, in LCY: bucket 0 = not due, then periods of `days` days overdue, last = older.
    public List<AgingRow> Aging(CvSide side, DateTime asOf, int days = 30, int periods = 3)
    {
        var rows = new List<AgingRow>();
        foreach (var g in CvEntries.Where(e => e.Side == side && e.Date <= asOf).GroupBy(e => e.ContactId))
        {
            var items = new List<AgingItem>();
            foreach (var e in g)
            {
                var rem = RemainingAt(e, asOf);
                if (rem == 0) continue;
                var over = (asOf - e.DueDate).Days;
                var bucket = over <= 0 ? 0 : Math.Min(periods + 1, (over - 1) / days + 1);
                items.Add(new AgingItem(e, rem, RemainingLcyAt(e, asOf), over, bucket));
            }
            if (items.Count == 0) continue;
            var b = new decimal[periods + 2];
            foreach (var i in items) b[i.Bucket] += i.RemainingLcy;
            var curs = items.Select(i => i.Entry.Currency).Distinct().ToList();
            rows.Add(new AgingRow(M.ContactById(g.Key)!, b, b.Sum(), curs.Count == 1 ? items.Sum(i => i.Remaining) : 0, curs.Count == 1 ? curs[0] : "*",
                items.OrderBy(i => i.Entry.DueDate).ToList()));
        }
        return rows.OrderBy(r => r.Contact.Name).ToList();
    }

    public record StatementLine(DateTime Date, string DocType, string DocNo, string Description, DateTime? Due, decimal Amount, decimal Balance);
    public record Statement(Contact Contact, string Currency, DateTime From, DateTime To, decimal Opening, List<StatementLine> Lines, decimal Closing,
        List<AgingItem> Overdue);

    /// 对账单 (Customer / Vendor Statement) in each currency the contact uses: opening balance, the period's movements (documents,
    /// discounts, tolerance), closing balance and what is overdue at the end.
    public List<Statement> Statements(CvSide side, int contactId, DateTime from, DateTime to)
    {
        var c = M.ContactById(contactId) ?? throw new ArgumentException("找不到往来方");
        var list = new List<Statement>();
        foreach (var g in CvEntries.Where(e => e.Side == side && e.ContactId == contactId).GroupBy(e => e.Currency).OrderBy(g => g.Key))
        {
            var dtl = g.SelectMany(DtlOf).ToList();
            var opening = dtl.Where(x => x.Date < from).Sum(x => x.Amount);
            var bal = opening;
            var lines = new List<StatementLine>();
            foreach (var x in dtl.Where(x => x.Date >= from && x.Date <= to && x.Amount != 0 && x.Type != DtlType.Application).OrderBy(x => x.Date).ThenBy(x => x.No))
            {
                bal += x.Amount;
                var e = g.First(y => y.No == x.EntryNo);
                var what = x.Type == DtlType.InitialEntry ? e.DocType.Text() : x.Type.Text() + (x.Unapplied ? "（撤销）" : "");
                lines.Add(new StatementLine(x.Date, what, x.Type == DtlType.InitialEntry ? e.DocNo : x.DocNo,
                    x.Type == DtlType.InitialEntry ? e.Description : $"{e.DocNo}", x.Type == DtlType.InitialEntry && e.DocType != CvDocType.Payment ? e.DueDate : null, x.Amount, bal));
            }
            var overdue = g.Select(e => (e, rem: RemainingAt(e, to))).Where(x => x.rem != 0 && x.e.DueDate < to && x.e.Date <= to)
                .Select(x => new AgingItem(x.e, x.rem, RemainingLcyAt(x.e, to), (to - x.e.DueDate).Days, 0)).ToList();
            if (lines.Count == 0 && opening == 0 && overdue.Count == 0) continue;
            list.Add(new Statement(c, g.Key, from, to, opening, lines, bal, overdue));
        }
        return list;
    }

    public record CvStats(decimal Balance, decimal BalanceDue, decimal InvoicedThisYear, decimal PaidThisYear, DateTime? LastPayment, decimal LastPaymentAmount,
        int OpenInvoices, int OverdueInvoices, decimal DiscountsThisYear);

    /// The FactBox figures of a customer / vendor card (LCY), as of a date.
    public CvStats Stats(CvSide side, int contactId, DateTime asOf)
    {
        var es = CvEntries.Where(e => e.Side == side && e.ContactId == contactId && !e.Reversed && e.ReversalOfNo == 0).ToList();
        var year = new DateTime(asOf.Year, 1, 1);
        var bal = CvEntries.Where(e => e.Side == side && e.ContactId == contactId).Sum(e => RemainingLcyAt(e, asOf));
        var due = es.Where(e => e.DueDate < asOf).Sum(e => RemainingLcyAt(e, asOf));
        var inv = es.Where(e => e.DocType is CvDocType.Invoice && e.Date >= year && e.Date <= asOf).Sum(e => e.AmountLcy);
        var pays = es.Where(e => e.DocType == CvDocType.Payment && e.Date <= asOf).ToList();
        var last = pays.MaxBy(e => e.Date);
        var disc = es.SelectMany(DtlOf).Where(x => x.Type == DtlType.PaymentDiscount && x.Date >= year && x.Date <= asOf).Sum(x => x.AmountLcy);
        return new CvStats(bal, due, inv, pays.Where(e => e.Date >= year).Sum(e => e.AmountLcy), last?.Date, last?.AmountLcy ?? 0,
            es.Count(e => e.DocType == CvDocType.Invoice && RemainingAt(e, asOf) != 0),
            es.Count(e => e.DocType == CvDocType.Invoice && RemainingAt(e, asOf) != 0 && e.DueDate < asOf), disc);
    }
}

public partial class GlBook
{
    /// 暂挂 (On Hold): a code of up to 3 characters (BC), blank = not on hold. Only an open entry can be put on hold.
    public void SetOnHold(CvEntry e, string? code)
    {
        var v = (code ?? "").Trim().ToUpperInvariant();
        if (v.Length > 3) throw new UiFieldException("onHold", "暂挂代码最多 3 个字符（BC：On Hold，例如 DSP）");
        if (v != "" && !e.Open) throw new UiFieldException("onHold", $"分录 #{e.No}（{e.DocNo}）已经结清，不用暂挂");
        e.OnHold = v;
    }
}
