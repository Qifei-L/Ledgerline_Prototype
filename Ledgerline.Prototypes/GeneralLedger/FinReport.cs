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
public record FrRef(string Label, decimal? Value, int Row, int Col);

/// What lies behind one cell: the filters that made it, and its entries (or the cells a formula is built from).
public class FrDrill
{
    public string Kind { get; set; } = "none"; // entries | budget | formula | none
    public List<(string Label, string Value)> Filters { get; } = new();
    public List<FrDrillLine> Lines { get; } = new();
    public List<FrRef> Refs { get; } = new();
    public string? Formula { get; set; }
    public FrCell Cell { get; set; } = new();
}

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

    /// Words of a formula that name rows (or columns).
    public List<string> Words(string expr) => Tokens(SplitPercent(expr).Expr).Where(t => !"+-*/^()".Contains(t)).Distinct().ToList();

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

    /// Exactly what makes up the cell: the filters applied, and the entries (G/L or budget) whose amounts add up to it;
    /// a formula cell lists the cells it is built from instead.
    public FrDrill Drill(int r, int c)
    {
        var row = Rows.Lines[r]; var col = Cols.Lines[c];
        var d = new FrDrill { Cell = Cell(r, c) };
        d.Filters.Add(("行", $"{row.RowNo} {row.Description}".Trim()));
        d.Filters.Add(("列", $"{col.ColumnNo} {col.Header}".Trim()));
        if (IsHeading(row)) return d;
        if (col.ColumnType == FrColumnType.Formula)
        {
            d.Kind = "formula";
            d.Formula = $"列公式 {col.Formula}" + (col.ShowOppositeSign ? "，列显示相反符号" : "");
            foreach (var w in Words(col.Formula)) foreach (var j in ColRefs(w))
                d.Refs.Add(new($"{Cols.Lines[j].ColumnNo} {Cols.Lines[j].Header}", Cell(r, j).Value, r, j));
            return d;
        }
        if (row.TotalingType is FrTotalingType.Formula or FrTotalingType.SetBaseForPercent)
        {
            d.Kind = "formula";
            var (expr, pct) = SplitPercent(row.Totaling);
            d.Formula = $"行公式 {row.Totaling}" + (pct && row.TotalingType == FrTotalingType.Formula && BaseRow(r) is int b
                ? $"（末尾 % = 除以百分比基数行 {Rows.Lines[b].RowNo}「{Rows.Lines[b].Description}」再 × 100）" : "")
                + (row.ShowOppositeSign ? "，行显示相反符号" : "") + (col.ShowOppositeSign ? "，列显示相反符号" : "");
            foreach (var w in Words(expr)) foreach (var i in RowRefs(w))
                d.Refs.Add(new($"{Rows.Lines[i].RowNo} {Rows.Lines[i].Description}", SafeRowValue(i, c), i, c));
            if (pct && row.TotalingType == FrTotalingType.Formula && BaseRow(r) is int br)
                foreach (var w in Words(Rows.Lines[br].Totaling)) foreach (var i in RowRefs(w))
                    d.Refs.Add(new($"基数：{Rows.Lines[i].RowNo} {Rows.Lines[i].Description}", SafeRowValue(i, c), i, c));
            return d;
        }
        var budget = col.LedgerEntryType == FrLedgerType.BudgetEntries;
        d.Kind = budget ? "budget" : "entries";
        var range = CellRange(r, c);
        d.Filters.Add(("分类账", col.LedgerEntryType.Text()));
        if (row.TotalingType == FrTotalingType.TotalAccounts)
            d.Filters.Add(("合计科目", $"{row.Totaling} → {string.Join("、", TotalAccounts(row).Select(a => $"{a.Code}（{_gl.InfoOf(a.Id).Totaling} 的过账科目）"))}"));
        else d.Filters.Add(("科目", row.Totaling));
        d.Filters.Add(("日期", range.Text + DateNote(r, c)));
        d.Filters.Add(("金额类型", AmountType(r, c).Text() + (row.AmountType != FrAmountType.Net ? "（行）" : col.AmountType != FrAmountType.Net ? "（列）" : "")));
        foreach (var (label, f) in new[] { ("部门（行）", row.Dim1Totaling), ("部门（列）", col.Dim1Totaling), ("部门（报表）", Filters.Dept ?? ""),
                                           ("项目（行）", row.Dim2Totaling), ("项目（列）", col.Dim2Totaling), ("项目（报表）", Filters.Project ?? "") })
            if (!string.IsNullOrWhiteSpace(f)) d.Filters.Add((label, f));
        if (budget) d.Filters.Add(("预算部门", AnyDeptFilter(row, col) ? "按部门分的预算行" : "全公司预算行（不含部门细分）"));
        if (row.ShowOppositeSign || col.ShowOppositeSign)
            d.Filters.Add(("符号", string.Join("，", new[] { row.ShowOppositeSign ? "行显示相反符号" : null, col.ShowOppositeSign ? "列显示相反符号" : null }.Where(x => x != null))));
        var sign = (row.ShowOppositeSign ? -1 : 1) * (col.ShowOppositeSign ? -1 : 1);
        d.Lines.AddRange(Lines(r, c).Select(l => l with { Amount = sign * l.Amount }));
        if (!budget) d.Filters.Insert(d.Filters.FindIndex(f => f.Label == "日期") + 1, ("结转分录", ClosingNote(range, d.Lines)));
        return d;
    }

    decimal? SafeRowValue(int i, int c)
    {
        if (IsHeading(Rows.Lines[i])) return null;
        try { return RowValue(i, c) * (Cols.Lines[c].ShowOppositeSign ? -1 : 1); } catch (FrError) { return null; }
    }

    string DateNote(int r, int c)
    {
        var row = Rows.Lines[r]; var col = Cols.Lines[c];
        var parts = new List<string> { $"列类型 {col.ColumnType.Text()}" };
        if (col.ComparisonDateFormula.Trim() != "") parts.Add($"比较日期公式 {col.ComparisonDateFormula}");
        if (col.ComparisonPeriodFormula.Trim() != "") parts.Add($"比较期间公式 {col.ComparisonPeriodFormula}");
        if (row.RowType != FrRowType.NetChange) parts.Add($"行类型 {row.RowType.Text()}");
        return $"（{string.Join("，", parts)}）";
    }

    /// Which closing entries (C dates) the cell holds, and whether the one on the end date was left out.
    string ClosingNote(FrRange r, List<FrDrillLine> lines)
    {
        if (r.IsEmpty) return "—";
        var inside = lines.Where(l => l.Entry!.Closing).Select(l => l.Entry!.Date).Distinct().Order().ToList();
        var text = inside.Count == 0 ? "不含结转分录" : "含 " + string.Join("、", inside.Select(x => $"C{x:yyyy-MM-dd}"));
        if (!r.ToC && _gl.Entries.Any(e => e.Closing && e.Date == r.To)) text += $"；不含 C{r.To:yyyy-MM-dd}（日期筛选没写到 C 日期）";
        return text;
    }
}

