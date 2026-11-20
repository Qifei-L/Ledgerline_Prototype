using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// The demo book that POST /api/reset loads: three fiscal years (2024 and 2025 closed, 2026 open).
/// Change it freely; it only calls the same operations as the API.
public static class DemoBook
{
    static DateTime D(int y, int m, int d) => new(y, m, d);
    static LineReq L(string item, decimal qty, decimal price = 0) => new(item, qty, price, null, null, 0, 0, null);
    static LineReq J(string acc, decimal debit, decimal credit, string memo, List<AllocReq>? alloc = null) =>
        new(null, 0, 0, null, acc, debit, credit, memo, Allocations: alloc);

    public static void Load(GlBook gl)
    {
        Master(gl);
        gl.AllowFrom = D(2024, 1, 1);
        gl.AllowTo = D(2026, 12, 31);

        // ---------- 2024 ----------
        Year(gl, 2024, 0m);
        gl.AdjustCost();
        gl.CloseYear(2024, gl.RetainedEarningsId);
        gl.AllowFrom = D(2025, 1, 1);

        // ---------- 2025 ----------
        Year(gl, 2025, 100m);
        // Late in December: sell silver, then enter a purchase dated before the sale.
        // Adjust Cost is NOT run before the year is closed, so the sale's cost difference is still pending.
        GlOps.Post(gl, new("sale", D(2025, 12, 5), "华东机械", "主仓库", null, [L("白银锭", 800, 7.5m)]));
        GlOps.Post(gl, new("purchase", D(2025, 12, 1), "上海钢材供应", "主仓库", null, [L("白银锭", 1000, 6.5m)]));
        gl.CloseYear(2025, gl.RetainedEarningsId);
        gl.AllowFrom = D(2026, 1, 1);

        // A 2025 invoice found in 2026: refused, because 2025 is outside the allowed posting period.
        try { GlOps.Post(gl, new("purchase", D(2025, 12, 28), "上海钢材供应", "主仓库", null, [L("精密轴承", 10, 80)])); }
        catch (ArgumentException e) { gl.Notes.Add($"2026 年补录一张 2025-12-28 的采购发票：被拒绝（{e.Message}）。"); }

        // Adjust Cost now: the 2025-12-05 sale's difference lands on the first allowed date, 2026-01-01.
        var before = gl.Values.Count;
        gl.AdjustCost();
        var adj = gl.Values.Skip(before).FirstOrDefault(v => v.ValuationDate.Year == 2025);
        if (adj != null) gl.Notes.Add($"2025-12-05 那笔白银销售的成本差额 {adj.Amount:N2}，2026 年调整成本时记在 {adj.Date:yyyy-MM-dd}（2025 年已关账）。");

        // ---------- 2026 ----------
        for (var m = 1; m <= 10; m++) gl.RunRecurring(D(2026, m, 1));
        Year2026(gl);
        gl.AllowFrom = D(2026, 11, 1);
        gl.AllowTo = D(2026, 12, 31);
        gl.Notes.Add("2024、2025 年已结转损益（C 日期 12-31），2026 年还没结。允许过账期间 2026-11-01 ~ 2026-12-31。");
    }

    static void Master(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new("主仓库"));
        GlOps.AddLocation(m, new("寄售仓"));
        GlOps.AddContact(m, new("华东机械", "国内", "国内一般"));
        GlOps.AddContact(m, new("Pacific Trading", "出口", "出口"));
        GlOps.AddContact(m, new("上海钢材供应", "国内", "国内一般"));
        GlOps.SetDefaultDims(gl, new("contact", "华东机械", "销售部", "项目A"));
        GlOps.SetDefaultDims(gl, new("contact", "Pacific Trading", "销售部", "项目B"));
        GlOps.SetDefaultDims(gl, new("contact", "上海钢材供应", "采购部", null));

        GlOps.PutBucket(m, new("posting", "一般存货", null, null, null, null, null, null, null, [new("出口", "600102", null, null, null, null, null)]));
        GlOps.PutBucket(m, new("inventory", "库存商品", null, null, null, null, null, null, null, [new("寄售仓", null, null, null, null, "1406", null)]));
        GlOps.PutBucket(m, new("tax", "一般 13%", null, null, null, null, null, null, null, [new("出口", null, null, null, null, null, "EXP0")]));
        GlOps.PutBucket(m, new("posting", "钢材", null, "600103", "640103", "1401", "1901", null, null, [new("出口", "600102", null, null, null, null, null)]));
        GlOps.PutBucket(m, new("inventory", "原材料", null, null, null, null, null, "1403", null, [new("寄售仓", null, null, null, null, "1406", null)]));
        GlOps.PutBucket(m, new("costing", "贵金属先进先出", "fifo", null, null, null, null, null, null, null));

