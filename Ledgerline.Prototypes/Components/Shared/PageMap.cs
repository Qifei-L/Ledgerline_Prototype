namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, path, Chinese name, BC English name, what it lists.
public record PageInfo(string Module, string Path, string Name, string En, string What, string? Group = null);

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    public static readonly string[] Modules = ["总账", "存货", "设置"];

    public static readonly List<PageInfo> All =
    [
        new("总账", "/gl/coa", "科目表", "Chart of Accounts", "每个科目一行，带本期发生额和余额；点金额看分录"),
        new("总账", "/gl/entries", "总账分录", "General Ledger Entries", "每条总账分录一行，可按科目、日期、单据、维度筛选"),
        new("总账", "/gl/registers", "过账记录", "G/L Registers", "每过一次账一行，记分录号范围"),
        new("总账", "/gl", "已过账单据", "Posted Documents", "每张已过账的单据一行"),
        new("总账", "/gl/tb", "试算平衡", "Trial Balance", "每个有余额的科目一行，截至某日"),
        new("总账", "/gl/income", "利润表", "Income Statement", "某一年的收入、成本、费用和净利润（不含结转分录）"),
        new("总账", "/gl/balance", "资产负债表", "Balance Sheet", "截至某日的资产、负债和所有者权益（含结转分录）"),
        new("总账", "/gl/navigate", "查找分录", "Find Entries", "一张单据在各个账里的分录条数"),
        new("总账", "/gl/budget", "预算", "G/L Budget", "每个有预算的科目一行，预算对实际"),
        new("总账", "/gl/recurring", "定期日记账", "Recurring General Journal", "每条定期分录一行，含分摊和运行记录"),
        new("总账", "/gl/close", "结转损益", "Close Income Statement", "年末结转的过账记录和分录"),
        new("存货", "/gl/items", "商品", "Items", "每个商品一行，带数量、价值和存货科目"),
        new("存货", "/gl/ile", "商品分类账", "Item Ledger Entries", "每次数量进出一行"),
        new("存货", "/gl/values", "价值分录", "Value Entries", "每笔成本金额一行，含调整"),
        new("存货", "/gl/adjust", "调整成本", "Adjust Cost", "待调整的成本差额和已追加的调整"),
        new("存货", "/gl/buckets", "桶", "Posting Groups", "四种桶的格子表"),
        new("存货", "/inv", "单据（可改模型）", "Documents (editable model)", "对照用：可改可删、往后重算的原型", "对照"),
        new("存货", "/inv/items", "商品（可改模型）", "Items (editable model)", "对照用：商品和台账", "对照"),
        new("存货", "/inv/buckets", "桶（可改模型）", "Posting Groups (editable model)", "对照用：桶的格子表和分配规则", "对照"),
        new("设置", "/settings/period", "总账设置", "General Ledger Setup", "允许过账期间、未分配利润科目、显示已冲销"),
        new("设置", "/settings/contacts", "往来方", "Customers / Vendors", "每个往来方一行，带过账组和默认维度"),
        new("设置", "/settings/locations", "仓库", "Locations", "每个仓库一行，负库存有提示"),
        new("设置", "/settings/dimensions", "维度", "Dimensions", "部门、项目两个全局维度的值和默认维度"),
        new("设置", "/settings/categories", "商品类别", "Item Categories", "商品类别树和标签"),
    ];

    /// Detail pages: path prefix → (list page path, label for the record).
    static readonly (string Prefix, string Parent, string Label)[] Details =
    [
        ("/gl/doc/", "/gl", "单据"), ("/gl/items/", "/gl/items", "商品"),
        ("/inv/doc/", "/inv", "单据"), ("/inv/items/", "/inv/items", "商品"),
    ];

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    public static PageInfo? Page(string path) => All.FirstOrDefault(x => x.Path == path);

    /// The page itself, or the list page a detail page belongs to, plus the detail label.
    public static (PageInfo? Page, string? Detail) Resolve(string path)
    {
        if (Page(path) is { } p) return (p, null);
        foreach (var (prefix, parent, label) in Details)
            if (path.StartsWith(prefix)) return (Page(parent), $"{label} #{path[prefix.Length..]}");
        return (null, null);
    }

    public static string ModuleHome(string module) => All.First(x => x.Module == module).Path;
}
