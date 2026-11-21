using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 预扣税 (WHT) on the desktop: setup, the parties' and items' groups, the entries and the monthly report (backend: Wht.cs,
// WhtJournal.cs, Payments.cs). Setup follows Odoo (repartition lines with account and report tags), operations follow BC APAC
// (WHT bus. × WHT prod. posting group → WHT Posting Setup; WHT realized when the payment posts).
//
//   source / write wht-posting-setup          key { id = "<WHT bus>|<WHT prod>" }   the setup as an editable list (SetupTable)
//   source wht-posting-setup-card?id=         one row (record) and its repartition lines (lines)
//   write  wht-posting-setup-card  key { id }  the row's fields;  write wht-repartition-line key { lineNo }, params { id }
//   source / write wht-bus-posting-groups, wht-prod-posting-groups   key { id = code }
//   source / write wht-parties                key { id = contact id }   customers' and vendors' WHT bus. posting group
//   source wht-entries?from=&to=&doc=&invoice=&type=&contact=&returnForm=&whtBus=&whtProd=   预扣税分录, read-only
//   source wht-report?from=&to=&type=&returnForm=&contact=   the period's WHT by return form and payee, certificates
//   source wht-contacts, wht-return-forms     filter lookups;  setup-codes?table=wht-bus-posting-groups|wht-prod-posting-groups|wht-return-forms
// Wrapped: vendor (+ whtBusPostingGroup, written through UiWriteVendorCard.Fields), customer (+ whtBus), journal-batch-lines and
// journal-lines (+ whtAmount / netAmount per payment line; the balance counts the WHT a line keeps back without a balancing account).
public static partial class UiData
{
    public static void RegisterWht()
    {
        SetupTable[] tables = [new WhtSetupTable(), new WhtGroupTable(true), new WhtGroupTable(false), new WhtPartyTable()];
        foreach (var t in tables)
        {
            Sources[t.Name] = (gl, q) => List(AllRows(t, gl, null), q, t.Search);
            UiWrite.Writes[t.Name] = (gl, r) => Write(t, gl, r);
        }
        Sources["wht-posting-setup-card"] = (gl, q) => WhtCardOut(gl, WhtSetupTable.Find(gl, Str(q, "id")));
        UiWrite.Writes["wht-posting-setup-card"] = WhtCardWrite;
        UiWrite.Writes["wht-repartition-line"] = WhtRepLineWrite;
        Sources["wht-entries"] = WhtEntryRows;
        Sources["wht-report"] = WhtReport;
        Sources["wht-contacts"] = (gl, q) => List(gl.M.Contacts.Where(c => c.WhtBus != "" || gl.WhtEntries.Any(w => w.ContactId == c.Id))
            .Select(c => R(("code", c.Name), ("label", $"{PartyNo(c)} {c.Name}{(c.WhtBus == "" ? "" : $"（{c.WhtBus}）")}"))), q, ["code", "label"]);
        Sources["wht-return-forms"] = (gl, q) => List(ReturnForms(gl).Select(f => R(("code", f), ("label", f))), q, ["code"]);
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => WhtSetupCodes(gl, q) ?? codes(gl, q);

        // 供应商卡片 / 客户卡片: the WHT bus. posting group (BC APAC: on the Invoicing FastTab).
        var vendor = Sources["vendor"];
        Sources["vendor"] = (gl, q) =>
        {
            var r = vendor(gl, q);
            if (r is Row row && row.GetValueOrDefault("record") is Row rec && Str(q, "no") is { } no
                && gl.M.Contacts.FirstOrDefault(c => c.IsVendor && c.Vend.No == no) is { } c) rec["whtBusPostingGroup"] = c.WhtBus;
            return r;
        };
        UiWriteVendorCard.Fields["whtBusPostingGroup"] = (gl, c, v) => SetWhtBus(gl, c, v.Str("whtBusPostingGroup") ?? "");
        var customer = Sources["customer"];
        Sources["customer"] = (gl, q) =>
        {
            var r = customer(gl, q);
            if (r is Row row && row.GetValueOrDefault("record") is Row rec && Str(q, "no") is { } no
                && gl.M.Contacts.FirstOrDefault(c => c.IsCustomer && c.Cust.No == no) is { } c) rec["whtBus"] = c.WhtBus;
            return r;
        };

        // 付款 / 收款日记账: the WHT each payment line withholds and what the bank pays.
        foreach (var name in new[] { "journal-batch-lines", "journal-lines" })
        {
            var inner = Sources[name];
            Sources[name] = (gl, q) => WithWht(gl, q, inner(gl, q));
        }
    }

    static string PartyNo(Contact c) => c.IsVendor ? c.Vend.No : c.Cust.No;

    static IEnumerable<string> ReturnForms(GlBook gl) =>
        gl.M.WhtSetups.Select(s => s.ReturnForm).Concat(gl.WhtEntries.Select(w => w.ReturnForm)).Where(f => f != "").Distinct().Order(StringComparer.Ordinal);

    static object? WhtSetupCodes(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)>? rows = Str(q, "table") switch
        {
            "wht-bus-posting-groups" => m.WhtBusGroups.Select(g => (g.Code, g.Description)),
            "wht-prod-posting-groups" => m.WhtProdGroups.Select(g => (g.Code, g.Description)),
            "wht-return-forms" => ReturnForms(gl).Select(f => (f, f)),
            _ => null
        };
        return rows == null ? null : List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : $"{x.Code} {x.Label}"))), q, ["code", "label"]);
    }

    static void SetWhtBus(GlBook gl, Contact c, string s)
    {
        if (s != "" && gl.M.WhtBusGroups.All(g => g.Code != s))
            throw new UiFieldException("whtBusPostingGroup", $"没有这个预扣税业务过账组：{s}（先在 税务 › 预扣税 › 预扣税业务过账组 里建）");
        gl.M.Log("往来方", c.Name, "预扣税业务过账组", c.WhtBus == "" ? null : c.WhtBus, s == "" ? null : s);
        c.WhtBus = s;
    }

    static List<string> WhtTags(string s) =>
        s.Split([',', '，', ';', '；', '|', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    static string UseText(TaxUse u) => u == TaxUse.Purchase ? "采购（代扣）" : "销售（被代扣）";

    // ---------- 预扣税过账设置 (WHT Posting Setup) ----------

    sealed class WhtSetupTable : SetupTable
    {
        public override string Name => "wht-posting-setup";
        public override string[] Keys => ["whtBus", "whtProd"];
        public override string Deciding => "whtProd";
        public override string[] Order => ["description", "percent", "minimumAmount", "payableAccount", "payableTags", "prepaidAccount", "prepaidTags", "revenueType", "returnForm"];
        public override string[] Search => ["whtBus", "whtProd", "description", "revenueType", "returnForm"];
        public override bool Ready(GlBook gl, Dictionary<string, string> v, string? param) =>
            v.GetValueOrDefault("whtBus") is { Length: > 0 } && v.GetValueOrDefault("whtProd") is { Length: > 0 };

        public static string Rec(WhtSetup w) => $"{w.WhtBus} × {w.WhtProd}";

        public static WhtSetup Find(GlBook gl, string? id)
        {
            if (id is not { Length: > 0 } || !id.Contains('|')) throw new ArgumentException("这一行还没写进设置：先选好预扣税业务过账组和产品过账组，再打开");
            var (bus, prod) = Split2(id);
            return gl.M.WhtSetups.FirstOrDefault(x => x.WhtBus == bus && x.WhtProd == prod) ?? throw new ArgumentException($"没有预扣税过账设置 {bus} × {prod}");
        }

        static int Used(GlBook gl, WhtSetup w) => gl.WhtEntries.Count(e => e.WhtBus == w.WhtBus && e.WhtProd == w.WhtProd);

        public static Row RowOf(GlBook gl, WhtSetup w)
        {
            var m = gl.M;
            TaxRep? First(TaxUse u) => w.Repartition.FirstOrDefault(r => r.Use == u);
            return R(("id", $"{w.WhtBus}|{w.WhtProd}"), ("code", Rec(w)), ("whtBus", w.WhtBus), ("whtProd", w.WhtProd), ("description", w.Description),
                ("percent", w.Percent), ("minimumAmount", w.MinimumAmount == 0 ? null : w.MinimumAmount),
                ("payableAccount", m.Code(w.PayableAccountId)), ("payableTags", string.Join(", ", First(TaxUse.Purchase)?.Tags ?? [])),
                ("prepaidAccount", m.Code(w.PrepaidAccountId)), ("prepaidTags", string.Join(", ", First(TaxUse.Sale)?.Tags ?? [])),
                ("revenueType", w.RevenueType), ("returnForm", w.ReturnForm), ("repartition", GlOps.RepText(m, w.Repartition)),
                ("check", Check(w)), ("used", Used(gl, w)));
        }

        /// What the lines look like (shown, not enforced).
        public static string Check(WhtSetup w)
        {
            var notes = new List<string>();
            if (w.Percent != 0 && !w.Repartition.Any(r => r.Use == TaxUse.Purchase)) notes.Add("没有采购（代扣）分配行：付款给这类供应商时不能扣税");
            foreach (var u in new[] { TaxUse.Purchase, TaxUse.Sale })
            {
                var g = w.Repartition.Where(r => r.Use == u).ToList();
                if (g.Count > 0 && g.Sum(r => r.Percent) != 100) notes.Add($"{UseText(u)}分配行合计 {g.Sum(r => r.Percent):0.##}%，不是 100%");
            }
            if (w.Percent != 0 && w.ReturnForm == "") notes.Add("没有申报表：预扣税报表按申报表分组");
            return string.Join("；", notes);
        }

        public override IEnumerable<Row> Rows(GlBook gl, string? param) =>
            gl.M.WhtSetups.OrderBy(w => w.WhtBus, StringComparer.Ordinal).ThenBy(w => w.WhtProd, StringComparer.Ordinal).Select(w => RowOf(gl, w));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var m = gl.M;
            var bus = ExistingGroup(m.WhtBusGroups, v.GetValueOrDefault("whtBus") ?? "", "预扣税业务过账组");
            var prod = ExistingGroup(m.WhtProdGroups, v.GetValueOrDefault("whtProd") ?? "", "预扣税产品过账组");
            if (bus == "" || prod == "") throw new ArgumentException("预扣税过账设置要有业务组和产品组");
            if (m.WhtSetups.Any(x => x.WhtBus == bus && x.WhtProd == prod)) throw new ArgumentException($"已经有预扣税过账设置 {bus} × {prod}");
            m.WhtSetups.Add(new WhtSetup { WhtBus = bus, WhtProd = prod });
            m.Log("预扣税过账设置", $"{bus} × {prod}", "预扣税 %", null, "0", "新增");
            return $"{bus}|{prod}";
        }

        /// The first repartition line of a use: its account (blank = remove that use's lines) or its tags.
        static void SetRep(GlBook gl, WhtSetup w, TaxUse use, string? account, string? tags)
        {
            var lines = w.Repartition.Where(r => r.Use == use).ToList();
            if (account != null)
            {
                if (account == "") { w.Repartition.RemoveAll(r => r.Use == use); return; }
                var id = PostingAcc(gl, account);
                if (lines.Count == 0) w.Repartition.Add(new TaxRep { Use = use, Percent = 100, AccountId = id });
                else lines[0].AccountId = id;
            }
            if (tags != null)
            {
                if (lines.Count == 0) throw new ArgumentException($"先填{(use == TaxUse.Purchase ? "应付预扣税科目" : "预付预扣税科目")}（它建分配行），再填标签");
                foreach (var r in lines) r.Tags = WhtTags(tags);
            }
        }

        public override string Update(GlBook gl, string id, string field, string value)
        {
            var m = gl.M;
            var w = Find(gl, id);
            var rec = Rec(w);
            void Log(string f, string? old, string? nu) => m.Log("预扣税过账设置", rec, f, old == "" ? null : old, nu == "" ? null : nu);
            switch (field)
            {
                case "whtBus" or "whtProd":
                {
                    var bus = field == "whtBus" ? ExistingGroup(m.WhtBusGroups, value, "预扣税业务过账组") : w.WhtBus;
                    var prod = field == "whtProd" ? ExistingGroup(m.WhtProdGroups, value, "预扣税产品过账组") : w.WhtProd;
                    if (bus == w.WhtBus && prod == w.WhtProd) return id;
                    if (bus == "" || prod == "") throw new ArgumentException("预扣税过账设置要有业务组和产品组");
                    if (Used(gl, w) is > 0 and var n) throw new ArgumentException($"{rec} 已有 {n} 条预扣税分录，不能改组合（BC：You cannot rename …）");
                    if (m.WhtSetups.Any(x => x.WhtBus == bus && x.WhtProd == prod)) throw new ArgumentException($"已经有预扣税过账设置 {bus} × {prod}");
                    Log(field == "whtBus" ? "预扣税业务过账组" : "预扣税产品过账组", field == "whtBus" ? w.WhtBus : w.WhtProd, value);
                    (w.WhtBus, w.WhtProd) = (bus, prod);
                    return $"{bus}|{prod}";
                }
                case "description": Log("说明", w.Description, value); w.Description = value; break;
                case "percent":
                {
                    var p = value == "" ? 0 : Num(value);
                    if (p < 0 || p > 100) throw new ArgumentException("预扣税 % 要在 0 ~ 100");
                    Log("预扣税 %", w.Percent.ToString("0.##"), p.ToString("0.##"));
                    w.Percent = p;
                    break;
                }
                case "minimumAmount":
                {
                    var a = value == "" ? 0 : Num(value);
                    if (a < 0) throw new ArgumentException("最低发票金额不能是负数");
                    Log("最低发票金额", w.MinimumAmount.ToString("0.##"), a.ToString("0.##"));
                    w.MinimumAmount = a;
                    break;
                }
                case "payableAccount": Log("应付预扣税科目", m.Code(w.PayableAccountId), value); SetRep(gl, w, TaxUse.Purchase, value, null); break;
                case "prepaidAccount": Log("预付预扣税科目", m.Code(w.PrepaidAccountId), value); SetRep(gl, w, TaxUse.Sale, value, null); break;
                case "payableTags": SetRep(gl, w, TaxUse.Purchase, null, value); Log("代扣标签", null, value); break;
                case "prepaidTags": SetRep(gl, w, TaxUse.Sale, null, value); Log("被代扣标签", null, value); break;
                case "revenueType": Log("收入类型", w.RevenueType, value); w.RevenueType = value; break;
                case "returnForm": Log("申报表", w.ReturnForm, value); w.ReturnForm = value; break;
                default: throw new ArgumentException($"预扣税过账设置上没有这个字段：{field}");
            }
            return id;
        }

        public override void Delete(GlBook gl, string id)
        {
            var w = Find(gl, id);
            if (Used(gl, w) is > 0 and var n) throw new ArgumentException($"{Rec(w)} 已有 {n} 条预扣税分录，不能删除（BC：You cannot delete …）");
            gl.M.WhtSetups.Remove(w);
            gl.M.Log("预扣税过账设置", Rec(w), "预扣税 %", w.Percent.ToString("0.##"), null, "删除");
        }

        public override void Remove(GlBook gl, string id)
        {
            var (bus, prod) = Split2(id);
            gl.M.WhtSetups.RemoveAll(x => x.WhtBus == bus && x.WhtProd == prod);
        }
    }

    static List<Row> WhtRepRows(GlBook gl, WhtSetup w) => w.Repartition.Select((r, i) => R(("lineNo", i + 1), ("use", r.Use.Text()),
        ("percent", r.Percent), ("account", gl.M.Code(r.AccountId)), ("tags", string.Join(", ", r.Tags)),
        ("where", r.Use == TaxUse.Purchase ? $"付款时代扣 {r.Percent:0.##}% → 贷 {gl.M.Code(r.AccountId) ?? "（没有科目）"}（应交税务机关）"
            : $"收款时被客户代扣 {r.Percent:0.##}% → 借 {gl.M.Code(r.AccountId) ?? "（没有科目）"}（可抵所得税）"))).ToList();

    static Row WhtCardOut(GlBook gl, WhtSetup w)
    {
        var rec = WhtSetupTable.RowOf(gl, w);
        var lines = WhtRepRows(gl, w);
        return R(("record", rec), ("lines", lines), ("rows", lines), ("key", R(("id", rec["id"]))));
    }

    static object WhtCardWrite(GlBook gl, WriteReq r)
    {
        if (r.Op != "update") throw new UiFieldException("op", "预扣税过账设置在列表里新建和删除；这里只改字段");
        var id = r.Key.Str("id") ?? throw new UiFieldException("id", "缺少要修改的行（key.id）");
        var t = new WhtSetupTable();
        var v = Values(r.Values);
        foreach (var k in v.Keys.OrderBy(k => Array.IndexOf(t.Order, k) is var i && i < 0 ? int.MaxValue : i))
        {
            var cur = id;
            id = OnField(k, () => t.Update(gl, cur, k, v[k]));
        }
        return WhtCardOut(gl, WhtSetupTable.Find(gl, id));
    }

    /// One repartition line: on a copy of the lines first (refused → nothing changes). A WHT line always has an account.
    static object WhtRepLineWrite(GlBook gl, WriteReq r)
    {
        var w = WhtSetupTable.Find(gl, r.Params.Str("id"));
        var c = w.Repartition.Select(x => new TaxRep { Use = x.Use, Doc = x.Doc, Percent = x.Percent, AccountId = x.AccountId, Tags = x.Tags.ToList() }).ToList();
        int? at = r.Key.Int("lineNo") is { } k && k >= 1 && k <= c.Count ? k - 1 : null;
        int index;
        switch (r.Op)
        {
            case "insert":
            {
                var like = at is { } a ? c[a] : c.LastOrDefault();
                var rep = new TaxRep { Use = like?.Use ?? TaxUse.Purchase, AccountId = like?.AccountId ?? 0 };
                rep.Percent = Math.Max(0, 100 - c.Where(x => x.Use == rep.Use).Sum(x => x.Percent));
                index = at ?? c.Count;
                c.Insert(index, rep);
                break;
            }
            case "update" or "delete":
                index = at ?? throw new UiFieldException("lineNo", $"{WhtSetupTable.Rec(w)} 没有第 {r.Key.Int("lineNo")} 行分配行（请刷新）");
                if (r.Op == "delete") c.RemoveAt(index);
                break;
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        if (r.Op != "delete")
        {
            var rep = c[index];
            foreach (var (f, x) in Values(r.Values))
                OnField(f, () =>
                {
                    switch (f)
                    {
                        case "use": rep.Use = TaxText.ParseUse(x.Replace("（代扣）", "").Replace("（被代扣）", "")); break;
                        case "percent": rep.Percent = x == "" ? 0 : Num(x); break;
                        case "account": rep.AccountId = PostingAcc(gl, x); break;
                        case "tags": rep.Tags = WhtTags(x); break;
                        case "lineNo": break;
                        default: throw new ArgumentException($"分配行上没有这个字段：{f}");
                    }
                    return 0;
                });
        }
        for (var i = 0; i < c.Count; i++)
            if (c[i].Percent is < -100 or > 100) throw new UiFieldException("percent", $"分配行 {i + 1}：税额 % 要在 −100 ~ 100");
        var old = GlOps.RepText(gl.M, w.Repartition);
        w.Repartition = c;
        gl.M.Log("预扣税过账设置", WhtSetupTable.Rec(w), "分配行", old == "" ? null : old, GlOps.RepText(gl.M, c), r.Op == "insert" ? "新增" : r.Op == "delete" ? "删除" : "修改");
        var res = WhtCardOut(gl, w);
        res["key"] = r.Op == "delete" ? null : R(("lineNo", index + 1));
        return res;
    }

    // ---------- 预扣税业务 / 产品过账组 ----------

    sealed class WhtGroupTable(bool bus) : SetupTable
    {
        string Title => bus ? "预扣税业务过账组" : "预扣税产品过账组";
        public override string Name => bus ? "wht-bus-posting-groups" : "wht-prod-posting-groups";
        public override string[] Keys => ["code"];
        public override string Deciding => "code";
        public override string[] Search => ["code", "description"];
        List<GroupCode> List(GlBook gl) => bus ? gl.M.WhtBusGroups : gl.M.WhtProdGroups;

        /// Cards, setup rows and WHT entries that use the group.
        int Usage(GlBook gl, string code) => bus
            ? gl.M.Contacts.Count(c => c.WhtBus == code) + gl.M.WhtSetups.Count(s => s.WhtBus == code) + gl.WhtEntries.Count(e => e.WhtBus == code)
            : gl.M.Items.Count(i => i.WhtProd == code) + gl.M.WhtSetups.Count(s => s.WhtProd == code) + gl.WhtEntries.Count(e => e.WhtProd == code);

        GroupCode Find(GlBook gl, string id) => List(gl).FirstOrDefault(g => g.Code == id) ?? throw new ArgumentException($"没有{Title}：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) =>
            List(gl).Select(g => R(("id", g.Code), ("code", g.Code), ("description", g.Description), ("used", Usage(gl, g.Code)),
                ("setups", string.Join("、", gl.M.WhtSetups.Where(s => (bus ? s.WhtBus : s.WhtProd) == g.Code)
                    .Select(s => $"{(bus ? s.WhtProd : s.WhtBus)} {s.Percent:0.##}%{(s.ReturnForm == "" ? "" : " " + s.ReturnForm)}")))));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param)
        {
            var code = v.GetValueOrDefault("code") ?? "";
            if (code == "" || code.Contains('|')) throw new ArgumentException("代码不能为空，也不能含 |");
            if (List(gl).Any(g => g.Code == code)) throw new ArgumentException($"已经有{Title} {code}");
            List(gl).Add(new GroupCode { Code = code });
            gl.M.Log(Title, code, "代码", null, code, "新增");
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
                    if (List(gl).Any(x => x.Code == value)) throw new ArgumentException($"已经有{Title} {value}");
                    if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"{Title} {g.Code} 有 {n} 处在用（卡片、设置行或分录），不能改代码");
                    gl.M.Log(Title, g.Code, "代码", g.Code, value);
                    g.Code = value;
                    return value;
                case "description":
                    gl.M.Log(Title, g.Code, "说明", g.Description == "" ? null : g.Description, value == "" ? null : value);
                    g.Description = value;
                    return id;
                default: throw new ArgumentException($"{Title}上没有这个字段：{field}");
            }
        }

        public override void Delete(GlBook gl, string id)
        {
            var g = Find(gl, id);
            if (Usage(gl, g.Code) is > 0 and var n) throw new ArgumentException($"{Title} {g.Code} 有 {n} 处在用（卡片、设置行或分录），不能删除");
            List(gl).Remove(g);
            gl.M.Log(Title, g.Code, "代码", g.Code, null, "删除");
        }

        public override void Remove(GlBook gl, string id) => List(gl).RemoveAll(g => g.Code == id);
    }

    // ---------- 往来方的预扣税业务过账组 (customers and vendors) ----------

    sealed class WhtPartyTable : SetupTable
    {
        public override string Name => "wht-parties";
        public override string[] Keys => ["id"];
        public override string Deciding => "name";
        public override string[] Search => ["name", "vendorNo", "customerNo", "vatRegistrationNo", "whtBus"];
        public override bool Ready(GlBook gl, Dictionary<string, string> v, string? param) => true;

        static Contact Find(GlBook gl, string id) =>
            gl.M.Contacts.FirstOrDefault(c => c.Id.ToString() == id) ?? throw new ArgumentException($"找不到往来方：{id}");

        public override IEnumerable<Row> Rows(GlBook gl, string? param) =>
            gl.M.Contacts.Where(c => c.IsVendor || c.IsCustomer).OrderBy(c => c.IsVendor ? 0 : 1).ThenBy(c => PartyNo(c), StringComparer.Ordinal).Select(c => R(
                ("id", c.Id.ToString()), ("name", c.Name), ("vendorNo", c.IsVendor ? c.Vend.No : null), ("customerNo", c.IsCustomer ? c.Cust.No : null),
                ("role", c.IsVendor && c.IsCustomer ? "供应商、客户" : c.IsVendor ? "供应商" : "客户"), ("country", c.Country),
                ("vatRegistrationNo", c.VatRegNo), ("whtBus", c.WhtBus),
                ("setups", c.WhtBus == "" ? "" : string.Join("、", gl.M.WhtSetups.Where(s => s.WhtBus == c.WhtBus).Select(s => $"{s.WhtProd} {s.Percent:0.##}%"))),
                ("entries", gl.WhtEntries.Count(w => w.ContactId == c.Id)), ("vendorPage", c.IsVendor ? "ap.vendor.card" : null),
                ("customerPage", c.IsCustomer ? "customer.card" : null)));

        public override string Add(GlBook gl, Dictionary<string, string> v, string? param) =>
            throw new ArgumentException("往来方在供应商、客户卡片上新建；这里只改预扣税业务过账组");

        public override string Update(GlBook gl, string id, string field, string value)
        {
            if (field != "whtBus") throw new ArgumentException($"这里只改预扣税业务过账组（{field} 在卡片上改）");
            try { SetWhtBus(gl, Find(gl, id), value); }
            catch (UiFieldException e) { throw new ArgumentException(e.Message); }
            return id;
        }

        public override void Delete(GlBook gl, string id) => throw new ArgumentException("往来方不在这里删除");
        public override void Remove(GlBook gl, string id) { }
    }

    // ---------- 预扣税分录 (WHT Entries), read-only ----------

    static bool WhtTypeIs(WhtEntry w, string? type) => type switch
    {
        null => true,
        "purchase" or "采购" or "代扣" => w.Type == WhtEntryType.Purchase,
        "sale" or "销售" or "被代扣" => w.Type == WhtEntryType.Sale,
        _ => throw new ArgumentException($"类型看不懂：{type}（代扣 / 被代扣）")
    };

    static Contact? WhtContact(GlBook gl, string? s) => s == null ? null
        : gl.M.Contacts.FirstOrDefault(c => c.Name == s || (c.IsVendor && c.Vend.No == s) || (c.IsCustomer && c.Cust.No == s))
          ?? throw new ArgumentException($"找不到往来方：{s}");

    static IEnumerable<WhtEntry> WhtFiltered(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), inv = Str(q, "invoice"), type = Str(q, "type"), form = Str(q, "returnForm"), bus = Str(q, "whtBus"), prod = Str(q, "whtProd");
        var c = WhtContact(gl, Str(q, "contact"));
        return gl.WhtEntries.Where(w => (from == null || w.Date >= from) && (to == null || w.Date <= to)
            && (doc == null || w.DocNo.Equals(doc, StringComparison.OrdinalIgnoreCase) || w.InvoiceNo.Equals(doc, StringComparison.OrdinalIgnoreCase))
            && (inv == null || w.InvoiceNo.Equals(inv, StringComparison.OrdinalIgnoreCase))
            && WhtTypeIs(w, type) && (form == null || w.ReturnForm == form) && (bus == null || w.WhtBus == bus) && (prod == null || w.WhtProd == prod)
            && (c == null || w.ContactId == c.Id));
    }

    static object WhtEntryRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var rows = WhtFiltered(gl, q).OrderBy(w => w.No).Select(w =>
        {
            var c = m.ContactById(w.ContactId);
            var no = c == null ? null : w.Type == WhtEntryType.Sale ? c.Cust.No : c.Vend.No;
            return R(("entryNo", w.No), ("postingDate", D(w.Date)), ("documentNo", w.DocNo), ("invoiceNo", w.InvoiceNo), ("type", w.Type.Text()),
                ("contactNo", no), ("contactName", c?.Name), ("vatRegistrationNo", w.VatRegNo), ("whtBus", w.WhtBus), ("whtProd", w.WhtProd),
                ("revenueType", w.RevenueType), ("returnForm", w.ReturnForm), ("base", w.Base), ("percent", w.Percent), ("amount", w.Amount),
                ("account", m.Code(w.AccountId)), ("accountName", m.Acc(w.AccountId)?.Name), ("tags", string.Join(", ", w.Tags)),
                ("certificateNo", w.CertificateNo == "" ? null : w.CertificateNo), ("transactionNo", w.TransactionNo),
                ("journalLineNo", w.JournalLineNo == 0 ? null : w.JournalLineNo),
                ("docPage", DocPage(gl.Doc(w.DocNo))), ("invoicePage", DocPage(gl.Doc(w.InvoiceNo))));
        });
        return List(rows, q, ["documentNo", "invoiceNo", "contactName", "contactNo", "vatRegistrationNo", "certificateNo", "revenueType"], "base", "amount");
    }

    // ---------- 预扣税报表 (the month's WHT return by form and payee) ----------

    /// One heading row per return form (its totals), then one row per payee: revenue types, rates, payments, certificate numbers,
    /// base and WHT. Default: what we withheld (代扣), the part we file; 被代扣 shows what customers withheld from us.
    static object WhtReport(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var from = Date(q, "from");
        var to = Date(q, "to");
        var rows = new List<Row>();
        var entries = WhtFiltered(gl, q).ToList();
        string Fd(DateTime? d) => d == null ? "" : D(d.Value);
        // Filing: the month after the period, on the company's tax due day (KH 20th): shown, not enforced.
        var due = to is { } t ? new DateTime(t.Year, t.Month, 1).AddMonths(1).AddDays(Math.Max(1, gl.Company.VatDueDay) - 1) : (DateTime?)null;
        foreach (var f in entries.GroupBy(w => (w.Type, w.ReturnForm)).OrderBy(g => g.Key.Type).ThenBy(g => g.Key.ReturnForm, StringComparer.Ordinal))
        {
            var setups = m.WhtSetups.Where(s => s.ReturnForm == f.Key.ReturnForm && s.Percent != 0).ToList();
            var payees = f.GroupBy(w => w.ContactId).ToList();
            rows.Add(R(("heading", true), ("returnForm", f.Key.ReturnForm), ("type", f.Key.Type.Text()),
                ("name", $"{f.Key.ReturnForm}{(f.Key.Type == WhtEntryType.Sale ? "（客户代扣我们的，抵所得税）" : setups.Count == 0 ? "" : "：" + string.Join("、", setups.Select(s => s.RevenueType == "" ? s.Code : s.RevenueType).Distinct()))}"),
                ("payees", payees.Count), ("payments", f.Select(w => w.DocNo).Distinct().Count()),
                ("certificates", f.Select(w => w.CertificateNo).Where(c => c != "").Distinct().Count() is var n and > 0 ? $"{n} 张" : null),
                ("base", f.Sum(w => w.Base)), ("amount", f.Sum(w => w.Amount)), ("from", Fd(from)), ("to", Fd(to)),
                ("dueDate", f.Key.Type == WhtEntryType.Purchase && due != null ? D(due.Value) : null)));
            foreach (var p in payees.OrderBy(g => m.ContactById(g.Key) is { } c ? PartyNo(c) : "", StringComparer.Ordinal))
            {
                var c = m.ContactById(p.Key);
                var certs = p.Select(w => w.CertificateNo).Where(x => x != "").Distinct().ToList();
                rows.Add(R(("heading", false), ("indent", 1), ("returnForm", f.Key.ReturnForm), ("type", f.Key.Type.Text()),
                    ("contactNo", c == null ? null : f.Key.Type == WhtEntryType.Sale ? c.Cust.No : c.Vend.No), ("contact", c?.Name), ("name", c?.Name),
                    ("vatRegistrationNo", p.Select(w => w.VatRegNo).FirstOrDefault(x => x != "")), ("country", c?.Country),
                    ("revenueType", string.Join("、", p.Select(w => w.RevenueType).Distinct())),
                    ("percent", string.Join("、", p.Select(w => w.Percent).Distinct().Select(x => $"{x:0.##}%"))),
                    ("payments", p.Select(w => w.DocNo).Distinct().Count()), ("firstDate", D(p.Min(w => w.Date))), ("lastDate", D(p.Max(w => w.Date))),
                    ("certificates", certs.Count == 0 ? null : certs.Count <= 3 ? string.Join("、", certs) : $"{certs[0]} … {certs[^1]}（{certs.Count} 张）"),
                    ("base", p.Sum(w => w.Base)), ("amount", p.Sum(w => w.Amount)), ("from", Fd(from)), ("to", Fd(to))));
            }
        }
        var withheld = entries.Where(w => w.Type == WhtEntryType.Purchase).ToList();
        var summary = entries.Count == 0 ? "这个期间没有预扣税分录"
            : $"代扣 {withheld.Select(w => w.ContactId).Distinct().Count()} 个收款人、{withheld.Select(w => w.DocNo).Distinct().Count()} 笔付款，税额合计 {withheld.Sum(w => w.Amount):N2}"
              + (entries.Any(w => w.Type == WhtEntryType.Sale) ? $"；被客户代扣 {entries.Where(w => w.Type == WhtEntryType.Sale).Sum(w => w.Amount):N2}" : "")
              + (due == null ? "" : $"；申报和缴纳截止 {D(due.Value)}");
        return R(("total", rows.Count), ("rows", rows),
            ("totals", R(("base", withheld.Sum(w => w.Base)), ("amount", withheld.Sum(w => w.Amount)))),
            ("record", R(("summary", summary), ("dueDate", due == null ? null : D(due.Value)), ("currency", gl.Company.Currency))));
    }

    // ---------- 付款日记账: the WHT a line withholds ----------

    static object WithWht(GlBook gl, IQueryCollection q, object inner)
    {
        if (inner is not Row r || r.GetValueOrDefault("rows") is not List<Row> rows) return inner;
        var template = Str(q, "template");
        var b = Str(q, "batch") is { } name ? gl.Batches.FirstOrDefault(x => x.Name == name && x.Template == template) : gl.Batches.FirstOrDefault(x => x.Template == template);
        if (b == null) return inner;
        var byNo = b.Lines.ToDictionary(l => l.LineNo);
        decimal kept = 0;
        foreach (var row in rows)
        {
            if (row.GetValueOrDefault("lineNo") is not int n || !byNo.TryGetValue(n, out var l)) continue;
            try
            {
                var shares = gl.WhtOfJournalLine(l);
                if (shares.Count == 0) { row["whtAmount"] = null; continue; }
                var wht = shares.Sum(x => x.Part.Amount);
                row["whtAmount"] = wht;
                row["netAmount"] = Math.Abs(l.Amount) - wht;
                row["whtSetup"] = string.Join("、", shares.Select(x => $"{x.Invoice.No}: {x.Setup.Code} {x.Setup.ReturnForm}").Distinct());
                if (!l.HasBal) kept += shares[0].Sale ? -wht : wht;
            }
            catch (ArgumentException e) { row["whtSetup"] = e.Message; }
            if (row.GetValueOrDefault("balance") is decimal bal) row["balance"] = bal - kept;
        }
        if (kept != 0 && r.GetValueOrDefault("record") is Row rec)
        {
            if (rec.GetValueOrDefault("balance") is decimal x) rec["balance"] = x - kept;
            if (rec.GetValueOrDefault("totalBalance") is decimal y) rec["totalBalance"] = y - kept;
        }
        return r;
    }

    // ---------- 预览过账: the WHT entries a posting would write ----------

    public static object[] WhtPreviewColumns =>
    [
        new { key = "date", title = "过账日期", kind = "date" }, new { key = "doc", title = "单据编号", kind = "code" },
        new { key = "invoice", title = "发票编号", kind = "code" }, new { key = "type", title = "类型", kind = "status" },
        new { key = "contact", title = "往来方", kind = "text" }, new { key = "setup", title = "预扣税过账设置", kind = "code" },
        new { key = "returnForm", title = "申报表", kind = "code" }, new { key = "base", title = "基数", kind = "money" },
        new { key = "amount", title = "预扣税额", kind = "money" }, new { key = "account", title = "科目", kind = "code" },
        new { key = "certificateNo", title = "凭证号", kind = "code" }
    ];

    public static IEnumerable<Dictionary<string, object?>> WhtPreviewRows(GlBook gl, List<WhtEntry> entries) => entries.Select(w => new Dictionary<string, object?>
    {
        ["date"] = D(w.Date), ["doc"] = w.DocNo, ["invoice"] = w.InvoiceNo, ["type"] = w.Type.Text(), ["contact"] = gl.M.ContactById(w.ContactId)?.Name,
        ["setup"] = $"{w.WhtBus} × {w.WhtProd} {w.Percent:0.##}%", ["returnForm"] = w.ReturnForm, ["base"] = w.Base, ["amount"] = w.Amount,
        ["account"] = gl.M.Code(w.AccountId), ["certificateNo"] = w.CertificateNo
    });
}
