using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public sealed record CurrencyView(int Id, string Code, string Description, int Decimals, string? UnrealizedGainsAccount, string? RealizedGainsAccount,
    string? UnrealizedLossesAccount, string? RealizedLossesAccount, IReadOnlyList<ExchRateView> Rates);
/// 外币重估页一行，一组（账户类型、过账组或银行、币种、重估币种）一行：待重估（这次运行会过账的），或已过账（RegisterNo / ReversalRegisterNo
/// 是重估和次日冲回的过账记录）。外币余额、原记本位币是组内合计；重估差额是截止日按重估汇率算出的总差额，已重估是这个截止日以前几次
/// 已过账、仍在生效的，本次过账 = 重估差额 − 已重估。ValuedIn 是按哪个币种重估（本位币或平行币种）。
public sealed record ExchAdjListRow(string Status, string Doc, int RegisterNo, int ReversalRegisterNo, DateTime Date, DateTime EndDate, DateTime ReversalDate,
    string Kind, string Group, string Currency, string ValuedIn, string Account, string OffsetAccount,
    decimal Fcy, decimal BookedLcy, decimal Rate, decimal Valuation, decimal Posted, decimal Amount, int Lines);
/// 一行汇率：生效日期、中间价（1 外币 = Rate 本位币）、调整汇率、更新时间（账套当地时间，旧汇率为空）、来源（手工 / 自动下载）。
/// 一天的汇率：Rate 是用的那个（手工值 ?? 自动下载值）；Auto / Hand 是两个值本身，Provider 是自动下载值的来源。
/// 两个金额（BC 汇率金额 / 相关汇率金额，原样存的）：Amount 外币 = Relational 本位币是用的那对；Auto* / Hand* 是自动下载值、手工值各自的那对。
public sealed record ExchRateView(string StartingDate, decimal Rate, decimal AdjustmentRate, string? UpdatedAt, string Source,
    DateTime Date = default, decimal? Auto = null, decimal? Hand = null, string? Provider = null,
    decimal Amount = 1, decimal Relational = 0, decimal? AutoAmount = null, decimal? AutoRelational = null, decimal? HandAmount = null, decimal? HandRelational = null);
/// 币种汇率页：本位币、查看日期、每个外币一行（当天生效的汇率；没有汇率时 Rate 为空；Amount 外币 = Relational 本位币是存的两个金额）。
public sealed record RateBoardData(string BaseCurrency, DateTime Date, IReadOnlyList<RateBoardRow> Rows);
public sealed record RateBoardRow(string Code, string Description, decimal? Rate, DateTime? StartingDate, string? UpdatedAt, string? Source,
    decimal? Amount = null, decimal? Relational = null);