/// Starter data and API operations.
public static class FinReports
{
    static FrRowLine Acc(string no, string desc, string filter, bool opp = false, int indent = 0, FrTotalingType type = FrTotalingType.PostingAccounts) =>
        new() { RowNo = no, Description = desc, TotalingType = type, Totaling = filter, ShowOppositeSign = opp, Indentation = indent };
    static FrRowLine F(string no, string desc, string formula, bool bold = true) =>
        new() { RowNo = no, Description = desc, TotalingType = FrTotalingType.Formula, Totaling = formula, Bold = bold };

    /// Starter data written at company setup (and added to a saved book that has none): one 利润表 in the Chinese format;
    /// then the IFRS statement of financial position, added by name to any CN-chart book that lacks it.
    public static void Seed(GlBook gl)
    {
        SeedIncomeStatement(gl);
        EnsureIfrs(gl);
    }

    static void SeedIncomeStatement(GlBook gl)
    {
        var m = gl.M;
        if (m.FinReports.Count > 0) return;
        m.FinRowDefs.Add(new FrRowDef
        {
            Name = "利润表", Description = "利润表（中国格式，按科目编码前缀取数）",
            Lines =
            [
                Acc("R10", "一、营业收入", "6001*|6051", opp: true),
                Acc("R20", "减：营业成本", "6401*|6402*", indent: 1),
                Acc("R30", "税金及附加", "6403*", indent: 1),
                Acc("R40", "销售费用", "6601*", indent: 1),
                Acc("R50", "管理费用", "6602*", indent: 1),
                new() { RowNo = "R55", Description = "其中：分摊给销售部的管理费用", TotalingType = FrTotalingType.PostingAccounts, Totaling = "6602*",
                        Dim1Totaling = "销售部", Italic = true, Indentation = 2, Show = FrRowShow.IfAnyColumnNotZero },
                Acc("R60", "财务费用", "6603*", indent: 1),
                new() { RowNo = "R65", Description = "其中：汇兑损益", TotalingType = FrTotalingType.PostingAccounts, Totaling = "660302|660303",
                        Italic = true, Indentation = 2, Show = FrRowShow.IfAnyColumnNotZero },
                F("R70", "二、营业利润", "R10-R20-R30-R40-R50-R60"),
                Acc("R80", "加：营业外收入", "6301*", opp: true, indent: 1),
                Acc("R90", "减：营业外支出", "6711*", indent: 1),
                F("R100", "三、利润总额", "R70+R80-R90"),
                Acc("R110", "减：所得税费用", "6801*", indent: 1),
                new() { RowNo = "R120", Description = "四、净利润", TotalingType = FrTotalingType.Formula, Totaling = "R100-R110", Bold = true, DoubleUnderline = true },
                new() { RowNo = "R130", Description = "百分比基数：营业收入", TotalingType = FrTotalingType.SetBaseForPercent, Totaling = "R10", Show = FrRowShow.No },
                new() { RowNo = "R140", Description = "毛利率 %", TotalingType = FrTotalingType.Formula, Totaling = "R10-R20%", Italic = true },
                new() { RowNo = "R150", Description = "核对：科目表 6999 损益合计（合计科目，取反）", TotalingType = FrTotalingType.TotalAccounts, Totaling = "6999",
                        ShowOppositeSign = true, Italic = true },
            ]
        });
        m.FinColDefs.Add(new FrColDef
        {
            Name = "本期-累计-预算", Description = "本期、本年累计、上年同期、本期预算和差异",
            Lines =
            [
                new() { ColumnNo = "C1", Header = "本期", ColumnType = FrColumnType.NetChange },
                new() { ColumnNo = "C2", Header = "本年累计", ColumnType = FrColumnType.YearToDate },
                new() { ColumnNo = "C3", Header = "上年同期", ColumnType = FrColumnType.NetChange, ComparisonDateFormula = "-1Y" },
                new() { ColumnNo = "C4", Header = "本期预算", ColumnType = FrColumnType.NetChange, LedgerEntryType = FrLedgerType.BudgetEntries },
                new() { ColumnNo = "C5", Header = "预算差异", ColumnType = FrColumnType.Formula, Formula = "C1-C4" },
                new() { ColumnNo = "C6", Header = "差异 %", ColumnType = FrColumnType.Formula, Formula = "C5/C4*100" },
            ]
        });
        m.FinReports.Add(new FinancialReport
        {
            Name = "利润表", Description = "利润表：本期 | 本年累计 | 上年同期 | 预算 | 差异", RowDefinition = "利润表", ColumnDefinition = "本期-累计-预算", DateFilter = "本月"
        });
    }

