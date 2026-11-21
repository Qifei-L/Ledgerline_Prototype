namespace Ledgerline.Prototypes.GeneralLedger;

// 设置 › 财务: the editable lists payment-terms, fin-charge-terms, reminder-terms, reminder-levels (key { id = "<terms>|<level no.>" },
// params { terms }), bank-posting-groups, salespeople, payment-methods and currency-exch-rates (key { id = "<currency>|<yyyy-MM-dd>" },
// params { currency }).
public static partial class UiData
{
    public static void RegisterSetupFinanceWrites() => RegisterTables(new PaymentTermsTable(), new FinChargeTermsTable(), new ReminderTermsTable(),
        new ReminderLevelTable(), new BankGroupTable(), new SalespersonTable(), new PaymentMethodTable(), new ExchRateTable());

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
            gl.M.PaymentTermsList.Remove(t);
            gl.M.Log("付款条件", t.Code, "代码", t.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var t = Find(gl, id);
            return Usage(gl, t.Code) is > 0 and var n ? $"付款条件 {t.Code} 有 {n} 张客户 / 供应商卡片或未过账单据用它。删除后，它们仍留着这个代码。仍要删除吗？" : null;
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
            gl.M.FinChargeTermsList.Remove(t);
            gl.M.Log("财务费用条件", t.Code, "代码", t.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var t = Find(gl, id);
            return Usage(gl, t.Code) is > 0 and var n ? $"财务费用条件 {t.Code} 有 {n} 张客户卡片或未发出的财务费用通知单用它。删除后，它们仍留着这个代码。仍要删除吗？" : null;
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
            gl.M.ReminderTermsList.Remove(t);
            gl.M.Log("催款条件", t.Code, "代码", t.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var t = FindReminderTerms(gl, id);
            return Usage(gl, t.Code) is > 0 and var n ? $"催款条件 {t.Code} 有 {n} 张客户卡片或未发出的催款单用它。删除后，它们仍留着这个代码。仍要删除吗？" : null;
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
            gl.M.BankGroups.Remove(g);
            gl.M.Log("银行账户过账组", g.Code, "代码", g.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var g = Find(gl, id);
            return Usage(gl, g.Code) is > 0 and var n ? $"银行账户过账组 {g.Code} 有 {n} 个银行账户用它。删除后，这些银行账户仍留着这个代码（过账时要先换一个存在的组）。仍要删除吗？" : null;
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
            gl.M.Salespeople.Remove(s);
            gl.M.Log("销售员/采购员", s.Code, "代码", s.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var s = Find(gl, id);
            return Usage(gl, s.Code) is > 0 and var n ? $"销售员/采购员 {s.Code} 有 {n} 张客户 / 供应商卡片用它。删除后，这些卡片仍留着这个代码。仍要删除吗？" : null;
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
            gl.M.PaymentMethods.Remove(p);
            gl.M.Log("付款方式", p.Code, "代码", p.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var p = Find(gl, id);
            return Usage(gl, p.Code) is > 0 and var n ? $"付款方式 {p.Code} 有 {n} 张客户 / 供应商卡片用它。删除后，这些卡片仍留着这个代码。仍要删除吗？" : null;
        }

        public override void Remove(GlBook gl, string id) => gl.M.PaymentMethods.Remove(Find(gl, id));
    }

    // ---------- 货币汇率 (Currency Exchange Rates) ----------

    sealed class ExchRateTable : SetupTable
    {
        public override string Name => "currency-exch-rates";
        public override string[] Keys => ["startingDate"];
        public override string Deciding => "startingDate";
        public override string? ParamKey => "currency";
        public override string[] Search => ["currency", "startingDate"];
        public override string[] Order => ["rate", "adjustmentRate"];

        static DateTime Day(string s) => DateTime.TryParse(s, out var d) ? d.Date : throw new ArgumentException($"日期看不懂：{s}");

        static ExchRate Find(GlBook gl, string id)
        {
            var (cur, day) = Split2(id);
            var d = Day(day);
            return gl.M.ExchRates.FirstOrDefault(x => x.Currency == cur && x.StartingDate == d) ?? throw new ArgumentException($"没有 {cur} {day} 的汇率");
        }

        static string Id(ExchRate x) => $"{x.Currency}|{x.StartingDate:yyyy-MM-dd}";

        public override IEnumerable<Row> Rows(GlBook gl, string? param) =>
            gl.M.ExchRates.Where(x => param == null || x.Currency == param).Select(x => R(("id", Id(x)), ("currency", x.Currency),
                ("startingDate", D(x.StartingDate)), ("exchangeRateAmount", 1m), ("rate", x.Rate), ("adjustmentExchRateAmount", 1m), ("adjustmentRate", x.AdjustmentRate)));

        /// A new line becomes a rate once it has a starting date; its rate is the one typed, else the rate in force then
        /// (else the currency's first rate); there must be one, as 0 is not a rate.
        public override bool Ready(GlBook gl, Dictionary<string, string> v, string? param) =>
            v.GetValueOrDefault("startingDate") is { Length: > 0 } && (v.GetValueOrDefault("rate") is { Length: > 0 } || gl.M.ExchRates.Any(x => x.Currency == param));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var m = gl.M;
            var cur = param ?? throw new ArgumentException("先在上面选币种");
            if (m.Currencies.All(c => c.Code != cur)) throw new ArgumentException($"找不到币种：{cur}");
            var day = Day(v["startingDate"]);
            if (m.ExchRates.Any(x => x.Currency == cur && x.StartingDate == day)) throw new ArgumentException($"{cur} 已经有 {day:yyyy-MM-dd} 开始的汇率");
            var mine = m.ExchRates.Where(x => x.Currency == cur).OrderBy(x => x.StartingDate).ToList();
            var rate = v.GetValueOrDefault("rate") is { Length: > 0 } s ? Num(s)
                : (mine.LastOrDefault(x => x.StartingDate <= day) ?? mine.FirstOrDefault())?.Rate ?? throw new ArgumentException("请填相关汇率金额");
            FinanceOps.PutRates(m, cur, [new ExchRateReq(day, rate)]);
            return $"{cur}|{day:yyyy-MM-dd}";
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var x = Find(gl, id);
            switch (field)
            {
                case "startingDate":
                {
                    var day = Day(value);
                    if (day == x.StartingDate) return id;
                    if (m.ExchRates.Any(y => y.Currency == x.Currency && y.StartingDate == day)) throw new ArgumentException($"{x.Currency} 已经有 {day:yyyy-MM-dd} 开始的汇率");
                    m.Log("货币汇率", $"{x.Currency} {x.StartingDate:yyyy-MM-dd}", "开始日期", D(x.StartingDate), D(day));
                    x.StartingDate = day;
                    m.ExchRates.Sort((a, b) => a.Currency != b.Currency ? string.CompareOrdinal(a.Currency, b.Currency) : a.StartingDate.CompareTo(b.StartingDate));
                    return Id(x);
                }
                case "rate":
                {
                    // BC (Relational Exch. Rate Amount OnValidate): the adjustment rate follows the rate.
                    var r = Num(value);
                    FinanceOps.PutRates(m, x.Currency, [new ExchRateReq(x.StartingDate, r, r)]);
                    return id;
                }
                case "adjustmentRate":
                    FinanceOps.PutRates(m, x.Currency, [new ExchRateReq(x.StartingDate, x.Rate, Num(value))]);
                    return id;
                default: throw new ArgumentException($"货币汇率上没有这个字段：{field}");
            }
        }

        /// BC deletes a rate freely: posted entries keep the rate they posted at.
        public override void Delete(GlBook gl, string id)
        {
            var x = Find(gl, id);
            gl.M.ExchRates.Remove(x);
            gl.M.Log("货币汇率", $"{x.Currency} {x.StartingDate:yyyy-MM-dd}", "汇率", x.Rate.ToString("0.######"), null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.ExchRates.Remove(Find(gl, id));
    }
}
