namespace Ledgerline.Domain.GeneralLedger;

/// Currency: amount decimals and the four gains / losses accounts the application and the exchange rate adjustment post to.
public class Currency : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// Amount decimals (amount rounding precision of the currency).
    public int Decimals { get; set; } = 2;
    /// Unrealized gain / realized gain / unrealized loss / realized loss accounts.
    public int UnrealizedGainsAccId { get; set; }
    public int RealizedGainsAccId { get; set; }
    public int UnrealizedLossesAccId { get; set; }
    public int RealizedLossesAccId { get; set; }
}

/// Currency Exchange Rate: from the starting date, 1 unit of the currency = Rate LCY; AdjustmentRate is what
/// Exch. Rate Adjustment values open entries at (BC: Adjustment Exch. Rate Amount / Relational Adjmt Exch Rate Amt).
public class ExchRate
{
    public int CurrencyId { get; set; }
    public string Currency { get; set; } = "";
    public DateTime StartingDate { get; set; }
    public decimal Rate { get; set; }
    public decimal AdjustmentRate { get; set; }
    /// Updated at (UTC): when this rate was last saved; empty on rates saved before the field existed.
    public DateTime? UpdatedAtUtc { get; set; }
    /// Source: entered by hand or downloaded by the automatic rate update (rates saved before the field existed read Manual).
    public RateSource Source { get; set; }
    /// Which rate source gave the downloaded value (such as Frankfurter).
    public string? Provider { get; set; }
    /// Downloaded value: the figure of this day given by the rate source (1 foreign = ? local, obtained by dividing the two amounts below). Pulling only changes this.
    public decimal? DownloadedRate { get; set; }
    /// Manual value: filled in by the accountant. If there is a value it is used, Rate = manual value ?? downloaded value.
    public decimal? ManualRate { get; set; }
    /// Two amounts (BC's Exchange Rate Amount / Relational Exch. Rate Amount): DownloadedAmount foreign = DownloadedRelational local. Stored as given, not rounded,
    /// and they can be written in either direction (1 USD = 7.12 CNY, 100 JPY = 4.80 CNY, 4081 KHR = 1 USD); rate = relational rate amount / rate amount.
    public decimal? DownloadedAmount { get; set; }
    public decimal? DownloadedRelational { get; set; }
    public decimal? ManualAmount { get; set; }
    public decimal? ManualRelational { get; set; }

    /// Downloaded value (rows stored before these two fields appeared: the source is automatic download, and Rate is the downloaded value).
    public decimal? Auto => DownloadedRate ?? (Source == RateSource.Download ? Rate : null);
    /// Manual value (manual rows stored before: Rate is the manual value).
    public decimal? Hand => ManualRate ?? (Source == RateSource.Manual ? Rate : null);
    /// Two amounts (foreign, local); old rows that did not store two amounts use (1, rate).
    public (decimal Amount, decimal Relational)? AutoPair => DownloadedAmount is { } a && DownloadedRelational is { } r ? (a, r) : Auto is { } x ? (1m, x) : null;
    public (decimal Amount, decimal Relational)? HandPair => ManualAmount is { } a && ManualRelational is { } r ? (a, r) : Hand is { } x ? (1m, x) : null;
    /// The pair in use: manual ?? downloaded.
    public (decimal Amount, decimal Relational) Pair => HandPair ?? AutoPair ?? (1m, Rate);
}

/// Rate source: manual entry / automatic download.
public enum RateSource { Manual, Download }

public static class RateSourceText
{
    public static string Text(this RateSource s) => s == RateSource.Download ? L.T("Automatic download") : L.T("Manual");
    /// Source column: Manual / Automatic download (Frankfurter).
    public static string Text(this ExchRate r) => r.Source == RateSource.Download && !string.IsNullOrEmpty(r.Provider) ? L.T("Automatic download ({0})", r.Provider) : r.Source.Text();
}

/// Payment Terms: due date and payment discount date are date formulas from the document date.
public class PaymentTerms : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// Due Date Calculation, Discount Date Calculation, Discount %.
    public string DueDateCalc { get; set; } = "";
    public string DiscountDateCalc { get; set; } = "";
    public decimal DiscountPct { get; set; }
}

/// Reminder Level: grace period after the due date (level 1) or after the previous reminder's due date.
public class ReminderLevel
{
    public int No { get; set; }
    public string GracePeriod { get; set; } = "";
    /// Due date calculation formula: when the reminder itself falls due.
    public string DueDateCalc { get; set; } = "";
    /// Additional Fee (LCY).
    public decimal AdditionalFee { get; set; }
}

/// Reminder Terms.
public class ReminderTerms : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// Max. No. of Reminders: 0 = no limit.
    public int MaxReminders { get; set; }
    public List<ReminderLevel> Levels { get; set; } = new();
}

/// Finance Charge Terms: interest on overdue amounts, calculated as Balance Due.
public class FinChargeTerms : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// Interest Rate % per Interest Period (Days).
    public decimal InterestRatePct { get; set; }
    public int InterestPeriodDays { get; set; }
    /// Grace Period, Additional Fee (LCY), Minimum Amount (LCY), Due Date Calculation.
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

    /// Salesperson / buyer on a document: one of the book's Salespeople (by code); blank = none.
    public static string? PersonCode(BcMaster m, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var s = m.Salespeople.FirstOrDefault(x => x.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(L.T("Salesperson / purchaser not found: {0}", code.Trim()));
        return s.Code;
    }

    /// Address snapshot typed or picked on a document (DocAddress, kept field by field): each field trimmed; all blank = none.
    public static DocAddress? AddressText(DocAddress? address) => address?.Clean();

    /// Line discount % typed on a line: 0-100; null = 0.
    public static decimal DiscPct(decimal? pct) =>
        pct is null or 0 ? 0 : pct is > 0 and <= 100 ? pct.Value : throw new ArgumentException(L.T("Line discount % must be between 0 and 100"));

    /// Line amount = quantity x unit price x (1 - discount %), rounded to the currency decimals (with a discount of 0 it is exactly the same as the earlier quantity x unit price).
    public static decimal LineAmount(decimal qty, decimal price, decimal discPct, int decimals) =>
        Money.Round(discPct == 0 ? qty * price : qty * price * (100 - discPct) / 100, decimals);

    /// Exchange rate typed on a document: kept only on a foreign-currency document; must be above 0. Null = the rate table's.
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

    /// Document date as a document stores it: blank when none is given or it is the posting date (then it is the posting date).
    public static DateTime? DocDate(DateTime? documentDate, DateTime postingDate) =>
        documentDate is { } dd && dd.Date != postingDate.Date ? dd.Date : null;

    /// Due date, payment discount date and discount % from a contact's payment terms (invoices only).
    internal (DateTime Due, DateTime? DiscDate, decimal DiscPct) DueDates(Contact c, DateTime date, CvDocType type)
    {
        if (type != CvDocType.Invoice || Terms(c.PaymentTerms) is not { } t) return (date, null, 0);
        return (DateFormula.Calc(t.DueDateCalc, date), t.DiscountPct == 0 ? null : DateFormula.Calc(t.DiscountDateCalc, date), t.DiscountPct);
    }
}
