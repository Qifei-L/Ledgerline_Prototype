using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 补货计划's writes and actions for the desktop (docs/ui-skeleton.md §5, §7), on Planning.cs:
///   write item-planning        key { itemNo }; values = the item card's replenishment / planning fields (商品补货和计划参数 page)
///   write sku                  key { itemNo, locationCode }, params { item }; insert makes a stockkeeping unit from the item card
///   write requisition-lines    key { lineNo }, params { batch }; answers the batch as requisition-lines
///   run   req-calculate-plan   { batch, startingDate, endingDate, item?, location? }
///   run   req-carry-out        { batch }  (creates purchase orders / transfer orders; opens them)
public static class UiWritePlanning
{
    public static void Register()
    {
        UiData.RegisterPlanning();
        UiWrite.Writes["item-planning"] = ItemPlanning;
        UiWrite.Writes["sku"] = Sku;
        UiWrite.Writes["requisition-lines"] = ReqLines;
        UiWrite.Runs["req-calculate-plan"] = (gl, r) => gl.PlanUnit(() =>
        {
            var p = r.Params;
            var start = p.Date("startingDate") ?? gl.WorkDate;
            var end = p.Date("endingDate") ?? start.AddMonths(3);
            var w = gl.ReqBatch(p.Str("batch"));
            return (object)new { message = gl.CalculatePlan(w, start, end, p.Str("item"), p.Str("location")) };
        });
        UiWrite.Runs["req-carry-out"] = (gl, r) => gl.PlanUnit(() =>
        {
            var w = gl.FindReqBatch(r.Params.Str("batch")) ?? throw new ArgumentException($"没有申请工作表：{r.Params.Str("batch")}");
            var res = gl.CarryOutActionMessages(w);
            return (object)new { message = res.Message, open = res.Open };
        });
    }

    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    // ---------- the planning fields (item card or stockkeeping unit) ----------

    static string Q(decimal d) => d.ToString("0.#####");

