using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, section, path, Chinese name, BC English name, what it is (one line), icon.
public record PageInfo(string Module, string Group, string Path, string Name, string En, string What, string Icon);

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    public static readonly string[] Modules = ["总账", "销售", "采购", "银行", "存货", "税务", "设置"];

    public static readonly List<PageInfo> All =
    [
        // 总账
        new("总账", "账簿", "/gl/coa", "科目表", "Chart of Accounts", "科目层级、发生额与余额钻取", Icons.Material.Outlined.AccountTree),
        new("总账", "账簿", "/gl/entries", "总账分录", "General Ledger Entries", "只追加的总账明细与多维筛选", Icons.Material.Outlined.ListAlt),
        new("总账", "账簿", "/gl", "已过账单据", "Posted Documents", "已过账单据清单与详情", Icons.Material.Outlined.Description),
        new("总账", "账簿", "/gl/registers", "总账登记簿", "G/L Registers", "每次过账生成的分录区间", Icons.Material.Outlined.Book),
        new("总账", "日记账", "/todo/gl-journals", "一般日记账", "General Journals", "手工录入总账凭证，批量过账", Icons.Material.Outlined.EditNote),
        new("总账", "日记账", "/todo/gl-recurring", "周期性日记账", "Recurring General Journals", "按固定周期重复生成的凭证（摊销、计提）", Icons.Material.Outlined.EventRepeat),
        new("总账", "报表", "/gl/tb", "试算平衡", "Trial Balance", "期初、本期与期末三栏试算平衡表", Icons.Material.Outlined.Balance),
        new("总账", "报表", "/todo/gl-detail-tb", "科目明细账", "Detail Trial Balance", "一个或多个科目逐笔发生额与余额", Icons.Material.Outlined.MenuBook),
        new("总账", "报表", "/gl/financial-reports", "财务报表", "Financial Reports", "资产负债表、利润表等可钻取报表", Icons.Material.Outlined.Assessment),
        new("总账", "报表", "/gl/by-dimension", "按维度看余额", "G/L Balance by Dimension", "按部门、项目或月份交叉汇总", Icons.Material.Outlined.TableChart),
        new("总账", "报表", "/gl/budget-matrix", "余额 / 预算", "G/L Balance/Budget", "按月对比实际发生额与预算", Icons.Material.Outlined.CompareArrows),
        new("总账", "预算", "/todo/gl-budgets", "总账预算", "G/L Budgets", "按科目、月份和维度编制预算", Icons.Material.Outlined.Savings),
        new("总账", "期末", "/todo/gl-periods", "会计期间", "Accounting Periods", "会计年度与期间的开立、关闭", Icons.Material.Outlined.CalendarMonth),
        new("总账", "期末", "/gl/close", "结转损益", "Close Income Statement", "年度损益结转至未分配利润", Icons.Material.Outlined.Lock),
        new("总账", "外币", "/gl/currencies", "币种", "Currencies", "外币汇率表与汇兑损益科目", Icons.Material.Outlined.CurrencyExchange),
        new("总账", "外币", "/gl/exch-adjust", "汇率调整", "Exch. Rate Adjustment", "重估未结清外币往来与银行余额", Icons.Material.Outlined.Autorenew),
        new("总账", "外币", "/gl/exch-adjust-registers", "汇率调整登记", "Exch. Rate Adjmt. Registers", "历次汇率重估基数与损益记录", Icons.Material.Outlined.History),
        new("总账", "工具", "/gl/navigate", "查找分录", "Find Entries", "按单据号定位各分类账分录", Icons.Material.Outlined.ManageSearch),
        new("总账", "工具", "/gl/change-log", "变更日志", "Change Log Entries", "主数据与配置字段修改审计", Icons.Material.Outlined.ManageHistory),
        // 销售
        new("销售", "客户", "/ar/customers", "客户", "Customers", "客户主数据、余额与信用概况", Icons.Material.Outlined.Person),
        new("销售", "单据", "/todo/sales-quotes", "销售报价单", "Sales Quotes", "给客户的报价，可转成销售订单", Icons.Material.Outlined.RequestQuote),
        new("销售", "单据", "/todo/sales-orders", "销售订单", "Sales Orders", "客户订单：发货、开票，可分批", Icons.Material.Outlined.ShoppingBag),
        new("销售", "单据", "/todo/sales-blanket", "一揽子销售订单", "Blanket Sales Orders", "长期框架订单，按需分批转成销售订单", Icons.Material.Outlined.Inventory),
        new("销售", "单据", "/todo/sales-invoices", "销售发票", "Sales Invoices", "直接开票：草稿、过账", Icons.Material.Outlined.Receipt),
        new("销售", "已过账", "/todo/posted-sales-shipments", "已过账销售发货单", "Posted Sales Shipments", "订单发货后生成的发货记录", Icons.Material.Outlined.LocalShipping),
        new("销售", "已过账", "/todo/posted-sales-invoices", "已过账销售发票", "Posted Sales Invoices", "已过账的销售发票，可开贷项冲销", Icons.Material.Outlined.ReceiptLong),
        new("销售", "已过账", "/todo/posted-return-receipts", "已过账退货收货单", "Posted Return Receipts", "销售退货收回商品的记录", Icons.Material.Outlined.AssignmentReturned),
        new("销售", "收款", "/todo/cash-receipts", "收款日记账", "Cash Receipt Journals", "登记客户收款并核销发票", Icons.Material.Outlined.Payments),
        new("销售", "账簿", "/ar/entries", "客户分类账分录", "Customer Ledger Entries", "客户发票、贷项、收款与未结余额", Icons.Material.Outlined.ReceiptLong),
        new("销售", "账簿", "/ar/detailed", "明细客户分类账分录", "Detailed Cust. Ledg. Entries", "核销、折扣、容差与汇兑明细", Icons.Material.Outlined.FormatListBulleted),
        new("销售", "退货与调整", "/trade/credit-memos?side=sales", "销售贷项通知单", "Credit Memos", "销售贷项通知单：草稿、过账与核销", Icons.Material.Outlined.ReceiptLong),
        new("销售", "退货与调整", "/trade/debit-notes?side=sales", "销售借项通知单", "Debit Notes", "销售借项通知单：调增金额与附加费", Icons.Material.Outlined.PostAdd),
        new("销售", "退货与调整", "/trade/return-orders?side=sales", "销售退货订单", "Return Orders", "销售退货：收发货、贷项与对账", Icons.Material.Outlined.AssignmentReturn),
        new("销售", "催收", "/ar/reminders", "催款单", "Reminders", "逾期发票分级催款与附加费", Icons.Material.Outlined.NotificationsActive),
        new("销售", "催收", "/ar/finance-charges", "财务费用通知单", "Finance Charge Memos", "按逾期天数计收逾期利息", Icons.Material.Outlined.Percent),
        new("销售", "报表", "/ar/aging", "应收账龄", "Aged Accounts Receivable", "按到期日分段的客户应收账龄", Icons.Material.Outlined.HourglassBottom),
        new("销售", "报表", "/ar/statement", "客户对账单", "Customer Statement", "按客户和期间生成往来对账单", Icons.Material.Outlined.Article),
        new("销售", "报表", "/todo/customer-detail-tb", "客户明细账", "Customer Detail Trial Balance", "每个客户期初、逐笔发生和期末余额", Icons.Material.Outlined.MenuBook),
        new("销售", "报表", "/todo/customer-order-detail", "客户订单明细", "Customer - Order Detail", "未完成销售订单按客户、按发货日期列出", Icons.Material.Outlined.PendingActions),
        new("销售", "报表", "/todo/customer-top", "客户销售排行", "Customer - Top 10 List", "期间内销售额或余额最大的客户", Icons.Material.Outlined.Leaderboard),
        new("销售", "报表", "/todo/customer-item-sales", "客户商品销售", "Customer/Item Sales", "每个客户买了哪些商品、多少数量和金额", Icons.Material.Outlined.TableView),
        // 采购
        new("采购", "供应商", "/ap/vendors", "供应商", "Vendors", "供应商主数据与应付余额概况", Icons.Material.Outlined.Store),
        new("采购", "单据", "/todo/purchase-quotes", "采购报价单", "Purchase Quotes", "向供应商询价，可转成采购订单", Icons.Material.Outlined.RequestQuote),
        new("采购", "单据", "/todo/purchase-orders", "采购订单", "Purchase Orders", "向供应商下单：收货、开票，可分批", Icons.Material.Outlined.ShoppingCart),
        new("采购", "单据", "/todo/purchase-blanket", "一揽子采购订单", "Blanket Purchase Orders", "长期框架订单，按需分批转成采购订单", Icons.Material.Outlined.Inventory),
        new("采购", "单据", "/todo/purchase-invoices", "采购发票", "Purchase Invoices", "直接登记供应商发票：草稿、过账", Icons.Material.Outlined.Receipt),
        new("采购", "单据", "/todo/requisitions", "采购申请工作表", "Requisition Worksheet", "汇总补货和申请，批量生成采购订单", Icons.Material.Outlined.PlaylistAddCheck),
        new("采购", "已过账", "/todo/posted-purchase-receipts", "已过账采购收货单", "Posted Purchase Receipts", "订单收货后生成的收货记录", Icons.Material.Outlined.MoveToInbox),
        new("采购", "已过账", "/todo/posted-purchase-invoices", "已过账采购发票", "Posted Purchase Invoices", "已过账的采购发票，可开贷项冲销", Icons.Material.Outlined.ReceiptLong),
        new("采购", "已过账", "/todo/posted-return-shipments", "已过账退货发货单", "Posted Return Shipments", "采购退货退回商品的记录", Icons.Material.Outlined.AssignmentReturn),
        new("采购", "付款", "/todo/payment-journals", "付款日记账", "Payment Journals", "登记供应商付款并核销发票", Icons.Material.Outlined.Payments),
        new("采购", "付款", "/todo/suggest-payments", "建议供应商付款", "Suggest Vendor Payments", "按到期日和折扣日挑出该付的发票", Icons.Material.Outlined.EventAvailable),
        new("采购", "账簿", "/ap/entries", "供应商分类账分录", "Vendor Ledger Entries", "供应商发票、贷项、付款与未结余额", Icons.Material.Outlined.ReceiptLong),
        new("采购", "账簿", "/ap/detailed", "明细供应商分类账分录", "Detailed Vendor Ledg. Entries", "核销、折扣、容差与汇兑明细", Icons.Material.Outlined.FormatListBulleted),
        new("采购", "退货与调整", "/trade/credit-memos?side=purchase", "采购贷项通知单", "Credit Memos", "采购贷项通知单：草稿、过账与核销", Icons.Material.Outlined.ReceiptLong),
        new("采购", "退货与调整", "/trade/debit-notes?side=purchase", "采购借项通知单", "Debit Notes", "采购借项通知单：调增金额与附加费", Icons.Material.Outlined.PostAdd),
        new("采购", "退货与调整", "/trade/return-orders?side=purchase", "采购退货订单", "Return Orders", "采购退货：收发货、贷项与对账", Icons.Material.Outlined.AssignmentReturn),
        new("采购", "报表", "/ap/aging", "应付账龄", "Aged Accounts Payable", "按到期日分段的供应商应付账龄", Icons.Material.Outlined.HourglassBottom),
        new("采购", "报表", "/ap/statement", "供应商对账单", "Vendor Statement", "按供应商和期间生成往来对账单", Icons.Material.Outlined.Article),
        new("采购", "报表", "/todo/vendor-detail-tb", "供应商明细账", "Vendor Detail Trial Balance", "每个供应商期初、逐笔发生和期末余额", Icons.Material.Outlined.MenuBook),
        new("采购", "报表", "/todo/vendor-order-detail", "供应商订单明细", "Vendor - Order Detail", "未完成采购订单按供应商、按预计收货日期列出", Icons.Material.Outlined.PendingActions),
        new("采购", "报表", "/todo/vendor-top", "供应商采购排行", "Vendor - Top 10 List", "期间内采购额或余额最大的供应商", Icons.Material.Outlined.Leaderboard),
        new("采购", "报表", "/todo/vendor-item-purchases", "供应商商品采购", "Vendor/Item Purchases", "从每个供应商买了哪些商品、多少数量和金额", Icons.Material.Outlined.TableView),
        // 银行
        new("银行", "银行账户", "/bank/accounts", "银行账户", "Bank Accounts", "银行账户币种、科目与实时余额", Icons.Material.Outlined.AccountBalance),
        new("银行", "银行账户", "/bank/entries", "银行账户分类账分录", "Bank Account Ledger Entries", "银行收支流水与对账状态", Icons.Material.Outlined.ReceiptLong),
        new("银行", "银行账户", "/todo/check-entries", "支票分类账分录", "Check Ledger Entries", "开出支票的登记、作废和兑付状态", Icons.Material.Outlined.Money),
        new("银行", "对账", "/bank/reconciliations", "银行对账", "Bank Acc. Reconciliations", "银行对账单自动/手动勾兑与过账", Icons.Material.Outlined.FactCheck),
        new("银行", "对账", "/todo/payment-reconciliations", "付款对账日记账", "Payment Reconciliation Journals", "导入银行流水，自动匹配客户收款、供应商付款并过账", Icons.Material.Outlined.Rule),
        new("银行", "报表", "/todo/bank-detail-tb", "银行账户明细账", "Bank Acc. - Detail Trial Bal.", "每个银行账户期初、逐笔收支和期末余额", Icons.Material.Outlined.MenuBook),
        new("银行", "报表", "/todo/cash-flow-forecast", "现金流量预测", "Cash Flow Forecasts", "按应收、应付、订单和预算预测未来现金余额", Icons.Material.Outlined.ShowChart),
        new("银行", "设置", "/todo/bank-match-rules", "文本到科目映射", "Text-to-Account Mapping", "银行流水摘要含某些文字时自动对应到科目或往来方", Icons.Material.Outlined.Rule),
        new("银行", "设置", "/todo/bank-formats", "银行导入导出格式", "Bank Export/Import Setup", "银行对账单文件格式（CSV、CAMT、MT940 等）", Icons.Material.Outlined.ImportExport),
        // 存货
        new("存货", "资料", "/gl/items", "商品", "Items", "商品主数据、类别筛选与库存分析", Icons.Material.Outlined.Inventory2),
        new("存货", "资料", "/items/categories", "商品类别", "Item Categories", "商品层级分类与统计树", Icons.Material.Outlined.FolderOpen),
        new("存货", "资料", "/items/charges", "商品附加费", "Item Charges", "运费、关税等附加费分摊项", Icons.Material.Outlined.LocalShipping),
        new("存货", "资料", "/items/templates", "商品模板", "Item Templates", "新建商品的默认参数模板", Icons.Material.Outlined.ContentCopy),
        new("存货", "资料", "/items/prices", "价格表", "Price Lists", "商品的销售价、采购价：按客户/供应商、币种、数量和日期", Icons.Material.Outlined.Sell),
        new("存货", "资料", "/settings/locations", "仓库", "Locations", "仓库主数据与负库存检查", Icons.Material.Outlined.Store),
        new("存货", "仓库作业", "/todo/inventory-receipts", "库存收货单", "Invt. Receipts", "非采购入库：草稿、过账，科目由单头业务过账组决定", Icons.Material.Outlined.MoveToInbox),
        new("存货", "仓库作业", "/todo/inventory-shipments", "库存发货单", "Invt. Shipments", "非销售出库：领用、报损，草稿、过账", Icons.Material.Outlined.Outbox),
        new("存货", "仓库作业", "/todo/transfers", "调拨单", "Transfer Orders", "仓库之间移库：一步直接过账，或发货—在途—收货两步", Icons.Material.Outlined.CompareArrows),
        new("存货", "仓库作业", "/items/adjustments", "库存调整单", "Item Journal", "直接增减商品数量：盘盈盘亏、报损、领用", Icons.Material.Outlined.PlaylistAdd),
        new("存货", "仓库作业", "/todo/item-reclass", "重分类日记账", "Item Reclass. Journal", "改批号、到期日或仓库，不改数量和成本", Icons.Material.Outlined.DriveFileMove),
        new("存货", "仓库作业", "/items/counts","实物盘点", "Phys. Inventory", "按日期算账面数量，录入实盘数量，过账差异", Icons.Material.Outlined.Checklist),
        new("存货", "仓库作业", "/items/assembly", "物料清单与组装", "Assembly BOM", "成品的组件清单，组装时消耗组件、产出成品", Icons.Material.Outlined.Build),
        new("存货", "计划", "/items/planning", "补货计划", "Planning Worksheet", "按再订货点提出补货建议，生成采购订单", Icons.Material.Outlined.ShoppingCart),
        new("存货", "计划", "/todo/item-availability", "商品可用量", "Item Availability", "按仓库、按期间看在库、在途、已订购和已承诺数量", Icons.Material.Outlined.EventNote),
        new("存货", "账簿", "/gl/ile", "商品分类账", "Item Ledger Entries", "库存数量进出流水与分析", Icons.Material.Outlined.SwapVert),
        new("存货", "账簿", "/gl/values", "价值分录", "Value Entries", "商品成本变动与调整明细", Icons.Material.Outlined.Paid),
        new("存货", "账簿", "/gl/tracking", "批号/序列号", "Item Tracking", "按批号/序列号查在库数量、到期日和进出", Icons.Material.Outlined.QrCode2),
        new("存货", "账簿", "/todo/item-applications", "商品应用分录", "Item Application Entries", "每笔出库用掉了哪笔入库、多少数量", Icons.Material.Outlined.Link),
        new("存货", "账簿", "/todo/phys-ledger", "实物盘点分类账", "Phys. Inventory Ledger Entries", "每次盘点的账面数、实盘数和差异", Icons.Material.Outlined.FactCheck),
        new("存货", "账簿", "/todo/item-registers", "商品登记簿", "Item Registers", "每次过账生成的商品分录和价值分录区间", Icons.Material.Outlined.Book),
        new("存货", "报表", "/gl/inventory-movement", "收发存汇总", "Inventory Movement", "期间内各商品期初、收入、发出、期末的数量和金额", Icons.Material.Outlined.SyncAlt),
        new("存货", "报表", "/gl/stock-card", "存货明细账", "Item Stock Card", "一个商品逐笔收、发、结存的数量和金额", Icons.Material.Outlined.MenuBook),
        new("存货", "报表", "/gl/inventory-valuation", "存货估值", "Inventory Valuation", "截至指定日期的预期与实际存货成本", Icons.Material.Outlined.Inventory),
        new("存货", "报表", "/gl/inventory-cost-spec", "存货估值—成本构成", "Invt. Valuation - Cost Spec.", "按直接/间接/重估/差异拆解存货成本", Icons.Material.Outlined.Layers),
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
        // 税务
        new("税务", "账簿", "/tax/entries", "增值税分录", "VAT Entries", "销项、进项与结算增值税明细", Icons.Material.Outlined.ReceiptLong),
        new("税务", "报表", "/tax/statement", "增值税报表", "VAT Statement", "按税码与标签汇总增值税报表", Icons.Material.Outlined.Summarize),
        new("税务", "申报", "/tax/returns", "增值税申报", "VAT Returns", "各期增值税申报表生成与提交", Icons.Material.Outlined.AssignmentTurnedIn),
        new("税务", "申报", "/tax/periods", "增值税申报期间", "VAT Return Periods", "月度税务申报期间开闭管理", Icons.Material.Outlined.DateRange),
        new("税务", "期末", "/tax/settlement", "计算并过账增值税结算", "Calc. and Post VAT Settlement", "结转当期销项与进项增值税", Icons.Material.Outlined.PlaylistAddCheck),
        new("税务", "预扣税", "/tax/wht", "预扣税分录", "WHT Entries", "付款预扣税明细与凭证汇总", Icons.Material.Outlined.RequestQuote),
        new("税务", "设置", "/tax/calculator", "税额试算", "Tax Calculator", "按税种与单据实时试算税基税额", Icons.Material.Outlined.Calculate),
        new("税务", "设置", "/setup/vat", "增值税过账设置", "VAT Posting Setup", "税率、计算类型、分配行与未实现税配置", Icons.Material.Outlined.Percent),
        // 设置
        new("设置", "系统", "/settings/bc-config", "系统设置与维度", "BC Setup & Dimensions", "总账/销/采/存货设置、用户窗口、维度与单位变体", Icons.Material.Outlined.Tune),
        new("设置", "总账", "/setup/reason-codes", "原因代码", "Reason Codes", "单据与分录使用的业务原因代码", Icons.Material.Outlined.HelpOutline),
        new("设置", "过账设置", "/setup/general", "一般过账设置", "General Posting Setup", "业务组 × 产品组映射损益与暂估科目", Icons.Material.Outlined.GridOn),
        new("设置", "过账设置", "/setup/inventory", "存货过账设置", "Inventory Posting Setup", "仓库 × 存货组映射存货与暂估科目", Icons.Material.Outlined.Warehouse),
        new("设置", "过账设置", "/setup/customer-groups", "客户过账组", "Customer Posting Groups", "客户过账组映射应收账款科目", Icons.Material.Outlined.PersonOutline),
        new("设置", "过账设置", "/setup/vendor-groups", "供应商过账组", "Vendor Posting Groups", "供应商过账组映射应付账款科目", Icons.Material.Outlined.LocalShipping),
        new("设置", "收付款", "/setup/payment-terms", "付款条件和催收条件", "Payment / Reminder / Fin. Charge Terms", "付款期限、现金折扣、催款与利息规则", Icons.Material.Outlined.EventNote),
        new("设置", "收付款", "/setup/bank-groups", "银行账户过账组", "Bank Account Posting Groups", "银行账户过账组映射总账科目", Icons.Material.Outlined.AccountBalanceWallet),
        new("设置", "往来", "/setup/party-lookups", "客户 / 供应商代码表", "Party Lookup Codes", "销售员、付款方式、运输与价格组代码", Icons.Material.Outlined.ListAlt),
    ];

    /// Detail pages: path prefix → (list page path, label for the record).
    static readonly (string Prefix, string Parent, string Label)[] Details =
    [
        ("/gl/financial-reports/", "/gl/financial-reports", "报表"), ("/gl/fr-drill/", "/gl/financial-reports", "钻取"),
        ("/gl/doc/", "/gl", "单据"), ("/gl/items/", "/gl/items", "商品"), ("/items/counts/", "/items/counts", "盘点单"), ("/items/adjustments/", "/items/adjustments", "调整单"),("/items/revaluation/", "/items/revaluation", "重估"), ("/gl/tracking/", "/gl/tracking", "商品"),
        ("/tax/returns/", "/tax/returns", "申报"),
        ("/ar/customers/", "/ar/customers", "客户"), ("/ar/entries/", "/ar/entries", "分录"), ("/ap/vendors/", "/ap/vendors", "供应商"),
        ("/ap/entries/", "/ap/entries", "分录"), ("/bank/accounts/", "/bank/accounts", "银行账户"), ("/bank/reconciliations/", "/bank/reconciliations", "对账单"),
    ];

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    /// A page by its path, or by path + "?side=" (one list page that 销售 and 采购 each open for their side);
    /// a bare path of such a page resolves to its first entry.
    public static PageInfo? Page(string path) =>
        All.FirstOrDefault(x => x.Path == path) ?? All.FirstOrDefault(x => x.Path.StartsWith(path + "?"))
        ?? (path == "/settings" ? All.First(x => x.Path == "/settings/bc-config") : null);

    /// The menu key of an address: its path, plus ?side= when the menu has an entry for that side.
    public static string KeyOf(string uri)
    {
        var path = PathOf(uri);
        var query = new Uri(uri).Query;
        var side = System.Web.HttpUtility.ParseQueryString(query)["side"];
        return side != null && All.Any(x => x.Path == $"{path}?side={side}") ? $"{path}?side={side}" : path;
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

    public static string ModuleHome(string module) => All.First(x => x.Module == module && !IsTodo(x)).Path;

    /// A menu entry whose page isn't built yet: it opens the placeholder page.
    public static bool IsTodo(PageInfo p) => p.Path.StartsWith("/todo/");
}
