using System.Text.Json.Nodes;
using Microsoft.Extensions.Primitives;

namespace Ledgerline.Prototypes.GeneralLedger;

// 商品卡片录入 (BC: Item Card) for the desktop, on the vendor card's pattern (VendorCard.cs):
//   run   item-new                  新建商品 (BC: New on the Item List / Item Card): next number, BC's defaults, opens the card
//   write item-card       key { no }   insert / update: the card's fields (values keyed like the item source's record)
// The item source ("item") gets the raw codes of the lookup fields and the fields this file adds; setup-codes?table= gets the
// item tables (units-of-measure, item-categories, gen-prod-posting-groups, inventory-posting-groups, vat-prod-posting-groups,
// wht-prod-posting-groups, item-tracking-codes, no-series, costing-methods). BC's checks (Item table OnValidate):
//   计价方法 / 基本计量单位 / 类型: not once the item has item ledger entries (BC: TestNoEntriesExist);
//   单位成本: only while there are no entries, and never for 标准 (it is the standard cost);
//   过账组: must exist (the card does not create them, unlike the REST API);
//   商品跟踪代码: not while lots / serials are on hand or on open document lines.

/// The Item Card fields the prototype had no place for. Stored and shown; posting does not read them (see each).
public partial class Item
{
    /// 单位成本 (Unit Cost) entered on the card while the item has no ledger entries (BC); afterwards it is computed (GlBook.UnitCost).
    public decimal UnitCost { get; set; }
    /// 供应商商品编号 (Vendor Item No.): the vendor's number for this item (the item vendor catalog has one per vendor).
    public string VendorItemNo { get; set; } = "";
    /// 关税号 (Tariff No.) and 原产国/地区代码 (Country/Region of Origin Code): Intrastat fields.
    public string TariffNo { get; set; } = "";
    public string CountryOfOrigin { get; set; } = "";
    /// 防止负库存 (Prevent Negative Inventory): stored only; posting does not enforce it yet.
    public bool PreventNegativeInventory { get; set; }
}

public partial class BcMaster
{
    /// After an item's No. or description changed: the lookups by id / name are rebuilt on next use.
    public void ItemsRenamed() => _itemById = null;
}

public static partial class UiData
{
    /// Item numbers changed on the card (old → new): a card still open on the old number finds the item.
    static readonly Dictionary<string, string> RenamedItems = new();

    public static void RegisterItemCard()
    {
        var item = Sources["item"];
        Sources["item"] = (gl, q) => ItemCardRecord(gl, item(gl, ItemQuery(gl, q)));
        var codes = Sources["setup-codes"];
        Sources["setup-codes"] = (gl, q) => ItemSetupCodes(gl, q) ?? codes(gl, q);
    }

    public static void ItemRenamed(string from, string to)
    {
        foreach (var k in RenamedItems.Where(x => x.Value == from).Select(x => x.Key).ToList()) RenamedItems[k] = to;
        RenamedItems[from] = to;
    }

    static IQueryCollection ItemQuery(GlBook gl, IQueryCollection q)
    {
        var no = Str(q, "no");
        if (no == null || gl.M.Items.Any(i => i.No == no) || !RenamedItems.TryGetValue(no, out var now)) return q;
        var d = q.ToDictionary(x => x.Key, x => x.Value);
        d["no"] = now;
        return new QueryCollection(d);
    }

    /// The item card's record (source "item"), as the card writes answer it.
    public static object ItemCardRecordOut(GlBook gl, Item i) =>
        Sources["item"](gl, new QueryCollection(new Dictionary<string, StringValues> { ["no"] = i.No }));

