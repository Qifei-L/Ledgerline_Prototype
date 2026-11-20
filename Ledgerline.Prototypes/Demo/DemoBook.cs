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
        // Close the first half of November. The silver sale's cost is left for Adjust Cost:
        // its date (11-05) is closed now, so the adjustment will land on 11-16.
        GlOps.SetPeriod(gl, new(D("11-16"), null));
    }
}
