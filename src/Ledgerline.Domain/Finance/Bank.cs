using System.Globalization;
using System.Text.Json;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// 银行 (Cash Management). Every G/L entry on a bank account's G/L account writes a bank account ledger entry (in the
// bank's currency); a foreign-currency bank can only be posted through bank lines that carry that currency.
// 银行账户对账 (Bank Account Reconciliation): statement lines imported, matched to open bank ledger entries (automatically by amount
// and date, or by hand), posted when every line is matched and the ending balance agrees; the matched entries are then closed.
// 付款对账 (Payment Reconciliation): imported lines are matched straight to open customer / vendor entries (by amount,
// document no., name) or to a G/L account; posting it posts the payments (applied) and closes them on the statement at once.

/// 银行账户卡片 (Bank Account): immutable system Id primary key + user-editable Code.
public class BankAccount : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string BankAccountNo { get; set; } = "";
    /// 币种: blank = LCY.
    public int? CurrencyId { get; set; }
    public string Currency { get; set; } = "";
    /// 银行账户过账组 (Bank Acc. Posting Group) and the G/L account it resolves to.
    public int PostingGroupId { get; set; }
    public string PostingGroup { get; set; } = "";
    public int AccountId { get; set; }
    /// 上次对账单号 / 上次对账单余额 (Last Statement No., Balance Last Statement).
    public string LastStatementNo { get; set; } = "";
    public decimal BalanceLastStatement { get; set; }
}

public enum BankStmtStatus { Open, Applied, Closed }
public enum BankRecType { BankRec, PaymentRec }

/// 银行账户分类账分录 (Bank Account Ledger Entry). Foreign key is BankAccountId (immutable Id); Bank is display code.
public class BankEntry
{
    public int No { get; set; }
    public int BankAccountId { get; set; }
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

/// 银行账户对账 (Bank Acc. Reconciliation) or 付款对账 (Payment Reconciliation); posted = 银行账户对账单.
public class BankRec
{
    public BankRecType Type { get; set; }
    public int BankAccountId { get; set; }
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
    public Ledgerline.Domain.Tables.IBankEntryTable BankEntries { get; private set; } = new Ledgerline.Domain.Tables.MemBankEntryTable();
    public Tables.IBankRecTable BankRecs { get; private set; } = new Tables.MemBankRecTable();

    public BankAccount BankById(int id) => M.BankById(id) ?? throw new ArgumentException(L.T("Bank account #{0} not found", id));

    public BankAccount Bank(string? code) =>
        (code == null ? M.BankAccounts.FirstOrDefault()
            : M.BankAccounts.FirstOrDefault(b => b.Code == code)
              ?? (int.TryParse(code, out var id) ? M.BankAccounts.FirstOrDefault(b => b.Id == id) : null))
        ?? throw new ArgumentException(L.T("Bank account not found: {0}", code));

    BankAccount? BankOfAccount(int accId) => M.BankAccounts.FirstOrDefault(b => b.AccountId == accId);

    /// Display code of a bank ledger entry (reads live Code via BankAccountId so renaming Code is reflected everywhere).
    public string BankCodeOf(BankEntry e) => e.BankAccountId != 0 ? (M.BankById(e.BankAccountId)?.Code ?? e.Bank) : e.Bank;
    public string BankCodeOf(BankRec r) => r.BankAccountId != 0 ? (M.BankById(r.BankAccountId)?.Code ?? r.Bank) : r.Bank;

    /// The next G/L entry on this bank's account writes its bank ledger entry with this amount in the bank's currency.
    (int BankId, decimal Amount, string DocType)? _bankCtx;

