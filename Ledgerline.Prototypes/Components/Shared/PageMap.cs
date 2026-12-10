using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, section, path, Chinese name, BC English name, what it is (one line), icon.
public record PageInfo(string Module, string Group, string Path, string Name, string En, string What, string Icon);

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    static readonly string[] AllModules = ["总账", "销售", "采购", "银行", "存货", "仓库", "制造", "项目", "服务", "固定资产", "人力资源", "文档", "审批", "税务", "设置"];

    /// 开发者模式（设置 › 公司与系统 › 开发者模式）：逐项勾选要显示的占位页面；没勾的都藏起来，
    /// 只剩藏起来的页面的模块和设置区也一起藏。Whole-app: the prototype has one user.
    public static bool IsShown(PageInfo p) => !IsOptional(p) || (_shown.Contains(p.Path) && !Dropped.ContainsKey(p.Path));

    /// 定了不做的占位页面，和替代的做法：开发者模式里标“不做”，不能勾，也不进菜单。
    static readonly Dictionary<string, string> Dropped = new()
    {
        ["/todo/gl-journals"] = "用凭证单",
        ["/todo/gl-recurring"] = "以后用后台任务队列",
        ["/todo/gl-standard-journals"] = "用复制单据",
        ["/todo/allocation-accounts"] = "以后加在凭证单上",
        ["/todo/cash-receipts"] = "用收款单",
        ["/todo/payment-journals"] = "用付款单",
        ["/todo/posted-sales-shipments"] = "用已过账单据按类型筛",
        ["/todo/posted-sales-invoices"] = "用已过账单据按类型筛",
        ["/todo/posted-return-receipts"] = "用已过账单据按类型筛",
        ["/todo/posted-purchase-receipts"] = "用已过账单据按类型筛",
        ["/todo/posted-purchase-invoices"] = "用已过账单据按类型筛",
        ["/todo/posted-return-shipments"] = "用已过账单据按类型筛",
        ["/todo/sales-archive"] = "变更日志已记",
        ["/todo/purchase-archive"] = "变更日志已记",
    };
    public static string? DroppedNote(PageInfo p) => Dropped.GetValueOrDefault(p.Path);

    public static void SetShown(IEnumerable<PageInfo> pages, bool on)
    {
        foreach (var p in pages.Where(p => IsOptional(p) && !Dropped.ContainsKey(p.Path)))
            if (on) _shown.Add(p.Path); else _shown.Remove(p.Path);
        _visible = null; _modules = null;
    }

    /// A top-menu module (not a settings area).
    public static bool IsTopModule(string module) => AllModules.Contains(module);

    /// 做好了、但平时不放在菜单里的页面（审计、排查用）：和占位页面一样在开发者模式里勾选才显示，那里标“已完成”。
    static readonly HashSet<string> DevOnly = ["/gl/registers"];
    public static bool IsDevOnly(PageInfo p) => DevOnly.Contains(p.Path);
    /// 只做了一半的页面，和还差什么：先收进开发者模式，那里标“做了一半”，勾了才显示。
    static readonly Dictionary<string, string> HalfDone = new()
    {
        ["/gl/budget-matrix"] = "能对比，还不能编预算",
    };
    public static string? HalfDoneNote(PageInfo p) => HalfDone.GetValueOrDefault(p.Path);
    static bool IsOptional(PageInfo p) => IsTodo(p) || IsDevOnly(p) || HalfDone.ContainsKey(p.Path);

    /// Pages listed on the 开发者模式 page: placeholders and the finished pages kept out of the menu.
    public static IEnumerable<PageInfo> Optional => Everything.Where(IsOptional);

    static readonly HashSet<string> _shown = [];
    static List<PageInfo>? _visible;
    static string[]? _modules;

    /// Modules shown in the top menu.
    public static string[] Modules => _modules ??= AllModules.Where(m => All.Any(p => p.Module == m)).ToArray();

    /// Pages shown in menus, search and settings areas.
    public static List<PageInfo> All => _visible ??= Visible();

    static List<PageInfo> Visible()
    {
        var shown = Everything.Where(IsShown).ToList();
        // A settings area with nothing shown in it goes too.
        return shown.Where(p => !p.Path.StartsWith("/settings/area/") || shown.Any(x => x.Module == p.Name)).ToList();
    }

    /// Every page, placeholders included: titles and breadcrumbs resolve from this.
    static readonly List<PageInfo> Everything =
    [
        // 总账
        new("总账", "账簿", "/gl/coa", "科目表", "Chart of Accounts", "科目层级、发生额与余额钻取", Icons.Material.Outlined.AccountTree),
        new("总账", "账簿", "/todo/gl-account-categories", "科目类别", "G/L Account Categories", "科目的大类、小类，财务报表按类别取数", Icons.Material.Outlined.Category),
        new("总账", "账簿", "/gl/entries", "总账分录", "General Ledger Entries", "只追加的总账明细与多维筛选", Icons.Material.Outlined.ListAlt),
        new("总账", "账簿", "/gl/registers", "总账登记簿", "G/L Registers", "每次过账生成的分录区间", Icons.Material.Outlined.Book),
        new("总账", "日记账", "/gl/vouchers", "凭证单", "Vouchers", "手工录入记账凭证：草稿、修改、过账", Icons.Material.Outlined.EditNote),
        new("总账", "日记账", "/todo/gl-journals", "一般日记账", "General Journals", "手工录入总账凭证，批量过账", Icons.Material.Outlined.EditNote),
        new("总账", "日记账", "/todo/gl-recurring", "周期性日记账", "Recurring General Journals", "按固定周期重复生成的凭证（摊销、计提）", Icons.Material.Outlined.EventRepeat),
        new("总账", "日记账", "/todo/gl-standard-journals", "标准日记账", "Standard General Journals", "常用凭证存成模板，下次调出来用", Icons.Material.Outlined.ContentCopy),
        new("总账", "日记账", "/todo/allocation-accounts", "分配科目", "Allocation Accounts", "一笔费用按固定比例或按余额自动分到几个科目、部门", Icons.Material.Outlined.CallSplit),
        new("总账", "报表", "/gl/tb", "试算平衡", "Trial Balance", "期初、本期与期末三栏试算平衡表", Icons.Material.Outlined.Balance),
        new("总账", "报表", "/gl/detail-ledger", "科目明细账", "Detail Trial Balance", "一个或多个科目逐笔发生额与余额", Icons.Material.Outlined.MenuBook),
        new("总账", "报表", "/gl/financial-reports", "财务报表", "Financial Reports", "资产负债表、利润表等可钻取报表", Icons.Material.Outlined.Assessment),
        new("总账", "报表", "/gl/by-dimension", "按维度看余额", "G/L Balance by Dimension", "按部门、项目或月份交叉汇总", Icons.Material.Outlined.TableChart),
        new("总账", "报表", "/gl/budget-matrix", "余额 / 预算", "G/L Balance/Budget", "按月对比实际发生额与预算", Icons.Material.Outlined.CompareArrows),
        new("总账", "报表", "/todo/analysis-views", "分析视图", "Analysis Views", "按选定维度预先汇总分录，用于多维分析", Icons.Material.Outlined.ViewInAr),
        new("总账", "报表", "/todo/analysis-by-dim", "按分析视图分析", "Analysis by Dimensions", "在分析视图上按维度、期间交叉钻取", Icons.Material.Outlined.PivotTableChart),
        new("总账", "递延", "/gl/deferral-templates", "递延模板", "Deferral Templates", "收入或费用分几期、从过账当月还是下月开始、记到哪个递延科目", Icons.Material.Outlined.EventRepeat),
        new("总账", "递延", "/gl/deferrals", "递延清单", "Deferral Schedules", "每张单据行的递延总额、已确认和未确认金额，按递延科目对账", Icons.Material.Outlined.ViewTimeline),
        new("总账", "递延", "/todo/deferral-summary", "递延汇总", "G/L Deferral Summary", "各递延科目的期初、摊销和余额", Icons.Material.Outlined.Summarize),
        new("总账", "可持续性", "/todo/sust-accounts", "排放科目", "Sustainability Accounts", "按范围一、二、三划分的排放科目", Icons.Material.Outlined.EnergySavingsLeaf),
        new("总账", "可持续性", "/todo/sust-journals", "排放日记账", "Sustainability Journals", "登记用电、燃料、差旅等产生的排放量", Icons.Material.Outlined.EditNote),
        new("总账", "可持续性", "/todo/sust-entries", "排放分录", "Sustainability Ledger Entries", "已过账的排放明细（二氧化碳、甲烷、氧化亚氮）", Icons.Material.Outlined.FormatListBulleted),
        new("总账", "可持续性", "/todo/sust-report", "排放报表", "Emissions Report", "按范围、期间、部门汇总排放量", Icons.Material.Outlined.Assessment),
        new("总账", "集团", "/todo/ic-partners", "公司间往来", "Intercompany", "集团内公司互开单据、自动生成对方单据并对账", Icons.Material.Outlined.SwapCalls),
        new("总账", "集团", "/todo/consolidation", "合并报表", "Consolidation", "多个公司账套合并、抵销内部往来出合并报表", Icons.Material.Outlined.Layers),
        new("总账", "成本会计", "/todo/cost-types", "成本类型", "Cost Types", "从总账科目转入成本会计的成本分类", Icons.Material.Outlined.Category),
        new("总账", "成本会计", "/todo/cost-centers", "成本中心与成本对象", "Cost Centers / Cost Objects", "成本归集的部门和产品、项目", Icons.Material.Outlined.AccountTree),
        new("总账", "成本会计", "/todo/cost-allocations", "成本分摊", "Cost Allocations", "按比例或动因把成本分到其他成本中心", Icons.Material.Outlined.CallSplit),
        new("总账", "成本会计", "/todo/cost-entries", "成本分录", "Cost Entries", "成本会计里的明细和分摊结果", Icons.Material.Outlined.FormatListBulleted),
        new("总账", "预算", "/todo/gl-budgets", "总账预算", "G/L Budgets", "按科目、月份和维度编制预算", Icons.Material.Outlined.Savings),
        new("总账", "期末", "/todo/gl-periods", "会计期间", "Accounting Periods", "会计年度与期间的开立、关闭", Icons.Material.Outlined.CalendarMonth),
        new("总账", "期末", "/gl/close", "结转损益", "Close Income Statement", "年度损益结转至未分配利润", Icons.Material.Outlined.Lock),
        new("总账", "外币", "/gl/currencies", "币种汇率", "Currencies", "外币汇率表与汇兑损益科目", Icons.Material.Outlined.CurrencyExchange),
        new("总账", "外币", "/gl/exch-adjust", "外币重估", "Exch. Rate Adjustment", "月末重估未结清外币往来与银行余额，下面是历次重估", Icons.Material.Outlined.Autorenew),
        new("总账", "外币", "/todo/exch-rate-services", "汇率自动更新", "Exch. Rate Update Services", "从央行或汇率网站定时拉取汇率", Icons.Material.Outlined.CloudDownload),
        new("总账", "外币", "/todo/fcy-balance", "外币余额", "Foreign Currency Balance", "各币种的往来、银行、科目外币余额和本位币折算", Icons.Material.Outlined.AccountBalance),
        new("总账", "工具", "/gl/navigate", "查找分录", "Find Entries", "按单据号定位各分类账分录", Icons.Material.Outlined.ManageSearch),
        new("总账", "工具", "/gl", "已过账单据", "Posted Documents", "已过账单据清单与详情", Icons.Material.Outlined.Description),
        new("总账", "工具", "/gl/change-log", "变更日志", "Change Log Entries", "主数据与配置字段修改审计", Icons.Material.Outlined.ManageHistory),
        new("总账", "工具", "/todo/audit-file-export", "审计文件导出", "Audit File Export (SAF-T)", "按税务审计标准导出总账、往来和单据数据", Icons.Material.Outlined.FileDownload),
        // 销售
        new("销售", "客户", "/ar/customers", "客户", "Customers", "客户主数据、余额与信用概况", Icons.Material.Outlined.Person),
        new("销售", "客户", "/todo/customer-invoice-discounts", "客户发票折扣", "Customer Invoice Discounts", "按单据总金额给客户的折扣", Icons.Material.Outlined.Loyalty),
        new("销售", "单据", "/todo/sales-quotes", "销售报价单", "Sales Quotes", "给客户的报价，可转成销售订单", Icons.Material.Outlined.RequestQuote),
        new("销售", "单据", "/trade/orders?side=sales", "销售订单", "Sales Orders", "客户订单：发货、开票，可分批", Icons.Material.Outlined.ShoppingBag),
        new("销售", "单据", "/todo/sales-blanket", "一揽子销售订单", "Blanket Sales Orders", "长期框架订单，按需分批转成销售订单", Icons.Material.Outlined.Inventory),
        new("销售", "单据", "/trade/invoices?side=sales", "销售发票", "Sales Invoices", "直接开票：草稿、过账", Icons.Material.Outlined.Receipt),
        new("销售", "单据", "/todo/standard-sales-codes", "标准销售代码", "Standard Sales Codes", "给客户固定的常用行，开单时一键带出", Icons.Material.Outlined.PlaylistAdd),
        new("销售", "已过账", "/todo/posted-sales-shipments", "已过账销售发货单", "Posted Sales Shipments", "订单发货后生成的发货记录", Icons.Material.Outlined.LocalShipping),
        new("销售", "已过账", "/todo/posted-sales-invoices", "已过账销售发票", "Posted Sales Invoices", "已过账的销售发票，可冲销或更正", Icons.Material.Outlined.ReceiptLong),
        new("销售", "已过账", "/todo/sales-archive", "销售单据存档", "Archived Sales Documents", "报价单、订单每次修改或打印留下的历史版本", Icons.Material.Outlined.History),
        new("销售", "已过账", "/todo/posted-return-receipts", "已过账退货收货单", "Posted Return Receipts", "销售退货收回商品的记录", Icons.Material.Outlined.AssignmentReturned),
        new("销售", "收款", "/todo/cash-receipts", "收款日记账", "Cash Receipt Journals", "登记客户收款并核销发票", Icons.Material.Outlined.Payments),
        new("销售", "收款", "/todo/direct-debit", "直接借记", "Direct Debit Collections", "经客户授权，从客户账户直接扣款", Icons.Material.Outlined.AccountBalanceWallet),
        new("销售", "收款", "/trade/applications?side=customer", "核销单", "Apply Customer Entries", "客户收款、贷项和发票互相核销：草稿、过账、冲销、更正", Icons.Material.Outlined.Link),
        new("销售", "账簿", "/ar/entries", "客户分类账分录", "Customer Ledger Entries", "客户发票、贷项、收款与未结余额", Icons.Material.Outlined.ReceiptLong),
        new("销售", "账簿", "/ar/detailed", "明细客户分类账分录", "Detailed Cust. Ledg. Entries", "核销、折扣、容差与汇兑明细", Icons.Material.Outlined.FormatListBulleted),
        new("销售", "退货与调整", "/trade/credit-memos?side=sales", "销售贷项通知单", "Credit Memos", "销售贷项通知单：草稿、过账与核销", Icons.Material.Outlined.ReceiptLong),
        new("销售", "退货与调整", "/trade/debit-notes?side=sales", "销售借项通知单", "Debit Notes", "销售借项通知单：调增金额与附加费", Icons.Material.Outlined.PostAdd),
        new("销售", "退货与调整", "/trade/return-orders?side=sales", "销售退货订单", "Return Orders", "销售退货：收发货、贷项与对账", Icons.Material.Outlined.AssignmentReturn),
        new("销售", "催收", "/ar/reminders", "催款单", "Reminders", "逾期发票分级催款与附加费", Icons.Material.Outlined.NotificationsActive),
        new("销售", "催收", "/ar/finance-charges", "财务费用通知单", "Finance Charge Memos", "按逾期天数计收逾期利息", Icons.Material.Outlined.Percent),
        new("销售", "报表", "/ar/aging", "应收账龄", "Aged Accounts Receivable", "按到期日分段的客户应收账龄", Icons.Material.Outlined.HourglassBottom),
        new("销售", "报表", "/ar/statement", "客户对账单", "Customer Statement", "按客户和期间生成往来对账单", Icons.Material.Outlined.Article),
        new("销售", "交货", "/todo/order-promising", "交货承诺", "Order Promising", "按可用库存和补货算出能承诺的交货日期", Icons.Material.Outlined.EventAvailable),
        new("销售", "交货", "/todo/reservations", "预留分录", "Reservation Entries", "哪些库存、在途、采购已留给哪张订单", Icons.Material.Outlined.BookmarkBorder),
        new("销售", "交货", "/todo/shipping-agent-services", "发运代理服务", "Shipping Agent Services", "发运代理的服务时效和出入库处理天数，用来推算交货日期", Icons.Material.Outlined.LocalShipping),
        new("销售", "预算", "/todo/sales-budgets", "销售预算", "Sales Budgets", "按客户、商品、月份编制销售数量和金额预算", Icons.Material.Outlined.Savings),
        new("销售", "订阅", "/todo/sub-customer-contracts", "客户订阅合同", "Customer Subscription Contracts", "按月、按年自动开票的客户合同", Icons.Material.Outlined.Autorenew),
        new("销售", "订阅", "/todo/sub-vendor-contracts", "供应商订阅合同", "Vendor Subscription Contracts", "对应的供应商订阅成本", Icons.Material.Outlined.SyncAlt),
        new("销售", "订阅", "/todo/sub-packages", "订阅套餐", "Subscription Packages", "套餐内容、计费周期和价格", Icons.Material.Outlined.Inventory2),
        new("销售", "订阅", "/todo/sub-billing", "定期开票", "Recurring Billing", "按到期的计费期批量生成发票", Icons.Material.Outlined.ReceiptLong),
        new("销售", "客户关系", "/todo/crm-contacts", "联系人", "Contacts", "公司和个人联系人，可转成客户或供应商", Icons.Material.Outlined.Person),
        new("销售", "客户关系", "/todo/crm-opportunities", "商机", "Opportunities", "销售机会的阶段、金额和赢单概率", Icons.Material.Outlined.TrendingUp),
        new("销售", "客户关系", "/todo/crm-campaigns", "营销活动", "Campaigns", "活动对象、费用和带来的销售", Icons.Material.Outlined.Campaign),
        new("销售", "客户关系", "/todo/crm-interactions", "互动记录", "Interaction Log Entries", "电话、邮件、拜访等往来记录", Icons.Material.Outlined.History),
        new("销售", "报表", "/todo/customer-detail-tb", "客户明细账", "Customer Detail Trial Balance", "每个客户期初、逐笔发生和期末余额", Icons.Material.Outlined.MenuBook),
        new("销售", "报表", "/todo/customer-order-detail", "客户订单明细", "Customer - Order Detail", "未完成销售订单按客户、按发货日期列出", Icons.Material.Outlined.PendingActions),
        new("销售", "报表", "/todo/customer-top", "客户销售排行", "Customer - Top 10 List", "期间内销售额或余额最大的客户", Icons.Material.Outlined.Leaderboard),
        new("销售", "报表", "/todo/customer-item-sales", "客户商品销售", "Customer/Item Sales", "每个客户买了哪些商品、多少数量和金额", Icons.Material.Outlined.TableView),
        // 采购
        new("采购", "供应商", "/ap/vendors", "供应商", "Vendors", "供应商主数据与应付余额概况", Icons.Material.Outlined.Store),
        new("采购", "供应商", "/todo/vendor-invoice-discounts", "供应商发票折扣", "Vendor Invoice Discounts", "按单据总金额从供应商拿到的折扣", Icons.Material.Outlined.Loyalty),
        new("采购", "单据", "/todo/purchase-quotes", "采购报价单", "Purchase Quotes", "向供应商询价，可转成采购订单", Icons.Material.Outlined.RequestQuote),
        new("采购", "单据", "/trade/orders?side=purchase", "采购订单", "Purchase Orders", "向供应商下单：收货、开票，可分批", Icons.Material.Outlined.ShoppingCart),
        new("采购", "单据", "/todo/purchase-blanket", "一揽子采购订单", "Blanket Purchase Orders", "长期框架订单，按需分批转成采购订单", Icons.Material.Outlined.Inventory),
        new("采购", "单据", "/trade/invoices?side=purchase", "采购发票", "Purchase Invoices", "直接登记供应商发票：草稿、过账", Icons.Material.Outlined.Receipt),
        new("采购", "单据", "/todo/standard-purchase-codes", "标准采购代码", "Standard Purchase Codes", "给供应商固定的常用行，开单时一键带出", Icons.Material.Outlined.PlaylistAdd),
        new("采购", "单据", "/todo/requisitions", "采购申请工作表", "Requisition Worksheet", "汇总补货和申请，批量生成采购订单", Icons.Material.Outlined.PlaylistAddCheck),
        new("采购", "已过账", "/todo/posted-purchase-receipts", "已过账采购收货单", "Posted Purchase Receipts", "订单收货后生成的收货记录", Icons.Material.Outlined.MoveToInbox),
        new("采购", "已过账", "/todo/posted-purchase-invoices", "已过账采购发票", "Posted Purchase Invoices", "已过账的采购发票，可冲销或更正", Icons.Material.Outlined.ReceiptLong),
        new("采购", "已过账", "/todo/purchase-archive", "采购单据存档", "Archived Purchase Documents", "报价单、订单每次修改或打印留下的历史版本", Icons.Material.Outlined.History),
        new("采购", "已过账", "/todo/posted-return-shipments", "已过账退货发货单", "Posted Return Shipments", "采购退货退回商品的记录", Icons.Material.Outlined.AssignmentReturn),
        new("采购", "付款", "/todo/payment-journals", "付款日记账", "Payment Journals", "登记供应商付款并核销发票", Icons.Material.Outlined.Payments),
        new("采购", "付款", "/todo/suggest-payments", "建议供应商付款", "Suggest Vendor Payments", "按到期日和折扣日挑出该付的发票", Icons.Material.Outlined.EventAvailable),
        new("采购", "付款", "/todo/payment-export", "付款文件导出", "Payment Export", "付款生成银行可导入的文件，管理供应商收款账号", Icons.Material.Outlined.FileDownload),
        new("采购", "付款", "/trade/applications?side=vendor", "核销单", "Apply Vendor Entries", "供应商付款、贷项和发票互相核销：草稿、过账、冲销、更正", Icons.Material.Outlined.Link),
        new("采购", "账簿", "/ap/entries", "供应商分类账分录", "Vendor Ledger Entries", "供应商发票、贷项、付款与未结余额", Icons.Material.Outlined.ReceiptLong),
        new("采购", "账簿", "/ap/detailed", "明细供应商分类账分录", "Detailed Vendor Ledg. Entries", "核销、折扣、容差与汇兑明细", Icons.Material.Outlined.FormatListBulleted),
        new("采购", "退货与调整", "/trade/credit-memos?side=purchase", "采购贷项通知单", "Credit Memos", "采购贷项通知单：草稿、过账与核销", Icons.Material.Outlined.ReceiptLong),
        new("采购", "退货与调整", "/trade/debit-notes?side=purchase", "采购借项通知单", "Debit Notes", "采购借项通知单：调增金额与附加费", Icons.Material.Outlined.PostAdd),
        new("采购", "退货与调整", "/trade/return-orders?side=purchase", "采购退货订单", "Return Orders", "采购退货：收发货、贷项与对账", Icons.Material.Outlined.AssignmentReturn),
        new("采购", "报表", "/ap/aging", "应付账龄", "Aged Accounts Payable", "按到期日分段的供应商应付账龄", Icons.Material.Outlined.HourglassBottom),
        new("采购", "报表", "/ap/statement", "供应商对账单", "Vendor Statement", "按供应商和期间生成往来对账单", Icons.Material.Outlined.Article),
        new("采购", "预算", "/todo/purchase-budgets", "采购预算", "Purchase Budgets", "按供应商、商品、月份编制采购数量和金额预算", Icons.Material.Outlined.Savings),
        new("采购", "报表", "/todo/vendor-detail-tb", "供应商明细账", "Vendor Detail Trial Balance", "每个供应商期初、逐笔发生和期末余额", Icons.Material.Outlined.MenuBook),
        new("采购", "报表", "/todo/vendor-order-detail", "供应商订单明细", "Vendor - Order Detail", "未完成采购订单按供应商、按预计收货日期列出", Icons.Material.Outlined.PendingActions),
        new("采购", "报表", "/todo/vendor-top", "供应商采购排行", "Vendor - Top 10 List", "期间内采购额或余额最大的供应商", Icons.Material.Outlined.Leaderboard),
        new("采购", "报表", "/todo/vendor-item-purchases", "供应商商品采购", "Vendor/Item Purchases", "从每个供应商买了哪些商品、多少数量和金额", Icons.Material.Outlined.TableView),
        // 银行
        new("银行", "银行账户", "/bank/accounts", "银行账户", "Bank Accounts", "银行账户币种、科目与实时余额", Icons.Material.Outlined.AccountBalance),
        new("银行", "银行账户", "/bank/entries", "银行账户分类账分录", "Bank Account Ledger Entries", "银行收支流水与对账状态", Icons.Material.Outlined.ReceiptLong),
        new("银行", "银行账户", "/todo/check-entries", "支票分类账分录", "Check Ledger Entries", "开出支票的登记、作废和兑付状态", Icons.Material.Outlined.Money),
        new("银行", "银行账户", "/todo/bank-deposits", "银行存款单", "Bank Deposits", "几张收款合成一笔存入银行", Icons.Material.Outlined.AccountBalanceWallet),
        new("银行", "银行交易", "/bank/receipts", "收款单", "Receipts", "收客户的钱：草稿、过账，过账后去核销", Icons.Material.Outlined.Download),
        new("银行", "银行交易", "/bank/payments", "付款单", "Payments", "付供应商的钱：草稿、过账，过账后去核销", Icons.Material.Outlined.Upload),
        new("银行", "银行交易", "/bank/transfers", "转账单", "Bank Transfers", "两个银行账户之间转钱", Icons.Material.Outlined.SwapHoriz),
        new("银行", "对账", "/bank/reconciliations", "银行对账", "Bank Acc. Reconciliations", "银行对账单自动/手动勾兑与过账", Icons.Material.Outlined.FactCheck),
        new("银行", "对账", "/todo/payment-reconciliations", "付款对账日记账", "Payment Reconciliation Journals", "导入银行流水，自动匹配客户收款、供应商付款并过账", Icons.Material.Outlined.Rule),
        new("银行", "报表", "/todo/bank-detail-tb", "银行账户明细账", "Bank Acc. - Detail Trial Bal.", "每个银行账户期初、逐笔收支和期末余额", Icons.Material.Outlined.MenuBook),
        new("银行", "报表", "/todo/cash-flow-forecast", "现金流量预测", "Cash Flow Forecasts", "按应收、应付、订单和预算预测未来现金余额", Icons.Material.Outlined.ShowChart),
        // 存货
        new("存货", "资料", "/gl/items", "商品", "Items", "商品主数据、类别筛选与库存分析", Icons.Material.Outlined.Inventory2),
        new("存货", "资料", "/items/categories", "商品类别", "Item Categories", "商品层级分类与统计树", Icons.Material.Outlined.FolderOpen),
        new("存货", "资料", "/items/charges", "商品附加费", "Item Charges", "运费、关税等附加费分摊项", Icons.Material.Outlined.LocalShipping),
        new("存货", "资料", "/items/templates", "商品模板", "Item Templates", "新建商品的默认参数模板", Icons.Material.Outlined.ContentCopy),
        new("存货", "资料", "/items/prices", "价格表", "Price Lists", "商品的销售价、采购价：按客户/供应商、币种、数量和日期", Icons.Material.Outlined.Sell),
        new("存货", "资料", "/todo/price-worksheet", "价格工作表", "Price Worksheet", "批量调整销售价、采购价", Icons.Material.Outlined.PriceChange),
        new("存货", "资料", "/settings/locations", "仓库", "Locations", "仓库主数据与负库存检查", Icons.Material.Outlined.Store),
        new("存货", "资料", "/todo/lot-info", "批号信息卡", "Lot No. Information", "每个批号的质检、证书、备注和冻结", Icons.Material.Outlined.QrCode2),
        new("存货", "资料", "/todo/serial-info", "序列号信息卡", "Serial No. Information", "每个序列号的状态、备注和冻结", Icons.Material.Outlined.QrCode2),
        new("存货", "资料", "/todo/sku", "仓库库存单位", "Stockkeeping Units", "商品在每个仓库单独的补货参数和成本", Icons.Material.Outlined.Warehouse),
        new("存货", "资料", "/todo/item-substitutions", "商品替代", "Item Substitutions", "缺货时可以替代的商品", Icons.Material.Outlined.SwapHoriz),
        new("存货", "资料", "/todo/item-attributes", "商品属性", "Item Attributes", "颜色、尺寸、材质等属性，按属性筛选商品", Icons.Material.Outlined.Label),
        new("存货", "资料", "/todo/nonstock-items", "目录商品", "Catalog Items", "供应商目录里有、还没建商品卡的货品", Icons.Material.Outlined.MenuBook),
        new("存货", "资料", "/todo/item-references", "商品参考", "Item References", "客户、供应商自己的商品编号和条码对照", Icons.Material.Outlined.Link),
        new("存货", "仓库作业", "/items/receipts", "库存收货单", "Invt. Receipts", "非采购入库：草稿、过账，科目由单头业务过账组决定", Icons.Material.Outlined.MoveToInbox),
        new("存货", "仓库作业", "/items/shipments", "库存发货单", "Invt. Shipments", "非销售出库：领用、报损，草稿、过账", Icons.Material.Outlined.Outbox),
        new("存货", "仓库作业", "/items/transfers", "调拨单", "Transfer Orders", "仓库之间移库：一步直接过账，或发货—在途—收货两步", Icons.Material.Outlined.CompareArrows),
        new("存货", "仓库作业", "/todo/item-reclass", "重分类日记账", "Item Reclass. Journal", "改批号、到期日或仓库，不改数量和成本", Icons.Material.Outlined.DriveFileMove),
        new("存货", "仓库作业", "/items/counts","实物盘点", "Phys. Inventory", "按日期算账面数量，录入实盘数量，过账差异", Icons.Material.Outlined.Checklist),
        new("存货", "仓库作业", "/todo/counting-periods", "循环盘点周期", "Phys. Invt. Counting Periods", "按 ABC 分类定期抽盘", Icons.Material.Outlined.EventRepeat),
        new("存货", "仓库作业", "/items/assembly", "物料清单与组装", "Assembly BOM", "成品的组件清单，组装时消耗组件、产出成品", Icons.Material.Outlined.Build),
        new("存货", "仓库作业", "/todo/assembly-orders", "组装订单", "Assembly Orders", "先建组装单再过账，可跟销售订单行联动（按单组装）", Icons.Material.Outlined.Build),
        new("存货", "计划", "/items/planning", "补货计划", "Planning Worksheet", "按再订货点提出补货建议，生成采购订单", Icons.Material.Outlined.ShoppingCart),
        new("存货", "计划", "/todo/demand-forecasts", "需求预测", "Demand Forecasts", "按商品、仓库、月份预测销量，给补货计划和制造计划用", Icons.Material.Outlined.QueryStats),
        new("存货", "计划", "/todo/item-availability", "商品可用量", "Item Availability", "按仓库、按期间看在库、在途、已订购和已承诺数量", Icons.Material.Outlined.EventNote),
        new("存货", "账簿", "/gl/ile", "商品分类账", "Item Ledger Entries", "库存数量进出流水与分析", Icons.Material.Outlined.SwapVert),
        new("存货", "账簿", "/gl/values", "价值分录", "Value Entries", "商品成本变动与调整明细", Icons.Material.Outlined.Paid),
        new("存货", "账簿", "/gl/tracking", "批号/序列号", "Item Tracking", "按批号/序列号查在库数量、到期日和进出", Icons.Material.Outlined.QrCode2),
        new("存货", "账簿", "/todo/item-applications", "商品应用分录", "Item Application Entries", "每笔出库用掉了哪笔入库、多少数量", Icons.Material.Outlined.Link),
        new("存货", "账簿", "/todo/phys-ledger", "实物盘点分类账", "Phys. Inventory Ledger Entries", "每次盘点的账面数、实盘数和差异", Icons.Material.Outlined.FactCheck),
        new("存货", "账簿", "/todo/item-registers", "商品登记簿", "Item Registers", "每次过账生成的商品分录和价值分录区间", Icons.Material.Outlined.Book),
        new("存货", "账簿", "/todo/item-tracing", "商品追溯", "Item Tracing", "查一个批号/序列号用到了哪里、从哪里来", Icons.Material.Outlined.TravelExplore),
        new("存货", "报表", "/gl/inventory-movement", "收发存汇总", "Inventory Movement", "期间内各商品期初、收入、发出、期末的数量和金额", Icons.Material.Outlined.SyncAlt),
        new("存货", "报表", "/gl/stock-card", "存货明细账", "Item Stock Card", "一个商品逐笔收、发、结存的数量和金额", Icons.Material.Outlined.MenuBook),
        new("存货", "报表", "/gl/inventory-valuation", "存货估值", "Inventory Valuation", "截至指定日期的存货成本：汇总看预期与实际成本，按成本构成看直接/间接/重估/差异", Icons.Material.Outlined.Inventory),
        new("存货", "报表", "/gl/received-not-invoiced", "收货未开票", "Received Not Invoiced", "已收货未开票数量与暂估成本核对", Icons.Material.Outlined.PendingActions),
        new("存货", "报表", "/todo/shipped-not-invoiced", "发货未开票", "Shipped Not Invoiced", "已发货未开票数量与暂估销售成本核对", Icons.Material.Outlined.PendingActions),
        new("存货", "报表", "/todo/inventory-gl-reconcile", "存货与总账核对", "Inventory to G/L Reconcile", "按存货科目对比存货子账与总账余额", Icons.Material.Outlined.Rule),
        new("存货", "报表", "/todo/item-expiration", "批号到期", "Item Expiration", "在库批号按到期日分段，提醒临期和过期", Icons.Material.Outlined.EventBusy),
        new("存货", "报表", "/gl/item-charges-spec", "附加费明细", "Item Charges - Specification", "附加费分摊至各商品的成本明细", Icons.Material.Outlined.ReceiptLong),
        new("存货", "报表", "/gl/inventory-aging", "库龄分析", "Inventory Aging", "在库存货按入库时间分段的数量和金额", Icons.Material.Outlined.HourglassBottom),
        new("存货", "报表", "/gl/sales-margin", "商品销售毛利", "Sales Margin by Item", "期间内各商品的销售收入、销售成本和毛利", Icons.Material.Outlined.TrendingUp),
        new("存货", "期末", "/gl/adjust", "调整成本", "Adjust Cost", "补算并过账存货成本差额调整", Icons.Material.Outlined.Tune),
        new("存货", "期末", "/items/revaluation", "存货重估", "Revaluation Journal", "按新单位成本重估在库存货，过账重估差额", Icons.Material.Outlined.PriceChange),
        new("存货", "期末", "/todo/inventory-periods", "存货期间", "Inventory Periods", "关闭存货期间后，该期间不能再过账库存", Icons.Material.Outlined.EventAvailable),
        new("存货", "期末", "/todo/standard-cost-worksheet", "标准成本工作表", "Standard Cost Worksheet", "批量改标准成本并重估", Icons.Material.Outlined.Calculate),
        new("存货", "期末", "/todo/avg-cost-overview", "平均成本计算概览", "Average Cost Calc. Overview", "平均成本一步步怎么算出来的", Icons.Material.Outlined.Insights),
        // 仓库（BC: Warehouse Management）
        new("仓库", "资料", "/todo/whse-bins", "库位", "Bins", "仓库里的货架位置，按区划分", Icons.Material.Outlined.GridView),
        new("仓库", "资料", "/todo/whse-bin-contents", "库位内容", "Bin Contents", "每个库位上放了哪些商品、多少数量", Icons.Material.Outlined.ViewModule),
        new("仓库", "资料", "/todo/whse-employees", "仓库员工", "Warehouse Employees", "谁可以在哪个仓库做收货、拣货、上架", Icons.Material.Outlined.Badge),
        new("仓库", "入库", "/todo/whse-receipts", "仓库收货单", "Warehouse Receipts", "按采购订单、退货、调拨到货收货", Icons.Material.Outlined.MoveToInbox),
        new("仓库", "入库", "/todo/whse-putaways", "上架", "Put-aways", "把收到的货放到库位", Icons.Material.Outlined.Upload),
        new("仓库", "入库", "/todo/whse-cross-dock", "越库作业", "Cross-Dock Opportunities", "收到的货不上架，直接转去待发货的订单", Icons.Material.Outlined.CallSplit),
        new("仓库", "出库", "/todo/whse-shipments", "仓库发货单", "Warehouse Shipments", "按销售订单、退货、调拨发货", Icons.Material.Outlined.Outbox),
        new("仓库", "出库", "/todo/whse-picks", "拣货", "Picks", "从库位拣出要发的货", Icons.Material.Outlined.Download),
        new("仓库", "库内", "/todo/whse-movements", "库位移动", "Movements", "库位之间搬货，不改仓库", Icons.Material.Outlined.SwapHoriz),
        new("仓库", "库内", "/todo/whse-registered", "已登记仓库活动", "Registered Whse. Activities", "已完成的上架、拣货和移动", Icons.Material.Outlined.TaskAlt),
        new("仓库", "账簿", "/todo/whse-entries", "仓库分录", "Warehouse Entries", "每个库位的数量进出流水", Icons.Material.Outlined.SwapVert),
        // 制造（BC: Manufacturing）
        new("制造", "资料", "/todo/mfg-boms", "生产物料清单", "Production BOMs", "生产一个成品要用的原材料和数量", Icons.Material.Outlined.AccountTree),
        new("制造", "资料", "/todo/mfg-routings", "工艺路线", "Routings", "生产的工序顺序、每道工序用哪个工作中心和工时", Icons.Material.Outlined.Route),
        new("制造", "资料", "/todo/mfg-work-centers", "工作中心", "Work Centers", "车间、产线：产能、日历和单位成本", Icons.Material.Outlined.Factory),
        new("制造", "资料", "/todo/mfg-machine-centers", "机器中心", "Machine Centers", "工作中心下的具体机器", Icons.Material.Outlined.PrecisionManufacturing),
        new("制造", "资料", "/todo/mfg-bom-versions", "生产物料清单版本", "Production BOM Versions", "同一产品按生效日期切换不同物料清单", Icons.Material.Outlined.AccountTree),
        new("制造", "资料", "/todo/mfg-routing-versions", "工艺路线版本", "Routing Versions", "同一产品按生效日期切换不同工艺路线", Icons.Material.Outlined.Route),
        new("制造", "生产订单", "/todo/mfg-planned", "计划生产订单", "Planned Prod. Orders", "计划生成、还没确认的生产订单", Icons.Material.Outlined.EditCalendar),
        new("制造", "生产订单", "/todo/mfg-released", "已下达生产订单", "Released Prod. Orders", "正在生产：领料、报工、产出", Icons.Material.Outlined.PlayCircle),
        new("制造", "生产订单", "/todo/mfg-finished", "已完工生产订单", "Finished Prod. Orders", "已完工结案的生产订单", Icons.Material.Outlined.CheckCircle),
        new("制造", "日记账", "/todo/mfg-consumption", "消耗日记账", "Consumption Journal", "登记生产领用的原材料", Icons.Material.Outlined.Remove),
        new("制造", "日记账", "/todo/mfg-output", "产出日记账", "Output Journal", "登记完工数量和实际工时", Icons.Material.Outlined.Add),
        new("制造", "计划", "/todo/mfg-planning", "计划工作表", "Planning Worksheet (MRP)", "按需求展开物料清单，建议生产和采购", Icons.Material.Outlined.CalendarMonth),
        new("制造", "计划", "/todo/mfg-order-planning", "订单计划", "Order Planning", "按具体销售订单看缺什么料、该采购还是生产", Icons.Material.Outlined.Assignment),
        new("制造", "外协", "/todo/mfg-subcontracting", "外协工作表", "Subcontracting Worksheet", "把交给外部厂家做的工序生成外协采购订单", Icons.Material.Outlined.Engineering),
        new("制造", "账簿", "/todo/mfg-capacity-entries", "产能分类账分录", "Capacity Ledger Entries", "每道工序实际用的工时和成本", Icons.Material.Outlined.Timer),
        new("制造", "报表", "/todo/mfg-wip", "在制品估值", "Inventory Valuation - WIP", "未完工生产订单上的在制品成本", Icons.Material.Outlined.Inventory),
        new("制造", "报表", "/todo/mfg-load", "工作中心负荷", "Work Center Load", "各工作中心按期间的产能和已排负荷", Icons.Material.Outlined.Speed),
        // 项目（BC: Projects / Jobs）
        new("项目", "项目", "/todo/jobs", "项目", "Projects", "项目卡片：客户、任务、预算和进度", Icons.Material.Outlined.Work),
        new("项目", "项目", "/todo/job-planning", "项目计划行", "Project Planning Lines", "每个任务计划用的资源、商品、费用和开票金额", Icons.Material.Outlined.ViewTimeline),
        new("项目", "项目", "/todo/job-journals", "项目日记账", "Project Journals", "把实际发生的工时、领料、费用记到项目", Icons.Material.Outlined.EditNote),
        new("项目", "资源", "/todo/resources", "资源", "Resources", "人员和设备：单位成本、单价和容量", Icons.Material.Outlined.Groups),
        new("项目", "资源", "/todo/time-sheets", "工时表", "Time Sheets", "按周登记每个资源在各项目上的工时", Icons.Material.Outlined.Schedule),
        new("项目", "账簿", "/todo/job-entries", "项目分类账分录", "Project Ledger Entries", "项目上实际发生的成本和收入", Icons.Material.Outlined.ReceiptLong),
        new("项目", "账簿", "/todo/resource-entries", "资源分类账分录", "Resource Ledger Entries", "每个资源实际用掉和开票的数量", Icons.Material.Outlined.FormatListBulleted),
        new("项目", "期末", "/todo/job-wip", "计算并过账项目在制品", "Calc. and Post Project WIP", "按完工进度确认在制品和收入", Icons.Material.Outlined.Calculate),
        new("项目", "报表", "/todo/job-actual-budget", "项目实际与预算", "Project Actual to Budget", "每个项目任务的预算、实际和差额", Icons.Material.Outlined.CompareArrows),
        // 服务（BC: Service Management）
        new("服务", "资料", "/todo/service-items", "服务项目", "Service Items", "卖给客户、要维修保养的设备，含保修期", Icons.Material.Outlined.Devices),
        new("服务", "单据", "/todo/service-quotes", "服务报价单", "Service Quotes", "维修报价，可转成服务订单", Icons.Material.Outlined.RequestQuote),
        new("服务", "单据", "/todo/service-orders", "服务订单", "Service Orders", "维修工单：故障、派工、用料和工时", Icons.Material.Outlined.Handyman),
        new("服务", "单据", "/todo/service-invoices", "服务发票", "Service Invoices", "直接开服务费发票", Icons.Material.Outlined.Receipt),
        new("服务", "合同", "/todo/service-contracts", "服务合同", "Service Contracts", "保养合同：范围、周期和按期开票", Icons.Material.Outlined.Description),
        new("服务", "合同", "/todo/service-contract-quotes", "服务合同报价", "Service Contract Quotes", "合同签订前的报价", Icons.Material.Outlined.NoteAdd),
        new("服务", "调度", "/todo/service-dispatch", "派工台", "Dispatch Board", "把服务订单分给技工、排时间", Icons.Material.Outlined.Assignment),
        new("服务", "已过账", "/todo/posted-service-shipments", "已过账服务发货单", "Posted Service Shipments", "服务订单完工发出的记录", Icons.Material.Outlined.LocalShipping),
        new("服务", "已过账", "/todo/posted-service-invoices", "已过账服务发票", "Posted Service Invoices", "已过账的服务发票", Icons.Material.Outlined.ReceiptLong),
        new("服务", "账簿", "/todo/service-entries", "服务分类账分录", "Service Ledger Entries", "每个服务项目、合同上的用料、工时和开票", Icons.Material.Outlined.FormatListBulleted),
        new("服务", "账簿", "/todo/warranty-entries", "保修分录", "Warranty Ledger Entries", "保修期内免费维修的成本", Icons.Material.Outlined.VerifiedUser),
        // 固定资产（BC: Fixed Assets）
        new("固定资产", "资料", "/todo/fixed-assets", "固定资产", "Fixed Assets", "资产卡片：类别、位置、责任人、折旧方法", Icons.Material.Outlined.Business),
        new("固定资产", "资料", "/todo/fa-classes", "固定资产类别", "FA Classes / Subclasses", "资产分类：房屋、设备、车辆等", Icons.Material.Outlined.FolderOpen),
        new("固定资产", "资料", "/todo/fa-insurance", "固定资产保险", "FA Insurance", "保单、保额以及哪些资产已投保", Icons.Material.Outlined.VerifiedUser),
        new("固定资产", "资料", "/todo/depreciation-books", "折旧簿", "Depreciation Books", "会计折旧、税务折旧分开算", Icons.Material.Outlined.MenuBook),
        new("固定资产", "日记账", "/todo/fa-journals", "固定资产日记账", "FA G/L Journals", "购置、改良、减值、处置入账", Icons.Material.Outlined.EditNote),
        new("固定资产", "日记账", "/todo/fa-calc-depreciation", "计算折旧", "Calculate Depreciation", "按期间批量算折旧并过账", Icons.Material.Outlined.Calculate),
        new("固定资产", "日记账", "/todo/fa-maintenance", "维修登记", "Maintenance", "资产的维修保养费用", Icons.Material.Outlined.Build),
        new("固定资产", "账簿", "/todo/fa-entries", "固定资产分类账分录", "FA Ledger Entries", "每项资产的购置、折旧、处置明细", Icons.Material.Outlined.ReceiptLong),
        new("固定资产", "账簿", "/todo/fa-maintenance-entries", "维修分类账分录", "Maintenance Ledger Entries", "每项资产的维修费用明细", Icons.Material.Outlined.FormatListBulleted),
        new("固定资产", "报表", "/todo/fa-book-value", "资产账面价值", "FA - Book Value", "期间内原值、累计折旧、净值变动", Icons.Material.Outlined.Assessment),
        new("固定资产", "报表", "/todo/fa-projected", "折旧预测", "FA - Projected Value", "未来各期的折旧额和净值", Icons.Material.Outlined.ShowChart),
        // 文档
        new("文档", "文档", "/todo/documents", "全部文档", "Documents", "上传的合同、发票、凭证附件，按往来方、单据、期间查找", Icons.Material.Outlined.FolderCopy),
        new("文档", "文档", "/todo/documents-unlinked", "未关联文档", "Unlinked Documents", "已上传、还没挂到单据或往来方上的文件", Icons.Material.Outlined.LinkOff),
        new("文档", "文档", "/todo/notes-links", "便签与链接", "Notes & Links", "任何记录上的备注和网址", Icons.Material.Outlined.StickyNote2),
        new("文档", "电子单据", "/todo/e-documents", "电子单据", "E-Documents", "电子发票的生成、发送、接收和状态", Icons.Material.Outlined.CloudSync),
        // 人力资源（BC: Human Resources）
        new("人力资源", "员工", "/todo/employees", "员工", "Employees", "员工档案、部门、职位和联系方式", Icons.Material.Outlined.Person),
        new("人力资源", "员工", "/todo/employee-absences", "缺勤登记", "Employee Absences", "请假、病假等缺勤记录", Icons.Material.Outlined.EventBusy),
        new("人力资源", "员工", "/todo/employee-qualifications", "资质与合同", "Qualifications / Contracts", "员工资质、劳动合同和到期提醒", Icons.Material.Outlined.Description),
        new("人力资源", "账簿", "/todo/employee-entries", "员工分类账分录", "Employee Ledger Entries", "员工报销、借款的未结余额", Icons.Material.Outlined.ReceiptLong),
        // 审批（BC: Approvals / Workflows）
        new("审批", "审批", "/todo/approvals-mine", "待我审批", "Requests to Approve", "等我批准或拒绝的单据", Icons.Material.Outlined.Inbox),
        new("审批", "审批", "/todo/approvals-sent", "我提交的审批", "Approval Request Entries", "我发起的审批及进度", Icons.Material.Outlined.Send),
        new("审批", "审批", "/todo/approvals-log", "审批记录", "Posted Approval Entries", "已完成的审批历史", Icons.Material.Outlined.History),
        // 税务
        new("税务", "账簿", "/tax/entries", "增值税分录", "VAT Entries", "销项、进项与结算增值税明细", Icons.Material.Outlined.ReceiptLong),
        new("税务", "报表", "/tax/statement", "增值税报表", "VAT Statement", "按税码与标签汇总增值税报表", Icons.Material.Outlined.Summarize),
        new("税务", "申报", "/tax/returns", "增值税申报", "VAT Returns", "各期增值税申报表生成与提交", Icons.Material.Outlined.AssignmentTurnedIn),
        new("税务", "申报", "/tax/periods", "增值税申报期间", "VAT Return Periods", "月度税务申报期间开闭管理", Icons.Material.Outlined.DateRange),
        new("税务", "期末", "/tax/settlement", "计算并过账增值税结算", "Calc. and Post VAT Settlement", "结转当期销项与进项增值税", Icons.Material.Outlined.PlaylistAddCheck),
        new("税务", "预扣税", "/tax/wht", "预扣税分录", "WHT Entries", "付款预扣税明细与凭证汇总", Icons.Material.Outlined.RequestQuote),
        new("税务", "工具", "/tax/calculator", "税额试算", "Tax Calculator", "按税种与单据实时试算税基税额", Icons.Material.Outlined.Calculate),
        new("税务", "进出口统计", "/todo/intrastat", "欧盟进出口统计", "Intrastat", "欧盟内货物进出口的统计申报", Icons.Material.Outlined.Public),
        // 设置：下拉菜单只放 6 个区；每个区一页，区里的设置项 Module = 区名
        new("设置", "设置", "/settings/area/system", "公司与系统", "Setup · 公司与系统", "公司信息、系统参数、编号规则、语言和扩展", Icons.Material.Outlined.Business),
        new("设置", "设置", "/settings/area/users", "用户与权限", "Setup · 用户与权限", "用户、角色、审批流程和个人设置", Icons.Material.Outlined.ManageAccounts),
        new("设置", "设置", "/settings/area/posting", "过账设置", "Setup · 过账设置", "业务组合对应到哪个科目", Icons.Material.Outlined.GridOn),
        new("设置", "设置", "/settings/area/rules", "业务规则", "Setup · 业务规则", "收付款条件、代码表、平行币种与外币舍入、税务规则", Icons.Material.Outlined.Rule),
        new("设置", "设置", "/settings/area/output", "打印、文档与集成", "Setup · 打印、文档与集成", "打印格式、单据发送、文档分类和外部对接", Icons.Material.Outlined.Print),
        new("设置", "设置", "/settings/area/data", "数据与审计", "Setup · 数据与审计", "数据保存、压缩、敏感字段和隐私", Icons.Material.Outlined.Policy),
        new("公司与系统", "公司", "/todo/company-info", "公司信息", "Company Information", "公司名称、地址、税号、银行信息和 Logo，单据打印时用", Icons.Material.Outlined.Business),
        new("公司与系统", "公司", "/settings/companies", "公司管理", "Companies", "新建公司、复制公司、改名、归档", Icons.Material.Outlined.Apartment),
        new("公司与系统", "公司", "/settings/bc-config", "系统设置与维度", "BC Setup & Dimensions", "总账/销/采/存货设置、用户窗口、维度与单位变体", Icons.Material.Outlined.Tune),
        new("公司与系统", "系统", "/todo/no-series", "号码序列", "No. Series", "各类单据的编号规则和当前号码", Icons.Material.Outlined.FormatListNumbered),
        new("公司与系统", "系统", "/todo/languages", "多语言", "Languages / Translations", "界面和单据打印的语言、翻译", Icons.Material.Outlined.Language),
        new("公司与系统", "系统", "/todo/job-queue", "作业队列", "Job Queue", "定时跑的任务：自动过账、发送、汇率更新", Icons.Material.Outlined.WorkHistory),
        new("公司与系统", "系统", "/todo/extensions", "扩展管理", "Extension Management", "安装、卸载插件和应用", Icons.Material.Outlined.Extension),
        new("公司与系统", "系统", "/settings/developer", "开发者模式", "Developer Mode", "显示还没做的功能占位，看全貌用", Icons.Material.Outlined.Code),
        new("用户与权限", "用户", "/settings/users", "用户", "Users", "用户账号、在各公司的角色和状态", Icons.Material.Outlined.Person),
        new("用户与权限", "用户", "/settings/roles", "角色与权限", "Permission Sets", "角色能看、能改哪些模块和数据", Icons.Material.Outlined.AdminPanelSettings),
        new("用户与权限", "用户", "/settings/my", "我的设置", "My Settings", "我的账号、在各公司的角色、默认公司和密码", Icons.Material.Outlined.ManageAccounts),
        new("用户与权限", "审批", "/settings/approvals", "审批流程", "Workflows", "哪些单据、超过多少金额要谁审批", Icons.Material.Outlined.AccountTree),
        new("用户与权限", "审批", "/settings/approval-delegates", "代理审批人", "Approval Substitutes", "审批人不在时，谁在哪段日期替他审批", Icons.Material.Outlined.ManageAccounts),
        new("用户与权限", "首页与通知", "/todo/role-centers", "首页角色中心", "Role Centers", "按角色显示待办数量和关键指标卡片", Icons.Material.Outlined.Dashboard),
        new("用户与权限", "首页与通知", "/todo/notifications", "通知与待办", "Notifications / User Tasks", "单据到期、审批提醒、分给我的任务", Icons.Material.Outlined.NotificationsNone),
        new("过账设置", "总账", "/setup/general", "一般过账设置", "General Posting Setup", "业务组 × 产品组映射损益与暂估科目", Icons.Material.Outlined.GridOn),
        new("过账设置", "总账", "/setup/gen-bus-groups", "一般业务过账组", "Gen. Business Posting Groups", "按往来方分：国内、出口、进口等", Icons.Material.Outlined.Groups),
        new("过账设置", "总账", "/setup/gen-prod-groups", "一般产品过账组", "Gen. Product Posting Groups", "按商品、服务分：成品、服务等", Icons.Material.Outlined.Category),
        new("过账设置", "总账", "/setup/reason-codes", "原因代码", "Reason Codes", "单据与分录使用的业务原因代码", Icons.Material.Outlined.HelpOutline),
        new("过账设置", "总账", "/todo/dimension-combinations", "维度组合限制", "Dimension Combinations", "哪些维度值不能一起用", Icons.Material.Outlined.Rule),
        new("过账设置", "往来与银行", "/setup/customer-groups", "客户过账组", "Customer Posting Groups", "客户过账组映射应收账款科目", Icons.Material.Outlined.PersonOutline),
        new("过账设置", "往来与银行", "/setup/vendor-groups", "供应商过账组", "Vendor Posting Groups", "供应商过账组映射应付账款科目", Icons.Material.Outlined.LocalShipping),
        new("过账设置", "往来与银行", "/setup/bank-groups", "银行账户过账组", "Bank Account Posting Groups", "银行账户过账组映射总账科目", Icons.Material.Outlined.AccountBalanceWallet),
        new("过账设置", "存货与资产", "/setup/inventory", "存货过账设置", "Inventory Posting Setup", "仓库 × 存货组映射存货与暂估科目", Icons.Material.Outlined.Warehouse),
        new("过账设置", "存货与资产", "/setup/inventory-groups", "存货过账组", "Inventory Posting Groups", "按存货分：原材料、库存商品等", Icons.Material.Outlined.Inventory2),
        new("过账设置", "存货与资产", "/todo/fa-posting-groups", "固定资产过账组", "FA Posting Groups", "原值、累计折旧、折旧费用、处置损益科目", Icons.Material.Outlined.GridOn),
        new("过账设置", "税务", "/setup/vat", "增值税过账设置", "VAT Posting Setup", "税率、计算类型、分配行与未实现税配置", Icons.Material.Outlined.Percent),
        new("业务规则", "收付款", "/setup/payment-terms", "付款条件和催收条件", "Payment / Reminder / Fin. Charge Terms", "付款期限、现金折扣、催款与利息规则", Icons.Material.Outlined.EventNote),
        new("业务规则", "收付款", "/setup/party-lookups", "客户 / 供应商代码表", "Party Lookup Codes", "销售员、付款方式、运输与价格组代码", Icons.Material.Outlined.ListAlt),
        new("业务规则", "外币", "/gl/parallel-currencies", "平行币种", "Additional Reporting Currency", "账本另用一种或多种币种同时记账，如集团报告币种", Icons.Material.Outlined.Layers),
        new("业务规则", "外币", "/todo/currency-invoice-rounding", "发票舍入精度", "Invoice Rounding Precision", "每个币种发票总额舍入到多少（如 0.05、1）和舍入方向", Icons.Material.Outlined.Straighten),
        new("业务规则", "外币", "/todo/currency-appln-rounding", "核销舍入", "Appln. Rounding Precision", "不同币种单据互相核销时允许的舍入差", Icons.Material.Outlined.Tune),
        new("业务规则", "外币", "/todo/currency-payment-tolerance", "按币种付款容差", "Payment Tolerance by Currency", "每个币种允许少付多付的百分比和上限金额", Icons.Material.Outlined.PriceCheck),
        new("业务规则", "税务", "/todo/vat-rate-change", "增值税税率变更", "VAT Rate Change Tool", "税率调整时批量把商品、过账组和未完成单据换成新税率", Icons.Material.Outlined.PriceChange),
        new("业务规则", "税务", "/todo/non-deductible-vat", "不可抵扣增值税", "Non-Deductible VAT", "进项税不能抵扣的比例，计入成本或费用", Icons.Material.Outlined.Percent),
        new("业务规则", "银行", "/todo/bank-match-rules", "文本到科目映射", "Text-to-Account Mapping", "银行流水摘要含某些文字时自动对应到科目或往来方", Icons.Material.Outlined.Rule),
        new("打印、文档与集成", "打印与发送", "/todo/report-selections", "报表选择与布局", "Report Selections / Layouts", "每种单据用哪个打印格式、自定义版式", Icons.Material.Outlined.Print),
        new("打印、文档与集成", "打印与发送", "/todo/document-sending", "单据发送", "Document Sending Profiles", "邮件账户、发送方式（邮件、打印、电子单据）", Icons.Material.Outlined.Email),
        new("打印、文档与集成", "打印与发送", "/todo/scheduled-reports", "定时报表与报表收件箱", "Scheduled Reports / Report Inbox", "报表定时生成，结果放进收件箱", Icons.Material.Outlined.Schedule),
        new("打印、文档与集成", "文档", "/todo/document-types", "文档类别", "Document Types", "合同、发票、银行回单等分类和必填要求", Icons.Material.Outlined.Label),
        new("打印、文档与集成", "文档", "/todo/document-retention", "保存期限", "Retention Policies", "各类文档保存多少年、到期怎么处理", Icons.Material.Outlined.Schedule),
        new("打印、文档与集成", "集成", "/todo/bank-formats", "银行导入导出格式", "Bank Export/Import Setup", "银行对账单文件格式（CSV、CAMT、MT940 等）", Icons.Material.Outlined.ImportExport),
        new("打印、文档与集成", "集成", "/todo/webhooks", "Webhook", "Webhook Subscriptions", "单据过账等事件推送到外部系统", Icons.Material.Outlined.CloudSync),
        new("打印、文档与集成", "集成", "/todo/ecommerce-shops", "电商店铺", "Shopify Shops", "对接的网店：商品、库存、价格同步设置", Icons.Material.Outlined.Storefront),
        new("打印、文档与集成", "集成", "/todo/ecommerce-orders", "电商订单同步", "Shop Orders", "从网店拉回的订单，转成销售订单或发票", Icons.Material.Outlined.CloudSync),
        new("数据与审计", "数据", "/todo/retention-policies", "数据保留策略", "Retention Policies", "日志、附件等数据保存多久", Icons.Material.Outlined.DeleteSweep),
        new("数据与审计", "数据", "/todo/date-compression", "日期压缩", "Date Compression", "旧年度明细分录合并成汇总，减少数据量", Icons.Material.Outlined.Compress),
        new("数据与审计", "数据", "/todo/field-monitoring", "字段监控", "Field Monitoring", "敏感字段（如银行账号）一改就提醒", Icons.Material.Outlined.Sensors),
        new("数据与审计", "数据", "/todo/data-privacy", "数据分类与隐私请求", "Data Classification / Privacy", "标记敏感数据，处理个人数据查询和删除请求", Icons.Material.Outlined.PrivacyTip),
    ];

    /// Detail pages: path prefix → (list page path, label for the record).
    static readonly (string Prefix, string Parent, string Label)[] Details =
    [
        ("/gl/financial-reports/", "/gl/financial-reports", "报表"), ("/gl/fr-drill/", "/gl/financial-reports", "钻取"),
        ("/gl/doc/", "/gl", "单据"), ("/gl/vouchers/", "/gl/vouchers", "凭证单"), ("/gl/currencies/", "/gl/currencies", "币种"),
        ("/trade/orders/sales/", "/trade/orders?side=sales", "销售订单"), ("/trade/orders/purchase/", "/trade/orders?side=purchase", "采购订单"),
        ("/trade/invoices/sales/", "/trade/invoices?side=sales", "销售发票"), ("/trade/invoices/purchase/", "/trade/invoices?side=purchase", "采购发票"), ("/gl/items/", "/gl/items", "商品"), ("/items/counts/", "/items/counts", "盘点单"), ("/items/receipts/", "/items/receipts", "收货单"), ("/items/shipments/", "/items/shipments", "发货单"), ("/items/transfers/", "/items/transfers", "调拨单"),("/items/revaluation/", "/items/revaluation", "重估"), ("/gl/tracking/", "/gl/tracking", "商品"),
        ("/trade/credit-memos/sales/", "/trade/credit-memos?side=sales", "销售贷项通知单"), ("/trade/credit-memos/purchase/", "/trade/credit-memos?side=purchase", "采购贷项通知单"),
        ("/trade/debit-notes/sales/", "/trade/debit-notes?side=sales", "销售借项通知单"), ("/trade/debit-notes/purchase/", "/trade/debit-notes?side=purchase", "采购借项通知单"),
        ("/trade/return-orders/sales/", "/trade/return-orders?side=sales", "销售退货订单"), ("/trade/return-orders/purchase/", "/trade/return-orders?side=purchase", "采购退货订单"),
        ("/tax/returns/", "/tax/returns", "申报"),
        ("/trade/applications/", "/trade/applications", "核销单"),
        ("/ar/customers/", "/ar/customers", "客户"), ("/ar/entries/", "/ar/entries", "分录"), ("/ap/vendors/", "/ap/vendors", "供应商"),
        ("/ap/entries/", "/ap/entries", "分录"), ("/bank/accounts/", "/bank/accounts", "银行账户"), ("/bank/reconciliations/", "/bank/reconciliations", "对账单"),
        ("/bank/receipts/", "/bank/receipts", "收款单"), ("/bank/payments/", "/bank/payments", "付款单"), ("/bank/transfers/", "/bank/transfers", "转账单"),
    ];

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    /// A page by its path, or by path + "?side=" (one list page that 销售 and 采购 each open for their side);
    /// a bare path of such a page resolves to its first entry.
    public static PageInfo? Page(string path) =>
        Everything.FirstOrDefault(x => x.Path == path) ?? Everything.FirstOrDefault(x => x.Path.StartsWith(path + "?"))
        ?? (path == "/settings" ? AreaOf("公司与系统") : null);

    /// 设置的 6 个区：每区一页（/settings/area/…），区里的设置项以区名为 Module，不在顶部菜单里单列。
    public static IReadOnlyList<PageInfo> Areas => All.Where(x => x.Path.StartsWith("/settings/area/")).ToList();

    /// The settings area page of a 设置 item's module (its area name), or null.
    public static PageInfo? AreaOf(string module) => Everything.FirstOrDefault(a => a.Path.StartsWith("/settings/area/") && a.Name == module);

    /// The menu key of an address: its path, plus ?side= when the menu has an entry for that side.
    public static string KeyOf(string uri)
    {
        var path = PathOf(uri);
        var query = new Uri(uri).Query;
        var side = System.Web.HttpUtility.ParseQueryString(query)["side"];
        return side != null && Everything.Any(x => x.Path == $"{path}?side={side}") ? $"{path}?side={side}" : path;
    }

    /// The page itself, or the list page a detail page belongs to, plus the detail label.
    /// Name turns an internal id into the record's business number and name ("/ar/customers/", "45" → "C00010 华东机械").
    public static (PageInfo? Page, string? Detail) Resolve(string path, Func<string, int, string?>? name = null)
    {
        if (Page(path) is { } p) return (p, null);
        foreach (var (prefix, parent, label) in Details)
            if (path.StartsWith(prefix))
            {
                var rest = path[prefix.Length..];
                // "117/edit" is the record's edit page: "10001 热轧钢板 · 编辑".
                var edit = rest.EndsWith("/edit");
                var key = edit ? rest[..^5] : rest;
                var known = name != null && int.TryParse(key, out var id) ? name(prefix, id) : null;
                if (edit && known != null) known += " · 编辑";
                return (Page(parent), known ?? DetailLabel(label, rest));
            }
        return (null, null);
    }

    /// The record's key from the path, decoded ("中行美元户/2026-11" → "中行美元户 2026-11"): a number shows as "客户 #41", a code as itself.
    static string DetailLabel(string label, string rest)
    {
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        // A print view of a record ("PHYS-001/print") reads as "PHYS-001 · 打印", not as part of its key.
        if (parts.Count > 1 && parts[^1] == "print") return $"{string.Join(" ", parts.SkipLast(1))} · 打印";
        if (parts is ["new"]) return "新建";
        var key = string.Join(" ", parts);
        return key.All(char.IsDigit) ? $"{label} #{key}" : key;
    }

    public static string ModuleHome(string module) =>
        AreaOf(module)?.Path
        ?? (Everything.FirstOrDefault(x => x.Module == module && !IsTodo(x)) ?? Everything.First(x => x.Module == module)).Path;

    /// A menu entry whose page isn't built yet: it opens the placeholder page.
    public static bool IsTodo(PageInfo p) => p.Path.StartsWith("/todo/");
}
