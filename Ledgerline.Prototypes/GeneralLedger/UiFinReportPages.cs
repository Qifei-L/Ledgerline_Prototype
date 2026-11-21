using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 财务报表 (Financial Reports) on the desktop: the definitions edited in place, the report run with the report engine (FrCalc) and a
// cell's drill-down to the G/L (or budget) entries behind it. Replaces the REST-only definition editing and FrCalc.Drill of the old API.
//   data  fin-reports                          财务报表 (name, description, row / column definition, date filter)
//   write fin-report       key { name }        insert / update / delete a report
//   data  fin-row-defs / fin-col-defs          行定义 / 列定义 (name, description, lines, used by)
//   write fin-row-def / fin-col-def  key { name }
//   data  fin-row-lines?name= / fin-col-lines?name=      the lines of one definition (BC pages 104 Row Definition / 489 Column Definition)
//   write fin-row-line / fin-col-line  key { lineIdx }, params { name }   insert (before the given line, else at the end) / update / delete
//   data  fin-report-view?name=&from=&to=      the report: one row per shown row line, c1..c10 = the columns (h1..h10 their headers)
//   data  fin-report-drill?name=&row=&col=&from=&to=     the entries behind one cell (row / col: 0-based line indexes)
// Every definition change is written to the change log (表 行定义 / 列定义 / 财务报表). Registers itself when the assembly loads.
public static partial class UiData
{
    const int FrMaxCols = 10;

