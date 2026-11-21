namespace Ledgerline.Prototypes.GeneralLedger;

/// Writes and runs of the period-end inventory cost flow (InventoryPosting.cs; sources: UiDataInventoryPeriodEnd.cs):
///   write inventory-setup, inventory-setup-line (key genBus, genProd)
///   run   adjust-cost                { itemNoFilter?, itemCategoryFilter? } 调整成本 - 商品分录 (report 795); preview supported
///   run   post-inventory-cost-to-gl  { postMethod (perEntry / perPostingGroup), documentNo?, itemNoFilter?, postingDateTo? }
///                                     过账存货成本到总账 (report 1002); preview = its test report (the same posting inside GlBook.DryRun)
public static partial class UiData
{
    public static void RegisterInventoryPeriodEndWrites()
    {
        UiWrite.Writes["inventory-setup"] = InventorySetupWrite;
        UiWrite.Writes["inventory-setup-line"] = InventorySetupLineWrite;
        UiWrite.Runs["adjust-cost"] = AdjustCostRun;
        UiWrite.Runs["post-inventory-cost-to-gl"] = PostInventoryCostRun;
    }

    static object InventorySetupWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        var v = r.Values;
        bool? Yes(string k) => v.Has(k) ? v.Bool(k) ?? false : null;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
            if (k is not ("automaticCostPosting" or "expectedCostPostingToGl" or "automaticCostAdjustment")) throw new UiFieldException(k, $"字段 {k} 不能在这里修改");
        if (Yes("automaticCostPosting") == true && !gl.M.InvSetup.AutoCostPosting && gl.CostQueue.Count > 0)
            throw new UiFieldException("automaticCostPosting", $"过账值分录到总账里还有 {gl.CostQueue.Count} 条价值分录：先运行「过账存货成本到总账」，再打开自动成本过账");
        InventoryCostOps.SetInventorySettings(gl.M, new(Yes("expectedCostPostingToGl"), Yes("automaticCostPosting"), v.Str("automaticCostAdjustment")));
        return (object)InventorySetupOut(gl);
    });

    static object InventorySetupLineWrite(GlBook gl, WriteReq r) => gl.Atomic(() =>
    {
        if (r.Op != "update") throw new ArgumentException("一般过账设置的行在「一般过账设置」里新建 / 删除；这里只改直接成本应用科目");
        var bus = r.Key.Str("genBus") ?? ""; var prod = r.Key.Str("genProd") ?? "";
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
            if (k is not ("directCostAppliedAccount" or "genBus" or "genProd")) throw new UiFieldException(k, $"这一列不能在这里改：{k}");
        if (v.Has("directCostAppliedAccount"))
        {
            var code = v.Str("directCostAppliedAccount");
            if (string.IsNullOrEmpty(code))
            {
                var g = gl.M.GeneralRow(bus, prod);
                gl.M.Log("一般过账设置", $"{bus} × {prod}", "直接成本应用科目", gl.M.Code(g.DirectCostAppliedAccountId), null);
                g.DirectCostAppliedAccountId = 0;
            }
            else try { GlOps.PutGeneralSetup(gl.M, new(bus, prod, DirectCostApplied: code)); }
            catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException("directCostAppliedAccount", e.Message); }
        }
        return (object)InventorySetupOut(gl);
    });

    // ---------- 调整成本 - 商品分录 ----------

    /// The item filter of a request page: item numbers separated by | or , (BC filter syntax, simplified), and the item category.
    static HashSet<int>? ItemFilter(GlBook gl, RunReq r)
    {
        HashSet<int>? set = null;
        if (r.Params.Str("itemNoFilter") is { Length: > 0 } f)
            set = f.Split('|', ',', '，').Select(x => x.Trim()).Where(x => x != "").Select(x =>
            {
                try { return GlOps.FindItem(gl.M, x).Id; }
                catch (ArgumentException e) { throw new UiFieldException("itemNoFilter", e.Message); }
            }).ToHashSet();
        if (r.Params.Str("itemCategoryFilter") is { Length: > 0 } c)
        {
            if (gl.M.Categories.All(x => x.Code != c)) throw new UiFieldException("itemCategoryFilter", $"没有商品类别 {c}");
            // BC: an item category filter takes the category and its children.
            var cats = new HashSet<string> { c };
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var x in gl.M.Categories) if (x.Parent is { } p && cats.Contains(p) && cats.Add(x.Code)) grew = true;
            }
            var inCat = gl.M.Items.Where(i => i.Category != null && cats.Contains(i.Category)).Select(i => i.Id).ToHashSet();
            set = set == null ? inCat : set.Where(inCat.Contains).ToHashSet();
        }
        return set;
    }

    static object AdjustCostRun(GlBook gl, RunReq r)
    {
        var items = ItemFilter(gl, r);
        if (items is { Count: 0 }) throw new ArgumentException("筛选后没有商品：商品编号筛选和商品类别筛选没有交集");
        var queued = gl.CostQueue.Count;
        var n = gl.AdjustCost(items);
        var deferred = gl.CostQueue.Skip(queued).ToList();
        var msg = n == 0 ? "所有商品的成本都已调整，没有要追加的价值分录" : $"已调整成本：追加 {n} 条调整价值分录" +
            (deferred.Count > 0 ? $"；自动成本过账关闭，它们的总账分录在「过账值分录到总账」里等「过账存货成本到总账」" : "，并已记总账");
        return new UiWriteFx.Result(msg)
        {
            Open = n == 0 ? null : new { page = "inv.value-entries", @params = new Dictionary<string, string> { ["kind"] = "adjustment" } }
        };
    }

    /// Preview: the G/L lines that wait for 过账存货成本到总账 (自动成本过账 off), per value entry.
    public static List<object> DeferredTables(GlBook gl, List<PostValueEntryToGl> queued)
    {
        if (queued.Count == 0) return [];
        var m = gl.M;
        var rows = queued.SelectMany(q => q.Lines.Select(l => new Dictionary<string, object?>
        {
            ["valueEntryNo"] = q.ValueEntryNo, ["date"] = D(l.Date), ["doc"] = l.DocNo, ["accountCode"] = m.Acc(l.AccountId)?.Code, ["accountName"] = m.Acc(l.AccountId)?.Name,
            ["memo"] = l.Memo, ["debit"] = l.Debit, ["credit"] = l.Credit
        })).ToList();
        return [new
        {
            title = "待过账到总账（自动成本过账关闭）",
            columns = new object[] { C("valueEntryNo", "价值分录编号", "int"), C("date", "过账日期", "date"), C("doc", "单据编号", "code"), C("accountCode", "科目编号", "code"),
                C("accountName", "科目名称", "text"), C("memo", "说明", "text"), C("debit", "借方金额", "money"), C("credit", "贷方金额", "money") },
            rows
        }];
    }

    static object C(string key, string title, string kind) => new { key, title, kind };

    // ---------- 过账存货成本到总账 ----------

    static object PostInventoryCostRun(GlBook gl, RunReq r)
    {
        var method = r.Params.Str("postMethod") ?? "perEntry";
        var perGroup = method switch
        {
            "perPostingGroup" or "按过账组" => true, "perEntry" or "按分录" or "" => false,
            _ => throw new UiFieldException("postMethod", $"过账方法看不懂：{method}（按分录 / 按过账组）")
        };
        var items = ItemFilter(gl, r);
        var to = r.Params.Date("postingDateTo");
        var todo = gl.CostQueue.Where(q => (items == null || items.Contains(q.ItemId)) && (to == null || q.PostingDate <= to)).ToList();
        var res = gl.PostInventoryCostToGl(perGroup, r.Params.Str("documentNo"), items, to);
        // The test report (BC prints it when 过账 is not ticked): the value entries this run posts and what each posts.
        return new UiWriteFx.Result(res.Message, g =>
        {
            var m = g.M;
            var rows = todo.Select(q =>
            {
                var v = g.Values[q.ValueEntryNo - 1];
                return new Dictionary<string, object?>
                {
                    ["valueEntryNo"] = q.ValueEntryNo, ["date"] = D(q.PostingDate), ["doc"] = v.DocNo, ["itemNo"] = m.ItemById(q.ItemId)?.No,
                    ["entryType"] = v.IsAdjustment ? "调整" : v.EntryType.Text(), ["actual"] = v.ActualAmount, ["expected"] = v.ExpectedPostedToGl,
                    ["accounts"] = string.Join("，", q.Lines.Select(l => $"{m.Acc(l.AccountId)?.Code} {(l.Debit - l.Credit >= 0 ? "借" : "贷")} {Math.Abs(l.Debit - l.Credit):N2}"))
                };
            }).ToList();
            return [new
            {
                title = "过账的价值分录（测试报表）",
                columns = new object[] { C("valueEntryNo", "价值分录编号", "int"), C("date", "过账日期", "date"), C("doc", "单据编号", "code"), C("itemNo", "商品编号", "code"),
                    C("entryType", "分录类型", "status"), C("actual", "成本金额（实际）", "money"), C("expected", "预期成本（过账到总账）", "money"), C("accounts", "总账科目", "text") },
                rows
            }];
        })
        {
            Open = new { page = "gl.registers", @params = new Dictionary<string, string>() }
        };
    }
}
