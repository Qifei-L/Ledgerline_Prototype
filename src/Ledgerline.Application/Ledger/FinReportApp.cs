using System.Text.Json.Serialization;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public record FrRowLineReq(string? RowNo, string? Description, string? TotalingType, string? Totaling, string? RowType, string? AmountType, string? Show,
    bool ShowOppositeSign = false, bool Bold = false, bool Italic = false, bool Underline = false, bool DoubleUnderline = false, bool NewPage = false,
    int Indentation = 0, string? Dimension1Totaling = null, string? Dimension2Totaling = null);
public record FrRowDefReq(string? Description, List<FrRowLineReq> Lines);
public record FrColLineReq(string? ColumnNo, string? Header, string? ColumnType, string? LedgerEntryType, string? AmountType, string? Formula,
    bool ShowOppositeSign = false, string? ComparisonDateFormula = null, string? ComparisonPeriodFormula = null, string? Show = null,
    string? RoundingFactor = null, string? Dimension1Totaling = null, string? Dimension2Totaling = null);
public record FrColDefReq(string? Description, List<FrColLineReq> Lines);
public record FrReportReq(string? Description, string RowDefinition, string ColumnDefinition, string? DateFilter, string? DeptFilter, string? ProjectFilter);
public record FrCopyReq(string NewName, bool CopyDefinitions = false);

/// 报表一格的钻取（界面只读）：钻取结果、这一列的舍入因子。
public sealed record FrCellDrill(FrDrill Drill, FrRounding Rounding, int Decimals = 2);
/// 财务报表页的抬头（界面只读）：报表、全部报表名、部门、项目、今天、工作日期，
/// 和可以出报表的币种（本位币在前，然后是账套的平行币种）。
public sealed record FinReportHeadData(FinancialReport? Report, List<string> ReportNames, List<string> Depts, List<string> Projects, DateTime Today, DateTime WorkDate,
    List<string> Currencies);
/// 财务报表页的结果（界面只读，已算好）：行 / 列定义、显示的列、每行显不显示、按（行, 列）的格、按列序号的日期范围文字，
/// 和金额的小数位（按出报表的币种）。
public sealed record FinReportResult(FrRowDef Rows, FrColDef Cols, List<int> VisibleCols, IReadOnlyList<bool> ShowRows,
    IReadOnlyDictionary<(int, int), FrCell> Cells, IReadOnlyDictionary<int, string> ColRanges, int Decimals = 2)
{
    public FrCell Cell(int r, int c) => Cells[(r, c)];
    public bool ShowRow(int r) => ShowRows[r];
}
/// 按维度科目分析表页（界面只读）：部门 / 项目值、按（科目系统号, 列）的金额、科目表、按合计科目代码的明细科目系统号。
public sealed record DimAnalysisData(List<string> Values, IReadOnlyDictionary<(int, string), decimal> Cells,
    List<(Account Acc, AccInfo Info, int Indent)> Chart, IReadOnlyDictionary<string, List<int>> TotalingAccounts);
/// 预算执行矩阵页（界面只读）：按（科目系统号, 月）的实际发生额、这一年的预算行、要列的科目、可选年份、可选部门。
public sealed record BudgetMatrixData(IReadOnlyDictionary<(int, int), decimal> Actual, List<BudgetEntry> Budgets, List<Account> Accounts,
    List<int> Years, List<string?> Depts);
public sealed record FinReportView(string Name, string Description, string RowDefinition, string ColumnDefinition, string DateFilter, string DeptFilter,
    string ProjectFilter);
public sealed record FrRowLineView(string RowNo, string Description, string TotalingType, string Totaling, string RowType, string AmountType, string Show,
    bool ShowOppositeSign, bool Bold, bool Italic, bool Underline, bool DoubleUnderline, bool NewPage, int Indentation, string Dimension1Totaling,
    string Dimension2Totaling);
public sealed record FrColLineView(string ColumnNo, string Header, string ColumnType, string LedgerEntryType, string AmountType, string Formula,
    bool ShowOppositeSign, string ComparisonDateFormula, string ComparisonPeriodFormula, string Show, string RoundingFactor, string Dimension1Totaling,
    string Dimension2Totaling);
public sealed record FrRowDefView(string Name, string Description, IReadOnlyList<FrRowLineView> Lines);
public sealed record FrColDefView(string Name, string Description, IReadOnlyList<FrColLineView> Lines);
public sealed record FrRunView(string Report, string From, string To, bool ToClosingDate, string? Dept, string? Project,
    IReadOnlyList<FrRunColumnView> Columns, IReadOnlyList<FrRunRowView> Rows);
