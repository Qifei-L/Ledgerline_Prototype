namespace Ledgerline.Prototypes.GeneralLedger;

/// 币种 (Currency): amount decimals and the four gains / losses accounts the application and the exchange rate adjustment post to.
public class Currency
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 金额小数位 (amount rounding precision of the currency).
    public int Decimals { get; set; } = 2;
    /// 未实现收益 / 已实现收益 / 未实现损失 / 已实现损失科目.
    public int UnrealizedGainsAccId { get; set; }
    public int RealizedGainsAccId { get; set; }
    public int UnrealizedLossesAccId { get; set; }
    public int RealizedLossesAccId { get; set; }
    /// 核销舍入精度 (Appln. Rounding Precision): when an entry in this currency (a payment / refund) is applied to an entry in another
    /// currency, a difference up to this much is written off as 核销舍入 (Appln. Rounding) so both close. 0 = none. Absent in older books.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ApplnRoundingPrecision { get; set; }
    /// 欧洲货币联盟货币 (EMU Currency): with 币种间核销 = 欧洲货币联盟, only EMU currencies apply to each other.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EmuCurrency { get; set; }
    /// 残差收益科目 / 残差损失科目 (Residual Gains / Losses Account): used when this currency is the 附加报告币种 (Additional Reporting
    /// Currency): a transaction whose additional-currency amounts do not add up to zero gets an entry (amount 0) there.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ResidualGainsAccId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ResidualLossesAccId { get; set; }
}

/// 币种间核销 (Appln. between Currencies) of 销售和应收设置 / 采购和应付设置: 无 = only entries in the same currency apply to each other;
/// 欧洲货币联盟 = also between EMU currencies; 全部 = any currencies (BC).
public enum ApplnBetweenCurrencies { None, Emu, All }

/// 货币汇率 (Currency Exchange Rate): from the starting date, 1 unit of the currency = Rate LCY; AdjustmentRate is what
/// 汇率调整 (Exch. Rate Adjustment) values open entries at (BC: 调整汇率金额 / 相关调整汇率金额).
public class ExchRate
{
    public string Currency { get; set; } = "";
    public DateTime StartingDate { get; set; }
    public decimal Rate { get; set; }
    public decimal AdjustmentRate { get; set; }
}

/// 付款条件 (Payment Terms): due date and payment discount date are date formulas from the document date.
public class PaymentTerms
{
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
public class ReminderTerms
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 最大催款次数 (Max. No. of Reminders): 0 = no limit.
    public int MaxReminders { get; set; }
    public List<ReminderLevel> Levels { get; set; } = new();
}

/// 财务费用条件 (Finance Charge Terms): interest on overdue amounts, calculated as 到期余额 (Balance Due).
public class FinChargeTerms
{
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
            if (start == i || i >= s.Length) throw new ArgumentException($"日期公式看不懂：{formula}（例：30D、1M、CM+1M）");
            var n = sign * int.Parse(s[start..i]);
            d = s[i] switch
            {
                'D' => d.AddDays(n), 'W' => d.AddDays(7 * n), 'M' => d.AddMonths(n), 'Y' => d.AddYears(n),
                _ => throw new ArgumentException($"日期公式看不懂：{formula}（单位用 D / W / M / Y）")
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
        : M.Currencies.FirstOrDefault(c => c.Code == code) ?? throw new ArgumentException($"找不到币种：{code}");

    /// Amount decimals of a currency (blank = the company's).
    public int DecimalsOf(string code) => code == "" ? M.Company.AmountDecimals : Cur(code)!.Decimals;

    public decimal RoundIn(string code, decimal v) => Money.Round(v, DecimalsOf(code));

    /// The exchange rate in force on a date: 1 unit = Rate LCY (1 for LCY).
    public ExchRate? RateRow(string code, DateTime date) => code == "" ? null
        : M.ExchRates.Where(r => r.Currency == code && r.StartingDate <= date).MaxBy(r => r.StartingDate)
          ?? throw new ArgumentException($"{code} 在 {date:yyyy-MM-dd} 没有汇率（货币汇率表里要有这天或之前的一行）");

    public decimal RateAt(string code, DateTime date) => code == "" ? 1 : RateRow(code, date)!.Rate;
    public decimal AdjRateAt(string code, DateTime date) => code == "" ? 1 : RateRow(code, date)!.AdjustmentRate;

    /// An amount in a currency, in LCY at a rate.
    public static decimal ToLcy(decimal amount, decimal rate) => Money.Round(amount * rate);

    public PaymentTerms? Terms(string code) => code == "" ? null
        : M.PaymentTermsList.FirstOrDefault(t => t.Code == code) ?? throw new ArgumentException($"找不到付款条件：{code}");
}
