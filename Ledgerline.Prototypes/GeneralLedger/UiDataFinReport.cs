using System.Globalization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 财务报表 (Financial Reports) on the desktop: the definitions (edited in place: UiWriteFinReport.cs), the report run with the report
// engine (FrCalc) and a cell's drill-down to the G/L (or budget) entries behind it.
//   data  fin-reports                          财务报表 (name, description, row / column definition, date filter)
//   data  fin-row-defs / fin-col-defs          行定义 / 列定义 (name, description, lines, used by)
//   data  fin-row-lines?name= / fin-col-lines?name=      the lines of one definition (BC pages 104 Row Definition / 489 Column Definition)
//   data  fin-report-view?name=&from=&to=      the report: one row per shown row line, c1..c10 = the columns (h1..h10 their headers)
//   data  fin-report-drill?name=&row=&col=&from=&to=     the entries behind one cell (row / col: 0-based line indexes)
public static partial class UiData
{
    const int FrMaxCols = 10;

    public static void RegisterFinReport()
    {
        Sources["fin-reports"] = (gl, q) => List(gl.M.FinReports.Select(r => FinReportRow(gl, r)), q, ["name", "description", "rowDefinition", "columnDefinition"]);
        Sources["fin-row-defs"] = (gl, q) => List(gl.M.FinRowDefs.Select(d => R(("name", d.Name), ("description", d.Description), ("lines", d.Lines.Count),
            ("usedBy", string.Join("、", gl.M.FinReports.Where(r => r.RowDefinition == d.Name).Select(r => r.Name))), ("label", $"{d.Name}　{d.Description}"))),
            q, ["name", "description"]);
        Sources["fin-col-defs"] = (gl, q) => List(gl.M.FinColDefs.Select(d => R(("name", d.Name), ("description", d.Description), ("lines", d.Lines.Count),
            ("usedBy", string.Join("、", gl.M.FinReports.Where(r => r.ColumnDefinition == d.Name).Select(r => r.Name))), ("label", $"{d.Name}　{d.Description}"))),
            q, ["name", "description"]);
        Sources["fin-row-lines"] = FinRowLines;
        Sources["fin-col-lines"] = FinColLines;
        Sources["fin-report-view"] = FinReportView;
        Sources["fin-report-drill"] = FinReportDrill;
    }

    static Row FinReportRow(GlBook gl, FinancialReport r) => R(("name", r.Name), ("description", r.Description), ("rowDefinition", r.RowDefinition),
        ("columnDefinition", r.ColumnDefinition), ("dateFilter", r.DateFilter), ("deptFilter", r.DeptFilter), ("projectFilter", r.ProjectFilter),
        ("label", $"{r.Name}　{r.Description}"));

    static IQueryCollection Q(params (string Key, string? Value)[] kv) =>
        new QueryCollection(kv.Where(x => x.Value != null).ToDictionary(x => x.Key, x => new Microsoft.Extensions.Primitives.StringValues(x.Value)));

    static string YesNo(bool b) => b ? "是" : "否";

    // ---------- 行定义的行 ----------

    static FrRowDef RowDefOf(GlBook gl, string? name) =>
        gl.M.FinRowDefs.FirstOrDefault(d => d.Name == name) ?? throw new ArgumentException($"没有行定义：{name}（请从行定义列表打开）");
    static FrColDef ColDefOf(GlBook gl, string? name) =>
        gl.M.FinColDefs.FirstOrDefault(d => d.Name == name) ?? throw new ArgumentException($"没有列定义：{name}（请从列定义列表打开）");

    static object FinRowLines(GlBook gl, IQueryCollection q)
    {
        var d = RowDefOf(gl, Str(q, "name"));
        var rows = d.Lines.Select((l, i) => R(("lineIdx", i), ("rowNo", l.RowNo), ("description", l.Description), ("totalingType", l.TotalingType.Text()),
            ("totaling", l.Totaling), ("rowType", l.RowType.Text()), ("amountType", l.AmountType.Text()), ("showOppositeSign", YesNo(l.ShowOppositeSign)),
            ("show", l.Show.Text()), ("bold", YesNo(l.Bold)), ("italic", YesNo(l.Italic)), ("underline", YesNo(l.Underline)),
            ("doubleUnderline", YesNo(l.DoubleUnderline)), ("newPage", YesNo(l.NewPage)), ("indentation", l.Indentation),
            ("dim1Totaling", l.Dim1Totaling), ("dim2Totaling", l.Dim2Totaling), ("isBold", l.Bold), ("heading", FrCalc.IsHeading(l))));
        var res = List(rows, q, ["rowNo", "description", "totaling"]);
        res["record"] = R(("name", d.Name), ("description", d.Description), ("caption", $"{d.Name}　{d.Description}"));
        return res;
    }