    public const string IfrsBalanceSheet = "IFRS 财务状况表";
    public const string IfrsColumns = "IFRS 期末对比";

    static FrRowLine H(string no, string desc, int indent, bool bold = true) => new() { RowNo = no, Description = desc, Indentation = indent, Bold = bold };
    /// A balance sheet line: balance at the date, shown only when a column has an amount.
    static FrRowLine B(string no, string desc, string filter, bool opp, int indent = 2) => new()
    {
        RowNo = no, Description = desc, TotalingType = FrTotalingType.PostingAccounts, Totaling = filter, RowType = FrRowType.BalanceAtDate,
        ShowOppositeSign = opp, Indentation = indent, Show = FrRowShow.IfAnyColumnNotZero
    };
    static FrRowLine T(string no, string desc, string formula, int indent, bool bold = true, bool single = false, bool dbl = false) => new()
    {
        RowNo = no, Description = desc, TotalingType = FrTotalingType.Formula, Totaling = formula, RowType = FrRowType.BalanceAtDate,
        Indentation = indent, Bold = bold, Underline = single, DoubleUnderline = dbl
    };

    /// IFRS (IAS 1) statement of financial position mapped onto the CN demo chart: current / non-current split, every
    /// posting account of 1000..1999, 2000..2999, 4000..4999 in exactly one line (ranges, codes compare as text) plus the
    /// P&L accounts' balance (profit of the year not yet closed into 4104) so it balances before the year-end close.
    /// Filters use only codes, "a..b" and "|" so the G/L entries list (AccountMatches) reads them too.
    /// Added by name if missing; existing definitions are not touched. CN chart only (the other countries' charts differ).
    public static void EnsureIfrs(GlBook gl)
    {
        var m = gl.M;
        if (m.Company.Country != "CN") return;
        if (m.FinRowDefs.All(x => x.Name != IfrsBalanceSheet))
            m.FinRowDefs.Add(new FrRowDef
            {
                Name = IfrsBalanceSheet, Description = "IFRS (IAS 1) 财务状况表，按演示科目表映射",
                Lines =
                [
                    H("A00", "资产", 0),
                    H("A10", "非流动资产", 1),
                    B("A11", "不动产、厂场和设备", "1600..1699", false),
                    B("A12", "无形资产", "1700..1799", false),
                    B("A13", "递延所得税资产", "1811..181199", false),
                    B("A14", "其他非流动资产", "1500..1599|1800..181099|1812..1899", false),
                    T("A19", "非流动资产合计", "A11..A14", 1, single: true),
                    H("A20", "流动资产", 1),
                    B("A21", "存货", "1300..1499", false),
                    B("A22", "贸易及其他应收款", "1100..1299", false),
                    B("A23", "其他应收税项（增值税净额）", "222101..222103", false),
                    B("A24", "其他流动资产", "1900..1999", false),
                    B("A25", "现金及现金等价物", "1001..1099", false),
                    T("A29", "流动资产合计", "A21..A25", 1, single: true),
                    T("A90", "资产总计", "A19+A29", 0, dbl: true),
                    H("L00", "权益和负债", 0),
                    H("L10", "权益", 1),
                    B("L11", "股本（实收资本）", "4001..400199", true),
                    B("L12", "其他储备（资本公积、盈余公积等）", "4002..410299|4200..4999", true),
                    B("L13", "未分配利润（已结转）", "4103..419999", true, 3),
                    B("L14", "本年利润（未结转）", "6000..6999", true, 3),
                    T("L15", "留存收益", "L13+L14", 2, bold: false),
                    T("L19", "权益合计", "L11+L12+L15", 1, single: true),
                    H("L30", "非流动负债", 1),
                    B("L31", "借款（非流动）", "2500..2599", true),
                    B("L32", "递延所得税负债", "2901..290199", true),
                    B("L33", "其他非流动负债", "2400..2499|2600..2900|2902..2999", true),
                    T("L39", "非流动负债合计", "L31..L33", 1, single: true),
                    H("L40", "流动负债", 1),
                    B("L41", "借款（流动）", "2001..2099", true),
                    B("L42", "贸易及其他应付款", "2100..2220|2222..2299", true),
                    B("L43", "当期税项负债（应交税费）", "2221|222104..222199", true),
                    B("L44", "其他流动负债", "2300..2399", true),
                    T("L49", "流动负债合计", "L41..L44", 1, single: true),
                    T("L50", "负债合计", "L39+L49", 1),
                    T("L90", "权益和负债总计", "L19+L50", 0, dbl: true),
                    new() { RowNo = "L99", Description = "核对：资产总计 − 权益和负债总计（应为 0）", TotalingType = FrTotalingType.Formula, Totaling = "A90-L90",
                            RowType = FrRowType.BalanceAtDate, Italic = true },
                ]
            });
        if (m.FinColDefs.All(x => x.Name != IfrsColumns))
            m.FinColDefs.Add(new FrColDef
            {
                Name = IfrsColumns, Description = "本期末与上年末余额（IAS 1 比较信息）",
                Lines =
                [
                    new() { ColumnNo = "A", Header = "本期末", ColumnType = FrColumnType.BalanceAtDate },
                    new() { ColumnNo = "B", Header = "上年末", ColumnType = FrColumnType.BalanceAtDate, ComparisonDateFormula = "-CY-1D" },
                ]
            });
        if (m.FinReports.All(x => x.Name != IfrsBalanceSheet))
            m.FinReports.Add(new FinancialReport
            {
                Name = IfrsBalanceSheet, Description = "IFRS 财务状况表：本期末 | 上年末", RowDefinition = IfrsBalanceSheet, ColumnDefinition = IfrsColumns, DateFilter = "本月"
            });
    }

