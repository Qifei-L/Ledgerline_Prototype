using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Application.Bulk;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using System.Text.Json.Serialization;

namespace Ledgerline.Application.Ledger;

/// 模块开关: module = Trade / Inventory / Manufacturing / ... or its Chinese name.
public record ModuleSwitchReq(string Module, bool On);

public sealed record AccountView(int Id, string Code, string Name, string Label);
public sealed record AccountPickView(int Id, string Code, string Name, string Label, bool Posting, AccKind Kind = AccKind.None);
public sealed record AccountCodeView(int Id, string Code, string Name);
public sealed record AccountSettingsView(string Code, bool Blocked, bool DirectPosting, string? FxValuationAccount);
/// 科目卡片。PartyAccount: a customer / vendor posting group's receivables or payables account (only these take an
/// 汇率重估调整科目). HasEntries: it has G/L entries, so it cannot be deleted. DimsOn: 维度规则 is on, so default dimensions can be set.
/// Kind: 科目类型 (None on heading and total rows). Uses: the posting groups that use it as their control account; while
/// there are any, its type stays. DirectPosting is as it applies: off on every control type.
public sealed record AccountCardView(int Id, string Code, string Name, bool Posting, bool Blocked, bool DirectPosting, string? Dept, string? Project,
    bool PartyAccount, string? FxValuationAccount, bool HasEntries, bool DimsOn, AccKind Kind, IReadOnlyList<string> Uses);
public sealed record ChartRowView(int Id, string Code, string Name, string Type, string Totaling, int Indent, bool Blocked, bool DirectPosting,
    string? FxValuationAccount, decimal NetChange, decimal Balance);
public sealed record ModuleView(string Module, string Name, bool On);
public sealed record TimeRegisterView(string User, string Date, string FirstAt, string LastAt, int Minutes, int Postings);
public sealed record GlSettingsView(bool ShowReversed, string CorrectionDefault, string AllowFrom, string AllowTo);
/// Time 是这本账时区的时间（有实际 UTC 时刻的按它换算，旧记录用原来记的时间）；User 没有记下人的显示「—」；Channel 是 页面 / 接口 / MCP / AI / 后台任务。
public sealed record ChangeLogView(int No, string Time, string User, string Table, string Record, string Field, string? Old, string? New, string Type,
    string Channel = "");
public sealed record ResetView(string Company, string Book);
public sealed record BudgetSavedView(int Rows);
public sealed record NavigateView(string Doc, string? Date, int GlEntries, int ItemLedgerEntries, int ValueEntries, int ContactEntries, int VatEntries);
public sealed record PeriodWindowView(string From, string To);
public sealed record ClosedPeriodsView(IReadOnlyList<string> ClosedMonths, string AllowFrom, string AllowTo);
public sealed record MonthClosedView(string Closed, IReadOnlyList<string> ClosedMonths);
public sealed record MonthReopenedView(string Reopened, IReadOnlyList<string> ClosedMonths);
/// 凭证单：草稿或已过账；PostedDocument 是过账出的普通凭证单号（未过账时为 null）。
public sealed record VoucherView(int Id, string No, string Date, string? ReasonCode, string Memo, string Status, string? PostedDocument,
    IReadOnlyList<VoucherLineView> Lines, string? VatDate = null, string? Dept = null, string? Project = null, string? DocumentDate = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}
/// 凭证单的一行：科目代码和「代码 名称」（银行账户行为银行账户代码）、说明、借方、贷方、部门、项目；
/// 带税行的进项 / 销项（purchase / sale）、税种代码、税基；分摊。
public sealed record VoucherLineView(int LineNo, string Account, string AccountLabel, string Description, decimal Debit, decimal Credit,
    string? Dept, string? Project, string? Bank = null, string? TaxType = null, IReadOnlyList<string>? Taxes = null, decimal? VatBaseAmount = null,
    IReadOnlyList<AllocReq>? Allocations = null);
/// 凭证单页（界面只读）：原因代码、银行账户（代码、名称、币种）、税种（未冻结）、分摊开没开。
public sealed record VoucherPageData(List<GroupCode> ReasonCodes, IReadOnlyList<(string Code, string Name, string Currency)>? Banks = null,
    IReadOnlyList<(string Code, string Name)>? Taxes = null, bool AllocationOn = false);

