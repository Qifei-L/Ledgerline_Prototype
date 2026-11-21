using System.Text.Json;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第三期 C (docs/ui-skeleton.md §5): 组装 (Assembly), BC style, assemble-to-stock only.
// 组装物料清单 (Assembly BOM) on an item: the item components one base unit is assembled from (quantity per, in a unit of measure of the
// component). 组装单 (Assembly Order): header = the item, quantity, location, dates, status; lines exploded from the BOM (quantity =
// quantity to assemble × quantity per), editable. Posting (partial by 待组装数量 / 待消耗数量) is a 组装单 document of the book
// (GlKind.Assembly) through GlBook.PostCore: one negative 组装消耗 item ledger entry per component (and lot / serial), costed by the
// component's costing method (FIFO layers, average pool, standard, specific lot / serial), and one positive 组装产出 entry for the
// assembled item whose cost is what the consumption cost (Ile.AsmOutput; the replay works out components first). G/L as BC: the
// consumption is Cr component inventory / Dr inventory adjustment, the output Dr inventory / Cr inventory adjustment, so with the
// same adjustment account value moves inventory → inventory and nothing reaches P&L. A standard cost item is output at standard;
// the difference to the consumption is a 差异 value entry against the 材料差异科目 (Inventory Posting Setup: Material Variance Account).
// A later change of a component's cost (invoice price, item charge, revaluation, Adjust Cost of its own inputs) reaches the output
// through the replay, and Adjust Cost carries it on to whatever took the assembled item (sale, transfer …); for a standard cost
// output it is posted as direct cost + material variance instead (inventory stays at standard). Fully assembled orders are deleted.

/// BC: Assembly Header.Status.
public enum AssemblyStatus { Open, Released }

public static class AssemblyText
{
    public static string Text(this AssemblyStatus s) => s == AssemblyStatus.Open ? "未结" : "已发布";
    public static string Key(this AssemblyStatus s) => s == AssemblyStatus.Open ? "open" : "released";
    /// BC: Item."Assembly Policy" — the prototype has assemble-to-stock only (assemble-to-order needs sales orders).
    public const string Policy = "按库存组装";
}

public static class AssemblySetup
{
    /// The material variance account of the demo chart (CN books), added on load like the purchase variance account (StandardCost.cs).
    public const string MaterialVarianceCode = "640106", MaterialVarianceName = "材料差异";

    /// 材料差异科目 of the inventory posting setup row (location × the item's inventory posting group), exact match.
    public static Cell MaterialVariance(this BcMaster m, Item i, int locationId)
    {
        var loc = m.LocName(locationId);
        string B(string s) => s == "" ? "（空）" : s;
        var row = m.InventorySetups.FirstOrDefault(x => x.Location == loc && x.InvGroup == i.InvGroup)
            ?? throw new ArgumentException($"缺少存货过账设置：{B(loc)} × {B(i.InvGroup)}");
        if (row.MaterialVarianceAccountId == 0)
            throw new ArgumentException($"存货过账设置 {B(loc)} × {B(i.InvGroup)} 没有填材料差异科目：标准成本商品 {i.Name} 组装产出按标准成本入库，" +
                "和组件实际成本的差额要记到这个科目（PUT /api/setup/inventory 的 materialVariance）");
        return new(row.MaterialVarianceAccountId, $"存货过账设置 {B(loc)} × {B(i.InvGroup)} · 材料差异科目");
    }
}

/// BC: BOM Component (Type = Item; the prototype has no resources). Quantity per is in the component's unit (Uom "" = its base unit).
public class BomComponent
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal QtyPer { get; set; }
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    public string Position { get; set; } = "";
}

/// BC: Assembly Header (with its lines). Quantities of the header are in the assembled item's base unit.
public class AssemblyOrder
{
    public string No { get; set; } = "";
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    public int LocationId { get; set; }
    public decimal Quantity { get; set; }
    public decimal QtyToAssemble { get; set; }
    public decimal AssembledQty { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime StartingDate { get; set; }
    public DateTime EndingDate { get; set; }
    public AssemblyStatus Status { get; set; }
    public string AssignedUser { get; set; } = "";
    /// Item tracking of the output (a lot, or one serial when assembling 1).
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? Dept { get; set; }
    /// 库位代码 (Bin Code, Warehouse.cs): where the output goes at a bin-mandatory location; blank = default bin.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BinCode { get; set; }
    public int LastLineNo { get; set; }
    public List<AssemblyLine> Lines { get; set; } = new();
}

/// BC: Assembly Line (Type = Item). Quantities in the line's unit (Uom "" = the component's base unit).
public class AssemblyLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    public int LocationId { get; set; }
    public decimal QtyPer { get; set; }
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal QtyToConsume { get; set; }
    public decimal ConsumedQty { get; set; }
    public DateTime? DueDate { get; set; }
    public string Position { get; set; } = "";
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    /// 库位代码 (Bin Code, Warehouse.cs): the bin the component is consumed from at a bin-mandatory location; blank = default bin.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BinCode { get; set; }
}

