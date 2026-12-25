using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.SupplyChain;

public sealed class SupplyChainNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules =>
    [
        new("Inventory", "Inventory", "/supply/inventory/items", Order: 50),
    ];

    public IEnumerable<NavPageItem> Pages =>
    [
        new("sc.items", "Inventory", "Ledgers & Master", "Items", "/supply/inventory/items", Icons.Material.Outlined.Inventory2, "items products sku 物料 商品"),
        new("sc.locations", "Inventory", "Ledgers & Master", "Locations", "/supply/inventory/locations", Icons.Material.Outlined.Place, "locations stock 仓库 地点"),
        new("sc.entries", "Inventory", "Ledgers & Master", "Item Ledger", "/supply/inventory/entries", Icons.Material.Outlined.ListAlt, "item ledger stock entries 库存台账 库存明细"),
        new("sc.values", "Inventory", "Ledgers & Master", "Value Entries", "/supply/inventory/values", Icons.Material.Outlined.AttachMoney, "value entries inventory cost 价值分录 成本明细"),
        new("sc.landedcost", "Inventory", "Ledgers & Master", "Landed Cost Allocation", "/supply/inventory/landed-cost", Icons.Material.Outlined.CallSplit, "landed cost freight customs duty allocation 费用分配 运费 关税 分摊"),

        new("sc.posting", "Inventory", "Setup & Tools", "Inventory Posting Setup", "/supply/inventory/posting-groups", Icons.Material.Outlined.Tune, "inventory posting group setup 库存过账组"),
        new("sc.categories", "Inventory", "Setup & Tools", "Categories & Variants", "/supply/inventory/categories", Icons.Material.Outlined.Category, "item category variants attributes 分类 变体"),
        new("sc.lots", "Inventory", "Setup & Tools", "Lots & Counting", "/supply/inventory/lots", Icons.Material.Outlined.QrCode2, "lots counting periods 批次 盘点期间"),
    ];
}
