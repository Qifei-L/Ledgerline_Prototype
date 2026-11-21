using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// More 设置 pages of the desktop (the ones only the old web UI had), on the editable-list pattern of UiSetupPages.cs
// (SetupTable: keyed rows, 新建 = a pending line until its deciding field is filled, update one field, delete; refusals by field).
//
//   source / write general-ledger-setup        card, key {}: allowPostingFrom/To, retainedEarningsAccount, lcyCode, amountDecimals,
//                                               showReversed, correctionDefault, maxVatDifference, useVatDate, vatSettlementAccount,
//                                               paymentTolerancePct, maxPaymentTolerance, applnRoundingPrecision, lcyEmuCurrency
//                                               (additionalReportingCurrency, vatRounding: read-only)
//   source / write currency-application        card, key {}: salesApplnBetweenCurrencies, purchApplnBetweenCurrencies (无 / 欧洲货币联盟 / 全部)
//   source / write source-codes, reason-codes, shipment-methods, countries, languages   key { id = code }
//   source / write payment-terms, fin-charge-terms, reminder-terms, bank-posting-groups, salespeople, payment-methods,
//                  setup-locations              key { id = code }
//   source / write reminder-levels              key { id = "<terms>|<level no.>" }, params { terms }
//   source / write default-dimensions           key { id = "<科目|客户|供应商|商品>|<no.>" }
//   source dimension-values                     read-only: the two dimensions (部门, 项目) and the values in use
//   setup-codes?table= gains reminder-terms, fin-charge-terms, bank-posting-groups, source-codes, reason-codes, default-dim-types.
//
// Dimensions: the prototype has two fixed dimensions (部门 / 项目) with free-text values and default values per G/L account
// (AccInfo), item (GlBook.ItemDims) and customer / vendor (GlBook.ContactDims, one per contact: a contact that is both shares them),
// plus value posting rules on contacts (Contact.DimRules). There is no Dimension or Dimension Value table, so only the default
// dimensions are editable; dimension-values lists what is in use.
public static partial class UiData
{
    public static void RegisterSetupPages2()
    {
        SetupTable[] tables =
        [
            new CodeTable("source-codes", "来源代码", m => m.SourceCodes, SourceCodeUsage, SourceCodeFixed),
            new CodeTable("reason-codes", "原因代码", m => m.ReasonCodes, ReasonCodeUsage, null),
            new CodeTable("shipment-methods", "运输方式", m => m.ShipmentMethods,
                (gl, c) => gl.M.Contacts.Count(x => x.Cust.ShipmentMethod == c || x.Vend.ShipmentMethod == c), null),
            new CodeTable("countries", "国家/地区", m => m.Countries,
                (gl, c) => gl.M.Contacts.Count(x => x.Country == c) + (gl.M.Company.Country == c ? 1 : 0), null),
            new CodeTable("languages", "语言", m => m.Languages, (gl, c) => gl.M.Contacts.Count(x => x.Language == c), null),
            new PaymentTermsTable(), new FinChargeTermsTable(), new ReminderTermsTable(), new ReminderLevelTable(),
            new BankGroupTable(), new SalespersonTable(), new PaymentMethodTable(), new LocationTable(), new DefaultDimTable(),
        ];
        foreach (var t in tables)
        {
            Sources[t.Name] = (gl, q) => List(AllRows(t, gl, t.ParamKey == null ? null : Str(q, t.ParamKey)), q, t.Search);
            UiWrite.Writes[t.Name] = (gl, r) => Write(t, gl, r);
        }
        Sources["general-ledger-setup"] = (gl, q) => R(("record", GlSetupRecord(gl)));
        UiWrite.Writes["general-ledger-setup"] = GlSetupWrite;
        Sources["currency-application"] = (gl, q) => CurrencyApplOut(gl);
        UiWrite.Writes["currency-application"] = CurrencyApplWrite;
        Sources["dimension-values"] = DimensionValueRows;
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => SetupCodes2(gl, q) ?? codes(gl, q);
    }

    static string? Nz(string s) => s == "" ? null : s;
    static string YN(bool b) => b ? "是" : "否";

    static void CheckCode(string code, string what)
    {
        var of = what.EndsWith("代码") ? what : what + "代码";
        if (code == "") throw new ArgumentException($"{of}不能为空");
        if (code.Contains('|')) throw new ArgumentException($"{of}不能含 |");
        if (code.Length > 20) throw new ArgumentException($"{of}最长 20 个字符");
    }

    static string Formula(string value)
    {
        var f = value.Trim().ToUpperInvariant();
        DateFormula.Check(f);
        return f;
    }

    // =====================================================================================================
    // 总账设置 (General Ledger Setup), a card
    // =====================================================================================================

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

    static readonly string[] GlSetupFields =
    [
        "allowPostingFrom", "allowPostingTo", "retainedEarningsAccount", "lcyCode", "amountDecimals", "showReversed", "correctionDefault",
        "maxVatDifference", "useVatDate", "vatSettlementAccount", "paymentTolerancePct", "maxPaymentTolerance", "applnRoundingPrecision", "lcyEmuCurrency",
    ];

