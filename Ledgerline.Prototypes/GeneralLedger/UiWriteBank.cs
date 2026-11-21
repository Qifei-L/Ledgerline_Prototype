using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 银行 on the desktop (docs/api.md), on Bank.cs (bank ledger entries, reconciliation, payment reconciliation journal):
//
//   write bank-accounts          (list)  insert = a new bank account (next no. B010, B020, …); update one field; delete when unused
//   write bank-account-card      (card)  key { no }: name, bankAccountNo, currencyCode, bankAccPostingGroup, lastStatementNo, balanceLastStatement
//   run   bank-account-new       → a new bank account, opens its card
//
//   银行账户对账 (Bank Acc. Reconciliation, BC page 379) and 付款对账日记账 (Payment Reconciliation Journal, BC page 1290):
//   run   bank-rec-new           { bank, type: bank | payment, statementDate?, endingBalance? } → opens the new statement
//   run   bank-rec-delete        { bank, no }                       unposted only; its matches are undone
//   write bank-rec               key { bank, no }: statementDate, balanceLastStatement, statementEndingBalance, importCsv (paste = import)
//   write bank-rec-line          key { lineNo }, params { bank, no }: transactionDate, description, statementAmount,
//                                appliedEntries (bank rec: bank ledger entry nos., comma-separated = 手动匹配; blank = 删除匹配),
//                                accountType / accountNo / appliesToEntries (payment rec)
//   run   bank-rec-suggest-lines { bank, no, startingDate?, endingDate? (blank = statement date) }   建议行 (Suggest Lines, BC report 1496)
//   run   bank-rec-import        { bank, no, csv | file }           导入银行对账单 (Import Bank Statement): date,description,amount
//   run   bank-rec-match-auto    { bank, no, dateTolerance? }       自动匹配 (Match Automatically); payment rec: 自动核销 (Apply Automatically)
//   run   bank-rec-remove-match  { bank, no, lineNo }               删除匹配 (Remove Match)
//   run   bank-rec-transfer-to-gen-jnl { bank, no, batch? }         转到一般日记账 (Transfer to General Journal): the differences
//   run   bank-rec-post          { bank, no }                       过账 / 过账付款并对账 (Post / Post Payments and Reconcile; preview
//                                                                    supported) → 已过账银行对账单
//   run   bank-rec-post-payments { bank, no }                       仅过账付款 (Post Payments Only, payment rec; preview supported)
//   run   bank-reverse-transaction { entryNo }                      冲销交易 (Reverse Transaction) from a bank account ledger entry
public static class UiWriteBank
{
    public static void Register()
    {
        RegisterMore();
        UiWrite.Writes["bank-accounts"] = (gl, r) => AccountWrite(gl, r, list: true);
        UiWrite.Writes["bank-account-card"] = (gl, r) => AccountWrite(gl, r, list: false);
        UiWrite.Runs["bank-account-new"] = (gl, r) =>
        {
            var b = gl.NewBankAccount();
            return new { message = $"已新建银行账户 {b.Code}", open = Open("bank.account.card", ("no", b.Code)) };
        };
        UiWrite.Runs["bank-rec-new"] = (gl, r) =>
        {
            var p = r.Params;
            var bank = p.Str("bank") is { Length: > 0 } x ? gl.BankOf(x).Code : throw new UiFieldException("bank", "请先选银行账户（BC：Bank Account No.）");
            var payment = p.Str("type") is "payment" or "付款对账";
            var rec = gl.NewRec(new BankRecReq(bank, p.Str("statementNo") is { Length: > 0 } no ? no : gl.NextStatementNo(gl.Bank(bank)),
                p.Date("statementDate") ?? gl.WorkDate, p.Dec("endingBalance"), payment ? "payment" : null));
            return new { message = $"已新建{(payment ? "付款对账日记账" : "银行账户对账")} {rec.Bank} {rec.StatementNo}", open = RecPage(rec) };
        };
        UiWrite.Runs["bank-rec-delete"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            gl.DeleteRec(rec);
            return new { message = $"已删除对账单 {rec.Bank} {rec.StatementNo}（匹配的银行分类账分录回到未对账）" };
        };
        UiWrite.Writes["bank-rec"] = RecWrite;
        UiWrite.Writes["bank-rec-line"] = LineWrite;
        UiWrite.Runs["bank-rec-suggest-lines"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            var n = gl.SuggestRecLines(rec, r.Params.Date("startingDate"), r.Params.Date("endingDate"));
            return new { message = n == 0 ? $"没有可建议的行：{rec.Bank} 到 {(r.Params.Date("endingDate") ?? rec.StatementDate):yyyy-MM-dd} 的未对账银行分类账分录都已在对账单里或没有" : $"已建议 {n} 行（每行已匹配到它的银行分类账分录）" };
        };
        UiWrite.Runs["bank-rec-import"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            var text = r.Params.Str("csv") is { Length: > 0 } csv ? csv
                : r.Params.Str("file") is { Length: > 0 } f ? File.Exists(f) ? File.ReadAllText(f) : throw new UiFieldException("file", $"找不到文件：{f}")
                : throw new UiFieldException("csv", "请给银行对账单内容（CSV：date,description,amount）或文件路径");
            var n = gl.ImportRecCsv(rec, text);
            return new { message = $"已导入 {n} 行对账单行" };
        };
        UiWrite.Runs["bank-rec-match-auto"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            if (rec.Type == BankRecType.PaymentRec)
            {
                var k = gl.MatchPaymentRec(rec.Bank, rec.StatementNo);
                return new { message = $"自动核销：{k} 行已匹配（{rec.Lines.Count(l => l.AccountNo == "")} 行还没有匹配，请手动指定）" };
            }
            var tol = r.Params.Int("dateTolerance") ?? 0;
            if (tol < 0) throw new UiFieldException("dateTolerance", "日期容差不能为负");
            var n = gl.MatchBankRec(rec.Bank, rec.StatementNo, new MatchReq(tol));
            return new { message = $"自动匹配（金额相同、日期相差不超过 {tol} 天）：{n} 行已匹配，{rec.Lines.Count(l => gl.LineDifference(rec, l) != 0)} 行还有差额" };
        };
        UiWrite.Runs["bank-rec-remove-match"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            var lineNo = r.Params.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行");
            gl.MatchLine(rec.Bank, rec.StatementNo, lineNo, new ManualMatchReq());
            return new { message = $"已删除第 {rec.Lines.FindIndex(l => l.LineNo == lineNo) + 1} 行的匹配" };
        };
        UiWrite.Runs["bank-rec-transfer-to-gen-jnl"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            var batch = r.Params.Str("batch") is { Length: > 0 } b ? b : "银行对账";
            var n = gl.TransferRecToGenJnl(rec, batch);
            return new { message = $"已把 {n} 行差额转到一般日记账批 {batch}：填上对方科目（例如手续费、利息）过账后，回来「自动匹配」", open = Open("gl.general-journal", ("batch", batch)) };
        };
        UiWrite.Runs["bank-rec-post"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            var (bank, no) = (rec.Bank, rec.StatementNo);
            gl.PostRec(bank, no);
            var closed = gl.BankEntries.Count(e => e.Bank == bank && e.StatementNo == no && e.StatementStatus == BankStmtStatus.Closed);
            return new UiWriteFx.Result($"已过账{(rec.Type == BankRecType.PaymentRec ? "付款对账日记账" : "银行账户对账")} {bank} {no}：{closed} 条银行分类账分录已对账关闭，上次对账单号 {no}、上次对账单余额 {rec.EndingBalance:N2}",
                g => ClosedTable(g, bank, no))
            {
                Open = Open("bank.statement", ("bank", bank), ("no", no))
            };
        };
    }