/// 试算平衡表：给了起止日期是期间表（期初、本期、期末），否则是截至某日的余额表。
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
/// 科目表页（界面只读）：科目表、按科目系统号的净变动 / 余额 / 借方 / 贷方、每个科目的（净变动, 余额）、明细科目、允许过账起止。
public sealed record CoaPageData(List<(Account Acc, AccInfo Info, int Indent)> Chart, Dictionary<int, decimal> Net, Dictionary<int, decimal> Bal,
    Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit, IReadOnlyDictionary<int, (decimal Net, decimal Balance)> Amounts,
    List<(int Id, string Code)> PostingAccounts, DateTime AllowFrom, DateTime AllowTo, IReadOnlyDictionary<int, AccKind> Kinds);

/// 总账应用层：公司、科目、记账凭证、冲销、期间、年结、预算、科目表、总账分录、试算平衡、模块开关、总账设置。
/// 每个方法先经过 BookCommandExecutor（权限、锁、要过账的先过审批），写操作再记审计；返回只读数据。
public sealed class LedgerApp(BookCommandExecutor exec, MultiBookManager books)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    // ---------- 公司 ----------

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

    // ---------- 科目 ----------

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

    /// 科目卡片: one account's settings, as the chart page's card shows and edits them.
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

    /// 科目类型 of one account; 资产负债表 / 损益表 follows it. Refused while a posting group needs another type.
    public string SetAccountKind(Caller c, string code, AccKind kind) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountSettingsChanged, gl =>
        {
            gl.SetKind(gl.M.AccByCode(code), kind);
            return code;
        }, v => v);

    /// 删除科目: refused when it has entries, or (检查科目使用情况 on) when a setup still points to it.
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

    // ---------- 模块开关、登记时间 ----------

    /// 模块开关 (per book): 总账、税务、应收应付、银行 always on; the rest can be turned off.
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

    /// 用户过账时间登记 (总账设置 / 用户设置 · 登记时间).
    public IReadOnlyList<TimeRegisterView> TimeRegister(Caller c, string? user) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.TimeRegister.OfUser(user).OrderBy(e => e.Date).ThenBy(e => e.User)
            .Select(e => new TimeRegisterView(e.User, D(e.Date), e.FirstAt.ToString("HH:mm:ss"), e.LastAt.ToString("HH:mm:ss"), e.Minutes, e.Postings))
            .ToList());

    // ---------- 总账设置、更改日志、默认维度、预算 ----------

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

    // ---------- 记账凭证、冲销、年结 ----------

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

    // ---------- 凭证单（草稿 → 过账成普通凭证） ----------

    public IReadOnlyList<VoucherView> Vouchers(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => gl.M.Vouchers.ScanAll().Select(d => Voucher(gl, d)).ToList());

    public VoucherView Voucher(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl =>
            Voucher(gl, gl.M.Vouchers.ByNo(no) ?? throw new ArgumentException(L.T("Voucher not found: {0}", no))));

    /// no = null 新建；否则改这张未过账的凭证单。借贷可以先不平，过账时才查。
    public VoucherView SaveVoucher(Caller c, string? no, VoucherReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Voucher draft")), AuditAction.LedgerVoucherSaved,
            gl => Voucher(gl, VoucherOps.SaveVoucher(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteVoucher(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Voucher draft")), AuditAction.LedgerVoucherDeleted,
            gl => new DeletedView<string>(VoucherOps.DeleteVoucher(gl.M, no).No), v => v.Deleted);

    /// 过账：和记账凭证（Post、MCP 记账凭证）同一条路 —— 同一权限、同一审批检查、GlOps.Post。
    public VoucherView PostVoucher(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Check(gl => DocApproval(gl, VoucherOps.PostReq(gl.M, no))),
            AuditAction.LedgerDocumentPosted, gl => Voucher(gl, VoucherOps.PostVoucher(gl, no)), v => $"{v.No} → {v.PostedDocument}");

    /// 凭证单页（界面只读）：原因代码。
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

    /// 批量生成演示单据并过账（压力测试用）。
    public object Bulk(Caller c, BulkReq? r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Bulk import")), AuditAction.LedgerBulkLoaded, gl =>
        {
            r ??= new BulkReq();
            return Ledgerline.Application.Bulk.Bulk.Load(gl, r, Ledgerline.Application.Bulk.Bulk.Generate(r));
        }, _ => $"{r?.Documents ?? new BulkReq().Documents} documents");

    // ---------- 期间 ----------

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

    // ---------- 查询 ----------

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
            // 科目筛选在数据库里做：先按代码（或范围 / 竖线列表）找出匹配的科目系统号，再按它们取分录；取回的分录照旧再过一遍 AccountMatches（结果不变）。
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

    // ---------- 界面 ----------

    /// 账本里的今天（按账套时区）。
    public DateTime Today(Caller c) => exec.Read(c, Permissions.BooksRead, gl => gl.Today());

    /// 工作日期（报表、新单据的默认日期）。
    public DateTime WorkDate(Caller c) => exec.Read(c, Permissions.BooksRead, gl => gl.WorkDate);

    /// 新单据默认的过账日期：工作日期在允许过账范围里就用它，否则今天，再否则允许过账的最后一天。
    public DateTime DefaultPostDate(Caller c) => exec.Read(c, Permissions.BooksRead, DefaultPostDateOf);

    /// 单据选了往来方后页面带出的默认值（往来方卡片上的）：价格含税、销售员 / 采购员代码。没找到往来方 = 都空。
    public (bool PricesIncludeTax, string? Person) PartyDocDefaults(Caller c, string? contact, bool sales) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            var p = string.IsNullOrWhiteSpace(contact) ? null
                : gl.M.Contacts.ByNameIgnoreCase(contact.Trim());
            if (p == null) return (false, (string?)null);
            var side = sales ? p.Cust : p.Vend;
            return (side.PricesIncludingVat, side.PersonCode == "" ? null : side.PersonCode);
        });

    /// 单据「地址」区可选的地址（标签、分栏的地址）。销售：往来方主地址 + 卡片上的收货地址；采购：各仓库地址 + 供应商主地址 + 订单地址。
    /// ShipTo / BillTo 是选往来方时带出的默认：销售 = 卡片默认收货地址（没有就主地址）/ 主地址；采购 = 所选仓库地址 / 供应商主地址。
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
        // 只有名称、没有地址的不算地址。
        if (new[] { address, address2, postCode, city, county }.All(string.IsNullOrWhiteSpace)) return null;
        return new DocAddress(name, address, address2, postCode, city, county, country, contact, phone).Clean();
    }

    /// 销售员 / 采购员列表（代码、姓名）。
    public IReadOnlyList<(string Code, string Name)> Salespeople(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => (IReadOnlyList<(string, string)>)gl.M.Salespeople.OrderBy(s => s.Code).Select(s => (s.Code, s.Name)).ToList());

    /// 单据上「1 外币 = x 本位币」显示用：货币汇率表在这天的汇率（本位币、没有币种或没有这天的汇率为 null）和本位币代码。
    public (decimal? Rate, string BaseCurrency) TableRate(Caller c, string? currency, DateTime date) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            decimal? rate = null;
            if (!string.IsNullOrEmpty(currency))
                rate = gl.M.ExchRates.LatestOnOrBefore(currency, date.Date)?.Rate;
            return (rate, gl.M.Company.Currency);
        });

    /// 单据上的平行币种汇率框（每个平行币种一个，「1 本位币 = x 平行币种」）：币种、小数位、本位币，和汇率表在换算日期
    /// （过账日期，或币种设成按单据日期时的单据日期）那天的汇率（没有为 null）。没有平行币种时为空。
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

    /// 表格上用的名称对照（科目、往来方、仓库、商品、税种）。
    public NamesView Names(Caller c) => exec.Read(c, Permissions.GlRead, NamesView.Of);

    /// 同上，按调用它的页面的读权限查（应收、库存、税务等页面上的表格也要名称对照，不要求总账读权限）。
    public NamesView Names(Caller c, string readPermission) => exec.Read(c, readPermission, NamesView.Of);

    /// 总账分录表上的链接：调整成本分录（「调整成本 SI-033」）改的原单据，冲销 / 被冲销的那条分录的单据号。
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

    /// 已过账单据卡片：按单据号（有时）或系统号找；没有时为 null。单据、往来方、冲的 / 被冲的单据、录入的行、
    /// 收货开票情况、附加费分配和收货单行用到的商品分类账分录、行上的商品、附加费描述、税种标签、本单据的总账分录（界面只读）。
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

    /// 单据卡片上的「预览冲销过账」：算出冲销（或贷项）会过的分录，不保存。
    public PostingPreview CorrectionPreview(Caller c, int docId) =>
        exec.Read(c, Permissions.GlRead, gl => gl.PreviewCorrection(gl.Doc(docId) ?? throw new ArgumentException(L.T("Document #{0} not found", docId))));

    /// 科目表页（界面只读）：科目表（带类型和缩进）、期间内按科目的净变动 / 截止余额 / 借方 / 贷方发生额、每个科目的（净变动, 余额）、
    /// 明细科目（系统号和代码）、允许过账的起止日期。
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

    /// 科目表页的「新增」：一个过账科目（带科目类型，资产负债表 / 损益表跟着类型），或一行合计起 / 合计止 / 合计（带合计范围）。
    public AccountView AddChartAccount(Caller c, AccountReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.LedgerAccountCreated, gl =>
        {
            var a = GlOps.AddGlAccount(gl, r);
            return new AccountView(a.Id, a.Code, a.Name, a.Label);
        }, v => v.Code);

    /// 试算平衡表页的页脚：账簿允许过账的起止日期（界面只读）。
    public (DateTime From, DateTime To) PostingWindow(Caller c) =>
        exec.Read(c, Permissions.ReportsRead, gl => (gl.AllowFrom, gl.AllowTo));

    /// 科目明细账页（界面只读）：每个明细科目的期初、期间内逐笔分录和期末。科目：都不给 = 全部明细科目；只给一个 = 这一个；
    /// 两个都给 = 代码在这个范围里的（按文字比较，同科目范围筛选）。和试算平衡表（TrialBalance）用同样的算法：期初 = gl.Balances(开始日前一天)，
    /// 本期借贷 = gl.Turnover(from, to, withClosing)，逐笔分录用同样的日期和结转条件筛出；includeZero 为 false 时
    /// 跳过期初、本期、期末都为零的科目（同试算平衡表的「含零余额」）。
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
            // 单据链接同总账分录表：分录自己的单据；调整成本分录（「调整成本 SI-033」）打开它改的原单据。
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

    /// 首页 AI 助手的账套概况：科目数、已过账单据数、总账分录数（界面只读）。
    public BookCountsView BookCounts(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => new BookCountsView(gl.M.Accounts.Count, gl.Docs.CountPosted(), gl.Entries.Count));

    /// 首页 AI 助手：账套里全部单据的单号（认出回答里的单号用，界面只读）。
    public IReadOnlyList<string> DocNumbers(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => gl.Docs.ScanAll().Select(d => d.No).ToList());

    /// 首页 AI 助手的「@」提示：按输入找单据（新的在前）、客户、供应商、商品，各取前几条（界面只读）。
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

    /// 已过账单据列表：已过账的单据（按过账记录排，已作废的按「显示已冲销」隐藏；item 有值时只要有这个商品的单据，界面只读），
    /// 往来方名、冲的单据号、冲它的单据号、金额（按单据系统号）。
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

    /// 已过账单据列表的金额：普通凭证是借方合计；库存调整、存货重估、生产领料 / 完工的行上没有单价，金额是本单据自己的价值分录
    /// 增加合计 + |减少合计|（和原来库存调整单页的「增加金额」「减少金额」同一来源）；仓库调拨一出一进净额为零，取调动的价值（正的一边）；
    /// 其余单据（发票、贷项 / 借项、收发货、退货收发货）按行 |数量| × 单价。
    static decimal DocAmount(GlDoc d, Func<IEnumerable<ValueEntry>> valuesOf) => d.Kind switch
    {
        GlKind.Journal => d.Lines.Sum(l => l.Debit),
        GlKind.Transfer => valuesOf().Where(v => v.Amount > 0).Sum(v => v.Amount),
        GlKind.Adjustment or GlKind.Revaluation or GlKind.ProductionConsumption or GlKind.ProductionOutput
            => valuesOf().Where(v => v.Amount > 0).Sum(v => v.Amount) - valuesOf().Where(v => v.Amount < 0).Sum(v => v.Amount),
        _ => d.Lines.Sum(l => Money.Round(Math.Abs(l.Qty) * l.Price)),
    };

    /// 已过账单据从哪张单过来的：库存调整看盘点、组装、库存收货单 / 发货单；其余用单据自己记的来源。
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

    /// 实际过账时刻在账套时区里的时间；旧记录没有记下的显示「—」。
    string PostedAtText(Caller c, DateTime? utc) =>
        utc is DateTime u ? exec.ToBookTime(c.BookId, u).ToString("yyyy-MM-dd HH:mm") : "—";

    /// 过账记录列表：过账记录（成对冲销掉的按「显示已冲销」隐藏，界面只读）、每条记录的借方合计和冲销说明（按记录号）。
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

    /// 来源代码 / 原因代码页：代码（界面只读）和每个代码用在多少条总账分录上。
    public CodeUsageView CodeUsage(Caller c, bool reason) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var codes = (reason ? gl.M.ReasonCodes : gl.M.SourceCodes).ToList();
            return new CodeUsageView(codes, codes.Select(x => x.Code).Distinct()
                .ToDictionary(code => code, code => gl.Entries.CountOfSourceOrReason(code, reason)));
        });

    /// 结转损益页的清单：还有损益余额的年度（待结转；余额算上以前的结转，所以结转过又记了损益的年度是补结），和每次已过账的结转。
    /// 年度新的在前。金额 = 转入未分配利润的利润（亏损为负）；对方科目 = 未分配利润科目；待结转的单据号是这次运行会用的。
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

    /// 总账分录列表页：按筛选取分录（已冲销的成对分录按「显示已冲销」隐藏），连同分析模式字段和下拉选项。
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
            // 先按登记簿或日期范围缩小，其余条件（科目代码范围、维度「（空）」等）在这批行里筛。
            var rows = (f.Register is int reg ? gl.Entries.OfRegisterNo(reg) : gl.Entries.Between(f.From, f.To))
                .Where(Match).Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)).ToList();
            return new EntryListView(rows, AnalysisApp.Materialized(Analysis.For(gl, "gl-entries"), rows),
                gl.M.SourceCodes.ToList(), gl.M.ReasonCodes.ToList());
        });

    /// 单据链接用：有哪些单据系统号，单号（大小写不论，先出现的那张）对应的系统号。
    public DocRefsView DocRefs(Caller c) => DocRefs(c, Permissions.GlRead);

    /// 同上，按调用它的页面的读权限查（应收、应付、银行页面上的单据链接）。
    public DocRefsView DocRefs(Caller c, string readPermission) =>
        exec.Read(c, readPermission, gl =>
        {
            var byNo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in gl.Docs.ScanAll()) byNo.TryAdd(d.No, d.Id);
            return new DocRefsView(gl.Docs.ScanAll().Select(d => (int)d.Id).ToHashSet(), byNo);
        });

    static string AdjPrefix => L.T("Adjust cost ");

    /// 查找分录的候选单号：已过账单据（新的在前），再加只有分录的单号（调整成本、结转）；另给最近过账的 10 张。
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

    /// 查找分录：一个单号（大小写不论；可限过账日期）在每张表里的分录。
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

    /// 选科目用：全部科目（按代码排），标出能不能直接过账。
    public IReadOnlyList<AccountPickView> AccountChoices(Caller c) => AccountChoices(c, Permissions.GlRead);

    /// 同上，按调用它的页面的读权限查（选科目的输入框在设置、库存等页面上也用）。
    public IReadOnlyList<AccountPickView> AccountChoices(Caller c, string readPermission) =>
        exec.Read(c, readPermission, gl => gl.M.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal)
            .Select(a => new AccountPickView(a.Id, a.Code, a.Name, a.Label, gl.InfoOf(a.Id).Type == AccType.Posting, gl.KindOf(a.Id))).ToList());

    /// 面包屑上的单据名：类型 + 单号；没有这张单据时为 null。
    public string? DocTitle(Caller c, int id) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Doc(id) is { } d ? $"{d.Kind.Text()} {d.No}" : null);

    // ---------- 权限、审批金额（过账前算） ----------

    static string DocPermission(string? type) => type switch
    {
        "sale" => Permissions.ArWrite,
        "purchase" => Permissions.ApWrite,
        "receipt" or "adjustment" or "transfer" => Permissions.InventoryWrite,
        _ => Permissions.GlPost
    };

    /// 凭证过账前的审批检查；MCP 确认记账凭证也用这一个。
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
