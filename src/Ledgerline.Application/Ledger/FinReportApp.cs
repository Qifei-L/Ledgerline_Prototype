using System.Text.Json.Serialization;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public record FrRowLineReq(string? RowNo, string? Description, string? TotalingType, string? Totaling, string? RowType, string? AmountType, string? Show,
    bool ShowOppositeSign = false, bool Bold = false, bool Italic = false, bool Underline = false, bool DoubleUnderline = false, bool NewPage = false,
    int Indentation = 0, string? Dimension1Totaling = null, string? Dimension2Totaling = null, bool ExpandAccounts = false);
public record FrRowDefReq(string? Description, List<FrRowLineReq> Lines);
public record FrColLineReq(string? ColumnNo, string? Header, string? ColumnType, string? LedgerEntryType, string? AmountType, string? Formula,
    bool ShowOppositeSign = false, string? ComparisonDateFormula = null, string? ComparisonPeriodFormula = null, string? Show = null,
    string? RoundingFactor = null, string? Dimension1Totaling = null, string? Dimension2Totaling = null);
public record FrColDefReq(string? Description, List<FrColLineReq> Lines);
public record FrReportReq(string? Description, string RowDefinition, string ColumnDefinition, string? DateFilter, string? DeptFilter, string? ProjectFilter);
public record FrCopyReq(string NewName, bool CopyDefinitions = false);

/// Drill-down of one report cell (read-only for the UI): the drill-down result, the rounding factor of this column.
public sealed record FrCellDrill(FrDrill Drill, FrRounding Rounding, int Decimals = 2);
/// The heading of the financial reports page (read-only for the UI): the report, all report names, departments, projects, today, work date,
/// and the currencies the report can be produced in (local currency first, then the book's parallel currencies).
public sealed record FinReportHeadData(FinancialReport? Report, List<string> ReportNames, List<string> Depts, List<string> Projects, DateTime Today, DateTime WorkDate,
    List<string> Currencies);
/// The result of the financial reports page (read-only for the UI, already worked out): row / column definitions, the columns shown, whether each row is shown, the cells by (row, column), the date range text by column number,
/// and the amount decimals (by the currency of the report).
public sealed record FinReportResult(FrRowDef Rows, FrColDef Cols, List<int> VisibleCols, IReadOnlyList<bool> ShowRows,
    IReadOnlyDictionary<(int, int), FrCell> Cells, IReadOnlyDictionary<int, string> ColRanges, int Decimals = 2)
{
    public FrCell Cell(int r, int c) => Cells[(r, c)];
    public bool ShowRow(int r) => ShowRows[r];
}
/// The analysis by dimension and account page (read-only for the UI): department / project values, amounts by (account system id, column), the chart of accounts, the detail account system ids by total account code.
public sealed record DimAnalysisData(List<string> Values, IReadOnlyDictionary<(int, string), decimal> Cells,
    List<(Account Acc, AccInfo Info, int Indent)> Chart, IReadOnlyDictionary<string, List<int>> TotalingAccounts);
/// The budget execution matrix page (read-only for the UI): actuals by (account system id, month), this year's budget rows, the accounts to list, selectable years, selectable departments.
public sealed record BudgetMatrixData(IReadOnlyDictionary<(int, int), decimal> Actual, List<BudgetEntry> Budgets, List<Account> Accounts,
    List<int> Years, List<string?> Depts);
public sealed record FinReportView(string Name, string Description, string RowDefinition, string ColumnDefinition, string DateFilter, string DeptFilter,
    string ProjectFilter);
public sealed record FrRowLineView(string RowNo, string Description, string TotalingType, string Totaling, string RowType, string AmountType, string Show,
    bool ShowOppositeSign, bool Bold, bool Italic, bool Underline, bool DoubleUnderline, bool NewPage, int Indentation, string Dimension1Totaling,
    string Dimension2Totaling, bool ExpandAccounts);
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

/// One drill-down row: a G/L entry, or a budget row.
[JsonDerivedType(typeof(FrDrillEntryView))]
[JsonDerivedType(typeof(FrDrillBudgetView))]
public abstract record FrDrillLineView;
public sealed record FrDrillEntryView(int EntryNo, string Date, string Doc, string Account, string Description, string? Dept, string? Project,
    decimal Amount) : FrDrillLineView;
public sealed record FrDrillBudgetView(string Month, string Account, string? Dept, decimal Amount) : FrDrillLineView;