    /// The lookup fields carry their codes (BC shows the code; the lookup shows the description), plus the fields of this file
    /// and what the card needs to tell why a field is locked.
    static object ItemCardRecord(GlBook gl, object inner)
    {
        if (inner is not Row r || r.GetValueOrDefault("record") is not Row rec || rec.GetValueOrDefault("no") is not string no) return inner;
        var i = gl.M.Items.FirstOrDefault(x => x.No == no);
        if (i == null) return inner;
        rec["category"] = i.Category;
        rec["genProd"] = i.GenProd;
        rec["vatProd"] = i.VatProd;
        rec["invGroup"] = i.InvGroup;
        rec["whtProd"] = i.WhtProd;
        rec["baseUnit"] = i.Unit == "" ? null : i.Unit;
        rec["vendorItemNo"] = i.VendorItemNo;
        rec["tariffNo"] = i.TariffNo;
        rec["countryRegionOfOriginCode"] = i.CountryOfOrigin;
        rec["preventNegativeInventory"] = YesNoText(i.PreventNegativeInventory);
        rec["hasEntries"] = gl.ItemIles(i.Id).Count > 0;
        if (i.Unit == "") { rec["purchUnitOfMeasure"] = null; rec["salesUnitOfMeasure"] = null; }
        return r;
    }

    /// setup-codes?table= for the item card; null = not an item table (the vendor card's tables answer).
    static object? ItemSetupCodes(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)>? rows = Str(q, "table") switch
        {
            "units-of-measure" => m.UnitsOfMeasure.Select(x => (x.Code, x.Description)),
            "item-categories" => m.CategoryTree().Select(x => (x.Cat.Code, x.Cat.Description)),
            "gen-prod-posting-groups" => m.GenProdGroups.Select(x => (x.Code, x.Description)),
            "inventory-posting-groups" => m.InvGroups.Select(x => (x.Code, x.Description)),
            "vat-prod-posting-groups" => m.VatProdGroups.Select(x => (x.Code, x.Description)),
            "wht-prod-posting-groups" => m.WhtProdGroups.Select(x => (x.Code, x.Description)),
            "no-series" => (m.NoSeries ?? []).Select(x => (x.Code, $"{x.Description}（下一个 {(x.LastNoUsed == null ? x.StartingNo : GlBook.IncStr(x.LastNoUsed))}）")),
            // The prototype's item tracking codes are fixed (BC: Item Tracking Codes table): 无 / 批号 / 序列号 / 批号+到期日.
            "item-tracking-codes" => new[] { TrackingCode.None, TrackingCode.Lot, TrackingCode.Serial, TrackingCode.LotExpiry }.Select(t => (t.Text(), t switch
            {
                TrackingCode.Lot => "按批号跟踪（BC：LOTALL）", TrackingCode.Serial => "按序列号跟踪（BC：SNALL）",
                TrackingCode.LotExpiry => "按批号跟踪，要填到期日期", _ => "不跟踪"
            })),
            "costing-methods" => new[] { CostingMethod.Fifo, CostingMethod.Average, CostingMethod.Standard, CostingMethod.Specific }.Select(c => (c.Text(), c.Text())),
            _ => null
        };
        return rows == null ? null : List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : x.Label))), q, ["code", "label"]);
    }
}

public static class UiWriteItemCard
{
    /// Item card fields another module writes: key → setter(book, item, values). Checked before the card's own.
    public static readonly Dictionary<string, Action<GlBook, Item, JsonObject>> Fields = new();

    public static void Register()
    {
        UiData.RegisterItemCard();
        UiWrite.Writes["item-card"] = Card;
        UiWrite.Runs["item-new"] = (gl, r) =>
        {
            var i = NewItem(gl);
            return new { message = $"已新建商品 {i.No}：请填说明、基本计量单位和过账组", open = new { page = "inv.item.card", @params = new Dictionary<string, string> { ["no"] = i.No } } };
        };
    }

    static Item ItemByNo(GlBook gl, string? no) =>
        gl.M.Items.FirstOrDefault(i => i.No == no) ?? throw new ArgumentException($"找不到商品：{no}");

