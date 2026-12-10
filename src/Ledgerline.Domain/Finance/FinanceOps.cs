namespace Ledgerline.Domain.GeneralLedger;

public record CurrencyReq(string? Description = null, int? Decimals = null, string? UnrealizedGainsAccount = null, string? RealizedGainsAccount = null,
    string? UnrealizedLossesAccount = null, string? RealizedLossesAccount = null);
/// 1 unit of the currency = rate LCY from the starting date; the adjustment rate (for exchange rate adjustment) is the rate unless given.
/// Amount + RelationalAmount (BC Exchange Rate Amount / Relational Exch. Rate Amount): Amount units of the currency = RelationalAmount LCY, kept as typed;
/// when both are given they are the rate (Rate is then not read) — any direction: 1 / 7.12, 100 / 4.80, 4081 / 1.
public record ExchRateReq(DateTime StartingDate, decimal Rate, decimal? AdjustmentRate = null, decimal? Amount = null, decimal? RelationalAmount = null)
{
    /// Amount foreign = Relational local.
    public static ExchRateReq Pair(DateTime date, decimal amount, decimal relational) =>
        new(date, amount > 0 ? relational / amount : 0, null, amount, relational);

    /// Two amounts: use those given, otherwise (1, Rate).
    public (decimal Amount, decimal Relational) Amounts => Amount is { } a && RelationalAmount is { } r ? (a, r) : (1m, Rate);
}
public record PaymentTermsReq(string? Description, string? DueDateCalculation, string? DiscountDateCalculation = null, decimal DiscountPercent = 0);
public record PaymentToleranceReq(decimal? Percent = null, decimal? MaxAmount = null);
/// Customer / vendor posting group with the accounts applications, reminders and finance charge memos post to.
public record PartyGroupFullReq(string Code, string Account, string? PaymentDiscDebit = null, string? PaymentDiscCredit = null,
    string? PaymentToleranceDebit = null, string? PaymentToleranceCredit = null, string? InterestAccount = null, string? AdditionalFeeAccount = null,
    string? InvoiceRoundingAccount = null);
/// The finance fields of a customer / vendor card.
public record PartyFinanceReq(string? CurrencyCode = null, string? PaymentTermsCode = null, string? ReminderTermsCode = null,
    string? FinChargeTermsCode = null, decimal? CreditLimit = null, string? ApplicationMethod = null);

/// Name-based setup operations for receivables, payables, bank and currencies (shared by the API and the starter data).
public static class FinanceOps
{
    static int Acc(BcMaster m, string? code) => code == null ? 0 : m.AccByCode(code);

    public static Currency PutCurrency(BcMaster m, string code, CurrencyReq r)
    {
        if (code == m.Company.Currency) throw new ArgumentException(L.T("{0} is the local currency; no need to create it", code));
        var c = m.Currencies.FirstOrDefault(x => x.Code == code);
        var isNew = c == null;
        if (c == null) m.Currencies.Add(c = new Currency { Id = m.NextId(), Code = code });
        if (r.Description != null) c.Description = r.Description;
        if (r.Decimals is { } d) c.Decimals = d is < 0 or > 4 ? throw new ArgumentException(L.T("Decimal places must be between 0 and 4")) : d;
        void Set(string? code2, Func<int> get, Action<int> set, string field)
        {
            if (code2 == null) return;
            var old = get(); set(Acc(m, code2));
            m.Log(L.T("Currency"), c.Code, field, m.Code(old), m.Code(get()), isNew ? L.T("Created") : L.T("Changed"));
        }
        Set(r.UnrealizedGainsAccount, () => c.UnrealizedGainsAccId, v => c.UnrealizedGainsAccId = v, L.T("Unrealized gain account"));
        Set(r.RealizedGainsAccount, () => c.RealizedGainsAccId, v => c.RealizedGainsAccId = v, L.T("Realized gain account"));
        Set(r.UnrealizedLossesAccount, () => c.UnrealizedLossesAccId, v => c.UnrealizedLossesAccId = v, L.T("Unrealized loss account"));
        Set(r.RealizedLossesAccount, () => c.RealizedLossesAccId, v => c.RealizedLossesAccId = v, L.T("Realized loss account"));
        return c;
    }

