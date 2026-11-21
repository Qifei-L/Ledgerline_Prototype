using System.Globalization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 银行 (Cash Management), BC style. Every G/L entry on a bank account's G/L account writes a bank account ledger entry (in the
// bank's currency); a foreign-currency bank can only be posted through bank lines that carry that currency.
// 银行账户对账 (Bank Account Reconciliation): statement lines imported, matched to open bank ledger entries (automatically by amount
// and date, or by hand), posted when every line is matched and the ending balance agrees; the matched entries are then closed.
// 付款对账日记账 (Payment Reconciliation Journal): imported lines are matched straight to open customer / vendor entries (by amount,
// document no., name) or to a G/L account; posting it posts the payments (applied) and closes them on the statement at once.

public enum BankStmtStatus { Open, Applied, Closed }
public enum BankRecType { BankRec, PaymentRec }

/// 银行账户分类账分录 (Bank Account Ledger Entry).
public class BankEntry
{
    public int No { get; set; }
    public string Bank { get; set; } = "";
    public DateTime Date { get; set; }
    public string DocType { get; set; } = "";
    public string DocNo { get; set; } = "";
    public int DocId { get; set; }
    public string Description { get; set; } = "";
    public string Currency { get; set; } = "";
    /// 金额 (bank currency) / 金额（本位币）. An exchange rate adjustment writes 0 / the LCY difference.
    public decimal Amount { get; set; }
    public decimal AmountLcy { get; set; }
    public bool Open { get; set; } = true;
    /// 对账单状态 / 对账单号 / 对账单行号 (Statement Status, Statement No., Statement Line No.).
    public BankStmtStatus StatementStatus { get; set; }
    public string StatementNo { get; set; } = "";
    public int StatementLineNo { get; set; }
    public int ContactId { get; set; }
    public int TransactionNo { get; set; }
    public int RegisterNo { get; set; }
    public bool Reversed { get; set; }
    public int ReversalOfNo { get; set; }
}

/// 银行账户对账 (Bank Acc. Reconciliation) or 付款对账日记账 (Payment Reconciliation Journal); posted = 银行账户对账单.
public class BankRec
{
    public BankRecType Type { get; set; }
    public string Bank { get; set; } = "";
    public string StatementNo { get; set; } = "";
    public DateTime StatementDate { get; set; }
    public decimal BalanceLastStatement { get; set; }
    public decimal EndingBalance { get; set; }
    public List<BankRecLine> Lines { get; set; } = new();
    public bool Posted { get; set; }
    public int RegisterNo { get; set; }
}

public class BankRecLine
{
    public int LineNo { get; set; }
    public DateTime Date { get; set; }
    public string Description { get; set; } = "";
    /// 对账单金额 (bank currency, + = money in).
    public decimal Amount { get; set; }
    /// 交易文本 / 相关方名称 / 参考号 from the bank file.
    public string Reference { get; set; } = "";
    public string Name { get; set; } = "";
    /// Bank rec: the bank ledger entries it is matched to.
    public List<int> BankEntryNos { get; set; } = new();
    /// Payment rec: 账户类型 / 账户号 and the customer / vendor entries it applies to; 匹配置信度 and the rule that matched.
    public string AccountType { get; set; } = "";
    public string AccountNo { get; set; } = "";
    public List<int> AppliesTo { get; set; } = new();
    public string Confidence { get; set; } = "";
    public string MatchRule { get; set; } = "";
}

public record BankGroupReq(string Code, string Account);
public record BankReq(string? Name = null, string? BankAccountNo = null, string? CurrencyCode = null, string? PostingGroup = null);
public record BankRecReq(string Bank, string? StatementNo = null, DateTime? StatementDate = null, decimal? EndingBalance = null, string? Type = null);
public record StmtLineReq(DateTime Date, string? Description, decimal Amount, string? Reference = null, string? Name = null);
public record MatchReq(int DateTolerance = 0);
public record ManualMatchReq(List<int>? BankEntries = null, string? AccountType = null, string? AccountNo = null, List<int>? AppliesTo = null);

