using System.Globalization;
using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

public partial class GlBook
{
    /// A bank account by its no. (code) or name.
    public BankAccount BankOf(string s) => M.BankAccounts.FirstOrDefault(b => b.Code == s) ?? M.BankAccounts.FirstOrDefault(b => b.Name == s)
        ?? throw new ArgumentException($"找不到银行账户：{s}");

    /// 对账单编号 of a new statement (BC: Last Statement No. + 1, by IncStr), skipping numbers already used.
    public string NextStatementNo(BankAccount b)
    {
        static string Inc(string s) => s.Any(char.IsDigit) ? IncStr(s, 1) : s + "1";
        var no = b.LastStatementNo == "" ? "1" : Inc(b.LastStatementNo);
        while (BankRecs.Any(r => r.Bank == b.Code && r.StatementNo == no)) no = Inc(no);
        return no;
    }

    /// 新建银行账户: the next free no. B010, B020, … (BC's number series for bank accounts), the first bank account posting group.
    public BankAccount NewBankAccount()
    {
        var g = M.BankGroups.FirstOrDefault() ?? throw new ArgumentException("还没有银行账户过账组：先在设置里建一个");
        var n = 10;
        while (M.BankAccounts.Any(b => b.Code == $"B{n:000}")) n += 10;
        var code = $"B{n:000}";
        var b = FinanceOps.PutBank(this, code, new BankReq(Name: "", PostingGroup: g.Code));
        M.Log("银行账户", code, "编号", null, code, "新增");
        return b;
    }

    /// BC refuses to delete a bank account with entries; here also one with statements.
    public void DeleteBankAccount(string code)
    {
        var b = BankOf(code);
        if (BankEntries.Any(e => e.Bank == b.Code)) throw new ArgumentException($"银行账户 {b.Code} 已经有分类账分录，不能删除");
        if (BankRecs.Any(r => r.Bank == b.Code)) throw new ArgumentException($"银行账户 {b.Code} 已经有对账单，不能删除");
        if (Batches.Any(x => x.Lines.Any(l => l.AccType == JnlAccType.Bank && l.AccNo == b.Code || l.BalType == JnlAccType.Bank && l.BalNo == b.Code)))
            throw new ArgumentException($"银行账户 {b.Code} 还在日记账行上，不能删除");
        M.BankAccounts.Remove(b);
        M.Log("银行账户", b.Code, "编号", b.Code, null, "删除");
    }

    /// One field of a bank account (list or card); returns its no. (a rename changes it).
    public string SetBankField(string code, string k, JsonObject? v, bool list)
    {
        var b = BankOf(code);
        string? S() => v.Str(k) is { Length: > 0 } s ? s : null;
        try
        {
            switch (k)
            {
                case "no":
                    var no = S() ?? throw new ArgumentException("编号不能为空");
                    if (no == b.Code) break;
                    if (!list) throw new ArgumentException("卡片上不能改编号，请在银行账户列表上改");
                    if (M.BankAccounts.Any(x => x.Code == no)) throw new ArgumentException($"银行账户 {no} 已经有了");
                    if (BankEntries.Any(e => e.Bank == b.Code) || BankRecs.Any(r => r.Bank == b.Code)
                        || Batches.Any(x => x.Lines.Any(l => l.AccNo == b.Code || l.BalNo == b.Code)))
                        throw new ArgumentException($"银行账户 {b.Code} 已经用过（有分录、对账单或日记账行），原型不能改编号");
                    M.Log("银行账户", b.Code, "编号", b.Code, no);
                    b.Code = no;
                    return no;
                case "name": FinanceOps.PutBank(this, b.Code, new BankReq(Name: S() ?? "")); break;
                case "bankAccountNo": FinanceOps.PutBank(this, b.Code, new BankReq(BankAccountNo: S() ?? "")); break;
                case "currencyCode": FinanceOps.PutBank(this, b.Code, new BankReq(CurrencyCode: S() ?? "")); break;
                case "bankAccPostingGroup": FinanceOps.PutBank(this, b.Code, new BankReq(PostingGroup: S() ?? throw new ArgumentException("银行账户过账组不能为空"))); break;
                case "lastStatementNo":
                    M.Log("银行账户", b.Code, "上次对账单编号", b.LastStatementNo, S());
                    b.LastStatementNo = S() ?? "";
                    break;
                case "balanceLastStatement":
                    var bal = v.Dec(k) ?? 0;
                    M.Log("银行账户", b.Code, "上次对账单余额", b.BalanceLastStatement.ToString(CultureInfo.InvariantCulture), bal.ToString(CultureInfo.InvariantCulture));
                    b.BalanceLastStatement = bal;
                    break;
                default: throw new ArgumentException($"这个字段不能改：{k}");
            }
        }
        catch (UiFieldException) { throw; }
        catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
        return b.Code;
    }

