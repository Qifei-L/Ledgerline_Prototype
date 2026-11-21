using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第三期 A: 重估日记账 (Revaluation Journal), BC style.
// 计算存货价值 (Calculate Inventory Value) fills the batch with what is in stock on a date and what it is worth by the cost replay:
// per item (average and standard cost items always), per item × location, or per open inbound item ledger entry (先进先出 /
// 个别计价 only, as BC). The user types 单位成本（已重估）or 存货价值（已重估）. Posting appends, per open inbound entry the line
// covers, a 重估 (Revaluation) value entry that brings what is left of it to the revalued unit cost, and G/L Dr / Cr the entry's
// inventory account against 存货调整科目 (general posting setup, blank business group × the item's product group). A standard cost
// item's 标准成本 becomes the revalued unit cost. The replay (GlBook.Replay) puts the revaluation in at its date, so outbounds after
// it take the revalued cost through Adjust Cost and outbounds before it keep theirs. Preview runs the same posting (GlBook.DryRun).

/// BC: Item Journal Batch of a Revaluation template, with its lines.
public class RevalBatch
{
    public string Name { get; set; } = "";
    public int LastLineNo { get; set; }
    public List<RevalLine> Lines { get; set; } = new();
}

/// BC: Item Journal Line with Value Entry Type = Revaluation (the fields the revaluation journal shows).
public class RevalLine
{
    public int LineNo { get; set; }
    public DateTime PostingDate { get; set; }
    public string DocNo { get; set; } = "";
    public int ItemId { get; set; }
    public string Description { get; set; } = "";
    /// 地点代码: 0 = all locations (per item).
    public int LocationId { get; set; }
    /// 应用到分录 (Applies-to Entry): one open inbound entry (calculated per item ledger entry); 0 = all the line covers.
    public int AppliesToEntry { get; set; }
    /// 数量: what is in stock (not changed by posting).
    public decimal Quantity { get; set; }
    public decimal UnitCostCalc { get; set; }
    public decimal InvValueCalc { get; set; }
    public decimal UnitCostRevalued { get; set; }
    public decimal InvValueRevalued { get; set; }
    public string? ReasonCode { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// 金额: the revaluation (存货价值（已重估）− 存货价值（计算）).
    [System.Text.Json.Serialization.JsonIgnore] public decimal Amount => InvValueRevalued - InvValueCalc;
}

/// What is left of an inbound item ledger entry on a date and what it is worth (on one inventory account).
public record OpenCost(Ile Ile, int Acc, decimal Qty, decimal Value);

/// The open pools (average / standard), lots / serials (specific) or layers (FIFO) at the end of a replay.
public sealed class CostState
{
    public Dictionary<int, (decimal Qty, decimal Value)> Pools { get; } = new();
    public Dictionary<string, (decimal Qty, decimal Value, int Acc)> Buckets { get; } = new();
    public List<(int Ile, int Acc, decimal Qty, decimal Value)> Layers { get; } = new();
}

/// An item's revaluation value entries in (date, entries before it, entry no.) order, handed to the replay as it walks the item's entries.
sealed class RevalQueue(List<ValueEntry>? list, DateTime? asOf)
{
    readonly List<ValueEntry> _l = list?.Where(v => asOf == null || v.Date <= asOf).ToList() ?? [];
    int _k;

    /// The revaluations due before the entry (all that are left when null).
    public List<ValueEntry> Before(Ile? e)
    {
        if (_k >= _l.Count) return [];
        var due = new List<ValueEntry>();
        while (_k < _l.Count && (e == null || _l[_k].Date < e.Date || (_l[_k].Date == e.Date && _l[_k].RevalAfterIle < e.No))) due.Add(_l[_k++]);
        return due;
    }
}

public partial class GlBook
{
    public List<RevalBatch> RevalBatches { get; } = new();
    public const string DefaultRevalBatch = "默认";
    public const string RevalOrigin = "重估日记账";

