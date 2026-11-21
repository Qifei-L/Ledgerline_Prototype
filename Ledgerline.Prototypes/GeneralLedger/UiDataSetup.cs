namespace Ledgerline.Prototypes.GeneralLedger;

// 设置's read-only sources: the 总账设置 card (general-ledger-setup), 币种间核销 (currency-application), dimension-values (the two
// dimensions 部门 / 项目 and the values in use), and setup-codes?table= (the code lookups; the base is UiDataVendorCard.cs, the item
// card and WHT add theirs).
public static partial class UiData
{
    public static void RegisterSetup()
    {
        Sources["general-ledger-setup"] = (gl, q) => R(("record", GlSetupRecord(gl)));
        Sources["currency-application"] = (gl, q) => CurrencyApplOut(gl);
        Sources["dimension-values"] = DimensionValueRows;
    }

    /// setup-codes?table=: the setup modules' tables, then the earlier lookups (the vendor card's base, the item card's).
    public static void RegisterSetupCodes()
    {
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => MoreSetupCodes(gl, q) ?? SetupCodes2(gl, q) ?? codes(gl, q);
    }

    static object DimensionValueRows(GlBook gl, IQueryCollection q)
    {
        var dim = Str(q, "dimension");
        var acc = new Dictionary<(string, string), (int Entries, int Defaults)>();
        void Add(string d, string? v, bool entry)
        {
            if (string.IsNullOrEmpty(v)) return;
            var c = acc.GetValueOrDefault((d, v));
            acc[(d, v)] = entry ? (c.Entries + 1, c.Defaults) : (c.Entries, c.Defaults + 1);
        }
        foreach (var e in gl.Entries) { Add("部门", e.Dept, true); Add("项目", e.Project, true); }
        foreach (var i in gl.Info.Values) { Add("部门", i.Dept, false); Add("项目", i.Project, false); }
        foreach (var x in gl.ItemDims.Values.Concat(gl.ContactDims.Values)) { Add("部门", x.Dept, false); Add("项目", x.Project, false); }
        var rows = acc.Where(kv => dim == null || kv.Key.Item1 == dim).OrderBy(kv => kv.Key.Item1).ThenBy(kv => kv.Key.Item2, StringComparer.Ordinal)
            .Select(kv => R(("dimension", kv.Key.Item1), ("dimensionCode", kv.Key.Item1 == "部门" ? "DEPT" : "PROJECT"), ("code", kv.Key.Item2),
                ("entries", kv.Value.Entries), ("defaults", kv.Value.Defaults)));
        return List(rows, q, ["dimension", "code"]);
    }

    // ---------- lookups ----------

    static object? SetupCodes2(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)>? rows = Str(q, "table") switch
        {
            "reminder-terms" => m.ReminderTermsList.Select(x => (x.Code, x.Description)),
            "fin-charge-terms" => m.FinChargeTermsList.Select(x => (x.Code, x.Description)),
            "bank-posting-groups" => m.BankGroups.Select(x => (x.Code, $"{x.Code} → {m.Code(x.AccountId)}")),
            "source-codes" => m.SourceCodes.Select(x => (x.Code, x.Description)),
            "reason-codes" => m.ReasonCodes.Select(x => (x.Code, x.Description)),
            "all-locations" => m.Locations.Select(x => (x.Name, x.Name)),
            "default-dim-targets" => Str(q, "type") switch
            {
                "客户" => m.Contacts.Where(c => c.IsCustomer).Select(c => (c.Cust.No, c.Name)),
                "供应商" => m.Contacts.Where(c => c.IsVendor).Select(c => (c.Vend.No, c.Name)),
                "商品" => m.Items.Select(i => (i.No, i.Name)),
                _ => m.Accounts.Where(a => gl.InfoOf(a.Id).Type == AccType.Posting).OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => (a.Code, a.Name)),
            },
            _ => null
        };
        return rows == null ? null : List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : x.Label))), q, ["code", "label"]);
    }

    static Row GlSetupRecord(GlBook gl)
    {
        var m = gl.M;
        var re = gl.RetainedEarningsIdOrZero();
        return R(("allowPostingFrom", D(gl.AllowFrom)), ("allowPostingTo", D(gl.AllowTo)),
            ("retainedEarningsAccount", m.Code(re)), ("retainedEarningsAccountName", m.Acc(re)?.Name),
            ("lcyCode", m.Company.Currency), ("amountDecimals", m.Company.AmountDecimals),
            ("amountRoundingPrecision", 1m / (decimal)Math.Pow(10, m.Company.AmountDecimals)),
            ("additionalReportingCurrency", Nz(m.AddReportingCurrency)),
            ("showReversed", YN(gl.ShowReversed)), ("correctionDefault", YN(gl.CorrectionDefault)),
            ("vatRounding", m.Vat.Rounding), ("maxVatDifference", m.Vat.MaxVatDifference), ("useVatDate", YN(m.Vat.UseVatDate)),
            ("vatSettlementAccount", m.Code(m.Vat.SettlementAccountId)), ("vatSettlementAccountName", m.Acc(m.Vat.SettlementAccountId)?.Name),
            ("paymentTolerancePct", m.PaymentTolerancePct), ("maxPaymentTolerance", m.MaxPaymentTolerance),
            ("applnRoundingPrecision", m.ApplnRoundingPrecision), ("lcyEmuCurrency", YN(m.LcyEmuCurrency)),
            ("glEntries", gl.Entries.Count), ("workDate", D(gl.WorkDate)));
    }

    static Row CurrencyApplOut(GlBook gl)
    {
        var m = gl.M;
        var rec = R(("salesApplnBetweenCurrencies", GlBook.ApplnBetweenText(m.SalesApplnBetweenCurrencies)),
            ("purchApplnBetweenCurrencies", GlBook.ApplnBetweenText(m.PurchApplnBetweenCurrencies)),
            ("lcyCode", m.Company.Currency), ("lcyEmuCurrency", YN(m.LcyEmuCurrency)), ("applnRoundingPrecision", m.ApplnRoundingPrecision));
        var lines = m.Currencies.Select(c => R(("code", c.Code), ("description", c.Description), ("emuCurrency", YN(c.EmuCurrency)),
            ("applnRoundingPrecision", c.ApplnRoundingPrecision))).ToList();
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    // ---------- lookups ----------

    static object? MoreSetupCodes(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)>? rows = Str(q, "table") switch
        {
            "gl-accounts" => m.Accounts.Where(a => gl.InfoOf(a.Id).Type == AccType.Posting).OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => (a.Code, a.Name)),
            "locations" => m.Locations.Where(l => !l.UseAsInTransit).Select(l => (l.Name, l.Name)),
            "vendor-posting-groups" => m.VendorGroups.Select(g => (g.Code, $"{g.Code} → {m.Code(g.AccountId)}")),
            "customer-posting-groups" => m.CustomerGroups.Select(g => (g.Code, $"{g.Code} → {m.Code(g.AccountId)}")),
            "bank-accounts" => m.BankAccounts.Select(b => (b.Code, b.Name)),
            _ => null
        };
        return rows == null ? null : List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : x.Label))), q, ["code", "label"]);
    }
}