    static void RegisterMore()
    {
        UiWrite.Runs["bank-rec-post-payments"] = (gl, r) =>
        {
            var rec = RecOf(gl, r.Params);
            var n = gl.PostPaymentsOnly(rec.Bank, rec.StatementNo);
            return new UiWriteFx.Result($"已仅过账付款：付款对账日记账 {rec.Bank} {rec.StatementNo} 的 {n} 行已过账，日记账已删除；生成的银行分类账分录仍未对账，之后用银行账户对账核对")
            {
                Open = Open("bank.ledger-entries", ("bank", rec.Bank))
            };
        };
        UiWrite.Runs["bank-reverse-transaction"] = (gl, r) =>
        {
            var no = r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行");
            var reg = gl.ReverseBankEntry(no);
            return new { message = $"已冲销：过账记录 #{reg.No}（{reg.What}）" };
        };
    }

    static object Open(string page, params (string K, string V)[] ps) => new { page, @params = ps.ToDictionary(x => x.K, x => x.V) };
    static object RecPage(BankRec rec) =>
        Open(rec.Type == BankRecType.PaymentRec ? "bank.payment-reconciliation-journal" : "bank.reconciliation", ("bank", rec.Bank), ("no", rec.StatementNo));

    static BankRec RecOf(GlBook gl, JsonObject? p)
    {
        var bank = p.Str("bank") is { Length: > 0 } b ? gl.BankOf(b).Code : throw new UiFieldException("bank", "请指定银行账户（bank）");
        var no = p.Str("no") ?? p.Str("statementNo") ?? throw new UiFieldException("no", "请指定对账单编号（no）");
        return gl.Rec(bank, no);
    }

