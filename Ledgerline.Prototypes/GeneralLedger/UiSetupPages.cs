using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 设置 pages of the desktop (BC: General Posting Setup, VAT Posting Setup, Inventory Posting Setup, the posting groups, Vendor /
// Customer Posting Groups, Item Charges, Currency Exchange Rates), edited in place as lists, and two read-only ledgers
// (VAT Entries, Bank Account Ledger Entries) that 查找分录 links to.
//
//   write / source general-posting-setup     key { id = "<gen. bus>|<gen. prod>" }
//   write / source vat-posting-setup         key { id = "<VAT bus>|<VAT prod>" }; its card and repartition lines: UiVatPages.cs
//   write / source inventory-posting-setup   key { id = "<location>|<inventory posting group>" }
//   write / source gen-bus-posting-groups, gen-prod-posting-groups, vat-bus-posting-groups, vat-prod-posting-groups,
//                  inventory-posting-groups  key { id = code }
//   write / source setup-vendor-posting-groups, setup-customer-posting-groups   key { id = code }
//   write / source item-charge-setup         key { id = no. }
//   write / source currency-exch-rates       key { id = "<currency>|<yyyy-MM-dd>" }, params { currency }
//   source vat-entries?doc=&from=&to=&type=&vatBus=&vatProd=&closed=&stmtTemplate=&stmtName=&stmtLine=&selection=,  bank-ledger-entries?bank=&from=&to=&doc=&date=&open=
//   setup-codes?table= gains gl-accounts, locations, vendor-posting-groups, customer-posting-groups.
//
// Every write takes insert / update (one field) / delete. 「新建」 (insert without values) adds a blank line that lives only in
// the list until its deciding field is filled (产品组, 代码, 编号, 开始日期; BC inserts the record when you leave the new line);
// the values typed before that wait on the line and are written with it. An insert may also carry all values at once.
// The cards here do not create posting groups on first use (the REST API does): a group must exist (BC: table relation).
// Deleting or renaming a row that is in use is refused (BC: General / VAT / Inventory Posting Setup CheckSetupUsage,
// "You cannot delete ..."): see each table's Usage.
public static partial class UiData
{
    /// A setup table the desktop edits as a list.
    abstract class SetupTable
    {
        public abstract string Name { get; }
        /// Fields that make the id (written by Add, a change is a rename).
        public abstract string[] Keys { get; }
        /// The field whose entry turns a new line into a record.
        public abstract string Deciding { get; }
        /// The order other fields of a new line are written in (fields not listed go last).
        public virtual string[] Order => [];
        /// A filter the rows depend on and a new line takes (exchange rates: currency).
        public virtual string? ParamKey => null;
        public virtual string[] Search => Keys;
        public virtual bool Ready(GlBook gl, Dictionary<string, string> v, string? param) => v.GetValueOrDefault(Deciding) is { Length: > 0 };
        public abstract IEnumerable<Row> Rows(GlBook gl, string? param);
        public abstract string Add(GlBook gl, Dictionary<string, string> v, string? param);
        public abstract string Update(GlBook gl, string id, string field, string value);
        public abstract void Delete(GlBook gl, string id);
        /// Undo an Add whose other fields were refused (no checks, no log).
        public abstract void Remove(GlBook gl, string id);
    }

    record PendingLine(string Id, string? Param, Dictionary<string, string> Values);

    static readonly Dictionary<string, List<PendingLine>> Pending = new();
    static int _pendingSeq;

    public static void RegisterSetupPages()
    {
        SetupTable[] tables =
        [
            new GeneralSetupTable(), new VatSetupTable(), new InventorySetupTable(),
            new GroupTable("gen-bus-posting-groups", "一般业务过账组", m => m.GenBusGroups),
            new GroupTable("gen-prod-posting-groups", "一般产品过账组", m => m.GenProdGroups),
            new GroupTable("vat-bus-posting-groups", "增值税业务过账组", m => m.VatBusGroups),
            new GroupTable("vat-prod-posting-groups", "增值税产品过账组", m => m.VatProdGroups),
            new GroupTable("inventory-posting-groups", "存货过账组", m => m.InvGroups),
            new PartyGroupTable(false), new PartyGroupTable(true), new ChargeTable(), new ExchRateTable(),
        ];
        foreach (var t in tables)
        {
            Sources[t.Name] = (gl, q) => List(AllRows(t, gl, t.ParamKey == null ? null : Str(q, t.ParamKey)), q, t.Search);
            UiWrite.Writes[t.Name] = (gl, r) => Write(t, gl, r);
        }
        Sources["vat-entries"] = VatEntryRows;
        Sources["bank-ledger-entries"] = BankLedgerRows;
        RegisterVatPages();
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => MoreSetupCodes(gl, q) ?? codes(gl, q);
    }

    static List<PendingLine> PendingOf(string name) => Pending.TryGetValue(name, out var l) ? l : Pending[name] = [];

    static List<Row> AllRows(SetupTable t, GlBook gl, string? param)
    {
        var rows = t.Rows(gl, param).ToList();
        foreach (var p in PendingOf(t.Name).Where(p => param == null || p.Param == param))
        {
            var r = R(("id", p.Id), ("pending", "新行"));
            if (t.ParamKey != null) r[t.ParamKey] = p.Param;
            foreach (var (k, v) in p.Values) r[k] = v;
            rows.Add(r);
        }
        return rows;
    }

    /// A refusal while setting a field belongs to that field (the desktop marks it).
    static T OnField<T>(string k, Func<T> f)
    {
        try { return f(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    static Dictionary<string, string> Values(JsonObject? o) =>
        o == null ? [] : o.Select(kv => kv.Key).ToDictionary(k => k, k => o.Str(k) ?? "");

    static string Create(SetupTable t, GlBook gl, Dictionary<string, string> v, string? param)
    {
        var id = OnField(t.Deciding, () => t.Add(gl, v, param));
        try
        {
            foreach (var k in v.Keys.Where(k => !t.Keys.Contains(k) && k is not ("id" or "pending") && k != t.ParamKey)
                         .OrderBy(k => Array.IndexOf(t.Order, k) is var i && i < 0 ? int.MaxValue : i))
                id = OnField(k, () => t.Update(gl, id, k, v[k]));
        }
        catch { t.Remove(gl, id); throw; }
        return id;
    }

    static object Write(SetupTable t, GlBook gl, WriteReq r)
    {
        var param = t.ParamKey == null ? null : r.Params.Str(t.ParamKey) is { Length: > 0 } ps ? ps : null;
        var pending = PendingOf(t.Name);
        string? id;
        switch (r.Op)
        {
            case "insert":
            {
                if (t.ParamKey != null && param == null) throw new UiFieldException(t.ParamKey, "先在上面选一个，再新建");
                var v = Values(r.Values);
                if (t.Ready(gl, v, param)) id = Create(t, gl, v, param);
                else pending.Add(new PendingLine(id = $"new-{++_pendingSeq}", param, v));
                break;
            }
            case "update":
            {
                id = r.Key.Str("id") ?? throw new UiFieldException("id", "缺少要修改的行（key.id）");
                var v = Values(r.Values);
                if (pending.FirstOrDefault(p => p.Id == id) is { } p)
                {
                    foreach (var (k, x) in v) p.Values[k] = x;
                    if (t.Ready(gl, p.Values, p.Param)) { id = Create(t, gl, p.Values, p.Param); pending.Remove(p); }
                }
                else
                    foreach (var (k, x) in v) { var cur = id; id = OnField(k, () => t.Update(gl, cur, k, x)); }
                break;
            }
            case "delete":
            {
                id = r.Key.Str("id") ?? throw new UiFieldException("id", "缺少要删除的行（key.id）");
                if (pending.FirstOrDefault(p => p.Id == id) is { } p) pending.Remove(p);
                else t.Delete(gl, id);
                id = null;
                break;
            }
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var rows = AllRows(t, gl, param);
        return R(("rows", rows), ("total", rows.Count), ("record", rows.FirstOrDefault(x => (string?)x["id"] == id)),
            ("key", id == null ? null : R(("id", id))));
    }

    // ---------- shared checks ----------

    static (string A, string B) Split2(string id) => id.Split('|', 2) is { Length: 2 } p ? (p[0], p[1]) : throw new ArgumentException($"行看不懂：{id}");

    /// An account a setup field points to: blank = none; else it must exist and be a posting account (BC: CheckGLAcc).
    static int PostingAcc(GlBook gl, string code)
    {
        if (code == "") return 0;
        var a = gl.M.Accounts.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"找不到科目：{code}");
        if (gl.InfoOf(a.Id).Type != AccType.Posting) throw new ArgumentException($"{a.Code} {a.Name} 不是过账科目");
        return a.Id;
    }

    /// A posting group the row refers to: blank, or one that exists (the desktop does not create groups on first use).
    static string ExistingGroup(List<GroupCode> list, string code, string what) =>
        code == "" || list.Any(g => g.Code == code) ? code : throw new ArgumentException($"没有这个{what}：{code}（先在 设置 › 过账设置 › {what} 里建）");

    static decimal Num(string s) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d
        : throw new ArgumentException($"数字看不懂：{s}");

    static bool YesNo(string s) => s switch
    {
        "是" or "true" or "1" => true, "否" or "false" or "0" or "" => false, _ => throw new ArgumentException($"请选 是 / 否：{s}")
    };

    static string Blank(string s) => s == "" ? "（空）" : s;

    /// An account field of a setup row: (field key, 中文名, get, set).
    record AccField<T>(string Key, string Title, Func<T, int> Get, Action<T, int> Set);

    static void SetAcc<T>(GlBook gl, T row, AccField<T> f, string value, string table, string rec)
    {
        var id = PostingAcc(gl, value);
        var old = f.Get(row);
        f.Set(row, id);
        gl.M.Log(table, rec, f.Title, gl.M.Code(old), gl.M.Code(id));
    }

    // ---------- 一般过账设置 (General Posting Setup) ----------

    sealed class GeneralSetupTable : SetupTable
    {
        public override string Name => "general-posting-setup";
        public override string[] Keys => ["genBus", "genProd"];
        public override string Deciding => "genProd";

        static readonly AccField<GeneralSetup>[] Accs =
        [
            new("salesAccount", "销售科目", g => g.SalesAccountId, (g, v) => g.SalesAccountId = v),
            new("purchAccount", "采购科目", g => g.PurchaseAccountId, (g, v) => g.PurchaseAccountId = v),
            new("cogsAccount", "销售成本科目", g => g.CogsAccountId, (g, v) => g.CogsAccountId = v),
            new("inventoryAdjmtAccount", "存货调整科目", g => g.InvAdjAccountId, (g, v) => g.InvAdjAccountId = v),
            new("directCostAppliedAccount", "直接成本应用科目", g => g.DirectCostAppliedAccountId, (g, v) => g.DirectCostAppliedAccountId = v),
            new("invtAccrualAccInterim", "存货应计科目（暂估）", g => g.InvtAccrualInterimAccountId, (g, v) => g.InvtAccrualInterimAccountId = v),
            new("cogsAccountInterim", "销售成本科目（暂估）", g => g.CogsInterimAccountId, (g, v) => g.CogsInterimAccountId = v),
            new("purchPrepaymentsAccount", "采购预付款科目", g => g.PurchPrepaymentsAccountId, (g, v) => g.PurchPrepaymentsAccountId = v),
            new("purchInvDiscAccount", "采购发票折扣科目", g => g.PurchInvDiscAccountId, (g, v) => g.PurchInvDiscAccountId = v),
            new("purchLineDiscAccount", "采购行折扣科目", g => g.PurchLineDiscAccountId, (g, v) => g.PurchLineDiscAccountId = v),
        ];

        /// The prototype's G/L entries do not carry the posting groups: a combination is in use when a posted document line
        /// meets it (the document's customer / vendor's gen. bus. group, blank without one; the line's item or item charge's
        /// gen. prod. group), as BC finds G/L entries with both groups.
        static Dictionary<(string, string), int> Usage(GlBook gl)
        {
            var m = gl.M;
            var use = new Dictionary<(string, string), int>();
            foreach (var d in gl.Docs.Where(d => d.Posted))
            {
                var bus = m.ContactById(d.ContactId)?.GenBus ?? "";
                foreach (var l in d.Lines)
                {
                    var prod = l.ChargeNo != null ? m.ItemCharges.FirstOrDefault(c => c.No == l.ChargeNo)?.GenProd : m.ItemById(l.ItemId)?.GenProd;
                    if (prod == null) continue;
                    use[(bus, prod)] = use.GetValueOrDefault((bus, prod)) + 1;
                }
            }
            return use;
        }

        static GeneralSetup Find(GlBook gl, string id)
        {
            var (bus, prod) = Split2(id);
            return gl.M.GeneralSetups.FirstOrDefault(x => x.GenBus == bus && x.GenProd == prod) ?? throw new ArgumentException($"没有一般过账设置 {Blank(bus)} × {Blank(prod)}");
        }

        static string Rec(GeneralSetup g) => $"{Blank(g.GenBus)} × {Blank(g.GenProd)}";

        public override IEnumerable<Row> Rows(GlBook gl, string? param)
        {
            var use = Usage(gl);
            return gl.M.GeneralSetups.Select(g =>
            {
                var r = R(("id", $"{g.GenBus}|{g.GenProd}"), ("genBus", g.GenBus), ("genProd", g.GenProd), ("used", use.GetValueOrDefault((g.GenBus, g.GenProd))));
                foreach (var a in Accs) r[a.Key] = gl.M.Code(a.Get(g));
                return r;
            });
        }

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var m = gl.M;
            var bus = ExistingGroup(m.GenBusGroups, v.GetValueOrDefault("genBus") ?? "", "一般业务过账组");
            var prod = ExistingGroup(m.GenProdGroups, v.GetValueOrDefault("genProd") ?? "", "一般产品过账组");
            if (m.GeneralSetups.Any(x => x.GenBus == bus && x.GenProd == prod)) throw new ArgumentException($"已经有一般过账设置 {Blank(bus)} × {Blank(prod)}");
            m.GeneralSetups.Add(new GeneralSetup { GenBus = bus, GenProd = prod });
            m.Log("一般过账设置", $"{Blank(bus)} × {Blank(prod)}", "组合", null, $"{Blank(bus)} × {Blank(prod)}", "新增");
            return $"{bus}|{prod}";
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var g = Find(gl, id);
            if (field is "genBus" or "genProd")
            {
                var bus = field == "genBus" ? ExistingGroup(m.GenBusGroups, value, "一般业务过账组") : g.GenBus;
                var prod = field == "genProd" ? ExistingGroup(m.GenProdGroups, value, "一般产品过账组") : g.GenProd;
                if (bus == g.GenBus && prod == g.GenProd) return id;
                if (m.GeneralSetups.Any(x => x != g && x.GenBus == bus && x.GenProd == prod)) throw new ArgumentException($"已经有一般过账设置 {Blank(bus)} × {Blank(prod)}");
                if (Usage(gl).GetValueOrDefault((g.GenBus, g.GenProd)) is > 0 and var n)
                    throw new ArgumentException($"一般过账设置 {Rec(g)} 已有 {n} 行已过账单据用它，不能改组合（BC：有分录的设置不能重命名或删除）");
                m.Log("一般过账设置", Rec(g), "组合", Rec(g), $"{Blank(bus)} × {Blank(prod)}");
                g.GenBus = bus; g.GenProd = prod;
                return $"{bus}|{prod}";
            }
            var f = Accs.FirstOrDefault(a => a.Key == field) ?? throw new ArgumentException($"一般过账设置上没有这个字段：{field}");
            SetAcc(gl, g, f, value, "一般过账设置", Rec(g));
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var g = Find(gl, id);
            if (Usage(gl).GetValueOrDefault((g.GenBus, g.GenProd)) is > 0 and var n)
                throw new ArgumentException($"不能删除一般过账设置 {Rec(g)}：已有 {n} 行已过账单据用这个组合（BC：You cannot delete {Rec(g)}）");
            gl.M.GeneralSetups.Remove(g);
            gl.M.Log("一般过账设置", Rec(g), "组合", Rec(g), null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.GeneralSetups.Remove(Find(gl, id));
    }

    // ---------- 增值税过账设置 (VAT Posting Setup) ----------

    sealed class VatSetupTable : SetupTable
    {
        public override string Name => "vat-posting-setup";
        public override string[] Keys => ["vatBus", "vatProd"];
        public override string Deciding => "vatProd";
        public override string[] Order => ["vatIdentifier", "calcType", "vatPercent", "priceIncluded", "division", "unrealizedSalesAccount", "unrealizedPurchAccount",
            "taxPaymentForm", "unrealizedVatType", "vatClause", "blocked"];

        /// BC (VAT Posting Setup CheckSetupUsage): in use while VAT entries carry the combination.
        static int Usage(GlBook gl, VatSetup v) => gl.VatEntries.Count(e => e.VatBus == v.VatBus && e.VatProd == v.VatProd);

        public static VatSetup Find(GlBook gl, string id)
        {
            var (bus, prod) = Split2(id);
            return gl.M.VatSetups.FirstOrDefault(x => x.VatBus == bus && x.VatProd == prod) ?? throw new ArgumentException($"没有增值税过账设置 {Blank(bus)} × {Blank(prod)}");
        }

        public static string Rec(VatSetup v) => $"{Blank(v.VatBus)} × {Blank(v.VatProd)}";

        /// The row's fields as the list and the card show them. BC's account fields are read off the repartition lines (read-only).
        public static Row RowOf(GlBook gl, VatSetup v, int used)
        {
            var m = gl.M;
            return R(("id", $"{v.VatBus}|{v.VatProd}"), ("code", Rec(v)), ("vatBus", v.VatBus), ("vatProd", v.VatProd), ("vatIdentifier", v.Identifier),
                ("vatPercent", v.Rate * 100), ("calcType", v.CalcType.Text()), ("salesVatAccount", m.Code(v.SalesAccountId)),
                ("purchaseVatAccount", m.Code(v.PurchaseAccountId)), ("reverseChrgVatAcc", m.Code(v.ReverseChargeAccountId)),
                ("nonDeductiblePercent", v.NonDeductiblePercent), ("unrealizedVatType", v.Unrealized.Text()),
                ("unrealizedSalesAccount", m.Code(v.UnrealizedSalesAccountId)), ("unrealizedPurchAccount", m.Code(v.UnrealizedPurchAccountId)),
                ("taxPaymentForm", v.TaxPaymentForm), ("priceIncluded", v.PriceIncluded ? "是" : "否"), ("division", v.Division ? "是" : "否"),
                ("repartition", v.IsGroup ? "税组：" + TaxGroups.Text(m, v) : GlOps.RepText(m, v.Repartition)),
                ("repartitionCount", v.IsGroup ? v.Taxes.Sum(t => t.Repartition.Count) : v.Repartition.Count), ("vatClause", v.Clause),
                ("blocked", v.Blocked ? "是" : "否"), ("used", used), ("check", VatSetupCheck(v)));
        }

        public override IEnumerable<Row> Rows(GlBook gl, string? param)
        {
            var use = gl.VatEntries.GroupBy(e => (e.VatBus, e.VatProd)).ToDictionary(g => g.Key, g => g.Count());
            return gl.M.VatSetups.Select(v => RowOf(gl, v, use.GetValueOrDefault((v.VatBus, v.VatProd))));
        }

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var m = gl.M;
            var bus = ExistingGroup(m.VatBusGroups, v.GetValueOrDefault("vatBus") ?? "", "增值税业务过账组");
            var prod = ExistingGroup(m.VatProdGroups, v.GetValueOrDefault("vatProd") ?? "", "增值税产品过账组");
            if (m.VatSetups.Any(x => x.VatBus == bus && x.VatProd == prod)) throw new ArgumentException($"已经有增值税过账设置 {Blank(bus)} × {Blank(prod)}");
            // 0%, 普通, a sales line and a purchase line without accounts: the accounts are filled in on the repartition lines (open the row).
            GlOps.PutVatSetup(m, new VatSetupReq(bus, prod, 0));
            return $"{bus}|{prod}";
        }

        /// 计算类型 / 不可抵扣 % laid out again from BC's shorthand (销项税科目, 进项税科目, 反向征收科目 read off the lines), keeping
        /// the tags. Only the explicit action 「按计算类型重排分配行」 does this; editing a field never rewrites the lines.
        public static void Relayout(GlBook gl, VatSetup v)
        {
            var m = gl.M;
            if (v.IsGroup) throw new ArgumentException("这一行是税组：每个税的分配行在下面直接改（BC 的科目简写只对单个税的行）");
            string? sales = m.Code(v.SalesAccountId), purch = m.Code(v.PurchaseAccountId);
            if (sales == null && purch == null) throw new ArgumentException("分配行上还没有销项税科目或进项税科目：先在分配行上填科目");
            if (sales == null && v.Rate != 0) throw new ArgumentException("销售的分配行还没有科目（税率不为 0 时要有）：先在分配行上填销项税科目");
            var rc = m.Code(v.ReverseChargeAccountId) ?? (v.CalcType == VatCalcType.ReverseCharge ? sales ?? purch : null);
            List<string>? TagsOf(Func<TaxRep, bool> which) => v.Repartition.FirstOrDefault(which)?.Tags;
            GlOps.PutVatSetup(m, new VatSetupReq(v.VatBus, v.VatProd, v.Rate * 100, SalesVat: sales, PurchaseVat: purch,
                ReverseChargeVat: rc, NonDeductiblePercent: v.CalcType == VatCalcType.Normal ? v.NonDeductiblePercent : 0,
                SalesTags: TagsOf(x => x.Use == TaxUse.Sale), PurchaseTags: TagsOf(x => x.Use == TaxUse.Purchase && x.Percent > 0 && !x.IsNonDeductible),
                ReverseChargeTags: TagsOf(x => x.Use == TaxUse.Purchase && x.Percent < 0), NonDeductibleTags: TagsOf(x => x.Use == TaxUse.Purchase && x.Percent > 0 && x.IsNonDeductible)));
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var v = Find(gl, id);
            switch (field)
            {
                case "vatBus" or "vatProd":
                {
                    var bus = field == "vatBus" ? ExistingGroup(m.VatBusGroups, value, "增值税业务过账组") : v.VatBus;
                    var prod = field == "vatProd" ? ExistingGroup(m.VatProdGroups, value, "增值税产品过账组") : v.VatProd;
                    if (bus == v.VatBus && prod == v.VatProd) return id;
                    if (m.VatSetups.Any(x => x != v && x.VatBus == bus && x.VatProd == prod)) throw new ArgumentException($"已经有增值税过账设置 {Blank(bus)} × {Blank(prod)}");
                    if (Usage(gl, v) is > 0 and var n) throw new ArgumentException($"增值税过账设置 {Rec(v)} 已有 {n} 条增值税分录，不能改组合（BC：有分录的设置不能重命名或删除）");
                    m.Log("增值税过账设置", Rec(v), "组合", Rec(v), $"{Blank(bus)} × {Blank(prod)}");
                    v.VatBus = bus; v.VatProd = prod;
                    return $"{bus}|{prod}";
                }
                case "vatPercent":
                {
                    var p = Num(value);
                    if (v.IsGroup) throw new ArgumentException("这一行是税组：增值税 % 是各个税合起来的税率（只读），在下面税组的行上改每个税的税率");
                    if (p < 0 || p > 100) throw new ArgumentException("增值税 % 要在 0 ~ 100");
                    ChangeVatSetup(gl, v, "税率", v.Rate.ToString("0.##%"), (p / 100).ToString("0.##%"), c => c.Rate = p / 100);
                    break;
                }
                case "vatIdentifier": ChangeVatSetup(gl, v, "增值税标识", v.Identifier, value, c => c.Identifier = value); break;
                case "vatClause": ChangeVatSetup(gl, v, "增值税条款", v.Clause, value, c => c.Clause = value); break;
                case "blocked": { var b = YesNo(value); ChangeVatSetup(gl, v, "冻结", v.Blocked ? "是" : "否", b ? "是" : "否", c => c.Blocked = b); break; }
                case "priceIncluded": { var b = YesNo(value); ChangeVatSetup(gl, v, "价格含税", v.PriceIncluded ? "是" : "否", b ? "是" : "否", c => c.PriceIncluded = b); break; }
                case "division": { var b = YesNo(value); ChangeVatSetup(gl, v, "倒算", v.Division ? "是" : "否", b ? "是" : "否", c => c.Division = b); break; }
                case "calcType":
                {
                    // Only the type: the repartition lines stay as they are (the 检查 field says what the type expects of them).
                    var t = value switch
                    {
                        "普通" => VatCalcType.Normal, "反向征收" => VatCalcType.ReverseCharge, "全额税" => VatCalcType.FullVat,
                        _ => throw new ArgumentException($"计算类型看不懂：{value}（普通 / 反向征收 / 全额税）")
                    };
                    ChangeVatSetup(gl, v, "计算类型", v.CalcType.Text(), t.Text(), c => c.CalcType = t);
                    break;
                }
                case "unrealizedVatType":
                {
                    var t = TaxText.ParseUnrealized(value);
                    ChangeVatSetup(gl, v, "未实现增值税类型", v.Unrealized.Text(), t.Text(), c => c.Unrealized = t);
                    break;
                }
                case "unrealizedSalesAccount":
                {
                    var a = PostingAcc(gl, value);
                    ChangeVatSetup(gl, v, "销售未实现增值税科目", m.Code(v.UnrealizedSalesAccountId), m.Code(a), c => c.UnrealizedSalesAccountId = a);
                    break;
                }
                case "unrealizedPurchAccount":
                {
                    var a = PostingAcc(gl, value);
                    ChangeVatSetup(gl, v, "采购未实现增值税科目", m.Code(v.UnrealizedPurchAccountId), m.Code(a), c => c.UnrealizedPurchAccountId = a);
                    break;
                }
                case "taxPaymentForm": ChangeVatSetup(gl, v, "缴税单据", v.TaxPaymentForm, value.Trim(), c => c.TaxPaymentForm = value.Trim()); break;
                case "salesVatAccount" or "purchaseVatAccount" or "reverseChrgVatAcc" or "nonDeductiblePercent":
                    throw new ArgumentException("这个字段由分配行推出（只读）：打开这一行，在「分配行」里改科目和 %");
                default: throw new ArgumentException($"增值税过账设置上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var v = Find(gl, id);
            if (Usage(gl, v) is > 0 and var n) throw new ArgumentException($"不能删除增值税过账设置 {Rec(v)}：已有 {n} 条增值税分录用这个组合（BC：You cannot delete {Rec(v)}）");
            gl.M.VatSetups.Remove(v);
            gl.M.Log("增值税过账设置", Rec(v), "组合", Rec(v), null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.VatSetups.Remove(Find(gl, id));
    }

    // ---------- 存货过账设置 (Inventory Posting Setup) ----------

    sealed class InventorySetupTable : SetupTable
    {
        public override string Name => "inventory-posting-setup";
        public override string[] Keys => ["locationCode", "invtPostingGroupCode"];
        public override string Deciding => "invtPostingGroupCode";

        static readonly AccField<InventorySetup>[] Accs =
        [
            new("inventoryAccount", "存货科目", s => s.InventoryAccountId, (s, v) => s.InventoryAccountId = v),
            new("inventoryAccountInterim", "存货科目（暂估）", s => s.InterimAccountId, (s, v) => s.InterimAccountId = v),
            new("purchVarianceAccount", "采购差异科目", s => s.PurchVarianceAccountId, (s, v) => s.PurchVarianceAccountId = v),
            new("materialVarianceAccount", "材料差异科目", s => s.MaterialVarianceAccountId, (s, v) => s.MaterialVarianceAccountId = v),
        ];

        /// In use while item ledger entries at the location (blank = none) are of items in the group (BC: value entries).
        static int Usage(GlBook gl, InventorySetup s)
        {
            var locId = s.Location == "" ? 0 : gl.M.Locations.FirstOrDefault(l => l.Name == s.Location)?.Id ?? -1;
            return gl.Iles.Count(e => e.LocationId == locId && gl.M.ItemById(e.ItemId)?.InvGroup == s.InvGroup);
        }

        static InventorySetup Find(GlBook gl, string id)
        {
            var (loc, grp) = Split2(id);
            return gl.M.InventorySetups.FirstOrDefault(x => x.Location == loc && x.InvGroup == grp) ?? throw new ArgumentException($"没有存货过账设置 {Blank(loc)} × {Blank(grp)}");
        }

        static string Rec(InventorySetup s) => $"{Blank(s.Location)} × {Blank(s.InvGroup)}";

        static string Loc(GlBook gl, string s) => s == "" || gl.M.Locations.Any(l => l.Name == s) ? s : throw new ArgumentException($"找不到地点：{s}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => gl.M.InventorySetups.Select(s =>
        {
            var r = R(("id", $"{s.Location}|{s.InvGroup}"), ("locationCode", s.Location), ("invtPostingGroupCode", s.InvGroup), ("used", Usage(gl, s)));
            foreach (var a in Accs) r[a.Key] = gl.M.Code(a.Get(s));
            return r;
        });

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var m = gl.M;
            var loc = Loc(gl, v.GetValueOrDefault("locationCode") ?? "");
            var grp = ExistingGroup(m.InvGroups, v.GetValueOrDefault("invtPostingGroupCode") ?? "", "存货过账组");
            if (m.InventorySetups.Any(x => x.Location == loc && x.InvGroup == grp)) throw new ArgumentException($"已经有存货过账设置 {Blank(loc)} × {Blank(grp)}");
            m.InventorySetups.Add(new InventorySetup { Location = loc, InvGroup = grp });
            m.Log("存货过账设置", $"{Blank(loc)} × {Blank(grp)}", "组合", null, $"{Blank(loc)} × {Blank(grp)}", "新增");
            return $"{loc}|{grp}";
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var s = Find(gl, id);
            if (field is "locationCode" or "invtPostingGroupCode")
            {
                var loc = field == "locationCode" ? Loc(gl, value) : s.Location;
                var grp = field == "invtPostingGroupCode" ? ExistingGroup(m.InvGroups, value, "存货过账组") : s.InvGroup;
                if (loc == s.Location && grp == s.InvGroup) return id;
                if (m.InventorySetups.Any(x => x != s && x.Location == loc && x.InvGroup == grp)) throw new ArgumentException($"已经有存货过账设置 {Blank(loc)} × {Blank(grp)}");
                if (Usage(gl, s) is > 0 and var n) throw new ArgumentException($"存货过账设置 {Rec(s)} 已有 {n} 条商品分类账分录，不能改组合");
                m.Log("存货过账设置", Rec(s), "组合", Rec(s), $"{Blank(loc)} × {Blank(grp)}");
                s.Location = loc; s.InvGroup = grp;
                return $"{loc}|{grp}";
            }
            var f = Accs.FirstOrDefault(a => a.Key == field) ?? throw new ArgumentException($"存货过账设置上没有这个字段：{field}");
            SetAcc(gl, s, f, value, "存货过账设置", Rec(s));
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var s = Find(gl, id);
            if (Usage(gl, s) is > 0 and var n) throw new ArgumentException($"不能删除存货过账设置 {Rec(s)}：已有 {n} 条商品分类账分录（BC：You cannot delete {Rec(s)}）");
            gl.M.InventorySetups.Remove(s);
            gl.M.Log("存货过账设置", Rec(s), "组合", Rec(s), null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.InventorySetups.Remove(Find(gl, id));
    }

    // ---------- 过账组 (Gen. Business / Gen. Product / VAT Business / VAT Product / Inventory Posting Groups) ----------

    sealed class GroupTable(string name, string title, Func<BcMaster, List<GroupCode>> list) : SetupTable
    {
        public override string Name => name;
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];

        /// Where the group is used (cards, templates, item charges, setup rows, VAT entries, open purchase lines).
        /// BC lets a group be deleted and leaves the code on the cards; the prototype refuses while anything uses it.
        int Usage(GlBook gl, string code)
        {
            var m = gl.M;
            return name switch
            {
                "gen-bus-posting-groups" => m.Contacts.Count(c => c.GenBus == code) + m.GeneralSetups.Count(s => s.GenBus == code),
                "gen-prod-posting-groups" => m.Items.Count(i => i.GenProd == code) + m.Templates.Count(t => t.GenProd == code)
                    + m.ItemCharges.Count(c => c.GenProd == code) + m.GeneralSetups.Count(s => s.GenProd == code),
                "vat-bus-posting-groups" => m.Contacts.Count(c => c.VatBus == code) + m.VatSetups.Count(s => s.VatBus == code) + gl.VatEntries.Count(e => e.VatBus == code),
                "vat-prod-posting-groups" => m.Items.Count(i => i.VatProd == code) + m.Templates.Count(t => t.VatProd == code) + m.ItemCharges.Count(c => c.VatProd == code)
                    + m.VatSetups.Count(s => s.VatProd == code) + gl.VatEntries.Count(e => e.VatProd == code)
                    + gl.PurchDrafts.Sum(d => d.Lines.Count(l => l.VatProd == code)),
                _ => m.Items.Count(i => i.InvGroup == code) + m.Templates.Count(t => t.InvGroup == code) + m.InventorySetups.Count(s => s.InvGroup == code),
            };
        }

        GroupCode Find(GlBook gl, string id) => list(gl.M).FirstOrDefault(g => g.Code == id) ?? throw new ArgumentException($"没有{title}：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) =>
            list(gl.M).Select(g => R(("id", g.Code), ("code", g.Code), ("description", g.Description), ("used", Usage(gl, g.Code))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = v.GetValueOrDefault("code") ?? "";
            if (code == "" || code.Contains('|')) throw new ArgumentException("代码不能为空，也不能含 |");
            if (list(gl.M).Any(g => g.Code == code)) throw new ArgumentException($"已经有{title} {code}");
            list(gl.M).Add(new GroupCode { Code = code });
            gl.M.Log(title, code, "代码", null, code, "新增");
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var g = Find(gl, id);
            switch (field)
            {
                case "code":
                    if (value == g.Code) return id;
                    if (value == "" || value.Contains('|')) throw new ArgumentException("代码不能为空，也不能含 |");
                    if (list(gl.M).Any(x => x.Code == value)) throw new ArgumentException($"已经有{title} {value}");
                    if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"{title} {g.Code} 有 {n} 处在用（卡片、设置行或分录），原型不改它的代码");
                    gl.M.Log(title, g.Code, "代码", g.Code, value);
                    g.Code = value;
                    return value;
                case "description":
                    gl.M.Log(title, g.Code, "说明", g.Description == "" ? null : g.Description, value == "" ? null : value);
                    g.Description = value;
                    return id;
                default: throw new ArgumentException($"{title}上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var g = Find(gl, id);
            if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"不能删除{title} {g.Code}：有 {n} 处在用（卡片、设置行或分录）");
            list(gl.M).Remove(g);
            gl.M.Log(title, g.Code, "代码", g.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => list(gl.M).Remove(Find(gl, id));
    }

    // ---------- 供应商 / 客户过账组 (Vendor / Customer Posting Groups) ----------

    sealed class PartyGroupTable(bool customer) : SetupTable
    {
        public override string Name => customer ? "setup-customer-posting-groups" : "setup-vendor-posting-groups";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        string Title => customer ? "客户过账组" : "供应商过账组";
        List<PartyGroup> Of(BcMaster m) => customer ? m.CustomerGroups : m.VendorGroups;

        AccField<PartyGroup>[] Accs =>
        [
            new(customer ? "receivablesAccount" : "payablesAccount", customer ? "应收科目" : "应付科目", g => g.AccountId, (g, v) => g.AccountId = v),
            .. customer ? Array.Empty<AccField<PartyGroup>>() : [new("serviceChargeAcc", "服务费科目", g => g.ServiceChargeAccId, (g, v) => g.ServiceChargeAccId = v)],
            new("pmtDiscDebitAcc", "付款折扣借方科目", g => g.PmtDiscDebitAccId, (g, v) => g.PmtDiscDebitAccId = v),
            new("pmtDiscCreditAcc", "付款折扣贷方科目", g => g.PmtDiscCreditAccId, (g, v) => g.PmtDiscCreditAccId = v),
            new("paymentToleranceDebitAcc", "付款容差借方科目", g => g.PmtTolDebitAccId, (g, v) => g.PmtTolDebitAccId = v),
            new("paymentToleranceCreditAcc", "付款容差贷方科目", g => g.PmtTolCreditAccId, (g, v) => g.PmtTolCreditAccId = v),
            new("debitCurrApplnRndgAcc", "币种核销舍入借方科目", g => g.CurrApplnRndgDebitAccId, (g, v) => g.CurrApplnRndgDebitAccId = v),
            new("creditCurrApplnRndgAcc", "币种核销舍入贷方科目", g => g.CurrApplnRndgCreditAccId, (g, v) => g.CurrApplnRndgCreditAccId = v),
            .. customer ? [new AccField<PartyGroup>("interestAccount", "利息科目", g => g.InterestAccId, (g, v) => g.InterestAccId = v),
                new AccField<PartyGroup>("additionalFeeAccount", "附加费科目", g => g.AddFeeAccId, (g, v) => g.AddFeeAccId = v)] : Array.Empty<AccField<PartyGroup>>(),
        ];

        /// In use while a customer / vendor card has the group (BC refuses deleting a group with ledger entries).
        int Usage(GlBook gl, string code) => gl.M.Contacts.Count(c => customer ? c.IsCustomer && c.CustomerGroup == code : c.IsVendor && c.VendorGroup == code);

        PartyGroup Find(GlBook gl, string id) => Of(gl.M).FirstOrDefault(g => g.Code == id) ?? throw new ArgumentException($"没有{Title}：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) => Of(gl.M).Select(g =>
        {
            var r = R(("id", g.Code), ("code", g.Code), ("used", Usage(gl, g.Code)));
            foreach (var a in Accs) r[a.Key] = gl.M.Code(a.Get(g));
            return r;
        });

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = v.GetValueOrDefault("code") ?? "";
            if (code == "") throw new ArgumentException("代码不能为空");
            if (Of(gl.M).Any(g => g.Code == code)) throw new ArgumentException($"已经有{Title} {code}");
            Of(gl.M).Add(new PartyGroup { Code = code });
            gl.M.Log(Title, code, "代码", null, code, "新增");
            return code;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var g = Find(gl, id);
            if (field == "code")
            {
                if (value == g.Code) return id;
                if (value == "") throw new ArgumentException("代码不能为空");
                if (Of(gl.M).Any(x => x.Code == value)) throw new ArgumentException($"已经有{Title} {value}");
                if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"{Title} {g.Code} 有 {n} 张卡片在用，原型不改它的代码");
                gl.M.Log(Title, g.Code, "代码", g.Code, value);
                g.Code = value;
                return value;
            }
            var f = Accs.FirstOrDefault(a => a.Key == field) ?? throw new ArgumentException($"{Title}上没有这个字段：{field}");
            SetAcc(gl, g, f, value, Title, g.Code);
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var g = Find(gl, id);
            if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"不能删除{Title} {g.Code}：有 {n} 张{(customer ? "客户" : "供应商")}卡片用它");
            Of(gl.M).Remove(g);
            gl.M.Log(Title, g.Code, "代码", g.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => Of(gl.M).Remove(Find(gl, id));
    }

    // ---------- 商品附加费 (Item Charges) ----------

    sealed class ChargeTable : SetupTable
    {
        public override string Name => "item-charge-setup";
        public override string[] Keys => ["no"];
        public override string Deciding => "no";
        public override string[] Search => ["no", "description"];

        /// In use while value entries, posted document lines or open purchase lines carry it. BC deletes an item charge
        /// regardless; the prototype refuses, since the entries and lines refer to it by number.
        static int Usage(GlBook gl, string no) =>
            gl.Values.Count(v => v.ChargeNo == no) + gl.Docs.Sum(d => d.Lines.Count(l => l.ChargeNo == no))
            + gl.PurchDrafts.Sum(d => d.Lines.Count(l => l.Type == PurchLineType.ChargeItem && l.No.Equals(no, StringComparison.OrdinalIgnoreCase)));

        static ItemCharge Find(GlBook gl, string id) => gl.M.ItemCharges.FirstOrDefault(c => c.No == id) ?? throw new ArgumentException($"没有商品附加费：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param)
        {
            var assigned = gl.Values.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            return gl.M.ItemCharges.Select(c => R(("id", c.No), ("no", c.No), ("description", c.Description), ("genProd", c.GenProd), ("vatProd", c.VatProd),
                ("assigned", assigned.GetValueOrDefault(c.No))));
        }

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var no = (v.GetValueOrDefault("no") ?? "").ToUpperInvariant();
            if (no == "") throw new ArgumentException("编号不能为空");
            if (gl.M.ItemCharges.Any(c => c.No.Equals(no, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有商品附加费 {no}");
            return InventoryCostOps.PutCharge(gl.M, no, new ItemChargeReq()).No;
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var c = Find(gl, id);
            switch (field)
            {
                case "no":
                {
                    var no = value.ToUpperInvariant();
                    if (no == c.No) return id;
                    if (no == "") throw new ArgumentException("编号不能为空");
                    if (m.ItemCharges.Any(x => x != c && x.No.Equals(no, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"已经有商品附加费 {no}");
                    if (Usage(gl, c.No) is > 0 and var n) throw new ArgumentException($"商品附加费 {c.No} 已有 {n} 条分录或单据行，不能改编号");
                    m.Log("商品附加费", c.No, "编号", c.No, no);
                    c.No = no;
                    return no;
                }
                case "description": InventoryCostOps.PutCharge(m, c.No, new ItemChargeReq(Description: value)); break;
                case "genProd": InventoryCostOps.PutCharge(m, c.No, new ItemChargeReq(GenProdPostingGroup: ExistingGroup(m.GenProdGroups, value, "一般产品过账组"))); break;
                case "vatProd": InventoryCostOps.PutCharge(m, c.No, new ItemChargeReq(VatProdPostingGroup: ExistingGroup(m.VatProdGroups, value, "增值税产品过账组"))); break;
                default: throw new ArgumentException($"商品附加费上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var c = Find(gl, id);
            if (Usage(gl, c.No) is > 0 and var n) throw new ArgumentException($"不能删除商品附加费 {c.No}：已有 {n} 条价值分录或单据行用它");
            gl.M.ItemCharges.Remove(c);
            gl.M.Log("商品附加费", c.No, "编号", c.No, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => gl.M.ItemCharges.Remove(Find(gl, id));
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

    // ---------- 增值税分录 (VAT Entries), read-only ----------

    static object VatEntryRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), type = Str(q, "type"), bus = Str(q, "vatBus"), prod = Str(q, "vatProd"), closed = Str(q, "closed");
        // From a VAT statement line (增值税报表 › 分录): the entries behind it (GlBook.DrillStatement), by VAT date.
        HashSet<int>? behind = Str(q, "stmtLine") is { } sl && int.TryParse(sl, out var lineNo)
            ? gl.DrillStatement(Str(q, "stmtTemplate") ?? "", Str(q, "stmtName") ?? "", lineNo, from ?? DateTime.MinValue, to ?? DateTime.MaxValue.Date,
                Str(q, "selection") ?? "all").Select(v => v.No).ToHashSet()
            : null;
        if (behind != null) from = to = null;
        var rows = gl.VatEntries.Where(v => behind == null || behind.Contains(v.No)).Where(v => (from == null || v.PostingDate >= from) && (to == null || v.PostingDate <= to)
                && (doc == null || v.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase))
                && (type == null || v.Type.Text() == type || v.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                && (bus == null || v.VatBus == bus) && (prod == null || v.VatProd == prod)
                && (closed == null || (closed is "true" or "closed") == v.Closed))
            .OrderBy(v => v.No)
            .Select(v =>
            {
                var c = m.ContactById(v.ContactId);
                var no = c == null ? null : v.Type == VatEntryType.Sale ? c.Cust.No : c.IsVendor ? c.Vend.No : c.Cust.No;
                return R(("entryNo", v.No), ("postingDate", D(v.PostingDate)), ("vatDate", D(v.VatDate)), ("documentType", v.DocType), ("documentNo", v.DocNo),
                    ("type", v.Type.Text()), ("vatBus", v.VatBus), ("vatProd", v.VatProd), ("vatIdentifier", v.Identifier), ("calcType", v.CalcType.Text()),
                    ("taxType", v.TaxNo == 0 ? null : $"{v.TaxType} {v.TaxName}".Trim()), ("base", v.Base), ("amount", v.Amount), ("nonDeductibleAmount", v.NonDeductible), ("billToPayToNo", no), ("billToPayToName", c?.Name),
                    ("vatRegistrationNo", v.VatRegNo), ("account", m.Code(v.AccountId)), ("tags", string.Join(",", v.Tags)),
                    ("closed", v.Closed ? "是" : "否"), ("closedByEntryNo", v.ClosedByNo == 0 ? null : v.ClosedByNo),
                    ("reversed", v.Reversed ? "是" : "否"), ("reversalOf", v.ReversalOfNo == 0 ? null : v.ReversalOfNo), ("transactionNo", v.TransactionNo),
                    ("docPage", DocPage(gl.Doc(v.DocNo))), ("isReversed", v.Reversed));
            });
        return List(rows, q, ["documentNo", "billToPayToName", "vatIdentifier", "vatRegistrationNo"], "base", "amount", "nonDeductibleAmount");
    }

    // ---------- 银行账户分类账分录 (Bank Account Ledger Entries), read-only ----------

    static string StatusText(BankStmtStatus s) => s switch { BankStmtStatus.Applied => "已匹配", BankStmtStatus.Closed => "已对账", _ => "未对账" };

    static object BankLedgerRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        DateTime? from = Date(q, "from"), to = Date(q, "to"), day = Date(q, "date");
        string? bank = Str(q, "bank"), doc = Str(q, "doc"), status = Str(q, "status");
        var rows = gl.BankEntries.Where(e => (bank == null || e.Bank == bank) && (from == null || e.Date >= from) && (to == null || e.Date <= to)
                && (day == null || e.Date.Date == day.Value.Date) && (doc == null || e.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase))
                && (status == null || (status == "open") == e.Open))
            .OrderBy(e => e.No)
            .Select(e => R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", e.DocType), ("documentNo", e.DocNo),
                ("bankAccountNo", e.Bank), ("description", e.Description), ("currency", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy),
                ("open", e.Open ? "是" : "否"), ("statementStatus", StatusText(e.StatementStatus)), ("statementNo", e.StatementNo == "" ? null : e.StatementNo),
                ("statementLineNo", e.StatementLineNo == 0 ? null : e.StatementLineNo), ("contact", m.ContactById(e.ContactId)?.Name),
                ("reversed", e.Reversed ? "是" : "否"), ("isReversed", e.Reversed), ("transactionNo", e.TransactionNo), ("docPage", DocPage(gl.Doc(e.DocNo)))));
        return List(rows, q, ["documentNo", "description", "contact"], "amount", "amountLcy");
    }
}