/// The financial reports application layer: reports, row definitions, column definitions (definitions are only changed here, pages are read-only), running and drilling down.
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

    // ---------- Row definitions, column definitions ----------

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

    // ---------- Read requests, copying out read-only data ----------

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
        Dim1Totaling = l.Dimension1Totaling ?? "", Dim2Totaling = l.Dimension2Totaling ?? "", ExpandAccounts = l.ExpandAccounts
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

    // ---------- UI ----------

    /// The drill-down page: the filter and entries / budget / formula references behind one report cell (by row and column position), and the rounding factor of this column (read-only for the UI). If there is no such cell it reports "no such cell".
    public FrCellDrill DrillCell(Caller c, string name, FrFilters f, int row, int col) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var calc = FrCalc.For(gl, name, f);
            if (row < 0 || row >= calc.Rows.Lines.Count || col < 0 || col >= calc.Cols.Lines.Count) throw new ArgumentException(L.T("No such cell"));
            return new FrCellDrill(calc.Drill(row, col), calc.Cols.Lines[col].RoundingFactor, calc.Decimals);
        });

    /// The budget execution matrix page (read-only for the UI): this year's actuals by (account, month) (debit - credit, excluding closing entries, only this department when dept has a value), this year's budget rows,
    /// the detail accounts to list (profit-and-loss ones or those with a budget, in chart-of-accounts order), selectable years (entries, budget, work date, today, newest first) and departments.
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

    /// The heading of the financial reports page (read-only for the UI): this report (null when there is none), all report names, departments used (in entries and budget) and projects (sorted by name), today, work date.
    public FinReportHeadData FinReportHead(Caller c, string name) =>
        exec.Read(c, Permissions.ReportsRead, gl => new FinReportHeadData(gl.M.FinReports.FirstOrDefault(r => r.Name == name),
            gl.M.FinReports.Select(r => r.Name).ToList(),
            gl.Entries.DistinctDepts().Concat(gl.Budget.Select(b => b.Dept)).OfType<string>().Distinct().Order().ToList(),
            gl.Entries.DistinctProjects().Distinct().Order().ToList(),
            gl.Today(), gl.WorkDate,
            [gl.Company.Currency, .. gl.M.ParallelCurrencies.OrderBy(p => p.Slot).Select(p => p.Currency)]));

    /// The result of the financial reports page (read-only for the UI): every cell, whether each row is shown, and the date range of each column are all worked out inside the read.
    /// When the row / column definition is not found it reports ArgumentException (the page shows this error as before).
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

    /// The analysis by dimension and account page (read-only for the UI). dim is "department", "project" or "period"; months are the columns of "period" (yyyy-MM).
    /// Gives: the department / project values used (sorted by name), amounts by (account system id, column) (turnover excludes closing entries, balances are worked out to the cut-off date or to that month end;
    /// those with no department / project go to "(empty)"), the chart of accounts (with type and indentation), the detail account system ids that each total account contains (by account code).
    public DimAnalysisData DimensionAnalysis(Caller c, string dim, bool balance, DateTime from, DateTime to, IReadOnlyList<string> months) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var values = L.Norm(dim) == "Period" ? [] : (L.Norm(dim) == "Department" ? gl.Entries.DistinctDepts() : gl.Entries.DistinctProjects())
                .Distinct().OrderBy(v => v).ToList();
            var d = new Dictionary<(int, string), decimal>();
            // Full table scan (remaining): the dimension analysis accumulates entry by entry by dimension.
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
        l.ShowOppositeSign, l.Bold, l.Italic, l.Underline, l.DoubleUnderline, l.NewPage, l.Indentation, l.Dim1Totaling, l.Dim2Totaling, l.ExpandAccounts);

    static FrColLineView ColLine(FrColLine l) => new(
        l.ColumnNo, l.Header, l.ColumnType.ToString(), l.LedgerEntryType.ToString(), l.AmountType.ToString(), l.Formula, l.ShowOppositeSign,
        l.ComparisonDateFormula, l.ComparisonPeriodFormula, l.Show.ToString(), l.RoundingFactor.Text(), l.Dim1Totaling, l.Dim2Totaling);

    static FrRowDefView RowDefOf(FrRowDef d) => new(d.Name, d.Description, d.Lines.Select(RowLine).ToList());
    static FrColDefView ColDefOf(FrColDef d) => new(d.Name, d.Description, d.Lines.Select(ColLine).ToList());
}