    /// "本月" ... or "2026-01-01..2026-12-31" → dates (today = the day the report runs).
    public static (DateTime From, DateTime To) DateFilter(string f, DateTime today)
    {
        var month = new DateTime(today.Year, today.Month, 1);
        var quarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        switch (f.Trim())
        {
            case "本月" or "": return (month, month.AddMonths(1).AddDays(-1));
            case "上月": return (month.AddMonths(-1), month.AddDays(-1));
            case "本季": return (quarter, quarter.AddMonths(3).AddDays(-1));
            case "本年": return (new(today.Year, 1, 1), new(today.Year, 12, 31));
            case "上年": return (new(today.Year - 1, 1, 1), new(today.Year - 1, 12, 31));
        }
        var p = f.Split("..");
        if (p.Length == 2 && DateTime.TryParse(p[0], CultureInfo.InvariantCulture, out var a) && DateTime.TryParse(p[1], CultureInfo.InvariantCulture, out var b)) return (a, b);
        throw new ArgumentException($"日期筛选看不懂：{f}（本月 / 上月 / 本季 / 本年 / 上年 / 2026-01-01..2026-12-31）");
    }

    // ---------- API operations ----------

    public static FrRowDef PutRowDef(BcMaster m, string name, string? description, List<FrRowLine> lines)
    {
        var d = m.FinRowDefs.FirstOrDefault(x => x.Name == name);
        var isNew = d == null;
        if (d == null) m.FinRowDefs.Add(d = new FrRowDef { Name = name });
        if (description != null) d.Description = description;
        d.Lines = lines;
        m.Log("行定义", name, "行", isNew ? null : "（旧）", $"{lines.Count} 行", isNew ? "新增" : "修改");
        return d;
    }