    /// Called by Gl() after appending an entry: a bank account's G/L account gets its bank ledger entry.
    void BankFromGl(GlEntry g, GlDoc d, decimal dmc)
    {
        BankAccount? b;
        decimal amount;
        string docType = "";
        if (_bankCtx is { } ctx && BankById(ctx.BankId).AccountId == g.AccountId) { b = BankById(ctx.BankId); amount = ctx.Amount; docType = ctx.DocType; _bankCtx = null; }
        else
        {
            b = BankOfAccount(g.AccountId);
            if (b == null) return;
            if (b.Currency != "") throw new ArgumentException(L.T("Bank account {0} is a {1} account: post only through bank account lines (with currency), not directly to G/L account {2}", b.Code, b.Currency, M.Code(b.AccountId)));
            amount = dmc;
        }
        BankEntries.Add(new BankEntry
        {
            No = BankEntries.NextNo, BankAccountId = b.Id, Bank = b.Code, Date = g.Date, DocType = docType, DocNo = d.No, DocId = d.Id, Description = g.Memo,
            Currency = b.Currency, Amount = amount, AmountLcy = dmc, ContactId = g.ContactId, TransactionNo = g.TransactionNo, RegisterNo = g.RegisterNo,
            // An exchange rate adjustment moves only the LCY value: nothing for the bank statement to match (closed at once).
            Open = amount != 0
        });
    }

    /// A G/L line on a bank account with its amount in the bank's currency.
    void BankGl(GlDoc d, DateTime date, BankAccount b, decimal amount, decimal lcy, string memo, string docType = "")
    {
        _bankCtx = (b.Id, amount, docType);
        if (lcy == 0 && amount == 0) { _bankCtx = null; _parExact = null; return; }
        if (lcy == 0)
        {
            BankEntries.Add(new BankEntry
            {
                No = BankEntries.NextNo, BankAccountId = b.Id, Bank = b.Code, Date = date, DocType = docType, DocNo = d.No, DocId = d.Id, Description = memo,
                Currency = b.Currency, Amount = amount, AmountLcy = 0, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0
            });
            _bankCtx = null;
            return;
        }
        Gl(d, date, new Cell(b.AccountId, L.T("Bank account {0} (posting group {1})", b.Code, b.PostingGroup)), lcy, memo);
        _bankCtx = null;
    }

    void ReverseBank(HashSet<int> txns)
    {
        foreach (var e in BankEntries.OfTransactions(txns).Where(b => !b.Reversed).ToList())
        {
            BankEntries.Add(new BankEntry
            {
                No = BankEntries.NextNo, BankAccountId = e.BankAccountId, Bank = BankCodeOf(e), Date = e.Date, DocType = e.DocType, DocNo = e.DocNo, DocId = e.DocId,
                Description = L.T("Reverse {0}", e.Description), Currency = e.Currency, Amount = -e.Amount, AmountLcy = -e.AmountLcy, Open = false,
                ContactId = e.ContactId, TransactionNo = _txn, RegisterNo = _reg?.No ?? 0, Reversed = true, ReversalOfNo = e.No
            });
            Touch(e); e.Reversed = true; e.Open = false;
        }
    }

    public decimal BankBalance(int bankAccountId, DateTime? asOf = null) =>
        BankEntries.OfAccount(bankAccountId).Where(e => (asOf == null || e.Date <= asOf)).Sum(e => e.Amount);
    public decimal BankBalanceLcy(int bankAccountId, DateTime? asOf = null) =>
        BankEntries.OfAccount(bankAccountId).Where(e => (asOf == null || e.Date <= asOf)).Sum(e => e.AmountLcy);

    public decimal BankBalance(string bank, DateTime? asOf = null) => BankBalance(Bank(bank).Id, asOf);
    public decimal BankBalanceLcy(string bank, DateTime? asOf = null) => BankBalanceLcy(Bank(bank).Id, asOf);

    // ---------- reconciliation ----------
    public BankRec Rec(string bank, string no, BankRecType? type = null)
    {
        var b = Bank(bank);
        return BankRecs.ByStatement(b.Id, no, type)
            ?? throw new ArgumentException(L.T("No bank statement: {0} {1}", b.Code, no));
    }