public sealed record FrRunColumnView(string ColumnNo, string Header, string Range);
public sealed record FrRunRowView(string RowNo, string Description, IReadOnlyList<FrRunCellView> Cells);
public sealed record FrRunCellView(string ColumnNo, decimal? Value, string? Error);
public sealed record FrDrillView(string Kind, decimal? Value, string? Error, string? Formula, IReadOnlyList<FrLabelValueView> Filters, decimal Total,
    IReadOnlyList<FrRefView> Refs, IReadOnlyList<FrDrillLineView> Lines);
public sealed record FrLabelValueView(string Label, string Value);
public sealed record FrRefView(string Label, decimal? Value, string? Error);

/// 下钻的一行：总账分录，或预算行。
[JsonDerivedType(typeof(FrDrillEntryView))]
[JsonDerivedType(typeof(FrDrillBudgetView))]
public abstract record FrDrillLineView;
public sealed record FrDrillEntryView(int EntryNo, string Date, string Doc, string Account, string Description, string? Dept, string? Project,
    decimal Amount) : FrDrillLineView;
public sealed record FrDrillBudgetView(string Month, string Account, string? Dept, decimal Amount) : FrDrillLineView;

/// 财务报表应用层：报表、行定义、列定义（定义只在这里改，页面只读），运行和下钻。
public sealed class FinReportApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    public IReadOnlyList<FinReportView> Reports(Caller c) =>
        exec.Read(c, Permissions.ReportsRead, gl => gl.M.FinReports.Select(ReportOf).ToList());

    public FinReportView Report(Caller c, string name) =>
        exec.Read(c, Permissions.ReportsRead, gl => ReportOf(Find(gl, name)));

    public FinReportView PutReport(Caller c, string name, FrReportReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Report definition maintenance")), AuditAction.ReportFinancialReportSaved,
            gl => ReportOf(FinReports.PutReport(gl.M, name, r.Description, r.RowDefinition, r.ColumnDefinition, r.DateFilter, r.DeptFilter, r.ProjectFilter)),
            v => v.Name);

    public FinReportView CopyReport(Caller c, string name, FrCopyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Report definition maintenance")), AuditAction.ReportFinancialReportCopied,
            gl => ReportOf(FinReports.CopyReport(gl.M, name, r.NewName, r.CopyDefinitions)), v => $"{name} → {v.Name}");

    public FrRunView Run(Caller c, string name, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var rep = Find(gl, name);
            var calc = new FrCalc(gl, rep, Filters(gl, rep, from, to, closingDate, dept, project));
            var cols = calc.VisibleCols.ToList();
            return new FrRunView(calc.Report.Name, D(calc.Filters.From), D(calc.Filters.To), calc.Filters.ToClosingDate, calc.Filters.Dept, calc.Filters.Project,
                cols.Select(k => new FrRunColumnView(calc.Cols.Lines[k].ColumnNo, calc.Cols.Lines[k].Header, calc.ColRange(calc.Cols.Lines[k]).Text)).ToList(),
                Enumerable.Range(0, calc.Rows.Lines.Count).Where(calc.ShowRow).Select(r => new FrRunRowView(
                    calc.Rows.Lines[r].RowNo, calc.Rows.Lines[r].Description,
                    cols.Select(k => { var x = calc.Cell(r, k); return new FrRunCellView(calc.Cols.Lines[k].ColumnNo, x.Hidden ? null : x.Value, x.Error); }).ToList()))
                    .ToList());
        });

    public FrDrillView Drill(Caller c, string name, string row, string column, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var rep = Find(gl, name);
            var calc = new FrCalc(gl, rep, Filters(gl, rep, from, to, closingDate, dept, project));
            var r = calc.Rows.Lines.FindIndex(l => l.RowNo == row); var k = calc.Cols.Lines.FindIndex(l => l.ColumnNo == column);
            if (r < 0 || k < 0) throw new ArgumentException(L.T("No row {0} or column {1}", row, column));
            var d = calc.Drill(r, k);
            return new FrDrillView(d.Kind, d.Cell.Value, d.Cell.Error, d.Formula,
                d.Filters.Select(f => new FrLabelValueView(f.Label, f.Value)).ToList(),
                d.Lines.Sum(l => l.Amount),
                d.Refs.Select(x => new FrRefView(x.Label, x.Value, x.Error)).ToList(),
                d.Lines.Select(l => l.Entry is { } e
                    ? (FrDrillLineView)new FrDrillEntryView(e.No, (e.Closing ? "C" : "") + D(e.Date), e.DocNo, gl.M.AccLabel(e.AccountId), e.Memo, e.Dept, e.Project, l.Amount)
                    : new FrDrillBudgetView(l.Budget!.Month.ToString("yyyy-MM"), gl.M.AccLabel(l.Budget.AccountId), l.Budget.Dept, l.Amount)).ToList());
        });

    // ---------- 行定义、列定义 ----------

    public IReadOnlyList<FrRowDefView> RowDefinitions(Caller c) =>
        exec.Read(c, Permissions.ReportsRead, gl => gl.M.FinRowDefs.Select(RowDefOf).ToList());

    public FrRowDefView PutRowDefinition(Caller c, string name, FrRowDefReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Report definition maintenance")), AuditAction.ReportRowDefinitionSaved,
            gl => RowDefOf(FinReports.PutRowDef(gl.M, name, r.Description, r.Lines.Select(Row).ToList())), v => v.Name);

    public string CopyRowDefinition(Caller c, string name, FrCopyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Report definition maintenance")), AuditAction.ReportRowDefinitionCopied,
            gl => FinReports.CopyRowDef(gl.M, name, r.NewName).Name, v => $"{name} → {v}");

    public IReadOnlyList<FrColDefView> ColumnDefinitions(Caller c) =>
        exec.Read(c, Permissions.ReportsRead, gl => gl.M.FinColDefs.Select(ColDefOf).ToList());

    public FrColDefView PutColumnDefinition(Caller c, string name, FrColDefReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Report definition maintenance")), AuditAction.ReportColumnDefinitionSaved, gl =>
        {
            var today = gl.Today();
            return ColDefOf(FinReports.PutColDef(gl.M, name, r.Description, r.Lines.Select(l => Col(l, today)).ToList()));
        }, v => v.Name);

    public string CopyColumnDefinition(Caller c, string name, FrCopyReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Report definition maintenance")), AuditAction.ReportColumnDefinitionCopied,
            gl => FinReports.CopyColDef(gl.M, name, r.NewName).Name, v => $"{name} → {v}");

    // ---------- 读请求、抄出只读数据 ----------

    static FinancialReport Find(GlBook gl, string name) =>
        gl.M.FinReports.FirstOrDefault(r => r.Name == name) ?? throw new ArgumentException(L.T("Financial report not found: {0}", name));

    static FrFilters Filters(GlBook gl, FinancialReport r, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project)
    {
        var (f, t) = FinReports.DateFilter(r.DateFilter, gl.Today());
        return new(from ?? f, to ?? t, closingDate ?? false, dept ?? (r.DeptFilter == "" ? null : r.DeptFilter), project ?? (r.ProjectFilter == "" ? null : r.ProjectFilter));
    }

    static FrRowLine Row(FrRowLineReq l) => new()
    {
        RowNo = l.RowNo ?? "", Description = l.Description ?? "",
        TotalingType = FrText.Parse(l.TotalingType, FrTotalingType.PostingAccounts, FrText.Text), Totaling = l.Totaling ?? "",
        RowType = FrText.Parse(l.RowType, FrRowType.NetChange, FrText.Text), AmountType = FrText.Parse(l.AmountType, FrAmountType.Net, FrText.Text),
        Show = FrText.Parse(l.Show, FrRowShow.Yes, FrText.Text), ShowOppositeSign = l.ShowOppositeSign, Bold = l.Bold, Italic = l.Italic,
        Underline = l.Underline, DoubleUnderline = l.DoubleUnderline, NewPage = l.NewPage, Indentation = Math.Max(0, l.Indentation),
        Dim1Totaling = l.Dimension1Totaling ?? "", Dim2Totaling = l.Dimension2Totaling ?? ""
    };

    static FrColLine Col(FrColLineReq l, DateTime today)
    {
        var c = new FrColLine
        {
            ColumnNo = l.ColumnNo ?? "", Header = l.Header ?? "",
            ColumnType = FrText.Parse(l.ColumnType, FrColumnType.NetChange, FrText.Text),
            LedgerEntryType = FrText.Parse(l.LedgerEntryType, FrLedgerType.Entries, FrText.Text), AmountType = FrText.Parse(l.AmountType, FrAmountType.Net, FrText.Text),
            Formula = l.Formula ?? "", ShowOppositeSign = l.ShowOppositeSign, ComparisonDateFormula = l.ComparisonDateFormula ?? "",
            ComparisonPeriodFormula = l.ComparisonPeriodFormula ?? "", Show = FrText.Parse(l.Show, FrColShow.Always, FrText.Text),
            RoundingFactor = FrText.Parse(l.RoundingFactor, FrRounding.None, FrText.Text), Dim1Totaling = l.Dimension1Totaling ?? "", Dim2Totaling = l.Dimension2Totaling ?? ""
        };
        // Check the formulas now rather than on every run.
        try
        {
            if (c.ComparisonDateFormula != "") FrCalc.DateFormula(c.ComparisonDateFormula, today);
            if (c.ComparisonPeriodFormula != "") FrCalc.PeriodFormula(c.ComparisonPeriodFormula, today, today);
        }
        catch (FrError e) { throw new ArgumentException(L.T("Column {0}: {1}", c.ColumnNo, e.Message)); }
        return c;
    }

    // ---------- 界面 ----------

    /// 钻取页：报表一格（按行、列的位置）背后的筛选和分录 / 预算 / 公式引用，和这一列的舍入因子（界面只读）。没有这一格时报「没有这一格」。
    public FrCellDrill DrillCell(Caller c, string name, FrFilters f, int row, int col) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var calc = FrCalc.For(gl, name, f);
            if (row < 0 || row >= calc.Rows.Lines.Count || col < 0 || col >= calc.Cols.Lines.Count) throw new ArgumentException(L.T("No such cell"));
            return new FrCellDrill(calc.Drill(row, col), calc.Cols.Lines[col].RoundingFactor, calc.Decimals);
        });

    /// 预算执行矩阵页（界面只读）：这一年按（科目, 月）的实际发生额（借 − 贷，不含结账分录，dept 有值时只要这个部门）、这一年的预算行、
    /// 要列的明细科目（损益类或有预算的，按科目表顺序）、可选的年份（分录、预算、工作日期、今天，新的在前）和部门。
    public BudgetMatrixData BudgetMatrix(Caller c, int year, string? dept) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var actual = gl.Entries.Between(new DateTime(year, 1, 1), new DateTime(year, 12, 31), withClosing: false)
                .Where(e => dept == null || e.Dept == dept)
                .GroupBy(e => (e.AccountId.Value, e.Date.Month))
                .ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit));
            var budgets = gl.Budget.Where(b => b.Month.Year == year).ToList();
            var accounts = gl.Chart()
                .Where(x => x.Info.Type == AccType.Posting && (x.Info.IncomeStatement || budgets.Any(b => b.AccountId == x.Acc.Id)))
                .Select(x => x.Acc).ToList();
            var years = gl.Entries.DistinctYears().Concat(gl.Budget.Select(b => b.Month.Year))
                .Append(gl.WorkDate.Year).Append(DateTime.Today.Year).Distinct().OrderByDescending(y => y).ToList();
            var depts = gl.Entries.DistinctDepts().Concat(gl.Budget.Select(b => b.Dept)).Where(v => v != null).Distinct().OrderBy(v => v).ToList();
            return new BudgetMatrixData(actual, budgets, accounts, years, depts);
        });

    /// 财务报表页的抬头（界面只读）：这张报表（没有时为 null）、全部报表名、用过的部门（分录和预算里的）和项目（按名称排）、今天、工作日期。
    public FinReportHeadData FinReportHead(Caller c, string name) =>
        exec.Read(c, Permissions.ReportsRead, gl => new FinReportHeadData(gl.M.FinReports.FirstOrDefault(r => r.Name == name),
            gl.M.FinReports.Select(r => r.Name).ToList(),
            gl.Entries.DistinctDepts().Concat(gl.Budget.Select(b => b.Dept)).OfType<string>().Distinct().Order().ToList(),
            gl.Entries.DistinctProjects().Distinct().Order().ToList(),
            gl.Today(), gl.WorkDate,
            [gl.Company.Currency, .. gl.M.ParallelCurrencies.OrderBy(p => p.Slot).Select(p => p.Currency)]));

    /// 财务报表页的结果（界面只读）：在读里把每一格、每行显不显示、每列的日期范围都算好。
    /// 行 / 列定义找不到时报 ArgumentException（页面照旧显示这条错误）。
    public FinReportResult FinReportRun(Caller c, string name, FrFilters f) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var calc = FrCalc.For(gl, name, f);
            var visible = calc.VisibleCols.ToList();
            var cells = new Dictionary<(int, int), FrCell>();
            for (var r = 0; r < calc.Rows.Lines.Count; r++)
                foreach (var col in visible) cells[(r, col)] = calc.Cell(r, col);
            var show = Enumerable.Range(0, calc.Rows.Lines.Count).Select(calc.ShowRow).ToList();
            var ranges = Enumerable.Range(0, calc.Cols.Lines.Count).ToDictionary(i => i, i => calc.ColRange(calc.Cols.Lines[i]).Text);
            return new FinReportResult(calc.Rows, calc.Cols, visible, show, cells, ranges, calc.Decimals);
        });

    /// 按维度科目分析表页（界面只读）。dim 是「部门」「项目」或「期间」；months 是「期间」的各列（yyyy-MM）。
    /// 给出：用过的部门 / 项目值（按名称排）、按（科目系统号, 列）的金额（发生额不含结账分录，余额算到截止日或那个月末；
    /// 部门 / 项目为空的记在「（空）」）、科目表（带类型和缩进）、每个合计科目包含的明细科目系统号（按科目代码）。
    public DimAnalysisData DimensionAnalysis(Caller c, string dim, bool balance, DateTime from, DateTime to, IReadOnlyList<string> months) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var values = L.Norm(dim) == "Period" ? [] : (L.Norm(dim) == "Department" ? gl.Entries.DistinctDepts() : gl.Entries.DistinctProjects())
                .Distinct().OrderBy(v => v).ToList();
            var d = new Dictionary<(int, string), decimal>();
            // 整表扫描（剩余）：维度分析逐条分录按维度累计。
            foreach (var e in gl.Entries.ScanAll())
            {
                string key;
                if (L.Norm(dim) == "Period")
                {
                    var m = new DateTime(e.Date.Year, e.Date.Month, 1);
                    if (balance)
                    {
                        foreach (var k in months)
                        {
                            var end = DateTime.ParseExact(k, "yyyy-MM", null).AddMonths(1).AddDays(-1);
                            if (e.Date <= end) d[(e.AccountId, k)] = d.GetValueOrDefault((e.AccountId, k)) + e.Debit - e.Credit;
                        }
                        continue;
                    }
                    if (e.Date < from || e.Date > to || e.Closing) continue;
                    key = $"{m:yyyy-MM}";
                }
                else
                {
                    if (balance ? e.Date > to : (e.Date < from || e.Date > to || e.Closing)) continue;
                    key = (L.Norm(dim) == "Department" ? e.Dept : e.Project) ?? L.T("(empty)");
                }
                d[(e.AccountId, key)] = d.GetValueOrDefault((e.AccountId, key)) + e.Debit - e.Credit;
            }
            var chart = gl.Chart();
            var totals = chart.Where(x => x.Info.Type is not (AccType.Heading or AccType.BeginTotal or AccType.Posting))
                .Select(x => x.Acc.Code).Distinct()
                .ToDictionary(code => code, code =>
                {
                    var info = chart.First(x => x.Acc.Code == code).Info;
                    return gl.M.Accounts.Where(x => gl.InfoOf(x.Id).Type == AccType.Posting && GlBook.InTotaling(x.Code, info.Totaling)).Select(x => (int)x.Id).ToList();
                });
            return new DimAnalysisData(values, d, chart, totals);
        });

    static FinReportView ReportOf(FinancialReport r) =>
        new(r.Name, r.Description, r.RowDefinition, r.ColumnDefinition, r.DateFilter, r.DeptFilter, r.ProjectFilter);

    static FrRowLineView RowLine(FrRowLine l) => new(
        l.RowNo, l.Description, l.TotalingType.ToString(), l.Totaling, l.RowType.ToString(), l.AmountType.ToString(), l.Show.ToString(),
        l.ShowOppositeSign, l.Bold, l.Italic, l.Underline, l.DoubleUnderline, l.NewPage, l.Indentation, l.Dim1Totaling, l.Dim2Totaling);

    static FrColLineView ColLine(FrColLine l) => new(
        l.ColumnNo, l.Header, l.ColumnType.ToString(), l.LedgerEntryType.ToString(), l.AmountType.ToString(), l.Formula, l.ShowOppositeSign,
        l.ComparisonDateFormula, l.ComparisonPeriodFormula, l.Show.ToString(), l.RoundingFactor.Text(), l.Dim1Totaling, l.Dim2Totaling);

    static FrRowDefView RowDefOf(FrRowDef d) => new(d.Name, d.Description, d.Lines.Select(RowLine).ToList());
    static FrColDefView ColDefOf(FrColDef d) => new(d.Name, d.Description, d.Lines.Select(ColLine).ToList());
}
