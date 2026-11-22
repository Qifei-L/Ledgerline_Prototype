namespace Ledgerline.Prototypes.GeneralLedger;

/// 银行's data sources for the desktop (writes and runs: UiWriteBank.cs):
///   bank-account-list?search=            银行账户 (Bank Account List, BC page 371)
///   bank-account?no=                     银行账户卡片 (Bank Account Card, BC page 370)
///   (bank-posting-groups, the card's lookup: the setup table's source, UiWriteSetupFinance.cs)
///   bank-recs?bank=&type=bank|payment    unposted 银行账户对账 (BC page 388) / 付款对账日记账 (BC page 1294)
///   bank-rec?bank=&no=                   one of them: header + statement lines (BC page 379 / 1290)
///   bank-rec-match-candidates?bank=&no=&lineNo=   bank ledger entries a line can be matched to (open, not on another line)
///   bank-rec-apply-entries?bank=&accountType=&accountNo=   payment rec: the open customer / vendor entries of the line's account
///   bank-statements?bank=&type=          已过账银行对账单 (Bank Account Statement List, BC page 389) / 已过账付款对账
///   bank-statement?bank=&no=             one posted statement with its lines (BC page 383)
public static partial class UiData
{
    public static void RegisterBank()
    {
        Sources["bank-ledger-entries"] = BankLedgerRows;
        Sources["bank-account-list"] = (gl, q) => BankAccountList(gl, q);
        Sources["bank-account"] = (gl, q) => BankAccountCard(gl, Str(q, "no") ?? throw new ArgumentException("请指定银行账户编号（no）"));
        Sources["bank-recs"] = (gl, q) => RecList(gl, q, false);
        Sources["bank-statements"] = (gl, q) => RecList(gl, q, true);
        Sources["bank-rec"] = (gl, q) => RecOut(gl, RecOf(gl, q));
        Sources["bank-statement"] = (gl, q) => RecOut(gl, RecOf(gl, q));
        Sources["bank-rec-match-candidates"] = MatchCandidates;
        Sources["bank-rec-apply-entries"] = RecApplyEntries;
    }

    static BankRec RecOf(GlBook gl, IQueryCollection q)
    {
        var bank = Str(q, "bank") is { } b ? gl.BankOf(b).Code : throw new ArgumentException("请指定银行账户（bank）");
        return gl.Rec(bank, Str(q, "no") ?? throw new ArgumentException("请指定对账单编号（no）"));
    }

    static Row BankRow(GlBook gl, BankAccount b) => R(("no", b.Code), ("name", b.Name), ("bankAccountNo", b.BankAccountNo), ("currencyCode", b.Currency),
        ("bankAccPostingGroup", b.PostingGroup), ("glAccount", CodeName(gl.M.Code(b.AccountId), gl.M.Acc(b.AccountId)?.Name)),
        ("balance", gl.BankBalance(b.Code)), ("balanceLcy", gl.BankBalanceLcy(b.Code)),
        ("lastStatementNo", b.LastStatementNo), ("balanceLastStatement", b.BalanceLastStatement),
        ("openRec", gl.BankRecs.FirstOrDefault(r => r.Bank == b.Code && !r.Posted && r.Type == BankRecType.BankRec)?.StatementNo),
        ("hasEntries", gl.BankEntries.Any(e => e.Bank == b.Code)));

    public static Row BankAccountList(GlBook gl, IQueryCollection q) =>
        List(gl.M.BankAccounts.Select(b => BankRow(gl, b)), q, ["no", "name", "bankAccountNo"], "balanceLcy");

    public static Row BankAccountCard(GlBook gl, string no)
    {
        var b = gl.BankOf(no);
        var r = BankRow(gl, b);
        var open = gl.BankEntries.Where(e => e.Bank == b.Code && e.Open && !e.Reversed && e.Amount != 0).ToList();
        r["openEntries"] = open.Count;
        r["openAmount"] = open.Sum(e => e.Amount);
        r["statements"] = gl.BankRecs.Count(x => x.Bank == b.Code && x.Posted);
        r["balanceAtWorkDate"] = gl.BankBalance(b.Code, gl.WorkDate);
        return R(("record", r));
    }

    static string RecTypeText(BankRec r) => r.Type == BankRecType.PaymentRec ? "付款对账日记账" : "银行账户对账";