    [ModuleInitializer]
    internal static void InitFinReportPages()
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
        UiWrite.Writes["fin-report"] = FinReportWrite;
        UiWrite.Writes["fin-row-def"] = (gl, r) => DefWrite(gl, r, true);
        UiWrite.Writes["fin-col-def"] = (gl, r) => DefWrite(gl, r, false);
        UiWrite.Writes["fin-row-line"] = FinRowLineWrite;
        UiWrite.Writes["fin-col-line"] = FinColLineWrite;
    }

    static Row FinReportRow(GlBook gl, FinancialReport r) => R(("name", r.Name), ("description", r.Description), ("rowDefinition", r.RowDefinition),
        ("columnDefinition", r.ColumnDefinition), ("dateFilter", r.DateFilter), ("deptFilter", r.DeptFilter), ("projectFilter", r.ProjectFilter),
        ("label", $"{r.Name}　{r.Description}"));

    static IQueryCollection Q(params (string Key, string? Value)[] kv) =>
        new QueryCollection(kv.Where(x => x.Value != null).ToDictionary(x => x.Key, x => new Microsoft.Extensions.Primitives.StringValues(x.Value)));

    static string YesNo(bool b) => b ? "是" : "否";

    static bool ParseYes(string k, string? s) => s switch
    {
        null or "" or "否" or "false" or "0" or "no" => false,
        "是" or "true" or "1" or "yes" => true,
        _ => throw new UiFieldException(k, $"填「是」或「否」：{s}")
    };

    // ---------- 财务报表 / 行定义 / 列定义 (names) ----------

    static object FinReportWrite(GlBook gl, WriteReq r)
    {
        var m = gl.M;
        FinancialReport Find() => m.FinReports.FirstOrDefault(x => x.Name == r.Key.Str("name")) ?? throw new UiFieldException("name", $"找不到财务报表：{r.Key.Str("name")}");
        FinancialReport rep;
        switch (r.Op)
        {
            case "insert":
                var n = 1;
                while (m.FinReports.Any(x => x.Name == $"新报表{n}")) n++;
                rep = new FinancialReport { Name = $"新报表{n}", RowDefinition = m.FinRowDefs.FirstOrDefault()?.Name ?? "", ColumnDefinition = m.FinColDefs.FirstOrDefault()?.Name ?? "" };
                m.FinReports.Add(rep);
                m.Log("财务报表", rep.Name, "名称", null, rep.Name, "新增");
                break;
            case "update": rep = Find(); break;
            case "delete":
                rep = Find();
                m.FinReports.Remove(rep);
                m.Log("财务报表", rep.Name, "名称", rep.Name, null, "删除");
                return Sources["fin-reports"](gl, Q());
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
        {
            var s = r.Values.Str(k) ?? "";
            switch (k)
            {
                case "name":
                    if (s == "") throw new UiFieldException(k, "名称不能为空");
                    if (s != rep.Name && m.FinReports.Any(x => x.Name == s)) throw new UiFieldException(k, $"已经有财务报表叫「{s}」");
                    m.Log("财务报表", rep.Name, "名称", rep.Name, s); rep.Name = s; break;
                case "description": m.Log("财务报表", rep.Name, "说明", rep.Description, s); rep.Description = s; break;
                case "rowDefinition":
                    if (m.FinRowDefs.All(x => x.Name != s)) throw new UiFieldException(k, $"没有行定义：{s}");
                    m.Log("财务报表", rep.Name, "行定义", rep.RowDefinition, s); rep.RowDefinition = s; break;
                case "columnDefinition":
                    if (m.FinColDefs.All(x => x.Name != s)) throw new UiFieldException(k, $"没有列定义：{s}");
                    m.Log("财务报表", rep.Name, "列定义", rep.ColumnDefinition, s); rep.ColumnDefinition = s; break;
                case "dateFilter":
                    try { FinReports.DateFilter(s, gl.WorkDate); } catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
                    m.Log("财务报表", rep.Name, "日期筛选", rep.DateFilter, s); rep.DateFilter = s; break;
                case "deptFilter": m.Log("财务报表", rep.Name, "部门筛选", rep.DeptFilter, s); rep.DeptFilter = s; break;
                case "projectFilter": m.Log("财务报表", rep.Name, "项目筛选", rep.ProjectFilter, s); rep.ProjectFilter = s; break;
                case "label": case "lines": case "usedBy": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }
        var res = (Row)Sources["fin-reports"](gl, Q());
        res["key"] = R(("name", rep.Name));
        return res;
    }

    /// 行定义 / 列定义 names: insert a new empty definition, rename (the reports that use it follow), describe, delete an unused one.
    static object DefWrite(GlBook gl, WriteReq r, bool rows)
    {
        var m = gl.M;
        var table = rows ? "行定义" : "列定义";
        var names = rows ? m.FinRowDefs.Select(d => d.Name).ToList() : m.FinColDefs.Select(d => d.Name).ToList();
        string name;
        switch (r.Op)
        {
            case "insert":
                var n = 1;
                while (names.Contains($"新{table}{n}")) n++;
                name = $"新{table}{n}";
                if (rows) m.FinRowDefs.Add(new FrRowDef { Name = name }); else m.FinColDefs.Add(new FrColDef { Name = name });
                m.Log(table, name, "名称", null, name, "新增");
                break;
            case "update":
                name = r.Key.Str("name") ?? "";
                if (!names.Contains(name)) throw new UiFieldException("name", $"找不到{table}：{name}");
                break;
            case "delete":
                name = r.Key.Str("name") ?? "";
                var users = m.FinReports.Where(x => (rows ? x.RowDefinition : x.ColumnDefinition) == name).Select(x => x.Name).ToList();
                if (users.Count > 0) throw new ArgumentException($"{table}「{name}」还被财务报表 {string.Join("、", users)} 使用，不能删除");
                if (rows) m.FinRowDefs.RemoveAll(d => d.Name == name); else m.FinColDefs.RemoveAll(d => d.Name == name);
                m.Log(table, name, "名称", name, null, "删除");
                return Sources[rows ? "fin-row-defs" : "fin-col-defs"](gl, Q());
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
        {
            var s = r.Values.Str(k) ?? "";
            switch (k)
            {
                case "name":
                    if (s == "") throw new UiFieldException(k, "名称不能为空");
                    if (s != name && names.Contains(s)) throw new UiFieldException(k, $"已经有{table}叫「{s}」");
                    if (rows) m.FinRowDefs.First(d => d.Name == name).Name = s; else m.FinColDefs.First(d => d.Name == name).Name = s;
                    foreach (var rep in m.FinReports)
                        if (rows && rep.RowDefinition == name) rep.RowDefinition = s;
                        else if (!rows && rep.ColumnDefinition == name) rep.ColumnDefinition = s;
                    m.Log(table, name, "名称", name, s);
                    name = s;
                    break;
                case "description":
                    if (rows) { var d = m.FinRowDefs.First(d => d.Name == name); m.Log(table, name, "说明", d.Description, s); d.Description = s; }
                    else { var d = m.FinColDefs.First(d => d.Name == name); m.Log(table, name, "说明", d.Description, s); d.Description = s; }
                    break;
                case "lines": case "usedBy": case "label": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }
        var res = (Row)Sources[rows ? "fin-row-defs" : "fin-col-defs"](gl, Q());
        res["key"] = R(("name", name));
        return res;
    }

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

    /// Insert before the keyed line (Insert key) or at the end; update / delete the keyed line. Answers the lines with the new line's key.
    static object LinesWrite<T>(GlBook gl, WriteReq r, string table, string defName, List<T> lines, Func<T> make, Func<T, string> label,
        Action<T, string, JsonObject?> set, string source) where T : class
    {
        var idx = r.Key.Int("lineIdx");
        T line;
        int at;
        switch (r.Op)
        {
            case "insert":
                at = idx is int i && i >= 0 && i < lines.Count ? i : lines.Count;
                line = make();
                lines.Insert(at, line);
                gl.M.Log(table, defName, "行", null, $"第 {at + 1} 行", "新增");
                break;
            case "update":
            case "delete":
                if (idx is not int j || j < 0 || j >= lines.Count) throw new UiFieldException("lineIdx", "找不到这一行（请刷新）");
                at = j; line = lines[j];
                if (r.Op == "delete")
                {
                    lines.RemoveAt(j);
                    gl.M.Log(table, defName, "行", label(line), null, "删除");
                    return Sources[source](gl, Q(("name", defName)));
                }
                break;
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
            try { set(line, k, r.Values); }
            catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
            catch (Exception e) when (e is FrError or FormatException or OverflowException) { throw new UiFieldException(k, e.Message); }
        var res = (Row)Sources[source](gl, Q(("name", defName)));
        res["key"] = R(("lineIdx", at));
        return res;
    }

    static object FinRowLineWrite(GlBook gl, WriteReq r)
    {
        var d = RowDefOf(gl, r.Params.Str("name"));
        var m = gl.M;
        return LinesWrite(gl, r, "行定义", d.Name, d.Lines, () => new FrRowLine(), l => $"{l.RowNo} {l.Description}".Trim(), (l, k, v) =>
        {
            var s = v.Str(k) ?? "";
            void Log(string field, string? old, string? @new) => m.Log("行定义", $"{d.Name} {l.RowNo}".Trim(), field, old, @new);
            switch (k)
            {
                case "rowNo": Log("行号", l.RowNo, s); l.RowNo = s; break;
                case "description": Log("说明", l.Description, s); l.Description = s; break;
                case "totalingType": { var t = FrText.Parse(s, FrTotalingType.PostingAccounts, FrText.Text); Log("汇总类型", l.TotalingType.Text(), t.Text()); l.TotalingType = t; break; }
                case "totaling": Log("汇总", l.Totaling, s); l.Totaling = s; break;
                case "rowType": { var t = FrText.Parse(s, FrRowType.NetChange, FrText.Text); Log("行类型", l.RowType.Text(), t.Text()); l.RowType = t; break; }
                case "amountType": { var t = FrText.Parse(s, FrAmountType.Net, FrText.Text); Log("金额类型", l.AmountType.Text(), t.Text()); l.AmountType = t; break; }
                case "show": { var t = FrText.Parse(s, FrRowShow.Yes, FrText.Text); Log("显示", l.Show.Text(), t.Text()); l.Show = t; break; }
                case "showOppositeSign": { var b = ParseYes(k, s); Log("显示相反符号", YesNo(l.ShowOppositeSign), YesNo(b)); l.ShowOppositeSign = b; break; }
                case "bold": { var b = ParseYes(k, s); Log("粗体", YesNo(l.Bold), YesNo(b)); l.Bold = b; break; }
                case "italic": { var b = ParseYes(k, s); Log("斜体", YesNo(l.Italic), YesNo(b)); l.Italic = b; break; }
                case "underline": { var b = ParseYes(k, s); Log("下划线", YesNo(l.Underline), YesNo(b)); l.Underline = b; break; }
                case "doubleUnderline": { var b = ParseYes(k, s); Log("双下划线", YesNo(l.DoubleUnderline), YesNo(b)); l.DoubleUnderline = b; break; }
                case "newPage": { var b = ParseYes(k, s); Log("新页", YesNo(l.NewPage), YesNo(b)); l.NewPage = b; break; }
                case "indentation":
                {
                    var n = v.Int(k) ?? 0;
                    if (n is < 0 or > 10) throw new UiFieldException(k, "缩进是 0 ~ 10");
                    Log("缩进", l.Indentation.ToString(), n.ToString()); l.Indentation = n; break;
                }
                case "dim1Totaling": Log("部门汇总", l.Dim1Totaling, s); l.Dim1Totaling = s; break;
                case "dim2Totaling": Log("项目汇总", l.Dim2Totaling, s); l.Dim2Totaling = s; break;
                case "lineIdx": case "isBold": case "heading": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }, "fin-row-lines");
    }

    static object FinColLineWrite(GlBook gl, WriteReq r)
    {
        var d = ColDefOf(gl, r.Params.Str("name"));
        var m = gl.M;
        return LinesWrite(gl, r, "列定义", d.Name, d.Lines, () => new FrColLine(), l => $"{l.ColumnNo} {l.Header}".Trim(), (l, k, v) =>
        {
            var s = v.Str(k) ?? "";
            void Log(string field, string? old, string? @new) => m.Log("列定义", $"{d.Name} {l.ColumnNo}".Trim(), field, old, @new);
            switch (k)
            {
                case "columnNo": Log("列号", l.ColumnNo, s); l.ColumnNo = s; break;
                case "columnHeader": Log("列标题", l.Header, s); l.Header = s; break;
                case "columnType": { var t = FrText.Parse(s, FrColumnType.NetChange, FrText.Text); Log("列类型", l.ColumnType.Text(), t.Text()); l.ColumnType = t; break; }
                case "ledgerEntryType": { var t = FrText.Parse(s, FrLedgerType.Entries, FrText.Text); Log("分类账分录类型", l.LedgerEntryType.Text(), t.Text()); l.LedgerEntryType = t; break; }
                case "amountType": { var t = FrText.Parse(s, FrAmountType.Net, FrText.Text); Log("金额类型", l.AmountType.Text(), t.Text()); l.AmountType = t; break; }
                case "formula": Log("公式", l.Formula, s); l.Formula = s; break;
                case "showOppositeSign": { var b = ParseYes(k, s); Log("显示相反符号", YesNo(l.ShowOppositeSign), YesNo(b)); l.ShowOppositeSign = b; break; }
                case "comparisonDateFormula":
                    // The same check as the report runs: the date formula must read.
                    if (s.Trim() != "") FrCalc.DateFormula(s, new DateTime(2026, 1, 31));
                    Log("比较日期公式", l.ComparisonDateFormula, s); l.ComparisonDateFormula = s; break;
                case "comparisonPeriodFormula":
                    if (s.Trim() != "") FrCalc.PeriodFormula(s, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));
                    Log("比较期间公式", l.ComparisonPeriodFormula, s); l.ComparisonPeriodFormula = s; break;
                case "show": { var t = FrText.Parse(s, FrColShow.Always, FrText.Text); Log("显示", l.Show.Text(), t.Text()); l.Show = t; break; }
                case "roundingFactor": { var t = FrText.Parse(s, FrRounding.None, FrText.Text); Log("舍入系数", l.RoundingFactor.Text(), t.Text()); l.RoundingFactor = t; break; }
                case "dim1Totaling": Log("部门汇总", l.Dim1Totaling, s); l.Dim1Totaling = s; break;
                case "dim2Totaling": Log("项目汇总", l.Dim2Totaling, s); l.Dim2Totaling = s; break;
                case "lineIdx": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }, "fin-col-lines");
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
