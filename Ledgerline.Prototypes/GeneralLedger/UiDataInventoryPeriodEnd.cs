namespace Ledgerline.Prototypes.GeneralLedger;

/// Sources of the period-end inventory cost flow (InventoryPosting.cs; writes and runs: UiWriteInventoryPeriodEnd.cs):
///   inventory-setup                           存货设置 (Inventory Setup): 自动成本过账, 预期成本过账到总账, 自动调整成本, and the
///                                             general posting setup's 采购科目 / 直接成本应用科目 / 存货应计科目（暂估） of the item rows
///   post-value-entry-to-gl?item=              过账值分录到总账 (Post Value Entry to G/L, table 5811): value entries waiting for the batch
///   inventory-gl-reconciliation?from=&to=&item=&location=   存货 - 总账对账 (Inventory - G/L Reconciliation, page 5845)
public static partial class UiData
{
    public static void RegisterInventoryPeriodEnd()
    {
        Sources["inventory-setup"] = (gl, q) => InventorySetupOut(gl);
        Sources["post-value-entry-to-gl"] = PostValueEntryToGlRows;
        Sources["inventory-gl-reconciliation"] = Reconciliation;
    }

    static string YesNoOf(bool b) => b ? "是" : "否";

    // ---------- 存货设置 ----------

    static Row InventorySetupOut(GlBook gl)
    {
        var m = gl.M;
        var s = m.InvSetup;
        string? Acc(int id) => id == 0 ? null : m.Code(id);
        string? Name(int id) => id == 0 ? null : m.Acc(id)?.Name;
        var lines = m.GeneralSetups.Where(g => g.CogsAccountId != 0 || g.DirectCostAppliedAccountId != 0)
            .OrderBy(g => g.GenBus, StringComparer.Ordinal).ThenBy(g => g.GenProd, StringComparer.Ordinal)
            .Select(g => R(("genBus", g.GenBus), ("genProd", g.GenProd), ("purchaseAccount", Acc(g.PurchaseAccountId)), ("purchaseAccountName", Name(g.PurchaseAccountId)),
                ("directCostAppliedAccount", Acc(g.DirectCostAppliedAccountId)), ("directCostAppliedAccountName", Name(g.DirectCostAppliedAccountId)),
                ("invtAccrualInterimAccount", Acc(g.InvtAccrualInterimAccountId)), ("cogsAccount", Acc(g.CogsAccountId)), ("invAdjAccount", Acc(g.InvAdjAccountId)))).ToList();
        var rec = R(("automaticCostPosting", YesNoOf(s.AutoCostPosting)), ("expectedCostPostingToGl", YesNoOf(s.ExpectedCostPostingToGl)),
            ("automaticCostAdjustment", s.AutoAdjust.Text()), ("averageCostCalcType", "商品"), ("averageCostPeriod", "天"),
            ("pendingValueEntries", gl.CostQueue.Count), ("pendingAdjustments", gl.PendingAdjustments().Count), ("workDate", D(gl.WorkDate)));
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    // ---------- 过账值分录到总账 ----------

    static object PostValueEntryToGlRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        var rows = gl.CostQueue.Where(x => item == null || x.ItemId == item.Id).OrderBy(x => x.ValueEntryNo).Select(x =>
        {
            var v = gl.Values[x.ValueEntryNo - 1];
            var it = m.ItemById(x.ItemId);
            return R(("valueEntryNo", x.ValueEntryNo), ("itemNo", it?.No), ("description", it?.Name), ("postingDate", D(x.PostingDate)),
                ("documentNo", v.DocNo), ("entryType", v.EntryType.Text()), ("adjustment", YesNoOf(v.IsAdjustment)),
                ("costAmountActual", v.ActualAmount), ("costAmountExpected", v.ExpectedAmount),
                ("toPost", x.Lines.Where(l => l.Debit - l.Credit > 0).Sum(l => l.Debit - l.Credit)),
                ("accounts", string.Join("，", x.Lines.Select(l => $"{m.Acc(l.AccountId)?.Code} {(l.Debit - l.Credit >= 0 ? "借" : "贷")} {Math.Abs(l.Debit - l.Credit):N2}"))));
        });
        return List(rows, q, ["itemNo", "description", "documentNo"], "costAmountActual", "costAmountExpected", "toPost");
    }

    // ---------- 存货 - 总账对账 ----------

    static object Reconciliation(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        var loc = Str(q, "location") is { } ln ? gl.M.Locations.FirstOrDefault(l => l.Name == ln) ?? throw new ArgumentException($"没有地点 {ln}") : null;
        var list = gl.InventoryGlReconciliation(from, to, item == null ? null : [item.Id], loc?.Id);
        var rows = list.Select(r => R(("key", r.Key), ("title", r.Title), ("bcName", r.En), ("inventory", r.Inventory), ("gl", r.Gl), ("difference", r.Difference),
            ("warning", r.Warning == "" ? "" : "警告"), ("warningText", r.Warning), ("isTotal", r.Key == "total"),
            ("accounts", string.Join("，", r.Accounts.Select(a => gl.M.Acc(a)?.Code))), ("accountFilter", string.Join("|", r.Accounts.Select(a => gl.M.Acc(a)?.Code))),
            ("reconRow", r.Key == "total" ? null : r.Key), ("from", D(from)), ("to", D(to)), ("item", item?.No), ("location", loc?.Name))).ToList();
        return R(("total", rows.Count), ("rows", rows), ("totals", R()));
    }
}
