using System.Globalization;
using System.Text.RegularExpressions;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Reporting;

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
    /// Department / project totaling: "Sales|Administration"; "(blank)" = entries without that dimension.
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

/// Financial report: name + row definition + column definition + default filters.
public class FinancialReport
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string RowDefinition { get; set; } = "";
    public string ColumnDefinition { get; set; } = "";
    /// This month / Last month / This quarter / This year / Last year, or "2026-01-01..2026-12-31".
    public string DateFilter { get; set; } = L.T("This month");
    public string DeptFilter { get; set; } = "";
    public string ProjectFilter { get; set; } = "";
}

public static class FrText
{
    public static string Text(this FrTotalingType t) => t switch
    {
        FrTotalingType.PostingAccounts => L.T("Posting account"), FrTotalingType.TotalAccounts => L.T("Total account"),
        FrTotalingType.Formula => L.T("Formula"), _ => L.T("Set as percentage base")
    };
    public static string Text(this FrRowType t) => t switch { FrRowType.NetChange => L.T("Net change"), FrRowType.BalanceAtDate => L.T("Balance at date"), _ => L.T("Beginning balance") };
    public static string Text(this FrAmountType t) => t switch { FrAmountType.Net => L.T("Net amount"), FrAmountType.Debit => L.T("Debit"), _ => L.T("Credit") };
    public static string Text(this FrRowShow t) => t switch
    {
        FrRowShow.Yes => L.T("Yes"), FrRowShow.No => L.T("No"), FrRowShow.IfAnyColumnNotZero => L.T("When any column is non-zero"),
        FrRowShow.WhenPositiveBalance => L.T("When positive"), _ => L.T("When negative")
    };
    public static string Text(this FrColumnType t) => t switch
    {
        FrColumnType.Formula => L.T("Formula"), FrColumnType.NetChange => L.T("Net change"), FrColumnType.BalanceAtDate => L.T("Balance at date"),
        FrColumnType.BeginningBalance => L.T("Beginning balance"), FrColumnType.YearToDate => L.T("Year to date"), FrColumnType.RestOfFiscalYear => L.T("Rest of year"),
        _ => L.T("Whole fiscal year")
    };
    public static string Text(this FrLedgerType t) => t == FrLedgerType.Entries ? L.T("G/L entries") : L.T("Budget entries");
    public static string Text(this FrColShow t) => t switch { FrColShow.Always => L.T("Show always"), FrColShow.Never => L.T("Never"), FrColShow.WhenPositive => L.T("When positive"), _ => L.T("When negative") };
    public static string Text(this FrRounding t) => t switch { FrRounding.None => L.T("None"), FrRounding.One => "1", FrRounding.Thousand => "1000", _ => "1000000" };

    /// Reads an enum from its English name (any case, "-" / "_" / spaces ignored) or its Chinese text.
    public static T Parse<T>(string? s, T dflt, Func<T, string> text) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(s)) return dflt;
        var key = s.Replace("-", "").Replace("_", "").Replace(" ", "");
        foreach (var v in Enum.GetValues<T>())
            if (v.ToString().Equals(key, StringComparison.OrdinalIgnoreCase) || text(v) == s.Trim()) return v;
        if (typeof(T) == typeof(FrRounding) && s.Trim() is "1000000" or "1,000,000") return (T)(object)FrRounding.Million;
        throw new ArgumentException(L.T("Cannot understand \"{0}\" (available: {1})", s, string.Join(" / ", Enum.GetValues<T>().Select(v => $"{v} {text(v)}"))));
    }
}

/// What the report runs on: the date filter, whether it ends on the closing date (C date), and the report's dimension filters.
/// Currency: a parallel currency of the book to report in - the G/L lines' amounts in it instead of LCY; null (or
/// the company's own currency) = LCY.
public record FrFilters(DateTime From, DateTime To, bool ToClosingDate, string? Dept, string? Project, string? Currency = null);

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
    public string Text => IsEmpty ? L.T("(empty range)") : $"{(From == DateTime.MinValue ? L.T("Earliest") : From.ToString("yyyy-MM-dd"))} ~ {(ToC ? "C" : "")}{To:yyyy-MM-dd}";
}

public class FrCell
{
    public decimal? Value { get; set; }
    public string? Error { get; set; }
    /// Blank because of the column's Show setting.
    public bool Hidden { get; set; }
}

