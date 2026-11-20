using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, section, path, Chinese name, BC English name, what it is (one line), icon.
public record PageInfo(string Module, string Group, string Path, string Name, string En, string What, string Icon);

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    public static readonly string[] Modules = ["总账", "应收", "应付", "银行", "存货", "税务", "设置"];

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
        new("总账", "报表", "/gl/financial-reports", "财务报表", "Financial Reports", "每张报表 = 行定义 × 列定义 + 默认筛选（日期、部门、项目）；打开看金额，点任一金额看组成它的分录", Icons.Material.Outlined.Assessment),
        new("总账", "报表", "/gl/row-definitions", "行定义", "Row Definitions", "报表的行：行号、说明、汇总类型（过账科目 / 合计科目 / 公式 / 设为百分比基数）、科目筛选或公式、显示、格式、维度筛选；用 API 修改", Icons.Material.Outlined.TableRows),
        new("总账", "报表", "/gl/column-definitions", "列定义", "Column Definitions", "报表的列：列类型（净变动、本年累计……）、总账分录或预算分录、比较日期公式、列公式、舍入因子；用 API 修改", Icons.Material.Outlined.ViewColumn),
        new("总账", "报表", "/gl/by-dimension", "按维度看余额", "G/L Balance by Dimension", "行是科目，列是部门、项目或月份；每格可点进分录", Icons.Material.Outlined.TableChart),
        new("总账", "报表", "/gl/budget-matrix", "余额 / 预算", "G/L Balance/Budget", "行是科目，列是月份；每月看实际、预算和差额", Icons.Material.Outlined.CompareArrows),
        new("总账", "报表", "/gl/budget", "预算", "G/L Budget", "每个有预算的科目一行，预算对实际", Icons.Material.Outlined.PieChartOutline),
        new("总账", "期末", "/gl/recurring", "定期日记账", "Recurring General Journal", "每月自动过的分录（如房租），含分摊和运行记录", Icons.Material.Outlined.EventRepeat),
        new("总账", "期末", "/gl/close", "结转损益", "Close Income Statement", "每年把损益科目结平、转入未分配利润（C 日期）", Icons.Material.Outlined.Lock),
        new("总账", "外币", "/gl/currencies", "币种", "Currencies", "每个外币一行：小数位、四个汇兑损益科目和按日期的汇率表", Icons.Material.Outlined.CurrencyExchange),
        new("总账", "外币", "/gl/exch-adjust", "汇率调整", "Exch. Rate Adjustment", "按截止日的调整汇率重估未结清的外币客户、供应商分录和外币银行账户：先看每条的差额和预览过账（只追加未实现损益，不改原分录）", Icons.Material.Outlined.Autorenew),
        new("总账", "外币", "/gl/exch-adjust-registers", "汇率调整登记", "Exch. Rate Adjmt. Registers", "每次汇率调整按账户类型、过账组和币种一行：调整基数和调整金额", Icons.Material.Outlined.History),
        new("总账", "工具", "/gl/navigate", "查找分录", "Find Entries", "输入单据号，看它在各个账里的分录条数", Icons.Material.Outlined.ManageSearch),
        new("总账", "工具", "/gl/change-log", "变更日志", "Change Log Entries", "谁在什么时候改了哪张主数据或设置的哪个字段；过账分录不记", Icons.Material.Outlined.ManageHistory),
        // 应收 (Receivables)
        new("应收", "客户", "/ar/customers", "客户", "Customers", "每个客户一行：币种、付款条件、余额、逾期余额；点名称进客户卡片", Icons.Material.Outlined.Person),
        new("应收", "账簿", "/ar/entries", "客户分类账分录", "Customer Ledger Entries", "每张发票、贷项通知单、付款、催款单一行：原始金额、剩余金额、到期日、付款折扣、结清信息；点分录号看明细和核销", Icons.Material.Outlined.ReceiptLong),
        new("应收", "账簿", "/ar/detailed", "明细客户分类账分录", "Detailed Cust. Ledg. Entries", "分录之后发生的一切：初始分录、核销、付款折扣、付款容差、已实现/未实现汇兑损益；撤销核销追加相反的明细", Icons.Material.Outlined.FormatListBulleted),
        new("应收", "收款", "/ar/cash-receipts", "收款日记账", "Cash Receipt Journal", "没过账的收款行（模板「收款」）：核销到单据号或分录；预览过账看核销、折扣和汇兑损益", Icons.Material.Outlined.Payments),
        new("应收", "催收", "/ar/reminders", "催款单", "Reminders", "提醒客户付清逾期发票，按催款级别收附加费", Icons.Material.Outlined.NotificationsActive),
        new("应收", "催收", "/ar/finance-charges", "财务费用通知单", "Finance Charge Memos", "按逾期天数向客户收取逾期利息，发出后记入客户账", Icons.Material.Outlined.Percent),
        new("应收", "报表", "/ar/aging", "应收账龄", "Aged Accounts Receivable", "截至某日按到期日分段（未到期、逾期 1-30 天……）的本位币剩余金额，每个客户一行，展开看每张单据", Icons.Material.Outlined.HourglassBottom),
        new("应收", "报表", "/ar/statement", "客户对账单", "Customer Statement", "选客户和期间：期初余额、期间内的单据和付款、期末余额、逾期未付", Icons.Material.Outlined.Article),
        // 应付 (Payables)
        new("应付", "供应商", "/ap/vendors", "供应商", "Vendors", "每个供应商一行：币种、付款条件、余额、逾期余额；点名称进供应商卡片", Icons.Material.Outlined.Store),
        new("应付", "账簿", "/ap/entries", "供应商分类账分录", "Vendor Ledger Entries", "每张发票、贷项通知单、付款一行（应付是负数）：剩余金额、到期日、付款折扣、结清信息", Icons.Material.Outlined.ReceiptLong),
        new("应付", "账簿", "/ap/detailed", "明细供应商分类账分录", "Detailed Vendor Ledg. Entries", "初始分录、核销、付款折扣、付款容差、已实现/未实现汇兑损益、撤销核销", Icons.Material.Outlined.FormatListBulleted),
        new("应付", "付款", "/ap/payment-journal", "付款日记账", "Payment Journal", "没过账的付款行（模板「付款」）：建议供应商付款（按到期日 / 折扣日期）的结果在这里；预览过账", Icons.Material.Outlined.Payments),
        new("应付", "付款", "/ap/purchase-journal", "采购日记账", "Purchase Journal", "不用单据、直接记供应商发票的日记账（模板「采购」）及其已过账历史", Icons.Material.Outlined.EditNote),
        new("应付", "报表", "/ap/aging", "应付账龄", "Aged Accounts Payable", "截至某日按到期日分段的本位币剩余金额，每个供应商一行", Icons.Material.Outlined.HourglassBottom),
        new("应付", "报表", "/ap/statement", "供应商对账单", "Vendor Statement", "选供应商和期间：期初、期间内的发票和付款、期末、逾期", Icons.Material.Outlined.Article),
        // 银行 (Cash Management)
        new("银行", "银行账户", "/bank/accounts", "银行账户", "Bank Accounts", "每个银行账户一行：币种、过账组（总账科目）、余额、本位币余额、上次对账单", Icons.Material.Outlined.AccountBalance),
        new("银行", "银行账户", "/bank/entries", "银行账户分类账分录", "Bank Account Ledger Entries", "每笔进出一行（银行币种和本位币）；对账单状态：未对账 / 已匹配 / 已对账", Icons.Material.Outlined.ReceiptLong),
        new("银行", "对账", "/bank/reconciliations", "银行对账", "Bank Acc. Reconciliations", "导入的对账单和付款对账日记账：自动匹配、手动匹配，期末余额核对；已过账的就是银行账户对账单", Icons.Material.Outlined.FactCheck),
        // 存货
        new("存货", "资料", "/gl/items", "商品", "Items", "商品清单：左边类别树和筛选，视图可保存；分析模式按类别、类型等分组汇总，点数字看明细", Icons.Material.Outlined.Inventory2),
        new("存货", "资料", "/items/categories", "商品类别", "Item Categories", "只用来分类和筛选，不决定过账科目", Icons.Material.Outlined.FolderOpen),
        new("存货", "资料", "/items/charges", "商品附加费", "Item Charges", "运费、保险、关税、装卸等费用：在采购发票上分到收到的商品，计入这些商品的成本", Icons.Material.Outlined.LocalShipping),
        new("存货", "资料", "/items/templates", "商品模板", "Item Templates", "新建商品时预先填好类别、计价方法和过账组", Icons.Material.Outlined.ContentCopy),
        new("存货", "账簿", "/gl/ile", "商品分类账", "Item Ledger Entries", "每次数量进出一行；分析模式可按月份、类别、仓库汇总", Icons.Material.Outlined.SwapVert),
        new("存货", "账簿", "/gl/values", "价值分录", "Value Entries", "每笔成本金额一行，含调整", Icons.Material.Outlined.Paid),
        new("存货", "报表", "/gl/inventory-valuation", "存货估值", "Inventory Valuation", "截至某日每个商品还有多少、值多少：收货未开票的按暂估（预期成本），已开票的按实际成本；合计和存货科目核对", Icons.Material.Outlined.Inventory),
        new("存货", "报表", "/gl/inventory-cost-spec", "存货估值—成本构成", "Invt. Valuation - Cost Spec.", "估值日每个商品的库存和已开票的实际成本，按成本类型（直接成本、间接成本、重估、尾差、差异）拆开；和存货科目核对", Icons.Material.Outlined.Layers),
        new("存货", "报表", "/gl/received-not-invoiced", "收货未开票", "Received Not Invoiced", "截至某日已收货、还没开票的货：数量和按订单价暂估的成本；和暂估科目核对", Icons.Material.Outlined.PendingActions),
        new("存货", "报表", "/gl/item-charges-spec", "附加费明细", "Item Charges - Specification", "运费、关税等附加费分到了哪些商品、各多少；按商品汇总", Icons.Material.Outlined.ReceiptLong),
        new("存货", "报表", "/gl/landed-cost", "入库成本明细（补充）", "Landed cost sheet (not a BC page)", "每批采购入库的商品实际花了多少：货款加运费、关税等附加费，合计和单位成本", Icons.Material.Outlined.RequestQuote),
        new("存货", "期末", "/gl/adjust", "调整成本", "Adjust Cost", "补算晚录、倒填单据造成的成本差额，追加调整分录", Icons.Material.Outlined.Tune),
        // 税务 (VAT, BC W1)
        new("税务", "账簿", "/tax/entries", "增值税分录", "VAT Entries", "每次带税的过账写一条（只追加）；销项是负数、进项是正数；结算后标为已结", Icons.Material.Outlined.ReceiptLong),
        new("税务", "报表", "/tax/statement", "增值税报表", "VAT Statement", "按报表行汇总增值税分录（按业务组/产品组或按标签）、预扣税分录、科目，公式行和上期结转；选期间和已结/未结，点金额看分录", Icons.Material.Outlined.Summarize),
        new("税务", "申报", "/tax/returns", "增值税申报", "VAT Returns", "每期一张：建议行 → 发布 → 提交（模拟）；每栏金额可以钻取", Icons.Material.Outlined.AssignmentTurnedIn),
        new("税务", "申报", "/tax/periods", "增值税申报期间", "VAT Return Periods", "按月的申报期间：开、已提交、已关；已关的期间不能再过账", Icons.Material.Outlined.DateRange),
        new("税务", "期末", "/tax/settlement", "计算并过账增值税结算", "Calc. and Post VAT Settlement", "结掉一个期间的增值税分录，销项减进项记到增值税结算科目", Icons.Material.Outlined.PlaylistAddCheck),
        new("税务", "预扣税", "/tax/wht", "预扣税分录", "WHT Entries", "付款时按预扣税过账设置扣的税（BC 亚太本地化的做法）：按申报表和收入类型汇总，每条带凭证号；下面是预扣税过账设置", Icons.Material.Outlined.RequestQuote),
        new("税务", "设置", "/tax/calculator", "税额试算", "Tax Calculator", "选增值税业务组 × 产品组、销售或采购、发票或贷项通知单和金额：看税基、税额、每条分配行的科目和标签", Icons.Material.Outlined.Calculate),
        new("税务", "设置", "/tax/setup", "增值税设置", "VAT Setup", "总账设置里的增值税字段，增值税业务过账组和产品过账组", Icons.Material.Outlined.Settings),
        new("税务", "设置", "/setup/vat", "增值税过账设置", "VAT Posting Setup", "增值税业务组 × 产品组 → 标识、税率、计算类型、分配行（税额的百分之几记到哪个科目、带什么标签）、未实现增值税、条款", Icons.Material.Outlined.Percent),
        // 设置
        new("设置", "总账", "/settings/period", "总账设置", "General Ledger Setup", "允许过账期间、未分配利润科目、显示已冲销、冲销默认红字或反方向", Icons.Material.Outlined.Settings),
        new("设置", "总账", "/settings/dimensions", "维度", "Dimensions", "部门、项目两个全局维度：用到的值和默认维度", Icons.Material.Outlined.Label),
        new("设置", "总账", "/setup/source-codes", "来源代码", "Source Code Setup", "每条分录记下是哪个过账流程产生的", Icons.Material.Outlined.Code),
        new("设置", "总账", "/setup/reason-codes", "原因代码", "Reason Codes", "单据或日记账行写上为什么，带到分录上", Icons.Material.Outlined.HelpOutline),
        new("设置", "过账设置", "/setup/general", "一般过账设置", "General Posting Setup", "一般业务过账组 × 一般产品过账组 → 销售、成本、采购、存货调整、直接成本应用、存货应计（暂估）科目", Icons.Material.Outlined.GridOn),
        new("设置", "过账设置", "/setup/inventory", "存货过账设置", "Inventory Posting Setup", "仓库 × 存货过账组 → 存货科目、存货科目（暂估）", Icons.Material.Outlined.Warehouse),
        new("设置", "过账设置", "/setup/inventory-settings", "存货设置", "Inventory Setup", "收货未开票时是否先记暂估，以及成本何时记账、何时调整", Icons.Material.Outlined.Tune),

        new("设置", "过账设置", "/setup/customer-groups", "客户过账组", "Customer Posting Groups", "客户过账组 → 应收账款科目", Icons.Material.Outlined.PersonOutline),
        new("设置", "收付款", "/setup/payment-terms", "付款条件和催收条件", "Payment / Reminder / Fin. Charge Terms", "付款条件（到期日、折扣日期和折扣 %），催款条件的级别，财务费用条件，付款容差，客户/供应商过账组的折扣、容差、利息、附加费科目", Icons.Material.Outlined.EventNote),
        new("设置", "收付款", "/setup/bank-groups", "银行账户过账组", "Bank Account Posting Groups", "银行账户过账组 → 总账科目", Icons.Material.Outlined.AccountBalanceWallet),
        new("设置", "过账设置", "/setup/vendor-groups", "供应商过账组", "Vendor Posting Groups", "供应商过账组 → 应付账款科目", Icons.Material.Outlined.LocalShipping),
        new("设置", "往来与仓库", "/settings/contacts", "客户 / 供应商", "Customers / Vendors", "客户和供应商卡片：一般业务、增值税业务过账组和客户/供应商过账组", Icons.Material.Outlined.People),
        new("设置", "往来与仓库", "/setup/party-lookups", "客户 / 供应商代码表", "Salespeople, Payment Methods, Shipment Methods, ...", "销售员/采购员、付款方式、运输方式、承运商、价格组、折扣组、责任中心、语言、国家/地区等，客户和供应商卡片上选用", Icons.Material.Outlined.ListAlt),
        new("设置", "往来与仓库", "/settings/locations", "仓库", "Locations", "每个仓库一行，负库存有提示", Icons.Material.Outlined.Store),
    ];

    /// Detail pages: path prefix → (list page path, label for the record).
    static readonly (string Prefix, string Parent, string Label)[] Details =
    [
        ("/gl/financial-reports/", "/gl/financial-reports", "报表"), ("/gl/fr-drill/", "/gl/financial-reports", "钻取"),
        ("/gl/doc/", "/gl", "单据"), ("/gl/items/", "/gl/items", "商品"), ("/gl/tracking/", "/gl/items", "批号/序列号 · 商品"),
        ("/tax/returns/", "/tax/returns", "申报"),
        ("/ar/customers/", "/ar/customers", "客户"), ("/ar/entries/", "/ar/entries", "分录"), ("/ap/vendors/", "/ap/vendors", "供应商"),
        ("/ap/entries/", "/ap/entries", "分录"), ("/bank/accounts/", "/bank/accounts", "银行账户"), ("/bank/reconciliations/", "/bank/reconciliations", "对账单"),
    ];

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    public static PageInfo? Page(string path) =>
        All.FirstOrDefault(x => x.Path == path) ?? (path == "/settings" ? All.First(x => x.Path == "/settings/period") : null);

    /// The page itself, or the list page a detail page belongs to, plus the detail label.
    /// Name turns an internal id into the record's business number and name ("/ar/customers/", "45" → "C00010 华东机械").
    public static (PageInfo? Page, string? Detail) Resolve(string path, Func<string, int, string?>? name = null)
    {
        if (Page(path) is { } p) return (p, null);
        foreach (var (prefix, parent, label) in Details)
            if (path.StartsWith(prefix))
            {
                var rest = path[prefix.Length..];
                var known = name != null && int.TryParse(rest, out var id) ? name(prefix, id) : null;
                return (Page(parent), known ?? DetailLabel(label, rest));
            }
        return (null, null);
    }

    /// The record's key from the path, decoded ("中行美元户/2026-11" → "中行美元户 2026-11"): a number shows as "客户 #41", a code as itself.
    static string DetailLabel(string label, string rest)
    {
        var key = string.Join(" ", rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString));
        return key.All(char.IsDigit) ? $"{label} #{key}" : key;
    }

    public static string ModuleHome(string module) => All.First(x => x.Module == module).Path;
}
