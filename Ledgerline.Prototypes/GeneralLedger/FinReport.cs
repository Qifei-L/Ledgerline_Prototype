using System.Globalization;
using System.Text.RegularExpressions;

namespace Ledgerline.Prototypes.GeneralLedger;

// ---------- BC Financial Reports (formerly Account Schedules): a report = row definition × column definition ----------

public enum FrTotalingType { PostingAccounts, TotalAccounts, Formula, SetBaseForPercent }
public enum FrRowType { NetChange, BalanceAtDate, BeginningBalance }
public enum FrAmountType { Net, Debit, Credit }
public enum FrRowShow { Yes, No, IfAnyColumnNotZero, WhenPositiveBalance, WhenNegativeBalance }
public enum FrColumnType { Formula, NetChange, BalanceAtDate, BeginningBalance, YearToDate, RestOfFiscalYear, EntireFiscalYear }
public enum FrLedgerType { Entries, BudgetEntries }
public enum FrColShow { Always, Never, WhenPositive, WhenNegative }
public enum FrRounding { None, One, Thousand, Million }

/// One row definition line (BC: Acc. Schedule Line).
public class FrRowLine
{
    public string RowNo { get; set; } = "";
    public string Description { get; set; } = "";
    public FrTotalingType TotalingType { get; set; }
    /// Account filter (6001*|6051, 6401..6403) or a formula (R10-R20, R10..R30, R10-R20%).
    public string Totaling { get; set; } = "";
    public FrRowType RowType { get; set; }
    public FrAmountType AmountType { get; set; }
    public FrRowShow Show { get; set; }
    public bool ShowOppositeSign { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool DoubleUnderline { get; set; }
    public bool NewPage { get; set; }
    public int Indentation { get; set; }
    /// 部门 / 项目 totaling: "销售部|管理部"; "（空）" = entries without that dimension.
    public string Dim1Totaling { get; set; } = "";
    public string Dim2Totaling { get; set; } = "";
}

public class FrRowDef
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<FrRowLine> Lines { get; set; } = new();
}

/// One column definition line (BC: Column Layout).
public class FrColLine
{
    public string ColumnNo { get; set; } = "";
    public string Header { get; set; } = "";
    public FrColumnType ColumnType { get; set; } = FrColumnType.NetChange;
    public FrLedgerType LedgerEntryType { get; set; }
    public FrAmountType AmountType { get; set; }
    /// Column formula: C1-C2, C5/C4*100.
    public string Formula { get; set; } = "";
    public bool ShowOppositeSign { get; set; }
    /// Moves the report's dates: -1Y, -3M, -1Y+1D ...
    public string ComparisonDateFormula { get; set; } = "";
    /// Moves the report's dates by accounting periods (months): -1P, +2P.
    public string ComparisonPeriodFormula { get; set; } = "";
    public FrColShow Show { get; set; }
    public FrRounding RoundingFactor { get; set; }
    public string Dim1Totaling { get; set; } = "";
    public string Dim2Totaling { get; set; } = "";
}

public class FrColDef
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<FrColLine> Lines { get; set; } = new();
}

/// 财务报表: name + row definition + column definition + default filters.
public class FinancialReport
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string RowDefinition { get; set; } = "";
    public string ColumnDefinition { get; set; } = "";
    /// 本月 / 上月 / 本季 / 本年 / 上年, or "2026-01-01..2026-12-31".
    public string DateFilter { get; set; } = "本月";
    public string DeptFilter { get; set; } = "";
    public string ProjectFilter { get; set; } = "";
}