public record FrDrillLine(GlEntry? Entry, BudgetEntry? Budget, decimal Amount);
public record FrRef(string Label, decimal? Value, int Row, int Col, string? Error = null);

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

    /// The parallel currency's slot when the report runs in one (Filters.Currency); null = LCY.
    readonly int? _slot;
    /// Amount decimals of the currency the report is in.
    public int Decimals { get; }

    public FrCalc(GlBook gl, FinancialReport report, FrFilters f)
    {
        _gl = gl;
        Report = report;
        Filters = f;
        var par = f.Currency is { } cur && cur != "" && cur != gl.Company.Currency
            ? gl.M.ParallelCurrencies.FirstOrDefault(p => p.Currency == cur) ?? throw new ArgumentException(L.T("No parallel currency: {0}", cur))
            : null;
        _slot = par?.Slot;
        Decimals = par?.Decimals ?? gl.M.Company.AmountDecimals;
        Rows = gl.M.FinRowDefs.FirstOrDefault(r => r.Name == report.RowDefinition) ?? throw new ArgumentException(L.T("No row definition: {0}", report.RowDefinition));
        Cols = gl.M.FinColDefs.FirstOrDefault(c => c.Name == report.ColumnDefinition) ?? throw new ArgumentException(L.T("No column definition: {0}", report.ColumnDefinition));
    }

    public static FrCalc For(GlBook gl, string report, FrFilters f) =>
        new(gl, gl.M.FinReports.FirstOrDefault(r => r.Name == report) ?? throw new ArgumentException(L.T("No financial report: {0}", report)), f);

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
            if (!Enter(r, c, true)) throw new FrError(L.T("Circular reference"));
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
        if (!Enter(r, c, false)) throw new FrError(L.T("Circular reference"));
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
        var b = BaseRow(r) ?? throw new FrError(L.T("There is no \"Set as percentage base\" row above"));
        var bv = RowValue(b, c);
        if (bv == 0) throw new FrError(L.T("Division by zero"));
        return v / bv * 100;
    }

    public static (string Expr, bool Percent) SplitPercent(string s)
    {
        var t = s.Trim();
        return t.EndsWith('%') ? (t[..^1], true) : (t, false);
    }

    /// The nearest "Set as percentage base" line above the row.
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
                else { if (t == 0) throw new FrError(L.T("Division by zero")); v /= t; }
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
            if (pos >= toks.Count) throw new FrError(L.T("Incomplete formula: {0}", expr));
            var t = toks[pos++];
            if (t == "(")
            {
                var v = Expr();
                if (pos >= toks.Count || toks[pos++] != ")") throw new FrError(L.T("Unbalanced parentheses: {0}", expr));
                return v;
            }
            if (t is ")" or "*" or "/" or "^") throw new FrError(L.T("Cannot understand the formula: {0}", expr));
            if (isKnown(t)) return refValue(t);
            if (decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return n;
            throw new FrError(L.T("Row/column \"{0}\" not found", t));
        }
        if (toks.Count == 0) return 0;
        var result = Expr();
        if (pos != toks.Count) throw new FrError(L.T("Cannot understand the formula: {0}", expr));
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

    /// The row type narrows the column's dates: balance at date from the beginning; opening balance up to (and including C of) the day before.
    public static FrRange RowRange(FrRowLine r, FrRange cr) => cr.IsEmpty ? cr : r.RowType switch
    {
        FrRowType.BalanceAtDate => cr with { From = DateTime.MinValue },
        FrRowType.BeginningBalance => cr.From == DateTime.MinValue ? FrRange.Empty : new(DateTime.MinValue, cr.From.AddDays(-1), true),
        _ => cr,
    };

    public FrRange CellRange(int r, int c) => RowRange(Rows.Lines[r], ColRange(Cols.Lines[c]));

    /// BC date formulas: -1Y, +3M, -2Q, -1W, 10D, combined (-1Y+1D). Months clamp to the month's last day, as BC's CalcDate does.
    public static DateTime DateFormula(string f, DateTime d)
    {
        var s = f.Replace(" ", "").ToUpperInvariant();
        var ms = Regex.Matches(s, @"([+-]?\d*)([DWMQY])");
        if (ms.Count == 0 || string.Concat(ms.Select(m => m.Value)) != s) throw new FrError(L.T("Cannot understand the date formula: {0} (examples: -1Y, -3M, -1Y+1D)", f));
        foreach (Match m in ms)
        {
            var n = m.Groups[1].Value is "" or "+" ? 1 : m.Groups[1].Value == "-" ? -1 : int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            d = m.Groups[2].Value switch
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
        if (!m.Success) throw new FrError(L.T("Cannot understand the period formula: {0} (examples: -1P, +1P)", f));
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

    /// "Sales|Administration"; "(blank)" or "''" = without that dimension; blank = no filter.
    public static bool DimFilter(string? value, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        return filter.Split('|').Select(p => p.Trim()).Any(p => L.Norm(p) is "(empty)" or "''" ? value == null : value == p);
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

    /// The budget has a company-wide line per account and month (no department) plus a department breakdown of some of them.
    /// Without a department filter the company-wide lines count; with one, the matching department lines.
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
            if (_slot != null) throw new FrError(L.T("Budgets only have local-currency amounts; this column cannot be calculated when the report is run in a parallel currency"));
            foreach (var b in _gl.Budget.Where(b => accs.ContainsKey(b.AccountId) && range.Has(b.Month) && BudgetDims(row, col, b)).OrderBy(b => b.Month).ThenBy(b => _gl.M.Acc(b.AccountId)?.Code))
            {
                var g = BudgetGl(b);
                for (var k = 0; k < accs[b.AccountId]; k++) list.Add(new(null, b, Pick(at, Math.Max(g, 0), Math.Max(-g, 0))));
            }
            return list;
        }
        foreach (var e in accs.Keys.SelectMany(a => _gl.Entries.OfAccount(a)).OrderBy(e => e.No).Where(e => range.Has(e) && DimsMatch(row, col, e.Dept, e.Project)))
        {
            // In a parallel currency: the line's amount in it (signed, debit positive), split back into debit / credit.
            var (dr, cr) = _slot is int s ? (Math.Max(e.Par(s), 0), Math.Max(-e.Par(s), 0)) : (e.Debit, e.Credit);
            for (var k = 0; k < accs[e.AccountId]; k++) list.Add(new(e, null, Pick(at, dr, cr)));
        }
        return list;
    }

    decimal Natural(int r, int c) => Lines(r, c).Sum(l => l.Amount);

    // ---------- rows to show ----------

    public IEnumerable<int> VisibleCols => Enumerable.Range(0, Cols.Lines.Count).Where(c => Cols.Lines[c].Show != FrColShow.Never);

    /// BC's Show: No never; If Any Column Not Zero / If Positive / If Negative look at the shown columns.
    public bool ShowRow(int r)
    {
        var row = Rows.Lines[r];
        if (row.Show == FrRowShow.No) return false;
        if (row.Show == FrRowShow.Yes || IsHeading(row)) return true;
        // Never hide a row if any visible cell has a calculation error so the user always sees broken formulas.
        if (VisibleCols.Any(c => Cell(r, c).Error != null)) return true;
        var vals = VisibleCols.Select(c => Cell(r, c).Value ?? 0).ToList();
        return row.Show switch
        {
            FrRowShow.IfAnyColumnNotZero => vals.Any(v => v != 0),
            FrRowShow.WhenPositiveBalance => vals.Any(v => v > 0),
            _ => vals.Any(v => v < 0),
        };
    }

    /// Rounding factor: None = the company's decimals; 1 = whole numbers; 1000 / 1000000 = thousands / millions with one decimal.
    public static string Format(decimal v, FrRounding rf, int? decimals = null)
    {
        var dec = decimals ?? Money.Decimals;
        return rf switch
        {
            FrRounding.None => Money.Round(v, dec).ToString("N" + dec),
            FrRounding.One => Money.Round(v, 0).ToString("N0"),
            FrRounding.Thousand => Money.Round(v / 1000, 1).ToString("N1"),
            _ => Money.Round(v / 1000000, 1).ToString("N1"),
        };
    }

    public string FormatValue(decimal v, FrRounding rf) => Format(v, rf, Decimals);

    // ---------- drill-down ----------

    /// Exactly what makes up the cell: the filters applied, and the entries (G/L or budget) whose amounts add up to it;
    /// a formula cell lists the cells it is built from instead.
    public FrDrill Drill(int r, int c)
    {
        var row = Rows.Lines[r]; var col = Cols.Lines[c];
        var d = new FrDrill { Cell = Cell(r, c) };
        d.Filters.Add((L.T("Row"), $"{row.RowNo} {row.Description}".Trim()));
        d.Filters.Add((L.T("Column"), $"{col.ColumnNo} {col.Header}".Trim()));
        if (_slot != null) d.Filters.Add((L.T("Currency"), L.T("{0} (parallel currency)", Filters.Currency)));
        if (IsHeading(row)) return d;
        if (col.ColumnType == FrColumnType.Formula)
        {
            d.Kind = "formula";
            d.Formula = L.T("Column formula {0}{1}", col.Formula, (col.ShowOppositeSign ? L.T(", column shows the opposite sign") : ""));
            foreach (var w in Words(col.Formula)) foreach (var j in ColRefs(w))
            {
                var refCell = Cell(r, j);
                d.Refs.Add(new($"{Cols.Lines[j].ColumnNo} {Cols.Lines[j].Header}", refCell.Value, r, j, refCell.Error));
            }
            return d;
        }
        if (row.TotalingType is FrTotalingType.Formula or FrTotalingType.SetBaseForPercent)
        {
            d.Kind = "formula";
            var (expr, pct) = SplitPercent(row.Totaling);
            d.Formula = L.T("Row formula {0}{1}{2}{3}", row.Totaling, (pct && row.TotalingType == FrTotalingType.Formula && BaseRow(r) is int b
                ? L.T("(a trailing % = divide by the percentage base row {0} \"{1}\" then × 100)", Rows.Lines[b].RowNo, Rows.Lines[b].Description) : ""), (row.ShowOppositeSign ? L.T(", row shows the opposite sign") : ""), (col.ShowOppositeSign ? L.T(", column shows the opposite sign") : ""));
            foreach (var w in Words(expr)) foreach (var i in RowRefs(w))
            {
                var (val, err) = EvalRowRef(i, c);
                d.Refs.Add(new($"{Rows.Lines[i].RowNo} {Rows.Lines[i].Description}", val, i, c, err));
            }
            if (pct && row.TotalingType == FrTotalingType.Formula && BaseRow(r) is int br)
                foreach (var w in Words(Rows.Lines[br].Totaling)) foreach (var i in RowRefs(w))
                {
                    var (val, err) = EvalRowRef(i, c);
                    d.Refs.Add(new(L.T("Base: {0} {1}", Rows.Lines[i].RowNo, Rows.Lines[i].Description), val, i, c, err));
                }
            return d;
        }
        var budget = col.LedgerEntryType == FrLedgerType.BudgetEntries;
        d.Kind = budget ? "budget" : "entries";
        var range = CellRange(r, c);
        d.Filters.Add((L.T("Ledger"), col.LedgerEntryType.Text()));
        if (row.TotalingType == FrTotalingType.TotalAccounts)
            d.Filters.Add((L.T("Total account"), $"{row.Totaling} → {string.Join(L.T(" / "), TotalAccounts(row).Select(a => L.T("{0} (posting accounts of {1})", a.Code, _gl.InfoOf(a.Id).Totaling)))}"));
        else d.Filters.Add((L.T("Account"), row.Totaling));
        d.Filters.Add((L.T("Date"), range.Text + DateNote(r, c)));
        d.Filters.Add((L.T("Amount type"), AmountType(r, c).Text() + (row.AmountType != FrAmountType.Net ? L.T("(row)") : col.AmountType != FrAmountType.Net ? L.T("(column)") : "")));
        foreach (var (label, f) in new[] { (L.T("Department (row)"), row.Dim1Totaling), (L.T("Department (column)"), col.Dim1Totaling), (L.T("Department (report)"), Filters.Dept ?? ""),
                                           (L.T("Project (row)"), row.Dim2Totaling), (L.T("Project (column)"), col.Dim2Totaling), (L.T("Project (report)"), Filters.Project ?? "") })
            if (!string.IsNullOrWhiteSpace(f)) d.Filters.Add((label, f));
        if (budget) d.Filters.Add((L.T("Budget department"), AnyDeptFilter(row, col) ? L.T("Budget lines by department") : L.T("Company-wide budget lines (no department breakdown)")));
        if (row.ShowOppositeSign || col.ShowOppositeSign)
            d.Filters.Add((L.T("Sign"), string.Join(L.T(","), new[] { row.ShowOppositeSign ? L.T("Row shows the opposite sign") : null, col.ShowOppositeSign ? L.T("Column shows the opposite sign") : null }.Where(x => x != null))));
        var sign = (row.ShowOppositeSign ? -1 : 1) * (col.ShowOppositeSign ? -1 : 1);
        d.Lines.AddRange(Lines(r, c).Select(l => l with { Amount = sign * l.Amount }));
        if (!budget) d.Filters.Insert(d.Filters.FindIndex(f => L.Norm(f.Label) == "Date") + 1, (L.T("Closing entries"), ClosingNote(range, d.Lines)));
        return d;
    }

    (decimal? Value, string? Error) EvalRowRef(int i, int c)
    {
        if (IsHeading(Rows.Lines[i])) return (null, null);
        try { return (RowValue(i, c) * (Cols.Lines[c].ShowOppositeSign ? -1 : 1), null); }
        catch (FrError e) { return (null, e.Message); }
    }

    string DateNote(int r, int c)
    {
        var row = Rows.Lines[r]; var col = Cols.Lines[c];
        var parts = new List<string> { L.T("Column type {0}", col.ColumnType.Text()) };
        if (col.ComparisonDateFormula.Trim() != "") parts.Add(L.T("Comparison date formula {0}", col.ComparisonDateFormula));
        if (col.ComparisonPeriodFormula.Trim() != "") parts.Add(L.T("Comparison period formula {0}", col.ComparisonPeriodFormula));
        if (row.RowType != FrRowType.NetChange) parts.Add(L.T("Row type {0}", row.RowType.Text()));
        return L.T("({0})", string.Join(L.T(","), parts));
    }

    /// Which closing entries (C dates) the cell holds, and whether the one on the end date was left out.
    string ClosingNote(FrRange r, List<FrDrillLine> lines)
    {
        if (r.IsEmpty) return "—";
        var inside = lines.Where(l => l.Entry!.Closing).Select(l => l.Entry!.Date).Distinct().Order().ToList();
        var text = inside.Count == 0 ? L.T("Excluding closing entries") : L.T("Including {0}", string.Join(L.T(" / "), inside.Select(x => $"C{x:yyyy-MM-dd}")));
        if (!r.ToC && _gl.Entries.AnyClosingOn(r.To)) text += L.T("; excluding C{0:yyyy-MM-dd} (the date filter does not reach the C date)", r.To);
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

    /// Account rows shown only when they have figures.
    static FrRowLine Opt(string no, string desc, string filter, bool opp = false, int indent = 1) =>
        new() { RowNo = no, Description = desc, TotalingType = FrTotalingType.PostingAccounts, Totaling = filter, ShowOppositeSign = opp, Indentation = indent, Show = FrRowShow.IfAnyColumnNotZero };
    static FrRowLine Hidden(string no, string desc, string filter, bool opp = false) =>
        new() { RowNo = no, Description = desc, TotalingType = FrTotalingType.PostingAccounts, Totaling = filter, ShowOppositeSign = opp, Show = FrRowShow.No };
    /// "Other ...": the total minus the rows listed above, shown only when it has figures, so that the detail adds up to the total.
    static FrRowLine Rest(string no, string desc, string formula, int indent = 1) =>
        new() { RowNo = no, Description = desc, TotalingType = FrTotalingType.Formula, Totaling = formula, Indentation = indent, Show = FrRowShow.IfAnyColumnNotZero };
    /// Total row: figures taken by account, in bold.
    static FrRowLine Sum(string no, string desc, string filter, bool opp = false) =>
        new() { RowNo = no, Description = desc, TotalingType = FrTotalingType.PostingAccounts, Totaling = filter, ShowOppositeSign = opp, Bold = true };

    /// Starter reports: balance sheet, income statement, cash flow statement, statement of changes in equity (Chinese format, figures taken by account code prefix). Written when a new book is created;
    /// when a saved book is opened the missing ones are added (by report name), and existing ones are left alone.
    public static void Seed(GlBook gl)
    {
        var m = gl.M;
        if (!m.FinReports.Any(r => L.Norm(r.Name) == "Income statement")) SeedIncomeStatement(m);
        if (!m.FinReports.Any(r => L.Norm(r.Name) == "Balance sheet")) SeedBalanceSheet(m);
        if (!m.FinReports.Any(r => L.Norm(r.Name) == "Cash flow statement")) SeedCashFlow(m);
        if (!m.FinReports.Any(r => L.Norm(r.Name) == "Statement of changes in owner's equity")) SeedEquity(m);
    }

    /// Balance sheet: closing balance | opening balance of the year. Liabilities and equity are shown with the sign flipped; retained earnings include current-year profit and loss not yet closed (starting with 6), so it always balances.
    /// Opening balance of the year = closing balance - current-year movement (a hidden column), i.e. the balance at the end of last year (including last year's closing).
    static void SeedBalanceSheet(BcMaster m)
    {
        m.FinRowDefs.RemoveAll(d => L.Norm(d.Name) == "Balance sheet");
        m.FinRowDefs.Add(new FrRowDef
        {
            Name = L.T("Balance sheet"), Description = L.T("Balance sheet (China format, taken by account code prefix)"),
            Lines =
            [
                new() { RowNo = "A", Description = L.T("Assets"), TotalingType = FrTotalingType.Formula, Totaling = "", Bold = true },
                Acc("A10", L.T("Cash and cash equivalents"), "1001*|1002*|1012*", indent: 1),
                Opt("A20", L.T("Trading financial assets"), "1101*"),
                Opt("A30", L.T("Notes receivable"), "1121*"),
                Opt("A40", L.T("Accounts receivable"), "1122*|1231*"),
                Opt("A50", L.T("Prepayments"), "1123*"),
                Opt("A60", L.T("Other receivables"), "1131*|1132*|1221*"),
                Opt("A70", L.T("Inventory"), "14*|5*"),
                Rest("A80", L.T("Other current assets"), "A100-A10-A20-A30-A40-A50-A60-A70"),
                Sum("A100", L.T("Total current assets"), "10*|11*|12*|13*|14*|19*|5*"),
                Opt("A110", L.T("Long-term equity investments"), "15*"),
                Opt("A120", L.T("Fixed assets"), "1601*|1602*|1603*"),
                Opt("A130", L.T("Construction in progress"), "1604*|1605*"),
                Opt("A140", L.T("Fixed assets pending disposal"), "1606*"),
                Opt("A150", L.T("Intangible assets"), "1701*|1702*|1703*|1711*"),
                Opt("A160", L.T("Long-term prepaid expenses"), "1801*"),
                Rest("A170", L.T("Other non-current assets"), "A180-A110-A120-A130-A140-A150-A160"),
                Sum("A180", L.T("Total non-current assets"), "15*|16*|17*|18*"),
                new() { RowNo = "A190", Description = L.T("Total assets"), TotalingType = FrTotalingType.Formula, Totaling = "A100+A180", Bold = true, DoubleUnderline = true },
                new() { RowNo = "L", Description = L.T("Liabilities and owner's equity"), TotalingType = FrTotalingType.Formula, Totaling = "", Bold = true },
                Opt("L10", L.T("Short-term borrowings"), "2001*", opp: true),
                Opt("L20", L.T("Notes payable"), "2201*", opp: true),
                Opt("L30", L.T("Accounts payable"), "2202*", opp: true),
                Opt("L40", L.T("Advances from customers"), "2203*", opp: true),
                Opt("L50", L.T("Employee compensation payable"), "2211*", opp: true),
                Opt("L60", L.T("Taxes payable"), "2221*", opp: true),
                Opt("L70", L.T("Other payables"), "2231*|2232*|2241*", opp: true),
                Rest("L80", L.T("Other current liabilities"), "L100-L10-L20-L30-L40-L50-L60-L70"),
                Sum("L100", L.T("Total current liabilities"), "20*|21*|22*|23*|24*|3*", opp: true),
                Opt("L110", L.T("Long-term borrowings"), "2501*", opp: true),
                Opt("L120", L.T("Bonds payable"), "2502*", opp: true),
                Opt("L130", L.T("Long-term payables"), "2701*|2702*", opp: true),
                Rest("L140", L.T("Other non-current liabilities"), "L150-L110-L120-L130"),
                Sum("L150", L.T("Total non-current liabilities"), "25*|26*|27*|28*|29*", opp: true),
                F("L160", L.T("Total liabilities"), "L100+L150"),
                Opt("E10", L.T("Paid-in capital"), "4001*", opp: true),
                Opt("E20", L.T("Capital reserve"), "4002*", opp: true),
                Opt("E30", L.T("Surplus reserve"), "4101*", opp: true),
                Acc("E40", L.T("Retained earnings (including unclosed profit and loss for the year)"), "4103*|4104*|6*", opp: true, indent: 1),
                Rest("E50", L.T("Other equity"), "E60-E10-E20-E30-E40"),
                Sum("E60", L.T("Total owner's equity"), "4*|6*", opp: true),
                new() { RowNo = "E70", Description = L.T("Total liabilities and owner's equity"), TotalingType = FrTotalingType.Formula, Totaling = "L160+E60", Bold = true, DoubleUnderline = true },
                new() { RowNo = "E80", Description = L.T("Check: total assets − total liabilities and owner's equity (should be 0)"), TotalingType = FrTotalingType.Formula, Totaling = "A190-E70", Italic = true },
            ]
        });
        m.FinColDefs.RemoveAll(d => L.Norm(d.Name) == "Closing − opening");
        m.FinColDefs.Add(new FrColDef
        {
            Name = L.T("Closing − opening"), Description = L.T("Closing balance, opening balance (for the balance sheet)"),
            Lines =
            [
                new() { ColumnNo = "C1", Header = L.T("Closing balance"), ColumnType = FrColumnType.BalanceAtDate },
                new() { ColumnNo = "C2", Header = L.T("Incurred this year"), ColumnType = FrColumnType.YearToDate, Show = FrColShow.Never },
                new() { ColumnNo = "C3", Header = L.T("Opening balance"), ColumnType = FrColumnType.Formula, Formula = "C1-C2" },
            ]
        });
        m.FinReports.Insert(0, new FinancialReport
        {
            Name = L.T("Balance sheet"), Description = L.T("Balance sheet: closing balance | opening balance"), RowDefinition = L.T("Balance sheet"), ColumnDefinition = L.T("Closing − opening"), DateFilter = L.T("This month")
        });
    }

    /// Cash flow statement (indirect method): start from net profit, add back non-cash items and working capital changes, then list investing and financing. Each row = the period's movement of the corresponding accounts with the sign flipped.
    /// The "Other" row = movement of all balance sheet accounts - cash movement - the rows listed above, so the three categories always add up to the net increase in cash; the last row is checked against the cash on the books.
    static void SeedCashFlow(BcMaster m)
    {
        m.FinRowDefs.RemoveAll(d => L.Norm(d.Name) == "Cash flow statement");
        m.FinRowDefs.Add(new FrRowDef
        {
            Name = L.T("Cash flow statement"), Description = L.T("Cash flow statement (indirect method, China format, taken by account code prefix)"),
            Lines =
            [
                new() { RowNo = "O", Description = L.T("I. Cash flows from operating activities"), TotalingType = FrTotalingType.Formula, Totaling = "", Bold = true },
                Acc("O10", L.T("Net profit"), "6*", opp: true, indent: 1),
                Opt("O20", L.T("Add: impairment provisions"), "1231*|1471*|1603*|1703*", opp: true),
                Opt("O30", L.T("Depreciation of fixed assets and amortization of intangible assets and long-term prepaid expenses"), "1602*|1702*|1801*", opp: true),
                Acc("O40", L.T("Decrease in inventories (increase marked \"-\")"), "140*|141*|5*", opp: true, indent: 1),
                Acc("O50", L.T("Decrease in operating receivables (increase marked \"-\")"), "1121*|1122*|1123*|1131*|1132*|1221*", opp: true, indent: 1),
                Acc("O60", L.T("Increase in operating payables (decrease marked \"-\")"), "2201*|2202*|2203*|2211*|2221*|2231*|2241*", opp: true, indent: 1),
                Rest("O70", L.T("Other"), "X10-X20-O20-O30-O40-O50-O60-I10-I20-F10-F20-F30"),
                F("O80", L.T("Net cash flows from operating activities"), "O10+O20+O30+O40+O50+O60+O70"),
                new() { RowNo = "I", Description = L.T("II. Cash flows from investing activities"), TotalingType = FrTotalingType.Formula, Totaling = "", Bold = true },
                Opt("I10", L.T("Acquisition and disposal of fixed assets, intangible assets and other long-term assets"), "1601*|1604*|1605*|1606*|1701*|1711*", opp: true),
                Opt("I20", L.T("Investment payments and recoveries"), "1101*|15*", opp: true),
                F("I80", L.T("Net cash flows from investing activities"), "I10+I20"),
                new() { RowNo = "F", Description = L.T("III. Cash flows from financing activities"), TotalingType = FrTotalingType.Formula, Totaling = "", Bold = true },
                Opt("F10", L.T("Borrowings obtained and repaid"), "2001*|25*|2701*", opp: true),
                Opt("F20", L.T("Investments received"), "4001*|4002*", opp: true),
                Opt("F30", L.T("Profit distributed"), "4101*|4103*|4104*|2232*", opp: true),
                F("F80", L.T("Net cash flows from financing activities"), "F10+F20+F30"),
                F("N10", L.T("IV. Net increase in cash"), "O80+I80+F80"),
                new() { RowNo = "N20", Description = L.T("Add: opening cash balance"), TotalingType = FrTotalingType.PostingAccounts, Totaling = "1001*|1002*|1012*", RowType = FrRowType.BeginningBalance, Indentation = 1 },
                new() { RowNo = "N30", Description = L.T("V. Closing cash balance"), TotalingType = FrTotalingType.Formula, Totaling = "N10+N20", Bold = true, DoubleUnderline = true },
                new() { RowNo = "N40", Description = L.T("Check: closing cash in the books"), TotalingType = FrTotalingType.PostingAccounts, Totaling = "1001*|1002*|1012*", RowType = FrRowType.BalanceAtDate, Italic = true },
                Hidden("X10", L.T("Changes in all balance sheet accounts (negated)"), "1*|2*|3*|4*|5*", opp: true),
                Hidden("X20", L.T("Changes in cash (negated)"), "1001*|1002*|1012*", opp: true),
            ]
        });
        m.FinColDefs.RemoveAll(d => L.Norm(d.Name) == "This period - year to date");
        m.FinColDefs.Add(new FrColDef
        {
            Name = L.T("This period - year to date"), Description = L.T("This period, year to date (for the cash flow statement)"),
            Lines =
            [
                new() { ColumnNo = "C1", Header = L.T("This period"), ColumnType = FrColumnType.NetChange },
                new() { ColumnNo = "C2", Header = L.T("Year to date"), ColumnType = FrColumnType.YearToDate },
            ]
        });
        m.FinReports.Add(new FinancialReport
        {
            Name = L.T("Cash flow statement"), Description = L.T("Cash flow statement (indirect method): this period | year to date"), RowDefinition = L.T("Cash flow statement"), ColumnDefinition = L.T("This period - year to date"), DateFilter = L.T("This month")
        });
    }

    /// Statement of changes in equity: one row per equity item, opening balance | movement for the year | closing balance. Retained earnings include current-year profit and loss not yet closed.
    static void SeedEquity(BcMaster m)
    {
        m.FinRowDefs.RemoveAll(d => L.Norm(d.Name) == "Statement of changes in owner's equity");
        m.FinRowDefs.Add(new FrRowDef
        {
            Name = L.T("Statement of changes in owner's equity"), Description = L.T("Statement of changes in owner's equity (taken by account code prefix)"),
            Lines =
            [
                Opt("E10", L.T("Paid-in capital"), "4001*", opp: true, indent: 0),
                Opt("E20", L.T("Capital reserve"), "4002*", opp: true, indent: 0),
                Opt("E30", L.T("Surplus reserve"), "4101*", opp: true, indent: 0),
                Acc("E40", L.T("Retained earnings (including unclosed profit and loss for the year)"), "4103*|4104*|6*", opp: true),
                Opt("E45", L.T("Of which: net profit for the year"), "6*", opp: true, indent: 1),
                Rest("E50", L.T("Other equity"), "E60-E10-E20-E30-E40", indent: 0),
                new() { RowNo = "E60", Description = L.T("Total owner's equity"), TotalingType = FrTotalingType.PostingAccounts, Totaling = "4*|6*", ShowOppositeSign = true, Bold = true, DoubleUnderline = true },
            ]
        });
        m.FinColDefs.RemoveAll(d => L.Norm(d.Name) == "Opening - change - closing");
        m.FinColDefs.Add(new FrColDef
        {
            Name = L.T("Opening - change - closing"), Description = L.T("Opening balance, change for the year, closing balance (for the statement of changes in owner's equity)"),
            Lines =
            [
                new() { ColumnNo = "C1", Header = L.T("Opening balance"), ColumnType = FrColumnType.Formula, Formula = "C3-C2" },
                new() { ColumnNo = "C2", Header = L.T("Change for the year"), ColumnType = FrColumnType.YearToDate },
                new() { ColumnNo = "C3", Header = L.T("Closing balance"), ColumnType = FrColumnType.BalanceAtDate },
            ]
        });
        m.FinReports.Add(new FinancialReport
        {
            Name = L.T("Statement of changes in owner's equity"), Description = L.T("Statement of changes in owner's equity: opening balance | change for the year | closing balance"), RowDefinition = L.T("Statement of changes in owner's equity"), ColumnDefinition = L.T("Opening - change - closing"), DateFilter = L.T("This year")
        });
    }

    static void SeedIncomeStatement(BcMaster m)
    {
        m.FinRowDefs.RemoveAll(d => L.Norm(d.Name) == "Income statement");
        m.FinColDefs.RemoveAll(d => L.Norm(d.Name) == "This period - cumulative - budget");
        m.FinRowDefs.Add(new FrRowDef
        {
            Name = L.T("Income statement"), Description = L.T("Income statement (China format, taken by account code prefix)"),
            Lines =
            [
                Acc("R10", L.T("I. Operating revenue"), "6001*|6051", opp: true),
                Acc("R20", L.T("Less: operating costs"), "6401*|6402*", indent: 1),
                Acc("R30", L.T("Taxes and surcharges"), "6403*", indent: 1),
                Acc("R40", L.T("Selling expenses"), "6601*", indent: 1),
                Acc("R50", L.T("Administrative expenses"), "6602*", indent: 1),
                new() { RowNo = "R55", Description = L.T("Of which: administrative expenses allocated to the sales department"), TotalingType = FrTotalingType.PostingAccounts, Totaling = "6602*",
                        Dim1Totaling = L.T("Sales department"), Italic = true, Indentation = 2, Show = FrRowShow.IfAnyColumnNotZero },
                Acc("R60", L.T("Finance costs"), "6603*", indent: 1),
                new() { RowNo = "R65", Description = L.T("Of which: exchange gains and losses"), TotalingType = FrTotalingType.PostingAccounts, Totaling = "660302|660303",
                        Italic = true, Indentation = 2, Show = FrRowShow.IfAnyColumnNotZero },
                F("R70", L.T("II. Operating profit"), "R10-R20-R30-R40-R50-R60"),
                Acc("R80", L.T("Add: non-operating income"), "6301*", opp: true, indent: 1),
                Acc("R90", L.T("Less: non-operating expenses"), "6711*", indent: 1),
                F("R100", L.T("III. Total profit"), "R70+R80-R90"),
                Acc("R110", L.T("Less: income tax expense"), "6801*", indent: 1),
                new() { RowNo = "R120", Description = L.T("IV. Net profit"), TotalingType = FrTotalingType.Formula, Totaling = "R100-R110", Bold = true, DoubleUnderline = true },
                new() { RowNo = "R130", Description = L.T("Percentage base: operating revenue"), TotalingType = FrTotalingType.SetBaseForPercent, Totaling = "R10", Show = FrRowShow.No },
                new() { RowNo = "R140", Description = L.T("Gross margin %"), TotalingType = FrTotalingType.Formula, Totaling = "R10-R20%", Italic = true },
                new() { RowNo = "R150", Description = L.T("Check: chart of accounts 6999 total profit and loss (total account, negated)"), TotalingType = FrTotalingType.TotalAccounts, Totaling = "6999",
                        ShowOppositeSign = true, Italic = true },
            ]
        });
        m.FinColDefs.Add(new FrColDef
        {
            Name = L.T("This period - cumulative - budget"), Description = L.T("This period, year to date, same period last year, budget for the period and variance"),
            Lines =
            [
                new() { ColumnNo = "C1", Header = L.T("This period"), ColumnType = FrColumnType.NetChange },
                new() { ColumnNo = "C2", Header = L.T("Year to date"), ColumnType = FrColumnType.YearToDate },
                new() { ColumnNo = "C3", Header = L.T("Same period last year"), ColumnType = FrColumnType.NetChange, ComparisonDateFormula = "-1Y" },
                new() { ColumnNo = "C4", Header = L.T("Budget for the period"), ColumnType = FrColumnType.NetChange, LedgerEntryType = FrLedgerType.BudgetEntries },
                new() { ColumnNo = "C5", Header = L.T("Budget variance"), ColumnType = FrColumnType.Formula, Formula = "C1-C4" },
                new() { ColumnNo = "C6", Header = L.T("Variance %"), ColumnType = FrColumnType.Formula, Formula = "C5/C4*100" },
            ]
        });
        m.FinReports.Add(new FinancialReport
        {
            Name = L.T("Income statement"), Description = L.T("Income statement: this period | year to date | same period last year | budget | variance"), RowDefinition = L.T("Income statement"), ColumnDefinition = L.T("This period - cumulative - budget"), DateFilter = L.T("This month")
        });
    }

    /// "This month" ... or "2026-01-01..2026-12-31" -> dates (today = the day the report runs).
    public static (DateTime From, DateTime To) DateFilter(string f, DateTime today)
    {
        var month = new DateTime(today.Year, today.Month, 1);
        var quarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        switch (L.Norm(f.Trim()))
        {
            case "This month" or "": return (month, month.AddMonths(1).AddDays(-1));
            case "Last month": return (month.AddMonths(-1), month.AddDays(-1));
            case "This quarter": return (quarter, quarter.AddMonths(3).AddDays(-1));
            case "This year": return (new(today.Year, 1, 1), new(today.Year, 12, 31));
            case "Last year": return (new(today.Year - 1, 1, 1), new(today.Year - 1, 12, 31));
        }
        var p = f.Split("..");
        if (p.Length == 2 && DateTime.TryParse(p[0], CultureInfo.InvariantCulture, out var a) && DateTime.TryParse(p[1], CultureInfo.InvariantCulture, out var b)) return (a, b);
        throw new ArgumentException(L.T("Cannot understand the date filter: {0} (this month / last month / this quarter / this year / last year / 2026-01-01..2026-12-31)", f));
    }

    // ---------- API operations ----------

    public static FrRowDef PutRowDef(BcMaster m, string name, string? description, List<FrRowLine> lines)
    {
        var d = m.FinRowDefs.FirstOrDefault(x => x.Name == name);
        var isNew = d == null;
        if (d == null) m.FinRowDefs.Add(d = new FrRowDef { Name = name });
        if (description != null) d.Description = description;
        d.Lines = lines;
        m.Log(L.T("Row definition"), name, L.T("Row"), isNew ? null : L.T("(old)"), L.T("{0} rows", lines.Count), isNew ? L.T("Created") : L.T("Changed"));
        return d;
    }

    public static FrColDef PutColDef(BcMaster m, string name, string? description, List<FrColLine> lines)
    {
        var d = m.FinColDefs.FirstOrDefault(x => x.Name == name);
        var isNew = d == null;
        if (d == null) m.FinColDefs.Add(d = new FrColDef { Name = name });
        if (description != null) d.Description = description;
        d.Lines = lines;
        m.Log(L.T("Column definition"), name, L.T("Column"), isNew ? null : L.T("(old)"), L.T("{0} columns", lines.Count), isNew ? L.T("Created") : L.T("Changed"));
        return d;
    }

    public static FinancialReport PutReport(BcMaster m, string name, string? description, string rowDef, string colDef, string? dateFilter, string? dept, string? project)
    {
        if (m.FinRowDefs.All(x => x.Name != rowDef)) throw new ArgumentException(L.T("No row definition: {0}", rowDef));
        if (m.FinColDefs.All(x => x.Name != colDef)) throw new ArgumentException(L.T("No column definition: {0}", colDef));
        if (dateFilter != null) DateFilter(dateFilter, (m.Clock ?? DateTime.UtcNow).Date);
        var r = m.FinReports.FirstOrDefault(x => x.Name == name);
        if (r == null) { m.FinReports.Add(r = new FinancialReport { Name = name }); m.Log(L.T("Financial reports"), name, L.T("Name"), null, name, L.T("Created")); }
        if (description != null) r.Description = description;
        m.Log(L.T("Financial reports"), name, L.T("Row definition"), r.RowDefinition == "" ? null : r.RowDefinition, rowDef); r.RowDefinition = rowDef;
        m.Log(L.T("Financial reports"), name, L.T("Column definition"), r.ColumnDefinition == "" ? null : r.ColumnDefinition, colDef); r.ColumnDefinition = colDef;
        if (dateFilter != null) { m.Log(L.T("Financial reports"), name, L.T("Date filter"), r.DateFilter, dateFilter); r.DateFilter = dateFilter; }
        if (dept != null) { m.Log(L.T("Financial reports"), name, L.T("Department filter"), r.DeptFilter, dept); r.DeptFilter = dept; }
        if (project != null) { m.Log(L.T("Financial reports"), name, L.T("Project filter"), r.ProjectFilter, project); r.ProjectFilter = project; }
        return r;
    }

    /// BC "Copy Financial Report": a new report with the same definitions and filters; optionally its own copies of the
    /// row and column definitions (named after the new report) so they can be changed without touching the original.
    public static FinancialReport CopyReport(BcMaster m, string from, string to, bool copyDefinitions)
    {
        var src = m.FinReports.FirstOrDefault(x => x.Name == from) ?? throw new ArgumentException(L.T("No financial report: {0}", from));
        if (string.IsNullOrWhiteSpace(to)) throw new ArgumentException(L.T("The new report name cannot be empty"));
        if (m.FinReports.Any(x => x.Name == to)) throw new ArgumentException(L.T("Financial report already exists: {0}", to));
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
        m.Log(L.T("Financial reports"), to, L.T("Copied from"), null, from, L.T("Created"));
        return r;
    }

    public static FrRowDef CopyRowDef(BcMaster m, string from, string to)
    {
        var src = m.FinRowDefs.FirstOrDefault(x => x.Name == from) ?? throw new ArgumentException(L.T("No row definition: {0}", from));
        if (m.FinRowDefs.Any(x => x.Name == to)) throw new ArgumentException(L.T("Row definition already exists: {0}", to));
        var d = new FrRowDef { Name = to, Description = src.Description, Lines = src.Lines.Select(l => (FrRowLine)Clone(l)).ToList() };
        m.FinRowDefs.Add(d);
        m.Log(L.T("Row definition"), to, L.T("Copied from"), null, from, L.T("Created"));
        return d;
    }

    public static FrColDef CopyColDef(BcMaster m, string from, string to)
    {
        var src = m.FinColDefs.FirstOrDefault(x => x.Name == from) ?? throw new ArgumentException(L.T("No column definition: {0}", from));
        if (m.FinColDefs.Any(x => x.Name == to)) throw new ArgumentException(L.T("Column definition already exists: {0}", to));
        var d = new FrColDef { Name = to, Description = src.Description, Lines = src.Lines.Select(l => (FrColLine)Clone(l)).ToList() };
        m.FinColDefs.Add(d);
        m.Log(L.T("Column definition"), to, L.T("Copied from"), null, from, L.T("Created"));
        return d;
    }

    static object Clone(object o) => typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(o, null)!;
}