    public static FrColDef PutColDef(BcMaster m, string name, string? description, List<FrColLine> lines)
    {
        var d = m.FinColDefs.FirstOrDefault(x => x.Name == name);
        var isNew = d == null;
        if (d == null) m.FinColDefs.Add(d = new FrColDef { Name = name });
        if (description != null) d.Description = description;
        d.Lines = lines;
        m.Log("列定义", name, "列", isNew ? null : "（旧）", $"{lines.Count} 列", isNew ? "新增" : "修改");
        return d;
    }

    public static FinancialReport PutReport(BcMaster m, string name, string? description, string rowDef, string colDef, string? dateFilter, string? dept, string? project)
    {
        if (m.FinRowDefs.All(x => x.Name != rowDef)) throw new ArgumentException($"没有行定义：{rowDef}");
        if (m.FinColDefs.All(x => x.Name != colDef)) throw new ArgumentException($"没有列定义：{colDef}");
        if (dateFilter != null) DateFilter(dateFilter, DateTime.Today);
        var r = m.FinReports.FirstOrDefault(x => x.Name == name);
        if (r == null) { m.FinReports.Add(r = new FinancialReport { Name = name }); m.Log("财务报表", name, "名称", null, name, "新增"); }
        if (description != null) r.Description = description;
        m.Log("财务报表", name, "行定义", r.RowDefinition == "" ? null : r.RowDefinition, rowDef); r.RowDefinition = rowDef;
        m.Log("财务报表", name, "列定义", r.ColumnDefinition == "" ? null : r.ColumnDefinition, colDef); r.ColumnDefinition = colDef;
        if (dateFilter != null) { m.Log("财务报表", name, "日期筛选", r.DateFilter, dateFilter); r.DateFilter = dateFilter; }
        if (dept != null) { m.Log("财务报表", name, "部门筛选", r.DeptFilter, dept); r.DeptFilter = dept; }
        if (project != null) { m.Log("财务报表", name, "项目筛选", r.ProjectFilter, project); r.ProjectFilter = project; }
        return r;
    }

