using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第三期 D (docs/ui-skeleton.md §8): 库位 (Bins), BC basic warehouse. A location with 库位强制 (Bin Mandatory) keeps its stock
// in bins: every item ledger entry posted there writes a 仓库分录 (Warehouse Entry) on one bin, appended like the other ledgers
// (GlBook.PostCore → PostWhse, so preview and posting run the same code and a failed posting cuts them back). A line names its bin
// (GlLine.BinCode; a transfer / reclassification line's inbound leg NewBinCode); blank = the item's default bin content at the
// location, else the location's 默认库位. An outbound that would take a bin below zero (per lot / serial) is refused. 库位内容
// (Bin Content) = the quantity per item × location × bin, from the warehouse entries, plus the rows kept for 默认 / 固定.
// Locations without 库位强制, and books from before bins, write no warehouse entries and post as before.

/// BC: Bin. Code is unique within its location.
public class Bin
{
    public int LocationId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 冻结移动 (Block Movement: All): nothing may be put into or taken out of the bin.
    public bool Blocked { get; set; }
}

/// BC: Bin Content, the rows someone set up (默认 / 固定). Quantities are not stored: they are the bin's warehouse entries.
public class BinContent
{
    public int LocationId { get; set; }
    public string BinCode { get; set; } = "";
    public int ItemId { get; set; }
    /// 固定 (Fixed): the row stays when the bin is empty.
    public bool Fixed { get; set; }
    /// 默认 (Default): the item's default bin at the location (one per item × location).
    public bool Default { get; set; }
}

/// BC: Warehouse Entry (basic warehouse): one bin's quantity movement for one item ledger entry; appended, never changed.
public class WhseEntry
{
    public int No { get; set; }
    public DateTime Date { get; set; }
    public int DocId { get; set; }
    public string DocNo { get; set; } = "";
    public int ItemId { get; set; }
    public int LocationId { get; set; }
    public string BinCode { get; set; } = "";
    /// Base units, signed like the item ledger entry.
    public decimal Qty { get; set; }
    public int IleNo { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    /// 分录类型: 正调整 / 负调整 / 移动 (BC: Positive Adjmt. / Negative Adjmt. / Movement).
    public string EntryType { get; set; } = "";
    /// 来源单据: what posted it (采购收货, 调拨发货, 商品重分类日记账 …).
    public string SourceDoc { get; set; } = "";
    public string SourceCode { get; set; } = "";
}

/// Bins, bin contents, warehouse entries and reservations; absent in older books (= none) and not written while empty.
public class WhseData
{
    public List<Bin> Bins { get; set; } = new();
    public List<BinContent> BinContents { get; set; } = new();
    public List<WhseEntry> Entries { get; set; } = new();
    public List<ResEntry> Reservations { get; set; } = new();
    public int LastResNo { get; set; }
    [JsonIgnore] public bool IsEmpty => Bins.Count == 0 && BinContents.Count == 0 && Entries.Count == 0 && Reservations.Count == 0;
}

public partial class GlBook
{
    public WhseData Whse { get; private set; } = new();

    Location? LocById(int id) => M.Locations.FirstOrDefault(l => l.Id == id);

    public bool IsBinMandatory(int locationId) => LocById(locationId)?.BinMandatory == true;