public partial class GlBook
{
    public List<BankEntry> BankEntries { get; } = new();
    public List<BankRec> BankRecs { get; } = new();

    public BankAccount Bank(string? code) =>
        (code == null ? M.BankAccounts.FirstOrDefault() : M.BankAccounts.FirstOrDefault(b => b.Code == code))
        ?? throw new ArgumentException($"找不到银行账户：{code}");

    BankAccount? BankOfAccount(int accId) => M.BankAccounts.FirstOrDefault(b => b.AccountId == accId);

    /// The next G/L entry on this bank's account writes its bank ledger entry with this amount in the bank's currency.
    (string Bank, decimal Amount, string DocType)? _bankCtx;

    /// Called by Gl() after appending an entry: a bank account's G/L account gets its bank ledger entry.
    void BankFromGl(GlEntry g, GlDoc d, decimal dmc)
    {
        BankAccount? b;
        decimal amount;
        string docType = "";
        if (_bankCtx is { } ctx && Bank(ctx.Bank).AccountId == g.AccountId) { b = Bank(ctx.Bank); amount = ctx.Amount; docType = ctx.DocType; _bankCtx = null; }
        else
        {
            b = BankOfAccount(g.AccountId);
            if (b == null) return;
            if (b.Currency != "") throw new ArgumentException($"银行账户 {b.Code} 是 {b.Currency} 户：只能用银行账户行（带币种）过账，不能直接记总账科目 {M.Code(b.AccountId)}");
            amount = dmc;
        }
        BankEntries.Add(new BankEntry
        {
            No = BankEntries.Count + 1, Bank = b.Code, Date = g.Date, DocType = docType, DocNo = d.No, DocId = d.Id, Description = g.Memo,
            Currency = b.Currency, Amount = amount, AmountLcy = dmc, ContactId = g.ContactId, TransactionNo = g.TransactionNo, RegisterNo = g.RegisterNo,
            // An exchange rate adjustment moves only the LCY value: nothing for the bank statement to match (BC: closed at once).
            Open = amount != 0
        });
    }

    /// A G/L line on a bank account with its amount in the bank's currency.
    void BankGl(GlDoc d, DateTime date, BankAccount b, decimal amount, decimal lcy, string memo, string docType = "")
    {
        _bankCtx = (b.Code, amount, docType);
        if (lcy == 0 && amount == 0) { _bankCtx = null; return; }
        if (lcy == 0)
        {
            BankEntries.Add(new BankEntry
            {
                No = BankEntries.Count + 1, Bank = b.Code, Date = date, DocType = docType, DocNo = d.No, DocId = d.Id, Description = memo,
                Currency = b.Currency, Amount = amount, AmountLcy = 0, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
            });
            _bankCtx = null;
            return;
        }
        Gl(d, date, new Cell(b.AccountId, $"银行账户 {b.Code}（过账组 {b.PostingGroup}）"), lcy, memo);
        _bankCtx = null;
    }

    void ReverseBank(HashSet<int> txns)
    {
        foreach (var e in BankEntries.Where(b => txns.Contains(b.TransactionNo) && !b.Reversed).ToList())
        {
            BankEntries.Add(new BankEntry
            {
                No = BankEntries.Count + 1, Bank = e.Bank, Date = e.Date, DocType = e.DocType, DocNo = e.DocNo, DocId = e.DocId, Description = "冲销 " + e.Description,
                Currency = e.Currency, Amount = -e.Amount, AmountLcy = -e.AmountLcy, Open = false, ContactId = e.ContactId, TransactionNo = _txn,
                RegisterNo = _reg?.No ?? 0, Reversed = true, ReversalOfNo = e.No
            });
            Touch(e); e.Reversed = true; e.Open = false;
        }
    }

    public decimal BankBalance(string bank, DateTime? asOf = null) => BankEntries.Where(e => e.Bank == bank && (asOf == null || e.Date <= asOf)).Sum(e => e.Amount);
    public decimal BankBalanceLcy(string bank, DateTime? asOf = null) => BankEntries.Where(e => e.Bank == bank && (asOf == null || e.Date <= asOf)).Sum(e => e.AmountLcy);