    /// BC "Copy Financial Report": a new report with the same definitions and filters; optionally its own copies of the
    /// row and column definitions (named after the new report) so they can be changed without touching the original.
    public static FinancialReport CopyReport(BcMaster m, string from, string to, bool copyDefinitions)
    {
        var src = m.FinReports.FirstOrDefault(x => x.Name == from) ?? throw new ArgumentException($"没有财务报表：{from}");
        if (string.IsNullOrWhiteSpace(to)) throw new ArgumentException("新报表名称不能为空");
        if (m.FinReports.Any(x => x.Name == to)) throw new ArgumentException($"已经有财务报表：{to}");
        var (rowDef, colDef) = (src.RowDefinition, src.ColumnDefinition);
        if (copyDefinitions)
        {
            rowDef = CopyRowDef(m, src.RowDefinition, to).Name;
            colDef = CopyColDef(m, src.ColumnDefinition, to).Name;
        }
        var r = new FinancialReport
        {
            Name = to, Description = src.Description, RowDefinition = rowDef, ColumnDefinition = colDef,
            DateFilter = src.DateFilter, DeptFilter = src.DeptFilter, ProjectFilter = src.ProjectFilter
        };
        m.FinReports.Add(r);
        m.Log("财务报表", to, "复制自", null, from, "新增");
        return r;
    }

    public static FrRowDef CopyRowDef(BcMaster m, string from, string to)
    {
        var src = m.FinRowDefs.FirstOrDefault(x => x.Name == from) ?? throw new ArgumentException($"没有行定义：{from}");
        if (m.FinRowDefs.Any(x => x.Name == to)) throw new ArgumentException($"已经有行定义：{to}");
        var d = new FrRowDef { Name = to, Description = src.Description, Lines = src.Lines.Select(l => (FrRowLine)Clone(l)).ToList() };
        m.FinRowDefs.Add(d);
        m.Log("行定义", to, "复制自", null, from, "新增");
        return d;
    }

    public static FrColDef CopyColDef(BcMaster m, string from, string to)
    {
        var src = m.FinColDefs.FirstOrDefault(x => x.Name == from) ?? throw new ArgumentException($"没有列定义：{from}");
        if (m.FinColDefs.Any(x => x.Name == to)) throw new ArgumentException($"已经有列定义：{to}");
        var d = new FrColDef { Name = to, Description = src.Description, Lines = src.Lines.Select(l => (FrColLine)Clone(l)).ToList() };
        m.FinColDefs.Add(d);
        m.Log("列定义", to, "复制自", null, from, "新增");
        return d;
    }

    static object Clone(object o) => typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(o, null)!;
}