    /// New bank reconciliation / payment reconciliation for the bank's next statement.
    public BankRec NewRec(BankRecReq r) => Atomic(() =>
    {
        M.RequireModule(BookModule.BankRec);
        var b = Bank(r.Bank);
        var type = L.Norm(r.Type) is "payment" or "Payment reconciliation" ? BankRecType.PaymentRec : BankRecType.BankRec;
        if (BankRecs.OfBankAccount(b.Id).Any(x => !x.Posted)) throw new ArgumentException(L.T("Bank account {0} already has an unposted statement", b.Code));
        var no = r.StatementNo ?? (int.TryParse(b.LastStatementNo, out var n) ? (n + 1).ToString() : (BankRecs.CountOfBankAccount(b.Id) + 1).ToString());
        if (BankRecs.ByStatement(b.Id, no, null) != null) throw new ArgumentException(L.T("Statement no. {0} is already used", no));
        var rec = new BankRec
        {
            Type = type, BankAccountId = b.Id, Bank = b.Code, StatementNo = no, StatementDate = r.StatementDate ?? Today(),
            BalanceLastStatement = b.BalanceLastStatement, EndingBalance = r.EndingBalance ?? 0
        };
        BankRecs.Add(rec);
        return rec;
    });

    /// Import statement lines: a JSON array of {date, description, amount, reference, name}, or CSV text with the header
    /// date,description,amount[,reference][,name] (dates yyyy-MM-dd, amounts with a dot).
    public BankRec ImportStatement(string bank, string no, string body) => Atomic(() =>
    {
        M.RequireModule(BookModule.BankRec);
        var rec = Rec(bank, no);
        if (rec.Posted) throw new ArgumentException(L.T("The statement is already posted"));
        var lines = body.TrimStart().StartsWith('[')
            ? JsonSerializer.Deserialize<List<StmtLineReq>>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? []
            : ParseCsv(body);
        Touch(rec);
        rec.Lines = rec.Lines.ToList();
        foreach (var l in lines)
            rec.Lines.Add(new BankRecLine
            {
                LineNo = (rec.Lines.Count + 1) * 10000, Date = l.Date, Description = l.Description ?? "", Amount = l.Amount,
                Reference = l.Reference ?? "", Name = l.Name ?? ""
            });
        return rec;
    });