    // ---------- reconciliation ----------
    public BankRec Rec(string bank, string no, BankRecType? type = null) =>
        BankRecs.FirstOrDefault(r => r.Bank == bank && r.StatementNo == no && (type == null || r.Type == type))
        ?? throw new ArgumentException($"没有对账单：{bank} {no}");

    /// New bank reconciliation / payment reconciliation journal for the bank's next statement.
    public BankRec NewRec(BankRecReq r) => Atomic(() =>
    {
        var b = Bank(r.Bank);
        var type = r.Type is "payment" or "付款对账" ? BankRecType.PaymentRec : BankRecType.BankRec;
        if (BankRecs.Any(x => x.Bank == b.Code && !x.Posted)) throw new ArgumentException($"银行账户 {b.Code} 已经有一张没过账的对账单");
        var no = r.StatementNo ?? (int.TryParse(b.LastStatementNo, out var n) ? (n + 1).ToString() : (BankRecs.Count(x => x.Bank == b.Code) + 1).ToString());
        if (BankRecs.Any(x => x.Bank == b.Code && x.StatementNo == no)) throw new ArgumentException($"对账单号 {no} 已经用过");
        var rec = new BankRec
        {
            Type = type, Bank = b.Code, StatementNo = no, StatementDate = r.StatementDate ?? DateTime.Today, BalanceLastStatement = b.BalanceLastStatement,
            EndingBalance = r.EndingBalance ?? 0
        };
        BankRecs.Add(rec);
        return rec;
    });