public static class FrText
{
    public static string Text(this FrTotalingType t) => t switch
    {
        FrTotalingType.PostingAccounts => "过账科目", FrTotalingType.TotalAccounts => "合计科目",
        FrTotalingType.Formula => "公式", _ => "设为百分比基数"
    };
    public static string Text(this FrRowType t) => t switch { FrRowType.NetChange => "净变动", FrRowType.BalanceAtDate => "截至日余额", _ => "期初余额" };
    public static string Text(this FrAmountType t) => t switch { FrAmountType.Net => "净额", FrAmountType.Debit => "借方", _ => "贷方" };
    public static string Text(this FrRowShow t) => t switch
    {
        FrRowShow.Yes => "是", FrRowShow.No => "否", FrRowShow.IfAnyColumnNotZero => "任一列非零时",
        FrRowShow.WhenPositiveBalance => "为正时", _ => "为负时"
    };
    public static string Text(this FrColumnType t) => t switch
    {
        FrColumnType.Formula => "公式", FrColumnType.NetChange => "净变动", FrColumnType.BalanceAtDate => "截至日余额",
        FrColumnType.BeginningBalance => "期初余额", FrColumnType.YearToDate => "本年累计", FrColumnType.RestOfFiscalYear => "本年剩余",
        _ => "整个会计年度"
    };
    public static string Text(this FrLedgerType t) => t == FrLedgerType.Entries ? "总账分录" : "预算分录";
    public static string Text(this FrColShow t) => t switch { FrColShow.Always => "总是", FrColShow.Never => "从不", FrColShow.WhenPositive => "为正时", _ => "为负时" };
    public static string Text(this FrRounding t) => t switch { FrRounding.None => "无", FrRounding.One => "1", FrRounding.Thousand => "1000", _ => "1000000" };

    /// Reads an enum from its English name (any case, "-" / "_" / spaces ignored) or its Chinese text.
    public static T Parse<T>(string? s, T dflt, Func<T, string> text) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(s)) return dflt;
        var key = s.Replace("-", "").Replace("_", "").Replace(" ", "");
        foreach (var v in Enum.GetValues<T>())
            if (v.ToString().Equals(key, StringComparison.OrdinalIgnoreCase) || text(v) == s.Trim()) return v;
        if (typeof(T) == typeof(FrRounding) && s.Trim() is "1000000" or "1,000,000") return (T)(object)FrRounding.Million;
        throw new ArgumentException($"看不懂「{s}」（可用：{string.Join(" / ", Enum.GetValues<T>().Select(v => $"{v} {text(v)}"))}）");
    }
}

/// What the report runs on: the date filter, whether it ends on the closing date (C date), and the report's dimension filters.
public record FrFilters(DateTime From, DateTime To, bool ToClosingDate, string? Dept, string? Project);

/// A date range on the G/L. Closing entries sit on the C date, after the normal day: a closing entry dated D is inside
/// when D ≥ From and (D < To, or D = To and the range ends on C To).
public record FrRange(DateTime From, DateTime To, bool ToC)
{
    public static readonly FrRange Empty = new(DateTime.MaxValue, DateTime.MinValue, false);
    public bool IsEmpty => From > To;
    public bool Has(GlEntry e) => e.Closing
        ? e.Date >= From && (e.Date < To || (e.Date == To && ToC))
        : e.Date >= From && e.Date <= To;
    public bool Has(DateTime d) => d >= From && d <= To;
    public string Text => IsEmpty ? "（空区间）" : $"{(From == DateTime.MinValue ? "最早" : From.ToString("yyyy-MM-dd"))} ~ {(ToC ? "C" : "")}{To:yyyy-MM-dd}";
}

public class FrCell
{
    public decimal? Value { get; set; }
    public string? Error { get; set; }
    /// Blank because of the column's Show setting.
    public bool Hidden { get; set; }
}

public record FrDrillLine(GlEntry? Entry, BudgetEntry? Budget, decimal Amount);

public class FrError(string msg) : Exception(msg);

/// Calculates a financial report the way BC's AccSchedManagement does: each cell from its row line and column line.
public class FrCalc
{
    readonly GlBook _gl;
    public FinancialReport Report { get; }
    public FrRowDef Rows { get; }
    public FrColDef Cols { get; }
    public FrFilters Filters { get; }
    readonly Dictionary<(int, int), FrCell> _cells = new();
    readonly Dictionary<(int, int), decimal> _rowVals = new();
    readonly HashSet<(int, int, bool)> _busy = new();

