using Ledgerline.Api;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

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

/// Local API for financial reports: definitions are edited here only (the pages are read-only).
public static class FinReportApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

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
        catch (FrError e) { throw new ArgumentException($"列 {c.ColumnNo}：{e.Message}"); }
        return c;
    }

    public static object RowLineOut(FrRowLine l) => new
    {
        rowNo = l.RowNo, description = l.Description, totalingType = l.TotalingType.ToString(), totaling = l.Totaling, rowType = l.RowType.ToString(),
        amountType = l.AmountType.ToString(), show = l.Show.ToString(), showOppositeSign = l.ShowOppositeSign, bold = l.Bold, italic = l.Italic,
        underline = l.Underline, doubleUnderline = l.DoubleUnderline, newPage = l.NewPage, indentation = l.Indentation,
        dimension1Totaling = l.Dim1Totaling, dimension2Totaling = l.Dim2Totaling
    };

    public static object ColLineOut(FrColLine l) => new
    {
        columnNo = l.ColumnNo, header = l.Header, columnType = l.ColumnType.ToString(), ledgerEntryType = l.LedgerEntryType.ToString(),
        amountType = l.AmountType.ToString(), formula = l.Formula, showOppositeSign = l.ShowOppositeSign, comparisonDateFormula = l.ComparisonDateFormula,
        comparisonPeriodFormula = l.ComparisonPeriodFormula, show = l.Show.ToString(), roundingFactor = l.RoundingFactor.Text(),
        dimension1Totaling = l.Dim1Totaling, dimension2Totaling = l.Dim2Totaling
    };

    static object ReportOut(FinancialReport r) => new
    {
        name = r.Name, description = r.Description, rowDefinition = r.RowDefinition, columnDefinition = r.ColumnDefinition,
        dateFilter = r.DateFilter, deptFilter = r.DeptFilter, projectFilter = r.ProjectFilter
    };

    static FrFilters Filters(GlBook gl, FinancialReport r, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project)
    {
        var (f, t) = FinReports.DateFilter(r.DateFilter, gl.Today());
        return new(from ?? f, to ?? t, closingDate ?? false, dept ?? (r.DeptFilter == "" ? null : r.DeptFilter), project ?? (r.ProjectFilter == "" ? null : r.ProjectFilter));
    }

    static FinancialReport Report(GlBook gl, string name) => gl.M.FinReports.FirstOrDefault(r => r.Name == name) ?? throw new ArgumentException($"没有财务报表：{name}");

    static object RunOut(FrCalc calc)
    {
        var cols = calc.VisibleCols.ToList();
        return new
        {
            report = calc.Report.Name, from = calc.Filters.From.ToString("yyyy-MM-dd"), to = calc.Filters.To.ToString("yyyy-MM-dd"),
            toClosingDate = calc.Filters.ToClosingDate, dept = calc.Filters.Dept, project = calc.Filters.Project,
            columns = cols.Select(c => new { columnNo = calc.Cols.Lines[c].ColumnNo, header = calc.Cols.Lines[c].Header, range = calc.ColRange(calc.Cols.Lines[c]).Text }),
            rows = Enumerable.Range(0, calc.Rows.Lines.Count).Where(calc.ShowRow).Select(r => new
            {
                rowNo = calc.Rows.Lines[r].RowNo, description = calc.Rows.Lines[r].Description,
                cells = cols.Select(c => { var x = calc.Cell(r, c); return new { columnNo = calc.Cols.Lines[c].ColumnNo, value = x.Hidden ? null : x.Value, error = x.Error }; })
            })
        };
    }

    public static void MapFinReportApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/financial-reports", (HttpContext http) => Do(http, Permissions.ReportsRead, gl => gl.M.FinReports.Select(ReportOut).ToList()));
        api.MapGet("/financial-reports/{name}", (HttpContext http, string name) => Do(http, Permissions.ReportsRead, gl => ReportOut(Report(gl, name))));
        api.MapPut("/financial-reports/{name}", (HttpContext http, string name, FrReportReq r) => WExempt(http, Permissions.SettingsManage, "报表定义维护", gl =>
            ReportOut(FinReports.PutReport(gl.M, name, r.Description, r.RowDefinition, r.ColumnDefinition, r.DateFilter, r.DeptFilter, r.ProjectFilter))));
        api.MapPost("/financial-reports/{name}/copy", (HttpContext http, string name, FrCopyReq r) => WExempt(http, Permissions.SettingsManage, "报表定义维护", gl => ReportOut(FinReports.CopyReport(gl.M, name, r.NewName, r.CopyDefinitions))));
        api.MapGet("/financial-reports/{name}/run", (HttpContext http, string name, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project) => Do(http, Permissions.ReportsRead, gl =>
        {
            var rep = Report(gl, name);
            return RunOut(new FrCalc(gl, rep, Filters(gl, rep, from, to, closingDate, dept, project)));
        }));
        api.MapGet("/financial-reports/{name}/drill", (HttpContext http, string name, string row, string column, DateTime? from, DateTime? to, bool? closingDate, string? dept, string? project) => Do(http, Permissions.ReportsRead, gl =>
        {
            var rep = Report(gl, name);
            var calc = new FrCalc(gl, rep, Filters(gl, rep, from, to, closingDate, dept, project));
            var r = calc.Rows.Lines.FindIndex(l => l.RowNo == row); var c = calc.Cols.Lines.FindIndex(l => l.ColumnNo == column);
            if (r < 0 || c < 0) throw new ArgumentException($"没有行 {row} 或列 {column}");
            var d = calc.Drill(r, c);
            return new
            {
                kind = d.Kind, value = d.Cell.Value, error = d.Cell.Error, formula = d.Formula,
                filters = d.Filters.Select(f => new { label = f.Label, value = f.Value }),
                total = d.Lines.Sum(l => l.Amount),
                refs = d.Refs.Select(x => new { label = x.Label, value = x.Value, error = x.Error }),
                lines = d.Lines.Select(l => l.Entry is { } e
                    ? (object)new { entryNo = e.No, date = (e.Closing ? "C" : "") + e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId), description = e.Memo, dept = e.Dept, project = e.Project, amount = l.Amount }
                    : new { month = l.Budget!.Month.ToString("yyyy-MM"), account = gl.M.AccLabel(l.Budget.AccountId), dept = l.Budget.Dept, amount = l.Amount })
            };
        }));
        api.MapGet("/row-definitions", (HttpContext http) => Do(http, Permissions.ReportsRead, gl => gl.M.FinRowDefs.Select(d => new { name = d.Name, description = d.Description, lines = d.Lines.Select(RowLineOut) }).ToList()));
        api.MapPut("/row-definitions/{name}", (HttpContext http, string name, FrRowDefReq r) => WExempt(http, Permissions.SettingsManage, "报表定义维护", gl =>
        {
            var d = FinReports.PutRowDef(gl.M, name, r.Description, r.Lines.Select(Row).ToList());
            return new { name = d.Name, description = d.Description, lines = d.Lines.Select(RowLineOut) };
        }));
        api.MapPost("/row-definitions/{name}/copy", (HttpContext http, string name, FrCopyReq r) => WExempt(http, Permissions.SettingsManage, "报表定义维护", gl => FinReports.CopyRowDef(gl.M, name, r.NewName).Name));
        api.MapGet("/column-definitions", (HttpContext http) => Do(http, Permissions.ReportsRead, gl => gl.M.FinColDefs.Select(d => new { name = d.Name, description = d.Description, lines = d.Lines.Select(ColLineOut) }).ToList()));
        api.MapPut("/column-definitions/{name}", (HttpContext http, string name, FrColDefReq r) => WExempt(http, Permissions.SettingsManage, "报表定义维护", gl =>
        {
            var today = gl.Today();
            var d = FinReports.PutColDef(gl.M, name, r.Description, r.Lines.Select(l => Col(l, today)).ToList());
            return new { name = d.Name, description = d.Description, lines = d.Lines.Select(ColLineOut) };
        }));
        api.MapPost("/column-definitions/{name}/copy", (HttpContext http, string name, FrCopyReq r) => WExempt(http, Permissions.SettingsManage, "报表定义维护", gl => FinReports.CopyColDef(gl.M, name, r.NewName).Name));
    }
}