    /// The preview's extra table: the bank ledger entries the posting closes on the statement.
    static List<object> ClosedTable(GlBook gl, string bank, string no)
    {
        object C(string key, string title, string kind) => new { key, title, kind };
        var rows = gl.BankEntries.Where(e => e.Bank == bank && e.StatementNo == no && e.StatementStatus == BankStmtStatus.Closed)
            .Select(e => new Dictionary<string, object?>
            {
                ["entryNo"] = e.No, ["date"] = e.Date.ToString("yyyy-MM-dd"), ["doc"] = e.DocNo, ["description"] = e.Description, ["amount"] = e.Amount,
                ["statementNo"] = e.StatementNo, ["statementLineNo"] = e.StatementLineNo, ["status"] = "已对账（关闭）"
            }).ToList();
        return rows.Count == 0 ? [] : [new { title = "对账后关闭的银行账户分类账分录", columns = new[] { C("entryNo", "分录编号", "int"), C("date", "过账日期", "date"), C("doc", "单据编号", "code"),
            C("description", "说明", "text"), C("amount", "金额", "money"), C("statementNo", "对账单编号", "code"), C("statementLineNo", "对账单行号", "int"), C("status", "对账单状态", "status") }, rows }];
    }

    // ---------- bank accounts ----------

    static object AccountWrite(GlBook gl, WriteReq r, bool list)
    {
        string code;
        switch (r.Op)
        {
            case "insert":
                code = gl.NewBankAccount().Code;
                break;
            case "update":
                code = r.Key.Str("no") ?? throw new UiFieldException("no", "请指定银行账户编号（no）");
                gl.BankOf(code);
                break;
            case "delete":
                code = r.Key.Str("no") ?? throw new UiFieldException("no", "请指定银行账户编号（no）");
                gl.DeleteBankAccount(code);
                return UiData.BankAccountList(gl, new QueryCollection());
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var (k, _) in r.Values ?? [])
            code = gl.SetBankField(code, k, r.Values, list);
        if (!list) return UiData.BankAccountCard(gl, code);
        var res = UiData.BankAccountList(gl, new QueryCollection());
        res["key"] = new Dictionary<string, object?> { ["no"] = code };
        return res;
    }

    // ---------- reconciliation header and lines ----------

    static object RecWrite(GlBook gl, WriteReq r)
    {
        if (r.Op == "delete")
        {
            var del = RecOf(gl, r.Key);
            gl.DeleteRec(del);
            return new { record = (object?)null, rows = new List<object>() };
        }
        if (r.Op != "update") throw new UiFieldException("op", "对账单在列表上「新建」；这里只能修改");
        var rec = RecOf(gl, r.Key ?? r.Params);
        foreach (var (k, _) in r.Values ?? []) gl.SetRecField(rec, k, r.Values);
        return UiData.RecOut(gl, rec);
    }

    static object LineWrite(GlBook gl, WriteReq r)
    {
        var rec = RecOf(gl, r.Params);
        int lineNo;
        switch (r.Op)
        {
            case "insert": lineNo = gl.AddRecLine(rec, r.Key.Int("lineNo")).LineNo; break;
            case "update": lineNo = r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"); break;
            case "delete":
                gl.DeleteRecLine(rec, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"));
                return UiData.RecOut(gl, rec);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        string[] order = ["transactionDate", "description", "statementAmount", "accountType", "accountNo", "appliesToEntries", "appliedEntries"];
        foreach (var k in (v?.Select(kv => kv.Key) ?? []).OrderBy(k => Array.IndexOf(order, k) is var i && i >= 0 ? i : 99).ToList())
            gl.SetRecLineField(rec, lineNo, k, v);
        var res = UiData.RecOut(gl, rec);
        res["key"] = new Dictionary<string, object?> { ["lineNo"] = lineNo };
        return res;
    }
}