    /// Set one planning field; the change log records it under 商品 or 库存单位.
    public static void SetPlanningField(GlBook gl, Item item, PlanningParams p, StockkeepingUnit? sku, string k, JsonObject? v)
    {
        var m = gl.M;
        var table = sku == null ? "商品" : "库存单位";
        var rec = sku == null ? item.Name : $"{item.Name} @ {m.LocName(sku.LocationId)}";
        void Log(string field, string? old, string? @new) => m.Log(table, rec, field, old, @new);
        string S() => v.Str(k) ?? "";
        decimal N()
        {
            var d = v.Dec(k) ?? 0;
            if (d < 0) throw new UiFieldException(k, "不能是负数");
            return d;
        }
        string VendorNo(int id) => m.ContactById(id) is { IsVendor: true } c ? c.Vend.No : "";
        switch (k)
        {
            case "replenishmentSystem":
                var r = PlanningText.ParseReplenishment(S(), k);
                if (r == ReplenishmentSystem.Transfer && sku == null)
                    throw new UiFieldException(k, "商品卡片的补货系统没有「调拨」（BC 只在库存单位上有）：先建这个地点的库存单位，在那里选调拨");
                Log("补货系统", p.Replenishment.Text(), r.Text());
                p.Replenishment = r;
                if (r != ReplenishmentSystem.Transfer) p.TransferFromId = 0;
                break;
            case "vendorNo":
                var vid = 0;
                if (S() != "")
                {
                    var c = m.Contacts.FirstOrDefault(x => x.IsVendor && (x.Vend.No == S() || x.Name == S())) ?? throw new UiFieldException(k, $"找不到供应商：{S()}");
                    vid = c.Id;
                }
                Log("供应商编号", VendorNo(p.VendorId), VendorNo(vid));
                p.VendorId = vid;
                break;
            case "transferFromCode":
                if (sku == null) throw new UiFieldException(k, "调出地点代码只在库存单位上有");
                var fid = 0;
                if (S() != "")
                {
                    var l = m.Locations.FirstOrDefault(x => x.Name == S()) ?? throw new UiFieldException(k, $"找不到地点：{S()}");
                    if (l.UseAsInTransit) throw new UiFieldException(k, $"{l.Name} 是在途地点，不能作调出地点");
                    if (l.Id == sku.LocationId) throw new UiFieldException(k, "调出地点不能是库存单位自己的地点");
                    fid = l.Id;
                }
                Log("调出地点代码", m.LocName(p.TransferFromId), m.LocName(fid));
                p.TransferFromId = fid;
                break;
            case "leadTimeCalculation":
                var f = S().ToUpperInvariant();
                if (f != "") { try { DateFormula.Check(f); } catch (ArgumentException e) { throw new UiFieldException(k, e.Message); } }
                Log("提前期计算", p.LeadTime, f);
                p.LeadTime = f;
                break;
            case "reorderingPolicy":
                var pol = PlanningText.ParsePolicy(S(), k);
                Log("再订购策略", p.Policy.Text(), pol.Text());
                p.Policy = pol;
                break;
            case "safetyStockQuantity": { var n = N(); Log("安全库存数量", Q(p.SafetyStock), Q(n)); p.SafetyStock = n; break; }
            case "reorderPoint": { var n = N(); Log("再订购点", Q(p.ReorderPoint), Q(n)); p.ReorderPoint = n; break; }
            case "reorderQuantity": { var n = N(); Log("再订购数量", Q(p.ReorderQty), Q(n)); p.ReorderQty = n; break; }
            case "maximumInventory": { var n = N(); Log("最大库存", Q(p.MaxInventory), Q(n)); p.MaxInventory = n; break; }
            case "minimumOrderQuantity": { var n = N(); Log("最小订单数量", Q(p.MinOrderQty), Q(n)); p.MinOrderQty = n; break; }
            case "maximumOrderQuantity": { var n = N(); Log("最大订单数量", Q(p.MaxOrderQty), Q(n)); p.MaxOrderQty = n; break; }
            case "orderMultiple": { var n = N(); Log("订单倍数", Q(p.OrderMultiple), Q(n)); p.OrderMultiple = n; break; }
            case "purchUnitOfMeasure":
                if (sku != null) throw new UiFieldException(k, "采购计量单位在商品上，不在库存单位上");
                var u = S() == "" ? "" : item.UomOf(S(), k).Code;
                u = u == item.Unit ? "" : u;
                Log("采购计量单位", item.PurchUom == "" ? item.Unit : item.PurchUom, u == "" ? item.Unit : u);
                item.PurchUom = u;
                break;
            case "itemNo": case "description": case "baseUnit": case "inventory": case "vendorName": case "locationCode": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }

    /// BC checks when the card is saved; the prototype checks after each change, on the field just changed.
    static void CheckParams(PlanningParams p, string k)
    {
        if (p.MaxOrderQty > 0 && p.MinOrderQty > p.MaxOrderQty) throw new UiFieldException(k, $"最小订单数量 {Q(p.MinOrderQty)} 不能大于最大订单数量 {Q(p.MaxOrderQty)}");
        if (p.Policy == ReorderingPolicy.MaximumQty && p.MaxInventory > 0 && p.MaxInventory <= p.ReorderPoint)
            throw new UiFieldException(k, $"最大库存 {Q(p.MaxInventory)} 要大于再订购点 {Q(p.ReorderPoint)}（BC：Maximum Inventory must be greater than Reorder Point）");
    }

    static object ItemPlanning(GlBook gl, WriteReq r) => gl.PlanUnit(() =>
    {
        if (r.Op != "update") throw new UiFieldException("op", "商品补货和计划参数只能修改（商品在「商品」页新建）");
        var item = GlOps.FindItem(gl.M, r.Key.Str("itemNo") ?? r.Params.Str("item") ?? throw new UiFieldException("itemNo", "请给商品编号（itemNo）"));
        if (item.Type != ItemType.Inventory) throw new UiFieldException("itemNo", $"{item.Name} 不是库存商品，没有补货计划");
        gl.TouchPlanning(item);
        var p = item.Planning ??= new PlanningParams();
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
        {
            OnField(k, () => SetPlanningField(gl, item, p, null, k, v));
            CheckParams(p, k);
        }
        return (object)new { rows = UiData.ItemPlanningRows(gl, null), key = new Dictionary<string, object> { ["itemNo"] = item.No } };
    });

    static object Sku(GlBook gl, WriteReq r) => gl.PlanUnit(() =>
    {
        var m = gl.M;
        var item = GlOps.FindItem(m, r.Key.Str("itemNo") ?? r.Params.Str("item") ?? throw new UiFieldException("item", "请先在上面选商品"));
        if (item.Type != ItemType.Inventory) throw new UiFieldException("itemNo", $"{item.Name} 不是库存商品，不能建库存单位");
        StockkeepingUnit Find() => gl.Plan.Skus.FirstOrDefault(s => s.ItemId == item.Id && m.LocName(s.LocationId) == r.Key.Str("locationCode"))
            ?? throw new UiFieldException("locationCode", $"商品 {item.Name} 在 {r.Key.Str("locationCode")} 没有库存单位");
        StockkeepingUnit s;
        switch (r.Op)
        {
            case "insert":
                // BC「创建库存单位」: the item card's fields copied to a location that has none yet.
                var loc = m.Locations.FirstOrDefault(l => !l.UseAsInTransit && gl.Plan.Skus.All(x => x.ItemId != item.Id || x.LocationId != l.Id))
                    ?? throw new ArgumentException($"商品 {item.Name} 在每个地点都有库存单位了");
                var copy = (item.Planning ?? new PlanningParams()).CopyParams();
                s = new StockkeepingUnit
                {
                    ItemId = item.Id, LocationId = loc.Id, Replenishment = copy.Replenishment, VendorId = copy.VendorId, LeadTime = copy.LeadTime,
                    Policy = copy.Policy, SafetyStock = copy.SafetyStock, ReorderPoint = copy.ReorderPoint, ReorderQty = copy.ReorderQty,
                    MaxInventory = copy.MaxInventory, MinOrderQty = copy.MinOrderQty, MaxOrderQty = copy.MaxOrderQty, OrderMultiple = copy.OrderMultiple
                };
                gl.Plan.Skus.Add(s);
                m.Log("库存单位", $"{item.Name} @ {loc.Name}", "库存单位", null, "从商品卡片创建", "新增");
                break;
            case "update": s = Find(); break;
            case "delete":
                s = Find();
                gl.Plan.Skus.Remove(s);
                m.Log("库存单位", $"{item.Name} @ {m.LocName(s.LocationId)}", "库存单位", "有", null, "删除");
                return (object)new { rows = UiData.SkuRows(gl, item.No), deleted = m.LocName(s.LocationId) };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "locationCode" ? 0 : 1))
        {
            if (k == "locationCode")
            {
                var code = v.Str(k) ?? "";
                if (code == m.LocName(s.LocationId)) continue;
                var l = m.Locations.FirstOrDefault(x => x.Name == code) ?? throw new UiFieldException(k, $"找不到地点：{code}");
                if (l.UseAsInTransit) throw new UiFieldException(k, $"{l.Name} 是在途地点，不能建库存单位");
                if (gl.Plan.Skus.Any(x => x != s && x.ItemId == item.Id && x.LocationId == l.Id)) throw new UiFieldException(k, $"商品 {item.Name} 在 {l.Name} 已有库存单位");
                if (s.TransferFromId == l.Id) throw new UiFieldException(k, "地点不能等于调出地点代码");
                m.Log("库存单位", item.Name, "地点代码", m.LocName(s.LocationId), l.Name);
                s.LocationId = l.Id;
                continue;
            }
            OnField(k, () => SetPlanningField(gl, item, s, s, k, v));
            CheckParams(s, k);
        }
        return (object)new { rows = UiData.SkuRows(gl, item.No), key = new Dictionary<string, object> { ["itemNo"] = item.No, ["locationCode"] = m.LocName(s.LocationId) } };
    });

