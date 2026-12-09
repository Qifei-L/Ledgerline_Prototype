using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public sealed record TaxView(int Id, string Code, string Name, TaxCategory Category, TaxScope Scope, TaxAmountType AmountType, decimal Rate, bool PriceIncluded,
    bool IncludeBaseAmount, int Sequence, TaxTrigger Trigger, string? UnrealizedSalesAccount, string? UnrealizedPurchaseAccount, string? TaxPaymentForm,
    string? ReturnForm, string? RevenueType, string? SalesAccount, string? PurchaseAccount, string? ReverseChargeAccount, decimal NonDeductiblePercent,
    IReadOnlyList<TaxRepView> Repartition, string Clause, bool Blocked);
public sealed record TaxRepView(TaxUse Use, TaxDoc Doc, decimal Percent, string Account, bool NonDeductible, bool Unrealized, IReadOnlyList<string> Tags);
public sealed record FiscalPositionView(int Id, string Code, string Name, string Description, IReadOnlyList<TaxMapView> TaxMaps);
public sealed record TaxMapView(int? SourceTaxId, string? SourceTax, TaxCategory? SourceCategory, int? DestTaxId, string? DestTax);

public sealed record WhtEntryView(int No, string Date, string Type, string Doc, string Invoice, string? Contact, string VatRegistrationNo, int TaxId,
    string TaxCode, string ReturnForm, string RevenueType, decimal Base, decimal Percent, decimal Amount, string Account, string? CertificateNo,
    int Transaction, IReadOnlyList<string> Tags);
public sealed record WhtReportView(string From, string To, string? Form, IReadOnlyList<WhtFormLine> Lines, IReadOnlyList<WhtTotalView> Totals);
public sealed record WhtTotalView(string ReturnForm, int Count, decimal Base, decimal Amount);

public sealed record VatSettingsView(string VatRounding, decimal MaxVatDifference, bool UseVatDate, string VatSettlementAccount);
public sealed record VatSetupView(VatSettingsView Settings, IReadOnlyList<TaxView> Taxes, IReadOnlyList<FiscalPositionView> FiscalPositions);
public sealed record TaxCalcView(decimal NetAmount, decimal Charged, decimal IntoLine, decimal Total, IReadOnlyList<TaxCalcLineView> Taxes);
public sealed record TaxCalcLineView(int TaxId, string Code, string Name, TaxAmountType AmountType, TaxUse Use, TaxDoc Doc, decimal Base, decimal Tax,
    decimal Charged, decimal IntoLine, TaxTrigger Trigger, IReadOnlyList<TaxCalcPartView> Parts);
public sealed record TaxCalcPartView(int Line, decimal Percent, string EntryType, decimal Base, decimal Amount, string Account, bool NonDeductible,
    string? WaitsOn, IReadOnlyList<string> Tags);
public sealed record ReturnCurrencyView(CompanyView Company, IReadOnlyList<ReturnRateView> Rates);
public sealed record ReturnRateView(string Currency, string Date, decimal Rate, string Source);

public sealed record StmtLineView(int LineNo, string RowNo, string Description, string Type, string AccountTotaling, string? PostingType, string TaxCodes,
    string AmountType, string RowTotaling, string Tags, string Formula, string CarryBox, bool CalcOppositeSign, bool Print, string BoxNo, decimal? Amount);
public sealed record VatStatementView(string Template, string Name, string Description, IReadOnlyList<StmtLineView> Lines);
public sealed record StatementPreviewView(string Template, string Name, string From, string To, string Selection, string Currency, decimal? Rate,
    IReadOnlyList<StmtLineView> Lines);
