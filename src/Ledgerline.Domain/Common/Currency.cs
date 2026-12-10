namespace Ledgerline.Domain.GeneralLedger;

/// 币种 (Currency): amount decimals and the four gains / losses accounts the application and the exchange rate adjustment post to.
public class Currency : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 金额小数位 (amount rounding precision of the currency).
    public int Decimals { get; set; } = 2;
    /// 未实现收益 / 已实现收益 / 未实现损失 / 已实现损失科目.
    public int UnrealizedGainsAccId { get; set; }
    public int RealizedGainsAccId { get; set; }
    public int UnrealizedLossesAccId { get; set; }
    public int RealizedLossesAccId { get; set; }
}

/// 货币汇率 (Currency Exchange Rate): from the starting date, 1 unit of the currency = Rate LCY; AdjustmentRate is what
/// 汇率调整 (Exch. Rate Adjustment) values open entries at (BC: 调整汇率金额 / 相关调整汇率金额).
public class ExchRate
{
    public int CurrencyId { get; set; }
    public string Currency { get; set; } = "";
    public DateTime StartingDate { get; set; }
    public decimal Rate { get; set; }
    public decimal AdjustmentRate { get; set; }
    /// 更新时间 (UTC): when this rate was last saved; empty on rates saved before the field existed.
    public DateTime? UpdatedAtUtc { get; set; }
    /// 来源: entered by hand or downloaded by the automatic rate update (rates saved before the field existed read 手工).
    public RateSource Source { get; set; }
    /// 自动下载值是哪个汇率源给的（如 Frankfurter）。
    public string? Provider { get; set; }
    /// 自动下载值：汇率源给的这一天的数（1 外币 = ? 本位币，由下面两个金额相除得出）。拉取只改它。
    public decimal? DownloadedRate { get; set; }
    /// 手工值：会计填的。有值就用它，Rate = 手工值 ?? 自动下载值。
    public decimal? ManualRate { get; set; }
    /// 两个金额（BC 的 汇率金额 / 相关汇率金额）：DownloadedAmount 外币 = DownloadedRelational 本位币。原样存，不舍入，
    /// 哪个方向都能写（1 USD = 7.12 CNY、100 JPY = 4.80 CNY、4081 KHR = 1 USD）；汇率 = 相关汇率金额 ÷ 汇率金额。
    public decimal? DownloadedAmount { get; set; }
    public decimal? DownloadedRelational { get; set; }
    public decimal? ManualAmount { get; set; }
    public decimal? ManualRelational { get; set; }

    /// 自动下载值（这两个字段出现以前存的行：来源是自动下载的，Rate 就是下载值）。
    public decimal? Auto => DownloadedRate ?? (Source == RateSource.Download ? Rate : null);
    /// 手工值（以前存的手工行：Rate 就是手工值）。
    public decimal? Hand => ManualRate ?? (Source == RateSource.Manual ? Rate : null);
    /// 两个金额（外币, 本位币）；没存两个金额的旧行按 (1, 汇率)。
    public (decimal Amount, decimal Relational)? AutoPair => DownloadedAmount is { } a && DownloadedRelational is { } r ? (a, r) : Auto is { } x ? (1m, x) : null;
    public (decimal Amount, decimal Relational)? HandPair => ManualAmount is { } a && ManualRelational is { } r ? (a, r) : Hand is { } x ? (1m, x) : null;
    /// 用的那对：手工 ?? 自动下载。
    public (decimal Amount, decimal Relational) Pair => HandPair ?? AutoPair ?? (1m, Rate);
}

/// 汇率来源：手工录入 / 自动下载。
public enum RateSource { Manual, Download }

public static class RateSourceText
{
    public static string Text(this RateSource s) => s == RateSource.Download ? L.T("Automatic download") : L.T("Manual");
    /// 来源列：手工 / 自动下载（Frankfurter）。
    public static string Text(this ExchRate r) => r.Source == RateSource.Download && !string.IsNullOrEmpty(r.Provider) ? L.T("Automatic download ({0})", r.Provider) : r.Source.Text();
}

/// 付款条件 (Payment Terms): due date and payment discount date are date formulas from the document date.
public class PaymentTerms : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 到期日计算公式 (Due Date Calculation), 折扣日期计算公式 (Discount Date Calculation), 折扣 % (Discount %).
    public string DueDateCalc { get; set; } = "";
    public string DiscountDateCalc { get; set; } = "";
    public decimal DiscountPct { get; set; }
}

/// 催款条件级别 (Reminder Level): grace period after the due date (level 1) or after the previous reminder's due date.
public class ReminderLevel
{
    public int No { get; set; }
    public string GracePeriod { get; set; } = "";
    /// 到期日计算公式: when the reminder itself falls due.
    public string DueDateCalc { get; set; } = "";
    /// 附加费 (LCY) (Additional Fee (LCY)).
    public decimal AdditionalFee { get; set; }
}

/// 催款条件 (Reminder Terms).
public class ReminderTerms : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 最大催款次数 (Max. No. of Reminders): 0 = no limit.
    public int MaxReminders { get; set; }
    public List<ReminderLevel> Levels { get; set; } = new();
}

/// 财务费用条件 (Finance Charge Terms): interest on overdue amounts, calculated as 到期余额 (Balance Due).
public class FinChargeTerms : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 利率 % (Interest Rate) per 利息期间（天） (Interest Period (Days)).
    public decimal InterestRatePct { get; set; }
    public int InterestPeriodDays { get; set; }
    /// 宽限期 (Grace Period), 附加费 (LCY), 最小金额 (LCY) (Minimum Amount), 到期日计算公式.
    public string GracePeriod { get; set; } = "";
    public decimal AdditionalFee { get; set; }
    public decimal MinimumAmount { get; set; }
    public string DueDateCalc { get; set; } = "";
}