    // Revaluation value entries per item, kept up to date as value entries are appended (as DirectCosts).
    Dictionary<int, List<ValueEntry>> _revals = new();
    int _revalCount, _revalVersion = -1;
    Dictionary<int, List<ValueEntry>> Revaluations()
    {
        if (_revalVersion != _version || _revalCount > Values.Count) { _revals = new(); _revalCount = 0; _revalVersion = _version; }
        for (; _revalCount < Values.Count; _revalCount++)
        {
            var v = Values[_revalCount];
            if (v.EntryType != ValueEntryType.Revaluation) continue;
            if (!_revals.TryGetValue(v.ItemId, out var l)) _revals[v.ItemId] = l = new();
            var i = l.Count;
            while (i > 0 && (l[i - 1].Date > v.Date || (l[i - 1].Date == v.Date && l[i - 1].RevalAfterIle > v.RevalAfterIle))) i--;
            l.Insert(i, v);
        }
        return _revals;
    }

    // ---------- what is in stock and what it is worth ----------

    /// Open inbound entries of an item on a date, each with the value the cost replay gives it then. FIFO: the open layers; average /
    /// standard: the pool of each inventory account spread over its open entries by remaining quantity; specific: per lot / serial.
    public List<OpenCost> OpenCosts(Item item, DateTime asOf)
    {
        var states = new Dictionary<int, CostState>();
        Replay([item.Id], null, asOf, states);
        var st = states.GetValueOrDefault(item.Id) ?? new CostState();
        if (item.Costing == CostingMethod.Fifo)
            return st.Layers.GroupBy(l => (l.Ile, l.Acc))
                .Select(g => new OpenCost(Iles[g.Key.Ile - 1], g.Key.Acc, g.Sum(x => x.Qty), g.Sum(x => x.Value)))
                .OrderBy(o => o.Ile.Date).ThenBy(o => o.Ile.No).ToList();
        var rem = RemainingQtys(item.Id, asOf);
        var open = ItemIles(item.Id).Where(e => e.Date <= asOf && e.Qty > 0 && rem.GetValueOrDefault(e.No) > 0).ToList();
        var specific = item.Costing == CostingMethod.Specific;
        var list = new List<OpenCost>();
        foreach (var grp in open.GroupBy(e => specific ? e.SerialNo ?? e.LotNo ?? "" : e.InvAccountId.ToString()))
        {
            decimal pq, pv; int acc = 0;
            if (specific) { var b = st.Buckets.GetValueOrDefault(grp.Key); (pq, pv, acc) = (b.Qty, b.Value, b.Acc); }
            else (pq, pv) = st.Pools.GetValueOrDefault(int.Parse(grp.Key));
            if (pq <= 0) continue;
            var es = grp.ToList();
            var q = es.Sum(e => rem[e.No]);
            var left = pv;
            for (var i = 0; i < es.Count; i++)
            {
                var v = i == es.Count - 1 ? left : Money.Round(pv * rem[es[i].No] / q);
                left -= v;
                list.Add(new OpenCost(es[i], specific ? acc : es[i].InvAccountId, rem[es[i].No], v));
            }
        }
        return list.OrderBy(o => o.Ile.Date).ThenBy(o => o.Ile.No).ToList();
    }

    /// Per item ledger entry (and per location) only for FIFO / specific items (BC: average cost items are revalued per item;
    /// a standard cost item has one standard cost).
    static bool PerEntryOk(Item i) => i.Costing is CostingMethod.Fifo or CostingMethod.Specific;

    List<OpenCost> OpenOf(RevalLine l, Item item) => OpenCosts(item, l.PostingDate)
        .Where(o => (l.AppliesToEntry == 0 || o.Ile.No == l.AppliesToEntry) && (l.LocationId == 0 || o.Ile.LocationId == l.LocationId)).ToList();

    static decimal Unit(decimal value, decimal qty) => qty == 0 ? 0 : Math.Round(value / qty, 5, MidpointRounding.AwayFromZero);

    /// 数量, 单位成本（计算）, 存货价值（计算）from the stock on the line's date; the revalued fields start equal to them.
    void FillCalculated(RevalLine l)
    {
        var item = M.ItemById(l.ItemId);
        if (item == null) { (l.Quantity, l.UnitCostCalc, l.InvValueCalc, l.UnitCostRevalued, l.InvValueRevalued) = (0, 0, 0, 0, 0); return; }
        var open = OpenOf(l, item);
        l.Quantity = open.Sum(o => o.Qty);
        l.InvValueCalc = open.Sum(o => o.Value);
        l.UnitCostCalc = Unit(l.InvValueCalc, l.Quantity);
        l.UnitCostRevalued = l.UnitCostCalc;
        l.InvValueRevalued = l.InvValueCalc;
    }

