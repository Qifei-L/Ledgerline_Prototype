using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 组装's writes and actions for the desktop (docs/ui-skeleton.md §5, §7), on Assembly.cs:
///   write assembly-bom             key { lineNo }, params { item }; answers the BOM as assembly-bom reads it
///   write assembly-order           key { no }; insert makes a new order; values keyed like the document page's fields
///   write assembly-order-line      key { lineNo }, params { no }
///   run   assembly-new / assembly-release / assembly-reopen / assembly-refresh-lines   { no }
///   run   assembly-post            { no } (preview supported: the same posting inside GlBook.DryRun)
///   run   assembly-calc-std-cost / assembly-calc-unit-cost   { item }
public static class UiWriteAssembly
{
    public static void Register()
    {
        UiData.RegisterAssembly();
        UiWrite.Writes["assembly-bom"] = Bom;
        UiWrite.Writes["assembly-order"] = Header;
        UiWrite.Writes["assembly-order-line"] = LineWrite;
        UiWrite.Runs["assembly-new"] = (gl, r) => gl.InvUnit(() =>
        {
            var a = gl.NewAssemblyOrder();
            return (object)new { message = $"已新建组装单 {a.No}", open = new { page = "inv.assembly-order", @params = new Dictionary<string, string> { ["no"] = a.No } } };
        });
        UiWrite.Runs["assembly-release"] = (gl, r) => Run(gl, r, a => gl.ReleaseAssembly(a));
        UiWrite.Runs["assembly-reopen"] = (gl, r) => Run(gl, r, a => gl.ReopenAssembly(a));
        UiWrite.Runs["assembly-post"] = (gl, r) => Run(gl, r, a => gl.PostAssembly(a));
        UiWrite.Runs["assembly-refresh-lines"] = (gl, r) => Run(gl, r, a =>
        {
            if (a.Status != AssemblyStatus.Open) throw new ArgumentException($"组装单 {a.No} 已发布，先重新打开");
            gl.ExplodeBom(a);
            return new InvResult($"组装单 {a.No} 的行已按组装物料清单重新生成（{a.Lines.Count} 行）");
        });
        UiWrite.Runs["assembly-calc-std-cost"] = (gl, r) => gl.InvUnit(() => (object)new { message = gl.CalcStandardCost(ItemOf(gl, r.Params)) });
        UiWrite.Runs["assembly-calc-unit-cost"] = (gl, r) => gl.InvUnit(() => (object)new { message = gl.CalcUnitCost(ItemOf(gl, r.Params)) });
    }

    static Item ItemOf(GlBook gl, JsonObject? p) => p.Str("item") is { Length: > 0 } no ? GlOps.FindItem(gl.M, no) : throw new UiFieldException("item", "请先选商品");

    static object Run(GlBook gl, RunReq r, Func<AssemblyOrder, InvResult> f) => gl.InvUnit(() =>
    {
        var res = f(gl.AssemblyOrderOf(r.Params.Str("no")));
        return (object)new { message = res.Message, open = res.Open };
    });

    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    // ---------- BOM ----------

    static readonly string[] BomOrder = ["no", "description", "unitOfMeasureCode", "quantityPer", "position"];