    public FrCalc(GlBook gl, FinancialReport report, FrFilters f)
    {
        _gl = gl;
        Report = report;
        Filters = f;
        Rows = gl.M.FinRowDefs.FirstOrDefault(r => r.Name == report.RowDefinition) ?? throw new ArgumentException($"没有行定义：{report.RowDefinition}");
        Cols = gl.M.FinColDefs.FirstOrDefault(c => c.Name == report.ColumnDefinition) ?? throw new ArgumentException($"没有列定义：{report.ColumnDefinition}");
    }

    public static FrCalc For(GlBook gl, string report, FrFilters f) =>
        new(gl, gl.M.FinReports.FirstOrDefault(r => r.Name == report) ?? throw new ArgumentException($"没有财务报表：{report}"), f);

    // ---------- the cell ----------

    /// The displayed value: row and column opposite signs applied; a formula column works on the other columns' displayed values.
    public FrCell Cell(int r, int c)
    {
        if (_cells.TryGetValue((r, c), out var done)) return done;
        var cell = new FrCell();
        try { cell.Value = CellValue(r, c); }
        catch (FrError e) { cell.Error = e.Message; }
        var col = Cols.Lines[c];
        if (cell.Value is decimal v && col.Show switch
            {
                FrColShow.Never => true, FrColShow.WhenPositive => v <= 0, FrColShow.WhenNegative => v >= 0, _ => false
            }) cell.Hidden = true;
        return _cells[(r, c)] = cell;
    }

    decimal? CellValue(int r, int c)
    {
        var row = Rows.Lines[r]; var col = Cols.Lines[c];
        if (IsHeading(row)) return null;
        var colSign = col.ShowOppositeSign ? -1 : 1;
        if (col.ColumnType == FrColumnType.Formula)
        {
            if (!Enter(r, c, true)) throw new FrError("循环引用");
            try { return colSign * Eval(col.Formula, t => ColRefs(t).Count > 0, id => ColRefs(id).Select(j => Cell(r, j)).Sum(x => x.Error != null ? throw new FrError(x.Error) : x.Value ?? 0)); }
            finally { _busy.Remove((r, c, true)); }
        }
        return colSign * RowValue(r, c);
    }

    /// The row's value in a non-formula column, with the row's opposite sign (what formula rows add up).
    public decimal RowValue(int r, int c)
    {
        if (_rowVals.TryGetValue((r, c), out var v)) return v;
        var row = Rows.Lines[r];
        var sign = row.ShowOppositeSign ? -1 : 1;
        if (!Enter(r, c, false)) throw new FrError("循环引用");
        try
        {
            v = row.TotalingType switch
            {
                FrTotalingType.Formula or FrTotalingType.SetBaseForPercent => sign * RowFormula(r, c),
                _ => sign * Natural(r, c),
            };
        }
        finally { _busy.Remove((r, c, false)); }
        return _rowVals[(r, c)] = v;
    }

    bool Enter(int r, int c, bool colFormula) => _busy.Add((r, c, colFormula));

    public static bool IsHeading(FrRowLine row) => row.Totaling.Trim() == "";

    decimal RowFormula(int r, int c)
    {
        var row = Rows.Lines[r];
        var (expr, pct) = SplitPercent(row.Totaling);
        var v = Eval(expr, t => RowRefs(t).Count > 0, id => RowRefs(id).Sum(i => RowValue(i, c)));
        if (!pct || row.TotalingType == FrTotalingType.SetBaseForPercent) return v;
        var b = BaseRow(r) ?? throw new FrError("上面没有「设为百分比基数」行");
        var bv = RowValue(b, c);
        if (bv == 0) throw new FrError("除以零");
        return v / bv * 100;
    }

