using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第二期 b (docs/ui-skeleton.md §5): 计量单位 (Units of Measure), BC style. Every item has its 基本计量单位 (base unit, 每单位数量 1)
// and may have others (箱 = 50 个, 千克 = 1000 克); 采购 / 销售计量单位 on the item are the defaults of purchase / sales lines.
// Document and journal lines carry 单位代码 and 每单位数量; their quantities, 直接单位成本 / 单位金额 / 单价 are in that unit.
// Posting converts to the base unit: GlLine.Qty is 数量（基本）= 数量 × 每单位数量 rounded to 0.00001 (BC's default rounding
// precision), item ledger entries are always in base units, and an entry's cost per base unit = line amount ÷ 数量（基本）.
// GlLine.Uom / QtyPerUom / UomQty record the unit the line was entered in (blank = base, as every line posted before).

/// 商品计量单位 (Item Unit of Measure): how many base units one of this unit holds.
public class ItemUom
{
    public string Code { get; set; } = "";
    /// 每单位数量 (Qty. per Unit of Measure): base units in one of this unit; the base unit's is 1.
    public decimal QtyPer { get; set; } = 1;
}

/// One item unit of measure in an item request (ItemReq): code and 每单位数量.
public record UomReq(string Code, decimal QtyPerUnitOfMeasure = 1);

/// Quantity conversions between a line's unit and the base unit.
public static class Uom
{
    /// 数量（基本）: BC rounds base quantities to 0.00001 (Qty. Rounding Precision of the base unit, default).
    public static decimal Base(decimal qty, decimal qtyPer) => qtyPer == 1 ? qty : Trim(Math.Round(qty * qtyPer, 5, MidpointRounding.AwayFromZero));

    /// A base quantity in a unit (to 0.00001).
    public static decimal FromBase(decimal baseQty, decimal qtyPer) => qtyPer == 1 || qtyPer == 0 ? baseQty : Trim(Math.Round(baseQty / qtyPer, 5, MidpointRounding.AwayFromZero));

    /// 500.000 → 500 (same value, no trailing zeros from the multiplication).
    static decimal Trim(decimal d) => d / 1.000000000000000000000000000000000m;

    /// A line's quantity in its unit, spread over parts given in base units (tracking parts, the receipts an invoice line takes):
    /// each part its own share, the last one the rest, so the parts add up to the line exactly.
    public static List<decimal> Split(decimal uomQty, decimal qtyPer, IReadOnlyList<decimal> baseParts)
    {
        var res = new List<decimal>();
        decimal sum = 0;
        for (var i = 0; i < baseParts.Count; i++)
        {
            var q = i == baseParts.Count - 1 ? uomQty - sum : FromBase(baseParts[i], qtyPer);
            res.Add(q);
            sum += q;
        }
        return res;
    }

    /// Mark a document line with the unit it was entered in; nothing for the item's base unit (the line is then as before).
    public static GlLine Mark(GlLine g, Item item, ItemUom u, decimal uomQty)
    {
        if (u.Code == item.Unit && u.QtyPer == 1) return g;
        g.Uom = u.Code; g.QtyPerUom = u.QtyPer; g.UomQty = uomQty;
        return g;
    }