    public Bin? BinOf(int locationId, string? code) => string.IsNullOrEmpty(code) ? null
        : Whse.Bins.FirstOrDefault(b => b.LocationId == locationId && b.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// The bin a line takes when it names none (BC): the item's default bin content at the location, else the location's 默认库位.
    /// Null at a location without 库位强制.
    public string? DefaultBin(int itemId, int locationId)
    {
        if (LocById(locationId) is not { BinMandatory: true } loc) return null;
        return Whse.BinContents.FirstOrDefault(c => c.LocationId == locationId && c.ItemId == itemId && c.Default)?.BinCode ?? loc.DefaultBin;
    }

    /// A bin code typed on a line: blank = none; else it must be a bin of the line's location, which must be bin mandatory.
    public string? CheckBinCode(int locationId, string? code, string field)
    {
        if (string.IsNullOrEmpty(code)) return null;
        var loc = LocById(locationId) ?? throw new UiFieldException(field, "先填地点代码，再填库位代码");
        if (!loc.BinMandatory) throw new UiFieldException(field, $"地点 {loc.Name} 没有勾「库位强制」，库位代码要为空");
        var b = BinOf(locationId, code) ?? throw new UiFieldException(field, $"地点 {loc.Name} 没有库位 {code}（在「库位」页上新建）");
        if (b.Blocked) throw new UiFieldException(field, $"库位 {loc.Name} {b.Code} 已冻结移动");
        return b.Code;
    }

    /// Quantity in a bin (optionally one lot / serial only), from the warehouse entries.
    public decimal BinQty(int itemId, int locationId, string bin, bool byTracking = false, string? lot = null, string? serial = null) =>
        Whse.Entries.Where(w => w.ItemId == itemId && w.LocationId == locationId && w.BinCode.Equals(bin, StringComparison.OrdinalIgnoreCase)
            && (!byTracking || (w.LotNo == lot && w.SerialNo == serial))).Sum(w => w.Qty);

    // ---------- posting (called from PostCore, after the new item ledger entries are in) ----------

    /// One warehouse entry per new item ledger entry at a bin-mandatory location, on the line's bin (default bin when blank; the
    /// bin used is written back on the line, so the posted document shows it). A bin given at a location without 库位强制 is
    /// refused, as is an outbound that would take a bin (lot / serial) below zero.
    void PostWhse(GlDoc d, List<Ile> newIles)
    {
        var news = newIles.Select(e => e.No).ToHashSet();
        if (!newIles.Any(e => IsBinMandatory(e.LocationId)) && !d.Lines.Any(l => l.BinCode != null || l.NewBinCode != null)) return;
        var byIle = new Dictionary<int, (GlLine Line, bool Into)>();
        foreach (var l in d.Lines.Where(l => news.Contains(l.IleNo)))
        {
            byIle[l.IleNo] = (l, false);
            if (d.Kind.IsTransfer()) byIle[l.IleNo + 1] = (l, true);
        }
        var source = d.Origin != "" && d.Kind is GlKind.Adjustment or GlKind.Transfer ? d.Origin : d.Kind.Text();
        var added = new List<WhseEntry>();
        foreach (var e in newIles)
        {
            if (!byIle.TryGetValue(e.No, out var x)) continue;
            var item = M.ItemById(e.ItemId)!;
            var given = x.Into ? x.Line.NewBinCode : x.Line.BinCode;
            var loc = LocById(e.LocationId);
            if (loc is not { BinMandatory: true })
            {
                if (!string.IsNullOrEmpty(given))
                    throw new ArgumentException($"{item.Name}：地点 {loc?.Name} 没有勾「库位强制」，库位代码 {given} 要为空");
                continue;
            }
            var code = string.IsNullOrEmpty(given) ? DefaultBin(e.ItemId, e.LocationId) : given;
            if (code == null)
                throw new ArgumentException($"{item.Name}：地点 {loc.Name} 要求库位（库位强制），请填库位代码（这个商品在 {loc.Name} 没有默认库位内容，地点也没有默认库位）");
            var bin = BinOf(e.LocationId, code) ?? throw new ArgumentException($"{item.Name}：地点 {loc.Name} 没有库位 {code}");
            if (bin.Blocked) throw new ArgumentException($"{item.Name}：库位 {loc.Name} {bin.Code} 已冻结移动");
            if (x.Into) x.Line.NewBinCode = bin.Code; else x.Line.BinCode = bin.Code;
            // A reclassification inside one location moves between bins (BC: Movement).
            var partner = d.Kind.IsTransfer() ? newIles.FirstOrDefault(n => n.No == (x.Into ? e.No - 1 : e.No + 1)) : null;
            var move = partner != null && partner.LocationId == e.LocationId;
            added.Add(new WhseEntry
            {
                No = Whse.Entries.Count + added.Count + 1, Date = e.Date, DocId = d.Id, DocNo = d.No, ItemId = e.ItemId, LocationId = e.LocationId,
                BinCode = bin.Code, Qty = e.Qty, IleNo = e.No, LotNo = e.LotNo, SerialNo = e.SerialNo,
                EntryType = move ? "移动" : e.Qty > 0 ? "正调整" : "负调整", SourceDoc = source, SourceCode = e.SourceCode
            });
        }
        Whse.Entries.AddRange(added);
        foreach (var g in added.Where(w => w.Qty < 0).GroupBy(w => (w.ItemId, w.LocationId, w.BinCode, w.LotNo, w.SerialNo)))
        {
            var (itemId, locId, bin, lot, serial) = g.Key;
            var after = BinQty(itemId, locId, bin, true, lot, serial);
            if (after >= 0) continue;
            var item = M.ItemById(itemId)!;
            var taken = -added.Where(w => w.ItemId == itemId && w.LocationId == locId && w.BinCode == bin && w.LotNo == lot && w.SerialNo == serial).Sum(w => w.Qty);
            var track = lot != null ? $" 批号 {lot}" : serial != null ? $" 序列号 {serial}" : "";
            throw new ArgumentException($"{item.Name} 在 {M.LocName(locId)} 库位 {bin}{track} 只有 {after + taken:0.#####} {item.Unit}，不够出库 {taken:0.#####}（库位数量不能为负）");
        }
    }

    // ---------- 地点卡片：库位强制 / 默认库位 ----------

    /// 库位强制 on / off: only while the location holds no stock (BC refuses while there are open item ledger entries), so the bins
    /// always add up to the location's quantity.
    public void SetBinMandatory(Location loc, bool on)
    {
        if (loc.BinMandatory == on) return;
        if (on && loc.UseAsInTransit) throw new UiFieldException("binMandatory", $"{loc.Name} 是在途地点，不能用库位");
        var stock = Iles.Where(e => e.LocationId == loc.Id).GroupBy(e => e.ItemId).Select(g => (Item: g.Key, Qty: g.Sum(e => e.Qty))).Where(x => x.Qty != 0).ToList();
        if (stock.Count > 0)
            throw new UiFieldException("binMandatory", $"地点 {loc.Name} 还有库存（{string.Join("、", stock.Take(3).Select(s => $"{M.ItemById(s.Item)?.Name} {s.Qty:0.#####}"))}{(stock.Count > 3 ? " …" : "")}），" +
                "不能改「库位强制」（BC：有未结的商品分类账分录时不能改）。先把库存调走。");
        M.Log("仓库", loc.Name, "库位强制", loc.BinMandatory ? "是" : "否", on ? "是" : "否");
        loc.BinMandatory = on;
    }

    public void SetLocationDefaultBin(Location loc, string? code)
    {
        var c = string.IsNullOrEmpty(code) ? null : CheckBinCode(loc.Id, code, "defaultBinCode");
        M.Log("仓库", loc.Name, "默认库位", loc.DefaultBin, c);
        loc.DefaultBin = c;
    }

    // ---------- 库位 ----------

    public Bin AddBin(Location loc, string code, string? description)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new UiFieldException("code", "库位代码不能为空");
        if (loc.UseAsInTransit) throw new UiFieldException("locationCode", $"{loc.Name} 是在途地点，不能有库位");
        if (BinOf(loc.Id, code) != null) throw new UiFieldException("code", $"地点 {loc.Name} 已有库位 {code}");
        var b = new Bin { LocationId = loc.Id, Code = code.Trim(), Description = description ?? "" };
        Whse.Bins.Add(b);
        M.Log("库位", $"{loc.Name} {b.Code}", "代码", null, b.Code, "新增");
        return b;
    }

    public void SetBinBlocked(Bin b, bool blocked)
    {
        M.Log("库位", $"{M.LocName(b.LocationId)} {b.Code}", "冻结移动", b.Blocked ? "是" : "否", blocked ? "是" : "否");
        b.Blocked = blocked;
    }

    /// Not while it holds stock or is the location's default bin (BC: you cannot delete a bin with content).
    public void DeleteBin(Bin b)
    {
        var loc = LocById(b.LocationId)!;
        var held = Whse.Entries.Where(w => w.LocationId == b.LocationId && w.BinCode == b.Code).GroupBy(w => w.ItemId).Where(g => g.Sum(w => w.Qty) != 0).ToList();
        if (held.Count > 0) throw new ArgumentException($"库位 {loc.Name} {b.Code} 里还有 {M.ItemById(held[0].Key)?.Name} {held[0].Sum(w => w.Qty):0.#####}，不能删除");
        if (loc.DefaultBin == b.Code) throw new ArgumentException($"库位 {b.Code} 是地点 {loc.Name} 的默认库位：先在地点上改掉");
        Whse.BinContents.RemoveAll(c => c.LocationId == b.LocationId && c.BinCode == b.Code);
        Whse.Bins.Remove(b);
        M.Log("库位", $"{loc.Name} {b.Code}", "代码", b.Code, null, "删除");
    }

    // ---------- 库位内容 ----------

    public BinContent BinContentRow(int locationId, string bin, int itemId, bool create)
    {
        var c = Whse.BinContents.FirstOrDefault(x => x.LocationId == locationId && x.BinCode.Equals(bin, StringComparison.OrdinalIgnoreCase) && x.ItemId == itemId);
        if (c != null || !create) return c ?? throw new ArgumentException("没有这条库位内容");
        Whse.BinContents.Add(c = new BinContent { LocationId = locationId, BinCode = bin, ItemId = itemId });
        return c;
    }

    /// 默认: one default bin content per item × location (setting one clears the others).
    public void SetBinContentDefault(BinContent c, bool on)
    {
        if (on) foreach (var o in Whse.BinContents.Where(o => o != c && o.LocationId == c.LocationId && o.ItemId == c.ItemId && o.Default)) o.Default = false;
        c.Default = on;
        M.Log("库位内容", $"{M.LocName(c.LocationId)} {c.BinCode} {M.ItemById(c.ItemId)?.Name}", "默认", null, on ? "是" : "否");
    }

    public void DeleteBinContent(BinContent c)
    {
        var q = BinQty(c.ItemId, c.LocationId, c.BinCode);
        if (q != 0) throw new ArgumentException($"库位 {c.BinCode} 里还有 {M.ItemById(c.ItemId)?.Name} {q:0.#####}，不能删除库位内容（BC：数量不为 0）");
        Whse.BinContents.Remove(c);
    }
}