    public static (string Expr, bool Percent) SplitPercent(string s)
    {
        var t = s.Trim();
        return t.EndsWith('%') ? (t[..^1], true) : (t, false);
    }

    /// The nearest "设为百分比基数" line above the row.
    public int? BaseRow(int r)
    {
        for (var i = r - 1; i >= 0; i--) if (Rows.Lines[i].TotalingType == FrTotalingType.SetBaseForPercent) return i;
        return null;
    }

    // ---------- references in formulas ----------

    /// Row numbers in a formula: "R10", or a range "R10..R30" (row numbers compare as text, as in BC).
    public List<int> RowRefs(string id) => Refs(id, Rows.Lines.Select(l => l.RowNo).ToList());
    public List<int> ColRefs(string id) => Refs(id, Cols.Lines.Select(l => l.ColumnNo).ToList());

    static List<int> Refs(string id, List<string> nos)
    {
        var p = id.Split("..");
        var list = new List<int>();
        for (var i = 0; i < nos.Count; i++)
        {
            var no = nos[i];
            if (no == "") continue;
            if (p.Length == 2 ? string.Compare(no, p[0], StringComparison.OrdinalIgnoreCase) >= 0 && string.Compare(no, p[1], StringComparison.OrdinalIgnoreCase) <= 0
                              : no.Equals(id, StringComparison.OrdinalIgnoreCase)) list.Add(i);
        }
        return list;
    }

