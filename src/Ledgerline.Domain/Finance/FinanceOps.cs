namespace Ledgerline.Domain.GeneralLedger;

public record CurrencyReq(string? Description = null, int? Decimals = null, string? UnrealizedGainsAccount = null, string? RealizedGainsAccount = null,
    string? UnrealizedLossesAccount = null, string? RealizedLossesAccount = null);
/// 1 unit of the currency = rate LCY from the starting date; the adjustment rate (for 汇率调整) is the rate unless given.
public record ExchRateReq(DateTime StartingDate, decimal Rate, decimal? AdjustmentRate = null);
public record PaymentTermsReq(string? Description, string? DueDateCalculation, string? DiscountDateCalculation = null, decimal DiscountPercent = 0);
public record PaymentToleranceReq(decimal? Percent = null, decimal? MaxAmount = null);
/// 客户 / 供应商过账组 with the accounts applications, reminders and finance charge memos post to.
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
        if (code == m.Company.Currency) throw new ArgumentException($"{code} 是本位币，不用建币种");
        var c = m.Currencies.FirstOrDefault(x => x.Code == code);
        var isNew = c == null;
        if (c == null) m.Currencies.Add(c = new Currency { Id = m.NextId(), Code = code });
        if (r.Description != null) c.Description = r.Description;
        if (r.Decimals is { } d) c.Decimals = d is < 0 or > 4 ? throw new ArgumentException("小数位要在 0 ~ 4") : d;
        void Set(string? code2, Func<int> get, Action<int> set, string field)
        {
            if (code2 == null) return;
            var old = get(); set(Acc(m, code2));
            m.Log("币种", c.Code, field, m.Code(old), m.Code(get()), isNew ? "新增" : "修改");
        }
        Set(r.UnrealizedGainsAccount, () => c.UnrealizedGainsAccId, v => c.UnrealizedGainsAccId = v, "未实现收益科目");
        Set(r.RealizedGainsAccount, () => c.RealizedGainsAccId, v => c.RealizedGainsAccId = v, "已实现收益科目");
        Set(r.UnrealizedLossesAccount, () => c.UnrealizedLossesAccId, v => c.UnrealizedLossesAccId = v, "未实现损失科目");
        Set(r.RealizedLossesAccount, () => c.RealizedLossesAccId, v => c.RealizedLossesAccId = v, "已实现损失科目");
        return c;
    }

    /// Saves rates; each saved row gets 更新时间 (now, UTC) and 来源 (手工 unless the automatic rate update saves it).
    public static List<ExchRate> PutRates(BcMaster m, string code, List<ExchRateReq> rows, RateSource source = RateSource.Manual)
    {
        var cur = m.Currencies.FirstOrDefault(c => c.Code == code) ?? throw new ArgumentException($"找不到币种：{code}");
        foreach (var x in rows)
        {
            if (x.Rate <= 0 || x.AdjustmentRate <= 0) throw new ArgumentException("汇率要大于 0");
            var old = m.ExchRates.FirstOrDefault(y => y.Currency == code && y.StartingDate == x.StartingDate);
            m.ExchRates.RemoveAll(y => y.Currency == code && y.StartingDate == x.StartingDate);
            m.ExchRates.Add(new ExchRate { CurrencyId = cur.Id, Currency = code, StartingDate = x.StartingDate, Rate = x.Rate, AdjustmentRate = x.AdjustmentRate ?? x.Rate,
                UpdatedAtUtc = DateTime.UtcNow, Source = source });
            m.Log("货币汇率", $"{code} {x.StartingDate:yyyy-MM-dd}", "汇率", old?.Rate.ToString("0.######"), $"{x.Rate:0.######}（调整 {x.AdjustmentRate ?? x.Rate:0.######}）",
                old == null ? "新增" : "修改");
            m.Log("货币汇率", $"{code} {x.StartingDate:yyyy-MM-dd}", "来源", old?.Source.Text(), source.Text(), old == null ? "新增" : "修改");
        }
        m.ExchRates.Sort((a, b) => a.Currency != b.Currency ? string.CompareOrdinal(a.Currency, b.Currency) : a.StartingDate.CompareTo(b.StartingDate));
        return m.ExchRates.Where(x => x.Currency == code).ToList();
    }

    public static PaymentTerms PutPaymentTerms(BcMaster m, string code, PaymentTermsReq r)
    {
        DateFormula.Check(r.DueDateCalculation); DateFormula.Check(r.DiscountDateCalculation);
        if (r.DiscountPercent < 0 || r.DiscountPercent >= 100) throw new ArgumentException("折扣 % 要在 0 ~ 100");
        if (r.DiscountPercent != 0) m.RequireTradeFeature(TradeFeature.PaymentDiscount, $"付款条件 {code} 不能设折扣");
        var t = m.PaymentTermsList.FirstOrDefault(x => x.Code == code);
        var isNew = t == null;
        if (t == null) m.PaymentTermsList.Add(t = new PaymentTerms { Id = m.NextId(), Code = code });
        var before = $"{t.DueDateCalc} / {t.DiscountDateCalc} / {t.DiscountPct:0.##}%";
        t.Description = r.Description ?? t.Description; t.DueDateCalc = r.DueDateCalculation ?? ""; t.DiscountDateCalc = r.DiscountDateCalculation ?? ""; t.DiscountPct = r.DiscountPercent;
        m.Log("付款条件", code, "到期日 / 折扣日期 / 折扣 %", isNew ? null : before, $"{t.DueDateCalc} / {t.DiscountDateCalc} / {t.DiscountPct:0.##}%", isNew ? "新增" : "修改");
        return t;
    }

    public static ReminderTerms PutReminderTerms(BcMaster m, string code, ReminderTermsReq r)
    {
        foreach (var l in r.Levels) { DateFormula.Check(l.GracePeriod); DateFormula.Check(l.DueDateCalc); }
        if (r.Levels.Count == 0) throw new ArgumentException("催款条件至少要有一个级别");
        var t = m.ReminderTermsList.FirstOrDefault(x => x.Code == code);
        var isNew = t == null;
        if (t == null) m.ReminderTermsList.Add(t = new ReminderTerms { Id = m.NextId(), Code = code });
        t.Description = r.Description ?? t.Description; t.MaxReminders = r.MaxReminders;
        t.Levels = r.Levels.Select((l, i) => new ReminderLevel { No = i + 1, GracePeriod = l.GracePeriod, DueDateCalc = l.DueDateCalc ?? "", AdditionalFee = l.AdditionalFee }).ToList();
        m.Log("催款条件", code, "级别", null, string.Join("；", t.Levels.Select(l => $"{l.No}：宽限 {l.GracePeriod} 附加费 {l.AdditionalFee:N2}")), isNew ? "新增" : "修改");
        return t;
    }

    public static FinChargeTerms PutFinChargeTerms(BcMaster m, string code, FinChargeTermsReq r)
    {
        DateFormula.Check(r.GracePeriod); DateFormula.Check(r.DueDateCalc);
        if (r.InterestPeriodDays <= 0) throw new ArgumentException("利息期间（天）要大于 0");
        var t = m.FinChargeTermsList.FirstOrDefault(x => x.Code == code);
        var isNew = t == null;
        if (t == null) m.FinChargeTermsList.Add(t = new FinChargeTerms { Id = m.NextId(), Code = code });
        t.Description = r.Description ?? t.Description; t.InterestRatePct = r.InterestRate; t.InterestPeriodDays = r.InterestPeriodDays;
        t.GracePeriod = r.GracePeriod ?? ""; t.AdditionalFee = r.AdditionalFee; t.MinimumAmount = r.MinimumAmount; t.DueDateCalc = r.DueDateCalc ?? "";
        m.Log("财务费用条件", code, "利率", null, $"{t.InterestRatePct:0.##}% / {t.InterestPeriodDays} 天", isNew ? "新增" : "修改");
        return t;
    }

    public static void SetTolerance(BcMaster m, PaymentToleranceReq r)
    {
        if (r.Percent is { } and not 0 || r.MaxAmount is { } and not 0) m.RequireTradeFeature(TradeFeature.PaymentTolerance, "付款容差只能是 0");
        if (r.Percent is { } p) { m.Log("总账设置", "总账设置", "付款容差 %", m.PaymentTolerancePct.ToString("0.##"), p.ToString("0.##")); m.PaymentTolerancePct = p; }
        if (r.MaxAmount is { } a) { m.Log("总账设置", "总账设置", "最大付款容差金额", m.MaxPaymentTolerance.ToString("N2"), a.ToString("N2")); m.MaxPaymentTolerance = a; }
    }

    public static PartyGroup PutGroup(BcMaster m, bool customer, PartyGroupFullReq r)
    {
        var list = customer ? m.CustomerGroups : m.VendorGroups;
        var g = GlOps.PutPartyGroup(m, list, new PartyGroupReq(r.Code, r.Account));
        var table = customer ? "客户过账组" : "供应商过账组";
        void Set(string? code, Func<int> get, Action<int> set, string field)
        {
            if (code == null) return;
            var old = get(); set(Acc(m, code));
            m.Log(table, g.Code, field, m.Code(old), m.Code(get()));
        }
        Set(r.PaymentDiscDebit, () => g.PmtDiscDebitAccId, v => g.PmtDiscDebitAccId = v, "付款折扣借方科目");
        Set(r.PaymentDiscCredit, () => g.PmtDiscCreditAccId, v => g.PmtDiscCreditAccId = v, "付款折扣贷方科目");
        Set(r.PaymentToleranceDebit, () => g.PmtTolDebitAccId, v => g.PmtTolDebitAccId = v, "付款容差借方科目");
        Set(r.PaymentToleranceCredit, () => g.PmtTolCreditAccId, v => g.PmtTolCreditAccId = v, "付款容差贷方科目");
        Set(r.InterestAccount, () => g.InterestAccId, v => g.InterestAccId = v, "利息科目");
        Set(r.AdditionalFeeAccount, () => g.AddFeeAccId, v => g.AddFeeAccId = v, "附加费科目");
        Set(r.InvoiceRoundingAccount, () => g.InvRoundingAccId, v => g.InvRoundingAccId = v, "发票舍入科目");
        return g;
    }

    public static Contact SetFinance(BcMaster m, Contact c, PartyFinanceReq r)
    {
        if (r.CurrencyCode != null)
        {
            if (r.CurrencyCode != "" && m.Currencies.All(x => x.Code != r.CurrencyCode)) throw new ArgumentException($"找不到币种：{r.CurrencyCode}");
            m.CheckCurrency(r.CurrencyCode, $"往来方 {c.Name} ");
            m.Log("往来方", c.Name, "币种", c.Currency == "" ? null : c.Currency, r.CurrencyCode == "" ? null : r.CurrencyCode); c.Currency = r.CurrencyCode;
        }
        if (r.PaymentTermsCode != null)
        {
            if (r.PaymentTermsCode != "" && m.PaymentTermsList.All(x => x.Code != r.PaymentTermsCode)) throw new ArgumentException($"找不到付款条件：{r.PaymentTermsCode}");
            m.Log("往来方", c.Name, "付款条件", c.PaymentTerms == "" ? null : c.PaymentTerms, r.PaymentTermsCode == "" ? null : r.PaymentTermsCode); c.PaymentTerms = r.PaymentTermsCode;
        }
        if (r.ReminderTermsCode != null)
        {
            if (r.ReminderTermsCode != "" && m.ReminderTermsList.All(x => x.Code != r.ReminderTermsCode)) throw new ArgumentException($"找不到催款条件：{r.ReminderTermsCode}");
            m.Log("往来方", c.Name, "催款条件", c.ReminderTerms == "" ? null : c.ReminderTerms, r.ReminderTermsCode == "" ? null : r.ReminderTermsCode); c.ReminderTerms = r.ReminderTermsCode;
        }
        if (r.FinChargeTermsCode != null)
        {
            if (r.FinChargeTermsCode != "" && m.FinChargeTermsList.All(x => x.Code != r.FinChargeTermsCode)) throw new ArgumentException($"找不到财务费用条件：{r.FinChargeTermsCode}");
            m.Log("往来方", c.Name, "财务费用条件", c.FinChargeTerms == "" ? null : c.FinChargeTerms, r.FinChargeTermsCode == "" ? null : r.FinChargeTermsCode); c.FinChargeTerms = r.FinChargeTermsCode;
        }
        if (r.CreditLimit is { } cl) { m.Log("往来方", c.Name, "信用额度（本位币）", c.CreditLimit == 0 ? null : c.CreditLimit.ToString("N2"), cl.ToString("N2")); c.CreditLimit = cl; }
        if (r.ApplicationMethod != null)
        {
            var oldest = r.ApplicationMethod switch
            {
                "manual" or "手动" => false, "apply-to-oldest" or "核销到最早" => true,
                _ => throw new ArgumentException($"核销方法看不懂：{r.ApplicationMethod}（manual / apply-to-oldest）")
            };
            m.Log("往来方", c.Name, "核销方法", c.ApplyToOldest ? "核销到最早" : "手动", oldest ? "核销到最早" : "手动"); c.ApplyToOldest = oldest;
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
        m.Log("银行账户过账组", g.Code, "总账科目", m.Code(old), m.Code(g.AccountId), isNew ? "新增" : "修改");
        foreach (var b in m.BankAccounts.Where(b => b.PostingGroupId == g.Id || b.PostingGroup == g.Code))
        {
            b.PostingGroupId = g.Id;
            b.AccountId = g.AccountId;
        }
        return g;
    }

    /// 银行账户卡片: create or change. The G/L account comes from the posting group; the currency can't change once it has entries.
    public static BankAccount PutBank(GlBook gl, string code, BankReq r)
    {
        var m = gl.M;
        var b = m.BankAccounts.FirstOrDefault(x => x.Code == code);
        var isNew = b == null;
        // 多币种 (往来与购销功能开关) first, before anything changes.
        if (r.CurrencyCode != null) m.CheckCurrency(r.CurrencyCode, $"银行账户 {code} ");
        if (b == null)
        {
            if (r.PostingGroup == null) throw new ArgumentException("新银行账户要填银行账户过账组（postingGroup）");
            m.BankAccounts.Add(b = new BankAccount { Id = m.NextId(), Code = code, Name = code });
        }
        if (r.Name != null) b.Name = r.Name;
        if (r.BankAccountNo != null) b.BankAccountNo = r.BankAccountNo;
        if (r.CurrencyCode != null && r.CurrencyCode != b.Currency)
        {
            if (gl.BankEntries.Any(e => e.BankAccountId == b.Id)) throw new ArgumentException($"银行账户 {b.Code} 已经有分录，不能改币种");
            Currency? cur = null;
            if (r.CurrencyCode != "")
                cur = m.Currencies.FirstOrDefault(x => x.Code == r.CurrencyCode) ?? throw new ArgumentException($"找不到币种：{r.CurrencyCode}");
            m.Log("银行账户", b.Code, "币种", b.Currency == "" ? null : b.Currency, r.CurrencyCode == "" ? null : r.CurrencyCode, isNew ? "新增" : "修改");
            b.CurrencyId = cur?.Id;
            b.Currency = r.CurrencyCode;
        }
        if (r.PostingGroup != null)
        {
            var g = m.BankGroups.FirstOrDefault(x => x.Code == r.PostingGroup) ?? throw new ArgumentException($"找不到银行账户过账组：{r.PostingGroup}");
            m.Log("银行账户", b.Code, "银行账户过账组", isNew || b.PostingGroup == "" ? null : b.PostingGroup, g.Code, isNew ? "新增" : "修改");
            b.PostingGroupId = g.Id; b.PostingGroup = g.Code; b.AccountId = g.AccountId;
        }
        return b;
    }

    /// Safely rename a bank account's user-facing Code without changing its immutable system Id or breaking ledger / reconciliation links.
    public static BankAccount RenameBankCode(GlBook gl, int id, string newCode)
    {
        var b = GlOps.RenameCode(gl.M, gl.M.BankAccounts, id, newCode, "银行账户");
        foreach (var e in gl.BankEntries.Where(x => x.BankAccountId == id)) e.Bank = b.Code;
        foreach (var r in gl.BankRecs.Where(x => x.BankAccountId == id)) r.Bank = b.Code;
        return b;
    }
}
