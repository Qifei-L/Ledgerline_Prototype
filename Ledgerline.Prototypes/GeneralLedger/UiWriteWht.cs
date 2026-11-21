namespace Ledgerline.Prototypes.GeneralLedger;

// 预扣税 (WHT) setup edited on the desktop (sources: UiDataWht.cs): the editable lists wht-posting-setup, wht-bus-posting-groups,
// wht-prod-posting-groups and wht-parties (SetupTable: source and write together), the setup card and its repartition lines, and the
// vendor card's whtBusPostingGroup field.
public static partial class UiData
{
    public static void RegisterWhtWrites()
    {
        RegisterTables(new WhtSetupTable(), new WhtGroupTable(true), new WhtGroupTable(false), new WhtPartyTable());
        UiWrite.Writes["wht-posting-setup-card"] = WhtCardWrite;
        UiWrite.Writes["wht-repartition-line"] = WhtRepLineWrite;
        UiWriteVendorCard.Fields["whtBusPostingGroup"] = (gl, c, v) => SetWhtBus(gl, c, v.Str("whtBusPostingGroup") ?? "");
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
            List(gl).Remove(g);
            gl.M.Log(Title, g.Code, "代码", g.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var g = Find(gl, id);
            return Usage(gl, g.Code) is > 0 and var n ? $"{Title} {g.Code} 有 {n} 处在用（卡片、设置行或分录）。删除后，用它的卡片、设置行和分录仍留着这个代码。仍要删除吗？" : null;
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
                ("customerPage", c.IsCustomer ? "ar.customer.card" : null)));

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
}