    /// The rate table has one row per day with two values: the downloaded value (given by the rate source) and the manual value (filled in by the accountant). The rate in use = manual value ?? downloaded value.
    /// Automatic download only changes the downloaded value; manual entry only changes the manual value. Every save updates "Updated at", and the source follows the value in use.
    public static List<ExchRate> PutRates(BcMaster m, string code, List<ExchRateReq> rows, RateSource source = RateSource.Manual, string? provider = null)
    {
        var cur = m.Currencies.FirstOrDefault(c => c.Code == code) ?? throw new ArgumentException(L.T("Currency not found: {0}", code));
        var lcy = m.Company.Currency;
        string P((decimal Amount, decimal Relational)? p) => p is { } v ? $"{v.Amount:0.##########} {code} = {v.Relational:0.##########} {lcy}" : "";
        foreach (var x in rows)
        {
            var (amt, rel) = x.Amounts;
            if (amt <= 0 || rel <= 0 || x.AdjustmentRate <= 0) throw new ArgumentException(L.T("Exchange rate amount and relational exchange rate amount must both be greater than 0"));
            var rate = rel / amt;
            var key = $"{code} {x.StartingDate:yyyy-MM-dd}";
            var r = m.ExchRates.OfDate(code, x.StartingDate);
            var isNew = r == null;
            if (r == null)
            {
                r = new ExchRate { CurrencyId = cur.Id, Currency = code, StartingDate = x.StartingDate };
                m.ExchRates.Add(r);
            }
            decimal? oldAuto = isNew ? null : r.Auto, oldHand = isNew ? null : r.Hand, oldRate = isNew ? null : r.Rate;
            var oldAutoPair = isNew ? null : r.AutoPair;
            var oldHandPair = isNew ? null : r.HandPair;
            if (source == RateSource.Download)
            {
                (r.DownloadedRate, r.DownloadedAmount, r.DownloadedRelational) = (rate, amt, rel);
                r.Provider = provider;
                (r.ManualRate, r.ManualAmount, r.ManualRelational) = (oldHand, oldHandPair?.Amount, oldHandPair?.Relational);
                m.Log(L.T("Currency exchange rate"), key, L.T("Automatically downloaded value"), oldAutoPair is null ? null : P(oldAutoPair), L.T("{0} ({1})", P((amt, rel)), provider), isNew ? L.T("Created") : L.T("Changed"));
            }
            else
            {
                (r.ManualRate, r.ManualAmount, r.ManualRelational) = (rate, amt, rel);
                (r.DownloadedRate, r.DownloadedAmount, r.DownloadedRelational) = (oldAuto, oldAutoPair?.Amount, oldAutoPair?.Relational);
                m.Log(L.T("Currency exchange rate"), key, L.T("Manual value"), oldHandPair is null ? null : P(oldHandPair), P((amt, rel)), isNew ? L.T("Created") : L.T("Changed"));
            }
            Apply(r, x.AdjustmentRate);
            if (oldRate != r.Rate) m.Log(L.T("Currency exchange rate"), key, L.T("Exchange rate"), oldRate?.ToString("0.##########"), L.T("{0:0.##########} ({1})", r.Rate, r.Text()), isNew ? L.T("Created") : L.T("Changed"));
        }
        m.ExchRates.Sort((a, b) => a.Currency != b.Currency ? string.CompareOrdinal(a.Currency, b.Currency) : a.StartingDate.CompareTo(b.StartingDate));
        return m.ExchRates.OfCurrency(code).ToList();
    }

