using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Ledger;

public sealed record CurrencyView(int Id, string Code, string Description, int Decimals, string? UnrealizedGainsAccount, string? RealizedGainsAccount,
    string? UnrealizedLossesAccount, string? RealizedLossesAccount, IReadOnlyList<ExchRateView> Rates);
public sealed record ExchRateView(string StartingDate, decimal Rate, decimal AdjustmentRate);
public sealed record ParallelCurrencyView(int Slot, string Currency, int Decimals, string Source, string Date, string? RoundingGainAccount, string? RoundingLossAccount);
public sealed record ParallelTrialBalanceView(string Currency, string From, string To, IReadOnlyList<ParallelBalanceRow> Rows, ParallelTotalView Total);
public sealed record ParallelTotalView(decimal Opening, decimal Debit, decimal Credit, decimal Closing);
public sealed record PaymentToleranceView(decimal Percent, decimal MaxAmount);

public sealed record PartyView(int Id, string Code, string Name, string? Currency, string? PaymentTerms, string? ReminderTerms, string? FinChargeTerms,
    string? PostingGroup, decimal CreditLimitLcy, string ApplicationMethod, decimal BalanceLcy, int OpenInvoices);
public sealed record CvEntryDetailView(CvEntryView Entry, IReadOnlyList<DtlEntryView> DetailedEntries, IReadOnlyList<CvEntryView> AppliedEntries);
public sealed record UnapplyView(int UnappliedApplication, CvEntryView Entry);
public sealed record AgingView(string AsOf, int PeriodDays, IReadOnlyList<string> Columns, IReadOnlyList<AgingRowView> Rows, IReadOnlyList<decimal> Totals);
public sealed record AgingRowView(string Name, IReadOnlyList<decimal> Buckets, decimal TotalLcy, string? Currency, decimal TotalFcy);
public sealed record PartyStatementView(string? Currency, string From, string To, decimal OpeningBalance, decimal ClosingBalance,
    IReadOnlyList<PartyStatementLineView> Lines, IReadOnlyList<OverdueView> Overdue);
public sealed record PartyStatementLineView(string Date, string Type, string DocumentNo, string Description, string? DueDate, decimal Amount, decimal Balance);
public sealed record OverdueView(string DocumentNo, string DueDate, decimal Remaining, int DaysOverdue);
public sealed record CreditCheckView(string Customer, decimal? CreditLimitLcy, decimal BalanceLcy, decimal AmountLcy, decimal TotalLcy, bool OverLimit,
    bool Warn, bool Block, decimal OverdueLcy, bool OverdueWarn);
public sealed record ApplicationView(int Application, IReadOnlyList<DtlEntryView> DetailedEntries);

public sealed record ReminderView(string No, string? IssuedNo, string Kind, string? Customer, string? Currency, string PostingDate, string DueDate,
    string Terms, int? Level, bool Issued, decimal Total, int? CustomerEntryNo, IReadOnlyList<ReminderLineView> Lines);
public sealed record ReminderLineView(string Type, int? EntryNo, string DocumentNo, string? DueDate, decimal OriginalAmount, decimal RemainingAmount,
    int Days, decimal Amount, string Description);
public sealed record PostedDocRowView(int Id, string No, string Date, int Register);

public sealed record BankAccountView(int Id, string Code, string Name, string BankAccountNo, string? Currency, string PostingGroup, string Account,
    decimal Balance, decimal BalanceLcy, string LastStatementNo, decimal BalanceLastStatement);
public sealed record BankCodeView(int Id, string Code, string Name);
public sealed record BankRecView(string Type, int BankAccountId, string Bank, string StatementNo, string StatementDate, decimal BalanceLastStatement,
    decimal StatementEndingBalance, decimal TotalLines, bool Posted, IReadOnlyList<string> Errors, IReadOnlyList<BankRecLineView> Lines);
