using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// 补货计划 demo data for a fresh CN book (Planning.cs): three items with a reordering policy and a vendor, and a stockkeeping unit
/// that replenishes 寄售仓 from 主仓库 by transfer. Books saved before planning existed get nothing (planning stays unset).
public static class PlanningDemo
{
    public static void Seed(GlBook gl)
    {
        var m = gl.M;
        int Vendor(string name) => m.Contacts.FirstOrDefault(c => c.IsVendor && c.Name == name)?.Id ?? 0;
        Item? Item(string name) => m.ItemByName(name);
        // 精密轴承: 固定再订购数量 — below 300 order 200 (in multiples), keep 50 as safety stock; lead time from the vendor card (7D).
        if (Item("精密轴承") is { } bearing)
        {
            bearing.Planning = new PlanningParams
            {
                Policy = ReorderingPolicy.FixedReorderQty, ReorderPoint = 300, ReorderQty = 200, SafetyStock = 50, VendorId = Vendor("上海钢材供应")
            };
            // 寄售仓 is filled up to 40 by transfers from 主仓库 (库存单位).
            if (m.Locations.FirstOrDefault(l => l.Name == "寄售仓") is { } consign && m.Locations.FirstOrDefault(l => l.Name == "主仓库") is { } main)
                gl.Plan.Skus.Add(new StockkeepingUnit
                {
                    ItemId = bearing.Id, LocationId = consign.Id, Replenishment = ReplenishmentSystem.Transfer, TransferFromId = main.Id,
                    Policy = ReorderingPolicy.MaximumQty, ReorderPoint = 20, MaxInventory = 40, LeadTime = "2D"
                });
        }
        // 镀锌钢管: 最大数量 — at or below 20 吨, fill up to 50 吨 in multiples of 5 吨; 10 days from order to receipt.
        if (Item("镀锌钢管") is { } pipe)
            pipe.Planning = new PlanningParams
            {
                Policy = ReorderingPolicy.MaximumQty, ReorderPoint = 20, MaxInventory = 50, OrderMultiple = 5, LeadTime = "10D", VendorId = Vendor("上海钢材供应")
            };
        // 进口不锈钢板: 批对批 — no sales demand in the prototype, so it only keeps the 20 吨 safety stock; imported, one month.
        if (Item("进口不锈钢板") is { } steel)
            steel.Planning = new PlanningParams
            {
                Policy = ReorderingPolicy.LotForLot, SafetyStock = 20, LeadTime = "1M", VendorId = Vendor("Overseas Steel Mill Ltd.")
            };
    }
}