    /// 新建 (BC: Item.OnInsert without a template): the next number of the item series; 类型 库存, 计价方法 from 存货设置
    /// (默认计价方法, FIFO unless set), everything else blank — 说明, 基本计量单位 and the posting groups are filled in on the card
    /// (posting refuses an item without a base unit).
    public static Item NewItem(GlBook gl)
    {
        var m = gl.M;
        var i = new Item
        {
            Id = m.NextId(), No = m.NextItemNo(), Name = "", Unit = "", Type = ItemType.Inventory,
            Costing = m.InvSetup.DefaultCostingMethod, PriceCalc = PriceProfitCalc.ProfitFromPrice
        };
        m.Items.Add(i);
        m.Log("商品", i.No, "编号", null, i.No, "新增");
        m.Log("商品", i.No, "计价方法", null, i.Costing.Text(), "新增");
        return i;
    }

    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    static object Card(GlBook gl, WriteReq r)
    {
        Item i;
        switch (r.Op)
        {
            case "insert": i = NewItem(gl); break;
            case "update": i = ItemByNo(gl, r.Key.Str("no")); break;
            default: throw new UiFieldException("op", "商品卡片只能新建或修改（删除商品原型未实现）");
        }
        var v = r.Values ?? new JsonObject();
        // 基本计量单位 before the purchase / sales unit, 跟踪代码 before its number series, 计价方法 before the costs.
        static int Order(string k) => k switch { "no" => 0, "baseUnit" => 1, "trackingCode" => 1, "costingMethod" => 1, "type" => 0, _ => 2 };
        foreach (var k in v.Select(kv => kv.Key).OrderBy(Order).ToList()) OnField(k, () => SetField(gl, i, k, v));
        return UiData.ItemCardRecordOut(gl, i);
    }

    static bool ParseYesNo(string k, string? s) => s switch
    {
        "是" or "true" or "1" => true, "否" or "false" or "0" or "" or null => false,
        _ => throw new UiFieldException(k, $"请选 是 / 否：{s}")
    };

    static string? N(decimal d) => d == 0 ? null : d.ToString("0.#####");

    /// What makes the item's ledger "used" (BC: there are one or more ledger entries for this item).
    static int Entries(GlBook gl, Item i) => gl.ItemIles(i.Id).Count;

    static void NoEntries(GlBook gl, Item i, string k, string field, string bcField)
    {
        var n = Entries(gl, i);
        if (n > 0) throw new UiFieldException(k, $"商品 {i.No} {i.Name} 已有 {n} 条商品分类账分录，不能改{field}（BC：You cannot change {bcField} because there are one or more ledger entries for this item.）");
    }

    static string Group(List<GroupCode> list, string k, string s, string what)
    {
        if (s == "") return "";
        return list.FirstOrDefault(g => g.Code == s)?.Code ?? throw new UiFieldException(k, $"找不到{what}：{s}（先在设置里建这个过账组）");
    }

    static decimal NonNeg(JsonObject v, string k, string what)
    {
        var d = v.Dec(k) ?? 0;
        if (d < 0) throw new UiFieldException(k, $"{what}不能是负数");
        return d;
    }

    static CostingMethod ParseCosting(string k, string s) => s switch
    {
        "fifo" or "FIFO" or "先进先出" or "先进先出 (FIFO)" => CostingMethod.Fifo,
        "average" or "平均" or "移动平均" or "移动平均 (Average)" => CostingMethod.Average,
        "standard" or "标准" or "标准 (Standard)" => CostingMethod.Standard,
        "specific" or "个别计价" or "指定" or "个别计价 (Specific)" => CostingMethod.Specific,
        "lifo" or "后进先出" => throw new UiFieldException(k, "原型没有后进先出（LIFO）：请选先进先出、移动平均、标准或个别计价"),
        _ => throw new UiFieldException(k, $"计价方法看不懂：{s}（先进先出 / 移动平均 / 标准 / 个别计价）")
    };

    static TrackingCode ParseTracking(string k, string s) => s switch
    {
        "" or "none" or "无" => TrackingCode.None, "lot" or "批号" => TrackingCode.Lot, "serial" or "序列号" => TrackingCode.Serial,
        "lot-expiry" or "批号+到期日" => TrackingCode.LotExpiry,
        _ => throw new UiFieldException(k, $"找不到商品跟踪代码：{s}（无 / 批号 / 序列号 / 批号+到期日）")
    };