    static object Bom(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var parent = ItemOf(gl, r.Params ?? r.Key);
        gl.TouchBom(parent);
        var v = r.Values;
        BomComponent c;
        switch (r.Op)
        {
            case "insert": c = gl.NewBomLine(parent, r.Key.Int("lineNo")); break;
            case "update": c = gl.BomLineOf(parent, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）")); break;
            case "delete":
                c = gl.BomLineOf(parent, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"));
                parent.AssemblyBom!.Remove(c);
                gl.M.Log("组装物料清单", parent.Name, $"行 {c.LineNo}", gl.M.ItemById(c.ItemId)?.Name, null, "删除");
                if (parent.AssemblyBom.Count == 0) parent.AssemblyBom = null;
                return (object)UiData.BomOut(gl, parent.No, null);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        foreach (var k in keys.OrderBy(k => Array.IndexOf(BomOrder, k) is var i && i >= 0 ? i : 99)) OnField(k, () => SetBom(gl, parent, c, k, v));
        var res = UiData.BomOut(gl, parent.No, null);
        res["key"] = new Dictionary<string, object?> { ["lineNo"] = c.LineNo };
        return (object)res;
    });

    static void SetBom(GlBook gl, Item parent, BomComponent c, string k, JsonObject? v)
    {
        var m = gl.M;
        string S() => v.Str(k) ?? "";
        void Log(string field, string? old, string? @new) => m.Log("组装物料清单", parent.Name, $"行 {c.LineNo} {field}", old, @new);
        switch (k)
        {
            case "no":
                var old = m.ItemById(c.ItemId)?.No;
                if (S() == "") { (c.ItemId, c.Description, c.Uom, c.QtyPerUom) = (0, "", "", 1); Log("编号", old, null); break; }
                gl.SetBomItem(parent, c, S());
                Log("编号", old, m.ItemById(c.ItemId)?.No);
                break;
            case "description": c.Description = S(); break;
            case "quantityPer":
                var q = v.Dec(k) ?? 0;
                if (q < 0) throw new UiFieldException(k, "每单位数量不能为负");
                Log("每单位数量", c.QtyPer.ToString("0.#####"), q.ToString("0.#####"));
                c.QtyPer = q;
                break;
            case "unitOfMeasureCode":
                var ci = m.ItemById(c.ItemId) ?? throw new UiFieldException(k, "先填编号，再选单位代码");
                var u = ci.UomOf(S(), k);
                Log("单位代码", c.Uom == "" ? ci.Unit : c.Uom, u.Code);
                (c.Uom, c.QtyPerUom) = (u.Code == ci.Unit ? "" : u.Code, u.QtyPer);
                break;
            case "position": c.Position = S(); break;
            case "type":
                if (S() is not ("" or "商品" or "item")) throw new UiFieldException(k, "原型的组装物料清单只有商品组件（没有资源）");
                break;
            case "lineNo": case "quantityPerBase": case "unitCost": case "costAmount": case "assemblyBom": case "costingMethod": case "replenishmentSystem": case "qtyPerUnitOfMeasure": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }

    // ---------- header ----------

    /// Fields that may change on a released order (BC: the posting date and what to assemble).
    static readonly HashSet<string> ReleasedOk = ["postingDate", "assignedUserId", "quantityToAssemble", "quantityToConsume", "lotNo", "serialNo", "expirationDate", "binCode"];

    static void CheckStatus(AssemblyOrder a, IEnumerable<string> keys)
    {
        if (a.Status == AssemblyStatus.Open) return;
        if (keys.FirstOrDefault(k => !ReleasedOk.Contains(k)) is { } bad)
            throw new UiFieldException(bad, $"组装单 {a.No} 的状态是「已发布」，必须是「未结」才能修改（BC：Status must be equal to 'Open'）");
    }

    static readonly string[] HeaderOrder = ["itemNo", "locationCode", "quantity", "quantityToAssemble"];

    static object Header(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var v = r.Values;
        AssemblyOrder a;
        switch (r.Op)
        {
            case "insert": a = gl.NewAssemblyOrder(); break;
            case "update": a = gl.AssemblyOrderOf(r.Key.Str("no")); break;
            case "delete":
                a = gl.AssemblyOrderOf(r.Key.Str("no"));
                gl.DeleteAssemblyOrder(a);
                return (object)new { record = (object?)null, rows = new List<object>(), deleted = a.No };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        CheckStatus(a, keys);
        foreach (var k in keys.OrderBy(k => Array.IndexOf(HeaderOrder, k) is var i && i >= 0 ? i : 99)) OnField(k, () => SetHeader(gl, a, k, v));
        return (object)UiData.AssemblyOut(gl, a);
    });

    static void SetHeader(GlBook gl, AssemblyOrder a, string k, JsonObject? v)
    {
        string? S() => v.Str(k) is { Length: > 0 } s ? s : null;
        DateTime Dt() => v.Date(k) ?? throw new UiFieldException(k, "日期不能为空");
        switch (k)
        {
            case "itemNo":
                if (S() == null) throw new UiFieldException(k, "商品编号不能为空");
                gl.SetAsmItem(a, GlOps.FindItem(gl.M, S()!));
                break;
            case "description": a.Description = S() ?? ""; break;
            case "binCode": a.BinCode = gl.CheckBinCode(a.LocationId, S(), k); break;
            case "quantity": gl.SetAsmQuantity(a, v.Dec(k) ?? 0); break;
            case "quantityToAssemble": gl.SetQtyToAssemble(a, v.Dec(k) ?? 0); break;
            case "locationCode": gl.SetAsmLocation(a, gl.LocationByCode(S() ?? "", k)); break;
            case "postingDate": a.PostingDate = Dt(); break;
            case "dueDate": a.DueDate = Dt(); break;
            case "startingDate":
                var old = a.StartingDate; a.StartingDate = Dt();
                foreach (var l in a.Lines.Where(l => l.DueDate == old)) l.DueDate = a.StartingDate;
                break;
            case "endingDate": a.EndingDate = Dt(); break;
            case "assignedUserId": a.AssignedUser = S() ?? ""; break;
            case "lotNo": a.LotNo = S(); break;
            case "serialNo": a.SerialNo = S(); break;
            case "expirationDate": a.Expiry = v.Date(k); break;
            case "shortcutDimension1Code": a.Dept = S(); break;
            case "no": case "status": case "assemblyPolicy": case "unitOfMeasureCode": case "assembledQuantity": case "remainingQuantity": break;
            default: throw new UiFieldException(k, $"这个字段不能改：{k}");
        }
    }

    // ---------- lines ----------

    static readonly string[] LineOrder = ["no", "description", "locationCode", "unitOfMeasureCode", "quantityPer", "quantityToConsume"];

    static object LineWrite(GlBook gl, WriteReq r) => gl.InvUnit(() =>
    {
        var a = gl.AssemblyOrderOf(r.Params.Str("no") ?? r.Key.Str("no"));
        var v = r.Values;
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        AssemblyLine l;
        switch (r.Op)
        {
            case "insert":
                if (a.Status != AssemblyStatus.Open) throw new ArgumentException($"组装单 {a.No} 已发布，先重新打开才能加行");
                l = gl.NewAsmLine(a, r.Key.Int("lineNo"));
                break;
            case "update":
                l = gl.AsmLineOf(a, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"));
                CheckStatus(a, keys);
                break;
            case "delete":
                if (a.Status != AssemblyStatus.Open) throw new ArgumentException($"组装单 {a.No} 已发布，先重新打开才能删行");
                l = gl.AsmLineOf(a, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请指定行号（lineNo）"));
                if (l.ConsumedQty != 0) throw new ArgumentException($"第 {l.LineNo} 行已经消耗过，不能删除");
                a.Lines.Remove(l);
                return (object)UiData.AssemblyOut(gl, a);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in keys.OrderBy(k => Array.IndexOf(LineOrder, k) is var i && i >= 0 ? i : 99)) OnField(k, () => SetLine(gl, a, l, k, v));
        var res = UiData.AssemblyOut(gl, a);
        res["key"] = new Dictionary<string, object?> { ["lineNo"] = l.LineNo };
        return (object)res;
    });

    static void SetLine(GlBook gl, AssemblyOrder a, AssemblyLine l, string k, JsonObject? v)
    {
        string? S() => v.Str(k) is { Length: > 0 } s ? s : null;
        switch (k)
        {
            case "no": gl.SetAsmLineItem(a, l, S() == null ? null : GlOps.FindItem(gl.M, S()!)); break;
            case "description": l.Description = S() ?? ""; break;
            case "locationCode":
                if (l.ConsumedQty != 0) throw new UiFieldException(k, "已经消耗过的行不能改地点");
                var loc = gl.LocationByCode(S() ?? "", k);
                if (loc.UseAsInTransit) throw new UiFieldException(k, $"{loc.Name} 是在途地点");
                if (loc.Id != l.LocationId) l.BinCode = gl.DefaultBin(l.ItemId, loc.Id);
                l.LocationId = loc.Id;
                break;
            case "binCode": l.BinCode = gl.CheckBinCode(l.LocationId, S(), k); break;
            case "unitOfMeasureCode":
                if (l.ConsumedQty != 0) throw new UiFieldException(k, "已经消耗过的行不能改单位代码");
                var ci = gl.M.ItemById(l.ItemId) ?? throw new UiFieldException(k, "先填编号，再选单位代码");
                var u = ci.UomOf(S(), k);
                (l.Uom, l.QtyPerUom) = (u.Code == ci.Unit ? "" : u.Code, u.QtyPer);
                break;
            case "quantityPer": gl.SetAsmLineQtyPer(a, l, v.Dec(k) ?? 0); break;
            case "quantityToConsume": gl.SetQtyToConsume(l, v.Dec(k) ?? 0); break;
            case "dueDate": l.DueDate = v.Date(k); break;
            case "position": l.Position = S() ?? ""; break;
            case "lotNo": l.LotNo = S(); break;
            case "serialNo": l.SerialNo = S(); break;
            case "type":
                if (S() is not (null or "商品" or "item")) throw new UiFieldException(k, "原型的组装单只有商品行（没有资源）");
                break;
            case "lineNo": case "quantity": case "consumedQuantity": case "remainingQuantity": case "unitCost": case "costAmount": case "availability": case "qtyPerUnitOfMeasure": case "quantityBase": case "reservedQuantity": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }
}
