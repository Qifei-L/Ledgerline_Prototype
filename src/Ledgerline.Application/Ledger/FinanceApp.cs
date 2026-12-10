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
/// One row of the foreign-currency revaluation page, one row per group (account type, posting group or bank, currency, revaluation currency): to be revalued (what this run will post), or posted (RegisterNo / ReversalRegisterNo
/// are the posting records of the revaluation and the next-day reversal). Foreign-currency balance and original local currency are totals within the group; the revaluation difference is the total difference at the cut-off date at the revaluation rate, revalued is what several earlier postings before this cut-off date
/// that are still in effect, this posting = revaluation difference - revalued. ValuedIn is which currency it is revalued in (local currency or parallel currency).
public sealed record ExchAdjListRow(string Status, string Doc, int RegisterNo, int ReversalRegisterNo, DateTime Date, DateTime EndDate, DateTime ReversalDate,
    string Kind, string Group, string Currency, string ValuedIn, string Account, string OffsetAccount,
    decimal Fcy, decimal BookedLcy, decimal Rate, decimal Valuation, decimal Posted, decimal Amount, int Lines);
/// One exchange rate: effective date, mid rate (1 foreign = Rate local), adjustment rate, update time (book local time, empty for old rates), source (manual / downloaded automatically).
/// One day's exchange rate: Rate is the one in use (manual value ?? downloaded value); Auto / Hand are the two values themselves, Provider is the source of the downloaded value.
/// Two amounts (BC's rate amount / relational rate amount, stored as entered): Amount foreign = Relational local is the pair in use; Auto* / Hand* are the pairs of the downloaded value and the manual value respectively.
public sealed record ExchRateView(string StartingDate, decimal Rate, decimal AdjustmentRate, string? UpdatedAt, string Source,
    DateTime Date = default, decimal? Auto = null, decimal? Hand = null, string? Provider = null,
    decimal Amount = 1, decimal Relational = 0, decimal? AutoAmount = null, decimal? AutoRelational = null, decimal? HandAmount = null, decimal? HandRelational = null);
/// The currency rates page: local currency, view date, one row per foreign currency (the rate in force that day; Rate is empty when there is no rate; Amount foreign = Relational local are the two stored amounts).
public sealed record RateBoardData(string BaseCurrency, DateTime Date, IReadOnlyList<RateBoardRow> Rows);
public sealed record RateBoardRow(string Code, string Description, decimal? Rate, DateTime? StartingDate, string? UpdatedAt, string? Source,
    decimal? Amount = null, decimal? Relational = null);