/// BC date formulas, the small subset this prototype needs: "30D", "2W", "1M", "1Y", "CM" (end of the current month),
/// joined with + or −: "CM+1M", "10D", "-3D". Blank = the date itself.
public static class DateFormula
{
    public static DateTime Calc(string? formula, DateTime d)
    {
        if (string.IsNullOrWhiteSpace(formula)) return d;
        var s = formula.Replace(" ", "").ToUpperInvariant();
        var i = 0;
        while (i < s.Length)
        {
            var sign = 1;
            if (s[i] is '+' or '-') { sign = s[i] == '-' ? -1 : 1; i++; }
            if (s.Length - i >= 2 && s[i] == 'C' && s[i + 1] == 'M') { d = new DateTime(d.Year, d.Month, 1).AddMonths(1).AddDays(-1); i += 2; continue; }
            var start = i;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (start == i || i >= s.Length) throw new ArgumentException(L.T("Cannot understand the date formula: {0} (examples: 30D, 1M, CM+1M)", formula));
            var n = sign * int.Parse(s[start..i]);
            d = s[i] switch
            {
                'D' => d.AddDays(n), 'W' => d.AddDays(7 * n), 'M' => d.AddMonths(n), 'Y' => d.AddYears(n),
                _ => throw new ArgumentException(L.T("Cannot understand the date formula: {0} (units are D / W / M / Y)", formula))
            };
            i++;
        }
        return d;
    }

    public static void Check(string? formula) => Calc(formula, new DateTime(2026, 1, 1));
}

public partial class GlBook
{
    /// The currency card (blank = LCY: none).
    public Currency? Cur(string code) => code == "" ? null
        : M.Currencies.FirstOrDefault(c => c.Code == code) ?? throw new ArgumentException(L.T("Currency not found: {0}", code));

    /// Amount decimals of a currency (blank = the company's).
    public int DecimalsOf(string code) => code == "" ? M.Company.AmountDecimals : Cur(code)!.Decimals;

    public decimal RoundIn(string code, decimal v) => Money.Round(v, DecimalsOf(code));

    /// The exchange rate in force on a date: 1 unit = Rate LCY (1 for LCY).
    public ExchRate? RateRow(string code, DateTime date) => code == "" ? null
        : M.ExchRates.LatestOnOrBefore(code, date)
          ?? throw new ArgumentException(L.T("{0} has no exchange rate on {1:yyyy-MM-dd} (the currency exchange rate table needs a row on or before that date)", code, date));

    public decimal RateAt(string code, DateTime date) => code == "" ? 1 : RateRow(code, date)!.Rate;

    /// 销售员 / 采购员 on a document: one of the book's Salespeople (by code); blank = none.
    public static string? PersonCode(BcMaster m, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var s = m.Salespeople.FirstOrDefault(x => x.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(L.T("Salesperson / purchaser not found: {0}", code.Trim()));
        return s.Code;
    }

    /// 地址快照 typed or picked on a document (DocAddress, kept field by field): each field trimmed; all blank = none.
    public static DocAddress? AddressText(DocAddress? address) => address?.Clean();

    /// 行折扣 % typed on a line: 0–100; null = 0.
    public static decimal DiscPct(decimal? pct) =>
        pct is null or 0 ? 0 : pct is > 0 and <= 100 ? pct.Value : throw new ArgumentException(L.T("Line discount % must be between 0 and 100"));

    /// 行金额 = 数量 × 单价 × (1 − 折扣 %)，按币种小数位舍入（折扣为 0 时和以前的 数量 × 单价 完全一样）。
    public static decimal LineAmount(decimal qty, decimal price, decimal discPct, int decimals) =>
        Money.Round(discPct == 0 ? qty * price : qty * price * (100 - discPct) / 100, decimals);

    /// 汇率 typed on a document: kept only on a foreign-currency document; must be above 0. Null = the rate table's.
    public static decimal? EnteredRate(decimal? rate, string currency) =>
        currency == "" || rate == null ? null
        : rate > 0 ? rate : throw new ArgumentException(L.T("Exchange rate must be greater than 0"));

    /// The rate a document posts at: the one typed on it, else the rate table's on the date.
    public decimal DocRate(string currency, DateTime date, decimal? entered) =>
        currency == "" ? 1 : EnteredRate(entered, currency) ?? RateAt(currency, date);
    public decimal AdjRateAt(string code, DateTime date) => code == "" ? 1 : RateRow(code, date)!.AdjustmentRate;

    /// An amount in a currency, in LCY at a rate.
    public static decimal ToLcy(decimal amount, decimal rate) => Money.Round(amount * rate);

    public PaymentTerms? Terms(string code) => code == "" ? null
        : M.PaymentTermsList.FirstOrDefault(t => t.Code == code) ?? throw new ArgumentException(L.T("Payment terms not found: {0}", code));

    /// 单据日期 as a document stores it: blank when none is given or it is the posting date (then it is the posting date).
    public static DateTime? DocDate(DateTime? documentDate, DateTime postingDate) =>
        documentDate is { } dd && dd.Date != postingDate.Date ? dd.Date : null;

    /// Due date, payment discount date and discount % from a contact's payment terms (invoices only).
    internal (DateTime Due, DateTime? DiscDate, decimal DiscPct) DueDates(Contact c, DateTime date, CvDocType type)
    {
        if (type != CvDocType.Invoice || Terms(c.PaymentTerms) is not { } t) return (date, null, 0);
        return (DateFormula.Calc(t.DueDateCalc, date), t.DiscountPct == 0 ? null : DateFormula.Calc(t.DiscountDateCalc, date), t.DiscountPct);
    }
}