    /// Clear a day's manual value and use the downloaded value instead; if that day has no downloaded value it cannot be cleared (clearing it would leave no rate).
    public static ExchRate ClearManualRate(BcMaster m, string code, DateTime date)
    {
        var r = m.ExchRates.OfDate(code, date.Date)
            ?? throw new ArgumentException(L.T("{0} has no exchange rate on {1:yyyy-MM-dd}", code, date));
        if (r.Hand is not { } hand) throw new ArgumentException(L.T("{0} {1:yyyy-MM-dd} has no manual value", code, date));
        if (r.Auto is not { } auto) throw new ArgumentException(L.T("{0} {1:yyyy-MM-dd} has no automatically downloaded value; clearing the manual value would leave this day without a rate", code, date));
        var autoPair = r.AutoPair;
        (r.ManualRate, r.ManualAmount, r.ManualRelational) = (null, null, null);
        (r.DownloadedRate, r.DownloadedAmount, r.DownloadedRelational) = (auto, autoPair?.Amount, autoPair?.Relational);
        Apply(r, null);
        m.Log(L.T("Currency exchange rate"), $"{code} {date:yyyy-MM-dd}", L.T("Manual value"), hand.ToString("0.##########"), null, L.T("Clear"));
        m.Log(L.T("Currency exchange rate"), $"{code} {date:yyyy-MM-dd}", L.T("Exchange rate"), hand.ToString("0.##########"), L.T("{0:0.##########} ({1})", r.Rate, r.Text()), L.T("Changed"));
        return r;
    }

    /// Delete a day's exchange rate (manual and downloaded values together): from that day on the nearest earlier day's is used. Posted entries store amounts, so they are not affected.
    public static ExchRate DeleteRate(BcMaster m, string code, DateTime date)
    {
        var r = m.ExchRates.OfDate(code, date.Date)
            ?? throw new ArgumentException(L.T("{0} has no exchange rate on {1:yyyy-MM-dd}", code, date));
        m.ExchRates.Remove(r);
        m.Log(L.T("Currency exchange rate"), $"{code} {date:yyyy-MM-dd}", L.T("Exchange rate"), L.T("{0:0.##########} ({1})", r.Rate, r.Text()), null, L.T("Deleted"));
        return r;
    }

    /// The rate in use = manual value ?? downloaded value; the source and updated-at change with it. If an adjustment rate is given it is used, otherwise it equals the rate.
    static void Apply(ExchRate r, decimal? adjustment)
    {
        var manual = r.ManualRate != null;
        r.Source = manual ? RateSource.Manual : RateSource.Download;
        r.Rate = r.ManualRate ?? r.DownloadedRate ?? r.Rate;
        r.AdjustmentRate = manual && adjustment is { } a ? a : r.Rate;
        r.UpdatedAtUtc = DateTime.UtcNow;
    }

    public static PaymentTerms PutPaymentTerms(BcMaster m, string code, PaymentTermsReq r)
    {
        DateFormula.Check(r.DueDateCalculation); DateFormula.Check(r.DiscountDateCalculation);
        if (r.DiscountPercent < 0 || r.DiscountPercent >= 100) throw new ArgumentException(L.T("Discount % must be between 0 and 100"));
        if (r.DiscountPercent != 0) m.RequireTradeFeature(TradeFeature.PaymentDiscount, L.T("Payment terms {0} cannot have a discount", code));
        var t = m.PaymentTermsList.FirstOrDefault(x => x.Code == code);
        var isNew = t == null;
        if (t == null) m.PaymentTermsList.Add(t = new PaymentTerms { Id = m.NextId(), Code = code });
        var before = $"{t.DueDateCalc} / {t.DiscountDateCalc} / {t.DiscountPct:0.##}%";
        t.Description = r.Description ?? t.Description; t.DueDateCalc = r.DueDateCalculation ?? ""; t.DiscountDateCalc = r.DiscountDateCalculation ?? ""; t.DiscountPct = r.DiscountPercent;
        m.Log(L.T("Payment terms"), code, L.T("Due date / discount date / discount %"), isNew ? null : before, $"{t.DueDateCalc} / {t.DiscountDateCalc} / {t.DiscountPct:0.##}%", isNew ? L.T("Created") : L.T("Changed"));
        return t;
    }

