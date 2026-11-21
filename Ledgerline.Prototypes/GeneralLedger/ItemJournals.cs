using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第二期 (docs/ui-skeleton.md §5): 商品日记账 (Item Journal), 实物库存日记账 (Physical Inventory Journal) and 商品重分类日记账
// (Item Reclassification Journal), BC style. A batch is a draft that changes in place; posting turns its lines into ordinary
// documents of the book — 库存调整 (Adjustment) for item / physical inventory journals, 仓库调拨 (Transfer) for reclassification —
// so item ledger entries, value entries, FIFO layers, tracking and G/L go through the existing posting code (GlBook.PostCore),
// and preview (GlBook.DryRun) runs exactly that code. Posted lines leave the batch.

/// The three item journal templates (BC: Item Journal Template.Type = Item / Phys. Inventory / Transfer).
public enum ItemJnlTemplate { Item, Phys, Reclass }

/// BC: Item Journal Line."Entry Type" (the ones the prototype posts from journals).
public enum ItemEntryType { PositiveAdjmt, NegativeAdjmt, Transfer }

/// GlDoc.Origin of a document posted from an item journal (also picks its source code).
public static class ItemJnlOrigin
{
    public const string Item = "商品日记账", Phys = "实物库存日记账", Reclass = "商品重分类日记账";
}

public static class ItemJnlText
{
    public static string Text(this ItemJnlTemplate t) => t switch { ItemJnlTemplate.Item => "商品", ItemJnlTemplate.Phys => "实物库存", _ => "重分类" };
    public static string Origin(this ItemJnlTemplate t) => t switch { ItemJnlTemplate.Item => ItemJnlOrigin.Item, ItemJnlTemplate.Phys => ItemJnlOrigin.Phys, _ => ItemJnlOrigin.Reclass };
    /// Document no. series per template (BC: the batch's No. Series).
    public static string Prefix(this ItemJnlTemplate t) => t switch { ItemJnlTemplate.Item => "IJ", ItemJnlTemplate.Phys => "PHI", _ => "RCL" };

    public static ItemJnlTemplate ParseTemplate(string? s) => s switch
    {
        null or "" or "item" or "商品" or "商品日记账" => ItemJnlTemplate.Item,
        "phys" or "physInventory" or "实物库存" or "实物库存日记账" => ItemJnlTemplate.Phys,
        "reclass" or "transfer" or "重分类" or "商品重分类日记账" => ItemJnlTemplate.Reclass,
        _ => throw new UiFieldException("template", $"商品日记账模板看不懂：{s}（item / phys / reclass）")
    };

    public static string Text(this ItemEntryType t) => t switch { ItemEntryType.PositiveAdjmt => "正调整", ItemEntryType.NegativeAdjmt => "负调整", _ => "调拨" };

    public static ItemEntryType ParseEntryType(string? s) => s switch
    {
        "positiveAdjmt" or "正调整" => ItemEntryType.PositiveAdjmt,
        "negativeAdjmt" or "负调整" => ItemEntryType.NegativeAdjmt,
        "transfer" or "调拨" => ItemEntryType.Transfer,
        "purchase" or "采购" or "sale" or "销售" => throw new UiFieldException("entryType", "本原型的商品日记账只过账正调整、负调整（采购、销售请用单据）"),
        _ => throw new UiFieldException("entryType", $"分录类型看不懂：{s}（正调整 / 负调整）")
    };
}

/// BC: Item Journal Batch (with its lines). Name is unique within its template.
public class ItemJnlBatch
{
    public ItemJnlTemplate Template { get; set; }
    public string Name { get; set; } = "";
    public int LastLineNo { get; set; }
    public List<ItemJnlLine> Lines { get; set; } = new();
}