    /// + − × ÷ ^, parentheses, numbers and references. A word that names no row/column but reads as a number is a number.
    decimal Eval(string expr, Func<string, bool> isKnown, Func<string, decimal> refValue)
    {
        var toks = Tokens(expr);
        var pos = 0;
        decimal Expr()
        {
            var v = Term();
            while (pos < toks.Count && toks[pos] is "+" or "-")
            {
                var op = toks[pos++]; var t = Term();
                v = op == "+" ? v + t : v - t;
            }
            return v;
        }
        decimal Term()
        {
            var v = Power();
            while (pos < toks.Count && toks[pos] is "*" or "/")
            {
                var op = toks[pos++]; var t = Power();
                if (op == "*") v *= t;
                else { if (t == 0) throw new FrError("除以零"); v /= t; }
            }
            return v;
        }
        decimal Power()
        {
            var v = Unary();
            if (pos < toks.Count && toks[pos] == "^") { pos++; v = (decimal)Math.Pow((double)v, (double)Power()); }
            return v;
        }
        decimal Unary()
        {
            if (pos < toks.Count && toks[pos] == "-") { pos++; return -Unary(); }
            if (pos < toks.Count && toks[pos] == "+") { pos++; return Unary(); }
            if (pos >= toks.Count) throw new FrError($"公式不完整：{expr}");
            var t = toks[pos++];
            if (t == "(")
            {
                var v = Expr();
                if (pos >= toks.Count || toks[pos++] != ")") throw new FrError($"括号不配对：{expr}");
                return v;
            }
            if (t is ")" or "*" or "/" or "^") throw new FrError($"公式看不懂：{expr}");
            if (isKnown(t)) return refValue(t);
            if (decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return n;
            throw new FrError($"找不到行/列「{t}」");
        }
        if (toks.Count == 0) return 0;
        var result = Expr();
        if (pos != toks.Count) throw new FrError($"公式看不懂：{expr}");
        return result;
    }

    public static List<string> Tokens(string expr)
    {
        var list = new List<string>();
        var cur = "";
        foreach (var ch in expr)
        {
            if ("+-*/^()".Contains(ch)) { if (cur.Trim() != "") list.Add(cur.Trim()); cur = ""; list.Add(ch.ToString()); }
            else if (ch != ' ') cur += ch;
        }
        if (cur.Trim() != "") list.Add(cur.Trim());
        return list;
    }

    // ---------- account rows: the ledger behind the cell ----------

    /// The column's dates: the report's date filter moved by the comparison formulas, then shaped by the column type.
    public FrRange ColRange(FrColLine c)
    {
        var (from, to) = (Filters.From, Filters.To);
        if (c.ComparisonDateFormula.Trim() != "") { from = DateFormula(c.ComparisonDateFormula, from); to = DateFormula(c.ComparisonDateFormula, to); }
        if (c.ComparisonPeriodFormula.Trim() != "") (from, to) = PeriodFormula(c.ComparisonPeriodFormula, from, to);
        var c2 = Filters.ToClosingDate;
        return c.ColumnType switch
        {
            FrColumnType.BalanceAtDate => new(DateTime.MinValue, to, c2),
            FrColumnType.BeginningBalance => from == DateTime.MinValue ? FrRange.Empty : new(DateTime.MinValue, from.AddDays(-1), true),
            FrColumnType.YearToDate => new(new(to.Year, 1, 1), to, c2),
            FrColumnType.RestOfFiscalYear => to.Month == 12 && to.Day == 31 ? FrRange.Empty : new(to.AddDays(1), new(to.Year, 12, 31), c2),
            FrColumnType.EntireFiscalYear => new(new(to.Year, 1, 1), new(to.Year, 12, 31), c2),
            _ => new(from, to, c2),
        };
    }

    /// The row type narrows the column's dates: 截至日余额 from the beginning; 期初余额 up to (and including C of) the day before.
    public static FrRange RowRange(FrRowLine r, FrRange cr) => cr.IsEmpty ? cr : r.RowType switch
    {
        FrRowType.BalanceAtDate => cr with { From = DateTime.MinValue },
        FrRowType.BeginningBalance => cr.From == DateTime.MinValue ? FrRange.Empty : new(DateTime.MinValue, cr.From.AddDays(-1), true),
        _ => cr,
    };

    public FrRange CellRange(int r, int c) => RowRange(Rows.Lines[r], ColRange(Cols.Lines[c]));

    /// BC date formulas: -1Y, +3M, -2Q, -1W, 10D, combined (-1Y+1D). Months clamp to the month's last day, as BC's CalcDate does.
    /// C = the current period: CY / CQ / CM / CW = its last day, -CY / -CQ / -CM / -CW = its first day (weeks start on Monday);
    /// so -CY-1D = the last day of the previous fiscal year (fiscal years are calendar years here).
    public static DateTime DateFormula(string f, DateTime d)
    {
        var s = f.Replace(" ", "").ToUpperInvariant();
        var ms = Regex.Matches(s, @"([+-]?)(C|\d*)([DWMQY])");
        if (ms.Count == 0 || string.Concat(ms.Select(m => m.Value)) != s) throw new FrError($"日期公式看不懂：{f}（例：-1Y、-3M、-1Y+1D、-CY-1D）");
        foreach (Match m in ms)
        {
            var neg = m.Groups[1].Value == "-";
            var unit = m.Groups[3].Value;
            if (m.Groups[2].Value == "C")
            {
                var (start, months) = unit switch
                {
                    "D" => (d, 0),
                    "W" => (d.AddDays(-(((int)d.DayOfWeek + 6) % 7)), 0),
                    "M" => (new DateTime(d.Year, d.Month, 1), 1),
                    "Q" => (new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1), 3),
                    _ => (new DateTime(d.Year, 1, 1), 12),
                };
                d = neg || unit == "D" ? start : unit == "W" ? start.AddDays(6) : start.AddMonths(months).AddDays(-1);
                continue;
            }
            var n = (m.Groups[2].Value == "" ? 1 : int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) * (neg ? -1 : 1);
            d = unit switch
            {
                "D" => d.AddDays(n), "W" => d.AddDays(7 * n), "M" => d.AddMonths(n), "Q" => d.AddMonths(3 * n), _ => d.AddYears(n)
            };
        }
        return d;
    }