    // ---------- reconciliation ----------

    static void Unposted(BankRec rec)
    {
        if (rec.Posted) throw new ArgumentException($"对账单 {rec.Bank} {rec.StatementNo} 已过账，不能修改");
    }

    void Unmatch(BankRecLine l)
    {
        foreach (var e in l.BankEntryNos.Select(x => BankEntries[x - 1]))
        {
            Touch(e); e.StatementStatus = BankStmtStatus.Open; e.StatementNo = ""; e.StatementLineNo = 0;
        }
    }

    /// Delete an unposted statement (BC: delete the Bank Acc. Reconciliation): its matched entries go back to 未对账.
    public void DeleteRec(BankRec rec) => Atomic(() =>
    {
        Unposted(rec);
        foreach (var l in rec.Lines) Unmatch(l);
        var at = BankRecs.IndexOf(rec);
        BankRecs.RemoveAt(at);
        OnUndo(() => BankRecs.Insert(at, rec));
        return 0;
    });

    public void SetRecField(BankRec rec, string k, JsonObject? v)
    {
        Unposted(rec);
        try
        {
            switch (k)
            {
                case "statementDate": Touch(rec); rec.StatementDate = v.Date(k) ?? throw new ArgumentException("对账单日期不能为空"); break;
                case "statementEndingBalance": Touch(rec); rec.EndingBalance = v.Dec(k) ?? 0; break;
                case "balanceLastStatement": Touch(rec); rec.BalanceLastStatement = v.Dec(k) ?? 0; break;
                case "importCsv":
                    if (v.Str(k) is { Length: > 0 } text) ImportRecCsv(rec, text.Length < 260 && File.Exists(text) ? File.ReadAllText(text) : text);
                    break;
                default: throw new ArgumentException($"这个字段不能改：{k}");
            }
        }
        catch (UiFieldException) { throw; }
        catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
    }

    int NextRecLineNo(BankRec rec) => rec.Lines.Select(l => l.LineNo).DefaultIfEmpty(0).Max() + 10000;

    List<BankRecLine> EditLines(BankRec rec)
    {
        Touch(rec);
        rec.Lines = rec.Lines.ToList();
        return rec.Lines;
    }

    /// A new statement line, BC style: the previous line's date (else the statement date); inserted before `before` when given.
    public BankRecLine AddRecLine(BankRec rec, int? before) => Atomic(() =>
    {
        Unposted(rec);
        var lines = EditLines(rec);
        var at = before is { } bn ? lines.FindIndex(x => x.LineNo == bn) : -1;
        var prev = at > 0 ? lines[at - 1] : at == 0 ? null : lines.LastOrDefault();
        var l = new BankRecLine { LineNo = NextRecLineNo(rec), Date = prev?.Date ?? rec.StatementDate };
        if (at >= 0) lines.Insert(at, l); else lines.Add(l);
        return l;
    });

    public void DeleteRecLine(BankRec rec, int lineNo) => Atomic(() =>
    {
        Unposted(rec);
        var lines = EditLines(rec);
        var l = lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new ArgumentException($"对账单没有行 {lineNo}");
        Unmatch(l);
        lines.Remove(l);
        return 0;
    });

