using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using System.Text.Json.Serialization;

namespace Ledgerline.Application.Ledger;

/// 模块开关: module = Trade / Inventory / Manufacturing / ... or its Chinese name.
public record ModuleSwitchReq(string Module, bool On);

public sealed record AccountView(int Id, string Code, string Name, string Label);
public sealed record AccountCodeView(int Id, string Code, string Name);
public sealed record AccountSettingsView(string Code, bool Blocked, bool DirectPosting, string? FxValuationAccount);
public sealed record ChartRowView(int Id, string Code, string Name, string Type, string Totaling, int Indent, bool Blocked, bool DirectPosting,
    string? FxValuationAccount, decimal NetChange, decimal Balance);
public sealed record ModuleView(string Module, string Name, bool On);
public sealed record TimeRegisterView(string User, string Date, string FirstAt, string LastAt, int Minutes, int Postings);
public sealed record GlSettingsView(bool ShowReversed, string CorrectionDefault, string AllowFrom, string AllowTo);
public sealed record ChangeLogView(int No, string Time, string User, string Table, string Record, string Field, string? Old, string? New, string Type);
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

/// 总账应用层：公司、科目、记账凭证、冲销、期间、年结、预算、科目表、总账分录、试算平衡、模块开关、总账设置。
/// 每个方法先经过 BookCommandExecutor（权限、锁、要过账的先过审批），写操作再记审计；返回只读数据。
public sealed class LedgerApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    // ---------- 公司 ----------

    public IReadOnlyList<CompanyRowView> Companies(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => gl.Companies.Select(x => new CompanyRowView(x.Code, x.Name, x.Country, x.Currency, x.Decimals,
            x.Code == gl.Company.Code, x.Code == gl.Company.Code || gl.CompanyExists(x.Code))).ToList());

    public CompanyView Company(Caller c) => exec.Read(c, Permissions.BooksRead, gl => LedgerViews.Company(gl.Company));

    public CompanyView OpenCompany(Caller c, string code) =>
        exec.Write(c, Permissions.BooksManage, ApprovalRequirement.Exempt("账套管理"), AuditAction.LedgerCompanyOpened, gl =>
        {
            gl.OpenCompany(code);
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
            .Where(x => (from == null || x.Time >= from) && (to == null || x.Time < to.Value.AddDays(1)))
            .Select(x => new ChangeLogView(x.No, x.Time.ToString("yyyy-MM-dd HH:mm"), x.User, x.Table, x.Record, x.Field, x.Old, x.New, x.Type)).ToList());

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
            return Ledgerline.Prototypes.GeneralLedger.Bulk.Load(gl, r, Ledgerline.Prototypes.GeneralLedger.Bulk.Generate(r));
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