    // ---------- batches and lines ----------

    public RevalBatch? FindRevalBatch(string? name) => RevalBatches.FirstOrDefault(b => b.Name == (string.IsNullOrEmpty(name) ? DefaultRevalBatch : name));

    public RevalBatch RevalBatchOf(string? name, bool create = false)
    {
        var b = FindRevalBatch(name);
        if (b != null) return b;
        if (!create) throw new UiFieldException("batch", $"重估日记账没有批：{name}");
        RevalBatches.Add(b = new RevalBatch { Name = string.IsNullOrEmpty(name) ? DefaultRevalBatch : name });
        return b;
    }

    bool RevalNoUsed(string no) => Doc(no) != null || Entries.Any(e => e.DocNo == no) || Values.Any(v => v.DocNo == no);

    /// The next REV-nnn that no posting and no batch line uses (not taken until posted).
    public string NextRevalDocNo()
    {
        for (var n = InvSeq.GetValueOrDefault("REV") + 1; ; n++)
        {
            var no = $"REV-{n:000}";
            if (!RevalNoUsed(no) && RevalBatches.All(b => b.Lines.All(l => l.DocNo != no))) return no;
        }
    }

    RevalLine RevalLineOf(RevalBatch b, int lineNo) => b.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new ArgumentException($"重估日记账批 {b.Name} 没有行 {lineNo}（可能已被删除，请刷新）");

    /// A new line (BC: posting date and document no. from the line before, else the work date and the next number).
    public RevalLine InsertRevalLine(RevalBatch b, JsonObject? values, int? before = null)
    {
        var at = before is { } bn ? b.Lines.FindIndex(x => x.LineNo == bn) : -1;
        var prev = at > 0 ? b.Lines[at - 1] : at == 0 ? null : b.Lines.LastOrDefault();
        var l = new RevalLine { PostingDate = prev?.PostingDate ?? WorkDate, DocNo = prev?.DocNo ?? NextRevalDocNo() };
        SetRevalFields(l, values);
        l.LineNo = b.LastLineNo += 10000;
        if (at >= 0) b.Lines.Insert(at, l); else b.Lines.Add(l);
        return l;
    }

    /// Change fields of one line; all given fields are checked on a copy first, so a refused value changes nothing.
    public void UpdateRevalLine(RevalBatch b, int lineNo, JsonObject? values)
    {
        var i = b.Lines.FindIndex(x => x.LineNo == lineNo);
        if (i < 0) throw new ArgumentException($"重估日记账批 {b.Name} 没有行 {lineNo}（可能已被删除，请刷新）");
        var copy = JsonSerializer.Deserialize<RevalLine>(JsonSerializer.Serialize(b.Lines[i]))!;
        SetRevalFields(copy, values);
        b.Lines[i] = copy;
    }

    public void DeleteRevalLine(RevalBatch b, int lineNo) => b.Lines.Remove(RevalLineOf(b, lineNo));