    public static ReminderTerms PutReminderTerms(BcMaster m, string code, ReminderTermsReq r)
    {
        foreach (var l in r.Levels) { DateFormula.Check(l.GracePeriod); DateFormula.Check(l.DueDateCalc); }
        if (r.Levels.Count == 0) throw new ArgumentException(L.T("Reminder terms need at least one level"));
        var t = m.ReminderTermsList.FirstOrDefault(x => x.Code == code);
        var isNew = t == null;
        if (t == null) m.ReminderTermsList.Add(t = new ReminderTerms { Id = m.NextId(), Code = code });
        t.Description = r.Description ?? t.Description; t.MaxReminders = r.MaxReminders;
        t.Levels = r.Levels.Select((l, i) => new ReminderLevel { No = i + 1, GracePeriod = l.GracePeriod, DueDateCalc = l.DueDateCalc ?? "", AdditionalFee = l.AdditionalFee }).ToList();
        m.Log(L.T("Reminder terms"), code, L.T("Level"), null, string.Join(L.T("; "), t.Levels.Select(l => L.T("{0}: grace {1} fee {2:N2}", l.No, l.GracePeriod, l.AdditionalFee))), isNew ? L.T("Created") : L.T("Changed"));
        return t;
    }

    public static FinChargeTerms PutFinChargeTerms(BcMaster m, string code, FinChargeTermsReq r)
    {
        DateFormula.Check(r.GracePeriod); DateFormula.Check(r.DueDateCalc);
        if (r.InterestPeriodDays <= 0) throw new ArgumentException(L.T("Interest period (days) must be greater than 0"));
        var t = m.FinChargeTermsList.FirstOrDefault(x => x.Code == code);
        var isNew = t == null;
        if (t == null) m.FinChargeTermsList.Add(t = new FinChargeTerms { Id = m.NextId(), Code = code });
        t.Description = r.Description ?? t.Description; t.InterestRatePct = r.InterestRate; t.InterestPeriodDays = r.InterestPeriodDays;
        t.GracePeriod = r.GracePeriod ?? ""; t.AdditionalFee = r.AdditionalFee; t.MinimumAmount = r.MinimumAmount; t.DueDateCalc = r.DueDateCalc ?? "";
        m.Log(L.T("Finance charge terms"), code, L.T("Interest rate"), null, L.T("{0:0.##}% / {1} days", t.InterestRatePct, t.InterestPeriodDays), isNew ? L.T("Created") : L.T("Changed"));
        return t;
    }

