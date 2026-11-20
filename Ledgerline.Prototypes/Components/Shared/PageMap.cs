using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, section, path, Chinese name, BC English name, what it is (one line), icon.
public record PageInfo(string Module, string Group, string Path, string Name, string En, string What, string Icon);

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    public static readonly string[] Modules = ["总账", "存货", "税务", "设置"];

    public static readonly List<PageInfo> All =
    [
        // 总账
        new("总账", "账簿", "/gl/coa", "科目表", "Chart of Accounts", "科目清单和层级；按日期看借方、贷方发生额和余额，点金额看分录", Icons.Material.Outlined.AccountTree),
        new("总账", "账簿", "/gl/entries", "总账分录", "General Ledger Entries", "每条总账分录一行（只追加、不修改），可按科目、日期、单据、维度、来源代码、原因代码筛选", Icons.Material.Outlined.ListAlt),
        new("总账", "账簿", "/gl/registers", "过账记录", "G/L Registers", "每过一次账一行，记分录号范围和来源代码", Icons.Material.Outlined.History),
        new("总账", "账簿", "/gl", "已过账单据", "Posted Documents", "每张已过账的单据一行；过账后只能用贷项或冲销更正", Icons.Material.Outlined.Description),
        new("总账", "日记账", "/gl/journal", "一般日记账", "General Journal", "没过账的日记账行，按批放；借贷按单据号和日期配平才能过账；\"预览过账\"看会生成哪些分录", Icons.Material.Outlined.EditNote),

        new("总账", "日记账", "/gl/posted-journals", "已过账日记账", "Posted General Journals", "过账后的日记账行，只读历史", Icons.Material.Outlined.Inventory),
        new("总账", "报表", "/gl/tb", "试算平衡", "Trial Balance", "每个有余额的科目一行，截至某日", Icons.Material.Outlined.Balance),
        new("总账", "报表", "/gl/income", "利润表", "Income Statement", "某一年的收入、成本、费用和净利润（不含结转分录）", Icons.Material.Outlined.TrendingUp),
        new("总账", "报表", "/gl/balance", "资产负债表", "Balance Sheet", "截至某日的资产、负债和所有者权益（含结转分录）", Icons.Material.Outlined.AccountBalance),
        new("总账", "报表", "/gl/by-dimension", "按维度看余额", "G/L Balance by Dimension", "行是科目，列是部门、项目或月份；每格可点进分录", Icons.Material.Outlined.TableChart),
        new("总账", "报表", "/gl/budget-matrix", "余额 / 预算", "G/L Balance/Budget", "行是科目，列是月份；每月看实际、预算和差额", Icons.Material.Outlined.CompareArrows),
        new("总账", "报表", "/gl/budget", "预算", "G/L Budget", "每个有预算的科目一行，预算对实际", Icons.Material.Outlined.PieChartOutline),
        new("总账", "期末", "/gl/recurring", "定期日记账", "Recurring General Journal", "每月自动过的分录（如房租），含分摊和运行记录", Icons.Material.Outlined.EventRepeat),
        new("总账", "期末", "/gl/close", "结转损益", "Close Income Statement", "每年把损益科目结平、转入未分配利润（C 日期）", Icons.Material.Outlined.Lock),
        new("总账", "工具", "/gl/navigate", "查找分录", "Find Entries", "输入单据号，看它在各个账里的分录条数", Icons.Material.Outlined.ManageSearch),
        new("总账", "工具", "/gl/change-log", "变更日志", "Change Log Entries", "谁在什么时候改了哪张主数据或设置的哪个字段；过账分录不记", Icons.Material.Outlined.ManageHistory),
        // 存货
        new("存货", "资料", "/gl/items", "商品", "Items", "商品清单：左边类别树和筛选，视图可保存；分析模式按类别、类型等分组汇总，点数字看明细", Icons.Material.Outlined.Inventory2),
        new("存货", "资料", "/items/categories", "商品类别", "Item Categories", "只用来分类和筛选，不决定过账科目", Icons.Material.Outlined.FolderOpen),
        new("存货", "资料", "/items/templates", "商品模板", "Item Templates", "新建商品时预先填好类别、计价方法和过账组", Icons.Material.Outlined.ContentCopy),
        new("存货", "账簿", "/gl/ile", "商品分类账", "Item Ledger Entries", "每次数量进出一行；分析模式可按月份、类别、仓库汇总", Icons.Material.Outlined.SwapVert),
        new("存货", "账簿", "/gl/values", "价值分录", "Value Entries", "每笔成本金额一行，含调整", Icons.Material.Outlined.Paid),
        new("存货", "期末", "/gl/adjust", "调整成本", "Adjust Cost", "补算晚录、倒填单据造成的成本差额，追加调整分录", Icons.Material.Outlined.Tune),
        // 税务 (VAT, BC W1)
        new("税务", "账簿", "/tax/entries", "增值税分录", "VAT Entries", "每次带税的过账写一条（只追加）；销项是负数、进项是正数；结算后标为已结", Icons.Material.Outlined.ReceiptLong),
        new("税务", "报表", "/tax/statement", "增值税报表", "VAT Statement", "按报表行汇总增值税分录或科目，选期间和已结/未结，点金额看分录", Icons.Material.Outlined.Summarize),
        new("税务", "申报", "/tax/returns", "增值税申报", "VAT Returns", "每期一张：建议行 → 发布 → 提交（模拟）；每栏金额可以钻取", Icons.Material.Outlined.AssignmentTurnedIn),
        new("税务", "申报", "/tax/periods", "增值税申报期间", "VAT Return Periods", "按月的申报期间：开、已提交、已关；已关的期间不能再过账", Icons.Material.Outlined.DateRange),
        new("税务", "期末", "/tax/settlement", "计算并过账增值税结算", "Calc. and Post VAT Settlement", "结掉一个期间的增值税分录，销项减进项记到增值税结算科目", Icons.Material.Outlined.PlaylistAddCheck),
        new("税务", "预扣税", "/tax/wht", "预扣税分录", "WHT Entries", "付款时按预扣税过账设置扣的税（BC 亚太本地化的做法）：按申报表和收入类型汇总，每条带凭证号；下面是预扣税过账设置", Icons.Material.Outlined.RequestQuote),
        new("税务", "Odoo 税", "/odoo/taxes", "税（Odoo）", "Taxes", "Odoo 的做法：每个税一条，带发票和退款两张分配表，分配行决定科目和税务标签", Icons.Material.Outlined.Receipt),
        new("税务", "Odoo 税", "/odoo/fiscal-positions", "财政位置", "Fiscal Positions", "按往来方把税 A 换成税 B、科目 X 换成科目 Y；可以按国家和有无税号自动套用", Icons.Material.Outlined.Public),
        new("税务", "Odoo 税", "/odoo/report", "税务报表（按标签）", "Tax Report", "每栏是若干税务标签的合计：+标签加、−标签减；点金额看带这个标签的分录", Icons.Material.Outlined.Assessment),
        new("税务", "Odoo 税", "/odoo/calculator", "试算", "Tax Calculator", "填一张样例发票，看财政位置换税、每行税基和税额、生成的分录行和标签", Icons.Material.Outlined.Calculate),
        new("税务", "Odoo 税", "/odoo/compare", "BC 与 Odoo 对比", "BC vs Odoo", "同样五种情况，BC 的增值税设置和 Odoo 的税配置各自怎么表达", Icons.Material.Outlined.CompareArrows),
        new("税务", "设置", "/tax/setup", "增值税设置", "VAT Setup", "总账设置里的增值税字段，增值税业务过账组和产品过账组", Icons.Material.Outlined.Settings),
        new("税务", "设置", "/setup/vat", "增值税过账设置", "VAT Posting Setup", "增值税业务组 × 产品组 → 标识、税率、计算类型、科目、不可抵扣 %、条款", Icons.Material.Outlined.Percent),
        // 设置
        new("设置", "总账", "/settings/period", "总账设置", "General Ledger Setup", "允许过账期间、未分配利润科目、显示已冲销、冲销默认红字或反方向", Icons.Material.Outlined.Settings),
        new("设置", "总账", "/settings/dimensions", "维度", "Dimensions", "部门、项目两个全局维度：用到的值和默认维度", Icons.Material.Outlined.Label),
        new("设置", "总账", "/setup/source-codes", "来源代码", "Source Code Setup", "每条分录记下是哪个过账流程产生的", Icons.Material.Outlined.Code),
        new("设置", "总账", "/setup/reason-codes", "原因代码", "Reason Codes", "单据或日记账行写上为什么，带到分录上", Icons.Material.Outlined.HelpOutline),
        new("设置", "过账设置", "/setup/general", "一般过账设置", "General Posting Setup", "一般业务过账组 × 一般产品过账组 → 销售、成本、采购、存货调整科目", Icons.Material.Outlined.GridOn),
        new("设置", "过账设置", "/setup/inventory", "存货过账设置", "Inventory Posting Setup", "仓库 × 存货过账组 → 存货科目", Icons.Material.Outlined.Warehouse),

        new("设置", "过账设置", "/setup/customer-groups", "客户过账组", "Customer Posting Groups", "客户过账组 → 应收账款科目", Icons.Material.Outlined.PersonOutline),
        new("设置", "过账设置", "/setup/vendor-groups", "供应商过账组", "Vendor Posting Groups", "供应商过账组 → 应付账款科目", Icons.Material.Outlined.LocalShipping),
        new("设置", "往来与仓库", "/settings/contacts", "客户 / 供应商", "Customers / Vendors", "客户和供应商卡片：一般业务、增值税业务过账组和客户/供应商过账组", Icons.Material.Outlined.People),
        new("设置", "往来与仓库", "/settings/locations", "仓库", "Locations", "每个仓库一行，负库存有提示", Icons.Material.Outlined.Store),
    ];

    /// Detail pages: path prefix → (list page path, label for the record).
    static readonly (string Prefix, string Parent, string Label)[] Details =
    [
        ("/gl/doc/", "/gl", "单据"), ("/gl/items/", "/gl/items", "商品"), ("/gl/tracking/", "/gl/items", "批号/序列号 · 商品"),
        ("/tax/returns/", "/tax/returns", "申报"),
    ];

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    public static PageInfo? Page(string path) =>
        All.FirstOrDefault(x => x.Path == path) ?? (path == "/settings" ? All.First(x => x.Path == "/settings/period") : null);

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