    static List<int> Nos(string? s) => (s ?? "").Split(',', '，', '、', ' ', ';', '；').Where(x => x.Trim() != "")
        .Select(x => int.TryParse(x.Trim().TrimStart('#'), out var n) ? n : throw new ArgumentException($"分录号看不懂：{x}")).Distinct().ToList();

    public void SetRecLineField(BankRec rec, int lineNo, string k, JsonObject? v) => Atomic(() =>
    {
        Unposted(rec);
        var l = rec.Lines.FirstOrDefault(x => x.LineNo == lineNo) ?? throw new UiFieldException("lineNo", $"对账单没有行 {lineNo}（可能已删除，请刷新）");
        string? S() => v.Str(k) is { Length: > 0 } s ? s : null;
        try
        {
            switch (k)
            {
                case "transactionDate": Touch(l); l.Date = v.Date(k) ?? throw new ArgumentException("交易日期不能为空"); break;
                case "description": Touch(l); l.Description = S() ?? ""; break;
                case "reference": Touch(l); l.Reference = S() ?? ""; break;
                case "statementAmount": Touch(l); l.Amount = v.Dec(k) ?? 0; break;
                case "appliedEntries":
                    if (rec.Type != BankRecType.BankRec) throw new ArgumentException("付款对账日记账的行用账户类型 / 账户编号匹配");
                    MatchLine(rec.Bank, rec.StatementNo, lineNo, new ManualMatchReq(BankEntries: Nos(S())));
                    break;
                case "accountType" or "accountNo" or "appliesToEntries":
                    if (rec.Type != BankRecType.PaymentRec) throw new ArgumentException("银行账户对账的行用「已匹配分录号」匹配");
                    var type = k == "accountType" ? AccTypeKey(S()) : l.AccountType;
                    var no = k == "accountType" ? (type == l.AccountType ? l.AccountNo : "") : k == "accountNo" ? RecAccountNo(type, S()) : l.AccountNo;
                    List<int> applies = k == "appliesToEntries" ? Nos(S()) : k == "accountType" || k == "accountNo" && no != l.AccountNo ? [] : l.AppliesTo;
                    if (type is "customer" or "vendor" && no == "" && applies.Count > 0) throw new ArgumentException("请先填账户编号");
                    if (type == "") { MatchLine(rec.Bank, rec.StatementNo, lineNo, new ManualMatchReq()); break; }
                    if (no == "") { Touch(l); l.AccountType = type; l.AccountNo = ""; l.AppliesTo = []; l.Confidence = ""; l.MatchRule = ""; break; }
                    MatchLine(rec.Bank, rec.StatementNo, lineNo, new ManualMatchReq(AccountType: type, AccountNo: no, AppliesTo: applies));
                    break;
                default: throw new ArgumentException($"这个字段不能改：{k}");
            }
        }
        catch (UiFieldException) { throw; }
        catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
        return 0;
    });

    static string AccTypeKey(string? s) => s switch
    {
        null or "" => "",
        "customer" or "客户" => "customer", "vendor" or "供应商" => "vendor", "gl" or "总账科目" => "gl",
        _ => throw new ArgumentException($"账户类型看不懂：{s}（客户 / 供应商 / 总账科目）")
    };

    /// A payment reconciliation line's account as the book keeps it: customers / vendors by name, G/L accounts by code.
    string RecAccountNo(string type, string? s)
    {
        if (s == null) return "";
        return type switch
        {
            "customer" => JournalAccount(JnlAccType.Customer, s).No,
            "vendor" => JournalAccount(JnlAccType.Vendor, s).No,
            "gl" => JournalAccount(JnlAccType.GL, s).No,
            _ => throw new ArgumentException("请先选账户类型")
        };
    }