        GlOps.AddItem(m, new("热轧钢板", "吨", "钢材", new(null, "钢材", "原材料", null)));
        GlOps.AddItem(m, new("白银锭", "克", "贵金属", new("贵金属先进先出", null, "原材料", null)));
        GlOps.AddItem(m, new("精密轴承", "件", "成品", null));
        GlOps.SetDefaultDims(gl, new("item", "热轧钢板", null, "项目A"));
        GlOps.SetDefaultDims(gl, new("account", "6602", "管理部", null));

        // Monthly office rent, allocated 60% 销售部 / 40% 管理部
        GlOps.AddRecurring(gl, new("办公室租金", "6602", "2241", 1500, Allocations: [new("6602", 60, "销售部", null), new("6602", 40, "管理部", null)]));
    }

    /// A small, ordinary year: about 25 documents. Prices move a little each year.
    static void Year(GlBook gl, int y, decimal up)
    {
        for (var m = 1; m <= 12; m++) gl.RunRecurring(D(y, m, 1));
        GlOps.Post(gl, new("purchase", D(y, 1, 10), "上海钢材供应", "主仓库", null, [L("热轧钢板", 20, 4000 + up)]));
        GlOps.Post(gl, new("purchase", D(y, 1, 12), "上海钢材供应", "主仓库", null, [L("精密轴承", 200, 78)]));
        GlOps.Post(gl, new("purchase", D(y, 1, 15), "上海钢材供应", "主仓库", null, [L("白银锭", 3000, 5.5m + up / 1000)]));
        GlOps.Post(gl, new("sale", D(y, 3, 20), "华东机械", "主仓库", null, [L("热轧钢板", 8, 5600 + up)]));
        GlOps.Post(gl, new("sale", D(y, 4, 15), "华东机械", "主仓库", null, [L("精密轴承", 60, 140)]));
        GlOps.Post(gl, new("sale", D(y, 5, 10), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7m)]));
        GlOps.Post(gl, new("adjustment", D(y, 6, 30), null, "主仓库", null, [L("精密轴承", -2)]));
        GlOps.Post(gl, new("purchase", D(y, 7, 5), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4100 + up)]));
        GlOps.Post(gl, new("sale", D(y, 8, 20), "Pacific Trading", "主仓库", null, [L("热轧钢板", 10, 5800 + up)]));
        GlOps.Post(gl, new("transfer", D(y, 9, 10), null, "主仓库", "寄售仓", [L("精密轴承", 20)]));
        GlOps.Post(gl, new("sale", D(y, 10, 15), "华东机械", "寄售仓", null, [L("精密轴承", 15, 145)]));
        GlOps.Post(gl, new("manual", D(y, 11, 10), null, null, null,
        [
            J("6602", 3600, 0, "电费", [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            J("1002", 0, 3600, "电费")
        ]));
        var dup = GlOps.Post(gl, new("manual", D(y, 11, 20), null, null, null, [J("6602", 450, 0, "重复录入的快递费"), J("1002", 0, 450, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No);
    }

    /// 2026 so far: the November story (backdated bill, wrong invoice, transfers, silver sold before bought, reversals, budget).
    static void Year2026(GlBook gl)
    {
        GlOps.Post(gl, new("purchase", D(2026, 11, 2), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4200)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 1), "上海钢材供应", "主仓库", null, [L("精密轴承", 100, 80)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 20), "华东机械", "主仓库", null, [L("热轧钢板", 5, 5000)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 8), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4500)]));   // entered late, dated early
        gl.AdjustCost();
        GlOps.Post(gl, new("transfer", D(2026, 11, 9), null, "主仓库", "寄售仓", [L("精密轴承", 10)]));
        var wrong = GlOps.Post(gl, new("sale", D(2026, 11, 12), "华东机械", "主仓库", null, [L("精密轴承", 50, 160)]));
        GlOps.Reverse(gl, wrong.No, new(D(2026, 11, 14)));
        GlOps.Post(gl, new("sale", D(2026, 11, 14), "华东机械", "主仓库", null, [L("精密轴承", 50, 150)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 5), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7.2m)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 3), "上海钢材供应", "主仓库", null, [L("白银锭", 2000, 5.8m)]));   // left for Adjust Cost
        gl.RunRecurring(D(2026, 11, 1));
        GlOps.Post(gl, new("manual", D(2026, 11, 10), null, null, null,
        [
            J("6602", 3000, 0, "电费", [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            J("1002", 0, 3000, "电费")
        ]));
        var dup = GlOps.Post(gl, new("manual", D(2026, 11, 12), null, null, null, [J("6602", 500, 0, "重复录入的快递费"), J("1002", 0, 500, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No);
        var batch = GlOps.Post(gl, new("manual", D(2026, 11, 13), null, null, null, [J("6602", 800, 0, "错误的批次"), J("2241", 0, 800, "错误的批次")]));
        gl.ReverseRegister(batch.RegisterNo);
        foreach (var (acc, amt) in new[] { ("6602", 5000m), ("600101", 10000m), ("600103", 30000m), ("640103", 25000m), ("640101", 6000m) })
            for (var m = 1; m <= 12; m++)
                GlOps.SetBudget(gl, new(acc, $"2026-{m:00}", amt));
    }
}