    static object GlSetupWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        if (r.Op is not (null or "update")) throw new UiFieldException("op", "总账设置只有一条记录：只能修改（BC：General Ledger Setup 是单记录表）");
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
        {
            if (!GlSetupFields.Contains(k))
                throw new UiFieldException(k, k switch
                {
                    "additionalReportingCurrency" => "附加报告币种用处理作业「调整附加报告币种」设置（它要折算以前的分录）",
                    "vatRounding" => "增值税舍入固定为 0.01、四舍五入，不能改（原型）",
                    _ => $"总账设置上没有这个可改的字段：{k}"
                });
            OnField(k, () => { SetGlSetup(gl, k, v.Str(k) ?? ""); return 0; });
        }
        return (object)R(("record", GlSetupRecord(gl)));
    });

    static void SetGlSetup(GlBook gl, string k, string s)
    {
        var m = gl.M;
        DateTime Day() => DateTime.TryParse(s, out var d) ? d.Date : throw new ArgumentException(s == "" ? "原型要求填一个日期（BC 留空 = 不限）" : $"日期看不懂：{s}");
        switch (k)
        {
            case "allowPostingFrom":
            {
                var d = Day();
                if (d > gl.AllowTo) throw new ArgumentException($"允许过账从 {d:yyyy-MM-dd} 不能晚于允许过账到 {gl.AllowTo:yyyy-MM-dd}");
                GlOps.SetPeriod(gl, new PeriodReq(d, null));
                break;
            }
            case "allowPostingTo":
            {
                var d = Day();
                if (d < gl.AllowFrom) throw new ArgumentException($"允许过账到 {d:yyyy-MM-dd} 不能早于允许过账从 {gl.AllowFrom:yyyy-MM-dd}");
                GlOps.SetPeriod(gl, new PeriodReq(null, d));
                break;
            }
            case "retainedEarningsAccount":
            {
                if (s == "") throw new ArgumentException("留存收益科目不能为空（结转损益要用它）");
                var id = PostingAcc(gl, s);
                if (gl.InfoOf(id).IncomeStatement) throw new ArgumentException($"{s} 是损益类科目：留存收益科目要是资产负债类科目（BC：Retained Earnings Acc. 必须是资产负债表科目）");
                m.Log("总账设置", "总账设置", "留存收益科目", m.Code(gl.RetainedEarningsIdOrZero()), s);
                m.RetainedEarningsAcc = s;
                break;
            }
            case "lcyCode":
            {
                var c = s.ToUpperInvariant();
                if (c == "") throw new ArgumentException("本位币代码不能为空");
                if (c == m.Company.Currency) break;
                if (m.Currencies.Any(x => x.Code == c)) throw new ArgumentException($"币种表里已有 {c}：本位币不能同时是外币（先删掉币种 {c}）");
                if (gl.Entries.Count > 0) throw new ArgumentException($"已有 {gl.Entries.Count} 条总账分录，不能再改本位币（原型；BC 改本位币要先处理所有金额）");
                m.Log("总账设置", "总账设置", "本位币代码", m.Company.Currency, c);
                m.Company.Currency = c;
                break;
            }
            case "amountDecimals":
            {
                var n = Num(s);
                if (n != Math.Floor(n) || n < 0 || n > 4) throw new ArgumentException("金额小数位要是 0 ~ 4 的整数");
                if ((int)n == m.Company.AmountDecimals) break;
                if (gl.Entries.Count > 0) throw new ArgumentException($"已有 {gl.Entries.Count} 条总账分录，不能再改金额小数位（原型：已过账金额按原精度舍入）");
                m.Log("总账设置", "总账设置", "金额小数位", m.Company.AmountDecimals.ToString(), ((int)n).ToString());
                m.Company.AmountDecimals = (int)n;
                Money.Decimals = (int)n;
                break;
            }
            case "showReversed":
            {
                var b = YesNo(s);
                m.Log("总账设置", "总账设置", "显示已冲销分录", YN(gl.ShowReversed), YN(b));
                gl.ShowReversed = b;
                break;
            }
            case "correctionDefault":
            {
                var b = YesNo(s);
                m.Log("总账设置", "总账设置", "冲销默认更正（红字）", YN(gl.CorrectionDefault), YN(b));
                gl.CorrectionDefault = b;
                break;
            }
            case "maxVatDifference":
            {
                var d = Num(s);
                if (d < 0) throw new ArgumentException("最大增值税差额不能小于 0");
                GlOps.SetVatSettings(m, new VatSettingsReq(MaxVatDifference: d));
                break;
            }
            case "useVatDate":
            {
                var b = YesNo(s);
                if (!b && m.Vat.UseVatDate && gl.Docs.Any(d => d.Posted && d.VatDate != null && d.VatDate != d.Date))
                    throw new ArgumentException("已有增值税日期不同于过账日期的已过账单据，不能关闭「使用增值税日期」");
                GlOps.SetVatSettings(m, new VatSettingsReq(UseVatDate: b));
                break;
            }
            case "vatSettlementAccount":
                if (s == "")
                {
                    m.Log("总账设置", "总账设置", "增值税结算科目", m.Code(m.Vat.SettlementAccountId), null);
                    m.Vat.SettlementAccountId = 0;
                }
                else { PostingAcc(gl, s); GlOps.SetVatSettings(m, new VatSettingsReq(SettlementAccount: s)); }
                break;
            case "paymentTolerancePct":
            {
                var p = Num(s);
                if (p < 0 || p > 100) throw new ArgumentException("付款容差 % 要在 0 ~ 100");
                FinanceOps.SetTolerance(m, new PaymentToleranceReq(Percent: p));
                break;
            }
            case "maxPaymentTolerance":
            {
                var a = Num(s);
                if (a < 0) throw new ArgumentException("最大付款容差金额不能小于 0");
                FinanceOps.SetTolerance(m, new PaymentToleranceReq(MaxAmount: a));
                break;
            }
            case "applnRoundingPrecision":
            {
                var p = Num(s);
                if (p < 0) throw new ArgumentException("核销舍入精度不能小于 0");
                m.Log("总账设置", "总账设置", "核销舍入精度", m.ApplnRoundingPrecision.ToString("0.#####"), p.ToString("0.#####"));
                m.ApplnRoundingPrecision = p;
                break;
            }
            case "lcyEmuCurrency":
            {
                var b = YesNo(s);
                m.Log("总账设置", "总账设置", "欧洲货币联盟货币", YN(m.LcyEmuCurrency), YN(b));
                m.LcyEmuCurrency = b;
                break;
            }
        }
    }

    // =====================================================================================================
    // 币种间核销 (Appln. between Currencies of Sales & Receivables Setup / Purchases & Payables Setup), a card
    // =====================================================================================================

    static ApplnBetweenCurrencies ParseAppln(string s) => s switch
    {
        "无" or "none" or "" => ApplnBetweenCurrencies.None, "欧洲货币联盟" or "emu" => ApplnBetweenCurrencies.Emu, "全部" or "all" => ApplnBetweenCurrencies.All,
        _ => throw new ArgumentException($"币种间核销看不懂：{s}（无 / 欧洲货币联盟 / 全部）")
    };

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

    static object CurrencyApplWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        if (r.Op is not (null or "update")) throw new UiFieldException("op", "只能修改（销售和应收设置 / 采购和应付设置是单记录表）");
        var m = gl.M;
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
            OnField(k, () =>
            {
                if (k is not ("salesApplnBetweenCurrencies" or "purchApplnBetweenCurrencies"))
                    throw new ArgumentException($"这里只能改币种间核销（{k} 在总账设置或币种卡片上改）");
                var x = ParseAppln(v.Str(k) ?? "");
                switch (k)
                {
                    case "salesApplnBetweenCurrencies":
                        m.Log("销售和应收设置", "销售和应收设置", "币种间核销", GlBook.ApplnBetweenText(m.SalesApplnBetweenCurrencies), GlBook.ApplnBetweenText(x));
                        m.SalesApplnBetweenCurrencies = x; break;
                    case "purchApplnBetweenCurrencies":
                        m.Log("采购和应付设置", "采购和应付设置", "币种间核销", GlBook.ApplnBetweenText(m.PurchApplnBetweenCurrencies), GlBook.ApplnBetweenText(x));
                        m.PurchApplnBetweenCurrencies = x; break;
                }
                return 0;
            });
        return (object)CurrencyApplOut(gl);
    });

    // =====================================================================================================
    // Code + description tables: 来源代码, 原因代码, 运输方式, 国家/地区, 语言
    // =====================================================================================================

    static int SourceCodeUsage(GlBook gl, string c) =>
        gl.Registers.Count(x => x.SourceCode == c) + gl.Entries.Count(x => x.SourceCode == c) + gl.Iles.Count(x => x.SourceCode == c) + gl.Values.Count(x => x.SourceCode == c);

    static int ReasonCodeUsage(GlBook gl, string c) =>
        gl.Entries.Count(x => x.ReasonCode == c) + gl.Docs.Count(x => x.ReasonCode == c) + gl.Batches.Sum(b => b.Lines.Count(l => l.ReasonCode == c));

    static HashSet<string>? _fixedSource;
    /// The codes the posting code writes itself (BC: Source Code Setup): every company starts with them.
    static bool SourceCodeFixed(string c) => (_fixedSource ??= BcMaster.Basic([("1002", "x")], "b").SourceCodes.Select(x => x.Code).ToHashSet()).Contains(c);

    sealed class CodeTable(string name, string title, Func<BcMaster, List<GroupCode>> list, Func<GlBook, string, int> usage, Func<string, bool>? isFixed) : SetupTable
    {
        public override string Name => name;
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];

        GroupCode Find(GlBook gl, string id) => list(gl.M).FirstOrDefault(g => g.Code == id) ?? throw new ArgumentException($"没有{title}：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => list(gl.M).Select(g => R(("id", g.Code), ("code", g.Code), ("description", g.Description),
            ("used", usage(gl, g.Code)), ("fixed", isFixed?.Invoke(g.Code) == true ? "系统" : null)));

        string Norm(string code) => name is "source-codes" or "reason-codes" or "countries" or "languages" or "shipment-methods" ? code.ToUpperInvariant() : code;

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = Norm(v.GetValueOrDefault("code") ?? "");
            CheckCode(code, title);
            if (list(gl.M).Any(g => g.Code == code)) throw new ArgumentException($"已经有{title} {code}");
            list(gl.M).Add(new GroupCode { Code = code });
            gl.M.Log(title, code, "代码", null, code, "新增");
            return code;
        }

        void CheckInUse(GlBook gl, GroupCode g, string doing)
        {
            if (isFixed?.Invoke(g.Code) == true) throw new ArgumentException($"{title} {g.Code} 是过账程序直接写的代码（BC：来源代码设置），不能{doing}");
            if (usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"{title} {g.Code} 有 {n} 处在用（分录、单据、卡片），不能{doing}");
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var g = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = Norm(value);
                    if (code == g.Code) return id;
                    CheckCode(code, title);
                    if (list(gl.M).Any(x => x.Code == code)) throw new ArgumentException($"已经有{title} {code}");
                    CheckInUse(gl, g, "改代码");
                    gl.M.Log(title, g.Code, "代码", g.Code, code);
                    g.Code = code;
                    return code;
                }
                case "description":
                    gl.M.Log(title, g.Code, "说明", Nz(g.Description), Nz(value));
                    g.Description = value;
                    return id;
                default: throw new ArgumentException($"{title}上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var g = Find(gl, id);
            CheckInUse(gl, g, "删除");
            list(gl.M).Remove(g);
            gl.M.Log(title, g.Code, "代码", g.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => list(gl.M).Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 付款条件 (Payment Terms)
    // =====================================================================================================

    sealed class PaymentTermsTable : SetupTable
    {
        public override string Name => "payment-terms";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];
        public override string[] Order => ["dueDateCalculation", "discountDateCalculation", "discountPct", "description"];

        /// Cards and unposted documents that carry the code (posted documents and entries keep the dates it gave).
        static int Usage(GlBook gl, string c) =>
            gl.M.Contacts.Count(x => x.PaymentTerms == c) + gl.PurchDrafts.Count(d => d.PaymentTerms == c) + gl.SalesDrafts.Count(d => d.PaymentTerms == c);
        static int Posted(GlBook gl, string c) => gl.Docs.Count(d => d.PaymentTerms == c);

        static PaymentTerms Find(GlBook gl, string id) => gl.M.PaymentTermsList.FirstOrDefault(t => t.Code == id) ?? throw new ArgumentException($"没有付款条件：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param)
        {
            var today = gl.WorkDate;
            return gl.M.PaymentTermsList.Select(t => R(("id", t.Code), ("code", t.Code), ("description", t.Description), ("dueDateCalculation", Nz(t.DueDateCalc)),
                ("discountDateCalculation", Nz(t.DiscountDateCalc)), ("discountPct", t.DiscountPct),
                ("exampleDueDate", D(DateFormula.Calc(t.DueDateCalc, today))), ("exampleDiscountDate", t.DiscountDateCalc == "" ? null : D(DateFormula.Calc(t.DiscountDateCalc, today))),
                ("used", Usage(gl, t.Code)), ("posted", Posted(gl, t.Code))));
        }

        static void Put(GlBook gl, PaymentTerms t, string? due = null, string? disc = null, decimal? pct = null, string? desc = null) =>
            FinanceOps.PutPaymentTerms(gl.M, t.Code, new PaymentTermsReq(desc ?? t.Description, due ?? t.DueDateCalc, disc ?? t.DiscountDateCalc, pct ?? t.DiscountPct));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").ToUpperInvariant();
            CheckCode(code, "付款条件");
            if (gl.M.PaymentTermsList.Any(t => t.Code == code)) throw new ArgumentException($"已经有付款条件 {code}");
            FinanceOps.PutPaymentTerms(gl.M, code, new PaymentTermsReq("", ""));
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var t = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = value.ToUpperInvariant();
                    if (code == t.Code) return id;
                    CheckCode(code, "付款条件");
                    if (gl.M.PaymentTermsList.Any(x => x.Code == code)) throw new ArgumentException($"已经有付款条件 {code}");
                    if (Usage(gl, t.Code) + Posted(gl, t.Code) is > 0 and var n) throw new ArgumentException($"付款条件 {t.Code} 有 {n} 张卡片或单据在用，原型不改它的代码");
                    gl.M.Log("付款条件", t.Code, "代码", t.Code, code);
                    t.Code = code;
                    return code;
                }
                case "description": Put(gl, t, desc: value); break;
                case "dueDateCalculation": Put(gl, t, due: Formula(value)); break;
                case "discountDateCalculation":
                {
                    var f = Formula(value);
                    if (f == "" && t.DiscountPct != 0) throw new ArgumentException("还有折扣 %：先把折扣 % 改成 0，再清空折扣日期计算公式");
                    Put(gl, t, disc: f);
                    break;
                }
                case "discountPct":
                {
                    var p = Num(value);
                    if (p != 0 && t.DiscountDateCalc == "") throw new ArgumentException("先填折扣日期计算公式（BC：有折扣 % 就要有折扣日期）");
                    Put(gl, t, pct: p);
                    break;
                }
                default: throw new ArgumentException($"付款条件上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var t = Find(gl, id);
            if (Usage(gl, t.Code) is > 0 and var n) throw new ArgumentException($"不能删除付款条件 {t.Code}：有 {n} 张客户 / 供应商卡片或未过账单据用它");
            gl.M.PaymentTermsList.Remove(t);
            gl.M.Log("付款条件", t.Code, "代码", t.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.PaymentTermsList.Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 财务费用条件 (Finance Charge Terms)
    // =====================================================================================================

    sealed class FinChargeTermsTable : SetupTable
    {
        public override string Name => "fin-charge-terms";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];
        public override string[] Order => ["interestPeriodDays", "interestRate", "gracePeriod", "dueDateCalculation", "additionalFee", "minimumAmount", "description"];

        static int Usage(GlBook gl, string c) => gl.M.Contacts.Count(x => x.FinChargeTerms == c) + gl.FinChargeMemos.Count(x => !x.Issued && x.Terms == c);

        static FinChargeTerms Find(GlBook gl, string id) => gl.M.FinChargeTermsList.FirstOrDefault(t => t.Code == id) ?? throw new ArgumentException($"没有财务费用条件：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.FinChargeTermsList.Select(t => R(("id", t.Code), ("code", t.Code),
            ("description", t.Description), ("interestRate", t.InterestRatePct), ("interestPeriodDays", t.InterestPeriodDays), ("gracePeriod", Nz(t.GracePeriod)),
            ("dueDateCalculation", Nz(t.DueDateCalc)), ("additionalFee", t.AdditionalFee), ("minimumAmount", t.MinimumAmount), ("used", Usage(gl, t.Code))));

        static void Put(GlBook gl, FinChargeTerms t, Func<FinChargeTermsReq, FinChargeTermsReq> change) =>
            FinanceOps.PutFinChargeTerms(gl.M, t.Code, change(new FinChargeTermsReq(t.Description, t.InterestRatePct, t.InterestPeriodDays, t.GracePeriod,
                t.AdditionalFee, t.MinimumAmount, t.DueDateCalc)));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").ToUpperInvariant();
            CheckCode(code, "财务费用条件");
            if (gl.M.FinChargeTermsList.Any(t => t.Code == code)) throw new ArgumentException($"已经有财务费用条件 {code}");
            // BC's default: 利息期间 30 天 (Interest Period (Days) must be > 0 here).
            FinanceOps.PutFinChargeTerms(gl.M, code, new FinChargeTermsReq("", 0, 30));
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var t = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = value.ToUpperInvariant();
                    if (code == t.Code) return id;
                    CheckCode(code, "财务费用条件");
                    if (gl.M.FinChargeTermsList.Any(x => x.Code == code)) throw new ArgumentException($"已经有财务费用条件 {code}");
                    if (Usage(gl, t.Code) + gl.FinChargeMemos.Count(x => x.Terms == t.Code) is > 0 and var n) throw new ArgumentException($"财务费用条件 {t.Code} 有 {n} 处在用，原型不改它的代码");
                    gl.M.Log("财务费用条件", t.Code, "代码", t.Code, code);
                    t.Code = code;
                    return code;
                }
                case "description": Put(gl, t, r => r with { Description = value }); break;
                case "interestRate":
                {
                    var p = Num(value);
                    if (p < 0 || p > 100) throw new ArgumentException("利率 % 要在 0 ~ 100");
                    Put(gl, t, r => r with { InterestRate = p });
                    break;
                }
                case "interestPeriodDays":
                {
                    var n = Num(value);
                    if (n != Math.Floor(n)) throw new ArgumentException("利息期间（天）要是整数");
                    Put(gl, t, r => r with { InterestPeriodDays = (int)n });
                    break;
                }
                case "gracePeriod": Put(gl, t, r => r with { GracePeriod = Formula(value) }); break;
                case "dueDateCalculation": Put(gl, t, r => r with { DueDateCalc = Formula(value) }); break;
                case "additionalFee":
                {
                    var a = Num(value);
                    if (a < 0) throw new ArgumentException("附加费不能小于 0");
                    Put(gl, t, r => r with { AdditionalFee = a });
                    break;
                }
                case "minimumAmount":
                {
                    var a = Num(value);
                    if (a < 0) throw new ArgumentException("最小金额不能小于 0");
                    Put(gl, t, r => r with { MinimumAmount = a });
                    break;
                }
                default: throw new ArgumentException($"财务费用条件上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var t = Find(gl, id);
            if (Usage(gl, t.Code) is > 0 and var n) throw new ArgumentException($"不能删除财务费用条件 {t.Code}：有 {n} 张客户卡片或未发出的财务费用通知单用它");
            gl.M.FinChargeTermsList.Remove(t);
            gl.M.Log("财务费用条件", t.Code, "代码", t.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.FinChargeTermsList.Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 催款条件 (Reminder Terms) and 催款级别 (Reminder Levels)
    // =====================================================================================================

    static ReminderTerms FindReminderTerms(GlBook gl, string code) =>
        gl.M.ReminderTermsList.FirstOrDefault(t => t.Code == code) ?? throw new ArgumentException($"没有催款条件：{code}");

    static string LevelsText(ReminderTerms t) => string.Join("；", t.Levels.Select(l => $"{l.No}：宽限 {Blank(l.GracePeriod)} 附加费 {l.AdditionalFee:N2}"));

    sealed class ReminderTermsTable : SetupTable
    {
        public override string Name => "reminder-terms";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];

        static int Usage(GlBook gl, string c) => gl.M.Contacts.Count(x => x.ReminderTerms == c) + gl.Reminders.Count(x => !x.Issued && x.Terms == c);

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.ReminderTermsList.Select(t => R(("id", t.Code), ("code", t.Code),
            ("description", t.Description), ("maxReminders", t.MaxReminders), ("levels", t.Levels.Count), ("levelsText", LevelsText(t)), ("used", Usage(gl, t.Code))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").ToUpperInvariant();
            CheckCode(code, "催款条件");
            if (gl.M.ReminderTermsList.Any(t => t.Code == code)) throw new ArgumentException($"已经有催款条件 {code}");
            // BC: a new terms has no levels; they are added on 催款级别 (until then 创建催款单 makes nothing for it).
            gl.M.ReminderTermsList.Add(new ReminderTerms { Code = code });
            gl.M.Log("催款条件", code, "代码", null, code, "新增");
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var t = FindReminderTerms(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = value.ToUpperInvariant();
                    if (code == t.Code) return id;
                    CheckCode(code, "催款条件");
                    if (m.ReminderTermsList.Any(x => x.Code == code)) throw new ArgumentException($"已经有催款条件 {code}");
                    if (Usage(gl, t.Code) + gl.Reminders.Count(x => x.Terms == t.Code) is > 0 and var n) throw new ArgumentException($"催款条件 {t.Code} 有 {n} 处在用，原型不改它的代码");
                    m.Log("催款条件", t.Code, "代码", t.Code, code);
                    t.Code = code;
                    return code;
                }
                case "description": m.Log("催款条件", t.Code, "说明", Nz(t.Description), Nz(value)); t.Description = value; return id;
                case "maxReminders":
                {
                    var n = Num(value);
                    if (n < 0 || n != Math.Floor(n)) throw new ArgumentException("最大催款次数要是不小于 0 的整数（0 = 不限）");
                    m.Log("催款条件", t.Code, "最大催款次数", t.MaxReminders.ToString(), ((int)n).ToString());
                    t.MaxReminders = (int)n;
                    return id;
                }
                default: throw new ArgumentException($"催款条件上没有这个字段：{field}（级别在「催款级别」里改）");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var t = FindReminderTerms(gl, id);
            if (Usage(gl, t.Code) is > 0 and var n) throw new ArgumentException($"不能删除催款条件 {t.Code}：有 {n} 张客户卡片或未发出的催款单用它");
            gl.M.ReminderTermsList.Remove(t);
            gl.M.Log("催款条件", t.Code, "代码", t.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.ReminderTermsList.Remove(FindReminderTerms(gl, id));
    }

    sealed class ReminderLevelTable : SetupTable
    {
        public override string Name => "reminder-levels";
        public override string[] Keys => [];
        public override string Deciding => "no";
        public override string? ParamKey => "terms";
        public override string[] Search => ["terms", "gracePeriod"];
        public override string[] Order => ["gracePeriod", "dueDateCalculation", "additionalFee"];

        /// A level is added at once (its number is the next one): BC numbers the levels itself.
        public override bool Ready(GlBook gl, Dictionary<string, string> v, string? param) => true;

        static (ReminderTerms T, ReminderLevel L) Find(GlBook gl, string id)
        {
            var (code, no) = Split2(id);
            var t = FindReminderTerms(gl, code);
            return (t, t.Levels.FirstOrDefault(l => l.No.ToString() == no) ?? throw new ArgumentException($"催款条件 {code} 没有级别 {no}"));
        }

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.ReminderTermsList.Where(t => param == null || t.Code == param)
            .SelectMany(t => t.Levels.Select(l => R(("id", $"{t.Code}|{l.No}"), ("terms", t.Code), ("no", l.No), ("gracePeriod", Nz(l.GracePeriod)),
                ("dueDateCalculation", Nz(l.DueDateCalc)), ("additionalFee", l.AdditionalFee),
                ("reminders", gl.Reminders.Count(r => r.Terms == t.Code && r.Level == l.No)))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var t = FindReminderTerms(gl, param ?? throw new ArgumentException("先在上面选催款条件"));
            var l = new ReminderLevel { No = t.Levels.Count + 1 };
            t.Levels.Add(l);
            gl.M.Log("催款条件", t.Code, "级别", null, l.No.ToString(), "新增");
            return $"{t.Code}|{l.No}";
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var (t, l) = Find(gl, id);
            var before = LevelsText(t);
            switch (field)
            {
                case "gracePeriod": l.GracePeriod = Formula(value); break;
                case "dueDateCalculation": l.DueDateCalc = Formula(value); break;
                case "additionalFee":
                {
                    var a = Num(value);
                    if (a < 0) throw new ArgumentException("附加费不能小于 0");
                    l.AdditionalFee = a;
                    break;
                }
                case "no" or "terms": throw new ArgumentException("级别号由系统按顺序编（BC：No.）；要换顺序就删掉后面的级别再新建");
                default: throw new ArgumentException($"催款级别上没有这个字段：{field}");
            }
            gl.M.Log("催款条件", t.Code, "级别", before, LevelsText(t));
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var (t, l) = Find(gl, id);
            if (l.No != t.Levels.Count) throw new ArgumentException($"只能删除最后一个级别（{t.Levels.Count}）：催款单按级别号接着催");
            if (gl.Reminders.Count(r => !r.Issued && r.Terms == t.Code && r.Level == l.No) is > 0 and var n)
                throw new ArgumentException($"有 {n} 张未发出的催款单在级别 {l.No}，先删除或发出它们");
            t.Levels.Remove(l);
            gl.M.Log("催款条件", t.Code, "级别", l.No.ToString(), null, "删除");
        }

        public override void Remove(GlBook gl, string id) { var (t, l) = Find(gl, id); t.Levels.Remove(l); }
    }

    // =====================================================================================================
    // 银行账户过账组 (Bank Account Posting Groups)
    // =====================================================================================================

    sealed class BankGroupTable : SetupTable
    {
        public override string Name => "bank-posting-groups";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Order => ["glAccount"];

        static int Usage(GlBook gl, string c) => gl.M.BankAccounts.Count(b => b.PostingGroup == c);

        static PartyGroup Find(GlBook gl, string id) => gl.M.BankGroups.FirstOrDefault(g => g.Code == id) ?? throw new ArgumentException($"没有银行账户过账组：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.BankGroups.Select(g => R(("id", g.Code), ("code", g.Code),
            ("glAccount", gl.M.Code(g.AccountId)), ("glAccountName", gl.M.Acc(g.AccountId)?.Name),
            ("bankAccounts", string.Join("、", gl.M.BankAccounts.Where(b => b.PostingGroup == g.Code).Select(b => b.Code))), ("used", Usage(gl, g.Code))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = v.GetValueOrDefault("code") ?? "";
            CheckCode(code, "银行账户过账组");
            if (gl.M.BankGroups.Any(g => g.Code == code)) throw new ArgumentException($"已经有银行账户过账组 {code}");
            gl.M.BankGroups.Add(new PartyGroup { Code = code });
            gl.M.Log("银行账户过账组", code, "代码", null, code, "新增");
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var g = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    if (value == g.Code) return id;
                    CheckCode(value, "银行账户过账组");
                    if (gl.M.BankGroups.Any(x => x.Code == value)) throw new ArgumentException($"已经有银行账户过账组 {value}");
                    if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"银行账户过账组 {g.Code} 有 {n} 个银行账户在用，原型不改它的代码");
                    gl.M.Log("银行账户过账组", g.Code, "代码", g.Code, value);
                    g.Code = value;
                    return value;
                }
                case "glAccount":
                    if (value == "") throw new ArgumentException("总账科目不能为空（银行账户按它过账）");
                    PostingAcc(gl, value);
                    // The bank accounts of the group follow (FinanceOps.PutBankGroup); posted entries keep their account.
                    FinanceOps.PutBankGroup(gl.M, new BankGroupReq(g.Code, value));
                    return id;
                default: throw new ArgumentException($"银行账户过账组上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var g = Find(gl, id);
            if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"不能删除银行账户过账组 {g.Code}：有 {n} 个银行账户用它");
            gl.M.BankGroups.Remove(g);
            gl.M.Log("银行账户过账组", g.Code, "代码", g.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.BankGroups.Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 销售员/采购员 (Salespeople/Purchasers)
    // =====================================================================================================

    sealed class SalespersonTable : SetupTable
    {
        public override string Name => "salespeople";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "name", "email"];

        static int Usage(GlBook gl, string c) => gl.M.Contacts.Count(x => x.Cust.PersonCode == c || x.Vend.PersonCode == c);

        static Salesperson Find(GlBook gl, string id) => gl.M.Salespeople.FirstOrDefault(s => s.Code == id) ?? throw new ArgumentException($"没有销售员/采购员：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.Salespeople.Select(s => R(("id", s.Code), ("code", s.Code), ("name", s.Name),
            ("jobTitle", Nz(s.JobTitle)), ("email", Nz(s.Email)), ("phoneNo", Nz(s.Phone)), ("used", Usage(gl, s.Code))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").ToUpperInvariant();
            CheckCode(code, "销售员/采购员");
            if (gl.M.Salespeople.Any(s => s.Code == code)) throw new ArgumentException($"已经有销售员/采购员 {code}");
            gl.M.Salespeople.Add(new Salesperson { Code = code });
            gl.M.Log("销售员/采购员", code, "代码", null, code, "新增");
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var s = Find(gl, id);
            void Set(string title, string old, Action set) { gl.M.Log("销售员/采购员", s.Code, title, Nz(old), Nz(value)); set(); }
            switch (field)
            {
                case "code":
                {
                    var code = value.ToUpperInvariant();
                    if (code == s.Code) return id;
                    CheckCode(code, "销售员/采购员");
                    if (gl.M.Salespeople.Any(x => x.Code == code)) throw new ArgumentException($"已经有销售员/采购员 {code}");
                    if (Usage(gl, s.Code) is > 0 and var n) throw new ArgumentException($"销售员/采购员 {s.Code} 有 {n} 张客户 / 供应商卡片在用，原型不改它的代码");
                    gl.M.Log("销售员/采购员", s.Code, "代码", s.Code, code);
                    s.Code = code;
                    return code;
                }
                case "name": Set("名称", s.Name, () => s.Name = value); break;
                case "jobTitle": Set("职务", s.JobTitle, () => s.JobTitle = value); break;
                case "email":
                    if (value != "" && !System.Text.RegularExpressions.Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) throw new ArgumentException($"电子邮件看不懂：{value}");
                    Set("电子邮件", s.Email, () => s.Email = value);
                    break;
                case "phoneNo": Set("电话", s.Phone, () => s.Phone = value); break;
                default: throw new ArgumentException($"销售员/采购员上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var s = Find(gl, id);
            if (Usage(gl, s.Code) is > 0 and var n) throw new ArgumentException($"不能删除销售员/采购员 {s.Code}：有 {n} 张客户 / 供应商卡片用它");
            gl.M.Salespeople.Remove(s);
            gl.M.Log("销售员/采购员", s.Code, "代码", s.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.Salespeople.Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 付款方式 (Payment Methods)
    // =====================================================================================================

    sealed class PaymentMethodTable : SetupTable
    {
        public override string Name => "payment-methods";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];
        public override string[] Order => ["balAccountType", "balAccountNo", "description", "directDebit"];

        static int Usage(GlBook gl, string c) => gl.M.Contacts.Count(x => x.Cust.PaymentMethod == c || x.Vend.PaymentMethod == c);

        static PaymentMethod Find(GlBook gl, string id) => gl.M.PaymentMethods.FirstOrDefault(s => s.Code == id) ?? throw new ArgumentException($"没有付款方式：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.PaymentMethods.Select(p => R(("id", p.Code), ("code", p.Code),
            ("description", p.Description), ("balAccountType", Nz(p.BalAccountType)), ("balAccountNo", Nz(p.BalAccountNo)),
            ("balAccountTable", p.BalAccountType == "银行账户" ? "bank-accounts" : "gl-accounts"),
            ("directDebit", YN(p.DirectDebit)), ("used", Usage(gl, p.Code))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").ToUpperInvariant();
            CheckCode(code, "付款方式");
            if (gl.M.PaymentMethods.Any(s => s.Code == code)) throw new ArgumentException($"已经有付款方式 {code}");
            gl.M.PaymentMethods.Add(new PaymentMethod { Code = code });
            gl.M.Log("付款方式", code, "代码", null, code, "新增");
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var p = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = value.ToUpperInvariant();
                    if (code == p.Code) return id;
                    CheckCode(code, "付款方式");
                    if (m.PaymentMethods.Any(x => x.Code == code)) throw new ArgumentException($"已经有付款方式 {code}");
                    if (Usage(gl, p.Code) is > 0 and var n) throw new ArgumentException($"付款方式 {p.Code} 有 {n} 张客户 / 供应商卡片在用，原型不改它的代码");
                    m.Log("付款方式", p.Code, "代码", p.Code, code);
                    p.Code = code;
                    return code;
                }
                case "description": m.Log("付款方式", p.Code, "说明", Nz(p.Description), Nz(value)); p.Description = value; break;
                case "balAccountType":
                {
                    var t = value switch
                    {
                        "" => "", "总账科目" or "gl" or "G/L Account" => "总账科目", "银行账户" or "bank" or "Bank Account" => "银行账户",
                        _ => throw new ArgumentException($"对方科目类型看不懂：{value}（总账科目 / 银行账户）")
                    };
                    if (t == p.BalAccountType) break;
                    // BC (Bal. Account Type OnValidate): the account no. is cleared.
                    m.Log("付款方式", p.Code, "对方科目类型", Nz(p.BalAccountType), Nz(t));
                    if (p.BalAccountNo != "") m.Log("付款方式", p.Code, "对方科目编号", p.BalAccountNo, null);
                    p.BalAccountType = t; p.BalAccountNo = "";
                    break;
                }
                case "balAccountNo":
                {
                    if (value != "")
                    {
                        if (p.BalAccountType == "") throw new ArgumentException("先选对方科目类型（总账科目 / 银行账户）");
                        if (p.BalAccountType == "银行账户") { if (m.BankAccounts.All(b => b.Code != value)) throw new ArgumentException($"找不到银行账户：{value}"); }
                        else PostingAcc(gl, value);
                        if (p.DirectDebit) throw new ArgumentException("直接借记的付款方式不能有对方科目（BC）");
                    }
                    m.Log("付款方式", p.Code, "对方科目编号", Nz(p.BalAccountNo), Nz(value));
                    p.BalAccountNo = value;
                    break;
                }
                case "directDebit":
                {
                    var b = YesNo(value);
                    if (b && p.BalAccountNo != "") throw new ArgumentException("有对方科目时不能设为直接借记（BC：Direct Debit 和 Bal. Account No. 只能选一个）");
                    m.Log("付款方式", p.Code, "直接借记", YN(p.DirectDebit), YN(b));
                    p.DirectDebit = b;
                    break;
                }
                default: throw new ArgumentException($"付款方式上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var p = Find(gl, id);
            if (Usage(gl, p.Code) is > 0 and var n) throw new ArgumentException($"不能删除付款方式 {p.Code}：有 {n} 张客户 / 供应商卡片用它");
            gl.M.PaymentMethods.Remove(p);
            gl.M.Log("付款方式", p.Code, "代码", p.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.PaymentMethods.Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 地点 (Locations): create, rename while unused, delete while unused
    // =====================================================================================================

    sealed class LocationTable : SetupTable
    {
        public override string Name => "setup-locations";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Order => ["useAsInTransit"];

        /// Everything that points at the location (by id, or by name for the inventory posting setup and the cards).
        static int Usage(GlBook gl, Location l) =>
            gl.Iles.Count(e => e.LocationId == l.Id) + gl.Docs.Count(d => d.LocationId == l.Id || d.ToLocationId == l.Id)
            + gl.PurchDrafts.Count(d => d.LocationId == l.Id) + gl.SalesDrafts.Count(d => d.LocationId == l.Id)
            + gl.TransferOrders.Count(t => t.FromId == l.Id || t.ToId == l.Id || t.InTransitId == l.Id)
            + gl.Whse.Bins.Count(b => b.LocationId == l.Id) + gl.Plan.Skus.Count(s => s.LocationId == l.Id)
            + gl.M.InventorySetups.Count(s => s.Location == l.Name)
            + gl.M.Contacts.Count(c => c.Cust.LocationCode == l.Name || c.Vend.LocationCode == l.Name);

        static Location Find(GlBook gl, string id) => gl.M.Locations.FirstOrDefault(l => l.Name == id) ?? throw new ArgumentException($"没有地点：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.Locations.Select(l => R(("id", l.Name), ("code", l.Name),
            ("useAsInTransit", YN(l.UseAsInTransit)), ("binMandatory", YN(l.BinMandatory)), ("defaultBinCode", l.DefaultBin),
            ("inventorySetups", gl.M.InventorySetups.Count(s => s.Location == l.Name)), ("entries", gl.Iles.Count(e => e.LocationId == l.Id)), ("used", Usage(gl, l))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = (v.GetValueOrDefault("code") ?? "").Trim();
            CheckCode(code, "地点");
            if (gl.M.Locations.Any(l => l.Name.Equals(code, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有地点 {code}");
            return GlOps.AddLocation(gl.M, new LocationReq(code)).Name;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var l = Find(gl, id);
            switch (field)
            {
                case "code":
                {
                    var code = value.Trim();
                    if (code == l.Name) return id;
                    CheckCode(code, "地点");
                    if (gl.M.Locations.Any(x => x != l && x.Name.Equals(code, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有地点 {code}");
                    if (Usage(gl, l) is > 0 and var n) throw new ArgumentException($"地点 {l.Name} 已有 {n} 处在用（分录、单据、库位、存货过账设置…），原型不改它的代码");
                    gl.M.Log("仓库", l.Name, "名称", l.Name, code);
                    l.Name = code;
                    return code;
                }
                case "useAsInTransit":
                {
                    var b = YesNo(value);
                    if (b == l.UseAsInTransit) return id;
                    if (Usage(gl, l) is > 0 and var n) throw new ArgumentException($"地点 {l.Name} 已有 {n} 处在用，不能改「用作在途」（BC：有分录或单据时不能改）");
                    if (b && l.BinMandatory) throw new ArgumentException("库位强制的地点不能用作在途");
                    gl.M.Log("仓库", l.Name, "用作在途", YN(l.UseAsInTransit), YN(b));
                    l.UseAsInTransit = b;
                    return id;
                }
                case "binMandatory" or "defaultBinCode": throw new ArgumentException("库位强制和默认库位在 存货 › 地点 上改");
                default: throw new ArgumentException($"地点上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var l = Find(gl, id);
            if (Usage(gl, l) is > 0 and var n) throw new ArgumentException($"不能删除地点 {l.Name}：已有 {n} 处在用（商品分类账分录、单据、调拨单、库位、存货过账设置、卡片）");
            gl.M.Locations.Remove(l);
            gl.M.Log("仓库", l.Name, "名称", l.Name, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.Locations.Remove(Find(gl, id));
    }

    // =====================================================================================================
    // 默认维度 (Default Dimensions): 部门 / 项目 per G/L account, customer, vendor, item
    // =====================================================================================================

    sealed class DefaultDimTable : SetupTable
    {
        public override string Name => "default-dimensions";
        public override string[] Keys => ["tableName", "no"];
        public override string Deciding => "no";
        public override string[] Search => ["tableName", "no", "name", "dept", "project"];
        public override string[] Order => ["dept", "project", "deptValuePosting", "projectValuePosting"];
        static readonly string[] Types = ["科目", "客户", "供应商", "商品"];

        /// A new line is written once it names its record and a value or rule (a row with nothing set is no default dimension).
        public override bool Ready(GlBook gl, Dictionary<string, string> v, string? param) =>
            v.GetValueOrDefault("no") is { Length: > 0 } && Order.Any(k => v.GetValueOrDefault(k) is { Length: > 0 });

        static string Type(string s) => s switch
        {
            "科目" or "总账科目" or "account" or "G/L Account" => "科目", "客户" or "customer" or "Customer" => "客户",
            "供应商" or "vendor" or "Vendor" => "供应商", "商品" or "item" or "Item" => "商品",
            _ => throw new ArgumentException($"表看不懂：{s}（科目 / 客户 / 供应商 / 商品）")
        };

        /// The record a line belongs to: (type, its no., name, key into the dims store).
        sealed record Target(string Type, string No, string Name, int Id, Contact? Contact);

        static Target Resolve(GlBook gl, string type, string no)
        {
            var m = gl.M;
            switch (Type(type))
            {
                case "科目":
                    var a = m.Accounts.FirstOrDefault(x => x.Code == no) ?? throw new ArgumentException($"找不到科目：{no}");
                    if (gl.InfoOf(a.Id).Type != AccType.Posting) throw new ArgumentException($"{a.Code} {a.Name} 不是过账科目");
                    return new("科目", a.Code, a.Name, a.Id, null);
                case "客户":
                    var c = m.Contacts.FirstOrDefault(x => x.IsCustomer && x.Cust.No.Equals(no, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"找不到客户：{no}");
                    return new("客户", c.Cust.No, c.Name, c.Id, c);
                case "供应商":
                    var v = m.Contacts.FirstOrDefault(x => x.IsVendor && x.Vend.No.Equals(no, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"找不到供应商：{no}");
                    return new("供应商", v.Vend.No, v.Name, v.Id, v);
                default:
                    var i = m.Items.FirstOrDefault(x => x.No.Equals(no, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"找不到商品：{no}");
                    return new("商品", i.No, i.Name, i.Id, null);
            }
        }

        static (string? Dept, string? Project) Get(GlBook gl, Target t) => t.Type switch
        {
            "科目" => (gl.InfoOf(t.Id).Dept, gl.InfoOf(t.Id).Project),
            "商品" => gl.ItemDims.GetValueOrDefault(t.Id),
            _ => gl.ContactDims.GetValueOrDefault(t.Id),
        };

        static void Set(GlBook gl, Target t, string? dept, string? project)
        {
            switch (t.Type)
            {
                case "科目": var i = gl.InfoOf(t.Id); i.Dept = dept; i.Project = project; break;
                case "商品": if (dept == null && project == null) gl.ItemDims.Remove(t.Id); else gl.ItemDims[t.Id] = (dept, project); break;
                default: if (dept == null && project == null) gl.ContactDims.Remove(t.Id); else gl.ContactDims[t.Id] = (dept, project); break;
            }
        }

        static string Rule(Target t, string dim) => t.Contact?.DimRules.FirstOrDefault(r => r.Dimension == dim)?.ValuePosting.Text() ?? "";

        static Row RowOf(GlBook gl, Target t)
        {
            var (d, p) = Get(gl, t);
            return R(("id", $"{t.Type}|{t.No}"), ("tableName", t.Type), ("no", t.No), ("name", t.Name), ("dept", d), ("project", p),
                ("deptValuePosting", Nz(Rule(t, "部门"))), ("projectValuePosting", Nz(Rule(t, "项目"))),
                ("sharedWith", t.Contact is { IsCustomer: true, IsVendor: true } ? (t.Type == "客户" ? $"供应商 {t.Contact.Vend.No}" : $"客户 {t.Contact.Cust.No}") : null));
        }

        static bool HasAny(GlBook gl, Target t) => Get(gl, t) is var (d, p) && (d != null || p != null) || t.Contact?.DimRules.Any(r => r.ValuePosting != DimValuePosting.None) == true;

        IEnumerable<Target> All(GlBook gl)
        {
            var m = gl.M;
            foreach (var a in m.Accounts.OrderBy(a => a.Code, StringComparer.Ordinal)) if (gl.Info.TryGetValue(a.Id, out var i) && (i.Dept != null || i.Project != null)) yield return new("科目", a.Code, a.Name, a.Id, null);
            foreach (var c in m.Contacts.Where(c => c.IsCustomer).OrderBy(c => c.Cust.No, StringComparer.Ordinal)) yield return new("客户", c.Cust.No, c.Name, c.Id, c);
            foreach (var c in m.Contacts.Where(c => c.IsVendor).OrderBy(c => c.Vend.No, StringComparer.Ordinal)) yield return new("供应商", c.Vend.No, c.Name, c.Id, c);
            foreach (var i in m.Items) if (gl.ItemDims.ContainsKey(i.Id)) yield return new("商品", i.No, i.Name, i.Id, null);
        }

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => All(gl).Where(t => HasAny(gl, t)).Select(t => RowOf(gl, t));

        static Target FindId(GlBook gl, string id) { var (t, no) = Split2(id); return Resolve(gl, t, no); }

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var t = OnField("tableName", () => Type(v.GetValueOrDefault("tableName") is { Length: > 0 } s ? s : throw new ArgumentException("先选表（科目 / 客户 / 供应商 / 商品）")));
            var target = Resolve(gl, t, v.GetValueOrDefault("no") ?? "");
            if (HasAny(gl, target)) throw new ArgumentException($"{target.Type} {target.No} 已经有默认维度：在它那一行上改");
            return $"{target.Type}|{target.No}";
        }

        static string? DimValue(string value)
        {
            var s = value.Trim();
            if (s.Contains('|')) throw new ArgumentException("维度值不能含 |");
            return s == "" ? null : s.ToUpperInvariant();
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var t = FindId(gl, id);
            var (d, p) = Get(gl, t);
            var rec = $"{(t.Type == "科目" ? "科目" : t.Type == "商品" ? "商品" : "往来方")} {(t.Contact?.Name ?? t.No)}";
            switch (field)
            {
                case "dept": { var x = DimValue(value); m.Log("默认维度", rec, "部门", d, x); Set(gl, t, x, p); break; }
                case "project": { var x = DimValue(value); m.Log("默认维度", rec, "项目", p, x); Set(gl, t, d, x); break; }
                case "deptValuePosting" or "projectValuePosting":
                {
                    if (t.Contact == null) throw new ArgumentException("原型只在客户 / 供应商上存值过账规则（BC：Value Posting）");
                    var dim = field == "deptValuePosting" ? "部门" : "项目";
                    var vp = PartyCardText.ValuePosting(value);
                    var rule = t.Contact.DimRules.FirstOrDefault(r => r.Dimension == dim);
                    m.Log("默认维度", rec, $"{dim} 值过账", Nz(rule?.ValuePosting.Text() ?? ""), Nz(vp.Text()));
                    if (rule == null) t.Contact.DimRules.Add(rule = new PartyDimRule { Dimension = dim });
                    rule.ValuePosting = vp;
                    break;
                }
                case "tableName" or "no": throw new ArgumentException("表和编号决定这一行：删掉这一行，再新建");
                default: throw new ArgumentException($"默认维度上没有这个字段：{field}");
            }
            return id;
        }

        /// BC deletes the default dimension; here both values and the contact's rules are cleared.
        public override void Delete(GlBook gl, string id)
        {
            var t = FindId(gl, id);
            var (d, p) = Get(gl, t);
            var rec = $"{(t.Type == "科目" ? "科目" : t.Type == "商品" ? "商品" : "往来方")} {(t.Contact?.Name ?? t.No)}";
            gl.M.Log("默认维度", rec, "部门 / 项目", $"{d ?? "-"} / {p ?? "-"}", null, "删除");
            Set(gl, t, null, null);
            t.Contact?.DimRules.Clear();
        }

        public override void Remove(GlBook gl, string id) { var t = FindId(gl, id); Set(gl, t, null, null); t.Contact?.DimRules.Clear(); }
    }

    /// 维度值 (in use): the two fixed dimensions' values found on entries, open documents and defaults (read-only).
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
}

/// 总账设置 · 留存收益科目 (Retained Earnings Acc.), set on the desktop's 总账设置 card.
public partial class BcMaster
{
    /// Blank = 4104 (利润分配—未分配利润 of the starter charts).
    public string RetainedEarningsAcc { get; set; } = "";
}

public partial class GlBook
{
    /// The retained earnings account, or 0 when neither the setting nor 4104 exists.
    public int RetainedEarningsIdOrZero() =>
        M.Accounts.FirstOrDefault(a => a.Code == (M.RetainedEarningsAcc is { Length: > 0 } c ? c : "4104"))?.Id ?? 0;
}