    /// 建议行 (Suggest Lines, BC report 1496): one statement line per open, unmatched bank ledger entry of the bank posted from the
    /// starting date (blank = all) to the ending date (blank = the statement date), matched to it at once (BC: Applied Amount).
    public int SuggestRecLines(BankRec rec, DateTime? from, DateTime? to) => Atomic(() =>
    {
        Unposted(rec);
        if (rec.Type != BankRecType.BankRec) throw new ArgumentException("付款对账日记账从银行文件导入行，不建议行");
        var end = to ?? rec.StatementDate;
        var taken = BankRecs.Where(r => !r.Posted).SelectMany(r => r.Lines).SelectMany(l => l.BankEntryNos).ToHashSet();
        var es = BankEntries.Where(e => e.Bank == rec.Bank && e.Open && !e.Reversed && e.Amount != 0 && e.StatementStatus == BankStmtStatus.Open
            && !taken.Contains(e.No) && (from == null || e.Date >= from) && e.Date <= end).OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
        var lines = EditLines(rec);
        foreach (var e in es)
        {
            var l = new BankRecLine { LineNo = NextRecLineNo(rec), Date = e.Date, Description = e.Description, Amount = e.Amount, Reference = e.DocNo, BankEntryNos = [e.No] };
            lines.Add(l);
            Touch(e); e.StatementStatus = BankStmtStatus.Applied; e.StatementNo = rec.StatementNo; e.StatementLineNo = l.LineNo;
        }
        return es.Count;
    });

    /// 导入银行对账单: CSV with the header date,description,amount[,reference][,name], or the same three columns without a header;
    /// rows on separate lines (or separated by ";" when pasted on one line). Dates yyyy-MM-dd, amounts with a dot, + = money in.
    public int ImportRecCsv(BankRec rec, string text) => Atomic(() =>
    {
        Unposted(rec);
        var body = text.Replace("\r", "").Trim();
        if (!body.Contains('\n') && body.Contains(';')) body = string.Join('\n', body.Split(';').Select(x => x.Trim()));
        var first = body.Split('\n')[0].ToLowerInvariant();
        if (!first.Contains("date") || !first.Contains("amount")) body = "date,description,amount\n" + body;
        List<StmtLineReq> rows;
        try { rows = ParseCsv(body); }
        catch (FormatException e) { throw new ArgumentException($"CSV 看不懂：{e.Message}（每行：日期 yyyy-MM-dd,说明,金额）"); }
        if (rows.Count == 0) throw new ArgumentException("CSV 里没有行");
        var lines = EditLines(rec);
        foreach (var x in rows)
            lines.Add(new BankRecLine { LineNo = NextRecLineNo(rec), Date = x.Date, Description = x.Description ?? "", Amount = x.Amount, Reference = x.Reference ?? "", Name = x.Name ?? "" });
        // The statement covers what was imported (BC takes the statement date from the bank file): no line after the statement date.
        if (rows.Max(x => x.Date) is var last && last > rec.StatementDate) rec.StatementDate = last;
        return rows.Count;
    });

    /// 转到一般日记账 (Transfer to General Journal, BC report 1497): each line's difference becomes a general journal line with the
    /// bank as the balancing account; the G/L account is left for the user (fee, interest, …). Posting it writes the bank entry the
    /// statement line then matches.
    public int TransferRecToGenJnl(BankRec rec, string batch) => Atomic(() =>
    {
        Unposted(rec);
        if (rec.Type != BankRecType.BankRec) throw new ArgumentException("付款对账日记账的行直接指定总账科目");
        var b = Batch(batch, create: true, template: JournalTemplate);
        var bank = Bank(rec.Bank);
        var n = 0;
        foreach (var l in rec.Lines.Where(l => LineDifference(rec, l) != 0))
        {
            var v = new JsonObject
            {
                ["postingDate"] = l.Date.ToString("yyyy-MM-dd"), ["accountType"] = JnlAccType.GL.Text(), ["description"] = l.Description,
                ["currencyCode"] = bank.Currency, ["amount"] = -LineDifference(rec, l), ["balAccountType"] = JnlAccType.Bank.Text(), ["balAccountNo"] = bank.Code,
                ["externalDocumentNo"] = l.Reference == "" ? null : l.Reference
            };
            InsertJournalLine(b, v);
            n++;
        }
        if (n == 0) throw new ArgumentException("没有差额：每行都已匹配");
        return n;
    });
}
