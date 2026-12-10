using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Application.Bulk;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using System.Text.Json.Serialization;

namespace Ledgerline.Application.Ledger;

/// Module switches: module = Trade / Inventory / Manufacturing / ... or its Chinese name.
public record ModuleSwitchReq(string Module, bool On);

public sealed record AccountView(int Id, string Code, string Name, string Label);
public sealed record AccountPickView(int Id, string Code, string Name, string Label, bool Posting, AccKind Kind = AccKind.None);
public sealed record AccountCodeView(int Id, string Code, string Name);
public sealed record AccountSettingsView(string Code, bool Blocked, bool DirectPosting, string? FxValuationAccount);
/// Account card. PartyAccount: a customer / vendor posting group's receivables or payables account (only these take an
/// exchange rate revaluation adjustment account). HasEntries: it has G/L entries, so it cannot be deleted. DimsOn: dimension rules are on, so default dimensions can be set.
/// Kind: account type (None on heading and total rows). Uses: the posting groups that use it as their control account; while
/// there are any, its type stays. DirectPosting is as it applies: off on every control type.
public sealed record AccountCardView(int Id, string Code, string Name, bool Posting, bool Blocked, bool DirectPosting, string? Dept, string? Project,
    bool PartyAccount, string? FxValuationAccount, bool HasEntries, bool DimsOn, AccKind Kind, IReadOnlyList<string> Uses);
public sealed record ChartRowView(int Id, string Code, string Name, string Type, string Totaling, int Indent, bool Blocked, bool DirectPosting,
    string? FxValuationAccount, decimal NetChange, decimal Balance);
public sealed record ModuleView(string Module, string Name, bool On);
public sealed record TimeRegisterView(string User, string Date, string FirstAt, string LastAt, int Minutes, int Postings);
public sealed record GlSettingsView(bool ShowReversed, string CorrectionDefault, string AllowFrom, string AllowTo);
/// Time is the time in this book's time zone (those with an actual UTC instant are converted by it, old records use the time originally recorded); User shows "-" when no person was recorded; Channel is Page / API / MCP / AI / Background task.
public sealed record ChangeLogView(int No, string Time, string User, string Table, string Record, string Field, string? Old, string? New, string Type,
    string Channel = "");