/// The currency card: the currency (rates newest first), the number of open customer entries, vendor entries and bank accounts.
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
/// Application document: party, posting date, description, application entry, the entries to apply to (amount empty = all of the remainder), and after posting which application it was (Application, 0 when unposted).
public sealed record ApplicationDocView(int Id, string No, string Side, int? ContactId, string? Contact, string Date, string Memo,
    ApplicationEntryView? Entry, string Status, string? UnappliedDate, int Application, IReadOnlyList<ApplicationDocLineView> Lines,
    decimal? EntryApplied = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
/// One line of an application document: the entry, the amount filled in (empty = all of the remainder), and the amount actually applied to this entry after posting.
public sealed record ApplicationDocLineView(int LineNo, int EntryNo, decimal? Amount, ApplicationEntryView? Entry, decimal? Applied);
/// For picking entries on the application document: the document, date, due date, currency, original and remaining amounts and available payment discount of the customer / vendor ledger entries.
public sealed record ApplicationEntryView(int No, string DocType, string DocNo, string Date, string DueDate, string? Currency,
    decimal Amount, decimal Remaining, decimal RemPmtDisc, string? PmtDiscDate, bool Open);
/// The application document's "to be applied": for one party in one currency, the money not yet fully applied (receipts / payments, credit memos, Credits) and the amounts owed (invoices etc., Debits), amounts taken as absolute values;
/// Overdue = the number of owed documents whose due date is earlier than asOf.
public sealed record ApplicationQueueRow(int ContactId, string Party, string? Currency, int Credits, decimal CreditAmount,
    int Debits, decimal DebitAmount, int Overdue);

public sealed record ReminderView(string No, string? IssuedNo, string Kind, string? Customer, string? Currency, string PostingDate, string DueDate,
    string Terms, int? Level, bool Issued, decimal Total, int? CustomerEntryNo, IReadOnlyList<ReminderLineView> Lines);
public sealed record ReminderLineView(string Type, int? EntryNo, string DocumentNo, string? DueDate, decimal OriginalAmount, decimal RemainingAmount,
    int Days, decimal Amount, string Description);
public sealed record PostedDocRowView(int Id, string No, string Date, int Register);
/// The aging report page: the party's buckets and open documents (read-only for the UI), the G/L balance of the control account.
public sealed record AgingDetailView(IReadOnlyList<GlBook.AgingRow> Rows, IReadOnlyList<AccountBalanceLine> ControlAccounts);
public sealed record AccountBalanceLine(string Account, decimal Balance);
/// The bank account card (read-only for the UI): the account, its entries, the G/L account balance, statements (with the bank account number).
public sealed record BankCardData(BankAccount Bank, IReadOnlyList<BankEntry> Entries, decimal GlBalance, IReadOnlyList<(BankRec Rec, string Bank)> Recs);
/// The bank account list (read-only for the UI): accounts, balance by system id (original currency / local currency), reconciliation rows by G/L account.
public sealed record BankListData(IReadOnlyList<BankAccount> Accounts, IReadOnlyDictionary<int, decimal> Balance, IReadOnlyDictionary<int, decimal> BalanceLcy,
    IReadOnlyList<BankCheckLine> Check);
/// The customer / vendor ledger entry list (read-only for the UI): entries, parties, application status.
public sealed record CvEntryListData(IReadOnlyList<CvEntry> Rows, IReadOnlyList<Contact> Contacts,
    IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>> Applied);
/// The customer / vendor entry card (read-only for the UI): the entry, the party, detail entries, counter entries by entry number, entries that can be applied, the latest application number.
public sealed record CvEntryCardData(CvEntry Entry, Contact Contact, IReadOnlyList<DtlEntry> Dtl, IReadOnlyList<CvEntry> Candidates,
    IReadOnlyDictionary<int, CvEntry> Others, int Latest);
/// The detailed customer / vendor ledger entry list (read-only for the UI): detail entries, parties, counter entries by entry number.
public sealed record DtlEntryListData(IReadOnlyList<DtlEntry> Rows, IReadOnlyList<Contact> Contacts, IReadOnlyDictionary<int, CvEntry> Others);
/// The bank reconciliation list (read-only for the UI): statements, each one's bank account number and number of unmatched lines.
public sealed record BankRecListData(IReadOnlyList<BankRec> Recs, IReadOnlyDictionary<BankRec, string> BankOf, IReadOnlyDictionary<BankRec, int> Unmatched);
/// The bank reconciliation card (read-only for the UI): statement, bank account, the reason posting would be refused, the difference of each line, the customer / vendor entries and bank entries the lines refer to,
/// account names of "gl" lines (by account code), unreconciled bank entries, the book balance on the statement date.
public sealed record BankRecCardData(BankRec Rec, BankAccount Bank, IReadOnlyList<string> Errors, IReadOnlyDictionary<BankRecLine, decimal> LineDiff,
    IReadOnlyDictionary<(CvSide, int), CvEntry> Cv, IReadOnlyDictionary<int, BankEntry> BankEntries, IReadOnlyDictionary<string, string?> GlAccounts,
    IReadOnlyList<BankEntry> OpenEntries, decimal BookBalance);
/// The customer / vendor card (read-only for the UI): the party, work date, statistics, entry count, aging rows, number of reminders / finance charge memos issued, default department / project, local currency,
/// posting groups used by the card fields (with account names and account codes such as payment discount), payment terms, salesperson / buyer, invoicing party, payment method, carrier, reminder terms, finance charge terms,
/// shipping method, fiscal position, and the "code description" of each code table (by code table name).
public sealed record PartyCardData(Contact Contact, DateTime AsOf, GlBook.CvStats Stats, int EntryCount, int OpenCount, int DtlCount, GlBook.AgingRow? Aging,
    int RemindersIssued, int FinChargesIssued, string? Dept, string? Project, string CompanyCurrency,
    PartyGroup? Group, string GroupAccount, IReadOnlyDictionary<int, string?> AccountCodes, PaymentTerms? Terms, Salesperson? Person, Contact? BillTo,
    PaymentMethod? Method, ShippingAgent? Agent, ReminderTerms? Reminder, FinChargeTerms? FinCharge, GroupCode? Shipment, FiscalPosition? FiscalPosition,
    IReadOnlyDictionary<string, string> Lookups);
/// The customer / vendor list (read-only for the UI): work date, parties and statistics.
public sealed record PartyListData(DateTime AsOf, IReadOnlyList<(Contact Contact, GlBook.CvStats Stats)> Rows);
/// One page of the customer / vendor list: the parties and statistics of this page, and the total count meeting the filter.
public sealed record PartyListPageData(DateTime AsOf, IReadOnlyList<(Contact Contact, GlBook.CvStats Stats)> Rows, int Total);
/// The currencies page (read-only for the UI): local currency, currencies, the rate by currency code and (open customer entries, open vendor entries, bank accounts), the name table.
public sealed record CurrencyPageData(string BaseCurrency, List<Currency> Currencies, IReadOnlyDictionary<string, List<ExchRate>> Rates,
    IReadOnlyDictionary<string, (int OpenCustomer, int OpenVendor, int Banks)> Counts, NamesView Names);
/// The party statement page (read-only for the UI): the party, one statement per currency.
public sealed record StatementData(Contact? Contact, List<GlBook.Statement> Statements);
public sealed record BankCheckLine(string Account, decimal GlBalance, decimal BankLcy);
/// The bank account ledger entry list (read-only for the UI): entries, the bank account number drop-down, bank account number by entry number, the customer / vendor entries posted together, their application status.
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

/// Receivables / payables, bank, currency application layer: currencies and exchange rates, parallel currencies, payment / reminder / finance charge terms, customer and vendor entries, application, aging, statements,
/// credit limit check, reminders, direct receipts / payments and expense bills, bank accounts and reconciliation, foreign-currency revaluation.
public sealed class FinanceApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    static bool IsCustomerSide(string? side) =>
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || L.Norm(side) == "Customer";

    static string ReadPerm(CvSide side) => side == CvSide.Customer ? Permissions.ArRead : Permissions.ApRead;
    static string ApplyPerm(CvSide side) => side == CvSide.Customer ? Permissions.ArApply : Permissions.ApApply;

    // ---------- Currencies / exchange rates ----------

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

    /// Clear a day's manual value, so that the downloaded value is used.
    public ExchRateView ClearManualRate(Caller c, string code, DateTime date) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceExchangeRatesSaved,
            gl => RateView(c, FinanceOps.ClearManualRate(gl.M, code, date)), _ => code);

    /// Delete a day's exchange rate (manual and downloaded values together); from that day on the nearest earlier day's is used.
    public ExchRateView DeleteRate(Caller c, string code, DateTime date) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinanceExchangeRatesSaved,
            gl => RateView(c, FinanceOps.DeleteRate(gl.M, code, date)), _ => L.T("{0} {1:yyyy-MM-dd} deleted", code, date));

    /// The currency rates page (read-only for the UI): the rate in force on this day for each foreign currency (this day's or the nearest earlier row), empty if there is none.
    public RateBoardData RateBoard(Caller c, DateTime date) =>
        exec.Read(c, Permissions.SettingsRead, gl => new RateBoardData(gl.Company.Currency, date.Date, gl.M.Currencies.Select(x =>
        {
            var r = gl.M.ExchRates.LatestOnOrBefore(x.Code, date.Date);
            var v = r == null ? null : RateView(c, r);
            return new RateBoardRow(x.Code, x.Description, r?.Rate, r?.StartingDate, v?.UpdatedAt, v?.Source, r?.Pair.Amount, r?.Pair.Relational);
        }).ToList()));

    /// The currency card (read-only for the UI): the currency fields and account codes, historical rates (effective date newest first), the number of open customer / vendor entries, the number of bank accounts.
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

    // ---------- Parallel currencies ----------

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

    // ---------- Terms / setup ----------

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

    // ---------- Customers / vendors ----------

    public IReadOnlyList<PartyView> Parties(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).Select(x => Party(gl, x, side)).ToList());

    public IReadOnlyList<CvEntryView> LedgerEntries(Caller c, CvSide side, string? name, bool? open, DateTime? from, DateTime? to) =>
        exec.Read(c, ReadPerm(side), gl => (name == null ? gl.CvOf(side)
                // When filtering by name only these parties' own entries are taken (the whole ledger need not be read in the database).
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

    /// Credit limit check: the customer's balance + an amount about to be invoiced (LCY) against the card's credit limit, and the overdue
    /// balance on the date (default today). warn = the Sales Setup credit limit warning applies (show it, posting goes on); block = Block posting above credit limit
    /// will refuse the posting; overdueWarn = the overdue balance warning applies.
    public CreditCheckView CreditCheck(Caller c, string name, decimal? amount, DateTime? date) =>
        exec.Read(c, Permissions.ArRead, gl =>
        {
            var r = BcConfigService.CreditCheck(gl, Party(gl, name, CvSide.Customer), amount ?? 0m, (date ?? DateTime.Today).Date);
            return new CreditCheckView(r.Customer, r.CreditLimit == 0 ? null : r.CreditLimit, r.Balance, r.Amount, r.Total, r.Over, r.Warn, r.Block,
                r.Overdue, r.OverdueWarn);
        });

    // ---------- Application, payment preview ----------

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

    // ---------- Application documents ----------

    /// The application documents of this side (newest first).
    public IReadOnlyList<ApplicationDocView> ApplicationDocs(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => gl.M.ApplicationDocs.OfSide(side)
            .OrderByDescending(d => d.Date).ThenByDescending(d => d.No).Select(d => AppDoc(gl, d)).ToList());

    /// One application document; before reading, look at which side it is on, then read with that side's permission.
    public ApplicationDocView ApplicationDoc(Caller c, string no)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => AppDoc(gl, ApplicationDocOps.Find(gl.M, no)));
    }

    CvSide AppDocSide(Caller c, string no) => exec.Read(c, Permissions.BooksRead, gl => ApplicationDocOps.Find(gl.M, no).Side);

    /// Save the draft: when no is empty create a new one. Saving only refuses what cannot be stored; the party, application entry and amounts are only checked at posting.
    public ApplicationDocView SaveApplicationDoc(Caller c, string? no, ApplicationDocReq r) =>
        exec.Write(c, ApplyPerm(CvText.ParseSide(r.Side)), ApprovalRequirement.Exempt(L.T("Application draft")), AuditAction.FinanceApplicationDocSaved,
            gl => AppDoc(gl, ApplicationDocOps.Save(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteApplicationDoc(Caller c, string no) =>
        exec.Write(c, ApplyPerm(AppDocSide(c, no)), ApprovalRequirement.Exempt(L.T("Application draft")), AuditAction.FinanceApplicationDocDeleted,
            gl => new DeletedView<string>(ApplicationDocOps.Delete(gl.M, no).No), v => v.Deleted);

    /// Post an application document: the same posting as a direct application (GlBook.PostApplication), with the same permission, approval cases and audit action.
    public ApplicationDocView PostApplicationDoc(Caller c, string no) =>
        exec.Write(c, ApplyPerm(AppDocSide(c, no)), ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceApplicationPosted,
            gl => AppDoc(gl, ApplicationDocOps.Post(gl, no)), v => $"{v.No} #{v.Entry?.No} application {v.Application}");

    /// Undo the application of an application document: the same undo as a direct unapply (GlBook.Unapply), with the same permission, approval cases and audit action; the document stays and its status becomes Unapplied.
    public ApplicationDocView UnapplyApplicationDoc(Caller c, string no, ApplicationDocUnapplyReq? r) =>
        exec.Write(c, ApplyPerm(AppDocSide(c, no)), ApprovalRequirement.Exempt(L.T("Apply/reconcile")), AuditAction.FinanceApplicationUnapplied,
            gl => AppDoc(gl, ApplicationDocOps.Unapply(gl, no, r)), v => $"{v.No} #{v.Entry?.No} application {v.Application}");

    /// Preview before "Post" on an application document: work out the entries posting would write, nothing is saved.
    public PostingPreview ApplicationDocPostingPreview(Caller c, string no, string title)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => gl.DryRun(title, () => gl.PostApplication(ApplicationDocOps.PostReq(gl, no))));
    }

    /// The same preview in the shape of the posting confirmation (PostPreviewDialog): the entries of each ledger table, as Find entries shows them.
    public PostPreviewView ApplicationDocPostPreview(Caller c, string no, string title)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => PostPreviewView.Of(gl, gl.DryRun(title, () => gl.PostApplication(ApplicationDocOps.PostReq(gl, no)))));
    }

    /// Preview before "Unapply" on an application document: work out the entries undoing would write, nothing is saved.
    public PostingPreview ApplicationDocUnapplyPreview(Caller c, string no, DateTime? date, string title)
    {
        var side = AppDocSide(c, no);
        return exec.Read(c, ReadPerm(side), gl => gl.DryRun(title, () =>
        {
            var (s, entryNo) = ApplicationDocOps.UnapplyTarget(gl, no);
            return gl.Unapply(s, entryNo, new UnapplyReq(date));
        }));
    }

    /// A party's open entries (for picking the application entry and the entries to apply to on an application document), earliest date first.
    public IReadOnlyList<ApplicationEntryView> ApplicationEntries(Caller c, CvSide side, int contactId) =>
        exec.Read(c, ReadPerm(side), gl => gl.CvOf(side).Where(e => e.ContactId == contactId && e.Open)
            .OrderBy(e => e.Date).ThenBy(e => e.No).Select(AppEntry).ToList());

    /// The application document's "to be applied" list: each party and each currency, listed only when there is money not fully applied (open entries that are negative for customers and positive for vendors).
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

    /// Applications of this side posted by application documents: application number -> application document number (used to show the document number on the entry card).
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

    // ---------- Reminders / finance charge memos ----------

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

    /// Issue a reminder or finance charge memo (both kinds of documents are looked up in the same number series).
    public ReminderView Issue(Caller c, string no, IssueReq? r) =>
        exec.Write(c, Permissions.ArApply, ApprovalRequirement.Exempt(L.T("Reminders and interest")), AuditAction.FinanceReminderIssued,
            gl => Reminder(gl, gl.Issue(no, r)), v => $"{no} → {v.IssuedNo}");

    // ---------- Direct receipts and payments / expense bills ----------

    public PostedDocRowView DirectPayment(Caller c, DirectPaymentReq r) =>
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite,
            ApprovalRequirement.Check(gl => DirectPaymentApproval(gl, r)),
            AuditAction.FinanceDirectPaymentPosted, gl =>
            {
                var d = gl.PostDirectPayment(r);
                return new PostedDocRowView(d.Id, d.No, D(d.Date), d.RegisterNo);
            }, v => v.No);

    /// Approval check before posting a receipt / payment document; the MCP's confirmation of a receipt / payment also uses this one.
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

    // ---------- Bank ----------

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
            if (rec.Posted) throw new ArgumentException(L.T("The statement is already posted"));
            if (r.StatementDate is { } sd) rec.StatementDate = sd;
            if (r.EndingBalance is { } eb) rec.EndingBalance = eb;
            return Rec(gl, rec);
        }, v => $"{v.Bank} {v.StatementNo}");

    /// Import statement lines (the body is CSV or JSON).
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

    // ---------- Exchange rate adjustment (foreign-currency revaluation) ----------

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

    // ---------- UI ----------

    /// How many decimals an amount shows: the local currency (empty code) and each currency.
    public IReadOnlyDictionary<string, int> CurrencyDecimals(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            var d = new Dictionary<string, int> { [""] = gl.DecimalsOf("") };
            foreach (var x in gl.M.Currencies) d[x.Code] = gl.DecimalsOf(x.Code);
            return (IReadOnlyDictionary<string, int>)d;
        });

    /// The aging report page: each party's buckets and open documents (read-only for the UI), and the G/L balance of the control account as of that day.
    public AgingDetailView AgingDetail(Caller c, CvSide side, DateTime asOf, int days) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var groups = side == CvSide.Customer ? gl.M.CustomerGroups : gl.M.VendorGroups;
            var accs = groups.Select(g => g.AccountId).Distinct().ToList();
            return new AgingDetailView(gl.Aging(side, asOf, days),
                accs.Select(a => new AccountBalanceLine(gl.M.AccLabel(a), gl.Entries.Balance(a, asOf))).ToList());
        });

    /// Bank account card: found by system id or number; null when there is none (read-only for the UI).
    public BankCardData? BankCard(Caller c, string code) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var b = (int.TryParse(code, out var bid) ? gl.M.BankById(bid) : null) ?? gl.M.BankAccounts.FirstOrDefault(x => x.Code == code);
            if (b == null) return null;
            return new BankCardData(b, gl.BankEntries.OfAccount(b.Id).ToList(),
                gl.Entries.Balance(b.AccountId),
                gl.BankRecs.OfBankAccount(b.Id).OrderByDescending(r => r.StatementDate).Select(r => (r, gl.BankCodeOf(r))).ToList());
        });

    /// Bank account list: accounts, balance (original currency / local currency), reconciled by G/L account (account, G/L balance, total of the bank entries in local currency).
    public BankListData BankList(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => new BankListData(gl.M.BankAccounts.ToList(),
            gl.M.BankAccounts.ToDictionary(b => (int)b.Id, b => gl.BankBalance(b.Id)),
            gl.M.BankAccounts.ToDictionary(b => (int)b.Id, b => gl.BankBalanceLcy(b.Id)),
            gl.M.BankAccounts.GroupBy(b => b.AccountId).Select(g => new BankCheckLine(gl.M.AccLabel(g.Key),
                gl.Entries.Balance(g.Key), g.Sum(b => gl.BankBalanceLcy(b.Id)))).ToList()));

    /// Bank account ledger entry list: the filtered entries (newest first), each entry's bank account number, the customer / vendor entries posted together and their application status.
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

    /// Customer / vendor ledger entry list: all entries of this side (newest first, read-only for the UI), the parties of this side, the application status of each entry.
    public CvEntryListData CvEntryList(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var rows = gl.CvOf(side).OrderByDescending(e => e.No).ToList();
            return new CvEntryListData(rows, (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList(),
                rows.ToDictionary(e => (e.Side, e.No), e => (IReadOnlyList<AppliedPart>)gl.AppliedOf(e).ToList()));
        });

    /// Customer / vendor entry card: the entry, the party, detail entries, counter entries, entries that can be applied, the latest application number; null when there is none (read-only for the UI).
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

    /// Detailed customer / vendor ledger entry list: the detail entries of this side (newest first, read-only for the UI), parties, counter entries by entry number.
    public DtlEntryListData DtlEntryList(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var rows = gl.DtlEntries.OfSide(side).OrderByDescending(x => x.No).ToList();
            var others = new Dictionary<int, CvEntry>();
            foreach (var x in rows.Where(x => x.AppliedEntryNo != 0))
                if (!others.ContainsKey(x.AppliedEntryNo) && gl.CvOrNull(side, x.AppliedEntryNo) is { } o) others[x.AppliedEntryNo] = o;
            return new DtlEntryListData(rows, gl.M.Contacts.ScanAll().ToList(), others);
        });

    /// Bank reconciliation list: statements (unposted first, then newest first, read-only for the UI), each statement's bank account number and number of unmatched lines.
    public BankRecListData BankRecList(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl =>
        {
            var recs = gl.BankRecs.ScanAll().OrderBy(r => r.Posted).ThenByDescending(r => r.StatementDate).ToList();
            return new BankRecListData(recs,
                recs.ToDictionary(r => r, r => gl.BankCodeOf(r)),
                recs.ToDictionary(r => r, r => r.Lines.Count(l => gl.LineDifference(r, l) != 0)));
        });

    /// Bank reconciliation card: found by bank account number (or system id) and statement number; null when there is none (read-only for the UI).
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

    /// "Preview posting" on the reconciliation card: work out the entries posting the statement would make, nothing is saved.
    public PostingPreview RecPostingPreview(Caller c, string bank, string no, string title) =>
        exec.Read(c, Permissions.BankRead, gl => gl.DryRun(title, () => gl.PostRec(bank, no)));

    /// Customer / vendor card: the party, the statistics and aging as of the work date, entry count, number of reminders issued, default dimensions,
    /// plus the posting groups, terms, salesperson, payment method, carrier etc. that the card fields show, and the "code description" of each code table (read-only for the UI); null when there is none.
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

    /// Customer / vendor list: the parties of this side (read-only for the UI) and each one's statistics as of the work date. The statistics are summed in one SQL, not two per party.
    public PartyListData PartyList(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var asOf = gl.WorkDate;
            var contacts = (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList();
            var stats = gl.StatsOf(side, asOf, contacts.Select(x => (int)x.Id).ToList(), all: true);
            return new PartyListData(asOf, contacts.Select(x => (x, stats[x.Id])).ToList());
        });

    /// One page of the customer / vendor list: filter by code or name containing search (empty = all), sorted by "name" (append order, default) or "balance" (larger balance first),
    /// skip skip and take take, and give the total count meeting the condition. Filtering and paging are done in the database; when sorted by balance one SQL sums the balances of all parties, then only this page's parties are taken.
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

    /// The parties of this side (customers or vendors, read-only for the UI).
    public IReadOnlyList<Contact> PartyContacts(Caller c, CvSide side) =>
        exec.Read(c, ReadPerm(side), gl => (side == CvSide.Customer ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList());

    /// The party statement page: the party (by system id, null when there is none) and its statement for each currency in the period (read-only for the UI).
    public StatementData StatementDetail(Caller c, CvSide side, int contactId, DateTime from, DateTime to) =>
        exec.Read(c, ReadPerm(side), gl =>
        {
            var contact = contactId != 0 ? gl.M.ContactById(contactId) : null;
            return new StatementData(contact, contact != null ? gl.Statements(side, contactId, from, to) : new List<GlBook.Statement>());
        });

    /// The reminder / finance charge memo page: existing documents (newest first, read-only for the UI).
    public IReadOnlyList<ReminderDoc> ReminderDocs(Caller c, bool finCharge) =>
        exec.Read(c, Permissions.ArRead, gl => (finCharge ? gl.FinChargeMemos : gl.Reminders).ScanAll().OrderByDescending(r => r.PostingDate).ToList());

    /// "Preview creation": which reminders / finance charge memos would be created as of this day, rolled back after working it out, nothing is saved.
    public IReadOnlyList<ReminderDoc> SuggestReminderDocs(Caller c, bool finCharge, DateTime asOf) =>
        exec.Read(c, Permissions.ArRead, gl =>
        {
            var mark = gl.MarkNow();
            try { return (IReadOnlyList<ReminderDoc>)(finCharge ? gl.CreateFinChargeMemos(new(asOf)) : gl.CreateReminders(new(asOf))).ToList(); }
            finally { gl.Rollback(mark, true); }
        });

    /// "Preview unapply" on the card: undo the latest application, work out the entries it would post, nothing is saved.
    public PostingPreview UnapplyPostingPreview(Caller c, CvSide side, int no, string title) =>
        exec.Read(c, ReadPerm(side), gl => gl.DryRun(title, () => gl.Unapply(side, no, null)));

    /// "Preview apply" on the card: apply to these entries, work out the entries it would post, nothing is saved.
    public PostingPreview ApplyPostingPreview(Caller c, ApplyReq r, string title) =>
        exec.Read(c, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead, gl => gl.DryRun(title, () => gl.PostApplication(r)));

    /// The currencies page (read-only for the UI): local currency, currencies, each currency's rates (start date newest first), the number of open customer / vendor entries and bank accounts (by currency code), the name table (account names).
    public CurrencyPageData CurrencyPage(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => new CurrencyPageData(gl.Company.Currency, gl.M.Currencies.ToList(),
            gl.M.Currencies.ToDictionary(x => x.Code, x => gl.M.ExchRates.OfCurrency(x.Code).OrderByDescending(r => r.StartingDate).ToList()),
            gl.M.Currencies.ToDictionary(x => x.Code, x => (gl.CvEntries.CountOpen(x.Code, CvSide.Customer),
                gl.CvEntries.CountOpen(x.Code, CvSide.Vendor), gl.M.BankAccounts.Count(b => b.Currency == x.Code))),
            NamesView.OfSetup(gl)));

    /// The rows of the exchange rate adjustment page (read-only for the UI): foreign-currency balances and revaluation differences as of end.
    public IReadOnlyList<ExchAdjLine> ExchAdjLines(Caller c, DateTime end) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.ExchAdjLines(new ExchAdjReq(end)));

    /// The list of the foreign-currency revaluation page: the groups to be revalued at the cut-off date (those a run would post), and all the earlier posted revaluations (one row per group per time), newest date first.
    /// Account = the account the revaluation difference is recorded to (for customers / vendors the exchange rate revaluation adjustment account of the control account, for banks the bank account); offset account = the currency's unrealized exchange gain / loss account
    /// (a positive revaluation difference is recorded as a gain). The document number of one to be revalued is the one this run would use.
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

    /// "Preview posting" on the exchange rate adjustment page: work out the entries it would post, nothing is saved.
    public PostingPreview ExchAdjPostingPreview(Caller c, DateTime end) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.PreviewExchAdj(new ExchAdjReq(end)));

    /// The same trial run in the shape of the posting confirmation (PostPreviewDialog).
    public PostPreviewView ExchAdjPostPreview(Caller c, DateTime end) =>
        exec.Read(c, Permissions.SettingsRead, gl => PostPreviewView.Of(gl, gl.PreviewExchAdj(new ExchAdjReq(end))));

    /// Application status: which entries each customer / vendor entry was applied to (or paid off by), and how much (read-only for the UI).
    public IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>> Applied(Caller c, CvSide side, IReadOnlyCollection<CvEntry> rows) =>
        exec.Read(c, ReadPerm(side), gl => (IReadOnlyDictionary<(CvSide, int), IReadOnlyList<AppliedPart>>)
            rows.DistinctBy(e => (e.Side, e.No)).ToDictionary(e => (e.Side, e.No), e => (IReadOnlyList<AppliedPart>)gl.AppliedOf(e).ToList()));

    // ---------- Copying out read-only data ----------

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