    static List<StmtLineReq> ParseCsv(string body)
    {
        var rows = body.Split('\n').Select(x => x.Trim('\r', ' ')).Where(x => x != "").ToList();
        if (rows.Count == 0) return [];
        var head = rows[0].Split(',').Select(x => x.Trim().ToLowerInvariant()).ToList();
        int Col(string n) => head.IndexOf(n);
        if (Col("date") < 0 || Col("amount") < 0) throw new ArgumentException("CSV 第一行要有列名：date,description,amount[,reference][,name]");
        return rows.Skip(1).Select(r =>
        {
            var c = r.Split(',');
            string At(string n) => Col(n) is >= 0 and var i && i < c.Length ? c[i].Trim() : "";
            return new StmtLineReq(DateTime.ParseExact(At("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture), At("description"),
                decimal.Parse(At("amount"), CultureInfo.InvariantCulture), At("reference"), At("name"));
        }).ToList();
    }

    /// 匹配银行分录 (Match Automatically): each unmatched line to one open, unmatched bank entry with the same amount whose date is
    /// within the tolerance (the closest date first; a document no. in the line text breaks ties).
    public int MatchBankRec(string bank, string no, MatchReq r) => Atomic(() =>
    {
        var rec = Rec(bank, no, BankRecType.BankRec);
        if (rec.Posted) throw new ArgumentException("对账单已过账");
        var taken = rec.Lines.SelectMany(l => l.BankEntryNos).ToHashSet();
        var n = 0;
        foreach (var l in rec.Lines.Where(l => l.BankEntryNos.Count == 0))
        {
            var cand = BankEntries.Where(e => e.Bank == bank && e.Open && !e.Reversed && e.StatementStatus == BankStmtStatus.Open && !taken.Contains(e.No)
                    && e.Amount == l.Amount && Math.Abs((e.Date - l.Date).Days) <= r.DateTolerance)
                .OrderByDescending(e => e.DocNo != "" && (l.Description + l.Reference).Contains(e.DocNo))
                .ThenBy(e => Math.Abs((e.Date - l.Date).Days)).ThenBy(e => e.No).FirstOrDefault();
            if (cand == null) continue;
            Touch(l); l.BankEntryNos = [cand.No];
            Touch(cand); cand.StatementStatus = BankStmtStatus.Applied; cand.StatementNo = rec.StatementNo; cand.StatementLineNo = l.LineNo;
            taken.Add(cand.No);
            n++;
        }
        return n;
    });

    /// Match one line by hand (bank rec: bank entries; payment rec: account type / no. and the entries it applies to). Empty = unmatch.
    public BankRecLine MatchLine(string bank, string no, int lineNo, ManualMatchReq r) => Atomic(() =>
    {
        var rec = Rec(bank, no);
        if (rec.Posted) throw new ArgumentException("对账单已过账");
        var l = rec.Lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new ArgumentException($"对账单没有行 {lineNo}");
        Touch(l);
        if (rec.Type == BankRecType.BankRec)
        {
            foreach (var old in l.BankEntryNos.Select(x => BankEntries[x - 1])) { Touch(old); old.StatementStatus = BankStmtStatus.Open; old.StatementNo = ""; old.StatementLineNo = 0; }
            var list = new List<int>();
            foreach (var x in r.BankEntries ?? [])
            {
                var e = BankEntries.ElementAtOrDefault(x - 1) ?? throw new ArgumentException($"没有银行分类账分录 #{x}");
                if (e.Bank != bank || !e.Open || e.Reversed) throw new ArgumentException($"银行分类账分录 #{x} 不是 {bank} 的未对账分录");
                if (e.StatementStatus != BankStmtStatus.Open) throw new ArgumentException($"银行分类账分录 #{x} 已经匹配到对账单 {e.StatementNo}");
                Touch(e); e.StatementStatus = BankStmtStatus.Applied; e.StatementNo = rec.StatementNo; e.StatementLineNo = l.LineNo;
                list.Add(x);
            }
            l.BankEntryNos = list;
        }
        else
        {
            l.AccountType = r.AccountType ?? ""; l.AccountNo = r.AccountNo ?? ""; l.AppliesTo = r.AppliesTo ?? [];
            l.Confidence = l.AccountNo == "" ? "" : "手动"; l.MatchRule = l.AccountNo == "" ? "" : "手动指定";
            if (l.AccountNo != "") CheckRecLine(rec, l);
        }
        return l;
    });

    /// What a line still differs by: statement amount − what it is matched to.
    public decimal LineDifference(BankRec rec, BankRecLine l) => rec.Type == BankRecType.BankRec
        ? l.Amount - l.BankEntryNos.Sum(x => BankEntries[x - 1].Amount)
        : l.AccountNo == "" ? l.Amount : 0;

    /// A line nothing was entered on (BC: an empty journal line is skipped): not checked, dropped when the statement is posted.
    public static bool BlankLine(BankRecLine l) =>
        l.Amount == 0 && l.Description == "" && l.Reference == "" && l.Name == "" && l.AccountNo == "" && l.BankEntryNos.Count == 0;

    /// Why the statement can't be posted, short (the 过账检查 FactBox shows it); lines are named by their position on the page.
    /// `reconcile` = false (付款对账日记账「仅过账付款」): the ending balance is not checked.
    public List<string> RecErrors(BankRec rec, bool reconcile = true)
    {
        var errs = new List<string>();
        var lines = rec.Lines.Select((l, i) => (l, n: i + 1)).Where(x => !BlankLine(x.l)).ToList();
        if (lines.Count == 0) return ["对账单没有行"];
        var total = lines.Sum(x => x.l.Amount);
        if (reconcile && rec.BalanceLastStatement + total != rec.EndingBalance)
            errs.Add($"期末余额差 {rec.EndingBalance - rec.BalanceLastStatement - total:N2}：对账单期末余额 {rec.EndingBalance:N2} ≠ 合计余额 {rec.BalanceLastStatement + total:N2}");
        if (rec.Type == BankRecType.BankRec)
        {
            var bad = lines.Where(x => LineDifference(rec, x.l) != 0).ToList();
            if (bad.Count > 0) errs.Add($"第 {string.Join("、", bad.Select(x => x.n))} 行有差额（合计 {bad.Sum(x => LineDifference(rec, x.l)):N2}）");
        }
        else if (lines.Where(x => x.l.AccountNo == "").ToList() is { Count: > 0 } open)
            errs.Add($"第 {string.Join("、", open.Select(x => x.n))} 行还没指定账户（客户 / 供应商 / 总账科目）");
        return errs;
    }

    void DropBlankLines(BankRec rec)
    {
        if (!rec.Lines.Any(BlankLine)) return;
        Touch(rec);
        rec.Lines = rec.Lines.Where(l => !BlankLine(l)).ToList();
    }

    /// Post the reconciliation: the matched bank entries are closed on this statement; the bank's last statement moves on.
    /// A payment reconciliation journal first posts each line as a payment (applied to its entries) or a G/L posting.
    public BankRec PostRec(string bank, string no) => Atomic(() =>
    {
        var rec = Rec(bank, no);
        if (rec.Posted) throw new ArgumentException("对账单已过账");
        if (RecErrors(rec) is { Count: > 0 } errs) throw new ArgumentException(string.Join("；", errs));
        DropBlankLines(rec);
        var b = Bank(bank);
        if (rec.Type == BankRecType.PaymentRec) PostPaymentRec(rec, b);
        foreach (var l in rec.Lines)
            foreach (var e in l.BankEntryNos.Select(x => BankEntries[x - 1]))
            {
                Touch(e); e.Open = false; e.StatementStatus = BankStmtStatus.Closed; e.StatementNo = rec.StatementNo; e.StatementLineNo = l.LineNo;
            }
        Touch(b); b.LastStatementNo = rec.StatementNo; b.BalanceLastStatement = rec.EndingBalance;
        Touch(rec); rec.Posted = true;
        return rec;
    });

    /// 仅过账付款 (Post Payments Only): each line is posted as its payment / G/L posting, nothing is reconciled (no ending balance
    /// check; the bank entries stay open for a later bank reconciliation, the bank's last statement doesn't move); the journal is
    /// then deleted, as BC does.
    public int PostPaymentsOnly(string bank, string no) => Atomic(() =>
    {
        var rec = Rec(bank, no, BankRecType.PaymentRec);
        if (rec.Posted) throw new ArgumentException("对账单已过账");
        if (RecErrors(rec, reconcile: false) is { Count: > 0 } errs) throw new ArgumentException(string.Join("；", errs));
        DropBlankLines(rec);
        PostPaymentRec(rec, Bank(bank));
        var at = BankRecs.IndexOf(rec);
        BankRecs.RemoveAt(at);
        OnUndo(() => BankRecs.Insert(at, rec));
        return rec.Lines.Count(l => l.AccountType != "bank-entry");
    });

    /// 冲销交易 (Reverse Transaction) from a bank account ledger entry: its whole transaction, on the original dates. BC refuses an
    /// entry posted from a document, and one already on a bank statement (matched or reconciled: remove the match first).
    public GlRegister ReverseBankEntry(int entryNo)
    {
        var e = BankEntries.ElementAtOrDefault(entryNo - 1) ?? throw new ArgumentException($"没有银行账户分类账分录 #{entryNo}");
        if (e.Reversed) throw new ArgumentException($"银行账户分类账分录 #{e.No} 已冲销");
        if (e.ReversalOfNo != 0) throw new ArgumentException($"银行账户分类账分录 #{e.No} 本身是冲销分录，不能再冲");
        var doc = e.DocId == 0 ? null : Doc(e.DocId);
        if (doc == null || doc.Kind != GlKind.Journal)
            throw new ArgumentException($"银行账户分类账分录 #{e.No}（{e.DocNo}）是从{(doc == null ? "单据" : doc.Kind.Text())}过账的，不能冲销交易：单据请用更正或贷项通知单");
        var es = Entries.Where(x => x.TransactionNo == e.TransactionNo).ToList();
        return ReverseEntries(es, $"冲销交易 #{e.TransactionNo}（银行分录 #{e.No} {e.DocNo}）", CorrectionDefault, null);
    }

    // ---------- payment reconciliation journal ----------
    /// 自动核销 (Apply Automatically): a line with money in looks at open customer entries, money out at open vendor entries.
    /// Rules, best first: document no. in the text and amount equal (高); name in the text and amount equal (高); amount equal to
    /// one open entry of the whole side, only one such entry (中); name only, several entries adding up (中); amount equal to an open
    /// bank entry already posted (高, 银行分录). Lines it can't place stay for manual matching.
    public int MatchPaymentRec(string bank, string no) => Atomic(() =>
    {
        var rec = Rec(bank, no, BankRecType.PaymentRec);
        if (rec.Posted) throw new ArgumentException("对账单已过账");
        var b = Bank(bank);
        var used = rec.Lines.SelectMany(l => l.AppliesTo).ToHashSet();
        var n = 0;
        foreach (var l in rec.Lines.Where(l => l.AccountNo == "").ToList())
        {
            var text = $"{l.Description} {l.Reference} {l.Name}";
            var side = l.Amount > 0 ? CvSide.Customer : CvSide.Vendor;
            var open = CvEntries.Where(e => e.Side == side && e.Open && e.Currency == b.Currency && !used.Contains(e.No)
                && Math.Sign(e.Remaining) == (side == CvSide.Customer ? 1 : -1)).ToList();
            decimal Due(CvEntry e) => Math.Abs(e.Remaining) - (e.PmtDiscDate is { } dd && l.Date <= dd ? Math.Abs(e.RemPmtDiscPossible) : 0);
            var amt = Math.Abs(l.Amount);
            (CvEntry[] Es, string Conf, string Rule)? hit = null;
            if (open.FirstOrDefault(e => e.DocNo != "" && text.Contains(e.DocNo) && (Due(e) == amt || Math.Abs(e.Remaining) == amt)) is { } byDoc)
                hit = ([byDoc], "高", "单据号 + 金额");
            else if (open.Where(e => NameIn(e.ContactId, text) && (Due(e) == amt || Math.Abs(e.Remaining) == amt)).ToList() is { Count: 1 } byName)
                hit = (byName.ToArray(), "高", "名称 + 金额");
            else if (open.Where(e => Due(e) == amt || Math.Abs(e.Remaining) == amt).ToList() is { Count: 1 } byAmt)
                hit = (byAmt.ToArray(), "中", "金额（唯一一笔）");
            else if (open.Where(e => NameIn(e.ContactId, text)).OrderBy(e => e.DueDate).ToList() is { Count: > 1 } many && many.Sum(Due) == amt)
                hit = (many.ToArray(), "中", "名称 + 多笔合计");
            if (hit is { } h)
            {
                var c = M.ContactById(h.Es[0].ContactId)!;
                Touch(l);
                l.AccountType = side == CvSide.Customer ? "customer" : "vendor"; l.AccountNo = c.Name; l.AppliesTo = h.Es.Select(e => e.No).ToList();
                l.Confidence = h.Conf; l.MatchRule = h.Rule;
                foreach (var e in h.Es) used.Add(e.No);
                n++;
                continue;
            }
            if (BankEntries.FirstOrDefault(e => e.Bank == bank && e.Open && !e.Reversed && e.StatementStatus == BankStmtStatus.Open && e.Amount == l.Amount
                    && Math.Abs((e.Date - l.Date).Days) <= 3 && rec.Lines.All(x => !x.BankEntryNos.Contains(e.No))) is { } be)
            {
                Touch(l); l.AccountType = "bank-entry"; l.AccountNo = be.No.ToString(); l.BankEntryNos = [be.No]; l.Confidence = "高"; l.MatchRule = "已过账的银行分录";
                n++;
            }
        }
        return n;
    });

    bool NameIn(int contactId, string text)
    {
        var name = M.ContactById(contactId)?.Name ?? "";
        if (name == "") return false;
        if (text.Contains(name, StringComparison.OrdinalIgnoreCase)) return true;
        var first = name.Split(' ', '（', '(')[0];
        return first.Length >= 4 && text.Contains(first, StringComparison.OrdinalIgnoreCase);
    }

    void CheckRecLine(BankRec rec, BankRecLine l)
    {
        switch (l.AccountType)
        {
            case "customer" or "vendor":
                var side = l.AccountType == "customer" ? CvSide.Customer : CvSide.Vendor;
                var c = M.Contacts.FirstOrDefault(x => x.Name == l.AccountNo) ?? throw new ArgumentException($"找不到{side.Text()}：{l.AccountNo}");
                foreach (var no in l.AppliesTo)
                {
                    var e = Cv(side, no);
                    if (e.ContactId != c.Id || !e.Open) throw new ArgumentException($"{side.Text()}分录 #{no} 不是 {c.Name} 的未结清分录");
                }
                break;
            case "gl": M.AccByCode(l.AccountNo); break;
            case "bank-entry": break;
            default: throw new ArgumentException($"账户类型看不懂：{l.AccountType}（customer / vendor / gl）");
        }
    }

    /// Post each line of a payment reconciliation journal; the bank entries it writes are matched to the line.
    void PostPaymentRec(BankRec rec, BankAccount b)
    {
        foreach (var l in rec.Lines)
        {
            if (l.AccountType == "bank-entry") continue;
            CheckRecLine(rec, l);
            var d = NewDoc(GlKind.Journal, l.Date);
            // Bank-statement no.-line position; a journal posted with 仅过账付款 leaves its statement no. free for the next one, so
            // a number already used gets a suffix (document nos. stay unique).
            var docNo = $"{rec.Bank}-{rec.StatementNo}-{rec.Lines.IndexOf(l) + 1}";
            for (var k = 2; Doc(docNo) != null; k++) docNo = $"{rec.Bank}-{rec.StatementNo}-{rec.Lines.IndexOf(l) + 1}-{k}";
            d.No = docNo;
            d.Origin = $"付款对账日记账 {rec.Bank} {rec.StatementNo}";
            d.Currency = b.Currency;
            d.Rate = RateAt(b.Currency, l.Date);
            var lcy = ToLcy(l.Amount, d.Rate);
            var before = BankEntries.Count;
            if (l.AccountType == "gl")
            {
                var acc = M.AccByCode(l.AccountNo);
                d.Lines.Add(new GlLine { AccountId = b.AccountId, Debit = lcy > 0 ? lcy : 0, Credit = lcy < 0 ? -lcy : 0, Memo = l.Description, BankCode = b.Code, BankAmount = l.Amount, AccType = JnlAccType.Bank, AccNo = b.Code });
                d.Lines.Add(new GlLine { AccountId = acc, Debit = lcy < 0 ? -lcy : 0, Credit = lcy > 0 ? lcy : 0, Memo = l.Description, AccType = JnlAccType.GL, AccNo = l.AccountNo });
            }
            else
            {
                var side = l.AccountType == "customer" ? CvSide.Customer : CvSide.Vendor;
                var c = M.Contacts.First(x => x.Name == l.AccountNo);
                var control = side == CvSide.Customer ? M.Receivables(c) : M.Payables(c);
                d.ContactId = c.Id;
                d.Lines.Add(new GlLine { AccountId = b.AccountId, Debit = lcy > 0 ? lcy : 0, Credit = lcy < 0 ? -lcy : 0, Memo = l.Description, BankCode = b.Code, BankAmount = l.Amount, AccType = JnlAccType.Bank, AccNo = b.Code });
                d.Lines.Add(new GlLine { AccountId = control.Id, Debit = lcy < 0 ? -lcy : 0, Credit = lcy > 0 ? lcy : 0, Memo = l.Description,
                    AccType = side == CvSide.Customer ? JnlAccType.Customer : JnlAccType.Vendor, AccNo = c.Name });
                var targets = l.AppliesTo.Select(no => new ApplyTarget(Cv(side, no))).ToList();
                _hook = doc =>
                {
                    var n = NewCv(side, doc, c, l.Amount > 0 == (side == CvSide.Customer) ? CvDocType.Payment : CvDocType.Refund, -l.Amount, -lcy, control, l.Description);
                    if (targets.Count > 0) ApplySet(doc, n, targets, l.Date, NextApplicationNo());
                };
            }
            if (Post(d) is { } err) throw new ArgumentException($"行 {l.LineNo}：{err}");
            Touch(l);
            l.BankEntryNos = BankEntries.Skip(before).Where(e => e.Bank == b.Code).Select(e => e.No).ToList();
        }
    }
}