    public static void SetTolerance(BcMaster m, PaymentToleranceReq r)
    {
        if (r.Percent is { } and not 0 || r.MaxAmount is { } and not 0) m.RequireTradeFeature(TradeFeature.PaymentTolerance, L.T("Payment tolerance can only be 0"));
        if (r.Percent is { } p) { m.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Payment tolerance %"), m.PaymentTolerancePct.ToString("0.##"), p.ToString("0.##")); m.PaymentTolerancePct = p; }
        if (r.MaxAmount is { } a) { m.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Maximum payment tolerance amount"), m.MaxPaymentTolerance.ToString("N2"), a.ToString("N2")); m.MaxPaymentTolerance = a; }
    }

    public static PartyGroup PutGroup(BcMaster m, bool customer, PartyGroupFullReq r)
    {
        var list = customer ? m.CustomerGroups : m.VendorGroups;
        var g = GlOps.PutPartyGroup(m, list, new PartyGroupReq(r.Code, r.Account));
        var table = customer ? L.T("Customer posting group") : L.T("Vendor posting group");
        void Set(string? code, Func<int> get, Action<int> set, string field)
        {
            if (code == null) return;
            var old = get(); set(Acc(m, code));
            m.Log(table, g.Code, field, m.Code(old), m.Code(get()));
        }
        Set(r.PaymentDiscDebit, () => g.PmtDiscDebitAccId, v => g.PmtDiscDebitAccId = v, L.T("Payment discount debit account"));
        Set(r.PaymentDiscCredit, () => g.PmtDiscCreditAccId, v => g.PmtDiscCreditAccId = v, L.T("Payment discount credit account"));
        Set(r.PaymentToleranceDebit, () => g.PmtTolDebitAccId, v => g.PmtTolDebitAccId = v, L.T("Payment tolerance debit account"));
        Set(r.PaymentToleranceCredit, () => g.PmtTolCreditAccId, v => g.PmtTolCreditAccId = v, L.T("Payment tolerance credit account"));
        Set(r.InterestAccount, () => g.InterestAccId, v => g.InterestAccId = v, L.T("Interest account"));
        Set(r.AdditionalFeeAccount, () => g.AddFeeAccId, v => g.AddFeeAccId = v, L.T("Additional fee account"));
        Set(r.InvoiceRoundingAccount, () => g.InvRoundingAccId, v => g.InvRoundingAccId = v, L.T("Invoice rounding account"));
        return g;
    }

    public static Contact SetFinance(BcMaster m, Contact c, PartyFinanceReq r)
    {
        if (r.CurrencyCode != null)
        {
            if (r.CurrencyCode != "" && m.Currencies.All(x => x.Code != r.CurrencyCode)) throw new ArgumentException(L.T("Currency not found: {0}", r.CurrencyCode));
            m.CheckCurrency(r.CurrencyCode, L.T("Customer/vendor {0} ", c.Name));
            m.Log(L.T("Customer/vendor"), c.Name, L.T("Currency"), c.Currency == "" ? null : c.Currency, r.CurrencyCode == "" ? null : r.CurrencyCode); c.Currency = r.CurrencyCode;
        }
        if (r.PaymentTermsCode != null)
        {
            if (r.PaymentTermsCode != "" && m.PaymentTermsList.All(x => x.Code != r.PaymentTermsCode)) throw new ArgumentException(L.T("Payment terms not found: {0}", r.PaymentTermsCode));
            m.Log(L.T("Customer/vendor"), c.Name, L.T("Payment terms"), c.PaymentTerms == "" ? null : c.PaymentTerms, r.PaymentTermsCode == "" ? null : r.PaymentTermsCode); c.PaymentTerms = r.PaymentTermsCode;
        }
        if (r.ReminderTermsCode != null)
        {
            if (r.ReminderTermsCode != "" && m.ReminderTermsList.All(x => x.Code != r.ReminderTermsCode)) throw new ArgumentException(L.T("Reminder terms not found: {0}", r.ReminderTermsCode));
            m.Log(L.T("Customer/vendor"), c.Name, L.T("Reminder terms"), c.ReminderTerms == "" ? null : c.ReminderTerms, r.ReminderTermsCode == "" ? null : r.ReminderTermsCode); c.ReminderTerms = r.ReminderTermsCode;
        }
        if (r.FinChargeTermsCode != null)
        {
            if (r.FinChargeTermsCode != "" && m.FinChargeTermsList.All(x => x.Code != r.FinChargeTermsCode)) throw new ArgumentException(L.T("Finance charge terms not found: {0}", r.FinChargeTermsCode));
            m.Log(L.T("Customer/vendor"), c.Name, L.T("Finance charge terms"), c.FinChargeTerms == "" ? null : c.FinChargeTerms, r.FinChargeTermsCode == "" ? null : r.FinChargeTermsCode); c.FinChargeTerms = r.FinChargeTermsCode;
        }
        if (r.CreditLimit is { } cl) { m.Log(L.T("Customer/vendor"), c.Name, L.T("Credit limit (local currency)"), c.CreditLimit == 0 ? null : c.CreditLimit.ToString("N2"), cl.ToString("N2")); c.CreditLimit = cl; }
        if (r.ApplicationMethod != null)
        {
            var oldest = L.Norm(r.ApplicationMethod) switch
            {
                "manual" or ("By hand" or "Manually") => false, "apply-to-oldest" or ("Apply to oldest" or "Apply to the earliest") => true,
                _ => throw new ArgumentException(L.T("Unknown application method: {0} (manual / apply-to-oldest)", r.ApplicationMethod))
            };
            m.Log(L.T("Customer/vendor"), c.Name, L.T("Application method"), c.ApplyToOldest ? L.T("Apply to oldest") : L.T("By hand"), oldest ? L.T("Apply to oldest") : L.T("By hand")); c.ApplyToOldest = oldest;
        }
        return c;
    }

    public static PartyGroup PutBankGroup(BcMaster m, BankGroupReq r)
    {
        var g = m.BankGroups.FirstOrDefault(x => x.Code == r.Code);
        var isNew = g == null;
        if (g == null) m.BankGroups.Add(g = new PartyGroup { Id = m.NextId(), Code = r.Code });
        var old = g.AccountId;
        g.AccountId = m.AccByCode(r.Account);
        m.Log(L.T("Bank account posting group"), g.Code, L.T("G/L account"), m.Code(old), m.Code(g.AccountId), isNew ? L.T("Created") : L.T("Changed"));
        foreach (var b in m.BankAccounts.Where(b => b.PostingGroupId == g.Id || b.PostingGroup == g.Code))
        {
            b.PostingGroupId = g.Id;
            b.AccountId = g.AccountId;
        }
        return g;
    }

    /// Bank Account card: create or change. The G/L account comes from the posting group; the currency can't change once it has entries.
    public static BankAccount PutBank(GlBook gl, string code, BankReq r)
    {
        var m = gl.M;
        var b = m.BankAccounts.FirstOrDefault(x => x.Code == code);
        var isNew = b == null;
        // Multiple currencies (party and trade feature switch) first, before anything changes.
        if (r.CurrencyCode != null) m.CheckCurrency(r.CurrencyCode, L.T("Bank account {0} ", code));
        if (b == null)
        {
            if (r.PostingGroup == null) throw new ArgumentException(L.T("A new bank account needs a bank account posting group (postingGroup)"));
            m.BankAccounts.Add(b = new BankAccount { Id = m.NextId(), Code = code, Name = code });
        }
        if (r.Name != null) b.Name = r.Name;
        if (r.BankAccountNo != null) b.BankAccountNo = r.BankAccountNo;
        if (r.CurrencyCode != null && r.CurrencyCode != b.Currency)
        {
            if (gl.BankEntries.AnyOnAccount(b.Id)) throw new ArgumentException(L.T("Bank account {0} already has entries; its currency cannot be changed", b.Code));
            Currency? cur = null;
            if (r.CurrencyCode != "")
                cur = m.Currencies.FirstOrDefault(x => x.Code == r.CurrencyCode) ?? throw new ArgumentException(L.T("Currency not found: {0}", r.CurrencyCode));
            m.Log(L.T("Bank account"), b.Code, L.T("Currency"), b.Currency == "" ? null : b.Currency, r.CurrencyCode == "" ? null : r.CurrencyCode, isNew ? L.T("Created") : L.T("Changed"));
            b.CurrencyId = cur?.Id;
            b.Currency = r.CurrencyCode;
        }
        if (r.PostingGroup != null)
        {
            var g = m.BankGroups.FirstOrDefault(x => x.Code == r.PostingGroup) ?? throw new ArgumentException(L.T("Bank account posting group not found: {0}", r.PostingGroup));
            m.Log(L.T("Bank account"), b.Code, L.T("Bank account posting group"), isNew || b.PostingGroup == "" ? null : b.PostingGroup, g.Code, isNew ? L.T("Created") : L.T("Changed"));
            b.PostingGroupId = g.Id; b.PostingGroup = g.Code; b.AccountId = g.AccountId;
        }
        return b;
    }

    /// Safely rename a bank account's user-facing Code without changing its immutable system Id or breaking ledger / reconciliation links.
    public static BankAccount RenameBankCode(GlBook gl, int id, string newCode)
    {
        var b = GlOps.RenameCode(gl.M, gl.M.BankAccounts, id, newCode, L.T("Bank account"));
        foreach (var e in gl.BankEntries.OfAccount(id)) e.Bank = b.Code;
        foreach (var r in gl.BankRecs.OfBankAccount(id)) r.Bank = b.Code;
        return b;
    }
}