    /// The page's field keys → the line. Changing the item, location, entry or date calculates the line again.
    void SetRevalFields(RevalLine l, JsonObject? v)
    {
        if (v == null) return;
        string? S(string k) => v.Str(k) is { Length: > 0 } s ? s : null;
        void Field(string k, Action<string?> set)
        {
            if (!v.Has(k)) return;
            try { set(S(k)); }
            catch (UiFieldException) { throw; }
            catch (ArgumentException e) { throw new UiFieldException(k, e.Message); }
        }
        var recalc = false;
        Field("postingDate", s => { l.PostingDate = v.Date("postingDate") ?? throw new ArgumentException("过账日期不能为空"); recalc = true; });
        Field("documentNo", s => l.DocNo = s ?? throw new ArgumentException("单据号不能为空"));
        Field("itemNo", s =>
        {
            if (s == null) { (l.ItemId, l.Description, l.LocationId, l.AppliesToEntry) = (0, "", 0, 0); recalc = true; return; }
            var item = GlOps.FindItem(M, s);
            if (item.Type != ItemType.Inventory) throw new ArgumentException($"{item.Name} 是{item.Type.Text()}商品，没有库存，不能重估");
            var oldName = M.ItemById(l.ItemId)?.Name;
            if (item.Id != l.ItemId) (l.LocationId, l.AppliesToEntry) = (0, 0);
            l.ItemId = item.Id;
            if (l.Description == "" || l.Description == oldName) l.Description = item.Name;
            recalc = true;
        });
        Field("description", s => l.Description = s ?? "");
        Field("locationCode", s =>
        {
            var item = M.ItemById(l.ItemId) ?? throw new ArgumentException("先填商品编号");
            if (s != null && !PerEntryOk(item)) throw new ArgumentException($"{item.Name} 是{item.Costing.Text()}商品：按商品重估（所有地点一起），不能按地点");
            l.LocationId = s == null ? 0 : LocationByCode(s, "locationCode").Id;
            recalc = true;
        });
        Field("appliesToEntry", s =>
        {
            var item = M.ItemById(l.ItemId) ?? throw new ArgumentException("先填商品编号");
            var n = v.Int("appliesToEntry") ?? 0;
            if (n != 0 && !PerEntryOk(item)) throw new ArgumentException($"{item.Name} 是{item.Costing.Text()}商品：BC 不能按商品分类账分录重估，只能按商品");
            if (n != 0 && (n < 1 || n > Iles.Count || Iles[n - 1].ItemId != l.ItemId || Iles[n - 1].Qty <= 0))
                throw new ArgumentException($"商品分类账分录 {n} 不是这个商品的入库分录");
            l.AppliesToEntry = n;
            if (n != 0) l.LocationId = Iles[n - 1].LocationId;
            recalc = true;
        });
        if (recalc) FillCalculated(l);
        Field("unitCostRevalued", s =>
        {
            var u = v.Dec("unitCostRevalued") ?? 0;
            if (u < 0) throw new ArgumentException("单位成本（已重估）不能为负");
            if (l.Quantity == 0) throw new ArgumentException("这一行没有库存数量，没有可重估的");
            l.UnitCostRevalued = u;
            l.InvValueRevalued = Money.Round(l.Quantity * u);
        });
        Field("inventoryValueRevalued", s =>
        {
            var a = v.Dec("inventoryValueRevalued") ?? 0;
            if (a < 0) throw new ArgumentException("存货价值（已重估）不能为负");
            if (l.Quantity == 0) throw new ArgumentException("这一行没有库存数量，没有可重估的");
            l.InvValueRevalued = Money.Round(a);
            l.UnitCostRevalued = Unit(l.InvValueRevalued, l.Quantity);
        });
        Field("amount", s =>
        {
            if (l.Quantity == 0) throw new ArgumentException("这一行没有库存数量，没有可重估的");
            l.InvValueRevalued = l.InvValueCalc + Money.Round(v.Dec("amount") ?? 0);
            if (l.InvValueRevalued < 0) throw new ArgumentException("重估后的存货价值不能为负");
            l.UnitCostRevalued = Unit(l.InvValueRevalued, l.Quantity);
        });
        Field("reasonCode", s =>
        {
            if (s != null && M.ReasonCodes.All(x => x.Code != s)) throw new ArgumentException($"找不到原因代码：{s}");
            l.ReasonCode = s;
        });
        Field("shortcutDimension1Code", s => l.Dept = s);
        Field("shortcutDimension2Code", s => l.Project = s);
    }

    // ---------- 计算存货价值 (Calculate Inventory Value) ----------

