using System.Globalization;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Starter data (Seed: 利润表 and the IFRS statement) and the date filters of a report.
public static class FinReports
{
    static FrRowLine Acc(string no, string desc, string filter, bool opp = false, int indent = 0, FrTotalingType type = FrTotalingType.PostingAccounts) =>
        new() { RowNo = no, Description = desc, TotalingType = type, Totaling = filter, ShowOppositeSign = opp, Indentation = indent };
    static FrRowLine F(string no, string desc, string formula, bool bold = true) =>
        new() { RowNo = no, Description = desc, TotalingType = FrTotalingType.Formula, Totaling = formula, Bold = bold };

    /// Starter data written at company setup (and added to a saved book that has none): one 利润表 in the Chinese format;
    /// then the IFRS statement of financial position, added by name to any book that lacks it.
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

    /// IFRS (IAS 1) statement of financial position mapped onto the chart by code ranges: current / non-current split, every
    /// posting account of 1000..1999, 2000..2999, 4000..4999 in exactly one line (ranges, codes compare as text) plus the
    /// P&L accounts' balance (profit of the year not yet closed into 4104) so it balances before the year-end close.
    /// Filters use only codes, "a..b" and "|" so the G/L entries list (AccountMatches) reads them too.
    /// Added by name if missing; existing definitions are not touched.
    public static void EnsureIfrs(GlBook gl)
    {
        var m = gl.M;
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
}