    static object RecList(GlBook gl, IQueryCollection q, bool posted)
    {
        var bank = Str(q, "bank") is { } b ? gl.BankOf(b).Code : null;
        var type = Str(q, "type");
        var rows = gl.BankRecs.Where(r => r.Posted == posted && (bank == null || r.Bank == bank)
                && (type == null || (type == "payment") == (r.Type == BankRecType.PaymentRec)))
            .OrderBy(r => r.Bank).ThenBy(r => r.StatementDate).ThenBy(r => r.StatementNo)
            .Select(r =>
            {
                var total = r.Lines.Sum(l => l.Amount);
                return R(("bank", r.Bank), ("no", r.StatementNo), ("bankAccountNo", r.Bank), ("bankName", gl.Bank(r.Bank).Name), ("statementNo", r.StatementNo),
                    ("statementDate", D(r.StatementDate)), ("balanceLastStatement", r.BalanceLastStatement), ("statementEndingBalance", r.EndingBalance),
                    ("totalStatementLines", total), ("lineCount", r.Lines.Count), ("type", RecTypeText(r)),
                    ("currency", gl.Bank(r.Bank).Currency), ("page", posted ? "bank.statement" : r.Type == BankRecType.PaymentRec ? "bank.payment-reconciliation-journal" : "bank.reconciliation"));
            });
        return List(rows, q, ["bankAccountNo", "statementNo", "bankName"]);
    }

    /// One statement: the header (BC: Bank Account No., Statement No., Statement Date, Balance Last Statement, Statement Ending
    /// Balance) with the totals BC shows under the lines, and the statement lines with what each is matched to.
    public static Row RecOut(GlBook gl, BankRec rec)
    {
        var m = gl.M;
        var b = gl.Bank(rec.Bank);
        var pay = rec.Type == BankRecType.PaymentRec;
        var lines = rec.Lines.Select(l =>
        {
            var diff = gl.LineDifference(rec, l);
            var es = l.BankEntryNos.Select(x => gl.BankEntries[x - 1]).ToList();
            var c = l.AccountType is "customer" or "vendor" ? m.Contacts.FirstOrDefault(x => x.Name == l.AccountNo) : null;
            var accNo = c == null ? l.AccountNo : l.AccountType == "customer" ? c.Cust.No : c.Vend.No;
            var side = l.AccountType == "vendor" ? CvSide.Vendor : CvSide.Customer;
            var applies = l.AppliesTo.Select(no => gl.CvOf(side).FirstOrDefault(e => e.No == no)).OfType<CvEntry>().ToList();
            return R(("lineNo", l.LineNo), ("transactionDate", D(l.Date)), ("description", l.Description), ("statementAmount", l.Amount),
                ("appliedAmount", l.Amount - diff), ("difference", diff), ("reference", l.Reference), ("name", l.Name),
                ("appliedEntries", string.Join(",", l.BankEntryNos)),
                ("appliedDocs", string.Join("、", es.Select(e => $"{e.DocNo} {D(e.Date)}"))),
                ("matched", pay ? l.AccountNo != "" : es.Count > 0), ("matchStatus", pay ? (l.AccountNo != "" ? "已匹配" : "未匹配") : es.Count == 0 ? "未匹配" : diff == 0 ? "已匹配" : "有差额"),
                ("accountType", l.AccountType switch { "customer" => "客户", "vendor" => "供应商", "gl" => "总账科目", "bank-entry" => "银行分录", _ => "" }),
                ("accountNo", accNo), ("accountName", c?.Name ?? (l.AccountType == "gl" && l.AccountNo != "" ? m.Acc(m.AccByCode(l.AccountNo))?.Name : null)),
                ("appliesToEntries", string.Join(",", l.AppliesTo)),
                ("appliesToDocs", string.Join("、", applies.Select(e => $"{e.DocNo}（剩余 {e.Remaining:N2}）"))),
                ("matchConfidence", l.Confidence), ("matchRule", l.MatchRule),
                ("bank", rec.Bank), ("no", rec.StatementNo), ("isOpen", !rec.Posted), ("canRemoveMatch", !rec.Posted && (pay ? l.AccountNo != "" : es.Count > 0)));
        }).ToList();
        var total = rec.Lines.Sum(l => l.Amount);
        var totalDiff = lines.Sum(l => (decimal)l["difference"]!);
        List<string> errs = rec.Posted ? [] : gl.RecErrors(rec);
        var payErrs = rec.Posted || !pay ? [] : gl.RecErrors(rec, reconcile: false);
        var bookAtDate = gl.BankBalance(rec.Bank, rec.StatementDate);
        var rec0 = R(("bank", rec.Bank), ("no", rec.StatementNo), ("bankAccountNo", rec.Bank), ("bankName", b.Name), ("currency", b.Currency == "" ? "本位币" : b.Currency),
            ("statementNo", rec.StatementNo), ("statementDate", D(rec.StatementDate)), ("type", RecTypeText(rec)),
            ("balanceLastStatement", rec.BalanceLastStatement), ("statementEndingBalance", rec.EndingBalance),
            ("totalStatementLines", total), ("totalBalance", rec.BalanceLastStatement + total), ("totalAppliedAmount", total - totalDiff),
            ("totalDifference", totalDiff), ("endingBalanceDifference", rec.EndingBalance - rec.BalanceLastStatement - total),
            ("bookBalance", bookAtDate),
            ("unmatchedBookEntries", gl.BankEntries.Count(e => e.Bank == rec.Bank && e.Open && !e.Reversed && e.Amount != 0 && e.StatementStatus == BankStmtStatus.Open && e.Date <= rec.StatementDate)),
            ("lineCount", rec.Lines.Count), ("matchedCount", lines.Count(l => (bool)l["matched"]!)),
            ("errors", string.Join("；", errs)), ("canPost", !rec.Posted && errs.Count == 0),
            ("canPostPayments", pay && !rec.Posted && payErrs.Count == 0), ("isOpen", !rec.Posted), ("posted", rec.Posted ? "已过账" : "未过账"),
            ("hasDifference", !rec.Posted && totalDiff != 0), ("importCsv", ""),
            ("isBankRec", !pay), ("isPaymentRec", pay));
        return R(("record", rec0), ("lines", lines), ("rows", lines));
    }