    // ---------- requisition worksheet lines ----------

    static object ReqLines(GlBook gl, WriteReq req) => gl.PlanUnit(() =>
    {
        var batch = req.Params.Str("batch");
        var w = req.Op == "insert" ? gl.ReqBatch(batch) : gl.FindReqBatch(batch) ?? throw new ArgumentException($"没有申请工作表：{batch}");
        ReqLine l;
        switch (req.Op)
        {
            case "insert": l = gl.NewReqLine(w, req.Key.Int("lineNo")); break;
            case "update": l = gl.ReqLineOf(w, req.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请给行号（lineNo）")); break;
            case "delete":
                l = gl.ReqLineOf(w, req.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请给行号（lineNo）"));
                w.Lines.Remove(l);
                var o = UiData.ReqOut(gl, w.Name, null);
                o["key"] = null;
                return (object)o;
            default: throw new UiFieldException("op", $"op 看不懂：{req.Op}（insert / update / delete）");
        }
        var v = req.Values;
        string[] order = ["actionMessage", "no", "replenishmentSystem", "locationCode", "vendorNo", "transferFromCode", "unitOfMeasureCode", "quantity", "orderDate", "dueDate"];
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => Array.IndexOf(order, k) is var i && i >= 0 ? i : order.Length))
            OnField(k, () => SetReqField(gl, l, k, v));
        var res = UiData.ReqOut(gl, w.Name, null);
        res["key"] = new Dictionary<string, object?> { ["lineNo"] = l.LineNo };
        return (object)res;
    });

