using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// 补货计划 setup for a fresh book (Planning.cs): reordering policies and vendors on the stock items.
public static class PlanningDemo
{
    public static void Seed(GlBook gl)
    {
        var m = gl.M;
        int Vendor(string name) => m.Contacts.FirstOrDefault(c => c.IsVendor && c.Name == name)?.Id ?? 0;
        // 水泥: 固定再订购数量 — below 100 吨 order 150, keep 20 as safety stock; a week from order to receipt.
        if (m.ItemByName("水泥") is { } cement)
            cement.Planning = new PlanningParams
            {
                Policy = ReorderingPolicy.FixedReorderQty, ReorderPoint = 100, ReorderQty = 150, SafetyStock = 20, LeadTime = "7D", VendorId = Vendor("Golden Cement Co., Ltd.")
            };
        // 新鲜蔬菜: 最大数量 — at or below 200 公斤, fill up to 1,000 in multiples of 50; two days.
        if (m.ItemByName("新鲜蔬菜") is { } veg)
            veg.Planning = new PlanningParams
            {
                Policy = ReorderingPolicy.MaximumQty, ReorderPoint = 200, MaxInventory = 1000, OrderMultiple = 50, LeadTime = "2D", VendorId = Vendor("Kampot Farm")
            };
        // 进口钢卷: 批对批 — imported from Thailand, one month; keeps 10 吨 safety stock.
        if (m.ItemByName("进口钢卷") is { } coil)
            coil.Planning = new PlanningParams
            {
                Policy = ReorderingPolicy.LotForLot, SafetyStock = 10, LeadTime = "1M", VendorId = Vendor("Siam Steel Coil Co., Ltd.")
            };
    }
}