    static ItemType ParseType(string k, string s) => s switch
    {
        "inventory" or "库存" => ItemType.Inventory, "service" or "服务" => ItemType.Service,
        "non-inventory" or "noninventory" or "非库存" => ItemType.NonInventory,
        _ => throw new UiFieldException(k, $"类型看不懂：{s}（库存 / 服务 / 非库存）")
    };

    static PriceProfitCalc ParseCalc(string k, string s) => s switch
    {
        "profit=price-cost" or "利润=价格−成本" or "利润=价格-成本" => PriceProfitCalc.ProfitFromPrice,
        "price=cost+profit" or "价格=成本+利润" => PriceProfitCalc.PriceFromProfit,
        "none" or "不计算" => PriceProfitCalc.None,
        _ => throw new UiFieldException(k, $"价格/利润计算看不懂：{s}（利润=价格−成本 / 价格=成本+利润 / 不计算）")
    };

    static void SetField(GlBook gl, Item i, string k, JsonObject values)
    {
        var m = gl.M;
        var s = values.Str(k) ?? "";
        var rec = i.Name == "" ? i.No : i.Name;
        void Log(string field, string? old, string? @new) { if (old != @new) m.Log("商品", rec, field, old == "" ? null : old, @new == "" ? null : @new); }
        if (Fields.TryGetValue(k, out var other)) { other(gl, i, values); return; }
        switch (k)
        {
            // ---------- 常规 ----------
            case "no":
            {
                var no = s.ToUpperInvariant();
                if (no == i.No) break;
                if (no == "") throw new UiFieldException(k, "编号不能为空");
                if (no.Length > 20) throw new UiFieldException(k, "编号最多 20 个字符");
                if (m.Items.Any(x => x != i && x.No == no)) throw new UiFieldException(k, $"商品编号 {no} 已有");
                // BC renames every table that refers to the item; the prototype refers to items by number in documents and
                // catalogs, so the number changes only while nothing uses it yet.
                if (WhereUsed(gl, i) is { } used) throw new UiFieldException(k, $"商品 {i.No} 已用在{used}上，原型不能改编号（BC 会连带改名，原型没有）");
                Log("编号", i.No, no);
                UiData.ItemRenamed(i.No, no);
                i.No = no;
                m.ItemsRenamed();
                break;
            }
            case "name":
                if (s == "") throw new UiFieldException(k, "说明不能为空");
                if (m.Items.Any(x => x != i && x.Name == s)) throw new UiFieldException(k, $"已经有商品叫「{s}」（原型按说明识别商品，说明不能重复）");
                Log("说明", i.Name, s);
                i.Name = s;
                m.ItemsRenamed();
                break;
            case "blockedYesNo": case "blocked":
            {
                var b = ParseYesNo(k, s == "已冻结" ? "是" : s);
                Log("冻结", i.Blocked ? "是" : null, b ? "是" : null);
                i.Blocked = b;
                break;
            }
            case "type":
            {
                var t = ParseType(k, s);
                if (t == i.Type) break;
                NoEntries(gl, i, k, "类型", "Type");
                if (t != ItemType.Inventory && i.Tracking != TrackingCode.None)
                    throw new UiFieldException(k, $"商品 {i.No} 有商品跟踪代码（{i.Tracking.Text()}），只有库存商品能跟踪：先把跟踪代码改成无");
                if (t != ItemType.Inventory && i.AssemblyBom.Count > 0)
                    throw new UiFieldException(k, $"商品 {i.No} 有组装物料清单，只有库存商品能组装");
                Log("类型", i.Type.Text(), t.Text());
                i.Type = t;
                break;
            }
            case "baseUnit":
            {
                if (s == i.Unit) break;
                if (s == "") throw new UiFieldException(k, "基本计量单位不能为空");
                NoEntries(gl, i, k, "基本计量单位", "Base Unit of Measure");
                var g = m.UnitsOfMeasure.FirstOrDefault(x => x.Code.Equals(s, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UiFieldException(k, $"找不到计量单位：{s}（先在「计量单位」页建）");
                // BC: the item unit of measure that becomes the base must hold exactly one base unit; a new one is created with 1.
                if (i.FindUom(g.Code) is { } have && have.QtyPer != 1)
                    throw new UiFieldException(k, $"商品计量单位 {g.Code} 的每单位数量是 {have.QtyPer:0.#####}，基本计量单位的每单位数量必须是 1（BC：Qty. per Unit of Measure must be 1）");
                var old = i.Unit;
                // The purchase / sales unit that meant "the base unit" keeps meaning the old unit, which stays as a unit of 1.
                if (old != "") { if (i.PurchUom == "") i.PurchUom = old; if (i.SalesUom == "") i.SalesUom = old; }
                i.Unit = g.Code;
                if (i.PurchUom == g.Code) i.PurchUom = "";
                if (i.SalesUom == g.Code) i.SalesUom = "";
                m.EnsureUoms(i);
                Log("基本计量单位", old, i.Unit);
                break;
            }
            case "category":
                if (s != "" && m.Categories.All(c => c.Code != s)) throw new UiFieldException(k, $"找不到商品类别：{s}");
                Log("商品类别", i.Category, s);
                i.Category = s == "" ? null : s;
                break;
            // ---------- 库存 ----------
            case "preventNegativeInventory":
            {
                var b = ParseYesNo(k, s);
                Log("防止负库存", i.PreventNegativeInventory ? "是" : null, b ? "是" : null);
                i.PreventNegativeInventory = b;
                break;
            }
            case "netWeight": { var d = NonNeg(values, k, "净重"); Log("净重", N(i.NetWeight), N(d)); i.NetWeight = d; break; }
            case "grossWeight": { var d = NonNeg(values, k, "毛重"); Log("毛重", N(i.GrossWeight), N(d)); i.GrossWeight = d; break; }
            case "unitVolume": { var d = NonNeg(values, k, "单位体积"); Log("单位体积", N(i.UnitVolume), N(d)); i.UnitVolume = d; break; }
            // ---------- 成本和过账 ----------
            case "costingMethod":
            {
                var c = ParseCosting(k, s);
                if (c == i.Costing) break;
                // BC also offers a special path (e.g. 标准 → 平均 through a batch job); the prototype just refuses.
                NoEntries(gl, i, k, "计价方法", "Costing Method");
                if (c == CostingMethod.Specific && i.Tracking == TrackingCode.None)
                    throw new UiFieldException(k, $"计价方法为个别计价时商品要有商品跟踪代码（批号或序列号）：先填商品跟踪代码（BC：Item Tracking Code must have a value with Costing Method Specific）");
                Log("计价方法", i.Costing.Text(), c.Text());
                i.Costing = c;
                break;
            }
            case "standardCost":
            {
                var d = NonNeg(values, k, "标准成本");
                if (d == i.StandardCost) break;
                gl.CheckStandardCostChange(i, d);
                Log("标准成本", N(i.StandardCost), N(d));
                i.StandardCost = d;
                break;
            }
            case "unitCost":
            {
                var d = NonNeg(values, k, "单位成本");
                if (i.Costing == CostingMethod.Standard)
                    throw new UiFieldException(k, $"商品 {i.No} 按标准成本计价，单位成本就是标准成本：请改「标准成本」（BC：Unit Cost cannot be changed with Costing Method Standard）");
                if (Entries(gl, i) > 0)
                    throw new UiFieldException(k, $"商品 {i.No} 已有商品分类账分录，单位成本由过账和成本调整算出，不能直接改（BC：要改库存的成本请用重估日记账）");
                Log("单位成本", N(i.UnitCost), N(d));
                i.UnitCost = d;
                break;
            }
            case "indirectCostPercent": { var d = NonNeg(values, k, "间接成本 %"); Log("间接成本 %", N(i.IndirectCostPercent), N(d)); i.IndirectCostPercent = d; break; }
            case "genProd": { var g = Group(m.GenProdGroups, k, s, "一般产品过账组"); Log("一般产品过账组", i.GenProd, g); i.GenProd = g; break; }
            case "invGroup":
            {
                var g = Group(m.InvGroups, k, s, "存货过账组");
                if (g == "" && i.Type == ItemType.Inventory && Entries(gl, i) > 0) throw new UiFieldException(k, "库存商品有分录后存货过账组不能为空");
                Log("存货过账组", i.InvGroup, g);
                i.InvGroup = g;
                break;
            }
            case "vatProd": { var g = Group(m.VatProdGroups, k, s, "增值税产品过账组"); Log("增值税产品过账组", i.VatProd, g); i.VatProd = g; break; }
            case "whtProd": { var g = Group(m.WhtProdGroups, k, s, "预扣税产品过账组"); Log("预扣税产品过账组", i.WhtProd, g); i.WhtProd = g; break; }
            // ---------- 价格和销售 ----------
            case "unitPrice": { var d = NonNeg(values, k, "单价"); Log("单价", N(i.UnitPrice), N(d)); i.UnitPrice = d; break; }
            case "priceProfitCalc": { var c = ParseCalc(k, s); Log("价格/利润计算", i.PriceCalc.Text(), c.Text()); i.PriceCalc = c; break; }
            case "profitPercent":
            {
                var d = values.Dec(k) ?? 0;
                if (d >= 100) throw new UiFieldException(k, "利润 % 要小于 100");
                if (i.PriceCalc == PriceProfitCalc.ProfitFromPrice) throw new UiFieldException(k, "价格/利润计算是「利润=价格−成本」时利润 % 是算出来的：改单价，或先改价格/利润计算");
                Log("利润率 %", N(i.ProfitPercent), N(d));
                i.ProfitPercent = d;
                break;
            }
            case "salesBlocked": { var b = ParseYesNo(k, s); Log("销售冻结", i.SalesBlocked ? "是" : null, b ? "是" : null); i.SalesBlocked = b; break; }
            case "salesUnitOfMeasure":
                if (i.Unit == "") throw new UiFieldException(k, "先填基本计量单位");
                Uom.SetUoms(m, i, null, null, s);
                break;
            // ---------- 补货 / 计划 ----------
            case "purchasingBlocked": { var b = ParseYesNo(k, s); Log("采购冻结", i.PurchaseBlocked ? "是" : null, b ? "是" : null); i.PurchaseBlocked = b; break; }
            case "purchUnitOfMeasure":
                if (i.Unit == "") throw new UiFieldException(k, "先填基本计量单位");
                Uom.SetUoms(m, i, null, s, null);
                break;
            case "vendorItemNo": Log("供应商商品编号", i.VendorItemNo, s); i.VendorItemNo = s; break;
            case "replenishmentSystem": case "vendorNo": case "leadTimeCalculation": case "reorderingPolicy": case "safetyStockQuantity": case "reorderPoint":
            case "reorderQuantity": case "maximumInventory": case "minimumOrderQuantity": case "maximumOrderQuantity": case "orderMultiple":
                if (i.Type != ItemType.Inventory) throw new UiFieldException(k, "只有库存商品有补货和计划参数");
                UiWritePlanning.SetPlanningField(gl, i, i.Planning, null, k, values);
                break;
            // ---------- 商品跟踪 ----------
            case "trackingCode":
            {
                var t = ParseTracking(k, s);
                if (t == i.Tracking) break;
                if (t != TrackingCode.None && i.Type != ItemType.Inventory) throw new UiFieldException(k, "只有库存商品能有商品跟踪代码");
                // BC: you cannot change Item Tracking Code because there are one or more open ledger entries with tracking.
                var open = gl.OnHand(i.Id);
                if (open.Count > 0)
                    throw new UiFieldException(k, $"商品 {i.No} 还有 {open.Count} 个带批号/序列号的未结商品分类账分录（现有数量不为 0），不能改商品跟踪代码（BC：there are one or more open ledger entries with item tracking）");
                if (gl.PurchDrafts.FirstOrDefault(d => d.Lines.Any(l => l.Type == PurchLineType.Item && l.No == i.No && l.Tracking is { Count: > 0 })) is { } pd)
                    throw new UiFieldException(k, $"{pd.Type.Text()} {pd.No} 的行上有这个商品的商品追踪行，不能改商品跟踪代码：先删掉追踪行");
                if (i.Costing == CostingMethod.Specific && t == TrackingCode.None)
                    throw new UiFieldException(k, "计价方法是个别计价，商品跟踪代码不能为无");
                Log("追踪代码", i.Tracking.Text(), t.Text());
                i.Tracking = t;
                // The number series that no longer fit go (BC keeps them, but the prototype's 分配 would then take the wrong one).
                if (t != TrackingCode.Serial && i.SerialNos != null) { Log("序列号编号系列", i.SerialNos, null); i.SerialNos = null; }
                if (!t.UsesLot() && i.LotNos != null) { Log("批号编号系列", i.LotNos, null); i.LotNos = null; }
                break;
            }
            case "serialNos": case "lotNos":
            {
                if (s != "" && m.NoSeries?.Any(x => x.Code == s) != true) throw new UiFieldException(k, $"找不到编号系列：{s}");
                if (k == "serialNos")
                {
                    if (s != "" && i.Tracking != TrackingCode.Serial) throw new UiFieldException(k, $"商品 {i.No} 的商品跟踪代码不是序列号，不能填序列号编号系列");
                    Log("序列号编号系列", i.SerialNos, s);
                    i.SerialNos = s == "" ? null : s;
                }
                else
                {
                    if (s != "" && !i.Tracking.UsesLot()) throw new UiFieldException(k, $"商品 {i.No} 的商品跟踪代码不用批号，不能填批号编号系列");
                    Log("批号编号系列", i.LotNos, s);
                    i.LotNos = s == "" ? null : s;
                }
                break;
            }
            // ---------- 外贸 ----------
            case "tariffNo": Log("关税号", i.TariffNo, s); i.TariffNo = s; break;
            case "countryRegionOfOriginCode":
                if (s != "" && m.Countries.All(c => c.Code != s)) throw new UiFieldException(k, $"找不到国家/地区：{s}");
                Log("原产国/地区代码", i.CountryOfOrigin, s);
                i.CountryOfOrigin = s;
                break;
            case "lastDirectCost":
                throw new UiFieldException(k, "上次直接成本只读：由最近一张采购发票的单价得来");
            default:
                throw new UiFieldException(k, $"商品卡片上的这个字段不能在这里改：{k}");
        }
    }

    /// Where the item's number is used (null = nowhere): ledger entries, open documents, catalogs and price lists.
    static string? WhereUsed(GlBook gl, Item i)
    {
        if (gl.ItemIles(i.Id).Count > 0) return "商品分类账分录";
        if (gl.Docs.Any(d => d.Lines.Any(l => l.ItemId == i.Id))) return "已过账单据";
        if (gl.PurchDrafts.FirstOrDefault(d => d.Lines.Any(l => l.Type == PurchLineType.Item && l.No == i.No)) is { } pd) return $"{pd.Type.Text()} {pd.No}";
        if (gl.ItemJnlBatches.Any(b => b.Lines.Any(l => l.ItemId == i.Id))) return "商品日记账";
        var p = gl.Pp;
        if (p.ItemVendors.Any(x => x.ItemNo == i.No)) return "商品供应商目录";
        if (p.ItemReferences.Any(x => x.ItemNo == i.No)) return "商品参考";
        if (p.PriceLists.Any(h => h.Lines.Any(l => l.ItemNo == i.No))) return "价格列表";
        return null;
    }
}
