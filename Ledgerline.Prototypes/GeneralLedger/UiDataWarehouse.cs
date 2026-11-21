namespace Ledgerline.Prototypes.GeneralLedger;

/// Sources of 库位和预留 (Warehouse.cs, Reservations.cs; writes and runs: UiWriteWarehouse.cs):
///   bins?location=                        库位 (also the bin lookups of document / journal lines)
///   bin-contents?location=&bin=&item=     库位内容: quantity from the warehouse entries, plus the rows kept for 默认 / 固定
///   warehouse-entries?location=&bin=&item=&doc=   仓库分录
///   reservation-entries?item=&location=&demandNo=&supplyNo=   预留分录 (one row per demand ↔ supply pair)
public static partial class UiData
{
    public static void RegisterWarehouse()
    {
        Sources["bins"] = (gl, q) => List(BinRows(gl, Str(q, "location")), q, ["code", "description", "locationCode"]);
        Sources["bin-contents"] = (gl, q) => List(BinContentRows(gl, Str(q, "location"), Str(q, "bin"), Str(q, "item")), q, ["binCode", "itemNo", "description"], "quantity");
        Sources["warehouse-entries"] = WarehouseEntries;
        Sources["reservation-entries"] = ReservationEntries;
    }

    public static List<Row> LocationRows(GlBook gl)
    {
        var byLoc = gl.Iles.GroupBy(e => e.LocationId).ToDictionary(g => g.Key, g => (Count: g.Count(), Items: g.Where(e => e.Qty != 0).Select(e => e.ItemId).Distinct().Count()));
        return gl.M.Locations.OrderBy(l => l.Name, StringComparer.Ordinal).Select(l => R(("code", l.Name), ("name", l.Name), ("useAsInTransit", l.UseAsInTransit ? "是" : "否"),
            ("entries", byLoc.TryGetValue(l.Id, out var x) ? x.Count : 0), ("items", byLoc.TryGetValue(l.Id, out var y) ? y.Items : 0),
            ("binMandatory", l.BinMandatory ? "是" : "否"), ("defaultBinCode", l.DefaultBin), ("bins", gl.Whse.Bins.Count(b => b.LocationId == l.Id)),
            ("isBinMandatory", l.BinMandatory))).ToList();
    }

    public static List<Row> BinRows(GlBook gl, string? location)
    {
        var m = gl.M;
        var locs = m.Locations.Where(l => location == null || l.Name == location).ToDictionary(l => l.Id);
        var qty = gl.Whse.Entries.GroupBy(w => (w.LocationId, w.BinCode)).ToDictionary(g => g.Key, g => g.GroupBy(w => w.ItemId).Select(x => x.Sum(w => w.Qty)).Where(x => x != 0).ToList());
        return gl.Whse.Bins.Where(b => locs.ContainsKey(b.LocationId)).Select(b =>
        {
            var held = qty.GetValueOrDefault((b.LocationId, b.Code)) ?? [];
            var loc = locs[b.LocationId];
            return R(("locationCode", loc.Name), ("code", b.Code), ("description", b.Description), ("empty", held.Count == 0 ? "是" : "否"),
                ("blocked", b.Blocked ? "是" : "否"), ("default", loc.DefaultBin == b.Code ? "是" : "否"), ("quantity", held.Sum()), ("itemCount", held.Count),
                ("label", b.Description == "" ? $"{(held.Count == 0 ? "空" : $"{held.Count} 个商品")}" : $"{b.Description}（{(held.Count == 0 ? "空" : $"{held.Count} 个商品")}）"));
        }).ToList();
    }

    public static List<Row> BinContentRows(GlBook gl, string? location, string? bin, string? item)
    {
        var m = gl.M;
        var keys = gl.Whse.Entries.GroupBy(w => (w.LocationId, w.BinCode, w.ItemId)).Where(g => g.Sum(w => w.Qty) != 0).Select(g => g.Key)
            .Concat(gl.Whse.BinContents.Select(c => (c.LocationId, c.BinCode, c.ItemId))).Distinct().ToList();
        var it = item == null ? null : m.Items.FirstOrDefault(i => i.No == item) ?? m.ItemByName(item);
        return keys.Where(k => (location == null || m.LocName(k.LocationId) == location) && (bin == null || k.BinCode.Equals(bin, StringComparison.OrdinalIgnoreCase))
                && (item == null || k.ItemId == it?.Id))
            .OrderBy(k => m.LocName(k.LocationId), StringComparer.Ordinal).ThenBy(k => k.BinCode, StringComparer.Ordinal).ThenBy(k => m.ItemById(k.ItemId)?.No, StringComparer.Ordinal)
            .Select(k =>
            {
                var i = m.ItemById(k.ItemId);
                var c = gl.Whse.BinContents.FirstOrDefault(x => x.LocationId == k.LocationId && x.BinCode == k.BinCode && x.ItemId == k.ItemId);
                return R(("locationCode", m.LocName(k.LocationId)), ("binCode", k.BinCode), ("itemNo", i?.No), ("description", i?.Name), ("unit", i?.Unit),
                    ("quantity", gl.BinQty(k.ItemId, k.LocationId, k.BinCode)), ("fixed", c?.Fixed == true ? "是" : "否"), ("default", c?.Default == true ? "是" : "否"),
                    ("blocked", gl.BinOf(k.LocationId, k.BinCode)?.Blocked == true ? "是" : "否"));
            }).ToList();
    }

