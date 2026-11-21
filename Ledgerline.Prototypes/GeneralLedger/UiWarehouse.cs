using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 库位和预留 (Warehouse.cs, Reservations.cs) for the desktop (docs/ui-skeleton.md §5, §7). Registered from UiWriteInventory.Register.
///   data  bins?location=                        库位 (also the bin lookups of document / journal lines)
///   data  bin-contents?location=&bin=&item=     库位内容: quantity from the warehouse entries, plus the rows kept for 默认 / 固定
///   data  warehouse-entries?location=&bin=&item=&doc=   仓库分录
///   data  reservation-entries?item=&location=&demandNo=&supplyNo=   预留分录 (one row per demand ↔ supply pair)
///   write location      key { code }: 库位强制, 默认库位 (the list "locations" shows them)
///   write bin           key { locationCode, code }, params { location }
///   write bin-content   key { locationCode, binCode, itemNo }, params { location, bin, item }
///   run   reserve       { demandType: transfer | assembly, no, lineNo, entryNo?, source?: inventory | purchase }
///   run   reserve-cancel { demandType, no, lineNo };  run reservation-cancel { entryNo }
public static class UiWarehouse
{
    public static void Register()
    {
        UiData.RegisterWarehouse();
        UiWrite.Writes["location"] = LocationWrite;
        UiWrite.Writes["bin"] = BinWrite;
        UiWrite.Writes["bin-content"] = BinContentWrite;
        UiWrite.Runs["reserve"] = (gl, r) => gl.InvUnit(() =>
        {
            var p = r.Params;
            return (object)new { message = gl.Reserve(ResText.ParseDemand(p.Str("demandType")), p.Str("no") ?? throw new UiFieldException("no", "请指定单据编号"),
                p.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行"), p.Int("entryNo") is { } e && e != 0 ? e : null, p.Str("source") is { Length: > 0 } s ? s : null) };
        });
        UiWrite.Runs["reserve-cancel"] = (gl, r) => gl.InvUnit(() =>
        {
            var p = r.Params;
            return (object)new { message = gl.CancelReservations(ResText.ParseDemand(p.Str("demandType")), p.Str("no") ?? throw new UiFieldException("no", "请指定单据编号"),
                p.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行")) };
        });
        UiWrite.Runs["reservation-cancel"] = (gl, r) => gl.InvUnit(() =>
            (object)new { message = gl.CancelReservation(r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一条预留分录")) });
    }

    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    static bool YesNo(JsonObject? v, string k) => v.Bool(k) ?? false;

    // ---------- 地点 ----------

    static object LocationWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        if (r.Op != "update") throw new ArgumentException("地点列表上只能改库位强制和默认库位（新建地点用 POST /api/locations）");
        var loc = gl.LocationByCode(r.Key.Str("code") ?? "", "code");
        var v = r.Values;
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "binMandatory" ? 0 : 1))
            OnField(k, () =>
            {
                switch (k)
                {
                    case "binMandatory": gl.SetBinMandatory(loc, YesNo(v, k)); break;
                    case "defaultBinCode": gl.SetLocationDefaultBin(loc, v.Str(k)); break;
                    default: throw new UiFieldException(k, $"这一列不能改：{k}");
                }
            });
        return (object)new { rows = UiData.LocationRows(gl), key = new Dictionary<string, object> { ["code"] = loc.Name } };
    });

    // ---------- 库位 ----------

    /// A new bin's code: the next of the location's last code (A-03 → A-04), else BIN-01. The user renames it while it is unused.
    static string NextBinCode(GlBook gl, Location loc)
    {
        var last = gl.Whse.Bins.Where(b => b.LocationId == loc.Id).Select(b => b.Code).LastOrDefault();
        for (var n = 1; ; n++)
        {
            var code = last != null && System.Text.RegularExpressions.Regex.Match(last, @"^(.*?)(\d+)$") is { Success: true } m
                ? m.Groups[1].Value + (long.Parse(m.Groups[2].Value) + n).ToString().PadLeft(m.Groups[2].Value.Length, '0')
                : $"BIN-{n:00}";
            if (gl.BinOf(loc.Id, code) == null) return code;
        }
    }

    static object BinWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        var m = gl.M;
        var locCode = r.Key.Str("locationCode") ?? r.Params.Str("location");
        if (string.IsNullOrEmpty(locCode)) throw new UiFieldException("locationCode", "请先在上面选地点");
        var loc = gl.LocationByCode(locCode, "locationCode");
        Bin b;
        switch (r.Op)
        {
            case "insert": b = gl.AddBin(loc, NextBinCode(gl, loc), ""); break;
            case "update": b = gl.BinOf(loc.Id, r.Key.Str("code")) ?? throw new UiFieldException("code", $"地点 {loc.Name} 没有库位 {r.Key.Str("code")}"); break;
            case "delete":
                b = gl.BinOf(loc.Id, r.Key.Str("code")) ?? throw new UiFieldException("code", $"地点 {loc.Name} 没有库位 {r.Key.Str("code")}");
                gl.DeleteBin(b);
                return (object)new { rows = UiData.BinRows(gl, loc.Name), deleted = b.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
            OnField(k, () =>
            {
                switch (k)
                {
                    case "code":
                        var code = v.Str(k) ?? "";
                        if (code == "") throw new UiFieldException(k, "库位代码不能为空");
                        if (code.Equals(b.Code, StringComparison.OrdinalIgnoreCase)) break;
                        if (gl.BinOf(loc.Id, code) != null) throw new UiFieldException(k, $"地点 {loc.Name} 已有库位 {code}");
                        if (gl.Whse.Entries.Any(w => w.LocationId == loc.Id && w.BinCode == b.Code) || loc.DefaultBin == b.Code
                            || gl.Whse.BinContents.Any(c => c.LocationId == loc.Id && c.BinCode == b.Code))
                            throw new UiFieldException(k, $"库位 {b.Code} 已经用过（有仓库分录、库位内容或是默认库位），不能改代码");
                        m.Log("库位", $"{loc.Name} {b.Code}", "代码", b.Code, code);
                        b.Code = code;
                        break;
                    case "description": b.Description = v.Str(k) ?? ""; break;
                    case "blocked": gl.SetBinBlocked(b, YesNo(v, k)); break;
                    case "default":
                        gl.SetLocationDefaultBin(loc, YesNo(v, k) ? b.Code : loc.DefaultBin == b.Code ? null : loc.DefaultBin);
                        break;
                    case "locationCode": case "empty": case "quantity": case "itemCount": break;
                    default: throw new UiFieldException(k, $"这一列不能改：{k}");
                }
            });
        return (object)new { rows = UiData.BinRows(gl, loc.Name), key = new Dictionary<string, object> { ["locationCode"] = loc.Name, ["code"] = b.Code } };
    });

    // ---------- 库位内容 ----------

    static object BinContentWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        var m = gl.M;
        var p = r.Params;
        Location Loc(string? code) => string.IsNullOrEmpty(code) ? throw new UiFieldException("locationCode", "请先在上面选地点") : gl.LocationByCode(code, "locationCode");
        BinContent c;
        switch (r.Op)
        {
            case "insert":
            {
                // BC: a new bin content row; the prototype fills location / bin / item from the filters (else the default bin and the
                // first inventory item without a row there), then they are changed on the row.
                var loc = Loc(p.Str("location") ?? m.Locations.FirstOrDefault(l => l.BinMandatory)?.Name);
                if (!loc.BinMandatory) throw new UiFieldException("locationCode", $"地点 {loc.Name} 没有勾「库位强制」");
                var bin = gl.BinOf(loc.Id, p.Str("bin"))?.Code ?? loc.DefaultBin ?? gl.Whse.Bins.FirstOrDefault(b => b.LocationId == loc.Id)?.Code
                    ?? throw new UiFieldException("binCode", $"地点 {loc.Name} 还没有库位");
                var item = p.Str("item") is { Length: > 0 } no ? GlOps.FindItem(m, no)
                    : m.Items.FirstOrDefault(i => i.Type == ItemType.Inventory && !gl.Whse.BinContents.Any(x => x.LocationId == loc.Id && x.BinCode == bin && x.ItemId == i.Id))
                      ?? throw new ArgumentException("没有可加的商品");
                if (gl.Whse.BinContents.Any(x => x.LocationId == loc.Id && x.BinCode == bin && x.ItemId == item.Id))
                    throw new ArgumentException($"库位 {bin} 已有 {item.Name} 的库位内容");
                c = gl.BinContentRow(loc.Id, bin, item.Id, true);
                c.Fixed = true;
                break;
            }
            case "update":
            case "delete":
            {
                var loc = Loc(r.Key.Str("locationCode"));
                var bin = gl.BinOf(loc.Id, r.Key.Str("binCode")) ?? throw new UiFieldException("binCode", $"地点 {loc.Name} 没有库位 {r.Key.Str("binCode")}");
                var item = GlOps.FindItem(m, r.Key.Str("itemNo") ?? throw new UiFieldException("itemNo", "请指定商品编号"));
                // A row that only exists through its quantity becomes a kept row when it is changed.
                c = gl.Whse.BinContents.FirstOrDefault(x => x.LocationId == loc.Id && x.BinCode == bin.Code && x.ItemId == item.Id)
                    ?? (r.Op == "delete" ? throw new ArgumentException($"库位 {bin.Code} 里还有 {item.Name} {gl.BinQty(item.Id, loc.Id, bin.Code):0.#####}，不能删除库位内容")
                        : gl.BinContentRow(loc.Id, bin.Code, item.Id, true));
                if (r.Op == "delete")
                {
                    gl.DeleteBinContent(c);
                    return (object)new { rows = UiData.BinContentRows(gl, p.Str("location"), p.Str("bin"), p.Str("item")), deleted = item.No };
                }
                break;
            }
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        var moved = c.LocationId != 0 && gl.BinQty(c.ItemId, c.LocationId, c.BinCode) != 0;
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "binCode" || k == "itemNo" ? 0 : 1))
            OnField(k, () =>
            {
                switch (k)
                {
                    case "binCode":
                    {
                        var bin = gl.CheckBinCode(c.LocationId, v.Str(k), k) ?? throw new UiFieldException(k, "库位代码不能为空");
                        if (bin == c.BinCode) break;
                        if (moved) throw new UiFieldException(k, "这条库位内容有数量，不能改库位（用重分类日记账移库）");
                        if (gl.Whse.BinContents.Any(x => x != c && x.LocationId == c.LocationId && x.BinCode == bin && x.ItemId == c.ItemId))
                            throw new UiFieldException(k, $"库位 {bin} 已有这个商品的库位内容");
                        c.BinCode = bin;
                        break;
                    }
                    case "itemNo":
                    {
                        var item = GlOps.FindItem(m, v.Str(k) ?? "");
                        if (item.Id == c.ItemId) break;
                        if (item.Type != ItemType.Inventory) throw new UiFieldException(k, $"{item.Name} 不是库存商品");
                        if (moved) throw new UiFieldException(k, "这条库位内容有数量，不能改商品");
                        if (gl.Whse.BinContents.Any(x => x != c && x.LocationId == c.LocationId && x.BinCode == c.BinCode && x.ItemId == item.Id))
                            throw new UiFieldException(k, $"库位 {c.BinCode} 已有 {item.Name} 的库位内容");
                        c.ItemId = item.Id;
                        break;
                    }
                    case "fixed": c.Fixed = YesNo(v, k); break;
                    case "default": gl.SetBinContentDefault(c, YesNo(v, k)); break;
                    case "locationCode": case "description": case "quantity": case "unit": case "blocked": break;
                    default: throw new UiFieldException(k, $"这一列不能改：{k}");
                }
            });
        return (object)new
        {
            rows = UiData.BinContentRows(gl, p.Str("location"), p.Str("bin"), p.Str("item")),
            key = new Dictionary<string, object> { ["locationCode"] = m.LocName(c.LocationId), ["binCode"] = c.BinCode, ["itemNo"] = m.ItemById(c.ItemId)!.No }
        };
    });
}

/// The data sources of UiWarehouse.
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
