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
public sealed record AccountPickView(int Id, string Code, string Name, string Label, bool Posting);
public sealed record AccountCodeView(int Id, string Code, string Name);
public sealed record AccountSettingsView(string Code, bool Blocked, bool DirectPosting, string? FxValuationAccount);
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
    List<(int Id, string Code)> PostingAccounts, DateTime AllowFrom, DateTime AllowTo);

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
        exec.Write(c, Permissions.BooksManage, ApprovalRequirement.Exempt("账套管理"), AuditAction.LedgerCompanyOpened, gl =>
        {
            books.OpenCompany(c.BookId, gl, code);
            return LedgerViews.Company(gl.Company);
        }, v => v.Code);

    public ResetView Reset(Caller c, ResetReq? r) =>
        exec.Write(c, Permissions.BooksManage, ApprovalRequirement.Exempt("账套管理"), AuditAction.LedgerBookReset, gl =>
        {
            gl.Reset(r?.Empty ?? false);
            return new ResetView(gl.Company.Code, r?.Empty == true ? "空账（只有基础设置）" : "演示账簿");
        }, v => $"{v.Company} {v.Book}");

    // ---------- 科目 ----------

    public AccountView AddAccount(Caller c, AccountReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.LedgerAccountCreated, gl =>
        {
            var a = GlOps.AddGlAccount(gl, r);
            return new AccountView(a.Id, a.Code, a.Name, a.Label);
        }, v => v.Code);

    public string RenameAccount(Caller c, string code, RenameReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.LedgerAccountRenamed,
            gl => GlOps.RenameAccount(gl.M, code, r.Name).Label, v => v);

    public AccountSettingsView SetAccountSettings(Caller c, string code, AccountSettingsReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.LedgerAccountSettingsChanged, gl =>
        {
            var i = GlOps.SetAccountSettings(gl, code, r);
            return new AccountSettingsView(code, i.Blocked, i.DirectPosting, i.FxValuationAccountId == 0 ? null : gl.M.Code(i.FxValuationAccountId));
        }, v => v.Code);

    public AccountCodeView RenameAccountCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.LedgerAccountCodeChanged, gl =>
        {
            var a = GlOps.RenameAccountCode(gl.M, id, r.Code);
            return new AccountCodeView(a.Id, a.Code, a.Name);
        }, v => $"#{v.Id} {v.Code}");

    /// 删除科目: refused when it has entries, or (检查科目使用情况 on) when a setup still points to it.
    public DeletedView<string> DeleteAccount(Caller c, string code) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.LedgerAccountDeleted,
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
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.LedgerModuleSwitched, gl =>
        {
            var m = BookModuleText.Parse(r.Module);
            gl.M.SetModule(m, r.On);
            return new ModuleView(m.ToString(), m.Text(), gl.M.ModuleOn(m));
        }, v => $"{v.Module} {(v.On ? "on" : "off")}");

    /// 用户过账时间登记 (总账设置 / 用户设置 · 登记时间).
    public IReadOnlyList<TimeRegisterView> TimeRegister(Caller c, string? user) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.TimeRegister.Where(e => user == null || e.User == user).OrderBy(e => e.Date).ThenBy(e => e.User)
            .Select(e => new TimeRegisterView(e.User, D(e.Date), e.FirstAt.ToString("HH:mm:ss"), e.LastAt.ToString("HH:mm:ss"), e.Minutes, e.Postings))
            .ToList());

    // ---------- 总账设置、更改日志、默认维度、预算 ----------

    public GlSettingsView Settings(Caller c) => exec.Read(c, Permissions.SettingsRead, SettingsOf);

    public GlSettingsView SetSettings(Caller c, SettingsReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.LedgerSettingsChanged, gl =>
        {
            GlOps.SetSettings(gl, r);
            return SettingsOf(gl);
        });

    static GlSettingsView SettingsOf(GlBook gl) =>
        new(gl.ShowReversed, gl.CorrectionDefault ? "红字" : "反方向", D(gl.AllowFrom), D(gl.AllowTo));

    public IReadOnlyList<ChangeLogView> ChangeLog(Caller c, string? table, string? record, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.ChangeLog
            .Where(x => (table == null || x.Table == table) && (record == null || x.Record.Contains(record)))
            .Select(x => (x, At: x.AtUtc is DateTime u ? exec.ToBookTime(c.BookId, u) : x.Time))
            .Where(r => (from == null || r.At >= from) && (to == null || r.At < to.Value.AddDays(1)))
            .Select(r => new ChangeLogView(r.x.No, r.At.ToString("yyyy-MM-dd HH:mm"),
                r.x.User == "" ? "—" : r.x.User, r.x.Table, r.x.Record, r.x.Field, r.x.Old, r.x.New, r.x.Type,
                r.x.Channel?.Text() ?? "—")).ToList());

    public string SetDefaultDims(Caller c, DimDefaultReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.LedgerDefaultDimensionsChanged,
            gl => GlOps.SetDefaultDims(gl, r), _ => $"{r.Table} {r.Key}");

    public BudgetSavedView SetBudget(Caller c, List<BudgetReq> rows) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.LedgerBudgetSaved, gl =>
        {
            foreach (var b in rows) GlOps.SetBudget(gl, b);
            return new BudgetSavedView(rows.Count);
        }, v => $"{v.Rows} rows");

    // ---------- 记账凭证、冲销、年结 ----------

    public PostedView Post(Caller c, DocReq r) =>
        exec.Write(c, DocPermission(r.Type), ApprovalRequirement.Check(gl => DocApproval(gl, r)), AuditAction.LedgerDocumentPosted,
            gl => LedgerViews.Timed(gl, () => GlOps.Post(gl, r)), v => v.Document.No);

    public PostedView Reverse(Caller c, string no, ReverseReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.LedgerDocumentReversed,
            gl => LedgerViews.Timed(gl, () => GlOps.Reverse(gl, no, r)), v => $"{no} → {v.Document.No}");

    public RegisterView ReverseTransaction(Caller c, int entryNo, ReverseReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.LedgerTransactionReversed,
            gl => LedgerViews.Register(gl, gl.ReverseTransaction(entryNo, r?.Correction, r?.ReasonCode)), v => $"#{entryNo} → register {v.Register}");

    public RegisterView ReverseRegister(Caller c, int registerNo, ReverseReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.LedgerRegisterReversed,
            gl => LedgerViews.Register(gl, gl.ReverseRegister(registerNo, r?.Correction, r?.ReasonCode)), v => $"register {registerNo} → {v.Register}");

    public RegisterView CloseYear(Caller c, CloseYearReq r) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt("期间管理"), AuditAction.LedgerYearClosed,
            gl => LedgerViews.Register(gl, gl.CloseYear(r.Year, r.Account == null ? gl.RetainedEarningsId : gl.M.AccByCode(r.Account))),
            v => $"{r.Year} → register {v.Register}");

    /// 批量生成演示单据并过账（压力测试用）。
    public object Bulk(Caller c, BulkReq? r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt("批量导入"), AuditAction.LedgerBulkLoaded, gl =>
        {
            r ??= new BulkReq();
            return Ledgerline.Application.Bulk.Bulk.Load(gl, r, Ledgerline.Application.Bulk.Bulk.Generate(r));
        }, _ => $"{r?.Documents ?? new BulkReq().Documents} documents");

    // ---------- 期间 ----------

    public PeriodWindowView SetPeriod(Caller c, PeriodReq r) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt("期间管理"), AuditAction.LedgerPostingWindowChanged, gl =>
        {
            GlOps.SetPeriod(gl, r);
            return new PeriodWindowView(D(gl.AllowFrom), D(gl.AllowTo));
        }, v => $"{v.From}..{v.To}");

    public ClosedPeriodsView ClosedPeriods(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => new ClosedPeriodsView(gl.ClosedMonths.OrderBy(x => x).ToList(), D(gl.AllowFrom), D(gl.AllowTo)));

    public MonthClosedView CloseMonth(Caller c, int year, int month) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt("期间管理"), AuditAction.LedgerMonthClosed, gl =>
        {
            var ym = gl.CloseMonth(year, month);
            return new MonthClosedView(ym, gl.ClosedMonths.OrderBy(x => x).ToList());
        }, v => v.Closed);

    public MonthReopenedView ReopenMonth(Caller c, int year, int month) =>
        exec.Write(c, Permissions.GlClose, ApprovalRequirement.Exempt("期间管理"), AuditAction.LedgerMonthReopened, gl =>
        {
            var ym = gl.ReopenMonth(year, month);
            return new MonthReopenedView(ym, gl.ClosedMonths.OrderBy(x => x).ToList());
        }, v => v.Reopened);

    // ---------- 查询 ----------

    public NavigateView Navigate(Caller c, string doc, DateTime? date) =>
        exec.Read(c, Permissions.GlRead, gl => new NavigateView(doc, date?.ToString("yyyy-MM-dd"),
            gl.Entries.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            gl.Iles.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            gl.Values.Count(v => v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc),
            gl.Entries.Count(e => e.DocNo == doc && gl.M.PartyAccounts().Contains(e.AccountId)),
            gl.VatEntries.Count(v => v.DocNo == doc && (date == null || v.PostingDate == date))));

    public IReadOnlyList<EntryView> Entries(Caller c, string? account, string? doc, DateTime? from, DateTime? to, string? dept, string? project) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Entries
            .Where(e => account == null || gl.AccountMatches(e, account))
            .Where(e => doc == null || e.DocNo == doc)
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .Where(e => (dept == null || e.Dept == dept) && (project == null || e.Project == project))
            .Select(e => LedgerViews.Entry(gl, e)).ToList());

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
        exec.Read(c, Permissions.GlRead, gl => gl.Docs.Where(d => d.Posted)
            .Select(d => new DocRowView(d.No, d.Kind.Text(), D(d.Date), gl.CorrectedBy(d)?.No)).ToList());

    public DocView Document(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl => LedgerViews.Doc(gl, gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}")));

    public IReadOnlyList<RegisterRowView> Registers(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Registers.Select(r => new RegisterRowView(r.No, r.What, r.SourceCode, r.From, r.To)).ToList());

    // ---------- 界面 ----------

    /// 账本里的今天（按账套时区）。
    public DateTime Today(Caller c) => exec.Read(c, Permissions.BooksRead, gl => gl.Today());

    /// 工作日期（报表、新单据的默认日期）。
    public DateTime WorkDate(Caller c) => exec.Read(c, Permissions.BooksRead, gl => gl.WorkDate);

    /// 新单据默认的过账日期：工作日期在允许过账范围里就用它，否则今天，再否则允许过账的最后一天。
    public DateTime DefaultPostDate(Caller c) => exec.Read(c, Permissions.BooksRead, DefaultPostDateOf);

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
            const string adj = "调整成本 ";
            var docs = new Dictionary<string, int>();
            foreach (var no in rows.Where(e => e.DocId == 0 && e.DocNo.StartsWith(adj)).Select(e => e.DocNo[adj.Length..]).Distinct())
                if (gl.Doc(no) is { } d) docs[no] = d.Id;
            var entryDocs = new Dictionary<int, string>();
            foreach (var n in rows.SelectMany(e => new[] { e.ReversedByNo, e.ReversalOfNo }).Where(n => n != 0).Distinct())
                if (gl.Entries.ElementAtOrDefault(n - 1) is { } x) entryDocs[n] = x.DocNo;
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
                foreach (var a in l.Assign) iles[a.IleNo] = gl.Iles[a.IleNo - 1];
                if (l.ReceiptIleNo != 0) iles[l.ReceiptIleNo] = gl.Iles[l.ReceiptIleNo - 1];
            }
            var itemIds = d.Lines.Select(l => l.ItemId).Concat(iles.Values.Select(i => i.ItemId)).Where(x => x != 0).Distinct();
            var items = new Dictionary<int, Item>();
            foreach (var x in itemIds) if (gl.M.ItemById(x) is { } it) items[x] = it;
            var invoices = receipt
                ? d.Lines.Select(l => l.IleNo).Distinct().ToDictionary(n => n, n => string.Join("、", gl.Docs.Where(x => x.Posted && x.Lines.Any(y => y.ReceiptIleNo == n)).Select(x => x.No)))
                : new Dictionary<int, string>();
            return new DocCardData(d, d.ContactId != 0 ? gl.M.ContactById(d.ContactId) : null,
                d.AppliesToDocId != 0 ? gl.Doc(d.AppliesToDocId)?.No : null, gl.CorrectedBy(d),
                d.Kind == GlKind.Journal ? gl.EnteredLines(d) : [],
                receipt ? gl.InvoicedQtys() : new Dictionary<int, decimal>(), invoices, iles, items,
                gl.M.ItemCharges.GroupBy(x => x.No).ToDictionary(g => g.Key, g => g.First().Description),
                d.Lines.ToDictionary(l => l, l => gl.M.TaxLabels(l.TaxIds)),
                d.Lines.Any(l => l.TaxIds.Any(t => gl.M.Tax(t)?.PriceIncluded == true)), gl.DecimalsOf(d.Currency),
                gl.Entries.Where(e => e.DocId == d.Id).ToList(),
                d.PostedBy == "" ? "—" : d.PostedBy, PostedAtText(c, d.PostedAtUtc));
        });

    /// 单据卡片上的「预览冲销过账」：算出冲销（或贷项）会过的分录，不保存。
    public PostingPreview CorrectionPreview(Caller c, int docId) =>
        exec.Read(c, Permissions.GlRead, gl => gl.PreviewCorrection(gl.Doc(docId) ?? throw new ArgumentException($"找不到单据 #{docId}")));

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
                gl.AllowFrom, gl.AllowTo);
        });

    /// 科目表页的「新增科目」：按代码和名称加一个明细科目，并标上是不是损益类。
    public AccountView AddChartAccount(Caller c, AccountReq r, bool incomeStatement) =>
        exec.Write(c, Permissions.GlCoaManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.LedgerAccountCreated, gl =>
        {
            var a = GlOps.AddAccount(gl.M, r);
            gl.InfoOf(a.Id).IncomeStatement = incomeStatement;
            return new AccountView(a.Id, a.Code, a.Name, a.Label);
        }, v => v.Code);

    /// 试算平衡表页的页脚：账簿允许过账的起止日期（界面只读）。
    public (DateTime From, DateTime To) PostingWindow(Caller c) =>
        exec.Read(c, Permissions.ReportsRead, gl => (gl.AllowFrom, gl.AllowTo));

    /// 首页 AI 助手的账套概况：科目数、已过账单据数、总账分录数（界面只读）。
    public BookCountsView BookCounts(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => new BookCountsView(gl.M.Accounts.Count, gl.Docs.Count(d => d.Posted), gl.Entries.Count));

    /// 首页 AI 助手：账套里全部单据的单号（认出回答里的单号用，界面只读）。
    public IReadOnlyList<string> DocNumbers(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => gl.Docs.Select(d => d.No).ToList());

    /// 首页 AI 助手的「@」提示：按输入找单据（新的在前）、客户、供应商、商品，各取前几条（界面只读）。
    public IReadOnlyList<MentionView> Mentions(Caller c, string q, int nDoc, int nParty, int nItem) =>
        exec.Read(c, Permissions.BooksRead, gl =>
        {
            bool Hit(string s) => q == "" || s.Contains(q, StringComparison.OrdinalIgnoreCase);
            var list = new List<MentionView>();
            list.AddRange(gl.Docs.Where(d => d.No != "" && Hit(d.No))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).Take(nDoc)
                .Select(d => new MentionView(d.Kind.Text(), d.No, d.Date.ToString("yyyy-MM-dd"), d.No)));
            list.AddRange(gl.M.Contacts.Where(x => x.IsCustomer && (Hit(x.Code) || Hit(x.Name))).Take(nParty)
                .Select(x => new MentionView("客户", x.Code, x.Name, $"{x.Code} {x.Name}")));
            list.AddRange(gl.M.Contacts.Where(x => x.IsVendor && (Hit(x.Code) || Hit(x.Name))).Take(nParty)
                .Select(x => new MentionView("供应商", x.Code, x.Name, $"{x.Code} {x.Name}")));
            list.AddRange(gl.M.Items.Where(i => Hit(i.No) || Hit(i.Name)).Take(nItem)
                .Select(i => new MentionView("商品", i.No, i.Name, $"{i.No} {i.Name}")));
            return (IReadOnlyList<MentionView>)list;
        });

    /// 已过账单据列表：已过账的单据（按过账记录排，已作废的按「显示已冲销」隐藏；item 有值时只要有这个商品的单据，界面只读），
    /// 往来方名、冲的单据号、冲它的单据号（按单据系统号）。
    public DocListData DocList(Caller c, int? item) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var cancelled = gl.CancelledDocs();
            var rows = gl.Docs.Where(d => d.Posted && (item == null || d.Lines.Any(l => l.ItemId == item)) && (gl.ShowReversed || !cancelled.Contains(d.Id)))
                .OrderBy(d => d.RegisterNo).ToList();
            return new DocListData(rows,
                rows.ToDictionary(d => (int)d.Id, d => gl.M.ContactById(d.ContactId)?.Name ?? ""),
                rows.Where(d => d.AppliesToDocId != 0).ToDictionary(d => (int)d.Id, d => gl.Doc(d.AppliesToDocId)?.No),
                rows.Select(d => (d, by: gl.CorrectedBy(d))).Where(x => x.by != null).ToDictionary(x => (int)x.d.Id, x => x.by!.No));
        });

    /// 实际过账时刻在账套时区里的时间；旧记录没有记下的显示「—」。
    string PostedAtText(Caller c, DateTime? utc) =>
        utc is DateTime u ? exec.ToBookTime(c.BookId, u).ToString("yyyy-MM-dd HH:mm") : "—";

    /// 过账记录列表：过账记录（成对冲销掉的按「显示已冲销」隐藏，界面只读）、每条记录的借方合计和冲销说明（按记录号）。
    public RegisterListData RegisterList(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            var cancelled = gl.CancelledDocs();
            List<GlEntry> Es(GlRegister r) => gl.Entries.Skip(r.From - 1).Take(Math.Max(0, r.To - r.From + 1)).ToList();
            // A register is hidden when every entry in it is hidden (a reversed batch and its reversal).
            var regs = gl.Registers.Where(r => gl.ShowReversed || r.To < r.From ||
                !gl.Entries.Skip(r.From - 1).Take(r.To - r.From + 1).All(e => gl.Hidden(e, cancelled))).ToList();
            string Reversal(GlRegister r)
            {
                var es = Es(r);
                var by = es.Where(e => e.ReversedByNo != 0).Select(e => gl.Entries[e.ReversedByNo - 1].RegisterNo).Distinct().Select(n => $"被 #{n} 冲");
                var of = es.Where(e => e.ReversalOfNo != 0).Select(e => gl.Entries[e.ReversalOfNo - 1].RegisterNo).Distinct().Select(n => $"冲 #{n}");
                return string.Join("，", by.Concat(of));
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
                .ToDictionary(code => code, code => gl.Entries.Count(e => (reason ? e.ReasonCode : e.SourceCode) == code)));
        });

    /// 结转损益页：每次结转的过账记录和它写出的总账分录（界面只读）。
    public IReadOnlyList<(GlRegister Register, IReadOnlyList<GlEntry> Entries)> CloseRuns(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl => gl.Registers.Where(r => r.What.StartsWith("结转损益"))
            .Select(r => (r, (IReadOnlyList<GlEntry>)gl.Entries.Skip(r.From - 1).Take(r.To - r.From + 1).ToList())).ToList());

    /// 总账分录列表页：按筛选取分录（已冲销的成对分录按「显示已冲销」隐藏），连同分析模式字段和下拉选项。
    public EntryListView EntryList(Caller c, EntryFilter f) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            static bool DimMatch(string? value, string? filter) =>
                string.IsNullOrWhiteSpace(filter) || (filter.Trim() == "（空）" ? value == null : value == filter.Trim());
            bool Match(GlEntry e) =>
                (string.IsNullOrWhiteSpace(f.Account) || gl.AccountMatches(e, f.Account.Trim())) &&
                (f.From == null || e.Date >= f.From) && (f.To == null || e.Date <= f.To) &&
                (string.IsNullOrWhiteSpace(f.Doc) || e.DocNo.Equals(f.Doc.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                DimMatch(e.Dept, f.Dept) && DimMatch(e.Project, f.Project) &&
                (f.SourceCode == null || e.SourceCode == f.SourceCode) && (f.ReasonCode == null || e.ReasonCode == f.ReasonCode) &&
                (f.Register == null || e.RegisterNo == f.Register) &&
                (f.Closing != false || !e.Closing);
            var cancelled = gl.CancelledDocs();
            var rows = gl.Entries.Where(Match).Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)).ToList();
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
            foreach (var d in gl.Docs) byNo.TryAdd(d.No, d.Id);
            return new DocRefsView(gl.Docs.Select(d => (int)d.Id).ToHashSet(), byNo);
        });

    const string AdjPrefix = "调整成本 ";

    /// 查找分录的候选单号：已过账单据（新的在前），再加只有分录的单号（调整成本、结转）；另给最近过账的 10 张。
    public DocCandidatesView DocCandidates(Caller c) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            string Party(int id) => id == 0 ? "" : gl.M.ContactById(id)?.Name ?? "";
            var posted = gl.Docs.Where(d => d.Posted).OrderByDescending(d => d.RegisterNo).ToList();
            var map = new Dictionary<string, DocCandView>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in posted)
                map.TryAdd(d.No, new(d.No, d.Kind.Text(), d.Date, Party(d.ContactId)));
            foreach (var e in gl.Entries.Where(e => e.DocId == 0).Reverse())
                map.TryAdd(e.DocNo, new(e.DocNo, e.DocNo.StartsWith(AdjPrefix) ? "调整成本" : "结转", e.Date, ""));
            return new DocCandidatesView(posted.Take(10).Select(d => new DocCandView(d.No, d.Kind.Text(), d.Date, Party(d.ContactId))).ToList(),
                map.Values.ToList());
        });

    /// 查找分录：一个单号（大小写不论；可限过账日期）在每张表里的分录。
    public DocEntriesView DocEntries(Caller c, string doc, DateTime? date) =>
        exec.Read(c, Permissions.GlRead, gl =>
        {
            bool On(DateTime d) => date == null || d.Date == date.Value.Date;
            var docNo = gl.Doc(doc)?.No ?? gl.Entries.FirstOrDefault(e => e.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase))?.DocNo ?? doc.Trim();
            var d = gl.Doc(docNo);
            var adj = AdjPrefix + docNo;
            var orig = d == null && docNo.StartsWith(AdjPrefix) ? gl.Doc(docNo[AdjPrefix.Length..]) : null;
            var iles = gl.Iles.Where(e => e.DocNo == docNo && On(e.Date)).ToList();
            var ileNos = iles.Select(e => e.No).ToHashSet();
            var bank = gl.BankEntries.Where(e => e.DocNo == docNo && On(e.Date)).ToList();
            return new DocEntriesView(docNo, d?.Id, d?.Kind.Text(), d?.Date, d == null || d.ContactId == 0 ? "" : gl.M.ContactById(d.ContactId)?.Name ?? "",
                d == null ? 0 : d.Kind == GlKind.Journal ? d.Lines.Sum(l => l.Debit) : d.Lines.Sum(l => Money.Round(Math.Abs(l.Qty) * l.Price)),
                d?.Currency ?? "",
                d == null ? 0 : gl.Entries.Count(e => e.DocNo == adj), orig?.Id, orig?.No,
                gl.Entries.Where(e => e.DocNo == docNo && (date == null || e.Date == date)).Select(e => e.Date).Distinct().OrderBy(x => x).ToList(),
                gl.Entries.Where(e => e.DocNo == docNo && On(e.Date)).ToList(),
                gl.CvEntries.Where(e => e.Side == CvSide.Customer && e.DocNo == docNo && On(e.Date)).ToList(),
                gl.CvEntries.Where(e => e.Side == CvSide.Vendor && e.DocNo == docNo && On(e.Date)).ToList(),
                gl.DtlEntries.Where(e => e.Side == CvSide.Customer && e.DocNo == docNo && On(e.Date)).ToList(),
                gl.DtlEntries.Where(e => e.Side == CvSide.Vendor && e.DocNo == docNo && On(e.Date)).ToList(),
                bank,
                gl.VatEntries.Where(v => v.DocNo == docNo && On(v.PostingDate)).ToList(),
                gl.WhtEntries.Where(w => w.DocNo == docNo && On(w.Date)).ToList(),
                iles,
                gl.Values.Where(v => ileNos.Contains(v.IleNo) || (v.DocNo == docNo && On(v.Date))).ToList(),
                bank.ToDictionary(e => e.No, gl.BankCodeOf),
                iles.ToDictionary(e => (int)e.No, e => gl.Values.Where(v => v.IleNo == e.No).Sum(v => v.Amount)));
        });

    /// 选科目用：全部科目（按代码排），标出能不能直接过账。
    public IReadOnlyList<AccountPickView> AccountChoices(Caller c) => AccountChoices(c, Permissions.GlRead);

    /// 同上，按调用它的页面的读权限查（选科目的输入框在设置、库存等页面上也用）。
    public IReadOnlyList<AccountPickView> AccountChoices(Caller c, string readPermission) =>
        exec.Read(c, readPermission, gl => gl.M.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal)
            .Select(a => new AccountPickView(a.Id, a.Code, a.Name, a.Label, gl.InfoOf(a.Id).Type == AccType.Posting)).ToList());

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
                var item = gl.M.Items.FirstOrDefault(x => x.Name == l.Item || x.No == l.Item);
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
