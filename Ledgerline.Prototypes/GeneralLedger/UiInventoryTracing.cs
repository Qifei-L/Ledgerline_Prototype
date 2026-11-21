using System.Runtime.CompilerServices;

namespace Ledgerline.Prototypes.GeneralLedger;

// Inventory pages that existed only in the old web UI, on the desktop:
//   data tracking-nos?item=&type=serial|lot&inStock=            序列号 / 批号信息 (Serial / Lot No. Information List): one row per item × serial / lot
//   data item-tracing?trackingNo=&serialNo=&lotNo=&item=          商品追踪 (Item Tracing): every item ledger entry of a serial / lot, in and out, and
//                                                                 who it came from / went to (vendor, customer, location)
//   data inventory-valuation-cost-spec?asOf=&item=                库存估价 - 成本明细 (Inventory Valuation - Cost Spec., BC 5801): cost by cost type
//   data ile-cost-composition?entryNo=                            成本构成: one item ledger entry's value entries in date order with the cost after
//                                                                 each (变动后), then its cost by component (goods, each item charge, adjustments)
// Registers itself when the assembly loads.
public static partial class UiData
{
    [ModuleInitializer]
    internal static void InitInventoryTracing()
    {
        Sources["tracking-nos"] = TrackingNos;
        Sources["item-tracing"] = ItemTracing;
        Sources["inventory-valuation-cost-spec"] = ValuationCostSpec;
        Sources["ile-cost-composition"] = IleCostComposition;
    }

    static string TrackText(Ile e) => e.SerialNo != null ? "序列号" : "批号";

    /// The party at the other end of an entry's document: the vendor it came from, the customer it went to, or the other location.
    static (string? Type, string? No, string? Name) Counterparty(GlBook gl, GlDoc? d)
    {
        var (type, no) = SourceOf(gl, d);
        if (type != null) return (type, no, gl.M.ContactById(d!.BuyFrom)?.Name);
        if (d != null && d.ContactId != 0 && gl.M.ContactById(d.ContactId) is { } c) return (c.IsCustomer ? "客户" : "供应商", c.IsCustomer ? c.Cust.No : c.Vend.No, c.Name);
        return (null, null, null);
    }

    // ---------- 序列号 / 批号信息 ----------

    static object TrackingNos(GlBook gl, IQueryCollection q)
    {
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        var type = Str(q, "type");
        var inStock = Bool(q, "inStock") == true;
        var docs = DocsById(gl);
        var cost = gl.Values.GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var rows = gl.Iles.Where(e => (e.SerialNo != null || e.LotNo != null) && (item == null || e.ItemId == item.Id)
                && (type == null || (type == "serial") == (e.SerialNo != null)))
            .GroupBy(e => (e.ItemId, e.SerialNo, e.LotNo))
            .Select(g =>
            {
                var list = g.OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
                var it = gl.M.ItemById(g.Key.ItemId);
                var first = list.FirstOrDefault(e => e.Qty > 0) ?? list[0];
                var last = list[^1];
                var (fType, fNo, fName) = Counterparty(gl, docs.GetValueOrDefault(first.DocId));
                var (lType, lNo, lName) = Counterparty(gl, docs.GetValueOrDefault(last.DocId));
                var qty = list.Sum(e => e.Qty);
                var where = list.GroupBy(e => e.LocationId).Where(x => x.Sum(e => e.Qty) != 0).Select(x => gl.M.LocName(x.Key)).ToList();
                return R(("itemNo", it?.No), ("description", it?.Name), ("trackingType", TrackText(first)), ("serialNo", g.Key.SerialNo), ("lotNo", g.Key.LotNo),
                    ("trackingNo", g.Key.SerialNo ?? g.Key.LotNo), ("inventory", qty), ("unit", it?.Unit), ("expirationDate", D(list.Max(e => e.Expiry))),
                    ("location", qty == 0 ? null : string.Join("、", where.Select(w => w == "" ? "（空）" : w))),
                    ("firstDate", D(first.Date)), ("firstDocumentNo", first.DocNo), ("fromType", fType), ("fromNo", fNo), ("fromName", fName),
                    ("lastDate", D(last.Date)), ("lastDocumentNo", last.DocNo), ("lastEntryType", IleType(docs.GetValueOrDefault(last.DocId), last.Qty)),
                    ("toType", last.Qty < 0 ? lType : null), ("toNo", last.Qty < 0 ? lNo : null), ("toName", last.Qty < 0 ? lName : null),
                    ("entries", list.Count), ("costAmount", list.Where(e => e.Qty > 0).Sum(e => cost.GetValueOrDefault(e.No))),
                    ("status", qty > 0 ? "在库" : qty == 0 ? "已出库" : "负库存"));
            })
            .Where(r => !inStock || (decimal)r["inventory"]! > 0)
            .OrderBy(r => (string?)r["itemNo"], StringComparer.Ordinal).ThenBy(r => (string?)r["trackingNo"], StringComparer.Ordinal);
        return List(rows, q, ["itemNo", "description", "serialNo", "lotNo", "fromName", "toName", "firstDocumentNo", "lastDocumentNo"], "inventory", "costAmount");
    }

