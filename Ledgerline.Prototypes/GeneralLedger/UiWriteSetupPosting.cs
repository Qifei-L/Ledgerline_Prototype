namespace Ledgerline.Prototypes.GeneralLedger;

// 设置 › 过账设置: general-posting-setup (key { id = "<gen. bus>|<gen. prod>" }), vat-posting-setup (key { id = "<VAT bus>|<VAT prod>" };
// its card and repartition lines: UiWriteVat.cs), inventory-posting-setup (key { id = "<location>|<inventory posting group>" }), the
// posting groups gen-bus-, gen-prod-, vat-bus-, vat-prod-, inventory-posting-groups and setup-vendor- / setup-customer-posting-groups
// (key { id = code }). A posting setup row in use is refused (BC: General / VAT / Inventory Posting Setup CheckSetupUsage); deleting
// a posting group in use is allowed after a warning, as in BC.
public static partial class UiData
{
    public static void RegisterSetupPostingWrites() => RegisterTables(
        new GeneralSetupTable(), new VatSetupTable(), new InventorySetupTable(),
        new GroupTable("gen-bus-posting-groups", "一般业务过账组", m => m.GenBusGroups),
        new GroupTable("gen-prod-posting-groups", "一般产品过账组", m => m.GenProdGroups),
        new GroupTable("vat-bus-posting-groups", "增值税业务过账组", m => m.VatBusGroups),
        new GroupTable("vat-prod-posting-groups", "增值税产品过账组", m => m.VatProdGroups),
        new GroupTable("inventory-posting-groups", "存货过账组", m => m.InvGroups),
        new PartyGroupTable(false), new PartyGroupTable(true));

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
            list(gl.M).Remove(g);
            gl.M.Log(title, g.Code, "代码", g.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var g = Find(gl, id);
            return Usage(gl, g.Code) is > 0 and var n ? $"{title} {g.Code} 有 {n} 处在用（卡片、设置行或分录）。删除后，用它的卡片、设置行和分录仍留着这个代码。仍要删除吗？" : null;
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
            Of(gl.M).Remove(g);
            gl.M.Log(Title, g.Code, "代码", g.Code, null, "删除");
        }

        public override string? DeleteWarning(GlBook gl, string id)
        {
            var g = Find(gl, id);
            return Usage(gl, g.Code) is > 0 and var n ? $"{Title} {g.Code} 有 {n} 张{(customer ? "客户" : "供应商")}卡片用它。删除后，这些卡片仍留着这个代码（过账时要先换一个存在的组）。仍要删除吗？" : null;
        }

        public override void Remove(GlBook gl, string id) => Of(gl.M).Remove(Find(gl, id));
    }
}