public sealed record BankRecLineView(int LineNo, string Date, string Description, decimal Amount, string Reference, string Name,
    IReadOnlyList<int> BankEntries, string? AccountType, string? AccountNo, IReadOnlyList<int> AppliesToEntries, string? MatchConfidence,
    string? MatchRule, decimal Difference);
public sealed record BankMatchView(int Matched, BankRecView Reconciliation);
public sealed record ExchAdjPreviewView(IReadOnlyList<ExchAdjLineView> Lines, PreviewView Posting);
public sealed record ExchAdjLineView(string ValuedIn, string AccountType, string Group, string Name, string Currency, string DocumentNo, int? EntryNo,
    decimal Remaining, decimal RemainingLcy, decimal Rate, decimal NewLcy, decimal Difference);

/// 应收应付、银行、币种应用层：币种与汇率、平行币种、付款 / 催款 / 财务费用条件、客户与供应商分录、核销、账龄、对账单、
/// 信用额度检查、催款单、直接收付款单与费用账单、银行账户与对账、外币重估。
public sealed class FinanceApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    static bool IsCustomerSide(string? side) =>
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || side == "客户";

    static string ReadPerm(CvSide side) => side == CvSide.Customer ? Permissions.ArRead : Permissions.ApRead;
    static string ApplyPerm(CvSide side) => side == CvSide.Customer ? Permissions.ArApply : Permissions.ApApply;

    // ---------- 币种 / 汇率 ----------

    public IReadOnlyList<CurrencyView> Currencies(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.Currencies.Select(x => new CurrencyView(x.Id, x.Code, x.Description, x.Decimals,
            gl.M.Code(x.UnrealizedGainsAccId), gl.M.Code(x.RealizedGainsAccId), gl.M.Code(x.UnrealizedLossesAccId), gl.M.Code(x.RealizedLossesAccId),
            gl.M.ExchRates.Where(r => r.Currency == x.Code).Select(r => new ExchRateView(D(r.StartingDate), r.Rate, r.AdjustmentRate)).ToList())).ToList());

    public string PutCurrency(Caller c, string code, CurrencyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.FinanceCurrencySaved,
            gl => FinanceOps.PutCurrency(gl.M, code, r).Code, v => v);

    public IReadOnlyList<ExchRateView> PutRates(Caller c, string code, List<ExchRateReq> r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceExchangeRatesSaved,
            gl => FinanceOps.PutRates(gl.M, code, r).Select(x => new ExchRateView(D(x.StartingDate), x.Rate, x.AdjustmentRate)).ToList(), _ => code);

    // ---------- 平行币种 ----------

    public IReadOnlyList<ParallelCurrencyView> ParallelCurrencies(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.ParallelCurrencies.Select(p => Parallel(gl, p)).ToList());

    /// Adding one gives the whole history its amounts in it (translated, rounding lines, closings): it cannot be taken out again.
    public ParallelCurrencyView AddParallelCurrency(Caller c, ParallelCurrencyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceParallelCurrencyAdded,
            gl => Parallel(gl, gl.AddParallelCurrency(r)), v => v.Currency);

    public ParallelTrialBalanceView ParallelTrialBalance(Caller c, string currency, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var p = gl.ParallelOf(currency.ToUpperInvariant());
            var t = to ?? gl.WorkDate;
            var f = from ?? new DateTime(t.Year, 1, 1);
            var rows = gl.ParallelTrialBalance(p.Slot, f, t);
            return new ParallelTrialBalanceView(p.Currency, D(f), D(t), rows,
                new ParallelTotalView(rows.Sum(x => x.Opening), rows.Sum(x => x.Debit), rows.Sum(x => x.Credit), rows.Sum(x => x.Closing)));
        });

    static ParallelCurrencyView Parallel(GlBook gl, ParallelCurrency p) => new(p.Slot, p.Currency, p.Decimals, p.Source.Text(), p.Date.Text(),
        gl.M.Code(p.RoundingGainAccountId), gl.M.Code(p.RoundingLossAccountId));

    // ---------- 条件 / 设置 ----------

    public IReadOnlyList<PaymentTerms> PaymentTerms(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.M.PaymentTermsList));

    public PaymentTerms PutPaymentTerms(Caller c, string code, PaymentTermsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinancePaymentTermsSaved,
            gl => Snapshot.Copy(FinanceOps.PutPaymentTerms(gl.M, code, r)), v => v.Code);

    public IReadOnlyList<ReminderTerms> ReminderTerms(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.M.ReminderTermsList));

    public ReminderTerms PutReminderTerms(Caller c, string code, ReminderTermsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceReminderTermsSaved,
            gl => Snapshot.Copy(FinanceOps.PutReminderTerms(gl.M, code, r)), v => v.Code);

    public IReadOnlyList<FinChargeTerms> FinChargeTerms(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.M.FinChargeTermsList));

    public FinChargeTerms PutFinChargeTerms(Caller c, string code, FinChargeTermsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceFinanceChargeTermsSaved,
            gl => Snapshot.Copy(FinanceOps.PutFinChargeTerms(gl.M, code, r)), v => v.Code);

    public PaymentToleranceView SetPaymentTolerance(Caller c, PaymentToleranceReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinancePaymentToleranceChanged, gl =>
        {
            FinanceOps.SetTolerance(gl.M, r);
            return new PaymentToleranceView(gl.M.PaymentTolerancePct, gl.M.MaxPaymentTolerance);
        }, v => $"{v.Percent}% / {v.MaxAmount}");

    public PartyGroup PutCustomerPostingGroup(Caller c, PartyGroupFullReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceCustomerPostingGroupSaved,
            gl => Snapshot.Copy(FinanceOps.PutGroup(gl.M, true, r)), v => v.Code);

    public PartyGroup PutVendorPostingGroup(Caller c, PartyGroupFullReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceVendorPostingGroupSaved,
            gl => Snapshot.Copy(FinanceOps.PutGroup(gl.M, false, r)), v => v.Code);

    public PartyView SetPartyFinance(Caller c, string name, PartyFinanceReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.FinancePartyFinanceChanged, gl =>
        {
            var x = gl.M.Contacts.FirstOrDefault(k => k.Name == name) ?? throw new ArgumentException($"找不到往来方：{name}");
            FinanceOps.SetFinance(gl.M, x, r);
            return Party(gl, x, x.IsCustomer ? CvSide.Customer : CvSide.Vendor);
        }, v => $"{v.Code} {v.Name}");

    // ---------- 客户 / 供应商 ----------

    public IReadOnlyList<PartyView> Parties(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => gl.M.Contacts.Where(x => side == CvSide.Customer ? x.IsCustomer : x.IsVendor).Select(x => Party(gl, x, side)).ToList());

    public IReadOnlyList<CvEntryView> LedgerEntries(Caller c, CvSide side, string? name, bool? open, DateTime? from, DateTime? to) =>
        exec.Read(c, ReadPerm(side), gl => gl.CvOf(side)
            .Where(e => (name == null || gl.M.ContactById(e.ContactId)?.Name == name) && (open == null || e.Open == open)
                && (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .Select(e => LedgerViews.Cv(gl, e)).ToList());

    public CvEntryDetailView LedgerEntry(Caller c, CvSide side, int no) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var e = gl.Cv(side, no);
            return new CvEntryDetailView(LedgerViews.Cv(gl, e), gl.DtlOf(e).Select(x => LedgerViews.Dtl(gl, x)).ToList(),
                gl.DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied).Select(x => LedgerViews.Cv(gl, gl.Cv(side, x.AppliedEntryNo))).Distinct().ToList());
        });

    public IReadOnlyList<DtlEntryView> DetailedEntries(Caller c, CvSide side, int? entry) =>
        exec.Read(c, ReadPerm(side), gl =>
            gl.DtlEntries.Where(x => x.Side == side && (entry == null || x.EntryNo == entry)).Select(x => LedgerViews.Dtl(gl, x)).ToList());

    public UnapplyView Unapply(Caller c, CvSide side, int no, UnapplyReq? r) =>
        exec.Write(c, ApplyPerm(side), ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceApplicationUnapplied,
            gl => new UnapplyView(gl.Unapply(side, no, r), LedgerViews.Cv(gl, gl.Cv(side, no))), v => $"{side} #{no} application {v.UnappliedApplication}");

    public PreviewView UnapplyPreview(Caller c, CvSide side, int no, UnapplyReq? r) =>
        exec.Read(c, ReadPerm(side), gl => LedgerViews.Preview(gl, gl.DryRun($"撤销核销（分录 #{no}）", () => gl.Unapply(side, no, r))));

    public AgingView Aging(Caller c, CvSide side, DateTime? asOf, int? periodDays) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var asOfDate = asOf ?? gl.Today();
            var rows = gl.Aging(side, asOfDate, periodDays ?? 30);
            var days = periodDays ?? 30;
            return new AgingView(D(asOfDate), days,
                [$"未到期", $"1-{days} 天", $"{days + 1}-{2 * days} 天", $"{2 * days + 1}-{3 * days} 天", $"超过 {3 * days} 天"],
                rows.Select(r => new AgingRowView(r.Contact.Name, r.Buckets.ToArray(), r.Total, r.Currency == "" ? null : r.Currency, r.TotalFcy)).ToList(),
                Enumerable.Range(0, 5).Select(i => rows.Sum(r => r.Buckets[i])).ToList());
        });

    public IReadOnlyList<PartyStatementView> Statements(Caller c, CvSide side, string name, DateTime from, DateTime to) =>
        exec.Read(c, ReadPerm(side), gl => gl.Statements(side, Party(gl, name, side).Id, from, to).Select(s => new PartyStatementView(
            s.Currency == "" ? null : s.Currency, D(s.From), D(s.To), s.Opening, s.Closing,
            s.Lines.Select(l => new PartyStatementLineView(D(l.Date), l.DocType, l.DocNo, l.Description, D(l.Due), l.Amount, l.Balance)).ToList(),
            s.Overdue.Select(o => new OverdueView(o.Entry.DocNo, D(o.Entry.DueDate), o.Remaining, o.DaysOverdue)).ToList())).ToList());

    /// 信用额度检查: the customer's balance + an amount about to be invoiced (LCY) against the card's credit limit, and the overdue
    /// balance on the date (default today). warn = Sales Setup 信用额度提醒 applies (show it, posting goes on); block = 超信用额度禁止过账
    /// will refuse the posting; overdueWarn = 逾期余额提醒 applies.
    public CreditCheckView CreditCheck(Caller c, string name, decimal? amount, DateTime? date) =>
        exec.Read(c, Permissions.ArRead, gl =>
        {
            var r = BcConfigService.CreditCheck(gl, Party(gl, name, CvSide.Customer), amount ?? 0m, (date ?? DateTime.Today).Date);
            return new CreditCheckView(r.Customer, r.CreditLimit == 0 ? null : r.CreditLimit, r.Balance, r.Amount, r.Total, r.Over, r.Warn, r.Block,
                r.Overdue, r.OverdueWarn);
        });

    // ---------- 核销、付款预览 ----------

    public ApplicationView Apply(Caller c, ApplyReq r) =>
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArApply : Permissions.ApApply, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceApplicationPosted, gl =>
        {
            var app = gl.PostApplication(r);
            var side = CvText.ParseSide(r.Side);
            return new ApplicationView(app, gl.DtlEntries.Where(x => x.Side == side && x.ApplicationNo == app).Select(x => LedgerViews.Dtl(gl, x)).ToList());
        }, v => $"#{r.EntryNo} application {v.Application}");

    public PreviewView ApplyPreview(Caller c, ApplyReq r) =>
        exec.Read(c, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead,
            gl => LedgerViews.Preview(gl, gl.DryRun($"核销分录 #{r.EntryNo}", () => gl.PostApplication(r))));

    public PreviewView PaymentPreview(Caller c, WhtPaymentReq r) =>
        exec.Read(c, Permissions.GlRead, gl => LedgerViews.Preview(gl, gl.DryRun($"付款 {r.Invoice}", () => gl.PostPayment(r))));

    // ---------- 催款单 / 财务费用通知单 ----------

    public IReadOnlyList<ReminderView> Reminders(Caller c) =>
        exec.Read(c, Permissions.ArRead, gl => gl.Reminders.Select(r => Reminder(gl, r)).ToList());

    public IReadOnlyList<ReminderView> CreateReminders(Caller c, CreateRemindersReq r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt("催款与计息"), AuditAction.FinanceRemindersCreated,
            gl => gl.CreateReminders(r).Select(x => Reminder(gl, x)).ToList(), v => string.Join(", ", v.Select(x => x.No)));

    public IReadOnlyList<ReminderView> FinChargeMemos(Caller c) =>
        exec.Read(c, Permissions.ArRead, gl => gl.FinChargeMemos.Select(r => Reminder(gl, r)).ToList());

    public IReadOnlyList<ReminderView> CreateFinChargeMemos(Caller c, CreateRemindersReq r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt("催款与计息"), AuditAction.FinanceFinanceChargeMemosCreated,
            gl => gl.CreateFinChargeMemos(r).Select(x => Reminder(gl, x)).ToList(), v => string.Join(", ", v.Select(x => x.No)));

    /// 发出催款单或财务费用通知单（两种单据同一个编号序列里找）。
    public ReminderView Issue(Caller c, string no, IssueReq? r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt("催款与计息"), AuditAction.FinanceReminderIssued,
            gl => Reminder(gl, gl.Issue(no, r)), v => $"{no} → {v.IssuedNo}");

    // ---------- 直接收付款单 / 费用账单 ----------

    public PostedDocRowView DirectPayment(Caller c, DirectPaymentReq r) =>
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite,
            ApprovalRequirement.Check(gl => DirectPaymentApproval(gl, r)),
            AuditAction.FinanceDirectPaymentPosted, gl =>
            {
                var d = gl.PostDirectPayment(r);
                return new PostedDocRowView(d.Id, d.No, D(d.Date), d.RegisterNo);
            }, v => v.No);

    /// 收付款单过账前的审批检查；MCP 确认收付款也用这一个。
    internal static PostingApprovalCheck DirectPaymentApproval(GlBook gl, DirectPaymentReq r) =>
        new(ApprovalDocType.DirectPayment, r.DocNo ?? r.Description ?? "", r.Amount,
            string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode);

    public PreviewView DirectPaymentPreview(Caller c, DirectPaymentReq r) =>
        exec.Read(c, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead,
            gl => LedgerViews.Preview(gl, gl.DryRun($"收付款单 {r.Contact}", () => gl.PostDirectPayment(r))));

    public PostedDocRowView DirectBill(Caller c, DirectBillReq r) =>
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite,
            ApprovalRequirement.Check(gl => new PostingApprovalCheck(
                IsCustomerSide(r.Side) ? ApprovalDocType.SalesInvoice : ApprovalDocType.VendorBill,
                r.DocNo ?? r.ExternalDocNo ?? r.Description ?? "", r.Amount,
                string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode)),
            AuditAction.FinanceDirectBillPosted, gl =>
            {
                var d = gl.PostDirectBill(r);
                return new PostedDocRowView(d.Id, d.No, D(d.Date), d.RegisterNo);
            }, v => v.No);

    // ---------- 银行 ----------

    public IReadOnlyList<BankAccountView> BankAccounts(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => gl.M.BankAccounts.Select(b => new BankAccountView(b.Id, b.Code, b.Name, b.BankAccountNo,
            b.Currency == "" ? null : b.Currency, b.PostingGroup, gl.M.AccLabel(b.AccountId), gl.BankBalance(b.Id), gl.BankBalanceLcy(b.Id),
            b.LastStatementNo, b.BalanceLastStatement)).ToList());

    public BankCodeView PutBank(Caller c, string code, BankReq r) =>
        exec.Write(c, Permissions.BankWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.FinanceBankAccountSaved, gl =>
        {
            var b = FinanceOps.PutBank(gl, code, r);
            return new BankCodeView(b.Id, b.Code, b.Name);
        }, v => v.Code);

    public BankCodeView RenameBankCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.BankWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.FinanceBankAccountCodeChanged, gl =>
        {
            var b = FinanceOps.RenameBankCode(gl, id, r.Code);
            return new BankCodeView(b.Id, b.Code, b.Name);
        }, v => $"#{v.Id} {v.Code}");

    public string PutBankGroup(Caller c, BankGroupReq r) =>
        exec.Write(c, Permissions.BankWrite, ApprovalRequirement.Exempt("设置变更"), AuditAction.FinanceBankPostingGroupSaved,
            gl => FinanceOps.PutBankGroup(gl.M, r).Code, v => v);

    public IReadOnlyList<BankEntryView> BankEntries(Caller c, string? bank, bool? open) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var bankId = bank == null ? (int?)null : gl.Bank(bank).Id;
            return gl.BankEntries.Where(e => (bankId == null || e.BankAccountId == bankId) && (open == null || e.Open == open))
                .Select(e => LedgerViews.Bank(gl, e)).ToList();
        });

    public IReadOnlyList<BankRecView> BankRecs(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => gl.BankRecs.Select(r => Rec(gl, r)).ToList());

    public BankRecView NewRec(Caller c, BankRecReq r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceBankRecCreated,
            gl => Rec(gl, gl.NewRec(r)), v => $"{v.Bank} {v.StatementNo}");

    public BankRecView BankRec(Caller c, string bank, string no) =>
        exec.Read(c, Permissions.BankRead, gl => Rec(gl, gl.Rec(bank, no)));

    public BankRecView UpdateRec(Caller c, string bank, string no, BankRecReq r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceBankRecChanged, gl =>
        {
            var rec = gl.Rec(bank, no);
            if (rec.Posted) throw new ArgumentException("对账单已过账");
            if (r.StatementDate is { } sd) rec.StatementDate = sd;
            if (r.EndingBalance is { } eb) rec.EndingBalance = eb;
            return Rec(gl, rec);
        }, v => $"{v.Bank} {v.StatementNo}");

    /// 导入对账单行（正文是 CSV 或 JSON）。
    public BankRecView ImportStatement(Caller c, string bank, string no, string body) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceBankRecImported,
            gl => Rec(gl, gl.ImportStatement(bank, no, body)), v => $"{v.Bank} {v.StatementNo} ({v.Lines.Count} lines)");

    public BankMatchView Match(Caller c, string bank, string no, MatchReq? r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceBankRecMatched, gl =>
        {
            var rec = gl.Rec(bank, no);
            var n = rec.Type == BankRecType.BankRec ? gl.MatchBankRec(bank, no, r ?? new()) : gl.MatchPaymentRec(bank, no);
            return new BankMatchView(n, Rec(gl, rec));
        }, v => $"{bank} {no} ({v.Matched} matched)");

    public BankRecView MatchLine(Caller c, string bank, string no, int line, ManualMatchReq r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceBankRecLineMatched, gl =>
        {
            gl.MatchLine(bank, no, line, r);
            return Rec(gl, gl.Rec(bank, no));
        }, _ => $"{bank} {no} line {line}");

    public PreviewView RecPreview(Caller c, string bank, string no) =>
        exec.Read(c, Permissions.BankRead, gl => LedgerViews.Preview(gl, gl.DryRun($"过账对账单 {bank} {no}", () => gl.PostRec(bank, no))));

    public BankRecView PostRec(Caller c, string bank, string no) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt("核销/对账"), AuditAction.FinanceBankRecPosted,
            gl => Rec(gl, gl.PostRec(bank, no)), v => $"{v.Bank} {v.StatementNo}");

    // ---------- 汇率调整（外币重估） ----------

    public ExchAdjPreviewView ExchAdjPreview(Caller c, ExchAdjReq r) =>
        exec.Read(c, Permissions.SettingsRead, gl => new ExchAdjPreviewView(
            gl.ExchAdjLinesAll(r).Select(l => new ExchAdjLineView(
                l.Slot == 0 ? gl.M.Company.Currency : gl.ParallelOf(l.Slot).Currency,
                l.AccountType, l.Group, l.Name, l.Currency, l.DocNo, l.EntryNo == 0 ? null : l.EntryNo,
                l.Remaining, l.RemainingLcy, l.Rate, l.NewLcy, l.Diff)).ToList(),
            LedgerViews.Preview(gl, gl.PreviewExchAdj(r))));

    public IReadOnlyList<ExchAdjRegister> AdjustExchRates(Caller c, ExchAdjReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("期末汇兑调整"), AuditAction.FinanceExchangeRatesAdjusted,
            gl => Snapshot.CopyAll(gl.AdjustExchRates(r)), v => string.Join(", ", v.Select(x => x.DocNo).Distinct()));

    public IReadOnlyList<ExchAdjRegister> ExchAdjRegisters(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.ExchAdjRegisters));

    // ---------- 抄出只读数据 ----------

    static Contact Party(GlBook gl, string name, CvSide side) =>
        gl.M.Contacts.FirstOrDefault(x => x.Name == name && (side == CvSide.Customer ? x.IsCustomer : x.IsVendor))
        ?? throw new ArgumentException($"找不到{side.Text()}：{name}");

    static PartyView Party(GlBook gl, Contact x, CvSide side)
    {
        var s = gl.Stats(side, x.Id, DateTime.MaxValue.Date);
        return new PartyView(x.Id, x.Code, x.Name, x.Currency == "" ? null : x.Currency, x.PaymentTerms == "" ? null : x.PaymentTerms,
            x.ReminderTerms == "" ? null : x.ReminderTerms, x.FinChargeTerms == "" ? null : x.FinChargeTerms,
            side == CvSide.Customer ? x.CustomerGroup : x.VendorGroup, x.CreditLimit, x.ApplyToOldest ? "核销到最早" : "手动", s.Balance, s.OpenInvoices);
    }

    static ReminderView Reminder(GlBook gl, ReminderDoc r) => new(
        r.No, r.IssuedNo == "" ? null : r.IssuedNo, r.FinCharge ? "财务费用通知单" : "催款单", gl.M.ContactById(r.ContactId)?.Name,
        r.Currency == "" ? null : r.Currency, D(r.PostingDate), D(r.DueDate), r.Terms, r.FinCharge ? null : r.Level,
        r.Issued, r.Total, r.EntryNo == 0 ? null : r.EntryNo,
        r.Lines.Select(l => new ReminderLineView(l.Type, l.EntryNo == 0 ? null : l.EntryNo, l.DocNo, D(l.DueDate),
            l.OriginalAmount, l.RemainingAmount, l.Days, l.Amount, l.Description)).ToList());

    static BankRecView Rec(GlBook gl, BankRec r) => new(
        r.Type == BankRecType.BankRec ? "银行账户对账" : "付款对账", r.BankAccountId, gl.BankCodeOf(r), r.StatementNo, D(r.StatementDate),
        r.BalanceLastStatement, r.EndingBalance, r.Lines.Sum(l => l.Amount), r.Posted,
        r.Posted ? [] : gl.RecErrors(r),
        r.Lines.Select(l => new BankRecLineView(l.LineNo, D(l.Date), l.Description, l.Amount, l.Reference, l.Name, l.BankEntryNos.ToList(),
            l.AccountType == "" ? null : l.AccountType, l.AccountNo == "" ? null : l.AccountNo, l.AppliesTo.ToList(),
            l.Confidence == "" ? null : l.Confidence, l.MatchRule == "" ? null : l.MatchRule, gl.LineDifference(r, l))).ToList());
}