    static object FinColLines(GlBook gl, IQueryCollection q)
    {
        var d = ColDefOf(gl, Str(q, "name"));
        var rows = d.Lines.Select((l, i) => R(("lineIdx", i), ("columnNo", l.ColumnNo), ("columnHeader", l.Header), ("columnType", l.ColumnType.Text()),
            ("ledgerEntryType", l.LedgerEntryType.Text()), ("amountType", l.AmountType.Text()), ("formula", l.Formula), ("showOppositeSign", YesNo(l.ShowOppositeSign)),
            ("comparisonDateFormula", l.ComparisonDateFormula), ("comparisonPeriodFormula", l.ComparisonPeriodFormula), ("show", l.Show.Text()),
            ("roundingFactor", l.RoundingFactor.Text()), ("dim1Totaling", l.Dim1Totaling), ("dim2Totaling", l.Dim2Totaling)));
        var res = List(rows, q, ["columnNo", "columnHeader", "formula"]);
        res["record"] = R(("name", d.Name), ("description", d.Description), ("caption", $"{d.Name}　{d.Description}"));
        return res;
    }

    // ---------- 查看财务报表 and the drill-down ----------

    /// The report's dates: from / to when given, else its own date filter (本月 ...) at the work date.
    static (FrCalc Calc, DateTime From, DateTime To) FrRun(GlBook gl, IQueryCollection q)
    {
        var name = Str(q, "name") ?? gl.M.FinReports.FirstOrDefault()?.Name ?? throw new ArgumentException("还没有财务报表");
        var report = gl.M.FinReports.FirstOrDefault(r => r.Name == name) ?? throw new ArgumentException($"没有财务报表：{name}");
        var (f0, t0) = FinReports.DateFilter(report.DateFilter, gl.WorkDate);
        DateTime from = Date(q, "from") ?? f0, to = Date(q, "to") ?? t0;
        if (to < from) throw new ArgumentException("日期筛选的结束日期早于开始日期");
        var dept = Str(q, "dept") ?? (report.DeptFilter == "" ? null : report.DeptFilter);
        var project = Str(q, "project") ?? (report.ProjectFilter == "" ? null : report.ProjectFilter);
        return (new FrCalc(gl, report, new FrFilters(from, to, true, dept, project)), from, to);
    }

    static decimal Scaled(decimal v, FrRounding f) => f switch
    {
        FrRounding.None => Money.Round(v),
        FrRounding.One => Money.Round(v, 0),
        FrRounding.Thousand => Money.Round(v / 1000, 1),
        _ => Money.Round(v / 1000000, 1),
    };

    /// fin-report-view: c1..c10 = the shown columns in order, h1..h10 their headers (with the column's dates), drill1..drill10 whether a
    /// cell can be drilled into (an account row × a non-formula column), col1..col10 the column line behind cN.
    static object FinReportView(GlBook gl, IQueryCollection q)
    {
        var (calc, from, to) = FrRun(gl, q);
        var cols = calc.VisibleCols.Take(FrMaxCols).ToList();
        var rec = R(("name", calc.Report.Name), ("description", calc.Report.Description), ("rowDefinition", calc.Report.RowDefinition),
            ("columnDefinition", calc.Report.ColumnDefinition), ("from", D(from)), ("to", D(to)), ("dateFilter", $"{D(from)}..{D(to)}"));
        for (var k = 0; k < cols.Count; k++)
        {
            var c = calc.Cols.Lines[cols[k]];
            var range = c.ColumnType == FrColumnType.Formula ? "" : calc.ColRange(c) is { IsEmpty: false } cr ? $"（{(cr.From == DateTime.MinValue ? "" : D(cr.From))}..{D(cr.To)}）" : "（空区间）";
            rec[$"h{k + 1}"] = $"{(c.Header == "" ? c.ColumnNo : c.Header)}{range}";
        }
        var rows = Enumerable.Range(0, calc.Rows.Lines.Count).Where(calc.ShowRow).Select(r =>
        {
            var l = calc.Rows.Lines[r];
            var row = R(("rowIdx", r), ("rowNo", l.RowNo), ("description", l.Description), ("indent", l.Indentation), ("bold", l.Bold), ("italic", l.Italic),
                ("underline", l.DoubleUnderline ? "double" : l.Underline ? "single" : ""), ("totalingType", l.TotalingType.Text()), ("totaling", l.Totaling),
                ("name", calc.Report.Name), ("from", D(from)), ("to", D(to)));
            var errors = new List<string>();
            var account = !FrCalc.IsHeading(l) && l.TotalingType is FrTotalingType.PostingAccounts or FrTotalingType.TotalAccounts;
            for (var k = 0; k < cols.Count; k++)
            {
                var c = calc.Cols.Lines[cols[k]];
                var cell = calc.Cell(r, cols[k]);
                row[$"c{k + 1}"] = cell.Value is decimal v && !cell.Hidden ? Scaled(v, c.RoundingFactor) : null;
                row[$"col{k + 1}"] = cols[k];
                row[$"drill{k + 1}"] = account && c.ColumnType != FrColumnType.Formula;
                if (cell.Error != null) errors.Add($"{(c.Header == "" ? c.ColumnNo : c.Header)}：{cell.Error}");
            }
            row["error"] = errors.Count == 0 ? null : string.Join("；", errors);
            foreach (var (k, v) in rec) if (k.StartsWith('h')) row[k] = v;
            return row;
        });
        var res = List(rows, q, ["rowNo", "description"]);
        res["record"] = rec;
        return res;
    }