    public static ItemUom? FindUom(this Item i, string code) => i.Uoms.FirstOrDefault(u => u.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// The item's unit with this code (blank = the base unit); an unknown code is refused on the field.
    public static ItemUom UomOf(this Item i, string? code, string field)
    {
        if (string.IsNullOrWhiteSpace(code)) code = i.Unit;
        return i.FindUom(code.Trim()) ?? (code == i.Unit ? new ItemUom { Code = i.Unit, QtyPer = 1 }
            : throw new UiFieldException(field, $"商品 {i.No} {i.Name} 没有计量单位「{code}」（商品计量单位：{string.Join("、", i.Uoms.Select(u => u.QtyPer == 1 ? u.Code : $"{u.Code} = {u.QtyPer:0.#####} {i.Unit}"))}）"));
    }

    /// 采购计量单位 / 销售计量单位 (blank = base).
    public static ItemUom PurchUomOf(this Item i) => i.UomOf(i.PurchUom, "unitOfMeasureCode");
    public static ItemUom SalesUomOf(this Item i) => i.UomOf(i.SalesUom, "unitOfMeasureCode");

    /// "箱（50 件）": how a unit reads in lookups.
    public static string Label(this Item i, ItemUom u) => u.Code == i.Unit && u.QtyPer == 1 ? $"{u.Code}（基本单位）" : $"{u.Code}（{u.QtyPer:0.#####} {i.Unit}）";

    /// Every item has its base unit as a unit of measure (books from before units of measure get it on load); every code an item uses
    /// is in 计量单位 (seeded from the units in use).
    public static void EnsureUoms(this BcMaster m, Item i, HashSet<string>? known = null)
    {
        // A new item from the card has no base unit until it is filled in (BC: required before posting).
        if (i.Unit != "" && i.FindUom(i.Unit) == null) i.Uoms.Insert(0, new ItemUom { Code = i.Unit, QtyPer = 1 });
        known ??= m.UnitsOfMeasure.Select(u => u.Code).ToHashSet();
        foreach (var u in i.Uoms)
            if (known.Add(u.Code)) m.UnitsOfMeasure.Add(new GroupCode { Code = u.Code, Description = u.Code });
    }

    public static void EnsureUoms(this BcMaster m)
    {
        var known = m.UnitsOfMeasure.Select(u => u.Code).ToHashSet();
        foreach (var i in m.Items) m.EnsureUoms(i, known);
    }

    /// REST (ItemReq): add units of measure (a code not in 计量单位 yet is created there, as posting groups are) and set the
    /// purchase / sales unit. A unit that exists keeps its 每单位数量: change it on the desktop's 商品计量单位 page, which checks use.
    public static void SetUoms(BcMaster m, Item item, List<UomReq>? list, string? purch, string? sales)
    {
        m.EnsureUoms(item);
        foreach (var r in list ?? [])
        {
            var code = r.Code.Trim();
            if (code == "") throw new UiFieldException("unitsOfMeasure", "计量单位代码不能为空");
            if (r.QtyPerUnitOfMeasure <= 0) throw new UiFieldException("unitsOfMeasure", $"计量单位 {code} 的每单位数量要大于 0");
            if (item.FindUom(code) is { } have)
            {
                if (have.QtyPer != r.QtyPerUnitOfMeasure)
                    throw new UiFieldException("unitsOfMeasure", $"商品 {item.Name} 已有计量单位 {code}（每单位数量 {have.QtyPer:0.#####}）：改每单位数量请用「商品计量单位」页");
                continue;
            }
            if (code == item.Unit && r.QtyPerUnitOfMeasure != 1) throw new UiFieldException("unitsOfMeasure", "基本计量单位的每单位数量只能是 1");
            item.Uoms.Add(new ItemUom { Code = code, QtyPer = r.QtyPerUnitOfMeasure });
            m.Log("商品", item.Name, $"计量单位 {code}", null, $"{r.QtyPerUnitOfMeasure:0.#####} {item.Unit}", "新增");
        }
        m.EnsureUoms(item);
        if (purch != null) { var u = purch == "" ? "" : item.UomOf(purch, "purchUnitOfMeasure").Code; m.Log("商品", item.Name, "采购计量单位", Shown(item, item.PurchUom), Shown(item, u)); item.PurchUom = u == item.Unit ? "" : u; }
        if (sales != null) { var u = sales == "" ? "" : item.UomOf(sales, "salesUnitOfMeasure").Code; m.Log("商品", item.Name, "销售计量单位", Shown(item, item.SalesUom), Shown(item, u)); item.SalesUom = u == item.Unit ? "" : u; }
    }

    static string Shown(Item i, string code) => code == "" ? i.Unit : code;
}

public partial class GlBook
{
    /// Where an item's unit of measure is used: open drafts (purchase documents, item journals, transfer orders) and posted lines.
    /// BC does not let you change or delete a unit that documents or entries use.
    public string? UomInUse(Item item, string code)
    {
        bool Is(string? c) => c != null && c.Equals(code, StringComparison.OrdinalIgnoreCase);
        if (PurchDrafts.FirstOrDefault(d => d.Lines.Any(l => l.Type == PurchLineType.Item && l.No == item.No && Is(l.Uom))) is { } pd) return $"{pd.Type.Text()} {pd.No}";
        if (ItemJnlBatches.FirstOrDefault(b => b.Lines.Any(l => l.ItemId == item.Id && Is(l.Uom))) is { } b) return $"{b.Template.Origin()}批 {b.Name}";
        if (TransferOrders.FirstOrDefault(t => t.Lines.Any(l => l.ItemId == item.Id && Is(l.Uom))) is { } t) return $"调拨单 {t.No}";
        if (AsmUomInUse(item, code) is { } asm) return asm;
        if (Docs.FirstOrDefault(d => d.Posted && d.Lines.Any(l => l.ItemId == item.Id && Is(l.Uom))) is { } doc) return $"已过账单据 {doc.No}";
        return null;
    }

    /// 商品计量单位 page: insert (a code of 计量单位 the item does not have yet, 每单位数量 1, to be filled in), update, delete.
    public ItemUom AddItemUom(Item item)
    {
        var code = M.UnitsOfMeasure.Select(u => u.Code).FirstOrDefault(c => item.FindUom(c) == null)
            ?? throw new ArgumentException("「计量单位」里的单位这个商品都有了：先在「计量单位」页新建一个单位");
        var u = new ItemUom { Code = code, QtyPer = 1 };
        item.Uoms.Add(u);
        M.Log("商品", item.Name, $"计量单位 {code}", null, $"1 {item.Unit}", "新增");
        return u;
    }

    public void SetItemUom(Item item, ItemUom u, string k, JsonObject? v)
    {
        var isBase = u.Code == item.Unit;
        void NotUsed(string what)
        {
            if (isBase) throw new UiFieldException(k, $"{u.Code} 是基本计量单位，不能改{what}（BC：基本计量单位的每单位数量固定为 1）");
            if (UomInUse(item, u.Code) is { } where) throw new UiFieldException(k, $"计量单位 {u.Code} 已用在 {where} 上，不能改{what}");
        }
        bool Yes() => v.Bool(k) ?? false;
        switch (k)
        {
            case "code":
                var code = v.Str(k) ?? "";
                if (code == "") throw new UiFieldException(k, "计量单位代码不能为空");
                if (code.Equals(u.Code, StringComparison.OrdinalIgnoreCase)) break;
                NotUsed("代码");
                var g = M.UnitsOfMeasure.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UiFieldException(k, $"找不到计量单位：{code}（先在「计量单位」页建）");
                if (item.FindUom(g.Code) != null) throw new UiFieldException(k, $"商品 {item.Name} 已有计量单位 {g.Code}");
                if (item.PurchUom == u.Code) item.PurchUom = g.Code;
                if (item.SalesUom == u.Code) item.SalesUom = g.Code;
                M.Log("商品", item.Name, "计量单位代码", u.Code, g.Code);
                u.Code = g.Code;
                break;
            case "qtyPerUnitOfMeasure":
                var q = v.Dec(k) ?? 0;
                if (q == u.QtyPer) break;
                NotUsed("每单位数量");
                if (q <= 0) throw new UiFieldException(k, "每单位数量要大于 0");
                M.Log("商品", item.Name, $"计量单位 {u.Code} 每单位数量", u.QtyPer.ToString("0.#####"), q.ToString("0.#####"));
                u.QtyPer = q;
                break;
            case "purchUnit":
                var p = Yes() ? (isBase ? "" : u.Code) : item.PurchUom == u.Code ? "" : item.PurchUom;
                M.Log("商品", item.Name, "采购计量单位", item.PurchUom == "" ? item.Unit : item.PurchUom, p == "" ? item.Unit : p);
                item.PurchUom = p;
                break;
            case "salesUnit":
                var s = Yes() ? (isBase ? "" : u.Code) : item.SalesUom == u.Code ? "" : item.SalesUom;
                M.Log("商品", item.Name, "销售计量单位", item.SalesUom == "" ? item.Unit : item.SalesUom, s == "" ? item.Unit : s);
                item.SalesUom = s;
                break;
            case "itemNo": case "description": case "label": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }

    public void DeleteItemUom(Item item, ItemUom u)
    {
        if (u.Code == item.Unit) throw new ArgumentException($"{u.Code} 是商品 {item.Name} 的基本计量单位，不能删除");
        if (item.PurchUom == u.Code || item.SalesUom == u.Code)
            throw new ArgumentException($"{u.Code} 是商品 {item.Name} 的{(item.PurchUom == u.Code ? "采购" : "销售")}计量单位，先改掉再删除");
        if (UomInUse(item, u.Code) is { } where) throw new ArgumentException($"计量单位 {u.Code} 已用在 {where} 上，不能删除");
        item.Uoms.Remove(u);
        M.Log("商品", item.Name, $"计量单位 {u.Code}", $"{u.QtyPer:0.#####} {item.Unit}", null, "删除");
    }

    // ---------- 计量单位 (the codes) ----------

    public GroupCode AddUnitOfMeasure()
    {
        var n = 1;
        while (M.UnitsOfMeasure.Any(u => u.Code == $"新单位{n}")) n++;
        var g = new GroupCode { Code = $"新单位{n}", Description = "" };
        M.UnitsOfMeasure.Add(g);
        M.Log("计量单位", g.Code, "代码", null, g.Code, "新增");
        return g;
    }

    public void SetUnitOfMeasure(GroupCode g, string k, JsonObject? v)
    {
        switch (k)
        {
            case "code":
                var code = v.Str(k) ?? "";
                if (code == "") throw new UiFieldException(k, "代码不能为空");
                if (code == g.Code) break;
                if (M.UnitsOfMeasure.Any(x => x != g && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) throw new UiFieldException(k, $"计量单位 {code} 已有");
                if (M.Items.FirstOrDefault(i => i.FindUom(g.Code) != null) is { } used) throw new UiFieldException(k, $"商品 {used.No} {used.Name} 用着计量单位 {g.Code}，不能改代码");
                M.Log("计量单位", g.Code, "代码", g.Code, code);
                g.Code = code;
                break;
            case "description":
                M.Log("计量单位", g.Code, "说明", g.Description, v.Str(k) ?? "");
                g.Description = v.Str(k) ?? "";
                break;
            case "items": case "label": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }

    public void DeleteUnitOfMeasure(GroupCode g)
    {
        if (M.Items.FirstOrDefault(i => i.FindUom(g.Code) != null) is { } used) throw new ArgumentException($"商品 {used.No} {used.Name} 用着计量单位 {g.Code}，不能删除");
        M.UnitsOfMeasure.Remove(g);
        M.Log("计量单位", g.Code, "代码", g.Code, null, "删除");
    }
}

/// Data sources and writes of the two pages (registered from UiWriteInventory.Register):
///   item-uoms?item=        the item's units of measure (商品计量单位 page, the item card's lines, the 单位代码 lookups of lines)
///   uoms                   计量单位 (code, description, how many items use it)
///   write item-uom         key { code }, params { item }
///   write uom              key { code }
public static partial class UiData
{
    public static void RegisterUoms()
    {
        Sources["item-uoms"] = (gl, q) => ItemUomList(gl, q);
        Sources["uoms"] = UomRows;
        UiWrite.Writes["item-uom"] = ItemUomWrite;
        UiWrite.Writes["uom"] = UomWrite;
    }

    public static List<Row> ItemUomRows(GlBook gl, Item i) => i.Uoms.Select(u => R(("itemNo", i.No), ("code", u.Code),
        ("description", gl.M.UnitsOfMeasure.FirstOrDefault(g => g.Code == u.Code)?.Description), ("qtyPerUnitOfMeasure", u.QtyPer),
        ("isBase", YesNoText(u.Code == i.Unit)), ("purchUnit", YesNoText((i.PurchUom == "" ? i.Unit : i.PurchUom) == u.Code)),
        ("salesUnit", YesNoText((i.SalesUom == "" ? i.Unit : i.SalesUom) == u.Code)), ("label", i.Label(u)))).ToList();

    /// No item (a lookup on a line without an item yet): no rows.
    static Row ItemUomList(GlBook gl, IQueryCollection? q)
    {
        var no = q == null ? null : Str(q, "item");
        var item = no == null ? null : gl.M.Items.FirstOrDefault(i => i.No == no) ?? gl.M.ItemByName(no);
        var res = List(item == null ? [] : ItemUomRows(gl, item), q ?? Query(), ["code", "description"]);
        if (item != null) res["record"] = R(("itemNo", item.No), ("itemName", item.Name), ("baseUnit", item.Unit));
        return res;
    }

    static object UomRows(GlBook gl, IQueryCollection q)
    {
        var used = gl.M.Items.SelectMany(i => i.Uoms.Select(u => u.Code)).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        return List(gl.M.UnitsOfMeasure.Select(g => R(("code", g.Code), ("description", g.Description), ("items", used.GetValueOrDefault(g.Code)),
            ("label", g.Description == "" || g.Description == g.Code ? g.Code : $"{g.Code} {g.Description}"))), q, ["code", "description"]);
    }

    static object ItemUomWrite(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var no = r.Params.Str("item") ?? r.Key.Str("itemNo") ?? throw new UiFieldException("item", "请先选商品（item）");
        var item = GlOps.FindItem(gl.M, no);
        ItemUom u;
        switch (r.Op)
        {
            case "insert": u = gl.AddItemUom(item); break;
            case "update":
                u = item.FindUom(r.Key.Str("code") ?? "") ?? throw new UiFieldException("code", $"商品 {item.Name} 没有计量单位 {r.Key.Str("code")}");
                break;
            case "delete":
                u = item.FindUom(r.Key.Str("code") ?? "") ?? throw new UiFieldException("code", $"商品 {item.Name} 没有计量单位 {r.Key.Str("code")}");
                gl.DeleteItemUom(item, u);
                return (object)new { rows = ItemUomRows(gl, item), deleted = u.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        // The code first (a new row's placeholder becomes the real code), then its quantity.
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "code" ? 0 : 1)) gl.SetItemUom(item, u, k, v);
        return (object)new { rows = ItemUomRows(gl, item), key = new Dictionary<string, object> { ["code"] = u.Code } };
    });

    static object UomWrite(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var m = gl.M;
        GroupCode Find() => m.UnitsOfMeasure.FirstOrDefault(x => x.Code == r.Key.Str("code")) ?? throw new UiFieldException("code", $"找不到计量单位：{r.Key.Str("code")}");
        GroupCode g;
        switch (r.Op)
        {
            case "insert": g = gl.AddUnitOfMeasure(); break;
            case "update": g = Find(); break;
            case "delete":
                g = Find();
                gl.DeleteUnitOfMeasure(g);
                return (object)new { rows = ((Row)UomRows(gl, Query()))["rows"], deleted = g.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? []) gl.SetUnitOfMeasure(g, k, v);
        return (object)new { rows = ((Row)UomRows(gl, Query()))["rows"], key = new Dictionary<string, object> { ["code"] = g.Code } };
    });
}