public sealed record ResetView(string Company, string Book);
public sealed record BudgetSavedView(int Rows);
public sealed record NavigateView(string Doc, string? Date, int GlEntries, int ItemLedgerEntries, int ValueEntries, int ContactEntries, int VatEntries);
public sealed record PeriodWindowView(string From, string To);
public sealed record ClosedPeriodsView(IReadOnlyList<string> ClosedMonths, string AllowFrom, string AllowTo);
public sealed record MonthClosedView(string Closed, IReadOnlyList<string> ClosedMonths);
public sealed record MonthReopenedView(string Reopened, IReadOnlyList<string> ClosedMonths);
/// Voucher document: draft or posted; PostedDocument is the number of the ordinary voucher it posted (null when unposted).
public sealed record VoucherView(int Id, string No, string Date, string? ReasonCode, string Memo, string Status, string? PostedDocument,
    IReadOnlyList<VoucherLineView> Lines, string? VatDate = null, string? Dept = null, string? Project = null, string? DocumentDate = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
/// One line of a voucher document: account code and "code name" (bank account code for bank account lines), description, debit, credit, department, project;
/// input / output (purchase / sale) of a line with tax, tax code, tax base; allocation.
public sealed record VoucherLineView(int LineNo, string Account, string AccountLabel, string Description, decimal Debit, decimal Credit,
    string? Dept, string? Project, string? Bank = null, string? TaxType = null, IReadOnlyList<string>? Taxes = null, decimal? VatBaseAmount = null,
    IReadOnlyList<AllocReq>? Allocations = null);
/// The voucher document page (read-only for the UI): reason codes, bank accounts (code, name, currency), tax codes (not blocked), whether allocation is on.
public sealed record VoucherPageData(List<GroupCode> ReasonCodes, IReadOnlyList<(string Code, string Name, string Currency)>? Banks = null,
    IReadOnlyList<(string Code, string Name)>? Taxes = null, bool AllocationOn = false);

/// Trial balance: with start and end dates it is a period table (opening, period, closing), otherwise a balance table as of a date.
[JsonDerivedType(typeof(PeriodTrialBalanceView))]
[JsonDerivedType(typeof(AsOfTrialBalanceView))]
public abstract record TrialBalanceView;
public sealed record PeriodTrialBalanceView(string From, string To, string AsOf, IReadOnlyList<PeriodTrialBalanceRow> Accounts,
    decimal TotalOpeningDebit, decimal TotalOpeningCredit, decimal TotalPeriodDebit, decimal TotalPeriodCredit,
    decimal TotalClosingDebit, decimal TotalClosingCredit, decimal TotalDebit, decimal TotalCredit) : TrialBalanceView;
public sealed record PeriodTrialBalanceRow(string Code, string Name, string Account, decimal OpeningDebit, decimal OpeningCredit,
    decimal PeriodDebit, decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit, decimal Debit, decimal Credit);
public sealed record AsOfTrialBalanceView(string? AsOf, IReadOnlyList<AsOfTrialBalanceRow> Accounts, decimal TotalDebit, decimal TotalCredit) : TrialBalanceView;
public sealed record AsOfTrialBalanceRow(string Account, decimal Debit, decimal Credit);
/// The chart of accounts page (read-only for the UI): the chart, net change / balance / debit / credit by account system id, (net change, balance) of each account, detail accounts, allowed posting start and end.
public sealed record CoaPageData(List<(Account Acc, AccInfo Info, int Indent)> Chart, Dictionary<int, decimal> Net, Dictionary<int, decimal> Bal,
    Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit, IReadOnlyDictionary<int, (decimal Net, decimal Balance)> Amounts,
    List<(int Id, string Code)> PostingAccounts, DateTime AllowFrom, DateTime AllowTo, IReadOnlyDictionary<int, AccKind> Kinds);

/// The G/L application layer: companies, accounts, journal vouchers, reversal, periods, year-end close, budgets, chart of accounts, G/L entries, trial balance, module switches, G/L setup.
/// Every method first goes through BookCommandExecutor (permissions, lock, and for those to be posted, approval first), writes are then audited; it returns read-only data.
public sealed class LedgerApp(BookCommandExecutor exec, MultiBookManager books)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    // ---------- Companies ----------

    public IReadOnlyList<CompanyRowView> Companies(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => gl.Companies.Select(x => new CompanyRowView(x.Code, x.Name, x.Country, x.Currency, x.Decimals,
            x.Code == gl.Company.Code, x.Code == gl.Company.Code || books.CompanyStored(c.BookId, x.Code))).ToList());

    public CompanyView Company(Caller c) => exec.Read(c, Permissions.BooksRead, gl => LedgerViews.Company(gl.Company));

    public CompanyView OpenCompany(Caller c, string code) =>
        exec.Write(c, Permissions.BooksManage, ApprovalRequirement.Exempt(L.T("Book management")), AuditAction.LedgerCompanyOpened, gl =>
        {
            books.OpenCompany(c.BookId, gl, code);
            return LedgerViews.Company(gl.Company);
        }, v => v.Code);

    public ResetView Reset(Caller c, ResetReq? r) =>
        exec.Write(c, Permissions.BooksManage, ApprovalRequirement.Exempt(L.T("Book management")), AuditAction.LedgerBookReset, gl =>
        {
            gl.Reset(r?.Empty ?? false);
            return new ResetView(gl.Company.Code, r?.Empty == true ? L.T("Empty book (basic setup only)") : L.T("Demo book"));
        }, v => $"{v.Company} {v.Book}");

    // ---------- Accounts ----------

    public AccountView AddAccount(Caller c, AccountReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountCreated, gl =>
        {
            var a = GlOps.AddGlAccount(gl, r);
            return new AccountView(a.Id, a.Code, a.Name, a.Label);
        }, v => v.Code);

    public string RenameAccount(Caller c, string code, RenameReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountRenamed,
            gl => GlOps.RenameAccount(gl.M, code, r.Name).Label, v => v);

    public AccountSettingsView SetAccountSettings(Caller c, string code, AccountSettingsReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountSettingsChanged, gl =>
        {
            var i = GlOps.SetAccountSettings(gl, code, r);
            return new AccountSettingsView(code, i.Blocked, i.DirectPosting, i.FxValuationAccountId == 0 ? null : gl.M.Code(i.FxValuationAccountId));
        }, v => v.Code);

    public AccountCodeView RenameAccountCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountCodeChanged, gl =>
        {
            var a = GlOps.RenameAccountCode(gl.M, id, r.Code);
            return new AccountCodeView(a.Id, a.Code, a.Name);
        }, v => $"#{v.Id} {v.Code}");

    /// Account card: one account's settings, as the chart page's card shows and edits them.
    public AccountCardView AccountCard(Caller c, int id) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var a = gl.M.Accounts.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException(L.T("Account #{0} not found", id));
            var i = gl.InfoOf(id);
            return new AccountCardView(a.Id, a.Code, a.Name, i.Type == AccType.Posting, i.Blocked, gl.DirectPostingOf(id), i.Dept, i.Project,
                gl.M.PartyAccounts().Contains(id), i.FxValuationAccountId == 0 ? null : gl.M.Code(i.FxValuationAccountId),
                gl.Entries.AnyOnAccount(id), gl.M.ModuleFeatureOn(ModuleFeature.DimensionRules),
                gl.KindOf(id), gl.ControlUses(id).Select(u => u.Use).ToList());
        });

    /// Account type of one account; balance sheet / income statement follows it. Refused while a posting group needs another type.
    public string SetAccountKind(Caller c, string code, AccKind kind) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountSettingsChanged, gl =>
        {
            gl.SetKind(gl.M.AccByCode(code), kind);
            return code;
        }, v => v);

    /// Delete account: refused when it has entries, or (with check account usage on) when a setup still points to it.
    public DeletedView<string> DeleteAccount(Caller c, string code) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountDeleted,
            gl => new DeletedView<string>(GlOps.DeleteAccount(gl, code).Label), v => v.Deleted);

    public IReadOnlyList<ChartRowView> Chart(Caller c, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            DateTime f = from ?? DateTime.MinValue, t = to ?? DateTime.MaxValue;
            var (net, bal) = gl.Sums(f, t, false);
            return gl.Chart().Select(x =>
            {
                var (n, b) = gl.Amounts(x.Acc, f, t, false, net, bal);
                return new ChartRowView(x.Acc.Id, x.Acc.Code, x.Acc.Name, x.Info.Type.Text(), x.Info.Totaling, x.Indent, x.Info.Blocked, x.Info.DirectPosting,
                    x.Info.FxValuationAccountId == 0 ? null : gl.M.Code(x.Info.FxValuationAccountId), n, b);
            }).ToList();
        });

    // ---------- Module switches, registration time ----------

    /// Module switches (per book): G/L, tax, receivables and payables, and bank are always on; the rest can be turned off.
    public IReadOnlyList<ModuleView> Modules(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl =>
            Enum.GetValues<BookModule>().Select(m => new ModuleView(m.ToString(), m.Text(), gl.M.ModuleOn(m))).ToList());

    public ModuleView SetModule(Caller c, ModuleSwitchReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.LedgerModuleSwitched, gl =>
        {
            var m = BookModuleText.Parse(r.Module);
            gl.M.SetModule(m, r.On);
            return new ModuleView(m.ToString(), m.Text(), gl.M.ModuleOn(m));
        }, v => $"{v.Module} {(v.On ? "on" : "off")}");

    /// User posting time registration (G/L setup / user setup - registration time).
    public IReadOnlyList<TimeRegisterView> TimeRegister(Caller c, string? user) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.TimeRegister.OfUser(user).OrderBy(e => e.Date).ThenBy(e => e.User)
            .Select(e => new TimeRegisterView(e.User, D(e.Date), e.FirstAt.ToString("HH:mm:ss"), e.LastAt.ToString("HH:mm:ss"), e.Minutes, e.Postings))
            .ToList());

    // ---------- G/L setup, change log, default dimensions, budgets ----------

    public GlSettingsView Settings(Caller c) => exec.Read(c, Permissions.SettingsRead, SettingsOf);

    public GlSettingsView SetSettings(Caller c, SettingsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.LedgerSettingsChanged, gl =>
        {
            GlOps.SetSettings(gl, r);
            return SettingsOf(gl);
        });

    static GlSettingsView SettingsOf(GlBook gl) =>
        new(gl.ShowReversed, gl.CorrectionDefault ? L.T("Negative") : L.T("Opposite direction"), D(gl.AllowFrom), D(gl.AllowTo));

    public IReadOnlyList<ChangeLogView> ChangeLog(Caller c, string? table, string? record, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.ChangeLog.Search(table, record)
            .Select(x => (x, At: x.AtUtc is DateTime u ? exec.ToBookTime(c.BookId, u) : x.Time))
            .Where(r => (from == null || r.At >= from) && (to == null || r.At < to.Value.AddDays(1)))
            .Select(r => new ChangeLogView(r.x.No, r.At.ToString("yyyy-MM-dd HH:mm"),
                r.x.User == "" ? "—" : r.x.User, r.x.Table, r.x.Record, r.x.Field, r.x.Old, r.x.New, r.x.Type,
                r.x.Channel?.Text() ?? "—")).ToList());

    public string SetDefaultDims(Caller c, DimDefaultReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.LedgerDefaultDimensionsChanged,
            gl => GlOps.SetDefaultDims(gl, r), _ => $"{r.Table} {r.Key}");

    public BudgetSavedView SetBudget(Caller c, List<BudgetReq> rows) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.LedgerBudgetSaved, gl =>
        {
            foreach (var b in rows) GlOps.SetBudget(gl, b);
            return new BudgetSavedView(rows.Count);
        }, v => $"{v.Rows} rows");

    // ---------- Journal vouchers, reversal, year-end close ----------

    public PostedView Post(Caller c, DocReq r) =>
        exec.Write(c, DocPermission(r.Type), ApprovalRequirement.Check(gl => DocApproval(gl, r)), AuditAction.LedgerDocumentPosted,
            gl => LedgerViews.Timed(gl, () => GlOps.Post(gl, r)), v => v.Document.No);

    public PostedView Reverse(Caller c, string no, ReverseReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.LedgerDocumentReversed,
            gl => LedgerViews.Timed(gl, () => GlOps.Reverse(gl, no, r)), v => $"{no} → {v.Document.No}");

    public RegisterView ReverseTransaction(Caller c, int entryNo, ReverseReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.LedgerTransactionReversed,
            gl => LedgerViews.Register(gl, gl.ReverseTransaction(entryNo, r?.Correction, r?.ReasonCode)), v => $"#{entryNo} → register {v.Register}");

    public RegisterView ReverseRegister(Caller c, int registerNo, ReverseReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.LedgerRegisterReversed,
            gl => LedgerViews.Register(gl, gl.ReverseRegister(registerNo, r?.Correction, r?.ReasonCode)), v => $"register {registerNo} → {v.Register}");

    public RegisterView CloseYear(Caller c, CloseYearReq r) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt(L.T("Period management")), AuditAction.LedgerYearClosed,
            gl => LedgerViews.Register(gl, gl.CloseYear(r.Year, r.Account == null ? gl.RetainedEarningsId : gl.M.AccByCode(r.Account))),
            v => $"{r.Year} → register {v.Register}");

    /// The closing's posting confirmation (PostPreviewDialog): a trial run of CloseYear, the entries it would write as Find entries shows them.
    public PostPreviewView CloseYearPostPreview(Caller c, CloseYearReq r) =>
        exec.Read(c, Permissions.GlRead, gl => PostPreviewView.Of(gl, gl.DryRun(L.T("Close profit and loss {0}", r.Year),
            () => gl.CloseYear(r.Year, r.Account == null ? gl.RetainedEarningsId : gl.M.AccByCode(r.Account)))));

    // ---------- Voucher documents (draft -> post as an ordinary voucher) ----------

    public IReadOnlyList<VoucherView> Vouchers(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => gl.M.Vouchers.ScanAll().Select(d => Voucher(gl, d)).ToList());

    public VoucherView Voucher(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl =>
            Voucher(gl, gl.M.Vouchers.ByNo(no) ?? throw new ArgumentException(L.T("Voucher not found: {0}", no))));

    /// no = null creates a new one; otherwise changes this unposted voucher document. Debit and credit need not balance yet; they are checked at posting.
    public VoucherView SaveVoucher(Caller c, string? no, VoucherReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Voucher draft")), AuditAction.LedgerVoucherSaved,
            gl => Voucher(gl, VoucherOps.SaveVoucher(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteVoucher(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Voucher draft")), AuditAction.LedgerVoucherDeleted,
            gl => new DeletedView<string>(VoucherOps.DeleteVoucher(gl.M, no).No), v => v.Deleted);

    /// Post: the same path as a journal voucher (Post, MCP journal voucher) - the same permission, the same approval check, GlOps.Post.
    public VoucherView PostVoucher(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Check(gl => DocApproval(gl, VoucherOps.PostReq(gl.M, no))),
            AuditAction.LedgerDocumentPosted, gl => Voucher(gl, VoucherOps.PostVoucher(gl, no)), v => $"{v.No} → {v.PostedDocument}");

    /// The posting confirmation (PostPreviewDialog) of a voucher draft: a trial posting, the entries it would write as Find entries shows them.
    public PostPreviewView VoucherPostPreview(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl => PostPreviewView.Of(gl, gl.DryRunKeeping(L.T("Voucher {0}", no), gl.M.Vouchers.ByNo(no), () => VoucherOps.PostVoucher(gl, no))));

    /// The voucher document page (read-only for the UI): reason codes.
    public VoucherPageData VoucherPage(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => new VoucherPageData(gl.M.ReasonCodes.ToList(),
            gl.M.BankAccounts.OrderBy(b => b.Code).Select(b => (b.Code, b.Name, b.Currency)).ToList(),
            gl.M.Taxes.Where(t => !t.Blocked).OrderBy(t => t.Code).Select(t => (t.Code, t.Name)).ToList(),
            gl.M.ModuleFeatureOn(ModuleFeature.Allocation)));

    static VoucherView Voucher(GlBook gl, VoucherDoc d) => new VoucherView(d.Id, d.No, D(d.Date), d.ReasonCode, d.Memo, d.Status.StatusText(),
        d.PostedDocNo == "" ? null : d.PostedDocNo,
        d.Lines.Select(l => new VoucherLineView(l.LineNo, l.BankAccountId != 0 ? "" : gl.M.Code(l.AccountId) ?? "",
            l.BankAccountId != 0 ? gl.M.BankById(l.BankAccountId) is { } b ? $"{b.Code} {b.Name}" : $"#{l.BankAccountId}" : gl.M.AccLabel(l.AccountId),
            l.Description, l.Debit, l.Credit,
            l.Dept, l.Project, l.BankAccountId != 0 ? gl.M.BankById(l.BankAccountId)?.Code : null,
            l.TaxType switch { VatEntryType.Purchase => "purchase", VatEntryType.Sale => "sale", _ => null },
            l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList(), l.VatBaseAmount,
            l.Allocations.Select(a => new AllocReq(gl.M.Code(a.AccountId) ?? "", a.Percent, a.Dept, a.Project)).ToList())).ToList(),
        d.VatDate == null ? null : D(d.VatDate.Value), d.Dept, d.Project, d.DocumentDate == null ? null : D(d.DocumentDate.Value)) with { Version = d.Version };

    /// Bulk-generate demo documents and post them (for stress testing).
    public object Bulk(Caller c, BulkReq? r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Bulk import")), AuditAction.LedgerBulkLoaded, gl =>
        {
            r ??= new BulkReq();
            return Ledgerline.Application.Bulk.Bulk.Load(gl, r, Ledgerline.Application.Bulk.Bulk.Generate(r));
        }, _ => $"{r?.Documents ?? new BulkReq().Documents} documents");

    // ---------- Periods ----------

    public PeriodWindowView SetPeriod(Caller c, PeriodReq r) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt(L.T("Period management")), AuditAction.LedgerPostingWindowChanged, gl =>
        {
            GlOps.SetPeriod(gl, r);
            return new PeriodWindowView(D(gl.AllowFrom), D(gl.AllowTo));
        }, v => $"{v.From}..{v.To}");

    public ClosedPeriodsView ClosedPeriods(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => new ClosedPeriodsView(gl.ClosedMonths.OrderBy(x => x).ToList(), D(gl.AllowFrom), D(gl.AllowTo)));

    public MonthClosedView CloseMonth(Caller c, int year, int month) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt(L.T("Period management")), AuditAction.LedgerMonthClosed, gl =>
        {
            var ym = gl.CloseMonth(year, month);
            return new MonthClosedView(ym, gl.ClosedMonths.OrderBy(x => x).ToList());
        }, v => v.Closed);

    public MonthReopenedView ReopenMonth(Caller c, int year, int month) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt(L.T("Period management")), AuditAction.LedgerMonthReopened, gl =>
        {
            var ym = gl.ReopenMonth(year, month);
            return new MonthReopenedView(ym, gl.ClosedMonths.OrderBy(x => x).ToList());
        }, v => v.Reopened);

    // ---------- Queries ----------

    public NavigateView Navigate(Caller c, string doc, DateTime? date) =>
        exec.Read(c, Permissions.GlRead, gl => new NavigateView(doc, date?.ToString("yyyy-MM-dd"),
            gl.Entries.OfDocNo(doc).Count(e => date == null || e.Date == date),
            gl.Iles.CountOfDocNo(doc, date),
            gl.Values.OfIlesOrDoc(gl.Iles.OfDocNo(doc).Select(e => e.No).ToHashSet(), doc).Count,
            gl.Entries.OfDocNo(doc).Count(e => gl.M.PartyAccounts().Contains(e.AccountId)),
            gl.VatEntries.CountOfDocNo(doc, date)));

    public IReadOnlyList<EntryView> Entries(Caller c, string? account, string? doc, DateTime? from, DateTime? to, string? dept, string? project) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            // Account filtering is done in the database: first find the matching account system ids by code (or range / pipe list), then fetch the entries by them; the fetched entries still go through AccountMatches as before (the result is unchanged).
            var ids = account == null ? null : gl.M.Accounts
                .Where(a => account.Contains("..") || account.Contains('|') ? GlBook.InTotaling(a.Code, account) : a.Code == account)
                .Select(a => (int)a.Id).ToList();
            var rows = gl.Entries.Filter(new Ledgerline.Domain.Tables.EntryQuery(DocNo: doc, From: from, To: to, Dept: dept, Project: project, AccountIds: ids))
                .Where(e => account == null || gl.AccountMatches(e, account)).ToList();
            return LedgerViews.Entries(gl, rows);
        });

    public TrialBalanceView TrialBalance(Caller c, DateTime? asOf, DateTime? from, DateTime? to, bool? withClosing, bool? includeZero) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            if (from is DateTime f && to is DateTime t)
            {
                var openMap = gl.Balances(f.AddDays(-1));
                var (drTurn, crTurn) = gl.Turnover(f, t, withClosing: withClosing ?? false);
                var rows = gl.M.Accounts
                    .Where(a => gl.InfoOf(a.Id).Type == AccType.Posting)
                    .OrderBy(a => a.Code, StringComparer.Ordinal)
                    .Select(a =>
                    {
                        var op = openMap.GetValueOrDefault(a.Id);
                        var drT = drTurn.GetValueOrDefault(a.Id);
                        var crT = crTurn.GetValueOrDefault(a.Id);
                        var cl = op + drT - crT;
                        return new PeriodTrialBalanceRow(a.Code, a.Name, a.Label, Math.Max(op, 0m), Math.Max(-op, 0m), drT, crT,
                            Math.Max(cl, 0m), Math.Max(-cl, 0m), Math.Max(cl, 0m), Math.Max(-cl, 0m));
                    })
                    .Where(r => (includeZero ?? false) || r.OpeningDebit != 0 || r.OpeningCredit != 0 || r.PeriodDebit != 0 || r.PeriodCredit != 0
                        || r.ClosingDebit != 0 || r.ClosingCredit != 0)
                    .ToList();
                return new PeriodTrialBalanceView(D(f), D(t), D(t), rows,
                    rows.Sum(x => x.OpeningDebit), rows.Sum(x => x.OpeningCredit), rows.Sum(x => x.PeriodDebit), rows.Sum(x => x.PeriodCredit),
                    rows.Sum(x => x.ClosingDebit), rows.Sum(x => x.ClosingCredit), rows.Sum(x => x.ClosingDebit), rows.Sum(x => x.ClosingCredit));
            }
            var bal = gl.Balances(asOf ?? DateTime.MaxValue).Where(kv => kv.Value != 0).OrderBy(kv => gl.M.Acc(kv.Key)?.Code).ToList();
            return (TrialBalanceView)new AsOfTrialBalanceView(asOf?.ToString("yyyy-MM-dd"),
                bal.Select(kv => new AsOfTrialBalanceRow(gl.M.AccLabel(kv.Key), Math.Max(kv.Value, 0), Math.Max(-kv.Value, 0))).ToList(),
                bal.Where(x => x.Value > 0).Sum(x => x.Value), bal.Where(x => x.Value < 0).Sum(x => -x.Value));
        });

    public IReadOnlyList<DocRowView> Documents(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Docs.Posted()
            .Select(d => new DocRowView(d.No, d.Kind.Text(), D(d.Date), gl.CorrectedBy(d)?.No)).ToList());

    public DocView Document(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl => LedgerViews.Doc(gl, gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no))));

    public IReadOnlyList<RegisterRowView> Registers(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Registers.ScanAll().Select(r => new RegisterRowView(r.No, r.What, r.SourceCode, r.From, r.To)).ToList());

    // ---------- UI ----------

    /// Today in the ledger (by the book's time zone).
    public DateTime Today(Caller c) => exec.Read(c, Permissions.BooksRead, gl => gl.Today());

    /// Work date (the default date for reports and new documents).
    public DateTime WorkDate(Caller c) => exec.Read(c, Permissions.BooksRead, gl => gl.WorkDate);

    /// The default posting date of a new document: the work date if it is within the allowed posting range, otherwise today, otherwise the last allowed posting day.
    public DateTime DefaultPostDate(Caller c) => exec.Read(c, Permissions.BooksRead, DefaultPostDateOf);

    /// The defaults a page fills in after a party is picked on a document (from the party card): price including tax, salesperson / buyer code. Party not found = all empty.
    public (bool PricesIncludeTax, string? Person) PartyDocDefaults(Caller c, string? contact, bool sales) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            var p = string.IsNullOrWhiteSpace(contact) ? null
                : gl.M.Contacts.ByNameIgnoreCase(contact.Trim());
            if (p == null) return (false, (string?)null);
            var side = sales ? p.Cust : p.Vend;
            return (side.PricesIncludingVat, side.PersonCode == "" ? null : side.PersonCode);
        });

    /// The addresses selectable in the "Address" area of a document (label, address by columns). Sales: the party's main address + the ship-to addresses on the card; purchases: each warehouse address + the vendor's main address + order addresses.
    /// ShipTo / BillTo are the defaults filled in when a party is picked: sales = the card's default ship-to address (the main address if none) / main address; purchases = the selected warehouse address / the vendor's main address.
    public (IReadOnlyList<(string Label, DocAddress Address)> Choices, DocAddress? ShipTo, DocAddress? BillTo) DocAddresses(Caller c, string? contact, string? location, bool sales) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            var p = string.IsNullOrWhiteSpace(contact) ? null
                : gl.M.Contacts.ByNameIgnoreCase(contact.Trim());
            var side = p == null ? null : sales ? p.Cust : p.Vend;
            var main = p == null ? null : AddrText(p.Name, p.Address, p.Address2, p.PostCode, p.City, p.County, p.Country, "", p.Phone);
            var party = side?.Addresses.Select(a => (Label: $"{a.Code} {a.Name}".Trim(),
                Text: AddrText(a.Name, a.Address, a.Address2, a.PostCode, a.City, a.County, a.Country, a.Contact, a.Phone)))
                .Where(x => x.Text != null).Select(x => (x.Label, x.Text!)).ToList() ?? [];
            var locs = gl.M.Locations.Select(l => (Label: L.T("Warehouse {0}", l.Code), Code: l.Code, Name: l.Name,
                Text: AddrText(l.Name, l.Address, l.Address2, l.PostCode, l.City, l.County, l.Country, l.Contact, l.Phone)))
                .Where(x => x.Text != null).ToList();
            var choices = new List<(string, DocAddress)>();
            if (main != null) choices.Add((sales ? L.T("Customer main address") : L.T("Vendor main address"), main));
            choices.AddRange(party);
            if (!sales) choices.AddRange(locs.Select(x => (x.Label, x.Text!)));
            DocAddress? ship, bill = main;
            if (sales)
                ship = side != null && side.ShipToCode != "" && side.Addresses.FirstOrDefault(a => a.Code == side.ShipToCode) is { } st
                    ? AddrText(st.Name, st.Address, st.Address2, st.PostCode, st.City, st.County, st.Country, st.Contact, st.Phone) ?? main
                    : main;
            else
                ship = locs.FirstOrDefault(x => !string.IsNullOrWhiteSpace(location) && (x.Code == location || x.Name == location || $"{x.Code} {x.Name}" == location)).Text;
            return ((IReadOnlyList<(string, DocAddress)>)choices, ship, bill);
        });

    static DocAddress? AddrText(string name, string address, string address2, string postCode, string city, string county, string country, string contact, string phone)
    {
        // One with only a name and no address does not count as an address.
        if (new[] { address, address2, postCode, city, county }.All(string.IsNullOrWhiteSpace)) return null;
        return new DocAddress(name, address, address2, postCode, city, county, country, contact, phone).Clean();
    }

    /// List of salespeople / buyers (code, name).
    public IReadOnlyList<(string Code, string Name)> Salespeople(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => (IReadOnlyList<(string, string)>)gl.M.Salespeople.OrderBy(s => s.Code).Select(s => (s.Code, s.Name)).ToList());

    /// For displaying "1 foreign = x local" on a document: the rate of the currency exchange rate table on that day (null for local currency, when there is no currency, or when there is no rate for that day) and the local currency code.
    public (decimal? Rate, string BaseCurrency) TableRate(Caller c, string? currency, DateTime date) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            decimal? rate = null;
            if (!string.IsNullOrEmpty(currency))
                rate = gl.M.ExchRates.LatestOnOrBefore(currency, date.Date)?.Rate;
            return (rate, gl.M.Company.Currency);
        });

    /// The parallel currency rate boxes on a document (one per parallel currency, "1 local currency = x parallel currency"): currency, decimals, local currency, and the rate from the rate table on the translation date
    /// (posting date, or the document date when the currency is set to follow the document date) (null if none). Empty when there are no parallel currencies.
    public IReadOnlyList<ParallelRatePick> ParallelRates(Caller c, DateTime posting, DateTime? documentDate) =>
        exec.Read(c, Permissions.BooksRead, gl => (IReadOnlyList<ParallelRatePick>)gl.M.ParallelCurrencies.Select(p =>
        {
            var date = gl.ParallelDateOf(p.Currency, posting.Date, documentDate?.Date);
            return new ParallelRatePick(p.Currency, p.Decimals, gl.M.Company.Currency, date, gl.ParallelTableRate(p.Currency, date), p.Slot);
        }).ToList());

    internal static DateTime DefaultPostDateOf(GlBook gl)
    {
        var work = gl.WorkDate.Date;
        if (gl.InRange(work)) return work;
        var today = gl.Today();
        if (gl.InRange(today)) return today;
        return gl.AllowTo.Date;
    }

    /// The name lookup used on tables (accounts, parties, warehouses, items, tax codes).
    public NamesView Names(Caller c) => exec.Read(c, Permissions.GlRead, NamesView.Of);

    /// Same as above, checked by the read permission of the page calling it (tables on receivables, inventory, tax etc. pages also need the name lookup, and G/L read permission is not required).
    public NamesView Names(Caller c, string readPermission) => exec.Read(c, readPermission, NamesView.Of);

    /// The link on the G/L entry table: the original document changed by an adjust cost entry ("Adjust cost SI-033"), and the document number of the entry that reversed / was reversed.
    public EntryLinksView EntryLinks(Caller c, IReadOnlyCollection<GlEntry> rows) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var docs = new Dictionary<string, int>();
            foreach (var no in rows.Where(e => e.DocId == 0 && L.StartsWithText(e.DocNo, "Adjust cost ")).Select(e => e.DocNo[L.PrefixLength(e.DocNo, "Adjust cost ")..]).Distinct())
                if (gl.Doc(no) is { } d) docs[no] = d.Id;
            var entryDocs = new Dictionary<int, string>();
            foreach (var n in rows.SelectMany(e => new[] { e.ReversedByNo, e.ReversalOfNo }).Where(n => n != 0).Distinct())
                if (gl.Entries.Find(n) is { } x) entryDocs[n] = x.DocNo;
            return new EntryLinksView(docs, entryDocs);
        });

    /// Posted document card: found by document number (sometimes) or system id; null when there is none. The document, party, the documents it reversed / was reversed by, the entered lines,
    /// the receipt invoicing status, the item ledger entries used by additional fee allocation and receipt lines, the items on the lines, additional fee descriptions, tax labels, this document's G/L entries (read-only for the UI).
    public DocCardData? DocCard(Caller c, int id, string? docNo) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var d = !string.IsNullOrWhiteSpace(docNo) ? gl.Doc(docNo) : gl.Doc(id);
            if (d == null) return null;
            var receipt = d.Kind == GlKind.PurchaseReceipt;
            var iles = new Dictionary<int, Ile>();
            foreach (var l in d.Lines)
            {
                foreach (var a in l.Assign) iles[a.IleNo] = gl.Iles.Get(a.IleNo);
                if (l.ReceiptIleNo != 0) iles[l.ReceiptIleNo] = gl.Iles.Get(l.ReceiptIleNo);
            }
            var itemIds = d.Lines.Select(l => l.ItemId).Concat(iles.Values.Select(i => i.ItemId)).Where(x => x != 0).Distinct();
            var items = new Dictionary<int, Item>();
            foreach (var x in itemIds) if (gl.M.ItemById(x) is { } it) items[x] = it;
            var invoices = receipt
                ? d.Lines.Select(l => l.IleNo).Distinct().ToDictionary(n => n, n => string.Join(L.T(" · "), gl.Docs.Posted().Where(x => x.Lines.Any(y => y.ReceiptIleNo == n)).Select(x => x.No)))
                : new Dictionary<int, string>();
            return new DocCardData(d, d.ContactId != 0 ? gl.M.ContactById(d.ContactId) : null,
                d.AppliesToDocId != 0 ? gl.Doc(d.AppliesToDocId)?.No : null, gl.CorrectedBy(d),
                d.Kind == GlKind.Journal ? gl.EnteredLines(d) : [],
                receipt ? gl.InvoicedQtys() : new Dictionary<int, decimal>(), invoices, iles, items,
                gl.M.ItemCharges.GroupBy(x => x.No).ToDictionary(g => g.Key, g => g.First().Description),
                d.Lines.ToDictionary(l => l, l => gl.M.TaxLabels(l.TaxIds)),
                d.PricesIncludeTax || d.Lines.Any(l => l.TaxIds.Any(t => gl.M.Tax(t)?.PriceIncluded == true)), gl.DecimalsOf(d.Currency),
                gl.Entries.OfDoc(d.Id).ToList(),
                d.PostedBy == "" ? "—" : d.PostedBy, PostedAtText(c, d.PostedAtUtc));
        });

    /// "Preview reversal posting" on the document card: work out the entries a reversal (or credit memo) would post, nothing is saved.
    public PostingPreview CorrectionPreview(Caller c, int docId) =>
        exec.Read(c, Permissions.GlRead, gl => gl.PreviewCorrection(gl.Doc(docId) ?? throw new ArgumentException(L.T("Document #{0} not found", docId))));

    /// The chart of accounts page (read-only for the UI): the chart (with type and indentation), net change / closing balance / debit / credit turnover by account in the period, (net change, balance) of each account,
    /// detail accounts (system id and code), allowed posting start and end dates.
    public CoaPageData CoaPage(Caller c, DateTime from, DateTime to, bool withClosing) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var (net, bal) = gl.Sums(from, to, withClosing);
            var (dr, cr) = gl.Turnover(from, to, withClosing);
            var chart = gl.Chart();
            return new CoaPageData(chart, net, bal, dr, cr,
                chart.ToDictionary(x => (int)x.Acc.Id, x => gl.Amounts(x.Acc, from, to, withClosing, net, bal)),
                gl.M.Accounts.Where(x => gl.InfoOf(x.Id).Type == AccType.Posting).Select(x => ((int)x.Id, x.Code)).ToList(),
                gl.AllowFrom, gl.AllowTo, chart.ToDictionary(x => (int)x.Acc.Id, x => gl.KindOf(x.Acc.Id)));
        });

    /// "Add" on the chart of accounts page: one posting account (with account type; balance sheet / income statement follows the type), or a Begin-total / End-total / Total row (with the total range).
    public AccountView AddChartAccount(Caller c, AccountReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountCreated, gl =>
        {
            var a = GlOps.AddGlAccount(gl, r);
            return new AccountView(a.Id, a.Code, a.Name, a.Label);
        }, v => v.Code);

    /// The footer of the trial balance page: the start and end dates the book allows posting (read-only for the UI).
    public (DateTime From, DateTime To) PostingWindow(Caller c) =>
        exec.Read(c, Permissions.ReportsRead, gl => (gl.AllowFrom, gl.AllowTo));

    /// The account details page (read-only for the UI): each detail account's opening, entries one by one in the period and closing. Account: neither given = all detail accounts; only one given = this one;
    /// both given = codes in this range (compared as text, same as the account range filter). It uses the same algorithm as the trial balance (TrialBalance): opening = gl.Balances(the day before the start date),
    /// period debit / credit = gl.Turnover(from, to, withClosing), and the entries one by one are filtered by the same dates and closing conditions; when includeZero is false
    /// accounts with zero opening, period and closing are skipped (same as "Including zero balances" of the trial balance).
    public IReadOnlyList<DetailLedgerAccount> DetailLedger(Caller c, DateTime from, DateTime to, string? fromCode, string? toCode, bool withClosing,
        bool includeZero) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var lo = string.IsNullOrWhiteSpace(fromCode) ? null : fromCode.Trim();
            var hi = string.IsNullOrWhiteSpace(toCode) ? null : toCode.Trim();
            bool Picked(string code) => (lo, hi) switch
            {
                (null, null) => true,
                (string a, null) => code == a,
                (null, string b) => code == b,
                (string a, string b) => GlBook.InTotaling(code, string.CompareOrdinal(a, b) <= 0 ? $"{a}..{b}" : $"{b}..{a}"),
            };
            var openMap = gl.Balances(from.AddDays(-1));
            var (drTurn, crTurn) = gl.Turnover(from, to, withClosing: withClosing);
            var accounts = gl.M.Accounts
                .Where(a => gl.InfoOf(a.Id).Type == AccType.Posting && Picked(a.Code))
                .OrderBy(a => a.Code, StringComparer.Ordinal)
                .ToList();
            var ids = accounts.Select(a => (int)a.Id).ToHashSet();
            var byAccount = ids.Select(id => (Id: id, Rows: gl.Entries.OfAccount(id, from, to).Where(e => withClosing || !e.Closing).ToList()))
                .Where(x => x.Rows.Count > 0).ToDictionary(x => x.Id, x => x.Rows);
            // Document links as in the G/L entry table: the entry's own document; an adjust cost entry ("Adjust cost SI-033") opens the original document it changed.
            int? DocOf(GlEntry e) => (int)e.DocId != 0 ? (int)e.DocId
                : L.StartsWithText(e.DocNo, "Adjust cost ") && gl.Doc(e.DocNo[L.PrefixLength(e.DocNo, "Adjust cost ")..]) is { } d ? (int)d.Id : null;
            var result = new List<DetailLedgerAccount>();
            foreach (var a in accounts)
            {
                var op = openMap.GetValueOrDefault(a.Id);
                var drT = drTurn.GetValueOrDefault(a.Id);
                var crT = crTurn.GetValueOrDefault(a.Id);
                var cl = op + drT - crT;
                if (!includeZero && op == 0 && drT == 0 && crT == 0 && cl == 0) continue;
                var run = op;
                var lines = byAccount.GetValueOrDefault(a.Id)?.Select(e =>
                {
                    run += e.Debit - e.Credit;
                    return new DetailLedgerLine(e.No, e.Date, e.Closing, e.DocNo, DocOf(e), e.Memo, e.Debit, e.Credit, run);
                }).ToList() ?? [];
                result.Add(new DetailLedgerAccount(a.Code, a.Name, op, drT, crT, cl, lines));
            }
            return result;
        });

    /// The book overview for the home page AI assistant: number of accounts, posted documents and G/L entries (read-only for the UI).
    public BookCountsView BookCounts(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => new BookCountsView(gl.M.Accounts.Count, gl.Docs.CountPosted(), gl.Entries.Count));

    /// The home page AI assistant: the document numbers of all documents in the book (used to recognize document numbers in answers, read-only for the UI).
    public IReadOnlyList<string> DocNumbers(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => gl.Docs.ScanAll().Select(d => d.No).ToList());

    /// The "@" hints of the home page AI assistant: find documents (newest first), customers, vendors and items by what is typed, a few of each (read-only for the UI).
    public IReadOnlyList<MentionView> Mentions(Caller c, string q, int nDoc, int nParty, int nItem) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            var list = new List<MentionView>();
            list.AddRange(gl.Docs.SearchNo(q, nDoc)
                .Select(d => new MentionView(d.Kind.Text(), d.No, d.Date.ToString("yyyy-MM-dd"), d.No)));
            list.AddRange(gl.M.Contacts.Search(true, q, nParty)
                .Select(x => new MentionView(L.T("Customer"), x.Code, x.Name, $"{x.Code} {x.Name}")));
            list.AddRange(gl.M.Contacts.Search(false, q, nParty)
                .Select(x => new MentionView(L.T("Vendor"), x.Code, x.Name, $"{x.Code} {x.Name}")));
            list.AddRange(gl.M.Items.Search(q, nItem)
                .Select(i => new MentionView(L.T("Item"), i.No, i.Name, $"{i.No} {i.Name}")));
            return (IReadOnlyList<MentionView>)list;
        });

    /// The posted document list: posted documents (sorted by posting record, voided ones hidden by "Show reversed"; with item given only documents that have this item, read-only for the UI),
    /// party name, the number of the document it reversed, the number of the document that reversed it, amount (by document system id).
    public DocListData DocList(Caller c, int? item) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var cancelled = gl.CancelledDocs();
            var rows = gl.Docs.Posted().Where(d => (item == null || d.Lines.Any(l => l.ItemId == item)) && (gl.ShowReversed || !cancelled.Contains(d.Id)))
                .OrderBy(d => d.RegisterNo).ToList();
            return new DocListData(rows,
                rows.ToDictionary(d => (int)d.Id, d => gl.M.ContactById(d.ContactId)?.Name ?? ""),
                rows.Where(d => d.AppliesToDocId != 0).ToDictionary(d => (int)d.Id, d => gl.Doc(d.AppliesToDocId)?.No),
                rows.Select(d => (d, by: gl.CorrectedBy(d))).Where(x => x.by != null).ToDictionary(x => (int)x.d.Id, x => x.by!.No),
                rows.ToDictionary(d => (int)d.Id, d => gl.M.LocName(d.LocationId)),
                rows.ToDictionary(d => (int)d.Id, d => DocSource(gl, d)),
                rows.ToDictionary(d => (int)d.Id, d => DocAmount(d, () => gl.Values.OfDocNo(d.No))));
        });

    /// The amount in the posted document list: for an ordinary voucher it is the debit total; inventory adjustment, inventory revaluation, production consumption / output lines have no unit price, so the amount is this document's own value entries
    /// increase total + |decrease total| (the same source as the "Increase amount" and "Decrease amount" of the old inventory adjustment page); a warehouse transfer nets to zero (one out, one in), so take the value moved (the positive side);
    /// other documents (invoices, credit / debit memos, receipts / shipments, return receipts / shipments) by line |quantity| x unit price.
    static decimal DocAmount(GlDoc d, Func<IEnumerable<ValueEntry>> valuesOf) => d.Kind switch
    {
        GlKind.Journal => d.Lines.Sum(l => l.Debit),
        GlKind.Transfer => valuesOf().Where(v => v.Amount > 0).Sum(v => v.Amount),
        GlKind.Adjustment or GlKind.Revaluation or GlKind.ProductionConsumption or GlKind.ProductionOutput
            => valuesOf().Where(v => v.Amount > 0).Sum(v => v.Amount) - valuesOf().Where(v => v.Amount < 0).Sum(v => v.Amount),
        _ => d.Lines.Sum(l => Money.Round(Math.Abs(l.Qty) * l.Price)),
    };

    /// Which document a posted document came from: an inventory adjustment looks at the count, assembly, inventory receipt / shipment; the others use the source the document recorded itself.
    static DocSourceView DocSource(GlBook gl, GlDoc d)
    {
        if (d.Kind == GlKind.Adjustment)
        {
            if (gl.M.PhysCounts.ByPostedDocNo(d.No) is { } count)
                return new(L.T("Count {0}", count.No), $"/items/counts/{count.No}");
            if (gl.M.Assemblies.ByDocNo(d.No) is { } asm)
                return new(L.T("Assembly {0}", asm.No), "/items/assembly");
            if (gl.M.InvDocs.ByPostedDocNo(d.No) is { } inv)
                return inv.Kind == InvDocKind.Receipt
                    ? new(L.T("Receipt {0}", inv.No), $"/items/receipts/{inv.No}")
                    : new(L.T("Shipment {0}", inv.No), $"/items/shipments/{inv.No}");
        }
        return new(d.Origin, null);
    }

    /// The actual posting moment as a time in the book's time zone; old records that did not record it show "-".
    string PostedAtText(Caller c, DateTime? utc) =>
        utc is DateTime u ? exec.ToBookTime(c.BookId, u).ToString("yyyy-MM-dd HH:mm") : "—";

    /// The posting record list: posting records (pairs that reversed each other are hidden by "Show reversed", read-only for the UI), each record's debit total and reversal note (by record number).
    public RegisterListData RegisterList(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var cancelled = gl.CancelledDocs();
            IReadOnlyList<GlEntry> Es(GlRegister r) => gl.Entries.RangeByNo(r.From, r.To);
            // A register is hidden when every entry in it is hidden (a reversed batch and its reversal).
            var regs = gl.Registers.ScanAll().Where(r => gl.ShowReversed || r.To < r.From ||
                !gl.Entries.RangeByNo(r.From, r.To).All(e => gl.Hidden(e, cancelled))).ToList();
            string Reversal(GlRegister r)
            {
                var es = Es(r);
                var by = es.Where(e => e.ReversedByNo != 0).Select(e => gl.Entries.Find(e.ReversedByNo)!.RegisterNo).Distinct().Select(n => L.T("Reversed by #{0}", n));
                var of = es.Where(e => e.ReversalOfNo != 0).Select(e => gl.Entries.Find(e.ReversalOfNo)!.RegisterNo).Distinct().Select(n => L.T("Reverses #{0}", n));
                return string.Join(L.T(", "), by.Concat(of));
            }
            return new RegisterListData(regs, regs.ToDictionary(r => (int)r.No, r => Es(r).Sum(e => e.Debit)), regs.ToDictionary(r => (int)r.No, Reversal),
                regs.ToDictionary(r => (int)r.No, r => PostedAtText(c, r.PostedAtUtc)));
        });

    /// The source code / reason code page: codes (read-only for the UI) and how many G/L entries each code is used in.
    public CodeUsageView CodeUsage(Caller c, bool reason) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var codes = (reason ? gl.M.ReasonCodes : gl.M.SourceCodes).ToList();
            return new CodeUsageView(codes, codes.Select(x => x.Code).Distinct()
                .ToDictionary(code => code, code => gl.Entries.CountOfSourceOrReason(code, reason)));
        });

    /// The list of the close profit and loss page: years that still have profit-and-loss balances (to be closed; balances include earlier closings, so a year closed and then posted to again is closed for the rest), and each posted closing.
    /// Years newest first. Amount = profit transferred to retained earnings (negative for a loss); offset account = the retained earnings account; the document number of one to be closed is the one this run would use.
    public IReadOnlyList<CloseListRow> CloseList(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var n = NamesView.OfSetup(gl);
            string Retained() { try { return n.Acc(gl.RetainedEarningsId); } catch (ArgumentException) { return L.T("(4104 not set)"); } }
            var runs = gl.Registers.OfSource("CLOSEINC")
                .Select(r => (Reg: r, Lines: gl.Entries.RangeByNo(r.From, r.To).ToList())).Where(x => x.Lines.Count > 0).ToList();
            var list = new List<CloseListRow>();
            foreach (var year in gl.Entries.DistinctYears())
            {
                var g = gl.Entries.Between(new DateTime(year, 1, 1), new DateTime(year, 12, 31)).Where(e => gl.InfoOf(e.AccountId).IncomeStatement).ToList();
                if (g.Count == 0) continue;
                var accs = g.GroupBy(e => e.AccountId).Count(a => a.Sum(e => e.Debit - e.Credit) != 0);
                if (accs == 0) continue;
                var done = runs.Count(x => x.Lines[0].Date.Year == year);
                list.Add(new(L.T("To carry forward"), done == 0 ? L.T("Carry forward {0}", year) : L.T("Carry forward {0}-{1}", year, done + 1), 0, year, new DateTime(year, 12, 31), accs,
                    Retained(), -g.Sum(e => e.Debit - e.Credit)));
            }
            foreach (var (r, es) in runs)
            {
                var re = es.FirstOrDefault(e => !gl.InfoOf(e.AccountId).IncomeStatement) ?? es[^1];
                list.Add(new(L.T("Posted"), es[0].DocNo, r.No, es[0].Date.Year, es[0].Date, es.Count(e => e != re), n.Acc(re.AccountId), re.Credit - re.Debit));
            }
            return list.OrderByDescending(x => x.Year).ThenBy(x => L.Norm(x.Status) == "To carry forward" ? 0 : 1).ThenByDescending(x => x.RegisterNo).ToList();
        });

    /// The G/L entry list page: entries by the filter (paired reversed entries hidden by "Show reversed"), together with the analysis mode fields and drop-down options.
    public EntryListView EntryList(Caller c, EntryFilter f) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            static bool DimMatch(string? value, string? filter) =>
                string.IsNullOrWhiteSpace(filter) || (L.Norm(filter.Trim()) == "(empty)" ? value == null : value == filter.Trim());
            bool Match(GlEntry e) =>
                (string.IsNullOrWhiteSpace(f.Account) || gl.AccountMatches(e, f.Account.Trim())) &&
                (f.From == null || e.Date >= f.From) && (f.To == null || e.Date <= f.To) &&
                (string.IsNullOrWhiteSpace(f.Doc) || e.DocNo.Equals(f.Doc.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                DimMatch(e.Dept, f.Dept) && DimMatch(e.Project, f.Project) &&
                (f.SourceCode == null || e.SourceCode == f.SourceCode) && (f.ReasonCode == null || e.ReasonCode == f.ReasonCode) &&
                (f.Register == null || e.RegisterNo == f.Register) &&
                (f.Closing != false || !e.Closing);
            var cancelled = gl.CancelledDocs();
            // First narrow by register or date range, and the other conditions (account code range, dimension "(empty)" etc.) are filtered in this set of rows.
            var rows = (f.Register is int reg ? gl.Entries.OfRegisterNo(reg) : gl.Entries.Between(f.From, f.To))
                .Where(Match).Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)).ToList();
            return new EntryListView(rows, AnalysisApp.Materialized(Analysis.For(gl, "gl-entries"), rows),
                gl.M.SourceCodes.ToList(), gl.M.ReasonCodes.ToList());
        });

    /// For document links: which document system ids exist, and the system id that a document number (case-insensitive, the one that appears first) corresponds to.
    public DocRefsView DocRefs(Caller c) => DocRefs(c, Permissions.GlRead);

    /// Same as above, checked by the read permission of the page calling it (document links on the receivables, payables and bank pages).
    public DocRefsView DocRefs(Caller c, string readPermission) =>
        exec.Read(c, readPermission, gl =>
        {
            var byNo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in gl.Docs.ScanAll()) byNo.TryAdd(d.No, d.Id);
            return new DocRefsView(gl.Docs.ScanAll().Select(d => (int)d.Id).ToHashSet(), byNo);
        });

    static string AdjPrefix => L.T("Adjust cost ");

    /// The candidate document numbers for Find entries: posted documents (newest first), plus the document numbers that only have entries (adjust cost, closing); also the 10 most recently posted.
    public DocCandidatesView DocCandidates(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            string Party(int id) => id == 0 ? "" : gl.M.ContactById(id)?.Name ?? "";
            var posted = gl.Docs.Posted().OrderByDescending(d => d.RegisterNo).ToList();
            var map = new Dictionary<string, DocCandView>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in posted)
                map.TryAdd(d.No, new(d.No, d.Kind.Text(), d.Date, Party(d.ContactId)));
            foreach (var e in gl.Entries.WithoutDoc())
                map.TryAdd(e.DocNo, new(e.DocNo, e.DocNo.StartsWith(AdjPrefix) ? L.T("Adjust cost") : L.T("Carry-forward"), e.Date, ""));
            return new DocCandidatesView(posted.Take(10).Select(d => new DocCandView(d.No, d.Kind.Text(), d.Date, Party(d.ContactId))).ToList(),
                map.Values.ToList());
        });

    /// Find entries: the entries of one document number (case-insensitive; the posting date can be limited) in each table.
    public DocEntriesView DocEntries(Caller c, string doc, DateTime? date) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            bool On(DateTime d) => date == null || d.Date == date.Value.Date;
            var docNo = gl.Doc(doc)?.No ?? gl.Entries.FindDocNo(doc) ?? doc.Trim();
            var d = gl.Doc(docNo);
            var adj = AdjPrefix + docNo;
            var orig = d == null && docNo.StartsWith(AdjPrefix) ? gl.Doc(docNo[AdjPrefix.Length..]) : null;
            var iles = gl.Iles.OfDocNo(docNo).Where(e => On(e.Date)).ToList();
            var ileNos = iles.Select(e => e.No).ToHashSet();
            var bank = gl.BankEntries.OfDocNo(docNo).Where(e => On(e.Date)).ToList();
            var docEntries = gl.Entries.OfDocNo(docNo);
            return new DocEntriesView(docNo, d?.Id, d?.Kind.Text(), d?.Date, d == null || d.ContactId == 0 ? "" : gl.M.ContactById(d.ContactId)?.Name ?? "",
                d == null ? 0 : d.Kind == GlKind.Journal ? d.Lines.Sum(l => l.Debit) : d.Lines.Sum(l => Money.Round(Math.Abs(l.Qty) * l.Price)),
                d?.Currency ?? "",
                d == null ? 0 : gl.Entries.OfDocNo(adj).Count, orig?.Id, orig?.No,
                docEntries.Where(e => date == null || e.Date == date).Select(e => e.Date).Distinct().OrderBy(x => x).ToList(),
                docEntries.Where(e => On(e.Date)).ToList(),
                gl.CvEntries.OfSide(CvSide.Customer).Where(e => e.DocNo == docNo && On(e.Date)).ToList(),
                gl.CvEntries.OfSide(CvSide.Vendor).Where(e => e.DocNo == docNo && On(e.Date)).ToList(),
                gl.DtlEntries.OfSide(CvSide.Customer).Where(e => e.DocNo == docNo && On(e.Date)).ToList(),
                gl.DtlEntries.OfSide(CvSide.Vendor).Where(e => e.DocNo == docNo && On(e.Date)).ToList(),
                bank,
                gl.VatEntries.OfDocNo(docNo).Where(v => On(v.PostingDate)).ToList(),
                gl.WhtEntries.OfDocNo(docNo).Where(w => On(w.Date)).ToList(),
                iles,
                gl.Values.OfIlesOrDoc(ileNos, docNo).Where(v => ileNos.Contains(v.IleNo) || (v.DocNo == docNo && On(v.Date))).ToList(),
                bank.ToDictionary(e => e.No, gl.BankCodeOf),
                iles.ToDictionary(e => (int)e.No, e => gl.Values.OfIle(e.No).Sum(v => v.Amount)));
        });

    /// For picking an account: all accounts (sorted by code), marking whether direct posting is allowed.
    public IReadOnlyList<AccountPickView> AccountChoices(Caller c) => AccountChoices(c, Permissions.GlRead);

    /// Same as above, checked by the read permission of the page calling it (the account picker input is also used on the setup, inventory etc. pages).
    public IReadOnlyList<AccountPickView> AccountChoices(Caller c, string readPermission) =>
        exec.Read(c, readPermission, gl => gl.M.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal)
            .Select(a => new AccountPickView(a.Id, a.Code, a.Name, a.Label, gl.InfoOf(a.Id).Type == AccType.Posting, gl.KindOf(a.Id))).ToList());

    /// The document name in the breadcrumb: type + number; null when there is no such document.
    public string? DocTitle(Caller c, int id) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Doc(id) is { } d ? $"{d.Kind.Text()} {d.No}" : null);

    // ---------- Permissions, approval amounts (worked out before posting) ----------

    static string DocPermission(string? type) => type switch
    {
        "sale" => Permissions.ArWrite,
        "purchase" => Permissions.ApWrite,
        "receipt" or "adjustment" or "transfer" => Permissions.InventoryWrite,
        _ => Permissions.GlPost
    };

    /// Approval check before posting a voucher; the MCP's confirmation of a journal voucher also uses this one.
    internal static PostingApprovalCheck? DocApproval(GlBook gl, DocReq r)
    {
        ApprovalDocType? docType = r.Type switch
        {
            "sale" => ApprovalDocType.SalesInvoice,
            "purchase" => ApprovalDocType.PurchaseInvoice,
            "manual" => ApprovalDocType.Voucher,
            "receipt" => ApprovalDocType.PurchaseOrder,
            _ => null
        };
        if (docType is not { } dt) return null;
        var amount = (r.Lines ?? []).Sum(l =>
        {
            if (l.Debit != 0) return Math.Abs(l.Debit);
            var price = l.Price;
            if (price == 0 && !string.IsNullOrWhiteSpace(l.Item))
            {
                var item = gl.M.Items.ScanAll().FirstOrDefault(x => x.Name == l.Item || x.No == l.Item);
                if (item != null)
                {
                    price = r.Type == "sale"
                        ? gl.EffectivePrice(item)
                        : (gl.LastDirectCost(item) > 0 ? gl.LastDirectCost(item) : item.StandardCost);
                }
            }
            return Math.Abs(l.Qty * price);
        });
        var currency = string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode;
        return new PostingApprovalCheck(dt, r.ExternalDocNo ?? "", amount, currency);
    }
}