    /// -1P: accounting periods are calendar months. A filter of whole months moves by its own length × n (the previous
    /// period of the same length); otherwise both dates move n months.
    public static (DateTime, DateTime) PeriodFormula(string f, DateTime from, DateTime to)
    {
        var m = Regex.Match(f.Replace(" ", "").ToUpperInvariant(), @"^([+-]?\d*)P$");
        if (!m.Success) throw new FrError($"期间公式看不懂：{f}（例：-1P、+1P）");
        var n = m.Groups[1].Value is "" or "+" ? 1 : m.Groups[1].Value == "-" ? -1 : int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var whole = from.Day == 1 && to.AddDays(1).Day == 1;
        if (!whole) return (from.AddMonths(n), to.AddMonths(n));
        var len = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        var f2 = from.AddMonths(n * len);
        var t2 = new DateTime(to.Year, to.Month, 1).AddMonths(n * len + 1).AddDays(-1);
        return (f2, t2);
    }

    /// Posting accounts behind an account row, with how many times each counts (a Total Accounts row adds each total account's
    /// own totaling, so overlapping totals count twice, as in BC).
    public Dictionary<int, int> RowAccounts(FrRowLine row)
    {
        var d = new Dictionary<int, int>();
        var posting = _gl.M.Accounts.Where(a => _gl.InfoOf(a.Id).Type == AccType.Posting).ToList();
        if (row.TotalingType == FrTotalingType.PostingAccounts)
        {
            foreach (var a in posting.Where(a => AccFilter(a.Code, row.Totaling))) d[a.Id] = 1;
            return d;
        }
        foreach (var t in _gl.M.Accounts.Where(a => _gl.InfoOf(a.Id).Type is AccType.EndTotal or AccType.Total && AccFilter(a.Code, row.Totaling)))
            foreach (var a in posting.Where(a => GlBook.InTotaling(a.Code, _gl.InfoOf(t.Id).Totaling)))
                d[a.Id] = d.GetValueOrDefault(a.Id) + 1;
        return d;
    }

    /// The total accounts a Total Accounts row picks.
    public List<Account> TotalAccounts(FrRowLine row) =>
        _gl.M.Accounts.Where(a => _gl.InfoOf(a.Id).Type is AccType.EndTotal or AccType.Total && AccFilter(a.Code, row.Totaling)).OrderBy(a => a.Code, StringComparer.Ordinal).ToList();

    /// BC filter on account no.: "6001*|6051", "6401..6403", "6602". Codes compare as text.
    public static bool AccFilter(string code, string filter) => filter.Split('|').Select(p => p.Trim()).Where(p => p != "").Any(p =>
    {
        if (p.Contains(".."))
        {
            var r = p.Split("..");
            return (r[0] == "" || string.CompareOrdinal(code, r[0]) >= 0) && (r[1] == "" || string.CompareOrdinal(code, r[1]) <= 0);
        }
        if (p.EndsWith('*')) return code.StartsWith(p[..^1], StringComparison.Ordinal);
        return code == p;
    });

    /// "销售部|管理部"; "（空）" or "''" = without that dimension; blank = no filter.
    public static bool DimFilter(string? value, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        return filter.Split('|').Select(p => p.Trim()).Any(p => p is "（空）" or "''" ? value == null : value == p);
    }

    bool DimsMatch(FrRowLine row, FrColLine col, string? dept, string? project) =>
        DimFilter(dept, row.Dim1Totaling) && DimFilter(dept, col.Dim1Totaling) && DimFilter(dept, Filters.Dept) &&
        DimFilter(project, row.Dim2Totaling) && DimFilter(project, col.Dim2Totaling) && DimFilter(project, Filters.Project);

    bool AnyDeptFilter(FrRowLine row, FrColLine col) =>
        !string.IsNullOrWhiteSpace(row.Dim1Totaling) || !string.IsNullOrWhiteSpace(col.Dim1Totaling) || !string.IsNullOrWhiteSpace(Filters.Dept);

    /// Amount type: the row's own (debit / credit) wins over the column's; both net = net.
    public FrAmountType AmountType(int r, int c) => Rows.Lines[r].AmountType != FrAmountType.Net ? Rows.Lines[r].AmountType : Cols.Lines[c].AmountType;