/// 币种卡片：币种（汇率新的在前）、未结清客户分录数、供应商分录数、银行账户数。
public sealed record CurrencyCardData(CurrencyView Currency, int OpenCustomer, int OpenVendor, int Banks);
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
/// 核销单：往来方、过账日期、摘要、核销分录、要核销到的分录（金额空 = 剩余全部），过账后是哪次核销（Application，未过账为 0）。
public sealed record ApplicationDocView(int Id, string No, string Side, int? ContactId, string? Contact, string Date, string Memo,
    ApplicationEntryView? Entry, string Status, string? UnappliedDate, int Application, IReadOnlyList<ApplicationDocLineView> Lines,
    decimal? EntryApplied = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
/// 核销单的一行：分录、填的金额（空 = 剩余全部）、过账后实际核销到这条分录的金额。
public sealed record ApplicationDocLineView(int LineNo, int EntryNo, decimal? Amount, ApplicationEntryView? Entry, decimal? Applied);
/// 核销单上选分录用：客户 / 供应商分类账分录的单据、日期、到期日、币种、原始和剩余金额、可享付款折扣。
public sealed record ApplicationEntryView(int No, string DocType, string DocNo, string Date, string DueDate, string? Currency,
    decimal Amount, decimal Remaining, decimal RemPmtDisc, string? PmtDiscDate, bool Open);
/// 核销单「待核销」：一个往来方一个币种里还没核销完的钱（收付款、贷项通知单，Credits）和欠款（发票等，Debits），金额取绝对值；
/// Overdue = 欠款里到期日早于 asOf 的张数。
public sealed record ApplicationQueueRow(int ContactId, string Party, string? Currency, int Credits, decimal CreditAmount,
    int Debits, decimal DebitAmount, int Overdue);

public sealed record ReminderView(string No, string? IssuedNo, string Kind, string? Customer, string? Currency, string PostingDate, string DueDate,
    string Terms, int? Level, bool Issued, decimal Total, int? CustomerEntryNo, IReadOnlyList<ReminderLineView> Lines);
public sealed record ReminderLineView(string Type, int? EntryNo, string DocumentNo, string? DueDate, decimal OriginalAmount, decimal RemainingAmount,
    int Days, decimal Amount, string Description);
public sealed record PostedDocRowView(int Id, string No, string Date, int Register);
/// 账龄分析表页：往来方的分段和未清单据（界面只读）、统驭科目的总账余额。
public sealed record AgingDetailView(IReadOnlyList<GlBook.AgingRow> Rows, IReadOnlyList<AccountBalanceLine> ControlAccounts);
public sealed record AccountBalanceLine(string Account, decimal Balance);
/// 银行账户卡片（界面只读）：账户、它的分录、总账科目余额、对账单（带银行账户编号）。
public sealed record BankCardData(BankAccount Bank, IReadOnlyList<BankEntry> Entries, decimal GlBalance, IReadOnlyList<(BankRec Rec, string Bank)> Recs);
/// 银行账户列表（界面只读）：账户、按系统号的余额（原币 / 本位币）、按总账科目的核对行。
public sealed record BankListData(IReadOnlyList<BankAccount> Accounts, IReadOnlyDictionary<int, decimal> Balance, IReadOnlyDictionary<int, decimal> BalanceLcy,
    IReadOnlyList<BankCheckLine> Check);
/// 客户 / 供应商分类账分录列表（界面只读）：分录、往来方、核销情况。
public sealed record CvEntryListData(IReadOnlyList<CvEntry> Rows, IReadOnlyList<Contact> Contacts,
    IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>> Applied);
/// 客户 / 供应商分录卡片（界面只读）：分录、往来方、明细分录、按分录号的对方分录、可以核销的分录、最近一次核销号。
public sealed record CvEntryCardData(CvEntry Entry, Contact Contact, IReadOnlyList<DtlEntry> Dtl, IReadOnlyList<CvEntry> Candidates,
    IReadOnlyDictionary<int, CvEntry> Others, int Latest);
/// 明细客户 / 供应商分类账分录列表（界面只读）：明细分录、往来方、按分录号的对方分录。
public sealed record DtlEntryListData(IReadOnlyList<DtlEntry> Rows, IReadOnlyList<Contact> Contacts, IReadOnlyDictionary<int, CvEntry> Others);
/// 银行对账列表（界面只读）：对账单、各自的银行账户编号和未匹配行数。
public sealed record BankRecListData(IReadOnlyList<BankRec> Recs, IReadOnlyDictionary<BankRec, string> BankOf, IReadOnlyDictionary<BankRec, int> Unmatched);
/// 银行对账卡片（界面只读）：对账单、银行账户、过账会被拒绝的原因、每行差额、行引用的客户 / 供应商分录和银行分录、
/// 「gl」行的科目名称（按科目代码）、未对账的银行分录、对账单日期的账面余额。
public sealed record BankRecCardData(BankRec Rec, BankAccount Bank, IReadOnlyList<string> Errors, IReadOnlyDictionary<BankRecLine, decimal> LineDiff,
    IReadOnlyDictionary<(CvSide, int), CvEntry> Cv, IReadOnlyDictionary<int, BankEntry> BankEntries, IReadOnlyDictionary<string, string?> GlAccounts,
    IReadOnlyList<BankEntry> OpenEntries, decimal BookBalance);
/// 客户 / 供应商卡片（界面只读）：往来方、工作日期、统计、分录条数、账龄行、已发出的催款单 / 财务费用通知单数、默认部门 / 项目、本位币，
/// 卡片字段用到的过账组（含科目名和付款折扣等科目代码）、付款条件、销售员 / 采购员、收单方、付款方式、承运商、催款条件、财务费用条件、
/// 运输方式、财政状况，以及各代码表的「代码 说明」（按代码表名）。
public sealed record PartyCardData(Contact Contact, DateTime AsOf, GlBook.CvStats Stats, int EntryCount, int OpenCount, int DtlCount, GlBook.AgingRow? Aging,
    int RemindersIssued, int FinChargesIssued, string? Dept, string? Project, string CompanyCurrency,
    PartyGroup? Group, string GroupAccount, IReadOnlyDictionary<int, string?> AccountCodes, PaymentTerms? Terms, Salesperson? Person, Contact? BillTo,
    PaymentMethod? Method, ShippingAgent? Agent, ReminderTerms? Reminder, FinChargeTerms? FinCharge, GroupCode? Shipment, FiscalPosition? FiscalPosition,
    IReadOnlyDictionary<string, string> Lookups);
/// 客户 / 供应商列表（界面只读）：工作日期、往来方和统计。
public sealed record PartyListData(DateTime AsOf, IReadOnlyList<(Contact Contact, GlBook.CvStats Stats)> Rows);
/// 客户 / 供应商列表的一页：这一页的往来方和统计、符合筛选的总数。
public sealed record PartyListPageData(DateTime AsOf, IReadOnlyList<(Contact Contact, GlBook.CvStats Stats)> Rows, int Total);
/// 币种页（界面只读）：本位币、币种、按币种代码的汇率和（未结客户分录数, 未结供应商分录数, 银行账户数）、名称表。
public sealed record CurrencyPageData(string BaseCurrency, List<Currency> Currencies, IReadOnlyDictionary<string, List<ExchRate>> Rates,
    IReadOnlyDictionary<string, (int OpenCustomer, int OpenVendor, int Banks)> Counts, NamesView Names);
/// 往来对账单页（界面只读）：往来方、每个币种一张对账单。
public sealed record StatementData(Contact? Contact, List<GlBook.Statement> Statements);
public sealed record BankCheckLine(string Account, decimal GlBalance, decimal BankLcy);
/// 银行账户分类账分录列表（界面只读）：分录、银行账户编号下拉、按分录号的银行账户编号、同笔过账的客户 / 供应商分录、它们的核销情况。
public sealed record BankEntryListData(IReadOnlyList<BankEntry> Rows, IReadOnlyList<string> BankCodes, IReadOnlyDictionary<int, string> BankOf,
    IReadOnlyDictionary<int, IReadOnlyList<CvEntry>> CvOf, IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>> Applied);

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
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || L.Norm(side) == "Customer";

    static string ReadPerm(CvSide side) => side == CvSide.Customer ? Permissions.ArRead : Permissions.ApRead;
    static string ApplyPerm(CvSide side) => side == CvSide.Customer ? Permissions.ArApply : Permissions.ApApply;

    // ---------- 币种 / 汇率 ----------

    public IReadOnlyList<CurrencyView> Currencies(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.Currencies.Select(x => new CurrencyView(x.Id, x.Code, x.Description, x.Decimals,
            gl.M.Code(x.UnrealizedGainsAccId), gl.M.Code(x.RealizedGainsAccId), gl.M.Code(x.UnrealizedLossesAccId), gl.M.Code(x.RealizedLossesAccId),
            gl.M.ExchRates.OfCurrency(x.Code).Select(r => RateView(c, r)).ToList())).ToList());

    public string PutCurrency(Caller c, string code, CurrencyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.FinanceCurrencySaved,
            gl => FinanceOps.PutCurrency(gl.M, code, r).Code, v => v);

    public IReadOnlyList<ExchRateView> PutRates(Caller c, string code, List<ExchRateReq> r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceExchangeRatesSaved,
            gl => FinanceOps.PutRates(gl.M, code, r).Select(x => RateView(c, x)).ToList(), _ => code);

    ExchRateView RateView(Caller c, ExchRate r) => new(D(r.StartingDate), r.Rate, r.AdjustmentRate,
        r.UpdatedAtUtc is DateTime u ? exec.ToBookTime(c.BookId, u).ToString("yyyy-MM-dd HH:mm") : null, r.Text(),
        r.StartingDate, r.Auto, r.Hand, r.Provider, r.Pair.Amount, r.Pair.Relational,
        r.AutoPair?.Amount, r.AutoPair?.Relational, r.HandPair?.Amount, r.HandPair?.Relational);

    /// 清掉一天的手工值，改用自动下载值。
    public ExchRateView ClearManualRate(Caller c, string code, DateTime date) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceExchangeRatesSaved,
            gl => RateView(c, FinanceOps.ClearManualRate(gl.M, code, date)), _ => code);

    /// 删掉一天的汇率（手工值、自动下载值一起）；那天起用之前最近一天的。
    public ExchRateView DeleteRate(Caller c, string code, DateTime date) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceExchangeRatesSaved,
            gl => RateView(c, FinanceOps.DeleteRate(gl.M, code, date)), _ => L.T("{0} {1:yyyy-MM-dd} deleted", code, date));

    /// 币种汇率页（界面只读）：每个外币在这一天生效的汇率（这天或之前最近的一行），没有就空着。
    public RateBoardData RateBoard(Caller c, DateTime date) =>
        exec.Read(c, Permissions.SettingsRead, gl => new RateBoardData(gl.Company.Currency, date.Date, gl.M.Currencies.Select(x =>
        {
            var r = gl.M.ExchRates.LatestOnOrBefore(x.Code, date.Date);
            var v = r == null ? null : RateView(c, r);
            return new RateBoardRow(x.Code, x.Description, r?.Rate, r?.StartingDate, v?.UpdatedAt, v?.Source, r?.Pair.Amount, r?.Pair.Relational);
        }).ToList()));

    /// 币种卡片（界面只读）：币种字段和科目代码、历史汇率（生效日期新的在前）、未结清客户 / 供应商分录数、银行账户数。
    public CurrencyCardData CurrencyCard(Caller c, string code) =>
        exec.Read(c, Permissions.SettingsRead, gl =>
        {
            var x = gl.M.Currencies.FirstOrDefault(y => y.Code == code) ?? throw new ArgumentException(L.T("Currency not found: {0}", code));
            var view = new CurrencyView(x.Id, x.Code, x.Description, x.Decimals,
                gl.M.Code(x.UnrealizedGainsAccId), gl.M.Code(x.RealizedGainsAccId), gl.M.Code(x.UnrealizedLossesAccId), gl.M.Code(x.RealizedLossesAccId),
                gl.M.ExchRates.OfCurrency(x.Code).OrderByDescending(r => r.StartingDate).Select(r => RateView(c, r)).ToList());
            return new CurrencyCardData(view,
                gl.CvEntries.CountOpen(x.Code, CvSide.Customer),
                gl.CvEntries.CountOpen(x.Code, CvSide.Vendor),
                gl.M.BankAccounts.Count(b => b.Currency == x.Code));
        });

    // ---------- 平行币种 ----------

    public IReadOnlyList<ParallelCurrencyView> ParallelCurrencies(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.ParallelCurrencies.Select(p => Parallel(gl, p)).ToList());

    /// Adding one gives the whole history its amounts in it (translated, rounding lines, closings): it cannot be taken out again.
    public ParallelCurrencyView AddParallelCurrency(Caller c, ParallelCurrencyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceParallelCurrencyAdded,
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
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinancePaymentTermsSaved,
            gl => Snapshot.Copy(FinanceOps.PutPaymentTerms(gl.M, code, r)), v => v.Code);

    public IReadOnlyList<ReminderTerms> ReminderTerms(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.M.ReminderTermsList));

    public ReminderTerms PutReminderTerms(Caller c, string code, ReminderTermsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceReminderTermsSaved,
            gl => Snapshot.Copy(FinanceOps.PutReminderTerms(gl.M, code, r)), v => v.Code);

    public IReadOnlyList<FinChargeTerms> FinChargeTerms(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.M.FinChargeTermsList));

    public FinChargeTerms PutFinChargeTerms(Caller c, string code, FinChargeTermsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceFinanceChargeTermsSaved,
            gl => Snapshot.Copy(FinanceOps.PutFinChargeTerms(gl.M, code, r)), v => v.Code);

    public PaymentToleranceView SetPaymentTolerance(Caller c, PaymentToleranceReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinancePaymentToleranceChanged, gl =>
        {
            FinanceOps.SetTolerance(gl.M, r);
            return new PaymentToleranceView(gl.M.PaymentTolerancePct, gl.M.MaxPaymentTolerance);
        }, v => $"{v.Percent}% / {v.MaxAmount}");

    public PartyGroup PutCustomerPostingGroup(Caller c, PartyGroupFullReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceCustomerPostingGroupSaved,
            gl =>
            {
                gl.RequireKind(r.Account, AccKind.Receivable, L.T("Receivables account of the customer posting group"));
                return Snapshot.Copy(FinanceOps.PutGroup(gl.M, true, r));
            }, v => v.Code);

    public PartyGroup PutVendorPostingGroup(Caller c, PartyGroupFullReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceVendorPostingGroupSaved,
            gl =>
            {
                gl.RequireKind(r.Account, AccKind.Payable, L.T("Payables account of the vendor posting group"));
                return Snapshot.Copy(FinanceOps.PutGroup(gl.M, false, r));
            }, v => v.Code);

    public PartyView SetPartyFinance(Caller c, string name, PartyFinanceReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.FinancePartyFinanceChanged, gl =>
        {
            var x = gl.M.Contacts.ByName(name) ?? throw new ArgumentException(L.T("Customer/vendor not found: {0}", name));
            FinanceOps.SetFinance(gl.M, x, r);
            return Party(gl, x, x.IsCustomer ? CvSide.Customer : CvSide.Vendor);
        }, v => $"{v.Code} {v.Name}");

    // ---------- 客户 / 供应商 ----------

    public IReadOnlyList<PartyView> Parties(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).Select(x => Party(gl, x, side)).ToList());

    public IReadOnlyList<CvEntryView> LedgerEntries(Caller c, CvSide side, string? name, bool? open, DateTime? from, DateTime? to) =>
        exec.Read(c, ReadPerm(side), gl => (name == null ? gl.CvOf(side)
                // 按名称筛时只取这些往来方自己的分录（数据库里不必读整个分类账）。
                : gl.M.Contacts.AllByName(name).SelectMany(x => gl.CvEntries.OfParty(side, x.Id)).OrderBy(e => e.No))
            .Where(e => (open == null || e.Open == open)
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
            gl.DtlEntries.OfSide(side).Where(x => (entry == null || x.EntryNo == entry)).Select(x => LedgerViews.Dtl(gl, x)).ToList());

    public UnapplyView Unapply(Caller c, CvSide side, int no, UnapplyReq? r) =>
        exec.Write(c, ApplyPerm(side), ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceApplicationUnapplied,
            gl => new UnapplyView(gl.Unapply(side, no, r), LedgerViews.Cv(gl, gl.Cv(side, no))), v => $"{side} #{no} application {v.UnappliedApplication}");

    public PreviewView UnapplyPreview(Caller c, CvSide side, int no, UnapplyReq? r) =>
        exec.Read(c, ReadPerm(side), gl => LedgerViews.Preview(gl, gl.DryRun(L.T("Unapply (entry #{0})", no), () => gl.Unapply(side, no, r))));

    public AgingView Aging(Caller c, CvSide side, DateTime? asOf, int? periodDays) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var asOfDate = asOf ?? gl.Today();
            var rows = gl.Aging(side, asOfDate, periodDays ?? 30);
            var days = periodDays ?? 30;
            return new AgingView(D(asOfDate), days,
                [L.T("Not yet due"), L.T("1-{0} days", days), L.T("{0}-{1} days", days + 1, 2 * days), L.T("{0}-{1} days", 2 * days + 1, 3 * days), L.T("Over {0} days", 3 * days)],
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
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArApply : Permissions.ApApply, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceApplicationPosted, gl =>
        {
            var app = gl.PostApplication(r);
            var side = CvText.ParseSide(r.Side);
            return new ApplicationView(app, gl.DtlEntries.OfApplication(side, app).Select(x => LedgerViews.Dtl(gl, x)).ToList());
        }, v => $"#{r.EntryNo} application {v.Application}");

    public PreviewView ApplyPreview(Caller c, ApplyReq r) =>
        exec.Read(c, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead,
            gl => LedgerViews.Preview(gl, gl.DryRun(L.T("Application entry #{0}", r.EntryNo), () => gl.PostApplication(r))));

    // ---------- 核销单 ----------

    /// 这一边的核销单（新的在前）。
    public IReadOnlyList<ApplicationDocView> ApplicationDocs(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => gl.M.ApplicationDocs.OfSide(side)
            .OrderByDescending(d => d.Date).ThenByDescending(d => d.No).Select(d => AppDoc(gl, d)).ToList());

    /// 一张核销单；读之前先看它是哪一边的，再按那一边的权限读。
    public ApplicationDocView ApplicationDoc(Caller c, string no)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => AppDoc(gl, ApplicationDocOps.Find(gl.M, no)));
    }

    CvSide AppDocSide(Caller c, string no) => exec.Read(c, Permissions.BooksRead, gl => ApplicationDocOps.Find(gl.M, no).Side);

    /// 存草稿：no 空时新建。保存时只拒绝存不下的；往来方、核销分录和金额过账时才查。
    public ApplicationDocView SaveApplicationDoc(Caller c, string? no, ApplicationDocReq r) =>
        exec.Write(c, ApplyPerm(CvText.ParseSide(r.Side)), ApprovalRequirement.Exempt(L.T("Application draft")), AuditAction.FinanceApplicationDocSaved,
            gl => AppDoc(gl, ApplicationDocOps.Save(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteApplicationDoc(Caller c, string no) =>
        exec.Write(c, ApplyPerm(AppDocSide(c, no)), ApprovalRequirement.Exempt(L.T("Application draft")), AuditAction.FinanceApplicationDocDeleted,
            gl => new DeletedView<string>(ApplicationDocOps.Delete(gl.M, no).No), v => v.Deleted);

    /// 过账核销单：和直接核销同一个过账（GlBook.PostApplication）、同样的权限、审批情形和审计动作。
    public ApplicationDocView PostApplicationDoc(Caller c, string no) =>
        exec.Write(c, ApplyPerm(AppDocSide(c, no)), ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceApplicationPosted,
            gl => AppDoc(gl, ApplicationDocOps.Post(gl, no)), v => $"{v.No} #{v.Entry?.No} application {v.Application}");

    /// 撤销核销单的核销：和直接撤销同一个撤销（GlBook.Unapply）、同样的权限、审批情形和审计动作；单据留着，状态改成已撤销。
    public ApplicationDocView UnapplyApplicationDoc(Caller c, string no, ApplicationDocUnapplyReq? r) =>
        exec.Write(c, ApplyPerm(AppDocSide(c, no)), ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceApplicationUnapplied,
            gl => AppDoc(gl, ApplicationDocOps.Unapply(gl, no, r)), v => $"{v.No} #{v.Entry?.No} application {v.Application}");

    /// 核销单「过账」前的预览：算出过账会写的分录，不保存。
    public PostingPreview ApplicationDocPostingPreview(Caller c, string no, string title)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => gl.DryRun(title, () => gl.PostApplication(ApplicationDocOps.PostReq(gl, no))));
    }

    /// 核销单「撤销核销」前的预览：算出撤销会写的分录，不保存。
    public PostingPreview ApplicationDocUnapplyPreview(Caller c, string no, DateTime? date, string title)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => gl.DryRun(title, () =>
        {
            var (s, entryNo) = ApplicationDocOps.UnapplyTarget(gl, no);
            return gl.Unapply(s, entryNo, new UnapplyReq(date));
        }));
    }

    /// 一个往来方未结清的分录（核销单上选核销分录和要核销的分录用），日期早的在前。
    public IReadOnlyList<ApplicationEntryView> ApplicationEntries(Caller c, CvSide side, int contactId) =>
        exec.Read(c, ReadPerm(side), gl => gl.CvOf(side).Where(e => e.ContactId == contactId && e.Open)
            .OrderBy(e => e.Date).ThenBy(e => e.No).Select(AppEntry).ToList());

    /// 核销单「待核销」清单：每个往来方每个币种，有没核销完的钱（客户为负、供应商为正的未结清分录）的才列出。
    public IReadOnlyList<ApplicationQueueRow> ApplicationQueue(Caller c, CvSide side, DateTime asOf) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var money = side == CvSide.Customer ? -1 : 1;
            return gl.CvOf(side).Where(e => e.Open).GroupBy(e => (e.ContactId, e.Currency))
                .Select(g =>
                {
                    var cr = g.Where(e => Math.Sign(e.Amount) == money).ToList();
                    var dr = g.Where(e => Math.Sign(e.Amount) == -money).ToList();
                    return new ApplicationQueueRow(g.Key.ContactId, gl.M.ContactById(g.Key.ContactId)?.Name ?? $"#{g.Key.ContactId}",
                        g.Key.Currency == "" ? null : g.Key.Currency, cr.Count, Math.Abs(cr.Sum(e => e.Remaining)),
                        dr.Count, Math.Abs(dr.Sum(e => e.Remaining)), dr.Count(e => e.DueDate < asOf.Date));
                })
                .Where(r => r.Credits > 0).OrderByDescending(r => r.Debits > 0).ThenBy(r => r.Party).ToList();
        });

    /// 这一边由核销单过账的核销：核销号 → 核销单编号（分录卡片上显示单号用）。
    public IReadOnlyDictionary<int, string> ApplicationDocNos(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => (IReadOnlyDictionary<int, string>)gl.M.ApplicationDocs.ScanAll()
            .Where(d => d.Side == side && d.Status != ApplicationDocStatus.Open && d.ApplicationNo != 0)
            .GroupBy(d => d.ApplicationNo).ToDictionary(g => g.Key, g => g.First().No));

    internal static ApplicationEntryView AppEntry(CvEntry e) => new(e.No, e.DocType.Text(), e.DocNo, D(e.Date), D(e.DueDate),
        e.Currency == "" ? null : e.Currency, e.Amount, e.Remaining, e.RemPmtDiscPossible, D(e.PmtDiscDate), e.Open);

    static ApplicationDocView AppDoc(GlBook gl, ApplicationDoc d)
    {
        ApplicationEntryView? E(int no) => no != 0 && gl.CvOrNull(d.Side, no) is { } e ? AppEntry(e) : null;
        decimal? Applied(int no) => d.ApplicationNo == 0 || gl.CvOrNull(d.Side, no) is not { } e ? null
            : Math.Abs(gl.DtlOf(e).Where(x => x.Type == DtlType.Application && x.ApplicationNo == d.ApplicationNo && x.UnappliedByNo != x.No).Sum(x => x.Amount));
        return new ApplicationDocView(d.Id, d.No, d.Side == CvSide.Customer ? "customer" : "vendor", d.ContactId == 0 ? null : d.ContactId,
            d.ContactId == 0 ? null : gl.M.ContactById(d.ContactId)?.Name, D(d.Date), d.Memo, E(d.EntryNo), d.Status.StatusText(), D(d.UnappliedDate),
            d.ApplicationNo, d.Lines.Select(l => new ApplicationDocLineView(l.LineNo, l.EntryNo, l.Amount, E(l.EntryNo), Applied(l.EntryNo))).ToList(),
            d.EntryNo == 0 ? null : Applied(d.EntryNo)) with { Version = d.Version };
    }

    public PreviewView PaymentPreview(Caller c, WhtPaymentReq r) =>
        exec.Read(c, Permissions.GlRead, gl => LedgerViews.Preview(gl, gl.DryRun(L.T("Payment {0}", r.Invoice), () => gl.PostPayment(r))));

    // ---------- 催款单 / 财务费用通知单 ----------

    public IReadOnlyList<ReminderView> Reminders(Caller c) =>
        exec.Read(c, Permissions.ArRead, gl => gl.Reminders.ScanAll().Select(r => Reminder(gl, r)).ToList());

    public IReadOnlyList<ReminderView> CreateReminders(Caller c, CreateRemindersReq r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt(L.T("Reminders and interest")), AuditAction.FinanceRemindersCreated,
            gl => gl.CreateReminders(r).Select(x => Reminder(gl, x)).ToList(), v => string.Join(", ", v.Select(x => x.No)));

    public IReadOnlyList<ReminderView> FinChargeMemos(Caller c) =>
        exec.Read(c, Permissions.ArRead, gl => gl.FinChargeMemos.ScanAll().Select(r => Reminder(gl, r)).ToList());

    public IReadOnlyList<ReminderView> CreateFinChargeMemos(Caller c, CreateRemindersReq r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt(L.T("Reminders and interest")), AuditAction.FinanceFinanceChargeMemosCreated,
            gl => gl.CreateFinChargeMemos(r).Select(x => Reminder(gl, x)).ToList(), v => string.Join(", ", v.Select(x => x.No)));

    /// 发出催款单或财务费用通知单（两种单据同一个编号序列里找）。
    public ReminderView Issue(Caller c, string no, IssueReq? r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt(L.T("Reminders and interest")), AuditAction.FinanceReminderIssued,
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
            gl => LedgerViews.Preview(gl, gl.DryRun(L.T("Receipt/payment {0}", r.Contact), () => gl.PostDirectPayment(r))));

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
        exec.Write(c, Permissions.BankWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.FinanceBankAccountSaved, gl =>
        {
            var b = FinanceOps.PutBank(gl, code, r);
            return new BankCodeView(b.Id, b.Code, b.Name);
        }, v => v.Code);

    public BankCodeView RenameBankCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.BankWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.FinanceBankAccountCodeChanged, gl =>
        {
            var b = FinanceOps.RenameBankCode(gl, id, r.Code);
            return new BankCodeView(b.Id, b.Code, b.Name);
        }, v => $"#{v.Id} {v.Code}");

    public string PutBankGroup(Caller c, BankGroupReq r) =>
        exec.Write(c, Permissions.BankWrite, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceBankPostingGroupSaved,
            gl =>
            {
                gl.RequireKind(r.Account, AccKind.Bank, L.T("Account of the bank account posting group"));
                return FinanceOps.PutBankGroup(gl.M, r).Code;
            }, v => v);

    public IReadOnlyList<BankEntryView> BankEntries(Caller c, string? bank, bool? open) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var bankId = bank == null ? (int?)null : gl.Bank(bank).Id;
            return gl.BankEntries.Filter(bankId, open, null, null, null, null)
                .Select(e => LedgerViews.Bank(gl, e)).ToList();
        });

    public IReadOnlyList<BankRecView> BankRecs(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => gl.BankRecs.ScanAll().Select(r => Rec(gl, r)).ToList());

    public BankRecView NewRec(Caller c, BankRecReq r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceBankRecCreated,
            gl => Rec(gl, gl.NewRec(r)), v => $"{v.Bank} {v.StatementNo}");

    public BankRecView BankRec(Caller c, string bank, string no) =>
        exec.Read(c, Permissions.BankRead, gl => Rec(gl, gl.Rec(bank, no)));

    public BankRecView UpdateRec(Caller c, string bank, string no, BankRecReq r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceBankRecChanged, gl =>
        {
            var rec = gl.Rec(bank, no);
            if (rec.Posted) throw new ArgumentException(L.T("The bank statement is posted"));
            if (r.StatementDate is { } sd) rec.StatementDate = sd;
            if (r.EndingBalance is { } eb) rec.EndingBalance = eb;
            return Rec(gl, rec);
        }, v => $"{v.Bank} {v.StatementNo}");

    /// 导入对账单行（正文是 CSV 或 JSON）。
    public BankRecView ImportStatement(Caller c, string bank, string no, string body) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceBankRecImported,
            gl => Rec(gl, gl.ImportStatement(bank, no, body)), v => $"{v.Bank} {v.StatementNo} ({v.Lines.Count} lines)");

    public BankMatchView Match(Caller c, string bank, string no, MatchReq? r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceBankRecMatched, gl =>
        {
            var rec = gl.Rec(bank, no);
            var n = rec.Type == BankRecType.BankRec ? gl.MatchBankRec(bank, no, r ?? new()) : gl.MatchPaymentRec(bank, no);
            return new BankMatchView(n, Rec(gl, rec));
        }, v => $"{bank} {no} ({v.Matched} matched)");

    public BankRecView MatchLine(Caller c, string bank, string no, int line, ManualMatchReq r) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceBankRecLineMatched, gl =>
        {
            gl.MatchLine(bank, no, line, r);
            return Rec(gl, gl.Rec(bank, no));
        }, _ => $"{bank} {no} line {line}");

    public PreviewView RecPreview(Caller c, string bank, string no) =>
        exec.Read(c, Permissions.BankRead, gl => LedgerViews.Preview(gl, gl.DryRun(L.T("Post bank statement {0} {1}", bank, no), () => gl.PostRec(bank, no))));

    public BankRecView PostRec(Caller c, string bank, string no) =>
        exec.Write(c, Permissions.BankReconcile, ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceBankRecPosted,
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
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Period-end exchange rate adjustment")), AuditAction.FinanceExchangeRatesAdjusted,
            gl => Snapshot.CopyAll(gl.AdjustExchRates(r)), v => string.Join(", ", v.Select(x => x.DocNo).Distinct()));

    public IReadOnlyList<ExchAdjRegister> ExchAdjRegisters(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => Snapshot.CopyAll(gl.ExchAdjRegisters.ScanAll().ToList()));

    // ---------- 界面 ----------

    /// 金额显示几位小数：本位币（空代码）和每个币种。
    public IReadOnlyDictionary<string, int> CurrencyDecimals(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            var d = new Dictionary<string, int> { [""] = gl.DecimalsOf("") };
            foreach (var x in gl.M.Currencies) d[x.Code] = gl.DecimalsOf(x.Code);
            return (IReadOnlyDictionary<string, int>)d;
        });

    /// 账龄分析表页：每个往来方的分段和未清单据（界面只读），以及统驭科目截至当天的总账余额。
    public AgingDetailView AgingDetail(Caller c, CvSide side, DateTime asOf, int days) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var groups = side == CvSide.Customer ? gl.M.CustomerGroups : gl.M.VendorGroups;
            var accs = groups.Select(g => g.AccountId).Distinct().ToList();
            return new AgingDetailView(gl.Aging(side, asOf, days),
                accs.Select(a => new AccountBalanceLine(gl.M.AccLabel(a), gl.Entries.Balance(a, asOf))).ToList());
        });

    /// 银行账户卡片：按系统号或编号找；没有时为 null（界面只读）。
    public BankCardData? BankCard(Caller c, string code) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var b = (int.TryParse(code, out var bid) ? gl.M.BankById(bid) : null) ?? gl.M.BankAccounts.FirstOrDefault(x => x.Code == code);
            if (b == null) return null;
            return new BankCardData(b, gl.BankEntries.OfAccount(b.Id).ToList(),
                gl.Entries.Balance(b.AccountId),
                gl.BankRecs.OfBankAccount(b.Id).OrderByDescending(r => r.StatementDate).Select(r => (r, gl.BankCodeOf(r))).ToList());
        });

    /// 银行账户列表：账户、余额（原币 / 本位币），按总账科目核对（科目、总账余额、银行分录本位币合计）。
    public BankListData BankList(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => new BankListData(gl.M.BankAccounts.ToList(),
            gl.M.BankAccounts.ToDictionary(b => (int)b.Id, b => gl.BankBalance(b.Id)),
            gl.M.BankAccounts.ToDictionary(b => (int)b.Id, b => gl.BankBalanceLcy(b.Id)),
            gl.M.BankAccounts.GroupBy(b => b.AccountId).Select(g => new BankCheckLine(gl.M.AccLabel(g.Key),
                gl.Entries.Balance(g.Key), g.Sum(b => gl.BankBalanceLcy(b.Id)))).ToList()));

    /// 银行账户分类账分录列表：筛选后的分录（新的在前），各分录的银行账户编号、同笔过账的客户 / 供应商分录及其核销情况。
    public BankEntryListData BankEntryList(Caller c, string? bank, bool openOnly, DateTime? from, DateTime? to, string? docNo, DateTime? docDate) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var bankFilterId = bank == null ? (int?)null : gl.M.BankAccounts.FirstOrDefault(b => b.Code == bank || b.Id.ToString() == bank)?.Id;
            var rows = gl.BankEntries.Filter(bankFilterId, openOnly ? true : null, from, to, docNo, docDate)
                .OrderByDescending(e => e.No).ToList();
            var cv = rows.ToDictionary(e => e.No, e => (IReadOnlyList<CvEntry>)gl.CvOfBank(e).ToList());
            var applied = cv.Values.SelectMany(x => x).DistinctBy(e => (e.Side, e.No))
                .ToDictionary(e => (e.Side, e.No), e => (IReadOnlyList<AppliedPart>)gl.AppliedOf(e).ToList());
            return new BankEntryListData(rows, gl.M.BankAccounts.Select(b => b.Code).ToList(), rows.ToDictionary(e => e.No, gl.BankCodeOf), cv, applied);
        });

    /// 客户 / 供应商分类账分录列表：这一边的全部分录（新的在前，界面只读）、这一边的往来方、各分录的核销情况。
    public CvEntryListData CvEntryList(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var rows = gl.CvOf(side).OrderByDescending(e => e.No).ToList();
            return new CvEntryListData(rows, (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList(),
                rows.ToDictionary(e => (e.Side, e.No), e => (IReadOnlyList<AppliedPart>)gl.AppliedOf(e).ToList()));
        });

    /// 客户 / 供应商分录卡片：分录、往来方、明细分录、对方分录、可以核销的分录、最近一次核销号；没有时为 null（界面只读）。
    public CvEntryCardData? CvEntryCard(Caller c, CvSide side, int no) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var e = gl.CvOf(side).FirstOrDefault(x => x.No == no);
            if (e == null) return null;
            var dtl = gl.DtlOf(e);
            var candidates = gl.CvOf(side).Where(x => x.ContactId == e.ContactId && x.Open && x != e && x.Currency == e.Currency
                && Math.Sign(x.Remaining) == -Math.Sign(e.Remaining)).OrderBy(x => x.DueDate).ToList();
            var others = new Dictionary<int, CvEntry>();
            foreach (var x in dtl.Where(x => x.AppliedEntryNo != 0))
                if (gl.CvOrNull(side, x.AppliedEntryNo) is { } o) others[x.AppliedEntryNo] = o;
            return new CvEntryCardData(e, gl.M.ContactById(e.ContactId)!, dtl, candidates, others, gl.LatestApplication(e));
        });

    /// 明细客户 / 供应商分类账分录列表：这一边的明细分录（新的在前，界面只读）、往来方、按分录号的对方分录。
    public DtlEntryListData DtlEntryList(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var rows = gl.DtlEntries.OfSide(side).OrderByDescending(x => x.No).ToList();
            var others = new Dictionary<int, CvEntry>();
            foreach (var x in rows.Where(x => x.AppliedEntryNo != 0))
                if (!others.ContainsKey(x.AppliedEntryNo) && gl.CvOrNull(side, x.AppliedEntryNo) is { } o) others[x.AppliedEntryNo] = o;
            return new DtlEntryListData(rows, gl.M.Contacts.ScanAll().ToList(), others);
        });

    /// 银行对账列表：对账单（未过账的在前、新的在前，界面只读）、各对账单的银行账户编号和未匹配行数。
    public BankRecListData BankRecList(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var recs = gl.BankRecs.ScanAll().OrderBy(r => r.Posted).ThenByDescending(r => r.StatementDate).ToList();
            return new BankRecListData(recs,
                recs.ToDictionary(r => r, r => gl.BankCodeOf(r)),
                recs.ToDictionary(r => r, r => r.Lines.Count(l => gl.LineDifference(r, l) != 0)));
        });

    /// 银行对账卡片：按银行账户编号（或系统号）和对账单号找；没有时为 null（界面只读）。
    public BankRecCardData? BankRecCard(Caller c, string bank, string no) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var rec = gl.BankRecs.OfStatementNo(no).FirstOrDefault(r => gl.BankCodeOf(r) == bank || r.BankAccountId.ToString() == bank);
            if (rec == null) return null;
            var cv = new Dictionary<(CvSide, int), CvEntry>();
            var bankEntries = new Dictionary<int, BankEntry>();
            var pay = rec.Type == BankRecType.PaymentRec;
            foreach (var l in rec.Lines)
            {
                var side = l.AccountType == "vendor" ? CvSide.Vendor : CvSide.Customer;
                if (pay) foreach (var n in l.AppliesTo) cv[(side, n)] = gl.Cv(side, n);
                else foreach (var n in l.BankEntryNos) bankEntries[n] = gl.BankEntries.Get(n);
            }
            var glAccounts = rec.Lines.Where(l => l.AccountType == "gl").Select(l => l.AccountNo).Distinct()
                .ToDictionary(code => code, code => gl.M.Accounts.FirstOrDefault(a => a.Code == code)?.Label);
            return new BankRecCardData(rec, gl.BankById(rec.BankAccountId), rec.Posted ? new List<string>() : gl.RecErrors(rec),
                rec.Lines.ToDictionary(l => l, l => gl.LineDifference(rec, l)),
                cv, bankEntries, glAccounts,
                gl.BankEntries.OfAccount(rec.BankAccountId).Where(e => e.Open && !e.Reversed && e.StatementStatus == BankStmtStatus.Open && e.Amount != 0).ToList(),
                gl.BankBalance(rec.BankAccountId, rec.StatementDate));
        });

    /// 对账卡片上的「预览过账」：算出过账对账单会过的分录，不保存。
    public PostingPreview RecPostingPreview(Caller c, string bank, string no, string title) =>
        exec.Read(c, Permissions.BankRead, gl => gl.DryRun(title, () => gl.PostRec(bank, no)));

    /// 客户 / 供应商卡片：往来方、截至工作日期的统计和账龄、分录条数、已发出的催款单数、默认维度，
    /// 以及卡片字段要显示的过账组、条件、销售员、付款方式、承运商等和各代码表的「代码 说明」（界面只读）；没有时为 null。
    public PartyCardData? PartyCardDetail(Caller c, CvSide side, int id) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var m = gl.M;
            if (m.ContactById(id) is not { } x) return null;
            var asOf = gl.WorkDate;
            var cust = side == CvSide.Customer;
            var s = cust ? x.Cust : x.Vend;
            var groupCode = cust ? x.CustomerGroup : x.VendorGroup;
            var group = (cust ? m.CustomerGroups : m.VendorGroups).FirstOrDefault(g => g.Code == groupCode);
            string Lk(List<GroupCode> list, string code) =>
                code == "" ? "" : list.FirstOrDefault(g => g.Code == code) is { } g && g.Description != "" ? $"{g.Code} {g.Description}" : code;
            var entries = gl.CvOf(side).Where(e => e.ContactId == x.Id).ToList();
            var dims = gl.ContactDims.Get(x.Id);
            var accCodes = new Dictionary<int, string?>();
            if (group != null)
                foreach (var a in new[] { group.PmtDiscDebitAccId, group.PmtDiscCreditAccId, group.PmtTolDebitAccId, group.PmtTolCreditAccId, group.InterestAccId, group.AddFeeAccId })
                    accCodes[a] = m.Code(a);
            var agent = m.ShippingAgents.FirstOrDefault(a => a.Code == s.ShippingAgent);
            return new PartyCardData(x, asOf, gl.Stats(side, x.Id, asOf), entries.Count, entries.Count(e => e.Open),
                gl.DtlEntries.CountOfParty(side, x.Id), gl.Aging(side, asOf).FirstOrDefault(r => r.Contact.Id == x.Id),
                gl.Reminders.CountIssuedOfContact(x.Id), gl.FinChargeMemos.CountIssuedOfContact(x.Id),
                dims.Dept, dims.Project, m.Company.Currency,
                group, group == null ? "" : m.AccLabel(group.AccountId), accCodes,
                m.PaymentTermsList.FirstOrDefault(t => t.Code == x.PaymentTerms), m.Salespeople.FirstOrDefault(p => p.Code == s.PersonCode),
                s.BillPayToNo == "" ? null : m.Contacts.ScanAll().FirstOrDefault(o => (cust ? o.Cust.No : o.Vend.No) == s.BillPayToNo),
                m.PaymentMethods.FirstOrDefault(p => p.Code == s.PaymentMethod), agent,
                m.ReminderTermsList.FirstOrDefault(t => t.Code == x.ReminderTerms), m.FinChargeTermsList.FirstOrDefault(t => t.Code == x.FinChargeTerms),
                m.ShipmentMethods.FirstOrDefault(g => g.Code == s.ShipmentMethod), m.FiscalPositionById(x.FiscalPositionId),
                new Dictionary<string, string>
                {
                    [L.T("Responsibility center")] = Lk(m.ResponsibilityCenters, s.ResponsibilityCenter), [L.T("Service zone")] = Lk(m.ServiceZones, s.ServiceZone),
                    [L.T("Document sending profile")] = Lk(m.DocSendingProfiles, s.DocSendingProfile), [L.T("Country/region")] = Lk(m.Countries, x.Country),
                    [L.T("Language")] = Lk(m.Languages, x.Language), [L.T("Customer price group")] = Lk(m.CustomerPriceGroups, s.PriceGroup),
                    [L.T("Customer discount group")] = Lk(m.CustomerDiscGroups, s.DiscGroup), [L.T("Base calendar")] = Lk(m.BaseCalendars, s.BaseCalendar),
                });
        });

    /// 客户 / 供应商列表：这一边的往来方（界面只读）和各自截至工作日期的统计。统计一条 SQL 汇总，不是每个往来方两条。
    public PartyListData PartyList(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var asOf = gl.WorkDate;
            var contacts = (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList();
            var stats = gl.StatsOf(side, asOf, contacts.Select(x => (int)x.Id).ToList(), all: true);
            return new PartyListData(asOf, contacts.Select(x => (x, stats[x.Id])).ToList());
        });

    /// 客户 / 供应商列表的一页：按编码或名称包含 search 筛（空 = 全部），排序 "name"（追加顺序，默认）或 "balance"（余额大的在前），
    /// 跳过 skip 个取 take 个，并给出符合条件的总数。筛选、分页在数据库里做；按余额排序时一条 SQL 汇总全部往来方的余额，再只取这一页的往来方。
    public PartyListPageData PartyListPage(Caller c, CvSide side, string? search, string? sort, int skip, int take) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var asOf = gl.WorkDate;
            var customer = side == CvSide.Customer;
            var q = search?.Trim() ?? "";
            skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 500);
            if (sort != "balance")
            {
                var (rows, total) = gl.M.Contacts.Page(customer, q, skip, take);
                var st = gl.StatsOf(side, asOf, rows.Select(x => (int)x.Id).ToList());
                return new PartyListPageData(asOf, rows.Select(x => (x, st[x.Id])).ToList(), total);
            }
            var ids = gl.M.Contacts.PartyIds(customer, q);
            var stAll = gl.StatsOf(side, asOf, ids, all: true);
            var pageIds = ids.Select((id, i) => (id, i)).OrderByDescending(t => stAll[t.id].Balance).ThenBy(t => t.i).Skip(skip).Take(take).Select(t => t.id).ToList();
            var byId = gl.M.Contacts.ByIds(pageIds).ToDictionary(x => (int)x.Id);
            return new PartyListPageData(asOf, pageIds.Select(id => (byId[id], stAll[id])).ToList(), ids.Count);
        });

    /// 这一边的往来方（客户或供应商，界面只读）。
    public IReadOnlyList<Contact> PartyContacts(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList());

    /// 往来对账单页：往来方（按系统号，没有时为 null）和它在期间内每个币种的对账单（界面只读）。
    public StatementData StatementDetail(Caller c, CvSide side, int contactId, DateTime from, DateTime to) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var contact = contactId != 0 ? gl.M.ContactById(contactId) : null;
            return new StatementData(contact, contact != null ? gl.Statements(side, contactId, from, to) : new List<GlBook.Statement>());
        });

    /// 催款单 / 财务费用通知单页：已有的单据（新的在前，界面只读）。
    public IReadOnlyList<ReminderDoc> ReminderDocs(Caller c, bool finCharge) =>
        exec.Read(c, Permissions.ArRead, gl => (finCharge ? gl.FinChargeMemos : gl.Reminders).ScanAll().OrderByDescending(r => r.PostingDate).ToList());

    /// 「预览创建」：截至这天会创建哪些催款单 / 财务费用通知单，算完退回，不保存。
    public IReadOnlyList<ReminderDoc> SuggestReminderDocs(Caller c, bool finCharge, DateTime asOf) =>
        exec.Read(c, Permissions.ArRead, gl =>
        {
            var mark = gl.MarkNow();
            try { return (IReadOnlyList<ReminderDoc>)(finCharge ? gl.CreateFinChargeMemos(new(asOf)) : gl.CreateReminders(new(asOf))).ToList(); }
            finally { gl.Rollback(mark, true); }
        });

    /// 卡片上的「预览撤销核销」：撤销最近一次核销，算出会过的分录，不保存。
    public PostingPreview UnapplyPostingPreview(Caller c, CvSide side, int no, string title) =>
        exec.Read(c, ReadPerm(side), gl => gl.DryRun(title, () => gl.Unapply(side, no, null)));

    /// 卡片上的「预览核销」：核销到这些分录，算出会过的分录，不保存。
    public PostingPreview ApplyPostingPreview(Caller c, ApplyReq r, string title) =>
        exec.Read(c, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead, gl => gl.DryRun(title, () => gl.PostApplication(r)));

    /// 币种页（界面只读）：本位币、币种、每个币种的汇率（起始日期新的在前）、未结清的客户 / 供应商分录数和银行账户数（按币种代码）、名称表（科目名）。
    public CurrencyPageData CurrencyPage(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => new CurrencyPageData(gl.Company.Currency, gl.M.Currencies.ToList(),
            gl.M.Currencies.ToDictionary(x => x.Code, x => gl.M.ExchRates.OfCurrency(x.Code).OrderByDescending(r => r.StartingDate).ToList()),
            gl.M.Currencies.ToDictionary(x => x.Code, x => (gl.CvEntries.CountOpen(x.Code, CvSide.Customer),
                gl.CvEntries.CountOpen(x.Code, CvSide.Vendor), gl.M.BankAccounts.Count(b => b.Currency == x.Code))),
            NamesView.OfSetup(gl)));

    /// 汇率调整页的行（界面只读）：截至 end 的外币余额和重估差额。
    public IReadOnlyList<ExchAdjLine> ExchAdjLines(Caller c, DateTime end) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.ExchAdjLines(new ExchAdjReq(end)));

    /// 外币重估页的清单：截止日待重估的组（运行时会过账的），和历次已过账的重估（每次每组一行），日期新的在前。
    /// 科目 = 重估差额记的科目（客户 / 供应商是控制科目的汇率重估调整科目，银行是银行科目）；对方科目 = 币种的未实现汇兑收益 / 损失科目
    /// （重估差额为正记收益）。待重估的单据号是这次运行会用的。
    public IReadOnlyList<ExchAdjListRow> ExchAdjList(Caller c, DateTime end) =>
        exec.Read(c, Permissions.SettingsRead, gl =>
        {
            var n = NamesView.OfSetup(gl);
            string Acc(int id) => id == 0 ? L.T("(Not set)") : n.Acc(id);
            string Offset(string cur, decimal valuation)
            {
                var x = gl.M.Currencies.FirstOrDefault(y => y.Code == cur);
                return Acc(x == null ? 0 : valuation >= 0 ? x.UnrealizedGainsAccId : x.UnrealizedLossesAccId);
            }
            int PostAcc(string type, int acc) => L.Norm(type) == "Bank account" ? acc : gl.InfoOf(acc).FxValuationAccountId;
            var key = end.Date;
            var run = gl.ExchAdjRegisters.RunCount(key) + 1;
            var doc = $"FXV-{key:yyyyMMdd}{(run == 1 ? "" : $"-{run}")}";
            var list = new List<ExchAdjListRow>();
            foreach (var p in gl.PendingExchAdj(new ExchAdjReq(key)))
                list.Add(new(L.T("To revalue"), doc, 0, 0, key, key, key.AddDays(1), p.AccountType, p.Group, p.Currency, p.ValuedIn, Acc(p.PostAccountId),
                    Offset(p.Currency == "" ? p.ValuedIn : p.Currency, p.Now), p.Lines.Sum(l => l.Remaining), p.Lines.Sum(l => l.RemainingLcy), p.Rate,
                    p.Now, p.Posted, p.Now - p.Posted, p.Lines.Count));
            foreach (var r in gl.ExchAdjRegisters.ScanAll().OrderByDescending(r => r.No))
                list.Add(new(L.T("Posted"), r.DocNo, r.RegisterNo, r.ReversalRegisterNo, r.PostingDate, r.EndDate, r.ReversalDate, r.AccountType, r.Group, r.Currency,
                    r.ValuedIn == "" ? gl.M.Company.Currency : r.ValuedIn, Acc(PostAcc(r.AccountType, r.AccountId)),
                    Offset(r.Currency == "" ? r.ValuedIn : r.Currency, r.AdjustedAmount), r.AdjustedBase, r.AdjustedBaseLcy, r.Rate,
                    r.AdjustedAmount, r.AdjustedAmount - r.Change, r.Change, r.Entries));
            return list;
        });

    /// 汇率调整页的「预览过账」：算出会过的分录，不保存。
    public PostingPreview ExchAdjPostingPreview(Caller c, DateTime end) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.PreviewExchAdj(new ExchAdjReq(end)));

    /// 核销情况：每条客户 / 供应商分录核销到（或被付清于）哪些分录、多少（界面只读）。
    public IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>> Applied(Caller c, CvSide side, IReadOnlyCollection<CvEntry> rows) =>
        exec.Read(c, ReadPerm(side), gl => (IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>>)
            rows.DistinctBy(e => (e.Side, e.No)).ToDictionary(e => (e.Side, e.No), e => (IReadOnlyList<AppliedPart>)gl.AppliedOf(e).ToList()));

    // ---------- 抄出只读数据 ----------

    static Contact Party(GlBook gl, string name, CvSide side) =>
        gl.M.Contacts.ScanAll().FirstOrDefault(x => x.Name == name && (side == CvSide.Customer ? x.IsCustomer : x.IsVendor))
        ?? throw new ArgumentException(L.T("{0} not found: {1}", side.Text(), name));

    static PartyView Party(GlBook gl, Contact x, CvSide side)
    {
        var s = gl.Stats(side, x.Id, DateTime.MaxValue.Date);
        return new PartyView(x.Id, x.Code, x.Name, x.Currency == "" ? null : x.Currency, x.PaymentTerms == "" ? null : x.PaymentTerms,
            x.ReminderTerms == "" ? null : x.ReminderTerms, x.FinChargeTerms == "" ? null : x.FinChargeTerms,
            side == CvSide.Customer ? x.CustomerGroup : x.VendorGroup, x.CreditLimit, x.ApplyToOldest ? L.T("Apply to the earliest") : L.T("Manually"), s.Balance, s.OpenInvoices);
    }

    static ReminderView Reminder(GlBook gl, ReminderDoc r) => new(
        r.No, r.IssuedNo == "" ? null : r.IssuedNo, r.FinCharge ? L.T("Finance charge memo") : L.T("Reminder"), gl.M.ContactById(r.ContactId)?.Name,
        r.Currency == "" ? null : r.Currency, D(r.PostingDate), D(r.DueDate), r.Terms, r.FinCharge ? null : r.Level,
        r.Issued, r.Total, r.EntryNo == 0 ? null : r.EntryNo,
        r.Lines.Select(l => new ReminderLineView(l.Type, l.EntryNo == 0 ? null : l.EntryNo, l.DocNo, D(l.DueDate),
            l.OriginalAmount, l.RemainingAmount, l.Days, l.Amount, l.Description)).ToList());

    static BankRecView Rec(GlBook gl, BankRec r) => new(
        r.Type == BankRecType.BankRec ? L.T("Bank account reconciliation") : L.T("Payment reconciliation"), r.BankAccountId, gl.BankCodeOf(r), r.StatementNo, D(r.StatementDate),
        r.BalanceLastStatement, r.EndingBalance, r.Lines.Sum(l => l.Amount), r.Posted,
        r.Posted ? [] : gl.RecErrors(r),
        r.Lines.Select(l => new BankRecLineView(l.LineNo, D(l.Date), l.Description, l.Amount, l.Reference, l.Name, l.BankEntryNos.ToList(),
            l.AccountType == "" ? null : l.AccountType, l.AccountNo == "" ? null : l.AccountNo, l.AppliesTo.ToList(),
            l.Confidence == "" ? null : l.Confidence, l.MatchRule == "" ? null : l.MatchRule, gl.LineDifference(r, l))).ToList());
}