    // ---------- 商品追踪 ----------

    /// Every item ledger entry carrying the serial / lot (trackingNo matches either, ignoring case; serialNo / lotNo exact), oldest first,
    /// with the quantity on hand after each and the party it came from or went to. No number = nothing (the page asks for one).
    static object ItemTracing(GlBook gl, IQueryCollection q)
    {
        string? any = Str(q, "trackingNo"), serial = Str(q, "serialNo"), lot = Str(q, "lotNo");
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        if (any == null && serial == null && lot == null)
        {
            var empty = List(new List<Row>(), q, []);
            empty["record"] = R(("caption", "输入序列号或批号"));
            return empty;
        }
        var docs = DocsById(gl);
        var cost = gl.Values.GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => (Exp: g.Sum(v => v.ExpectedAmount), Act: g.Sum(v => v.ActualAmount)));
        bool Match(string? v, string? exact) => exact == null || string.Equals(v, exact, StringComparison.OrdinalIgnoreCase);
        var hits = gl.Iles.Where(e => (e.SerialNo != null || e.LotNo != null) && (item == null || e.ItemId == item.Id)
                && Match(e.SerialNo, serial) && Match(e.LotNo, lot)
                && (any == null || (e.SerialNo ?? "").Contains(any, StringComparison.OrdinalIgnoreCase) || (e.LotNo ?? "").Contains(any, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
        var remaining = hits.Select(e => e.ItemId).Distinct().SelectMany(id => gl.RemainingQtys(id)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var onHand = new Dictionary<(int, string?, string?), decimal>();
        var rows = hits.Select(e =>
        {
            var d = docs.GetValueOrDefault(e.DocId);
            var it = gl.M.ItemById(e.ItemId);
            var k = (e.ItemId, e.SerialNo, e.LotNo);
            onHand[k] = onHand.GetValueOrDefault(k) + e.Qty;
            var (cType, cNo, cName) = Counterparty(gl, d);
            var c = cost.GetValueOrDefault(e.No);
            var loc = gl.M.LocName(e.LocationId);
            return R(("entryNo", e.No), ("postingDate", D(e.Date)), ("direction", e.Qty > 0 ? "入库" : "出库"), ("entryType", IleType(d, e.Qty)),
                ("documentType", gl.DocTypeText(d)), ("documentNo", e.DocNo), ("docPage", DocPage(d)), ("itemNo", it?.No), ("description", it?.Name),
                ("serialNo", e.SerialNo), ("lotNo", e.LotNo), ("expirationDate", D(e.Expiry)), ("location", loc == "" ? null : loc),
                ("quantity", e.Qty), ("remainingQuantity", remaining.GetValueOrDefault(e.No)), ("inventoryAfter", onHand[k]),
                ("sourceType", cType), ("sourceNo", cNo), ("sourceName", cName),
                ("cameFromOrWentTo", cName == null ? (e.Qty > 0 ? $"入库到 {(loc == "" ? "（空）" : loc)}" : $"从 {(loc == "" ? "（空）" : loc)} 出库")
                    : e.Qty > 0 ? $"来自{cType} {cName}" : $"去往{cType} {cName}"),
                ("costAmountExpected", c.Exp), ("costAmountActual", c.Act), ("costAmount", c.Exp + c.Act), ("open", remaining.GetValueOrDefault(e.No) != 0 ? "是" : "否"));
        }).ToList();
        var res = List(rows, q, ["documentNo", "serialNo", "lotNo", "sourceName", "itemNo"], "quantity");
        var nos = hits.Select(e => e.SerialNo ?? e.LotNo).Distinct().ToList();
        res["record"] = R(("caption", hits.Count == 0 ? $"没有序列号 / 批号是「{any ?? serial ?? lot}」的商品分类账分录"
            : $"{string.Join("、", nos.Take(5))}{(nos.Count > 5 ? $" 等 {nos.Count} 个" : "")}：{hits.Count} 条分录，在库 {onHand.Values.Sum():0.#####}"));
        return res;
    }

    // ---------- 库存估价 - 成本明细 ----------

    /// Per item at a date, BC Inventory Valuation - Cost Spec.: quantity and the cost of the stock by value entry type (直接成本 / 间接成本 /
    /// 重估 / 舍入 / 差异; item charges are direct cost, as in BC), expected cost apart, total (= 库存估价) and unit cost. Not BC: 其中：商品附加费
    /// = the item charges on the inbound entries still in stock at the date, in proportion to their remaining quantity (exact for FIFO /
    /// specific cost, an approximation for average cost, which pools the charges).
    static object ValuationCostSpec(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var only = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        var qty = gl.Iles.Where(e => e.Date <= asOf && (only == null || e.ItemId == only.Id)).GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.Sum(e => e.Qty));
        var by = new Dictionary<int, decimal[]>();
        var charges = new Dictionary<int, decimal>();
        foreach (var v in gl.Values.Where(v => v.Date <= asOf && (only == null || v.ItemId == only.Id)))
        {
            if (!by.TryGetValue(v.ItemId, out var a)) by[v.ItemId] = a = new decimal[6];
            a[5] += v.ExpectedAmount;
            var act = v.ActualAmount;
            switch (v.EntryType)
            {
                case ValueEntryType.IndirectCost: a[1] += act; break;
                case ValueEntryType.Revaluation: a[2] += act; break;
                case ValueEntryType.Rounding: a[3] += act; break;
                case ValueEntryType.Variance: a[4] += act; break;
                default: a[0] += act; break;
            }
            if (v.ChargeNo != null) charges[v.IleNo] = charges.GetValueOrDefault(v.IleNo) + v.Amount;
        }
        var rows = gl.M.Items.Where(i => qty.ContainsKey(i.Id) || by.ContainsKey(i.Id)).OrderBy(i => i.No, StringComparer.Ordinal).Select(i =>
        {
            var a = by.GetValueOrDefault(i.Id) ?? new decimal[6];
            var n = qty.GetValueOrDefault(i.Id);
            var total = a.Sum();
            var rem = charges.Count == 0 ? new Dictionary<int, decimal>() : gl.RemainingQtys(i.Id, asOf);
            var inStock = Money.Round(gl.ItemIles(i.Id).Where(e => e.Date <= asOf && e.Qty > 0 && charges.ContainsKey(e.No))
                .Sum(e => charges[e.No] * rem.GetValueOrDefault(e.No) / e.Qty));
            return R(("no", i.No), ("description", i.Name), ("unit", i.Unit), ("costingMethod", i.Costing.Text()), ("quantity", n),
                ("directCost", a[0]), ("itemChargesInStock", inStock), ("indirectCost", a[1]), ("revaluation", a[2]), ("rounding", a[3]),
                ("variance", a[4]), ("expectedCost", a[5]), ("total", total), ("unitCost", n == 0 ? null : Money.Round(total / n)), ("asOf", D(asOf)));
        }).Where(r => (decimal)r["quantity"]! != 0 || (decimal)r["total"]! != 0);
        return List(rows, q, ["no", "description"], "directCost", "itemChargesInStock", "indirectCost", "revaluation", "rounding", "variance", "expectedCost", "total");
    }

    // ---------- 成本构成 ----------

    static string Component(GlBook gl, ValueEntry v)
    {
        if (v.ChargeNo != null)
            return $"附加费 {v.ChargeNo}{(gl.M.ItemCharges.FirstOrDefault(c => c.No == v.ChargeNo) is { } c ? " " + c.Description : "")}";
        if (v.EntryType != ValueEntryType.DirectCost) return v.EntryType.Text();
        if (v.IsAdjustment) return "成本调整";
        if (v.ExpectedAmount != 0 && v.ActualAmount == 0) return "预期成本";
        if (v.ExpectedAmount != 0) return "开票（预期转实际）";
        return gl.Iles[v.IleNo - 1].Qty >= 0 ? "直接成本" : "出库成本";
    }

    /// One item ledger entry's value entries, oldest first (posting date, then entry no.), each with the cost after it (变动后) and the
    /// unit cost after it; then one summary row per cost component. The value entries themselves are not changed or re-sorted elsewhere.
    static object IleCostComposition(GlBook gl, IQueryCollection q)
    {
        if (!int.TryParse(Str(q, "entryNo"), out var no))
        {
            var empty = List(new List<Row>(), q, []);
            empty["record"] = R(("caption", "输入商品分类账分录编号，或在商品分类账分录上点「成本构成」"));
            return empty;
        }
        if (no < 1 || no > gl.Iles.Count) throw new ArgumentException($"没有商品分类账分录 {no}");
        var e = gl.Iles[no - 1];
        var it = gl.M.ItemById(e.ItemId);
        var docs = DocsById(gl);
        var docsByNo = gl.Docs.GroupBy(d => d.No).ToDictionary(g => g.Key, g => g.First());
        var values = gl.Values.Where(v => v.IleNo == no).OrderBy(v => v.Date).ThenBy(v => v.No).ToList();
        decimal after = 0;
        var rows = new List<Row>();
        foreach (var v in values)
        {
            after += v.Amount;
            var d = docsByNo.GetValueOrDefault(v.DocNo) ?? docs.GetValueOrDefault(e.DocId);
            rows.Add(R(("rowType", "entry"), ("bold", false), ("indent", 0), ("valueEntryNo", v.No), ("postingDate", D(v.Date)), ("valuationDate", D(v.ValuationDate)),
                ("documentType", gl.DocTypeText(d)), ("documentNo", v.DocNo), ("docPage", DocPage(d)), ("entryType", v.EntryType.Text()),
                ("component", Component(gl, v)), ("itemChargeNo", v.ChargeNo), ("adjustment", v.IsAdjustment ? "是" : "否"),
                ("costAmountExpected", v.ExpectedAmount), ("costAmountActual", v.ActualAmount), ("change", v.Amount), ("after", after),
                ("unitCostAfter", e.Qty == 0 ? null : Money.Round(after / e.Qty)), ("itemLedgerEntryNo", no)));
        }
        if (values.Count > 0)
        {
            rows.Add(R(("rowType", "summaryHeading"), ("bold", true), ("indent", 0), ("component", "成本构成汇总")));
            foreach (var g in values.GroupBy(v => Component(gl, v)).OrderBy(g => g.Min(v => v.No)))
            {
                var amt = g.Sum(v => v.Amount);
                rows.Add(R(("rowType", "summary"), ("bold", false), ("indent", 1), ("component", g.Key), ("itemChargeNo", g.First().ChargeNo),
                    ("costAmountExpected", g.Sum(v => v.ExpectedAmount)), ("costAmountActual", g.Sum(v => v.ActualAmount)), ("change", amt),
                    ("share", after == 0 ? null : Math.Round(amt / after * 100, 2, MidpointRounding.AwayFromZero)), ("entries", g.Count())));
            }
            rows.Add(R(("rowType", "summaryTotal"), ("bold", true), ("indent", 1), ("component", "合计"), ("change", after),
                ("costAmountExpected", values.Sum(v => v.ExpectedAmount)), ("costAmountActual", values.Sum(v => v.ActualAmount)),
                ("unitCostAfter", e.Qty == 0 ? null : Money.Round(after / e.Qty)), ("share", after == 0 ? null : 100m)));
        }
        var res = List(rows, q, ["documentNo", "component", "itemChargeNo"]);
        var d0 = docs.GetValueOrDefault(e.DocId);
        var track = e.SerialNo != null ? $"序列号 {e.SerialNo}" : e.LotNo != null ? $"批号 {e.LotNo}" : "";
        res["record"] = R(("entryNo", no), ("itemNo", it?.No), ("description", it?.Name), ("serialNo", e.SerialNo), ("lotNo", e.LotNo), ("documentNo", e.DocNo),
            ("quantity", e.Qty), ("costAmount", after),
            ("caption", $"商品分类账分录 #{no}：{it?.No} {it?.Name} {track} · {IleType(d0, e.Qty)} {e.DocNo} {D(e.Date)} · 数量 {e.Qty:0.#####} · 成本 {after:N2}".Replace("  ", " ")));
        ((Row)res["totals"]!)["change"] = after;
        return res;
    }
}