    static object WarehouseEntries(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        string? loc = Str(q, "location"), bin = Str(q, "bin"), doc = Str(q, "doc");
        var item = Str(q, "item") is { } no ? m.Items.FirstOrDefault(i => i.No == no) ?? m.ItemByName(no) : null;
        var rows = gl.Whse.Entries.Where(w => (loc == null || m.LocName(w.LocationId) == loc) && (bin == null || w.BinCode.Equals(bin, StringComparison.OrdinalIgnoreCase))
                && (doc == null || w.DocNo == doc) && (Str(q, "item") == null || w.ItemId == item?.Id))
            .OrderBy(w => w.No).Select(w =>
            {
                var i = m.ItemById(w.ItemId);
                var d = gl.Doc(w.DocId);
                return R(("entryNo", w.No), ("registeringDate", D(w.Date)), ("entryType", w.EntryType), ("sourceDocument", w.SourceDoc), ("documentNo", w.DocNo),
                    ("docPage", DocPage(d)), ("locationCode", m.LocName(w.LocationId)), ("binCode", w.BinCode), ("itemNo", i?.No), ("description", i?.Name),
                    ("quantity", w.Qty), ("unit", i?.Unit), ("lotNo", w.LotNo), ("serialNo", w.SerialNo), ("itemLedgerEntryNo", w.IleNo), ("sourceCode", w.SourceCode));
            });
        return List(rows, q, ["documentNo", "binCode", "itemNo", "description", "lotNo"], "quantity");
    }

    static object ReservationEntries(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        string? loc = Str(q, "location"), demand = Str(q, "demandNo"), supply = Str(q, "supplyNo");
        var item = Str(q, "item") is { } no ? m.Items.FirstOrDefault(i => i.No == no) ?? m.ItemByName(no) : null;
        var rows = gl.Whse.Reservations.Where(r => (loc == null || m.LocName(r.LocationId) == loc) && (Str(q, "item") == null || r.ItemId == item?.Id)
                && (demand == null || r.DemandNo == demand) && (supply == null || r.SupplyNo == supply || (r.SupplyType == ResSupplyType.ItemLedger && gl.Iles[r.SupplyIle - 1].DocNo == supply)))
            .OrderBy(r => r.No).Select(r =>
            {
                var i = m.ItemById(r.ItemId);
                var dm = gl.DemandOf(r.DemandType, r.DemandNo, r.DemandLineNo);
                var ile = r.SupplyType == ResSupplyType.ItemLedger ? gl.Iles[r.SupplyIle - 1] : null;
                var pd = r.SupplyType == ResSupplyType.PurchaseLine ? gl.PurchDrafts.FirstOrDefault(d => d.No == r.SupplyNo) : null;
                var pl = pd?.Lines.FirstOrDefault(l => l.LineNo == r.SupplyLineNo);
                return R(("entryNo", r.No), ("itemNo", i?.No), ("description", i?.Name), ("locationCode", m.LocName(r.LocationId)),
                    ("reservationStatus", "预留"), ("quantityBase", r.Qty), ("unit", i?.Unit),
                    ("demandType", r.DemandType.Text()), ("demandNo", r.DemandNo), ("demandLineNo", r.DemandLineNo),
                    ("demandPage", r.DemandType == ResDemandType.Transfer ? "inv.transfer-order" : "inv.assembly-order"), ("shipmentDate", D(dm?.Date)),
                    ("supplyType", r.SupplyType.Text()),
                    ("supplyNo", ile != null ? ile.DocNo : r.SupplyNo), ("supplyLineNo", r.SupplyLineNo == 0 ? null : r.SupplyLineNo),
                    ("itemLedgerEntryNo", ile?.No), ("expectedReceiptDate", pl == null ? null : D(pl.ExpectedReceiptDate ?? pd!.ExpectedReceiptDate ?? pd.OrderDate)),
                    ("lotNo", r.LotNo), ("serialNo", r.SerialNo), ("creationDate", D(r.Created)));
            });
        return List(rows, q, ["itemNo", "description", "demandNo", "supplyNo"], "quantityBase");
    }
}
