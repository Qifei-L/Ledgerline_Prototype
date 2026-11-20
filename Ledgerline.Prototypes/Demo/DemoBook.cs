using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// The demo book that POST /api/reset loads. Change it freely; it only calls the same operations as the API.
public static class DemoBook
{
    static DateTime D(string mmdd) => DateTime.Parse("2026-" + mmdd);
    static LineReq L(string item, decimal qty, decimal price = 0) => new(item, qty, price, null, null, 0, 0, null);

    public static void Load(GlBook gl)
    {
        // Warehouses, customers and a supplier
        GlOps.AddLocation(gl.M, new("主仓库"));
        GlOps.AddLocation(gl.M, new("寄售仓"));
        GlOps.AddContact(gl.M, new("华东机械", "国内", "国内一般"));
        GlOps.AddContact(gl.M, new("Pacific Trading", "出口", "出口"));
        GlOps.AddContact(gl.M, new("上海钢材供应", "国内", "国内一般"));

        // Default dimensions (部门 / 项目): contact first, then item, then account
        GlOps.SetDefaultDims(gl, new("contact", "华东机械", "销售部", "项目A"));
        GlOps.SetDefaultDims(gl, new("contact", "Pacific Trading", "销售部", "项目B"));
        GlOps.SetDefaultDims(gl, new("contact", "上海钢材供应", "采购部", null));

        // Starter buckets get their export / consignment cells; specific buckets for steel and precious metal
        GlOps.PutBucket(gl.M, new("posting", "一般存货", null, null, null, null, null, null, null, [new("出口", "600102", null, null, null, null, null)]));
        GlOps.PutBucket(gl.M, new("inventory", "库存商品", null, null, null, null, null, null, null, [new("寄售仓", null, null, null, null, "1406", null)]));
        GlOps.PutBucket(gl.M, new("tax", "一般 13%", null, null, null, null, null, null, null, [new("出口", null, null, null, null, null, "EXP0")]));
        GlOps.PutBucket(gl.M, new("posting", "钢材", null, "600103", "640103", "1401", "1901", null, null, [new("出口", "600102", null, null, null, null, null)]));
        GlOps.PutBucket(gl.M, new("inventory", "原材料", null, null, null, null, null, "1403", null, [new("寄售仓", null, null, null, null, "1406", null)]));
        GlOps.PutBucket(gl.M, new("costing", "贵金属先进先出", "fifo", null, null, null, null, null, null, null));

        // Items in different buckets
        GlOps.AddItem(gl.M, new("热轧钢板", "吨", "钢材", new(null, "钢材", "原材料", null)));
        GlOps.AddItem(gl.M, new("白银锭", "克", "贵金属", new("贵金属先进先出", null, "原材料", null)));
        GlOps.AddItem(gl.M, new("精密轴承", "件", "成品", null));
        GlOps.SetDefaultDims(gl, new("item", "热轧钢板", null, "项目A"));
        GlOps.SetDefaultDims(gl, new("account", "6602", "管理部", null));

        // Postings
        GlOps.Post(gl, new("purchase", D("11-02"), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4200)]));
        GlOps.Post(gl, new("purchase", D("11-01"), "上海钢材供应", "主仓库", null, [L("精密轴承", 100, 80)]));
        GlOps.Post(gl, new("sale", D("11-20"), "华东机械", "主仓库", null, [L("热轧钢板", 5, 5000)]));
        GlOps.Post(gl, new("purchase", D("11-08"), "上海钢材供应", "主仓库", null, [L("热轧钢板", 10, 4500)]));   // entered late, dated early
        gl.AdjustCost();
        GlOps.Post(gl, new("transfer", D("11-09"), null, "主仓库", "寄售仓", [L("精密轴承", 10)]));
        var wrong = GlOps.Post(gl, new("sale", D("11-12"), "华东机械", "主仓库", null, [L("精密轴承", 50, 160)]));
        GlOps.Reverse(gl, wrong.No, new(D("11-14")));
        GlOps.Post(gl, new("sale", D("11-14"), "华东机械", "主仓库", null, [L("精密轴承", 50, 150)]));
        GlOps.Post(gl, new("sale", D("11-05"), "Pacific Trading", "主仓库", null, [L("白银锭", 1000, 7.2m)]));  // sold before bought
        GlOps.Post(gl, new("purchase", D("11-03"), "上海钢材供应", "主仓库", null, [L("白银锭", 2000, 5.8m)]));

        // Recurring journal: monthly office rent, allocated 60% 销售部 / 40% 管理部; run for November
        GlOps.AddRecurring(gl, new("办公室租金", "6602", "2241", 10000, Allocations: [new("6602", 60, "销售部", null), new("6602", 40, "管理部", null)]));
        gl.RunRecurring(D("11-01"));

        // Allocation on a journal line: electricity split across three departments
        GlOps.Post(gl, new("manual", D("11-10"), null, null, null,
        [
            new(null, 0, 0, null, "6602", 3000, 0, "电费", Allocations: [new("6602", 50, "销售部", null), new("6602", 30, "采购部", null), new("6602", 20, "管理部", null)]),
            new(null, 0, 0, null, "1002", 0, 3000, "电费")
        ]));

        // A journal entered twice: reverse its transaction
        var dup = GlOps.Post(gl, new("manual", D("11-12"), null, null, null,
            [new(null, 0, 0, null, "6602", 500, 0, "重复录入的快递费"), new(null, 0, 0, null, "1002", 0, 500, "重复录入的快递费")]));
        gl.ReverseTransaction(gl.Entries.First(e => e.DocId == dup.Id).No);

        // A wrong batch: reverse the whole G/L register
        var batch = GlOps.Post(gl, new("manual", D("11-13"), null, null, null,
            [new(null, 0, 0, null, "6602", 800, 0, "错误的批次"), new(null, 0, 0, null, "2241", 0, 800, "错误的批次")]));
        gl.ReverseRegister(batch.RegisterNo);

        // Budget for October and November
        foreach (var (acc, amt) in new[] { ("6602", 12000m), ("600101", 10000m), ("600103", 30000m), ("640103", 25000m), ("640101", 6000m) })
        {
            GlOps.SetBudget(gl, new(acc, "2026-10", amt));
            GlOps.SetBudget(gl, new(acc, "2026-11", amt));
        }

        // Year-end close (demo: closes 2026 on C2026-12-31 into 4104 未分配利润)
        GlOps.SetPeriod(gl, new(null, D("12-31")));
        gl.CloseYear(2026, gl.RetainedEarningsId);

        // Close the first half of November. The silver sale's cost is left for Adjust Cost:
        // its date (11-05) is closed now, so the adjustment will land on 11-16.
        GlOps.SetPeriod(gl, new(D("11-16"), null));
    }
}