/// 增值税结算页（界面只读）：申报期间、默认期间、选中期间、测算、结算科目名和系统号、结算记录、按记录号的分录和起始分录、
/// 按税种系统号的标签、名称表。
public sealed record VatSettlementPageData(List<VatReturnPeriod> Periods, string DefaultPeriod, VatReturnPeriod? Period, SettleResult? Preview,
    string SettlementAccount, int SettlementAccountId, List<GlRegister> Registers, IReadOnlyDictionary<int, List<GlEntry>> RegisterEntries,
    IReadOnlyDictionary<int, GlEntry?> FirstEntries, IReadOnlyDictionary<int, string> TaxLabels, NamesView Names);
/// 增值税申报报表页的抬头（界面只读）：报表模板、申报期间、默认期间、工作日期。
public sealed record VatStatementPageHead(List<VatStatementName> Names, List<VatReturnPeriod> Periods, string DefaultPeriod, DateTime WorkDate);
/// 预扣税页（界面只读）：按申报表汇总行、预扣税分录、预扣税种、按单号的单据系统号、名称表。
public sealed record WhtPageData(List<WhtFormLine> Lines, List<WhtEntry> Rows, List<Tax> Taxes, IReadOnlyDictionary<string, int> Docs, NamesView Names);
/// 增值税申报卡片（界面只读）：申报、申报期间、报表行、期间内的增值税分录（不含结算）、本位币。
public sealed record VatReturnCardData(VatReturn Return, VatReturnPeriod? Period, List<VatStatementLine> Lines, List<VatEntry> PeriodEntries, string CompanyCurrency);
/// 增值税分录列表页的筛选；template / name / line / sel 是从增值税报表行钻取。
public sealed record VatEntryFilter(DateTime? From, DateTime? To, string? Type, string? TaxCode, string? Closed, string? Doc, int? No,
    string? Template, string? Name, int? Line, string? Sel);
/// 增值税分录列表页（界面只读）：分录；钻取时 Drill 为真，带报表行的行号和说明，出错时带错误文字。
public sealed record VatEntryListData(List<VatEntry> Rows, bool Drill, string? RowNo, string? Description, string? Error);
/// 税种配置页（界面只读）：税种、按税种系统号的分配行文字和分录条数、按科目系统号的科目名。
public sealed record TaxListData(IReadOnlyList<Tax> Taxes, IReadOnlyDictionary<int, string> RepText, IReadOnlyDictionary<int, int> Entries,
    IReadOnlyDictionary<int, string> Accounts);
/// 增值税申报期间列表（界面只读）：期间、按期间编号的未结分录条数。
public sealed record VatPeriodListData(IReadOnlyList<VatReturnPeriod> Periods, IReadOnlyDictionary<string, int> OpenCounts);
public sealed record VatPeriodView(string No, string Start, string End, string Due, string Status, string? VatReturn);
public sealed record VatReturnView(string No, string Period, string Start, string End, string Statement, string Selection, string Status,
    string? SuggestedAt, string? ReleasedAt, string? SubmittedAt, string Currency, decimal Rate, string? RateDate, string? RateSource,
    IReadOnlyList<VatReturnLineView> Lines);
public sealed record VatReturnLineView(string BoxNo, string RowNo, string Description, decimal Amount, decimal AmountLcy);
public sealed record SettleView(string DocNo, bool Posted, decimal NetVatPayable, IReadOnlyList<SettleLineView> Lines, RegisterView? Register);
public sealed record SettleLineView(string Account, int TaxId, string TaxCode, string Type, string AmountType, decimal Base, decimal Amount, int Entries);

