namespace Ledgerline.Prototypes.GeneralLedger;

/// The item list's filters (search box, category tree, filter pane), as one object that saved views store.
public class ItemFilter
{
    public string? Search { get; set; }
    public string? Category { get; set; }
    public string? Type { get; set; }
    /// any / none / blocked / sales / purchase
    public string? Blocked { get; set; }
    public bool? HasStock { get; set; }
    public string? Costing { get; set; }
    public string? GenProd { get; set; }
    public string? InvGroup { get; set; }
    public string? VatProd { get; set; }

    public static string BlockText(Item i) =>
        i.Blocked ? "冻结" : i.SalesBlocked && i.PurchaseBlocked ? "销售、采购冻结" : i.SalesBlocked ? "销售冻结" : i.PurchaseBlocked ? "采购冻结" : "否";

    public static ItemFilter From(Dictionary<string, string>? d)
    {
        string? G(string k) => d != null && d.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        return new ItemFilter
        {
            Search = G("search"), Category = G("category"), Type = G("type"), Blocked = G("blocked"),
            HasStock = G("hasStock") is { } h ? h is "true" or "是" : null,
            Costing = G("costing"), GenProd = G("genProd"), InvGroup = G("invGroup"), VatProd = G("vatProd")
        };
    }

    static bool Is(string? filter, string value) => filter == null || filter == value;

    public List<Item> Apply(GlBook gl)
    {
        var cats = Category == null ? null : gl.M.CategoryAndBelow(Category);
        var s = Search?.Trim();
        return gl.M.Items.Where(i =>
            (string.IsNullOrEmpty(s) || i.No.Contains(s, StringComparison.OrdinalIgnoreCase) || i.Name.Contains(s, StringComparison.OrdinalIgnoreCase)) &&
            (cats == null || (i.Category != null && cats.Contains(i.Category))) &&
            (Type == null || i.Type.Text() == Type) &&
            (Blocked == null || Blocked switch
            {
                "any" => i.Blocked || i.SalesBlocked || i.PurchaseBlocked,
                "none" => !(i.Blocked || i.SalesBlocked || i.PurchaseBlocked),
                "blocked" => i.Blocked, "sales" => i.SalesBlocked, "purchase" => i.PurchaseBlocked,
                _ => true
            }) &&
            (HasStock == null || (gl.ItemQty(i.Id) > 0) == HasStock) &&
            (Costing == null || i.Costing.Text() == Costing) &&
            Is(GenProd, i.GenProd) && Is(InvGroup, i.InvGroup) && Is(VatProd, i.VatProd)).ToList();
    }
}