    static List<StmtLineReq> ParseCsv(string body)
    {
        var rows = body.Split('\n').Select(x => x.Trim('\r', ' ')).Where(x => x != "").ToList();
        if (rows.Count == 0) return [];
        var head = rows[0].Split(',').Select(x => x.Trim().ToLowerInvariant()).ToList();
        int Col(string n) => head.IndexOf(n);
        if (Col("date") < 0 || Col("amount") < 0) throw new ArgumentException(L.T("The first CSV row must have column names: date,description,amount[,reference][,name]"));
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
        M.RequireModule(BookModule.BankRec);
        var rec = Rec(bank, no, BankRecType.BankRec);
        if (rec.Posted) throw new ArgumentException(L.T("The statement is already posted"));
        var taken = rec.Lines.SelectMany(l => l.BankEntryNos).ToHashSet();
        var n = 0;
        foreach (var l in rec.Lines.Where(l => l.BankEntryNos.Count == 0))
        {
            var cand = BankEntries.OfAccount(rec.BankAccountId).Where(e => e.Open && !e.Reversed && e.StatementStatus == BankStmtStatus.Open && !taken.Contains(e.No)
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
        M.RequireModule(BookModule.BankRec);
        var rec = Rec(bank, no);
        if (rec.Posted) throw new ArgumentException(L.T("The statement is already posted"));
        var l = rec.Lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new ArgumentException(L.T("The statement has no lines {0}", lineNo));
        Touch(l);
        if (rec.Type == BankRecType.BankRec)
        {
            foreach (var old in l.BankEntryNos.Select(x => BankEntries.Get(x))) { Touch(old); old.StatementStatus = BankStmtStatus.Open; old.StatementNo = ""; old.StatementLineNo = 0; }
            var list = new List<int>();
            foreach (var x in r.BankEntries ?? [])
            {
                var e = BankEntries.Find(x) ?? throw new ArgumentException(L.T("No bank ledger entry #{0}", x));
                if (e.BankAccountId != rec.BankAccountId || !e.Open || e.Reversed) throw new ArgumentException(L.T("Bank ledger entry #{0} is not an open entry of {1}", x, BankCodeOf(rec)));
                if (e.StatementStatus != BankStmtStatus.Open) throw new ArgumentException(L.T("Bank ledger entry #{0} is already matched to statement {1}", x, e.StatementNo));
                Touch(e); e.StatementStatus = BankStmtStatus.Applied; e.StatementNo = rec.StatementNo; e.StatementLineNo = l.LineNo;
                list.Add(x);
            }
            l.BankEntryNos = list;
        }
        else
        {
            l.AccountType = r.AccountType ?? ""; l.AccountNo = r.AccountNo ?? ""; l.AppliesTo = r.AppliesTo ?? [];
            l.Confidence = l.AccountNo == "" ? "" : L.T("By hand"); l.MatchRule = l.AccountNo == "" ? "" : L.T("Assigned by hand");
            if (l.AccountNo != "") CheckRecLine(rec, l);
        }
        return l;
    });

    /// What a line still differs by: statement amount − what it is matched to.
    public decimal LineDifference(BankRec rec, BankRecLine l) => rec.Type == BankRecType.BankRec
        ? l.Amount - l.BankEntryNos.Sum(x => BankEntries.Get(x).Amount)
        : l.AccountNo == "" ? l.Amount : 0;

    public List<string> RecErrors(BankRec rec)
    {
        var errs = new List<string>();
        var total = rec.Lines.Sum(l => l.Amount);
        if (rec.BalanceLastStatement + total != rec.EndingBalance)
            errs.Add(L.T("Statement ending balance {0:N2} ≠ previous statement balance {1:N2} + statement line total {2:N2} (difference {3:N2})", rec.EndingBalance, rec.BalanceLastStatement, total, rec.EndingBalance - rec.BalanceLastStatement - total));
        foreach (var l in rec.Lines.Where(l => LineDifference(rec, l) != 0))
            errs.Add(L.T("Line {0} ({1:MM-dd} {2} {3:N2}){4}", l.LineNo, l.Date, l.Description, l.Amount, (rec.Type == BankRecType.BankRec ? L.T("Difference {0:N2}", LineDifference(rec, l)) : L.T("Not yet matched to a customer / vendor / account"))));
        if (rec.Lines.Count == 0) errs.Add(L.T("The statement has no lines"));
        return errs;
    }

    /// Post the reconciliation: the matched bank entries are closed on this statement; the bank's last statement moves on.
    /// A payment reconciliation first posts each line as a payment (applied to its entries) or a G/L posting.
    public BankRec PostRec(string bank, string no) => Atomic(() =>
    {
        M.RequireModule(BookModule.BankRec);
        var rec = Rec(bank, no);
        if (rec.Posted) throw new ArgumentException(L.T("The statement is already posted"));
        if (RecErrors(rec) is { Count: > 0 } errs) throw new ArgumentException(string.Join(L.T("; "), errs));
        var b = BankById(rec.BankAccountId);
        if (rec.Type == BankRecType.PaymentRec) PostPaymentRec(rec, b);
        foreach (var l in rec.Lines)
            foreach (var e in l.BankEntryNos.Select(x => BankEntries.Get(x)))
            {
                Touch(e); e.Open = false; e.StatementStatus = BankStmtStatus.Closed; e.StatementNo = rec.StatementNo; e.StatementLineNo = l.LineNo;
            }
        Touch(b); b.LastStatementNo = rec.StatementNo; b.BalanceLastStatement = rec.EndingBalance;
        Touch(rec); rec.Posted = true;
        return rec;
    });

    // ---------- payment reconciliation ----------
    /// 自动核销 (Apply Automatically): a line with money in looks at open customer entries, money out at open vendor entries.
    public int MatchPaymentRec(string bank, string no) => Atomic(() =>
    {
        M.RequireModule(BookModule.BankRec);
        var rec = Rec(bank, no, BankRecType.PaymentRec);
        if (rec.Posted) throw new ArgumentException(L.T("The statement is already posted"));
        var b = BankById(rec.BankAccountId);
        var used = rec.Lines.SelectMany(l => l.AppliesTo).ToHashSet();
        var n = 0;
        foreach (var l in rec.Lines.Where(l => l.AccountNo == "").ToList())
        {
            var text = $"{l.Description} {l.Reference} {l.Name}";
            var side = l.Amount > 0 ? CvSide.Customer : CvSide.Vendor;
            var open = CvEntries.OfSide(side).Where(e => e.Open && e.Currency == b.Currency && !used.Contains(e.No)
                && Math.Sign(e.Remaining) == (side == CvSide.Customer ? 1 : -1)).ToList();
            decimal Due(CvEntry e) => Math.Abs(e.Remaining) - (e.PmtDiscDate is { } dd && l.Date <= dd ? Math.Abs(e.RemPmtDiscPossible) : 0);
            var amt = Math.Abs(l.Amount);
            (CvEntry[] Es, string Conf, string Rule)? hit = null;
            if (open.FirstOrDefault(e => e.DocNo != "" && text.Contains(e.DocNo) && (Due(e) == amt || Math.Abs(e.Remaining) == amt)) is { } byDoc)
                hit = ([byDoc], L.T("High"), L.T("Document no. + amount"));
            else if (open.Where(e => NameIn(e.ContactId, text) && (Due(e) == amt || Math.Abs(e.Remaining) == amt)).ToList() is { Count: 1 } byName)
                hit = (byName.ToArray(), L.T("High"), L.T("Name + amount"));
            else if (open.Where(e => Due(e) == amt || Math.Abs(e.Remaining) == amt).ToList() is { Count: 1 } byAmt)
                hit = (byAmt.ToArray(), L.T("Medium"), L.T("Amount (only one)"));
            else if (open.Where(e => NameIn(e.ContactId, text)).OrderBy(e => e.DueDate).ToList() is { Count: > 1 } many && many.Sum(Due) == amt)
                hit = (many.ToArray(), L.T("Medium"), L.T("Name + sum of several"));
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
            if (BankEntries.OfAccount(b.Id).FirstOrDefault(e => e.Open && !e.Reversed && e.StatementStatus == BankStmtStatus.Open && e.Amount == l.Amount
                    && Math.Abs((e.Date - l.Date).Days) <= 3 && rec.Lines.All(x => !x.BankEntryNos.Contains(e.No))) is { } be)
            {
                Touch(l); l.AccountType = "bank-entry"; l.AccountNo = be.No.ToString(); l.BankEntryNos = [be.No]; l.Confidence = L.T("High"); l.MatchRule = L.T("Posted bank entry");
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
        var first = name.Split(' ', '\uFF08', '(')[0];
        return first.Length >= 4 && text.Contains(first, StringComparison.OrdinalIgnoreCase);
    }

    void CheckRecLine(BankRec rec, BankRecLine l)
    {
        switch (l.AccountType)
        {
            case "customer" or "vendor":
                var side = l.AccountType == "customer" ? CvSide.Customer : CvSide.Vendor;
                var c = M.Contacts.ByName(l.AccountNo) ?? throw new ArgumentException(L.T("{0} not found: {1}", side.Text(), l.AccountNo));
                foreach (var no in l.AppliesTo)
                {
                    var e = Cv(side, no);
                    if (e.ContactId != c.Id || !e.Open) throw new ArgumentException(L.T("{0} entry #{1} is not an open entry of {2}", side.Text(), no, c.Name));
                }
                break;
            case "gl": M.AccByCode(l.AccountNo); break;
            case "bank-entry": break;
            default: throw new ArgumentException(L.T("Unknown account type: {0} (customer / vendor / gl)", l.AccountType));
        }
    }

    /// Post each line of a payment reconciliation; the bank entries it writes are matched to the line.
    void PostPaymentRec(BankRec rec, BankAccount b)
    {
        foreach (var l in rec.Lines)
        {
            if (l.AccountType == "bank-entry") continue;
            CheckRecLine(rec, l);
            var d = NewDoc(GlKind.Journal, l.Date);
            d.No = $"{b.Code}-{rec.StatementNo}-{l.LineNo / 10000}";
            d.Origin = L.T("Payment reconciliation {0} {1}", b.Code, rec.StatementNo);
            d.Currency = b.Currency;
            d.Rate = RateAt(b.Currency, l.Date);
            var lcy = ToLcy(l.Amount, d.Rate);
            var before = BankEntries.Count;
            if (l.AccountType == "gl")
            {
                var acc = M.AccByCode(l.AccountNo);
                d.Lines.Add(new GlLine { AccountId = AccountId.From(b.AccountId), Debit = lcy > 0 ? lcy : 0, Credit = lcy < 0 ? -lcy : 0, Memo = l.Description, BankAccountId = BankAccountId.From(b.Id), BankCode = b.Code, BankAmount = l.Amount, AccType = LineAccountType.Bank, AccNo = b.Code });
                d.Lines.Add(new GlLine { AccountId = AccountId.From(acc), Debit = lcy < 0 ? -lcy : 0, Credit = lcy > 0 ? lcy : 0, Memo = l.Description, AccType = LineAccountType.GL, AccNo = l.AccountNo,
                    AmountFcy = b.Currency == "" ? null : -l.Amount });
            }
            else
            {
                var side = l.AccountType == "customer" ? CvSide.Customer : CvSide.Vendor;
                var c = M.Contacts.ScanAll().First(x => x.Name == l.AccountNo);
                var control = side == CvSide.Customer ? M.Receivables(c) : M.Payables(c);
                d.ContactId = ContactId.From(c.Id);
                d.Lines.Add(new GlLine { AccountId = AccountId.From(b.AccountId), Debit = lcy > 0 ? lcy : 0, Credit = lcy < 0 ? -lcy : 0, Memo = l.Description, BankAccountId = BankAccountId.From(b.Id), BankCode = b.Code, BankAmount = l.Amount, AccType = LineAccountType.Bank, AccNo = b.Code });
                d.Lines.Add(new GlLine { AccountId = AccountId.From(control.Id), Debit = lcy < 0 ? -lcy : 0, Credit = lcy > 0 ? lcy : 0, Memo = l.Description,
                    AccType = side == CvSide.Customer ? LineAccountType.Customer : LineAccountType.Vendor, AccNo = c.Name,
                    AmountFcy = b.Currency == "" ? null : -l.Amount });
                var targets = l.AppliesTo.Select(no => new ApplyTarget(Cv(side, no))).ToList();
                _hook = doc =>
                {
                    var n = NewCv(side, doc, c, l.Amount > 0 == (side == CvSide.Customer) ? CvDocType.Payment : CvDocType.Refund, -l.Amount, -lcy, control, l.Description);
                    if (targets.Count > 0) ApplySet(doc, n, targets, l.Date, NextApplicationNo());
                };
            }
            if (Post(d) is { } err) throw new ArgumentException(L.T("Line {0}: {1}", l.LineNo, err));
            Touch(l);
            l.BankEntryNos = BankEntries.After(before).Where(e => e.BankAccountId == b.Id).Select(e => e.No).ToList();
        }
    }
}