    /// Fill a batch with one line per item (average / standard: always), per item × location (byLocation) or per open inbound entry
    /// (perEntry), for FIFO / specific items. Items and locations by filter; lines already in the batch for the same item / location /
    /// entry are left alone. Unit cost (revalued) starts equal to the calculated one.
    public string CalculateInventoryValue(RevalBatch b, DateTime date, string? docNo, string? itemFilter, string? locationFilter, bool perEntry, bool byLocation)
    {
        if (!InRange(date)) throw new UiFieldException("postingDate", $"{date:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        var items = itemFilter == null ? M.Items.Where(i => i.Type == ItemType.Inventory).ToList() : [GlOps.FindItem(M, itemFilter)];
        int? locId = locationFilter == null ? null : LocationByCode(locationFilter, "location").Id;
        docNo ??= b.Lines.FirstOrDefault()?.DocNo ?? NextRevalDocNo();
        var added = 0;
        var whole = new List<string>();
        foreach (var item in items.OrderBy(i => i.No, StringComparer.Ordinal))
        {
            if (item.Type != ItemType.Inventory) throw new UiFieldException("item", $"{item.Name} 不是库存商品");
            var open = OpenCosts(item, date);
            if (!PerEntryOk(item) && (perEntry || byLocation || locId != null)) whole.Add(item.Name);
            if (PerEntryOk(item) && locId != null) open = open.Where(o => o.Ile.LocationId == locId).ToList();
            if (open.Sum(o => o.Qty) <= 0) continue;
            List<(int Loc, int Entry, List<OpenCost> Part)> groups = !PerEntryOk(item) ? [(0, 0, open)]
                : perEntry ? open.Select(o => (o.Ile.LocationId, o.Ile.No, new List<OpenCost> { o })).ToList()
                : byLocation ? open.GroupBy(o => o.Ile.LocationId).Select(g => (g.Key, 0, g.ToList())).ToList()
                : [(locId ?? 0, 0, open)];
            foreach (var (loc, entry, part) in groups)
            {
                if (b.Lines.Any(l => l.ItemId == item.Id && l.LocationId == loc && l.AppliesToEntry == entry)) continue;
                var qty = part.Sum(o => o.Qty);
                var value = part.Sum(o => o.Value);
                b.Lines.Add(new RevalLine
                {
                    LineNo = b.LastLineNo += 10000, PostingDate = date, DocNo = docNo, ItemId = item.Id, Description = item.Name,
                    LocationId = loc, AppliesToEntry = entry, Quantity = qty, InvValueCalc = value, UnitCostCalc = Unit(value, qty),
                    InvValueRevalued = value, UnitCostRevalued = Unit(value, qty)
                });
                added++;
            }
        }
        var note = whole.Count == 0 ? "" : $"（{string.Join("、", whole.Distinct().Take(5))}{(whole.Count > 5 ? " 等" : "")} 是平均 / 标准成本商品，按商品计算，不分地点和分录）";
        return added == 0 ? "没有新的行（筛选范围内没有库存，或这些商品已经在批里）" + note
            : $"已计算存货价值：{added} 行（截至 {date:yyyy-MM-dd}，单据号 {docNo}）{note}。请填「单位成本（已重估）」或「存货价值（已重估）」，差额过账成重估价值分录。";
    }

    // ---------- 过账 (Post) ----------

    /// Post a batch: one G/L register per document no. and posting date; lines with nothing to revalue only leave the batch.
    public string PostRevaluation(RevalBatch b)
    {
        if (b.Lines.Count == 0) throw new ArgumentException($"重估日记账批 {b.Name} 没有行");
        foreach (var l in b.Lines)
        {
            var where = $"行 {l.LineNo}（单据 {l.DocNo}）";
            var item = M.ItemById(l.ItemId) ?? throw new ArgumentException($"{where}没有商品编号：填上或删掉这一行");
            if (l.DocNo == "") throw new ArgumentException($"{where}没有单据号");
            if (!InRange(l.PostingDate)) throw new ArgumentException($"{where}过账日期 {l.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
            if (IsStandard(item))
            {
                if (b.Lines.Count(x => x.ItemId == l.ItemId) > 1) throw new ArgumentException($"{where}{item.Name} 是标准成本商品，一个批里只能有一行（新的标准成本只有一个）");
                if (l.LocationId != 0 || l.AppliesToEntry != 0) throw new ArgumentException($"{where}{item.Name} 是标准成本商品，只能按商品重估");
            }
        }
        var docs = new List<string>();
        var skipped = 0;
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.PostingDate)).ToList())
        {
            var lines = g.ToList();
            if (RevalNoUsed(g.Key.DocNo)) throw new UiFieldException("documentNo", $"单据号 {g.Key.DocNo} 已经过账过（原型要求单据号不重复），请换一个");
            var reg = Open($"重估 {g.Key.DocNo}", "REVALJNL");
            var d = new GlDoc { Id = 0, No = g.Key.DocNo, Date = g.Key.PostingDate, Origin = RevalOrigin };
            var any = false;
            foreach (var l in lines) any |= PostRevalLine(d, l);
            if (any) { Close(); docs.Add(d.No); }
            else { skipped += lines.Count; _reg = null; _lastTxn--; }
            if (d.No.StartsWith("REV-") && int.TryParse(d.No[4..], out var n) && n > InvSeq.GetValueOrDefault("REV")) InvSeq["REV"] = n;
        }
        var count = b.Lines.Count;
        b.Lines.Clear();
        var what = docs.Count == 0 ? "没有要过账的重估差额" : $"已过账重估 {string.Join("、", docs)}";
        return $"重估日记账 {b.Name}：{what}（{count} 行{(skipped > 0 ? $"，其中 {skipped} 行没有差额" : "")}）。批已清空。以后出库按重估后的成本；已经出库的成本不变（运行「调整成本」把重估日期以后的出库调到新成本）。";
    }