/// 税务应用层：纯配置化税种、税务映射规则、预扣税、增值税（设置、试算、明细、申报表、申报期间、申报、结转）。
public sealed class TaxApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");
    static string? T(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm");

    // ---------- 税种、税务映射规则 ----------

    public IReadOnlyList<TaxView> Taxes(Caller c, TaxCategory? category) =>
        exec.Read(c, Permissions.TaxRead, gl =>
            gl.M.Taxes.Where(t => category == null || t.Category == category).Select(t => Tax(gl, t)).ToList());

    public TaxView PutTax(Caller c, TaxReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("税种配置"), AuditAction.TaxTaxSaved,
            gl => Tax(gl, GlOps.PutTax(gl.M, r)), v => v.Code);

    public TaxView RenameTaxCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.TaxTaxCodeChanged,
            gl => Tax(gl, GlOps.RenameTaxCode(gl.M, id, r.Code)), v => $"#{v.Id} {v.Code}");

    public IReadOnlyList<FiscalPositionView> FiscalPositions(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.M.FiscalPositions.Select(fp => FiscalPosition(gl, fp)).ToList());

    public FiscalPositionView PutFiscalPosition(Caller c, FiscalPositionReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("税种配置"), AuditAction.TaxFiscalPositionSaved,
            gl => FiscalPosition(gl, GlOps.PutFiscalPosition(gl.M, r)), v => v.Code);

    public FiscalPositionView RenameFiscalPositionCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.TaxFiscalPositionCodeChanged,
            gl => FiscalPosition(gl, GlOps.RenameFiscalPositionCode(gl.M, id, r.Code)), v => $"#{v.Id} {v.Code}");

    // ---------- 预扣税 ----------

    public IReadOnlyList<TaxView> WhtSetup(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.M.Taxes.Where(t => t.IsWithholding).Select(t => Tax(gl, t)).ToList());

    /// 收付款（可带预扣税）。
    public PostedView Payment(Caller c, WhtPaymentReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Check(gl => WhtPaymentApproval(gl, r)), AuditAction.TaxPaymentPosted,
            gl => LedgerViews.Timed(gl, () => gl.PostWhtPayment(r)), v => $"{r.Invoice} → {v.Document.No}");

    public IReadOnlyList<WhtEntryView> WhtEntries(Caller c, string? form, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.WhtIn(form, from ?? DateTime.MinValue, to ?? DateTime.MaxValue).Select(w => Wht(gl, w)).ToList());

    public WhtReportView WhtReport(Caller c, string? form, DateTime from, DateTime to) =>
        exec.Read(c, Permissions.TaxRead, gl => new WhtReportView(D(from), D(to), form, gl.WhtReport(form, from, to),
            gl.WhtIn(form, from, to).GroupBy(w => w.ReturnForm)
                .Select(g => new WhtTotalView(g.Key, g.Count(), g.Sum(x => x.Base), g.Sum(x => x.Amount))).ToList()));

    // ---------- 增值税设置、试算、缴税 ----------

    public VatSetupView VatSetup(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new VatSetupView(VatSettings(gl), gl.M.Taxes.Select(t => Tax(gl, t)).ToList(),
            gl.M.FiscalPositions.Select(fp => FiscalPosition(gl, fp)).ToList()));

    public VatSettingsView SetVatSettings(Caller c, VatSettingsReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.TaxVatSettingsChanged, gl =>
        {
            GlOps.SetVatSettings(gl.M, r);
            return VatSettings(gl);
        });

    public TaxCalcView Compute(Caller c, TaxCalcReq r) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var taxes = r.Taxes.Select(gl.M.TaxByCode).ToList();
            var use = r.Use ?? throw new ArgumentException("要给用途：sale / purchase");
            return Calc(gl, TaxEngine.ComputeAll(taxes, use, r.Doc, r.Amount, r.Qty, r.AmountIncludesTax, r.FullTaxBase));
        });

    public DocView TaxPayment(Caller c, TaxPaymentReq r) =>
        exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt("税务申报"), AuditAction.TaxTaxPaymentPosted,
            gl => LedgerViews.Doc(gl, gl.PostTaxPayment(r)), v => v.No);

    public ReturnCurrencyView ReturnCurrency(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new ReturnCurrencyView(LedgerViews.Company(gl.Company),
            gl.M.ReturnRates.Select(x => new ReturnRateView(x.Currency, D(x.Date), x.Rate, x.Source)).ToList()));

    public CompanyView SetReturnCurrency(Caller c, ReturnCurrencyReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.TaxReturnCurrencyChanged,
            gl => LedgerViews.Company(GlOps.SetReturnCurrency(gl.M, r)), v => v.ReturnCurrency);

    // ---------- 增值税明细、申报表 ----------

    public IReadOnlyList<VatEntryView> VatEntries(Caller c, DateTime? from, DateTime? to, string? type, string? taxCode, bool? closed, string? doc, string? tag) =>
        exec.Read(c, Permissions.TaxRead, gl =>
            gl.VatEntries.Where(v => (from == null || v.VatDate >= from) && (to == null || v.VatDate <= to))
                .Where(v => (type == null || v.Type.Text() == type || v.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                    && (taxCode == null || gl.TaxCodeOf(v).Equals(taxCode, StringComparison.OrdinalIgnoreCase))
                    && (closed == null || v.Closed == closed) && (doc == null || v.DocNo == doc) && (tag == null || v.Tags.Contains(tag)))
                .Select(v => LedgerViews.Vat(gl, v)).ToList());

    public IReadOnlyList<VatStatementView> Statements(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.M.VatStatementNames.Select(n => new VatStatementView(n.Template, n.Name, n.Description,
            gl.StatementLines(n.Template, n.Name).Select(l => StmtLine(l)).ToList())).ToList());

    public IReadOnlyList<StmtLineView> PutStatement(Caller c, string template, string name, VatStatementReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt("税种配置"), AuditAction.TaxVatStatementSaved,
            gl => GlOps.PutVatStatement(gl.M, template, name, r).Select(l => StmtLine(l)).ToList(), _ => $"{template} / {name}");

    public StatementPreviewView StatementPreview(Caller c, string template, string name, DateTime from, DateTime to, string? selection, bool? returnCurrency) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var conv = returnCurrency == true ? gl.ReturnConversion(to) : null;
            return new StatementPreviewView(template, name, D(from), D(to), selection ?? "all", conv?.Currency ?? gl.Company.Currency, conv?.Rate,
                gl.CalcStatement(template, name, from, to, selection ?? "all", conv).Select(x => StmtLine(x.Line, x.Amount, true)).ToList());
        });

    /// 增值税申报报表页的抬头（界面只读）：报表模板、申报期间、默认期间（第一个有增值税分录的未关闭期间，否则最后一个期间，
    /// 再否则工作日期的年份）、工作日期。
    public VatStatementPageHead StatementPageHead(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new VatStatementPageHead(gl.M.VatStatementNames.ToList(), gl.VatPeriods.ToList(),
            (gl.VatPeriods.FirstOrDefault(p => p.Status != VatPeriodStatus.Closed && gl.VatEntries.Any(v => v.VatDate >= p.Start && v.VatDate <= p.End))
                ?? gl.VatPeriods.LastOrDefault())?.No ?? gl.WorkDate.Year.ToString(),
            gl.WorkDate));

    /// 增值税申报报表页的结果（界面只读）：按申报币种时的折算（不按时为 null）和各行金额。
    /// 模板配置不对时报 ArgumentException（页面照旧显示「报表计算异常」）。
    public (ReturnConv? Conv, List<VatStmtRow> Rows) StatementPageRun(Caller c, string template, string name, DateTime from, DateTime to, string selection, bool returnCurrency) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var conv = returnCurrency ? gl.ReturnConversion(to) : null;
            return (conv, gl.CalcStatement(template, name, from, to, selection, conv));
        });

    public IReadOnlyList<VatEntryView> StatementEntries(Caller c, string template, string name, int lineNo, DateTime from, DateTime to, string? selection) =>
        exec.Read(c, Permissions.TaxRead, gl =>
            gl.DrillStatement(template, name, lineNo, from, to, selection ?? "all").Select(v => LedgerViews.Vat(gl, v)).ToList());

    // ---------- 申报期间、申报、结转 ----------

    public IReadOnlyList<VatPeriodView> Periods(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.VatPeriods.Select(Period).ToList());

    public IReadOnlyList<VatPeriodView> CreatePeriods(Caller c, VatPeriodsReq r) =>
        exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt("期间管理"), AuditAction.TaxVatPeriodsCreated,
            gl => gl.CreateVatPeriods(r.Year).Select(Period).ToList(), _ => $"{r.Year}");

    public IReadOnlyList<VatReturnView> Returns(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.VatReturns.Select(Return).ToList());

    public VatReturnView Return(Caller c, string no) =>
        exec.Read(c, Permissions.TaxRead, gl => Return(gl.Return(no)));

    public VatReturnView CreateReturn(Caller c, VatReturnReq r) =>
        exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt("税务申报"), AuditAction.TaxVatReturnCreated,
            gl => Return(gl.CreateVatReturn(r.Period, r.Template, r.Statement)), v => v.No);

    /// 申报动作：suggest（建议行）/ release（下达）/ reopen（重开）/ submit（提交）。
    public VatReturnView ReturnAction(Caller c, string no, string action)
    {
        var (audit, run) = action switch
        {
            "suggest" => (AuditAction.TaxVatReturnSuggest, (Func<GlBook, VatReturn>)(gl => gl.SuggestReturnLines(no))),
            "release" => (AuditAction.TaxVatReturnRelease, gl => gl.ReleaseReturn(no)),
            "reopen" => (AuditAction.TaxVatReturnReopen, gl => gl.ReopenReturn(no)),
            "submit" => (AuditAction.TaxVatReturnSubmit, gl => gl.SubmitReturn(no)),
            _ => throw new ArgumentException($"动作看不懂：{action}（suggest / release / reopen / submit）")
        };
        return exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt("税务申报"), audit, gl => Return(run(gl)), v => v.No);
    }

    public IReadOnlyList<VatEntryView> BoxEntries(Caller c, string no, string box) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var r = gl.Return(no);
            var line = gl.StatementLines(r.Template, r.Statement).FirstOrDefault(l => l.BoxNo == box) ?? throw new ArgumentException($"没有栏号 {box}");
            return gl.DrillStatement(r.Template, r.Statement, line.LineNo, r.Start, r.End, r.Selection).Select(v => LedgerViews.Vat(gl, v)).ToList();
        });

    /// 增值税结转：Post = false 只算不过账（读权限），Post = true 过账（申报权限）。
    public SettleView Settle(Caller c, VatSettleReq r) =>
        r.Post
            ? exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt("税务申报"), AuditAction.TaxVatSettled,
                gl => Settle(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, true)), v => v.DocNo)
            : exec.Read(c, Permissions.TaxRead, gl => Settle(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, false)));

    public IReadOnlyList<RegisterView> Settlements(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.Registers.Where(x => x.SourceCode == "VATSTMT").Select(x => LedgerViews.Register(gl, x)).ToList());

    // ---------- 界面 ----------

    /// 税种配置页：税种（界面只读），按税种系统号的分配行文字和分录条数（增值税 + 预扣税），分配行用到的科目名（按科目系统号）。
    public TaxListData TaxList(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new TaxListData(gl.M.Taxes.ToList(),
            gl.M.Taxes.ToDictionary(t => (int)t.Id, t => GlOps.RepText(gl.M, t.Repartition)),
            gl.M.Taxes.ToDictionary(t => (int)t.Id, t => gl.VatEntries.Count(e => e.TaxId == t.Id) + gl.WhtEntries.Count(e => e.TaxId == t.Id)),
            gl.M.Taxes.SelectMany(t => t.Repartition).Select(r => (int)r.AccountId).Where(a => a != 0).Distinct().ToDictionary(a => a, a => gl.M.AccLabel(a))));

    /// 增值税分录列表页：按筛选取增值税分录（界面只读）。从增值税报表行钻取时（template / name / line / from / to 都有）
    /// 取那一行的分录，并带上那一行（行号、说明）；钻取出错时带上错误文字、没有分录。
    public VatEntryListData VatEntryList(Caller c, VatEntryFilter f) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            if (f.Template != null && f.Name != null && f.Line != null && f.From != null && f.To != null)
            {
                var l = gl.StatementLines(f.Template, f.Name).FirstOrDefault(x => x.LineNo == f.Line);
                try { return new VatEntryListData(gl.DrillStatement(f.Template, f.Name, f.Line.Value, f.From.Value, f.To.Value, f.Sel ?? "all").ToList(), true, l?.RowNo, l?.Description, null); }
                catch (ArgumentException e) { return new VatEntryListData([], true, l?.RowNo, l?.Description, e.Message); }
            }
            return new VatEntryListData(gl.VatEntries.Where(v => (f.No == null || v.No == f.No)
                    && (f.From == null || v.VatDate >= f.From) && (f.To == null || v.VatDate <= f.To)
                    && (f.Type == null || v.Type.Text() == f.Type)
                    && (f.TaxCode == null || gl.TaxCodeOf(v).Equals(f.TaxCode, StringComparison.OrdinalIgnoreCase))
                    && (f.Closed == null || v.Closed == (f.Closed == "true"))
                    && (string.IsNullOrWhiteSpace(f.Doc) || v.DocNo.Equals(f.Doc.Trim(), StringComparison.OrdinalIgnoreCase)))
                .ToList(), false, null, null, null);
        });

    /// 增值税结算页（界面只读）：申报期间（开始日期新的在前）、默认期间（第一个没关闭的，没有时为最后一个）、
    /// 选中期间的结算测算（不过账）、结算科目名、已过账的结算记录（新的在前）和每条记录的分录、名称表（科目名、税种标签）。
    public VatSettlementPageData SettlementPage(Caller c, string period) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var def = (gl.VatPeriods.FirstOrDefault(p => p.Status != VatPeriodStatus.Closed) ?? gl.VatPeriods.LastOrDefault())?.No ?? "";
            var per = gl.VatPeriods.FirstOrDefault(p => p.No == period);
            var regs = gl.Registers.Where(x => x.SourceCode == "VATSTMT").OrderByDescending(x => x.No).ToList();
            return new VatSettlementPageData(gl.VatPeriods.OrderByDescending(p => p.Start).ToList(), def, per,
                per == null ? null : gl.SettleVat(per.Start, per.End, per.End, null, false),
                gl.M.AccLabel(gl.M.Vat.SettlementAccountId), gl.M.Vat.SettlementAccountId,
                regs, regs.ToDictionary(r => (int)r.No, r => gl.Entries.Skip(r.From - 1).Take(r.To - r.From + 1).ToList()),
                regs.ToDictionary(r => (int)r.No, r => gl.Entries.ElementAtOrDefault(r.From - 1)),
                gl.M.Taxes.ToDictionary(t => (int)t.Id, t => t.Label), NamesView.Of(gl));
        });

    /// 预扣税页：按申报表汇总行、期间内的预扣税分录（docNo 有值时只要这张单据的）、预扣税种（界面只读），
    /// 分录上付款单 / 发票的单据系统号（按单号）、名称表。
    public WhtPageData WhtPage(Caller c, string? form, DateTime from, DateTime to, string? docNo) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var rows = gl.WhtIn(form, from, to).Where(w => docNo == null || w.DocNo == docNo).ToList();
            var docs = new Dictionary<string, int>();
            foreach (var no in rows.SelectMany(w => new[] { w.DocNo, w.InvoiceNo }).Distinct())
                if (gl.Doc(no) is { } d) docs[no] = d.Id;
            return new WhtPageData(gl.WhtReport(form, from, to), rows, gl.M.Taxes.Where(t => t.IsWithholding).ToList(), docs, NamesView.Of(gl));
        });

    /// 预扣税页默认看的日期：最后一条预扣税分录的日期，没有时为允许过账的第一天。
    public DateTime WhtLastDate(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.WhtEntries.Select(w => (DateTime?)w.Date).Max() ?? gl.AllowFrom);

    /// 增值税申报卡片：申报（界面只读）、它的申报期间、报表行、期间内的增值税分录（不含结算）、本位币；没有时为 null。
    public VatReturnCardData? ReturnCard(Caller c, string no) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            if (gl.VatReturns.FirstOrDefault(r => r.No == no) is not { } r) return null;
            return new VatReturnCardData(r, gl.VatPeriods.FirstOrDefault(x => x.No == r.PeriodNo), gl.StatementLines(r.Template, r.Statement),
                gl.VatEntries.Where(v => v.Type != VatEntryType.Settlement && v.VatDate >= r.Start && v.VatDate <= r.End).ToList(), gl.Company.Currency);
        });

    /// 增值税申报列表：新的在前（界面只读）。
    public IReadOnlyList<VatReturn> ReturnList(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.VatReturns.OrderByDescending(r => r.Start).ToList());

    /// 增值税申报期间列表：新的在前（界面只读），以及每个期间里未结的增值税分录条数（按期间编号）。
    public VatPeriodListData PeriodList(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var periods = gl.VatPeriods.OrderByDescending(p => p.Start).ToList();
            return new VatPeriodListData(periods, periods.ToDictionary(p => p.No,
                p => gl.VatEntries.Count(v => !v.Closed && v.Type != VatEntryType.Settlement && v.VatDate >= p.Start && v.VatDate <= p.End)));
        });

    // ---------- 抄出只读数据 ----------

    internal static TaxRepView Rep(GlBook gl, TaxRep r) => new(r.Use, r.Doc, r.Percent,
        r.AccountId == 0 ? "（本行科目）" : gl.M.AccLabel(r.AccountId), r.IsNonDeductible, r.Unrealized, r.Tags.ToList());

    internal static TaxView Tax(GlBook gl, Tax t) => new(
        t.Id, t.Code, t.Name, t.Category, t.Scope, t.AmountType, t.AmountType == TaxAmountType.Fixed ? t.Rate : t.Rate * 100,
        t.PriceIncluded, t.IncludeBaseAmount, t.Sequence, t.Trigger, gl.M.Code(t.UnrealizedSalesAccountId), gl.M.Code(t.UnrealizedPurchAccountId),
        t.TaxPaymentForm == "" ? null : t.TaxPaymentForm, t.ReturnForm == "" ? null : t.ReturnForm, t.RevenueType == "" ? null : t.RevenueType,
        gl.M.Code(t.SalesAccountId), gl.M.Code(t.PurchaseAccountId), gl.M.Code(t.ReverseChargeAccountId), t.NonDeductiblePercent,
        t.Repartition.Select(r => Rep(gl, r)).ToList(), t.Clause, t.Blocked);

    static FiscalPositionView FiscalPosition(GlBook gl, FiscalPosition fp) => new(fp.Id, fp.Code, fp.Name, fp.Description,
        fp.TaxMaps.Select(m => new TaxMapView(
            m.SourceTaxId == 0 ? null : m.SourceTaxId,
            m.SourceTaxId == 0 ? "*" : gl.M.Tax(m.SourceTaxId)?.Code,
            m.SourceCategory,
            m.DestTaxId,
            m.DestTaxId is int d ? gl.M.Tax(d)?.Code : null)).ToList());

    static WhtEntryView Wht(GlBook gl, WhtEntry w) => new(
        w.No, D(w.Date), w.Type.Text(), w.DocNo, w.InvoiceNo, gl.M.ContactById(w.ContactId)?.Name, w.VatRegNo, w.TaxId, gl.TaxCodeOf(w),
        w.ReturnForm, w.RevenueType, w.Base, w.Percent, w.Amount, gl.M.AccLabel(w.AccountId), w.CertificateNo == "" ? null : w.CertificateNo,
        w.TransactionNo, w.Tags.ToList());

    static VatSettingsView VatSettings(GlBook gl) =>
        new(gl.M.Vat.Rounding, gl.M.Vat.MaxVatDifference, gl.M.Vat.UseVatDate, gl.M.AccLabel(gl.M.Vat.SettlementAccountId));

    static TaxCalcView Calc(GlBook gl, LineTaxResult res) => new(res.NetAmount, res.Charged, res.IntoLine, res.NetAmount + res.Charged,
        res.Calcs.Select(c => new TaxCalcLineView(c.Tax.Id, c.Tax.Code, c.Tax.Name, c.Tax.AmountType, c.Use, c.Doc,
            c.Base, c.TaxAmount, c.Charged, c.IntoLine, c.Tax.Trigger,
            c.Parts.Select(p => new TaxCalcPartView(p.Index + 1, p.Rep.Percent, p.EntryType.Text(), p.Base, p.Amount,
                p.Rep.AccountId == 0 ? "（本行科目）" : gl.M.AccLabel(p.Rep.AccountId), p.Rep.IsNonDeductible,
                c.Tax.Trigger != TaxTrigger.Invoice && p.Rep.Unrealized
                    ? gl.M.AccLabel(c.Use == TaxUse.Sale ? c.Tax.UnrealizedSalesAccountId : c.Tax.UnrealizedPurchAccountId) : null,
                p.Rep.Tags.ToList())).ToList())).ToList());

    static StmtLineView StmtLine(VatStatementLine l, decimal? amount = null, bool withAmount = false) => new(
        l.LineNo, l.RowNo, l.Description, l.Type.Text(), l.AccountTotaling, l.PostingType?.Text(), l.TaxCodes, l.AmountType.Text(),
        l.RowTotaling, l.Tags, l.Formula, l.CarryBox, l.CalcOpposite, l.Print, l.BoxNo, withAmount ? amount : null);

    static VatPeriodView Period(VatReturnPeriod p) => new(p.No, D(p.Start), D(p.End), D(p.Due), p.Status.Text(), p.ReturnNo);

    static VatReturnView Return(VatReturn r) => new(
        r.No, r.PeriodNo, D(r.Start), D(r.End), $"{r.Template} / {r.Statement}", r.Selection, r.Status.Text(),
        T(r.SuggestedAt), T(r.ReleasedAt), T(r.SubmittedAt), r.Currency, r.Rate, D(r.RateDate), r.RateSource == "" ? null : r.RateSource,
        r.Lines.Select(l => new VatReturnLineView(l.BoxNo, l.RowNo, l.Description, l.Amount, l.AmountLcy)).ToList());

    static SettleView Settle(GlBook gl, SettleResult s) => new(s.DocNo, s.Register != null, s.NetPayable,
        s.Lines.Select(x => new SettleLineView(gl.M.AccLabel(x.AccountId), x.TaxId, x.TaxCode, x.Type.Text(), x.AmountType.Text(), x.Base, x.Amount, x.Count)).ToList(),
        s.Register == null ? null : LedgerViews.Register(gl, s.Register));

    static PostingApprovalCheck WhtPaymentApproval(GlBook gl, WhtPaymentReq r)
    {
        var inv = gl.Doc(r.Invoice);
        var amount = r.Amount ?? (inv != null
            ? Math.Abs(gl.CvEntries.Where(e => e.DocId == inv.Id && e.DocNo == inv.No).Sum(e => e.Remaining))
            : 0m);
        var currency = inv != null && !string.IsNullOrWhiteSpace(inv.Currency) ? inv.Currency : gl.M.Company.Currency;
        return new PostingApprovalCheck(ApprovalDocType.DirectPayment, r.DocNo ?? r.Invoice, amount, currency);
    }
}