/// BC: Item Journal Line (the fields the three journals use).
public class ItemJnlLine
{
    public int LineNo { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime? DocumentDate { get; set; }
    public ItemEntryType EntryType { get; set; }
    public string DocNo { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    public int LocationId { get; set; }
    /// 新地点代码 (New Location Code), reclassification only.
    public int NewLocationId { get; set; }
    /// 数量: always ≥ 0, the entry type gives the direction (a physical inventory line: the difference).
    public decimal Quantity { get; set; }
    /// 单位代码 / 每单位数量 (ItemUoms.cs): "" = the item's base unit. 数量 and 单位金额 are in this unit; posting converts to base units.
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    /// 单位金额 (Unit Amount): a positive adjustment's unit cost (per the line's unit).
    public decimal UnitAmount { get; set; }
    /// 应用到分录 (Applies-to Entry): the inbound item ledger entry a negative adjustment / reclassification takes.
    public int AppliesToEntry { get; set; }
    public string? ReasonCode { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? NewLotNo { get; set; }
    public string? NewSerialNo { get; set; }
    public DateTime? NewExpiry { get; set; }
    /// 库位代码 / 新库位代码 (Bin Code / New Bin Code, Warehouse.cs) at a bin-mandatory location; blank = the default bin at posting.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BinCode { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NewBinCode { get; set; }
    /// 变体代码 (Variant Code, PurchPricing.cs); blank = none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VariantCode { get; set; }
    /// 实物库存日记账: 数量（计算）and 数量（实物）; a line made by 计算库存 has PhysInventory = true.
    public bool PhysInventory { get; set; }
    public decimal QtyCalculated { get; set; }
    public decimal QtyPhys { get; set; }
}

public partial class GlBook
{
    public List<ItemJnlBatch> ItemJnlBatches { get; } = new();
    /// Last number used per inventory series (IJ, PHI, RCL journal documents; TO transfer orders).
    public Dictionary<string, int> InvSeq { get; } = new();

    // ---------- one unit of work: all or nothing, batches and transfer orders included ----------

    record InvState(List<ItemJnlBatch> Batches, List<TransferOrder> Orders, Dictionary<string, int> Seq, List<RevalBatch> Reval);

    /// Remember the inventory drafts as they are; a rollback (failed write, preview) puts them back.
    void InvUndo()
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(new InvState(ItemJnlBatches, TransferOrders, InvSeq, RevalBatches));
        OnUndo(() =>
        {
            var s = JsonSerializer.Deserialize<InvState>(json)!;
            ItemJnlBatches.Clear(); ItemJnlBatches.AddRange(s.Batches);
            TransferOrders.Clear(); TransferOrders.AddRange(s.Orders);
            InvSeq.Clear(); foreach (var (k, v) in s.Seq) InvSeq[k] = v;
            RevalBatches.Clear(); RevalBatches.AddRange(s.Reval);
        });
        AsmUndo();
    }

    /// Run a change or a posting as one unit: if it throws, the ledgers, number series, batches and transfer orders are as before.
    public T InvUnit<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try { InvUndo(); return f(); }
        catch (ArgumentException) { Rollback(mark, true); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    // ---------- batches and lines ----------

    public const string DefaultItemBatch = "默认";

    public ItemJnlBatch? FindItemBatch(ItemJnlTemplate t, string? name) =>
        ItemJnlBatches.FirstOrDefault(b => b.Template == t && b.Name == (string.IsNullOrEmpty(name) ? DefaultItemBatch : name));

    public ItemJnlBatch ItemBatch(ItemJnlTemplate t, string? name, bool create = false)
    {
        var b = FindItemBatch(t, name);
        if (b != null) return b;
        if (!create) throw new UiFieldException("batch", $"{t.Origin()}没有批：{name}");
        ItemJnlBatches.Add(b = new ItemJnlBatch { Template = t, Name = string.IsNullOrEmpty(name) ? DefaultItemBatch : name });
        return b;
    }

    /// The next document no. of a template's series that no posted document and no batch line uses (not taken until posted).
    public string NextItemJnlDocNo(ItemJnlTemplate t)
    {
        var prefix = t.Prefix();
        for (var n = InvSeq.GetValueOrDefault(prefix) + 1; ; n++)
        {
            var no = $"{prefix}-{n:000}";
            if (Doc(no) == null && ItemJnlBatches.All(b => b.Lines.All(l => l.DocNo != no))) return no;
        }
    }

    public ItemJnlLine ItemJnlLineOf(ItemJnlBatch b, int lineNo) => b.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new ArgumentException($"{b.Template.Origin()}批 {b.Name} 没有行 {lineNo}（可能已被删除，请刷新）");

    /// A new line, BC style: posting date, document no., entry type and location from the line before; else the work date,
    /// the next number of the series, 正调整 (调拨 on a reclassification journal) and the first location.
    public ItemJnlLine InsertItemJnlLine(ItemJnlBatch b, JsonObject? values, int? before = null)
    {
        var at = before is { } bn ? b.Lines.FindIndex(x => x.LineNo == bn) : -1;
        var prev = at > 0 ? b.Lines[at - 1] : at == 0 ? null : b.Lines.LastOrDefault();
        var firstLoc = M.Locations.FirstOrDefault(l => !l.UseAsInTransit)?.Id ?? 0;
        var l = new ItemJnlLine
        {
            PostingDate = prev?.PostingDate ?? WorkDate,
            DocNo = prev?.DocNo ?? NextItemJnlDocNo(b.Template),
            EntryType = b.Template == ItemJnlTemplate.Reclass ? ItemEntryType.Transfer : prev?.EntryType ?? ItemEntryType.PositiveAdjmt,
            LocationId = prev?.LocationId ?? firstLoc,
            NewLocationId = b.Template == ItemJnlTemplate.Reclass ? prev?.NewLocationId ?? 0 : 0,
            PhysInventory = false,
        };
        SetItemJnlFields(b, l, values);
        l.LineNo = b.LastLineNo += 10000;
        if (at >= 0) b.Lines.Insert(at, l); else b.Lines.Add(l);
        return l;
    }

    /// Change fields of one line; all given fields are checked on a copy first, so a refused value changes nothing.
    public void UpdateItemJnlLine(ItemJnlBatch b, int lineNo, JsonObject? values)
    {
        var i = b.Lines.FindIndex(x => x.LineNo == lineNo);
        if (i < 0) throw new ArgumentException($"{b.Template.Origin()}批 {b.Name} 没有行 {lineNo}（可能已被删除，请刷新）");
        var copy = JsonSerializer.Deserialize<ItemJnlLine>(JsonSerializer.Serialize(b.Lines[i]))!;
        SetItemJnlFields(b, copy, values);
        b.Lines[i] = copy;
    }

    public void DeleteItemJnlLine(ItemJnlBatch b, int lineNo) => b.Lines.Remove(ItemJnlLineOf(b, lineNo));

    public Location LocationByCode(string code, string field) =>
        M.Locations.FirstOrDefault(x => x.Name == code) ?? throw new UiFieldException(field, $"找不到地点：{code}");

    /// The page's field keys → the line, in an order where the item comes before what depends on it. Errors name the field.
    void SetItemJnlFields(ItemJnlBatch b, ItemJnlLine l, JsonObject? v)
    {
        if (v == null) return;
        var phys = b.Template == ItemJnlTemplate.Phys;
        var reclass = b.Template == ItemJnlTemplate.Reclass;
        string? S(string k) => v.Str(k) is { Length: > 0 } s ? s : null;
        void Field(string k, Action<string?> set)
        {
            if (!v.Has(k)) return;
            try { set(S(k)); }
            catch (UiFieldException) { throw; }
            catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
        }
        void NotOnCalculated(string what)
        {
            if (l.PhysInventory) throw new ArgumentException($"这一行是「计算库存」生成的，不能改{what}；只填数量（实物）");
        }
        Field("postingDate", s => l.PostingDate = v.Date("postingDate") ?? throw new ArgumentException("过账日期不能为空"));
        Field("documentDate", s => l.DocumentDate = v.Date("documentDate"));
        Field("documentNo", s => l.DocNo = s ?? throw new ArgumentException("单据号不能为空"));
        Field("externalDocumentNo", s => l.ExtDocNo = s ?? "");
        Field("entryType", s =>
        {
            if (phys || reclass) throw new ArgumentException(phys ? "实物库存日记账的分录类型由数量差额决定" : "重分类日记账的分录类型总是调拨");
            l.EntryType = ItemJnlText.ParseEntryType(s);
        });
        Field("itemNo", s =>
        {
            NotOnCalculated("商品");
            if (s == null) { (l.ItemId, l.Description, l.UnitAmount, l.Uom, l.QtyPerUom, l.VariantCode) = (0, "", 0, "", 1, null); return; }
            var item = GlOps.FindItem(M, s);
            if (item.Type != ItemType.Inventory) throw new ArgumentException($"{item.Name} 是{item.Type.Text()}商品，没有库存，不能用商品日记账");
            if (item.Blocked) throw new ArgumentException($"商品 {item.Name} 已冻结");
            var oldName = M.ItemById(l.ItemId)?.Name;
            if (l.ItemId != item.Id) l.VariantCode = null;
            l.ItemId = item.Id;
            if (l.Description == "" || l.Description == oldName) l.Description = item.Name;
            // BC: Unit Amount defaults to the item's unit cost on an adjustment line; the line starts in the base unit.
            (l.Uom, l.QtyPerUom) = ("", 1);
            l.UnitAmount = UnitCost(item);
            if (item.Tracking == TrackingCode.None) (l.LotNo, l.SerialNo, l.Expiry, l.NewLotNo, l.NewSerialNo, l.NewExpiry) = (null, null, null, null, null, null);
            // BC: the bin defaults from the item's default bin content (else the location's default bin).
            l.BinCode = DefaultBin(item.Id, l.LocationId);
            if (reclass) l.NewBinCode = l.NewLocationId != 0 && l.NewLocationId != l.LocationId ? DefaultBin(item.Id, l.NewLocationId) : null;
        });
        Field("description", s => l.Description = s ?? "");
        Field("variantCode", s =>
        {
            NotOnCalculated("变体代码");
            if (s != null && l.ItemId == 0) throw new ArgumentException("先填商品编号，再选变体代码");
            l.VariantCode = s == null ? null : CheckVariant(M.ItemById(l.ItemId)!, s, "variantCode");
        });
        Field("locationCode", s =>
        {
            NotOnCalculated("地点");
            var loc = s == null ? throw new ArgumentException("地点代码不能为空") : LocationByCode(s, "locationCode");
            if (loc.UseAsInTransit) throw new ArgumentException($"{loc.Name} 是在途地点，只能由调拨单使用");
            if (loc.Id != l.LocationId) l.BinCode = DefaultBin(l.ItemId, loc.Id);
            l.LocationId = loc.Id;
        });
        Field("newLocationCode", s =>
        {
            if (!reclass) throw new ArgumentException("只有重分类日记账有新地点代码");
            var loc = s == null ? null : LocationByCode(s, "newLocationCode");
            if (loc is { UseAsInTransit: true }) throw new ArgumentException($"{loc.Name} 是在途地点，只能由调拨单使用");
            l.NewLocationId = loc?.Id ?? 0;
            l.NewBinCode = l.NewLocationId != 0 && l.NewLocationId != l.LocationId ? DefaultBin(l.ItemId, l.NewLocationId) : null;
        });
        Field("binCode", s => { NotOnCalculated("库位代码"); l.BinCode = CheckBinCode(l.LocationId, s, "binCode"); });
        Field("newBinCode", s =>
        {
            if (!reclass) throw new ArgumentException("只有重分类日记账有新库位代码");
            l.NewBinCode = CheckBinCode(l.NewLocationId != 0 ? l.NewLocationId : l.LocationId, s, "newBinCode");
        });
        Field("unitOfMeasureCode", s =>
        {
            if (phys) throw new ArgumentException("实物库存日记账按基本计量单位盘点");
            if (l.ItemId == 0) throw new ArgumentException("先填商品编号，再选单位代码");
            var item = M.ItemById(l.ItemId)!;
            var u = item.UomOf(s, "unitOfMeasureCode");
            if (u.QtyPer == l.QtyPerUom && (u.Code == item.Unit ? "" : u.Code) == l.Uom) return;
            l.Uom = u.Code == item.Unit ? "" : u.Code; l.QtyPerUom = u.QtyPer;
            // BC: the unit amount follows the unit (the item's unit cost × 每单位数量).
            l.UnitAmount = UnitCost(item) * u.QtyPer;
        });
        Field("quantity", s =>
        {
            if (phys) throw new ArgumentException("实物库存日记账的数量 = 数量（实物）− 数量（计算），请填数量（实物）");
            var q = v.Dec("quantity") ?? 0;
            if (q < 0) throw new ArgumentException("数量不能为负：方向由分录类型（正调整 / 负调整）决定");
            l.Quantity = q;
        });
        void NotStandard()
        {
            if (M.ItemById(l.ItemId) is { Costing: CostingMethod.Standard } std)
                throw new ArgumentException($"{std.Name} 是标准成本商品：正调整按标准成本 {std.StandardCost:0.#####} 入库，单位金额不能改（要改标准成本用重估日记账）");
        }
        Field("unitAmount", s =>
        {
            NotStandard();
            var u = v.Dec("unitAmount") ?? 0;
            if (u < 0) throw new ArgumentException("单位金额不能为负");
            l.UnitAmount = u;
        });
        Field("amount", s =>
        {
            NotStandard();
            var a = v.Dec("amount") ?? 0;
            if (l.Quantity == 0) throw new ArgumentException("先填数量，再填金额（金额 = 数量 × 单位金额）");
            l.UnitAmount = Math.Round(a / l.Quantity, 5, MidpointRounding.AwayFromZero);
        });
        Field("qtyPhysInventory", s =>
        {
            if (!phys) throw new ArgumentException("只有实物库存日记账有数量（实物）");
            var q = v.Dec("qtyPhysInventory") ?? 0;
            if (q < 0) throw new ArgumentException("数量（实物）不能为负");
            l.QtyPhys = q;
        });
        Field("appliesToEntry", s =>
        {
            var n = v.Int("appliesToEntry") ?? 0;
            if (n != 0 && (n < 1 || n > Iles.Count)) throw new ArgumentException($"没有商品分类账分录 {n}");
            if (n != 0 && (Iles[n - 1].ItemId != l.ItemId || Iles[n - 1].Qty <= 0)) throw new ArgumentException($"商品分类账分录 {n} 不是这个商品的入库分录");
            l.AppliesToEntry = n;
        });
        Field("reasonCode", s =>
        {
            if (s != null && M.ReasonCodes.All(x => x.Code != s)) throw new ArgumentException($"找不到原因代码：{s}");
            l.ReasonCode = s;
        });
        Field("shortcutDimension1Code", s => l.Dept = s);
        Field("shortcutDimension2Code", s => l.Project = s);
        Field("lotNo", s => { NotOnCalculated("批号"); l.LotNo = s; });
        Field("serialNo", s => { NotOnCalculated("序列号"); l.SerialNo = s; });
        Field("expirationDate", s => l.Expiry = v.Date("expirationDate"));
        Field("newLotNo", s => { if (!reclass) throw new ArgumentException("只有重分类日记账有新批号"); l.NewLotNo = s; });
        Field("newSerialNo", s => { if (!reclass) throw new ArgumentException("只有重分类日记账有新序列号"); l.NewSerialNo = s; });
        Field("newExpirationDate", s => { if (!reclass) throw new ArgumentException("只有重分类日记账有新到期日期"); l.NewExpiry = v.Date("newExpirationDate"); });
        if (phys)
        {
            // BC: Quantity = |Qty. (Phys. Inventory) − Qty. (Calculated)|, the sign picks 正调整 / 负调整.
            var diff = l.QtyPhys - l.QtyCalculated;
            l.Quantity = Math.Abs(diff);
            l.EntryType = diff >= 0 ? ItemEntryType.PositiveAdjmt : ItemEntryType.NegativeAdjmt;
        }
    }

    // ---------- 计算库存 (Calculate Inventory) ----------

    /// Fill a physical inventory batch with one line per item × location (× lot / serial for tracked items) that has stock on
    /// the date: 数量（计算）= the quantity on hand then, 数量（实物）starts equal to it (BC), unit amount = the item's unit cost.
    /// Item and location filters as BC's request page; in-transit locations are not counted. Lines already in the batch for an
    /// item / location (/ lot) are left alone. includeZero: also items with no stock (BC: Items Not on Inventory).
    public string CalculateInventory(ItemJnlBatch b, DateTime date, string? itemFilter, string? locationFilter, bool includeZero)
    {
        if (b.Template != ItemJnlTemplate.Phys) throw new ArgumentException("「计算库存」只用在实物库存日记账");
        var items = itemFilter == null ? M.Items.Where(i => i.Type == ItemType.Inventory).ToList() : [GlOps.FindItem(M, itemFilter)];
        var locs = M.Locations.Where(l => !l.UseAsInTransit && (locationFilter == null || l.Name == locationFilter)).ToList();
        if (locationFilter != null && locs.Count == 0) throw new UiFieldException("location", $"找不到地点：{locationFilter}");
        var docNo = b.Lines.FirstOrDefault()?.DocNo ?? NextItemJnlDocNo(b.Template);
        var added = 0;
        foreach (var item in items.OrderBy(i => i.No, StringComparer.Ordinal))
        {
            if (item.Type != ItemType.Inventory) throw new UiFieldException("item", $"{item.Name} 不是库存商品");
            var unit = UnitCost(item);
            var tracked = item.Tracking != TrackingCode.None;
            // 变体 (PurchPricing.cs): one line per variant too (BC counts per item, variant, location).
            var groups = ItemIles(item.Id).Where(e => e.Date <= date)
                .GroupBy(e => (e.LocationId, Lot: tracked ? e.LotNo : null, Serial: tracked ? e.SerialNo : null, e.VariantCode))
                .Select(g => (g.Key.LocationId, g.Key.Lot, g.Key.Serial, Qty: g.Sum(e => e.Qty), Expiry: g.Max(e => e.Expiry), g.Key.VariantCode))
                .Where(x => x.Qty != 0 || includeZero).ToList();
            foreach (var loc in locs)
            {
                // A bin-mandatory location is counted per bin (BC: the physical inventory journal has a line per bin content),
                // from the warehouse entries up to the date.
                var here = loc.BinMandatory
                    ? Whse.Entries.Where(w => w.ItemId == item.Id && w.LocationId == loc.Id && w.Date <= date)
                        .GroupBy(w => (w.BinCode, Lot: tracked ? w.LotNo : null, Serial: tracked ? w.SerialNo : null))
                        .Select(g => (Bin: (string?)g.Key.BinCode, g.Key.Lot, g.Key.Serial, Qty: g.Sum(w => w.Qty), Expiry: ExpiryOf(item.Id, g.Key.Lot), VariantCode: (string?)null))
                        .Where(x => x.Qty != 0 || includeZero).OrderBy(x => x.Bin).ThenBy(x => x.Lot).ThenBy(x => x.Serial).ToList()
                    : groups.Where(x => x.LocationId == loc.Id).OrderBy(x => x.Lot).ThenBy(x => x.Serial)
                        .Select(x => (Bin: (string?)null, x.Lot, x.Serial, x.Qty, x.Expiry, x.VariantCode)).ToList();
                if (here.Count == 0 && includeZero && !tracked) here.Add((DefaultBin(item.Id, loc.Id), null, null, 0m, null, null));
                foreach (var g in here)
                {
                    if (b.Lines.Any(l => l.ItemId == item.Id && l.LocationId == loc.Id && l.LotNo == g.Lot && l.SerialNo == g.Serial && l.BinCode == g.Bin && l.VariantCode == g.VariantCode)) continue;
                    b.Lines.Add(new ItemJnlLine
                    {
                        LineNo = b.LastLineNo += 10000, PostingDate = date, DocNo = docNo, ItemId = item.Id, Description = item.Name,
                        LocationId = loc.Id, PhysInventory = true, QtyCalculated = g.Qty, QtyPhys = g.Qty, Quantity = 0,
                        EntryType = ItemEntryType.PositiveAdjmt, UnitAmount = unit, LotNo = g.Lot, SerialNo = g.Serial, Expiry = g.Expiry, BinCode = g.Bin,
                        VariantCode = g.VariantCode
                    });
                    added++;
                }
            }
        }
        return added == 0 ? "没有新的行（筛选范围内没有库存，或这些商品 / 地点已经在批里）"
            : $"已计算库存：{added} 行（截至 {date:yyyy-MM-dd}，单据号 {docNo}）。请在「数量（实物）」填实际盘点数，差额过账成正调整 / 负调整。";
    }

    // ---------- 过账 (Post) ----------

    /// Post a batch: one document per document no. and posting date (库存调整, or 仓库调拨 for reclassification), lines with
    /// nothing to post (a counted quantity equal to the calculated one) only leave the batch. Returns the message.
    public string PostItemJournal(ItemJnlBatch b)
    {
        if (b.Lines.Count == 0) throw new ArgumentException($"{b.Template.Origin()}批 {b.Name} 没有行");
        var phys = b.Template == ItemJnlTemplate.Phys;
        var reclass = b.Template == ItemJnlTemplate.Reclass;
        foreach (var l in b.Lines)
        {
            var where = $"行 {l.LineNo}（单据 {l.DocNo}）";
            if (l.ItemId == 0) throw new ArgumentException($"{where}没有商品编号：填上或删掉这一行");
            if (l.DocNo == "") throw new ArgumentException($"{where}没有单据号");
            if (!phys && l.Quantity == 0) throw new ArgumentException($"{where}数量为 0");
            if (!InRange(l.PostingDate)) throw new ArgumentException($"{where}过账日期 {l.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
            if (l.LocationId == 0) throw new ArgumentException($"{where}没有地点代码");
            if (reclass)
            {
                if (l.NewLocationId == 0) l.NewLocationId = l.LocationId;
                if (l.NewLocationId == l.LocationId && l.NewLotNo == null && l.NewSerialNo == null && l.NewExpiry == null
                    && (l.NewBinCode == null || string.Equals(l.NewBinCode, l.BinCode ?? DefaultBin(l.ItemId, l.LocationId), StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"{where}新地点、新库位、新批号、新序列号都和原来一样：没有要重分类的");
            }
        }
        var posted = new List<GlDoc>();
        var skipped = 0;
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.PostingDate)).ToList())
        {
            var lines = g.Where(l => l.Quantity != 0).ToList();
            skipped += g.Count() - lines.Count;
            if (lines.Count == 0) continue;
            if (Doc(g.Key.DocNo) != null) throw new UiFieldException("documentNo", $"单据号 {g.Key.DocNo} 已经过账过（原型要求单据号不重复），请换一个");
            var d = new GlDoc
            {
                Id = _id++, No = g.Key.DocNo, Kind = reclass ? GlKind.Transfer : GlKind.Adjustment, Date = g.Key.PostingDate,
                LocationId = lines[0].LocationId, ToLocationId = reclass ? lines[0].NewLocationId : 0, Origin = b.Template.Origin(),
                ExtDocNo = lines[0].ExtDocNo
            };
            foreach (var l in lines) d.Lines.AddRange(JournalGlLines(l, reclass));
            if (Post(d) is { } err) { Docs.Remove(d); throw new ArgumentException($"单据 {d.No}：{err}"); }
            posted.Add(d);
            var prefix = b.Template.Prefix();
            if (d.No.StartsWith(prefix + "-") && int.TryParse(d.No[(prefix.Length + 1)..], out var n) && n > InvSeq.GetValueOrDefault(prefix)) InvSeq[prefix] = n;
        }
        var count = b.Lines.Count;
        b.Lines.Clear();
        var what = posted.Count == 0 ? "没有要过账的差额" : $"已过账 {string.Join("、", posted.Select(p => $"{p.Kind.Text()} {p.No}"))}";
        return $"{b.Template.Origin()} {b.Name}：{what}（{count} 行{(skipped > 0 ? $"，其中 {skipped} 行数量相同不过账" : "")}）。批已清空。";
    }

    /// One journal line → document lines (one per lot / serial, by the item tracking rules: inbound names them, outbound lots FEFO).
    List<GlLine> JournalGlLines(ItemJnlLine l, bool reclass)
    {
        var item = M.ItemById(l.ItemId)!;
        var outbound = reclass || l.EntryType == ItemEntryType.NegativeAdjmt;
        // 数量（基本）: the item ledger counts base units; the unit amount stays per the line's unit.
        var u = item.UomOf(l.Uom, "unitOfMeasureCode");
        if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"行 {l.LineNo}：计量单位 {u.Code} 的每单位数量已改成 {u.QtyPer:0.#####}，请重新选单位代码");
        var baseQty = Uom.Base(l.Quantity, u.QtyPer);
        if (l.AppliesToEntry != 0 && outbound)
        {
            var e = Iles[l.AppliesToEntry - 1];
            var left = RemainingQtys(item.Id).GetValueOrDefault(e.No);
            if (e.LocationId != l.LocationId) throw new UiFieldException("appliesToEntry", $"行 {l.LineNo}：商品分类账分录 {e.No} 在 {M.LocName(e.LocationId)}，不在 {M.LocName(l.LocationId)}");
            if (left < baseQty) throw new UiFieldException("appliesToEntry", $"行 {l.LineNo}：商品分类账分录 {e.No} 只剩 {left:0.#####} {item.Unit}");
        }
        List<TrackReq>? given = l.LotNo != null || l.SerialNo != null ? [new TrackReq(l.LotNo, l.SerialNo, l.Expiry, baseQty)] : null;
        var parts = TrackingParts(item, outbound ? -baseQty : baseQty, !outbound, l.LocationId, given);
        var uomQtys = Uom.Split(outbound && !reclass ? -l.Quantity : l.Quantity, u.QtyPer, parts.Select(p => reclass ? Math.Abs(p.Qty) : p.Qty).ToList());
        return parts.Select((p, i) => Uom.Mark(new GlLine
        {
            ItemId = item.Id, Qty = reclass ? Math.Abs(p.Qty) : p.Qty, LocationId = l.LocationId, NewLocationId = reclass ? l.NewLocationId : 0,
            LotNo = p.Lot, SerialNo = p.Serial, Expiry = p.Expiry,
            NewLotNo = reclass ? l.NewLotNo : null, NewSerialNo = reclass ? l.NewSerialNo : null, NewExpiry = reclass ? l.NewExpiry : null,
            UnitCost = !outbound && l.UnitAmount > 0 ? l.UnitAmount : null, ApplToIleNo = outbound ? l.AppliesToEntry : 0,
            ReasonCode = l.ReasonCode, Dept = l.Dept, Project = l.Project, Memo = l.Description,
            BinCode = l.BinCode, NewBinCode = reclass ? l.NewBinCode : null, VariantCode = l.VariantCode
        }, item, u, uomQtys[i])).ToList();
    }

    // ---------- 剩余数量 (Remaining Quantity) ----------

    /// 剩余数量 of each of an item's ledger entries, from the item applications: an inbound entry minus what outbound entries took
    /// of it, an outbound entry's quantity not yet applied to an inbound (negative). FIFO items use the cost replay's applications;
    /// other costing methods use the same rules for quantities only (an outbound takes its applies-to entry first, then the
    /// oldest open inbound at its location and lot / serial; one that finds none waits for the next inbound there).
    /// asOf: only the entries up to that date (重估日记账's 计算存货价值).
    public Dictionary<int, decimal> RemainingQtys(int itemId, DateTime? asOf = null)
    {
        var g = asOf is { } cut ? ItemIles(itemId).Where(e => e.Date <= cut).ToList() : ItemIles(itemId);
        var rem = g.ToDictionary(e => e.No, e => e.Qty);
        if (M.ItemById(itemId) is { Costing: CostingMethod.Fifo })
        {
            var apps = new List<ItemApplication>();
            if (asOf != null) Replay([itemId], apps, asOf);
            foreach (var a in asOf != null ? apps : ItemApplications(itemId))
            {
                rem[a.InboundEntryNo] = rem.GetValueOrDefault(a.InboundEntryNo) - a.Qty;
                rem[a.OutboundEntryNo] = rem.GetValueOrDefault(a.OutboundEntryNo) + a.Qty;
            }
            return rem;
        }
        // Open inbound entries (qty left) and outbounds still waiting, in posting order.
        var open = new List<Ile>();
        foreach (var e in g)
        {
            if (e.Qty > 0)
            {
                foreach (var w in g.Where(w => w.Qty < 0 && rem[w.No] < 0 && open.Contains(w) && w.LocationId == e.LocationId && w.VariantCode == e.VariantCode
                             && (w.LotNo == null || w.LotNo == e.LotNo) && (w.SerialNo == null || w.SerialNo == e.SerialNo)).ToList())
                {
                    var fill = Math.Min(rem[e.No], -rem[w.No]);
                    if (fill <= 0) break;
                    rem[e.No] -= fill; rem[w.No] += fill;
                }
                if (rem[e.No] > 0) open.Add(e);
                continue;
            }
            var qty = -e.Qty;
            IEnumerable<Ile> from = open.Where(x => x.Qty > 0 && rem[x.No] > 0);
            if (e.ApplyFromIle != 0 && rem.ContainsKey(e.ApplyFromIle) && Iles[e.ApplyFromIle - 1].Qty > 0)
                from = from.Where(x => x.No == e.ApplyFromIle).Concat(from.Where(x => x.No != e.ApplyFromIle));
            foreach (var x in from.Where(x => x.No == e.ApplyFromIle || (x.LocationId == e.LocationId && x.VariantCode == e.VariantCode
                         && (e.LotNo == null || x.LotNo == e.LotNo) && (e.SerialNo == null || x.SerialNo == e.SerialNo))).ToList())
            {
                if (qty == 0) break;
                var take = Math.Min(qty, rem[x.No]);
                rem[x.No] -= take; qty -= take;
            }
            rem[e.No] = -qty;
            if (qty > 0) open.Add(e);
            open.RemoveAll(x => rem[x.No] == 0);
        }
        return rem;
    }
}