    /// One line: recalculate what is in stock on its date (must still be the line's quantity), then a 重估 value entry per open entry so
    /// that each is worth its remaining quantity × the revalued unit cost (the last takes what rounding left). Returns whether it posted.
    bool PostRevalLine(GlDoc d, RevalLine l)
    {
        var where = $"行 {l.LineNo}（单据 {l.DocNo}）";
        var item = M.ItemById(l.ItemId)!;
        var open = OpenOf(l, item);
        var qty = open.Sum(o => o.Qty);
        if (qty != l.Quantity)
            throw new ArgumentException($"{where}{item.Name} 在 {l.PostingDate:yyyy-MM-dd} 的库存数量已变（计算时 {l.Quantity:0.#####}，现在 {qty:0.#####}）：请删掉这一行，重新计算存货价值");
        if (qty <= 0) throw new ArgumentException($"{where}{item.Name} 在 {l.PostingDate:yyyy-MM-dd} 没有库存，没有可重估的");
        var invoiced = InvoicedQtys();
        if (open.FirstOrDefault(o => (o.Ile.FromReceipt || o.Ile.FromShipment) && invoiced.GetValueOrDefault(o.Ile.No) != o.Ile.Qty) is { } pend)
            throw new ArgumentException($"{where}{item.Name} 的收货 {pend.Ile.DocNo}（分录 {pend.Ile.No}）还没全部开票：原型只重估已开票的库存，先开票再重估");
        var adj = M.InvAdj(item);
        var line = new GlLine { ReasonCode = l.ReasonCode, Dept = l.Dept, Project = l.Project, Memo = l.Description };
        var posted = false;
        var left = l.InvValueRevalued;
        for (var i = 0; i < open.Count; i++)
        {
            var o = open[i];
            var target = i == open.Count - 1 ? left : Money.Round(l.InvValueRevalued * o.Qty / qty);
            left -= target;
            var amount = target - o.Value;
            if (amount == 0) continue;
            var ve = AddValue(d, o.Ile, d.Date, o.Acc, adj.Id, amount, false);
            ve.EntryType = ValueEntryType.Revaluation;
            ve.ValuationDate = d.Date;
            ve.RevalAfterIle = Iles.Count;
            var memo = $"{item.Name} 重估（{o.Ile.DocNo} 分录 {o.Ile.No}，剩余 {o.Qty:0.#####}）";
            Gl(d, d.Date, new Cell(o.Acc, InvSource(item, o.Ile, o.Acc)), amount, memo, o.Ile.LocationId, item.Id, line);
            Gl(d, d.Date, adj, -amount, memo, o.Ile.LocationId, item.Id, line);
            posted = true;
        }
        if (IsStandard(item) && item.StandardCost != l.UnitCostRevalued)
        {
            // BC: posting the revaluation of a standard cost item sets its standard cost (and unit cost) to the revalued unit cost.
            Touch(item);
            var n = M.ChangeLog.Count;
            M.Log("商品", item.Name, "标准成本", item.StandardCost.ToString("0.#####"), l.UnitCostRevalued.ToString("0.#####"));
            OnUndo(() => { if (M.ChangeLog.Count > n) M.ChangeLog.RemoveRange(n, M.ChangeLog.Count - n); });
            item.StandardCost = l.UnitCostRevalued;
            posted = true;
        }
        return posted;
    }
}
