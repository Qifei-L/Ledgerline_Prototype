using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// 库位 demo data for a fresh CN book (Warehouse.cs): a new location 立体仓 with 库位强制 and bins A-01 … A-03 (A-01 the default bin),
/// its inventory posting setup copied from 主仓库. It has no stock yet, so every demo posting stays as it was; books saved before bins
/// get nothing.
public static class WarehouseDemo
{
    public const string Location = "立体仓";

    public static void Seed(GlBook gl)
    {
        var m = gl.M;
        if (m.Locations.Any(l => l.Name == Location) || m.Locations.FirstOrDefault(l => l.Name == "主仓库") is not { } main) return;
        var loc = GlOps.AddLocation(m, new(Location));
        foreach (var s in m.InventorySetups.Where(s => s.Location == main.Name).ToList())
            m.InventorySetups.Add(new InventorySetup
            {
                Location = loc.Name, InvGroup = s.InvGroup, InventoryAccountId = s.InventoryAccountId, InterimAccountId = s.InterimAccountId,
                PurchVarianceAccountId = s.PurchVarianceAccountId, MaterialVarianceAccountId = s.MaterialVarianceAccountId
            });
        gl.SetBinMandatory(loc, true);
        foreach (var (code, desc) in new[] { ("A-01", "A 区 1 层（收货）"), ("A-02", "A 区 2 层"), ("A-03", "A 区 3 层") }) gl.AddBin(loc, code, desc);
        gl.SetLocationDefaultBin(loc, "A-01");
    }
}