    /// The G/L entries (or budget entries) behind one cell, in the cell's sign (row and column opposite signs applied): they add up to the cell.
    static object FinReportDrill(GlBook gl, IQueryCollection q)
    {
        var (calc, from, to) = FrRun(gl, q);
        var r = int.TryParse(Str(q, "row"), out var ri) && ri >= 0 && ri < calc.Rows.Lines.Count ? ri : throw new ArgumentException("请指定行（row）");
        var c = int.TryParse(Str(q, "col"), out var ci) && ci >= 0 && ci < calc.Cols.Lines.Count ? ci : throw new ArgumentException("请指定列（col）");
        var row = calc.Rows.Lines[r]; var col = calc.Cols.Lines[c];
        var sign = (row.ShowOppositeSign ? -1 : 1) * (col.ShowOppositeSign ? -1 : 1);
        var m = gl.M;
        var note = FrCalc.IsHeading(row) ? "标题行没有金额" : row.TotalingType is FrTotalingType.Formula or FrTotalingType.SetBaseForPercent ? $"公式行：{row.Totaling}（看它引用的行）"
            : col.ColumnType == FrColumnType.Formula ? $"公式列：{col.Formula}（看它引用的列）" : null;
        var lines = note == null ? calc.Lines(r, c) : [];
        var rows = lines.Select(x => x.Entry is { } e
            ? R(("source", "总账分录"), ("entryNo", e.No), ("postingDate", D(e.Date)), ("documentNo", e.DocNo), ("accountNo", m.Acc(e.AccountId)?.Code),
                ("accountName", m.Acc(e.AccountId)?.Name), ("description", e.Memo), ("debit", e.Debit), ("credit", e.Credit), ("amount", sign * x.Amount),
                ("dept", e.Dept), ("project", e.Project), ("closing", e.Closing ? "是" : null))
            : R(("source", "预算分录"), ("postingDate", D(x.Budget!.Month)), ("accountNo", m.Acc(x.Budget.AccountId)?.Code), ("accountName", m.Acc(x.Budget.AccountId)?.Name),
                ("description", "预算"), ("amount", sign * x.Amount), ("dept", x.Budget.Dept))).ToList();
        var res = List(rows, q, ["documentNo", "accountNo", "accountName", "description"], "amount", "debit", "credit");
        var cell = calc.Cell(r, c);
        var range = calc.CellRange(r, c);
        res["record"] = R(("name", calc.Report.Name), ("cell", $"{row.RowNo} {row.Description} × {(col.Header == "" ? col.ColumnNo : col.Header)}"),
            ("range", range.Text), ("totaling", row.Totaling), ("value", cell.Value), ("note", note),
            ("caption", $"{calc.Report.Name}：{row.RowNo} {row.Description} × {(col.Header == "" ? col.ColumnNo : col.Header)}，{range.Text}，单元格 {cell.Value?.ToString("N2", CultureInfo.InvariantCulture) ?? "（空）"}"
                + (note == null ? "" : $"；{note}")));
        return res;
    }
}