    static decimal Pick(FrAmountType t, decimal debit, decimal credit) => t switch { FrAmountType.Debit => debit, FrAmountType.Credit => credit, _ => debit - credit };

    /// The prototype's budget keeps income positive (60xx); in G/L sign (debit +) that is a credit.
    decimal BudgetGl(BudgetEntry b) => (_gl.M.Acc(b.AccountId)?.Code.StartsWith("60") ?? false) ? -b.Amount : b.Amount;

    /// The budget has a company-wide line per account and month (no 部门) plus a 部门 breakdown of some of them.
    /// Without a 部门 filter the company-wide lines count; with one, the matching 部门 lines.
    bool BudgetDims(FrRowLine row, FrColLine col, BudgetEntry b) =>
        (AnyDeptFilter(row, col) ? b.Dept != null : b.Dept == null) && DimsMatch(row, col, b.Dept, null);

    /// The entries behind an account cell, each with its amount in the cell's sign (before row / column opposite sign).
    public List<FrDrillLine> Lines(int r, int c)
    {
        var row = Rows.Lines[r]; var col = Cols.Lines[c];
        var range = CellRange(r, c);
        var accs = RowAccounts(row);
        var at = AmountType(r, c);
        var list = new List<FrDrillLine>();
        if (range.IsEmpty || accs.Count == 0) return list;
        if (col.LedgerEntryType == FrLedgerType.BudgetEntries)
        {
            foreach (var b in _gl.Budget.Where(b => accs.ContainsKey(b.AccountId) && range.Has(b.Month) && BudgetDims(row, col, b)).OrderBy(b => b.Month).ThenBy(b => _gl.M.Acc(b.AccountId)?.Code))
            {
                var g = BudgetGl(b);
                for (var k = 0; k < accs[b.AccountId]; k++) list.Add(new(null, b, Pick(at, Math.Max(g, 0), Math.Max(-g, 0))));
            }
            return list;
        }
        foreach (var e in _gl.Entries.Where(e => accs.ContainsKey(e.AccountId) && range.Has(e) && DimsMatch(row, col, e.Dept, e.Project)))
            for (var k = 0; k < accs[e.AccountId]; k++) list.Add(new(e, null, Pick(at, e.Debit, e.Credit)));
        return list;
    }

    decimal Natural(int r, int c) => Lines(r, c).Sum(l => l.Amount);

    // ---------- rows to show ----------

    public IEnumerable<int> VisibleCols => Enumerable.Range(0, Cols.Lines.Count).Where(c => Cols.Lines[c].Show != FrColShow.Never);

    /// BC's Show: 否 never; 任一列非零时 / 为正时 / 为负时 look at the shown columns.
    public bool ShowRow(int r)
    {
        var row = Rows.Lines[r];
        if (row.Show == FrRowShow.No) return false;
        if (row.Show == FrRowShow.Yes || IsHeading(row)) return true;
        var vals = VisibleCols.Select(c => Cell(r, c).Value ?? 0).ToList();
        return row.Show switch
        {
            FrRowShow.IfAnyColumnNotZero => vals.Any(v => v != 0),
            FrRowShow.WhenPositiveBalance => vals.Any(v => v > 0),
            _ => vals.Any(v => v < 0),
        };
    }

    /// Rounding factor: 无 = the company's decimals; 1 = whole numbers; 1000 / 1000000 = thousands / millions with one decimal.
    public static string Format(decimal v, FrRounding rf) => rf switch
    {
        FrRounding.None => Money.Round(v).ToString("N" + Money.Decimals),
        FrRounding.One => Money.Round(v, 0).ToString("N0"),
        FrRounding.Thousand => Money.Round(v / 1000, 1).ToString("N1"),
        _ => Money.Round(v / 1000000, 1).ToString("N1"),
    };

    // ---------- drill-down ----------
}
