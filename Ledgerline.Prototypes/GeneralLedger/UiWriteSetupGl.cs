namespace Ledgerline.Prototypes.GeneralLedger;

// 设置 › 总账: the 总账设置 card (general-ledger-setup), 币种间核销 (currency-application), the code lists source-codes, reason-codes,
// shipment-methods, countries, languages and 默认维度 (default-dimensions, key { id = "<科目|客户|供应商|商品>|<no.>" }).
// Dimensions: the prototype has two fixed dimensions (部门 / 项目) with free-text values and default values per G/L account
// (AccInfo), item (GlBook.ItemDims) and customer / vendor (GlBook.ContactDims, one per contact: a contact that is both shares them),
// plus value posting rules on contacts (Contact.DimRules). There is no Dimension or Dimension Value table, so only the default
// dimensions are editable; dimension-values (UiDataSetup.cs) lists what is in use.
public static partial class UiData
{
    public static void RegisterSetupGlWrites()
    {
        RegisterTables(
            new CodeTable("source-codes", "来源代码", m => m.SourceCodes, SourceCodeUsage, SourceCodeFixed),
            new CodeTable("reason-codes", "原因代码", m => m.ReasonCodes, ReasonCodeUsage, null),
            new CodeTable("shipment-methods", "运输方式", m => m.ShipmentMethods,
                (gl, c) => gl.M.Contacts.Count(x => x.Cust.ShipmentMethod == c || x.Vend.ShipmentMethod == c), null),
            new CodeTable("countries", "国家/地区", m => m.Countries,
                (gl, c) => gl.M.Contacts.Count(x => x.Country == c) + (gl.M.Company.Country == c ? 1 : 0), null),
            new CodeTable("languages", "语言", m => m.Languages, (gl, c) => gl.M.Contacts.Count(x => x.Language == c), null),
            new DefaultDimTable());
        UiWrite.Writes["general-ledger-setup"] = GlSetupWrite;
        UiWrite.Writes["currency-application"] = CurrencyApplWrite;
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
            if (isFixed?.Invoke(g.Code) == true) throw new ArgumentException($"{title} {g.Code} 是过账程序直接写的代码（BC：来源代码设置），不能删除");
            list(gl.M).Remove(g);
            gl.M.Log(title, g.Code, "代码", g.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var g = Find(gl, id);
            return usage(gl, g.Code) is > 0 and var n ? $"{title} {g.Code} 有 {n} 处在用（分录、单据、卡片）。删除后，它们仍留着这个代码。仍要删除吗？" : null;
        }

        public override void Remove(GlBook gl, string id) => list(gl.M).Remove(Find(gl, id));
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
}