    /// The bank ledger entries a statement line can be matched to: open, not on another line of an unposted statement (the line's own
    /// entries first).
    static object MatchCandidates(GlBook gl, IQueryCollection q)
    {
        var rec = RecOf(gl, q);
        var lineNo = int.TryParse(Str(q, "lineNo"), out var n) ? n : 0;
        var mine = rec.Lines.FirstOrDefault(l => l.LineNo == lineNo)?.BankEntryNos ?? [];
        var rows = gl.BankEntries.Where(e => e.Bank == rec.Bank && e.Open && !e.Reversed && e.Amount != 0
                && (e.StatementStatus == BankStmtStatus.Open || mine.Contains(e.No)))
            .OrderByDescending(e => mine.Contains(e.No)).ThenBy(e => e.Date).ThenBy(e => e.No)
            .Select(e => R(("entryNo", e.No.ToString()), ("label", $"#{e.No} {D(e.Date)} {e.DocNo} {e.Amount:N2} {e.Description}"),
                ("postingDate", D(e.Date)), ("documentNo", e.DocNo), ("amount", e.Amount), ("description", e.Description)));
        return List(rows, q, ["label"]);
    }

    /// Payment reconciliation: the open entries of the line's customer / vendor (核销到分录's options), same currency as the bank.
    static object RecApplyEntries(GlBook gl, IQueryCollection q)
    {
        var type = Str(q, "accountType");
        var no = Str(q, "accountNo");
        if (type is not ("客户" or "供应商" or "customer" or "vendor") || no == null) return List([], q, ["label"]);
        var cust = type is "客户" or "customer";
        var c = gl.M.Contacts.FirstOrDefault(x => (cust ? x.IsCustomer : x.IsVendor) && ((cust ? x.Cust.No : x.Vend.No) == no || x.Name == no));
        if (c == null) return List([], q, ["label"]);
        var cur = Str(q, "bank") is { } bk ? gl.BankOf(bk).Currency : null;
        var rows = gl.CvOf(cust ? CvSide.Customer : CvSide.Vendor).Where(e => e.ContactId == c.Id && e.Open && (cur == null || e.Currency == cur))
            .Select(e => R(("entryNo", e.No.ToString()), ("label", $"#{e.No} {e.DocType.Text()} {e.DocNo} {D(e.Date)} 剩余 {e.Remaining:N2} {e.Currency}".TrimEnd())));
        return List(rows, q, ["label"]);
    }

    // ---------- 银行账户分类账分录 (Bank Account Ledger Entries), read-only ----------

    static string StatusText(BankStmtStatus s) => s switch { BankStmtStatus.Applied => "已匹配", BankStmtStatus.Closed => "已对账", _ => "未对账" };

    static object BankLedgerRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        DateTime? from = Date(q, "from"), to = Date(q, "to"), day = Date(q, "date");
        string? bank = Str(q, "bank"), doc = Str(q, "doc"), status = Str(q, "status");
        var rows = gl.BankEntries.Where(e => (bank == null || e.Bank == bank) && (from == null || e.Date >= from) && (to == null || e.Date <= to)
                && (day == null || e.Date.Date == day.Value.Date) && (doc == null || e.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase))
                && (status == null || (status == "open") == e.Open))
            .OrderBy(e => e.No)
            .Select(e => R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", CvText.DocTypeText(e.DocType)), ("documentNo", e.DocNo),
                ("bankAccountNo", e.Bank), ("description", e.Description), ("currency", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy),
                ("open", e.Open ? "是" : "否"), ("statementStatus", StatusText(e.StatementStatus)), ("statementNo", e.StatementNo == "" ? null : e.StatementNo),
                ("statementLineNo", e.StatementLineNo == 0 ? null : e.StatementLineNo), ("contact", m.ContactById(e.ContactId)?.Name),
                ("reversed", e.Reversed ? "是" : "否"), ("isReversed", e.Reversed), ("transactionNo", e.TransactionNo), ("docPage", DocPage(gl.Doc(e.DocNo))),
                // BC: only an entry posted from a journal, not yet on a bank statement.
                ("canReverse", !e.Reversed && e.ReversalOfNo == 0 && e.StatementStatus == BankStmtStatus.Open && e.DocId != 0 && gl.Doc(e.DocId)?.Kind == GlKind.Journal)));
        return List(rows, q, ["documentNo", "description", "contact"], "amount", "amountLcy");
    }
}