public partial class GlBook
{
    public List<AssemblyOrder> AssemblyOrders { get; } = new();

    static decimal Q5(decimal q) => Math.Round(q, 5, MidpointRounding.AwayFromZero) / 1.00000000000000000000m;

    // ---------- undo (InvUnit / PlanUnit) ----------

    /// Remember the assembly orders as they are; a rollback (failed write, preview) puts them back. Called from InvUndo.
    void AsmUndo()
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(AssemblyOrders);
        OnUndo(() => { AssemblyOrders.Clear(); AssemblyOrders.AddRange(JsonSerializer.Deserialize<List<AssemblyOrder>>(json)!); });
    }

    /// A BOM or standard cost change is master data: put it (and the change log) back if the write fails.
    public void TouchBom(Item item)
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(item.AssemblyBom);
        var std = item.StandardCost;
        var n = M.ChangeLog.Count;
        OnUndo(() =>
        {
            item.AssemblyBom = JsonSerializer.Deserialize<List<BomComponent>?>(json);
            item.StandardCost = std;
            if (M.ChangeLog.Count > n) M.ChangeLog.RemoveRange(n, M.ChangeLog.Count - n);
        });
    }

    // ---------- the posted assembly graph (for the cost replay) ----------

    Dictionary<int, List<int>> _asmLinks = new();
    Dictionary<int, HashSet<int>> _asmDeps = new();
    (int, int) _asmKey = (-1, -1);

    /// Output entry no. → the consumption entries of the same posted assembly; item → the items it was assembled from.
    void AsmIndex()
    {
        if (_asmKey == (Iles.Count, _version)) return;
        _asmLinks = new(); _asmDeps = new();
        var byDoc = new Dictionary<int, Ile>();
        foreach (var e in Iles) if (e.AsmOutput) byDoc.TryAdd(e.DocId, e);
        if (byDoc.Count > 0)
        {
            foreach (var o in byDoc.Values) _asmLinks[o.No] = new();
            foreach (var e in Iles)
                if (e.Qty < 0 && byDoc.TryGetValue(e.DocId, out var o))
                {
                    _asmLinks[o.No].Add(e.No);
                    if (!_asmDeps.TryGetValue(o.ItemId, out var s)) _asmDeps[o.ItemId] = s = new();
                    s.Add(e.ItemId);
                }
        }
        _asmKey = (Iles.Count, _version);
    }

    /// The items to replay, components before the items assembled from them; extra = components replayed only to cost an output.
    List<int> ReplayOrder(IEnumerable<int>? itemIds, out HashSet<int>? extra)
    {
        var want = (itemIds ?? _byItem.Keys).ToList();
        extra = null;
        AsmIndex();
        if (_asmDeps.Count == 0) return want;
        var order = new List<int>();
        var seen = new HashSet<int>();
        void Visit(int id)
        {
            if (!seen.Add(id)) return;   // done, or on the path (a cycle is refused when posting)
            if (_asmDeps.TryGetValue(id, out var cs)) foreach (var c in cs) Visit(c);
            order.Add(id);
        }
        foreach (var id in want) Visit(id);
        var ws = want.ToHashSet();
        var more = order.Where(i => !ws.Contains(i)).ToHashSet();
        if (more.Count > 0) extra = more;
        return order;
    }

    /// What an output entry costs: the consumption of its posted assembly (their replayed cost); a standard cost item, once posted,
    /// what was posted to it directly (standard: consumption + material variance).
    decimal AsmOutputCost(Ile e, Dictionary<int, decimal> direct, Func<int, decimal> total)
    {
        if (M.ItemById(e.ItemId) is { } item && IsStandard(item) && direct.TryGetValue(e.No, out var std)) return std;
        AsmIndex();
        return -(_asmLinks.GetValueOrDefault(e.No) ?? []).Sum(total);
    }

    /// Whether item is assembled (in posted assemblies or by its BOM), directly or through other items, from target.
    public bool AssembledFrom(int item, int target, HashSet<int>? seen = null)
    {
        AsmIndex();
        seen ??= new();
        if (!seen.Add(item)) return false;
        var direct = (_asmDeps.GetValueOrDefault(item) ?? []).Concat(M.ItemById(item)?.AssemblyBom?.Select(c => c.ItemId) ?? []);
        foreach (var c in direct.Distinct())
            if (c == target || AssembledFrom(c, target, seen)) return true;
        return false;
    }

    void CheckNoCycle(Item output, int component, string field)
    {
        var c = M.ItemById(component)!;
        if (component == output.Id) throw new UiFieldException(field, $"{output.Name} 不能是它自己的组件");
        if (AssembledFrom(component, output.Id))
            throw new UiFieldException(field, $"{c.Name} 本身（直接或间接）由 {output.Name} 组装，不能再作 {output.Name} 的组件（BC：组装物料清单不能循环）");
    }

    // ---------- material variance ----------

    /// A 差异 value entry on a standard cost output and its G/L: inventory vs 材料差异科目. amount = standard − consumption.
    void PostMaterialVariance(GlDoc d, Ile ile, Item item, decimal amount, GlLine? line)
    {
        if (amount == 0) return;
        var acc = M.MaterialVariance(item, ile.LocationId);
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, acc.Id, amount, false);
        ve.EntryType = ValueEntryType.Variance;
        var memo = $"{item.Name} 材料差异（{ile.DocNo}）";
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), amount, memo, ile.LocationId, item.Id, line);
        Gl(d, d.Date, acc, -amount, memo, ile.LocationId, item.Id, line);
    }

    public record AsmVariance(Ile Ile, decimal Diff, DateTime Date);

    /// Standard cost outputs whose consumption costs something else now than when posted (or last adjusted): the difference is
    /// posted by Adjust Cost as direct cost (vs inventory adjustment) and material variance on the output, inventory unchanged.
    public List<AsmVariance> AsmVariancePending(HashSet<int>? items = null)
    {
        AsmIndex();
        var outs = Iles.Where(e => e.AsmOutput && (items == null || items.Contains(e.ItemId)) && M.ItemById(e.ItemId) is { } i && IsStandard(i)).ToList();
        if (outs.Count == 0) return [];
        var comps = outs.SelectMany(o => _asmLinks.GetValueOrDefault(o.No) ?? []).Select(n => Iles[n - 1].ItemId).Distinct().ToList();
        var exp = Replay(comps);
        var cost = exp.GroupBy(kv => kv.Key.Ile).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
        var nos = outs.Select(o => o.No).ToHashSet();
        var posted = Values.Where(v => nos.Contains(v.IleNo) && v.EntryType == ValueEntryType.DirectCost).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var list = new List<AsmVariance>();
        foreach (var o in outs)
        {
            var now = -(_asmLinks.GetValueOrDefault(o.No) ?? []).Sum(c => cost.GetValueOrDefault(c));
            var diff = now - posted.GetValueOrDefault(o.No);
            if (diff != 0) list.Add(new(o, diff, InRange(o.Date) ? o.Date : AllowFrom));
        }
        return list;
    }

    void AdjustAsmVariance(GlDoc pseudo, AsmVariance a)
    {
        var item = M.ItemById(a.Ile.ItemId)!;
        var memo = $"{item.Name} 调整成本（组装 {a.Ile.DocNo} {a.Ile.Date:MM-dd}，材料差异）";
        var inv = new Cell(a.Ile.InvAccountId, "入库时的存货科目");
        AddValue(pseudo, a.Ile, a.Date, a.Ile.InvAccountId, a.Ile.OffsetAccountId, a.Diff, true);
        Gl(pseudo, a.Date, inv, a.Diff, memo, a.Ile.LocationId, item.Id);
        Gl(pseudo, a.Date, new Cell(a.Ile.OffsetAccountId, "过账时记下的存货调整科目"), -a.Diff, memo, a.Ile.LocationId, item.Id);
        var mv = M.MaterialVariance(item, a.Ile.LocationId);
        var ve = AddValue(pseudo, a.Ile, a.Date, a.Ile.InvAccountId, mv.Id, -a.Diff, true);
        ve.EntryType = ValueEntryType.Variance;
        Gl(pseudo, a.Date, inv, -a.Diff, memo, a.Ile.LocationId, item.Id);
        Gl(pseudo, a.Date, mv, a.Diff, memo, a.Ile.LocationId, item.Id);
    }

    // ---------- BOM and cost roll-up ----------

    public BomComponent BomLineOf(Item item, int lineNo) => item.AssemblyBom?.FirstOrDefault(c => c.LineNo == lineNo)
        ?? throw new UiFieldException("lineNo", $"{item.Name} 的组装物料清单没有第 {lineNo} 行（可能已被删除，请刷新）");

    public BomComponent NewBomLine(Item item, int? before)
    {
        item.AssemblyBom ??= new();
        var l = new BomComponent { LineNo = (item.AssemblyBom.Count == 0 ? 0 : item.AssemblyBom.Max(c => c.LineNo)) + 10000, QtyPer = 1 };
        var at = before is { } b ? item.AssemblyBom.FindIndex(x => x.LineNo == b) : -1;
        if (at >= 0) item.AssemblyBom.Insert(at, l); else item.AssemblyBom.Add(l);
        return l;
    }

    public void SetBomItem(Item parent, BomComponent c, string no)
    {
        var item = GlOps.FindItem(M, no);
        if (item.Type != ItemType.Inventory) throw new UiFieldException("no", $"{item.Name} 不是库存商品：原型的组装物料清单只有库存商品组件（没有资源）");
        CheckNoCycle(parent, item.Id, "no");
        var old = M.ItemById(c.ItemId)?.Name;
        c.ItemId = item.Id;
        (c.Uom, c.QtyPerUom) = ("", 1);
        if (c.Description == "" || c.Description == old) c.Description = item.Name;
    }

    /// The cost of one base unit of an item from its BOM: Σ quantity per (base) × the component's unit cost; a component that is
    /// itself assembled (补货系统 组装 with a BOM) by its own roll-up (multi-level). BC: Calc. Standard Cost / Roll-up.
    public decimal RollUpCost(Item item, HashSet<int>? path = null)
    {
        path ??= new();
        if (!path.Add(item.Id)) return 0;
        decimal sum = 0;
        foreach (var c in item.AssemblyBom ?? [])
        {
            if (M.ItemById(c.ItemId) is not { } ci) continue;
            sum += c.QtyPer * c.QtyPerUom * ComponentCost(ci, path);
        }
        path.Remove(item.Id);
        return Q5(sum);
    }

    decimal ComponentCost(Item ci, HashSet<int> path) =>
        ci.Planning?.Replenishment == ReplenishmentSystem.Assembly && ci.AssemblyBom is { Count: > 0 } && !IsStandard(ci) && ItemQty(ci.Id) <= 0
            ? RollUpCost(ci, path) : UnitCost(ci);

    /// 计算标准成本: the item's standard cost = the roll-up (not while a standard cost item has stock: revaluation journal).
    public string CalcStandardCost(Item item)
    {
        if ((item.AssemblyBom?.Count ?? 0) == 0) throw new ArgumentException($"{item.Name} 没有组装物料清单");
        var cost = RollUpCost(item);
        CheckStandardCostChange(item, cost);
        TouchBom(item);
        M.Log("商品", item.Name, "标准成本", item.StandardCost.ToString("0.#####"), cost.ToString("0.#####"));
        item.StandardCost = cost;
        return $"{item.Name} 的标准成本已按组装物料清单计算为 {cost:0.#####}（{BomCostText(item)}）" +
            (item.Costing == CostingMethod.Standard ? "" : $"。计价方法是{item.Costing.Text()}，标准成本只是卡片上的参考值");
    }

    /// 计算单位成本: what the BOM costs now (the prototype's unit cost on the card comes from the stock; nothing is stored).
    public string CalcUnitCost(Item item)
    {
        if ((item.AssemblyBom?.Count ?? 0) == 0) throw new ArgumentException($"{item.Name} 没有组装物料清单");
        var cost = RollUpCost(item);
        return $"{item.Name} 按组装物料清单卷积的单位成本 = {cost:0.#####}（{BomCostText(item)}）；商品卡片的单位成本现在是 {UnitCost(item):0.#####}" +
            "（原型的单位成本按库存价值 ÷ 数量算，组装入库后就是组件的实际成本）";
    }

    string BomCostText(Item item) => string.Join(" + ", (item.AssemblyBom ?? []).Where(c => M.ItemById(c.ItemId) != null).Select(c =>
    {
        var ci = M.ItemById(c.ItemId)!;
        return $"{ci.Name} {c.QtyPer:0.#####}{(c.Uom == "" ? ci.Unit : c.Uom)} × {c.QtyPerUom * ComponentCost(ci, new() { item.Id }):0.#####}";
    }));

    /// The cost a planning line suggests for an assembled item: its unit cost with stock, else the roll-up.
    decimal AsmPlanningCost(Item item) => ItemQty(item.Id) > 0 || (item.AssemblyBom?.Count ?? 0) == 0 ? UnitCost(item) : RollUpCost(item);

    // ---------- assembly orders ----------

    public AssemblyOrder AssemblyOrderOf(string? no) => AssemblyOrders.FirstOrDefault(t => t.No.Equals(no ?? "", StringComparison.OrdinalIgnoreCase))
        ?? throw new UiFieldException("no", $"找不到组装单：{no}");

    public AssemblyOrder NewAssemblyOrder()
    {
        string no;
        do { InvSeq["AO"] = InvSeq.GetValueOrDefault("AO") + 1; no = $"AO-{InvSeq["AO"]:000}"; }
        while (AssemblyOrders.Any(t => t.No == no));
        var date = WorkDate;
        var a = new AssemblyOrder
        {
            No = no, LocationId = M.Locations.FirstOrDefault(l => !l.UseAsInTransit)?.Id ?? 0,
            PostingDate = date, DueDate = date, StartingDate = date, EndingDate = date
        };
        AssemblyOrders.Add(a);
        return a;
    }

    public AssemblyLine AsmLineOf(AssemblyOrder a, int lineNo) => a.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new UiFieldException("lineNo", $"组装单 {a.No} 没有行 {lineNo}（可能已被删除，请刷新）");

    public AssemblyLine NewAsmLine(AssemblyOrder a, int? before = null)
    {
        var l = new AssemblyLine { LineNo = a.LastLineNo += 10000, LocationId = a.LocationId, DueDate = a.StartingDate, QtyPer = 1 };
        var at = before is { } b ? a.Lines.FindIndex(x => x.LineNo == b) : -1;
        if (at >= 0) a.Lines.Insert(at, l); else a.Lines.Add(l);
        RecalcAsmLine(a, l);
        return l;
    }

    /// 数量 = 数量（表头）× 每单位数量; 待消耗数量 = 待组装数量 × 每单位数量, not above what is left to consume.
    void RecalcAsmLine(AssemblyOrder a, AssemblyLine l)
    {
        l.Quantity = Math.Max(Q5(a.Quantity * l.QtyPer), l.ConsumedQty);
        l.QtyToConsume = Math.Min(Q5(a.QtyToAssemble * l.QtyPer), l.Quantity - l.ConsumedQty);
    }

    /// 商品编号 on the header: the lines are exploded from the item's assembly BOM (BC).
    public void SetAsmItem(AssemblyOrder a, Item item)
    {
        if (a.AssembledQty != 0) throw new UiFieldException("itemNo", $"组装单 {a.No} 已经组装过，不能改商品");
        if (item.Type != ItemType.Inventory) throw new UiFieldException("itemNo", $"{item.Name} 不是库存商品，不能组装");
        if (item.Blocked) throw new UiFieldException("itemNo", $"商品 {item.Name} 已冻结");
        var old = M.ItemById(a.ItemId)?.Name;
        a.ItemId = item.Id;
        if (a.Description == "" || a.Description == old) a.Description = item.Name;
        if (item.Tracking == TrackingCode.None) (a.LotNo, a.SerialNo, a.Expiry) = (null, null, null);
        a.BinCode = DefaultBin(item.Id, a.LocationId);
        ExplodeBom(a);
    }

    /// 刷新行 / the lines from the BOM (BC: Refresh Lines). Not once something was consumed.
    public void ExplodeBom(AssemblyOrder a)
    {
        if (a.Lines.Any(l => l.ConsumedQty != 0)) throw new ArgumentException($"组装单 {a.No} 已经消耗过组件，不能重新展开物料清单");
        var item = M.ItemById(a.ItemId) ?? throw new UiFieldException("itemNo", "先填商品编号");
        a.Lines.Clear();
        foreach (var c in item.AssemblyBom ?? [])
        {
            if (M.ItemById(c.ItemId) is not { } ci) continue;
            var l = new AssemblyLine
            {
                LineNo = a.LastLineNo += 10000, ItemId = ci.Id, Description = c.Description == "" ? ci.Name : c.Description, LocationId = a.LocationId,
                QtyPer = c.QtyPer, Uom = c.Uom, QtyPerUom = c.QtyPerUom, DueDate = a.StartingDate, Position = c.Position,
                BinCode = DefaultBin(ci.Id, a.LocationId)
            };
            a.Lines.Add(l);
            RecalcAsmLine(a, l);
        }
    }

    public void SetAsmQuantity(AssemblyOrder a, decimal q)
    {
        if (q < 0) throw new UiFieldException("quantity", "数量不能为负");
        if (q < a.AssembledQty) throw new UiFieldException("quantity", $"已经组装 {a.AssembledQty:0.#####}，数量不能小于它");
        a.Quantity = q;
        a.QtyToAssemble = q - a.AssembledQty;
        foreach (var l in a.Lines) RecalcAsmLine(a, l);
    }

    public void SetQtyToAssemble(AssemblyOrder a, decimal q)
    {
        if (q < 0 || q > a.Quantity - a.AssembledQty)
            throw new UiFieldException("quantityToAssemble", $"待组装数量要在 0 ~ {a.Quantity - a.AssembledQty:0.#####}（剩余数量）之间");
        a.QtyToAssemble = q;
        foreach (var l in a.Lines) RecalcAsmLine(a, l);
    }

    public void SetAsmLocation(AssemblyOrder a, Location loc)
    {
        if (loc.UseAsInTransit) throw new UiFieldException("locationCode", $"{loc.Name} 是在途地点，不能组装");
        if (a.AssembledQty != 0) throw new UiFieldException("locationCode", "已经组装过的组装单不能改地点");
        foreach (var l in a.Lines.Where(l => l.LocationId == a.LocationId && l.ConsumedQty == 0)) { l.LocationId = loc.Id; l.BinCode = DefaultBin(l.ItemId, loc.Id); }
        a.LocationId = loc.Id;
        a.BinCode = DefaultBin(a.ItemId, loc.Id);
    }

    public void SetAsmLineItem(AssemblyOrder a, AssemblyLine l, Item? item)
    {
        if (l.ConsumedQty != 0) throw new UiFieldException("no", "已经消耗过的行不能改商品");
        if (item == null) { (l.ItemId, l.Description, l.Uom, l.QtyPerUom) = (0, "", "", 1); return; }
        if (item.Type != ItemType.Inventory) throw new UiFieldException("no", $"{item.Name} 不是库存商品：原型的组装单只消耗库存商品");
        if (M.ItemById(a.ItemId) is { } output) CheckNoCycle(output, item.Id, "no");
        var old = M.ItemById(l.ItemId)?.Name;
        l.ItemId = item.Id;
        (l.Uom, l.QtyPerUom) = ("", 1);
        if (l.Description == "" || l.Description == old) l.Description = item.Name;
        if (item.Tracking == TrackingCode.None) (l.LotNo, l.SerialNo) = (null, null);
        l.BinCode = DefaultBin(item.Id, l.LocationId);
    }

    public void SetAsmLineQtyPer(AssemblyOrder a, AssemblyLine l, decimal q)
    {
        if (q < 0) throw new UiFieldException("quantityPer", "每单位数量不能为负");
        if (l.ConsumedQty != 0) throw new UiFieldException("quantityPer", "已经消耗过的行不能改每单位数量");
        l.QtyPer = q;
        RecalcAsmLine(a, l);
    }

    public void SetQtyToConsume(AssemblyLine l, decimal q)
    {
        if (q < 0 || q > l.Quantity - l.ConsumedQty)
            throw new UiFieldException("quantityToConsume", $"待消耗数量要在 0 ~ {l.Quantity - l.ConsumedQty:0.#####}（剩余数量）之间");
        l.QtyToConsume = q;
    }

    void CheckAsmHeader(AssemblyOrder a, out Item item)
    {
        item = M.ItemById(a.ItemId) ?? throw new UiFieldException("itemNo", $"组装单 {a.No} 没有商品编号");
        if (a.LocationId == 0) throw new UiFieldException("locationCode", $"组装单 {a.No} 没有地点代码");
        if (a.Quantity <= 0) throw new UiFieldException("quantity", $"组装单 {a.No} 的数量要大于 0");
    }

    /// 发布 (Release).
    public InvResult ReleaseAssembly(AssemblyOrder a)
    {
        if (a.Status == AssemblyStatus.Released) throw new ArgumentException($"组装单 {a.No} 已经发布");
        CheckAsmHeader(a, out _);
        if (a.Lines.FirstOrDefault(l => l.ItemId == 0 && l.Quantity != 0) is { } bad) throw new ArgumentException($"第 {bad.LineNo} 行有数量但没有编号");
        a.Status = AssemblyStatus.Released;
        return new($"组装单 {a.No} 已发布", AsmOpen(a.No));
    }

    public InvResult ReopenAssembly(AssemblyOrder a)
    {
        if (a.Status == AssemblyStatus.Open) throw new ArgumentException($"组装单 {a.No} 已经是未结");
        a.Status = AssemblyStatus.Open;
        return new($"组装单 {a.No} 已重新打开", AsmOpen(a.No));
    }

    public void DeleteAssemblyOrder(AssemblyOrder a) => AssemblyOrders.Remove(a);

    static object AsmOpen(string no) => new { page = "inv.assembly-order", @params = new Dictionary<string, string> { ["no"] = no } };

    /// 过账 (Post): consume 待消耗数量 of each line and output 待组装数量 in one 组装单 document; BC releases the order when posting.
    public InvResult PostAssembly(AssemblyOrder a)
    {
        CheckAsmHeader(a, out var item);
        if (!InRange(a.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {a.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        if (a.QtyToAssemble <= 0) throw new ArgumentException("没有要过账的内容（BC：There is nothing to post）：待组装数量是 0");
        if (a.QtyToAssemble > a.Quantity - a.AssembledQty) throw new UiFieldException("quantityToAssemble", "待组装数量超过剩余数量");
        if (item.Type != ItemType.Inventory) throw new ArgumentException($"{item.Name} 不是库存商品，不能组装");
        a.Status = AssemblyStatus.Released;
        var d = NewDoc(GlKind.Assembly, a.PostingDate);
        d.LocationId = a.LocationId; d.OrderNo = a.No; d.Dept = a.Dept;
        var todo = a.Lines.Where(l => l.QtyToConsume != 0).ToList();
        var used = new List<(ResEntry, decimal)>();
        foreach (var l in todo)
        {
            var ci = M.ItemById(l.ItemId) ?? throw new ArgumentException($"第 {l.LineNo} 行有待消耗数量但没有编号");
            if (ci.Type != ItemType.Inventory) throw new ArgumentException($"第 {l.LineNo} 行：{ci.Name} 不是库存商品");
            CheckNoCycle(item, ci.Id, "no");
            if (l.LocationId == 0) throw new ArgumentException($"第 {l.LineNo} 行没有地点代码");
            if (l.QtyToConsume > l.Quantity - l.ConsumedQty) throw new ArgumentException($"第 {l.LineNo} 行的待消耗数量超过剩余数量");
            var u = ci.UomOf(l.Uom, "unitOfMeasureCode");
            if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行：计量单位 {u.Code} 的每单位数量已改成 {u.QtyPer:0.#####}，请重新选单位代码");
            var baseQty = Uom.Base(l.QtyToConsume, u.QtyPer);
            // Reserved inventory first (Reservations.cs): those parts take the reserved entries; the rest as usual.
            var reserved = ReservedParts(ResDemandType.Assembly, a.No, l.LineNo, baseQty);
            var rest = baseQty - reserved.Sum(x => x.Qty);
            List<TrackReq>? given = l.LotNo != null || l.SerialNo != null ? [new TrackReq(l.LotNo, l.SerialNo, null, rest)] : null;
            var parts = reserved.Select(x => new TrackPart(-x.Qty, x.Ile.LotNo, x.Ile.SerialNo, x.Ile.Expiry))
                .Concat(rest > 0 ? TrackingParts(ci, -rest, false, l.LocationId, given) : []).ToList();
            var uomQtys = Uom.Split(-l.QtyToConsume, u.QtyPer, parts.Select(p => p.Qty).ToList());
            for (var i = 0; i < parts.Count; i++)
            {
                var g = Uom.Mark(new GlLine
                {
                    ItemId = ci.Id, Qty = parts[i].Qty, LocationId = l.LocationId, LotNo = parts[i].Lot, SerialNo = parts[i].Serial, Expiry = parts[i].Expiry,
                    Memo = l.Description, Dept = a.Dept, BinCode = l.BinCode
                }, ci, u, uomQtys[i]);
                if (i < reserved.Count) { MarkReserved(g, reserved[i].Res, reserved[i].Ile, ci); used.Add((reserved[i].Res, reserved[i].Qty)); }
                d.Lines.Add(g);
            }
        }
        // The output: one entry (one lot, or one serial for a quantity of 1).
        List<TrackReq>? outTrack = item.Tracking == TrackingCode.None ? null : [new TrackReq(a.LotNo, a.SerialNo, a.Expiry, a.QtyToAssemble)];
        var outParts = TrackingParts(item, a.QtyToAssemble, true, a.LocationId, outTrack);
        if (outParts.Count != 1) throw new ArgumentException($"{item.Name}：原型的组装产出只能有一个批号或序列号");
        d.Lines.Add(new GlLine
        {
            ItemId = item.Id, Qty = outParts[0].Qty, LocationId = a.LocationId, LotNo = outParts[0].Lot, SerialNo = outParts[0].Serial,
            Expiry = outParts[0].Expiry, Memo = a.Description, Dept = a.Dept, BinCode = a.BinCode
        });
        if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException(err); }
        ConsumeReservations(used);
        foreach (var l in todo) l.ConsumedQty += l.QtyToConsume;
        a.AssembledQty += a.QtyToAssemble;
        // BC: after posting, 待组装数量 = the remaining quantity, 待消耗数量 = what each line has left.
        a.QtyToAssemble = a.Quantity - a.AssembledQty;
        foreach (var l in a.Lines) l.QtyToConsume = l.Quantity - l.ConsumedQty;
        var done = a.AssembledQty == a.Quantity;
        if (done) AssemblyOrders.Remove(a);
        var output = Iles.Last(e => e.DocId == d.Id && e.AsmOutput);
        var value = Values.Where(v => v.IleNo == output.No).Sum(v => v.Amount);
        var msg = $"已过账组装单 {d.No}：{item.Name} {output.Qty:0.#####} {item.Unit}，存货价值 {value:N2}" + (done ? $"；组装单 {a.No} 已全部组装，已删除" : "");
        return new(msg, done ? new { page = "inv.posted-assembly-order", @params = new Dictionary<string, string> { ["no"] = d.No } } : AsmOpen(a.No));
    }

    // ---------- planning (Planning.cs) ----------

    /// An item's open assembly orders up to a date at the locations: what they will output (scheduled receipts) and what their lines
    /// will consume (demand), in base units.
    (decimal In, decimal Out) AssemblyAvailability(Item item, ICollection<int> locs, DateTime to)
    {
        decimal i = 0, o = 0;
        foreach (var a in AssemblyOrders)
        {
            if (a.ItemId == item.Id && locs.Contains(a.LocationId) && a.DueDate <= to) i += a.Quantity - a.AssembledQty;
            foreach (var l in a.Lines)
                if (l.ItemId == item.Id && locs.Contains(l.LocationId) && (l.DueDate ?? a.StartingDate) <= to) o += Uom.Base(l.Quantity - l.ConsumedQty, l.QtyPerUom);
        }
        return (i, o);
    }

    /// 执行操作消息 for a 组装 line: an assembly order for the item at the line's location, due on the line's due date.
    AssemblyOrder AssemblyFromPlan(ReqLine l)
    {
        var item = M.ItemById(l.ItemId)!;
        var a = NewAssemblyOrder();
        if (M.Locations.FirstOrDefault(x => x.Id == l.LocationId) is { } loc) SetAsmLocation(a, loc);
        a.StartingDate = l.OrderDate; a.DueDate = l.DueDate; a.EndingDate = l.DueDate;
        SetAsmItem(a, item);
        if (l.Description != "") a.Description = l.Description;
        SetAsmQuantity(a, Uom.Base(l.Quantity, l.QtyPerUom));
        return a;
    }

    /// Where an item's unit of measure is used by assembly (UomInUse's addition): BOMs and open assembly order lines.
    public string? AsmUomInUse(Item item, string code)
    {
        bool Is(string? c) => c != null && c.Equals(code, StringComparison.OrdinalIgnoreCase);
        if (M.Items.FirstOrDefault(p => p.AssemblyBom?.Any(c => c.ItemId == item.Id && Is(c.Uom)) == true) is { } parent) return $"{parent.Name} 的组装物料清单";
        if (AssemblyOrders.FirstOrDefault(a => a.Lines.Any(l => l.ItemId == item.Id && Is(l.Uom))) is { } o) return $"组装单 {o.No}";
        return null;
    }
}