    static void SetReqField(GlBook gl, ReqLine l, string k, JsonObject? v)
    {
        var m = gl.M;
        string S() => v.Str(k) ?? "";
        var isNew = l.Action == ReqAction.New;
        void NewOnly(string what) { if (!isNew) throw new UiFieldException(k, $"{l.Action.Text()}的行改的是采购订单 {l.RefOrderNo}，不能改{what}"); }
        switch (k)
        {
            case "acceptActionMessage": l.Accept = v.Bool(k) ?? false; break;
            case "no": gl.SetReqItem(l, S()); break;
            case "description": l.Description = S(); break;
            case "replenishmentSystem": gl.SetReqReplenishment(l, PlanningText.ParseReplenishment(S(), k)); break;
            case "locationCode":
                NewOnly("地点");
                var loc = m.Locations.FirstOrDefault(x => x.Name == S()) ?? throw new UiFieldException(k, $"找不到地点：{S()}");
                if (loc.UseAsInTransit) throw new UiFieldException(k, $"{loc.Name} 是在途地点");
                l.LocationId = loc.Id;
                break;
            case "vendorNo":
                NewOnly("供应商");
                if (l.Replenishment != ReplenishmentSystem.Purchase) throw new UiFieldException(k, $"补货系统是{l.Replenishment.Text()}的行没有供应商");
                if (S() == "") { l.VendorId = 0; break; }
                l.VendorId = (m.Contacts.FirstOrDefault(x => x.IsVendor && (x.Vend.No == S() || x.Name == S())) ?? throw new UiFieldException(k, $"找不到供应商：{S()}")).Id;
                gl.RecalcReqDueDate(l);
                break;
            case "transferFromCode":
                NewOnly("调出地点");
                if (l.Replenishment != ReplenishmentSystem.Transfer) throw new UiFieldException(k, $"补货系统是{l.Replenishment.Text()}的行没有调出地点");
                if (S() == "") { l.TransferFromId = 0; break; }
                var f = m.Locations.FirstOrDefault(x => x.Name == S() && !x.UseAsInTransit) ?? throw new UiFieldException(k, $"找不到地点：{S()}");
                l.TransferFromId = f.Id;
                break;
            case "unitOfMeasureCode":
                NewOnly("单位");
                var item = m.ItemById(l.ItemId) ?? throw new UiFieldException(k, "先填编号");
                var u = item.UomOf(S(), k);
                var cost = l.QtyPerUom == 0 ? 0 : l.DirectUnitCost / l.QtyPerUom;
                l.Uom = u.Code == item.Unit ? "" : u.Code; l.QtyPerUom = u.QtyPer;
                l.DirectUnitCost = Money.Round(cost * u.QtyPer);
                break;
            case "quantity":
                var q = v.Dec(k) ?? 0;
                if (q < 0) throw new UiFieldException(k, "数量不能是负数");
                if (isNew) { l.Quantity = q; break; }
                var d = gl.PurchDrafts.FirstOrDefault(x => x.No == l.RefOrderNo);
                var dl = d?.Lines.FirstOrDefault(x => x.LineNo == l.RefLineNo);
                var min = dl == null ? 0 : Math.Max(dl.QtyReceived, dl.QtyInvoiced);
                if (q < min) throw new UiFieldException(k, $"采购订单 {l.RefOrderNo} 这一行已经收货 {min:0.#####}，数量不能小于它");
                l.Quantity = q;
                l.Action = q == 0 && min == 0 ? ReqAction.Cancel : ReqAction.ChangeQty;
                break;
            case "directUnitCost":
                NewOnly("直接单位成本");
                if ((v.Dec(k) ?? 0) < 0) throw new UiFieldException(k, "直接单位成本不能是负数");
                l.DirectUnitCost = v.Dec(k) ?? 0;
                break;
            case "dueDate":
                NewOnly("到期日（原型不做重新计划）");
                l.DueDate = v.Date(k) ?? throw new UiFieldException(k, "到期日不能为空");
                break;
            case "orderDate":
                NewOnly("订单日期");
                l.OrderDate = v.Date(k) ?? throw new UiFieldException(k, "订单日期不能为空");
                if (!v.Has("dueDate")) gl.RecalcReqDueDate(l);
                break;
            case "actionMessage":
                if (S() != "" && S() != l.Action.Text()) throw new UiFieldException(k, "操作消息由「计算计划」决定（手工录入的行是「新建」）；改数量为 0 就是取消");
                break;
            case "lineNo": case "itemDescription": case "planningNote": case "vendorName": case "originalQuantity": case "refOrderNo": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }
}
