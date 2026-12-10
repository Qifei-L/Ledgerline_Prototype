using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, section, path, Chinese name, BC English name, what it is (one line), icon.
public record PageInfo(string Module, string Group, string Path, string Name, string En, string What, string Icon);

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    static string[] AllModules => L.Cached<string[]>(() => [L.T("General ledger"), L.T("Sales"), L.T("Purchases"), L.T("Bank"), L.T("Inventory"), L.T("Warehouse"), L.T("Manufacturing (menu)"), L.T("Project"), L.T("Service"), L.T("Fixed assets (menu)"), L.T("Human resources"), L.T("Document pages"), L.T("Approvals"), L.T("Tax"), L.T("Settings")]);

    /// Developer mode (Settings > Company and system > Developer mode): tick the placeholder pages to show one by one; those not ticked are all hidden,
    /// and modules and settings areas left with only hidden pages are hidden with them. Whole-app: the prototype has one user.
    public static bool IsShown(PageInfo p) => !IsOptional(p) || (_shown.Contains(p.Path) && !Dropped.ContainsKey(p.Path));

    /// Placeholder pages decided not to be built, and the alternative: marked "Will not build" in developer mode, cannot be ticked and do not enter the menu.
    static Dictionary<string, string> Dropped => L.Cached<Dictionary<string, string>>(() => new()
    {
        ["/todo/gl-journals"] = L.T("Use the voucher"),
        ["/todo/gl-recurring"] = L.T("Later through the background job queue"),
        ["/todo/gl-standard-journals"] = L.T("Use copy document"),
        ["/todo/allocation-accounts"] = L.T("To be added to the voucher later"),
        ["/todo/cash-receipts"] = L.T("Use the receipt document"),
        ["/todo/payment-journals"] = L.T("Use the payment document"),
        ["/todo/posted-sales-shipments"] = L.T("Use posted documents filtered by type"),
        ["/todo/posted-sales-invoices"] = L.T("Use posted documents filtered by type"),
        ["/todo/posted-return-receipts"] = L.T("Use posted documents filtered by type"),
        ["/todo/posted-purchase-receipts"] = L.T("Use posted documents filtered by type"),
        ["/todo/posted-purchase-invoices"] = L.T("Use posted documents filtered by type"),
        ["/todo/posted-return-shipments"] = L.T("Use posted documents filtered by type"),
        ["/todo/sales-archive"] = L.T("Change log is recorded"),
        ["/todo/purchase-archive"] = L.T("Change log is recorded"),
    });
    public static string? DroppedNote(PageInfo p) => Dropped.GetValueOrDefault(p.Path);

    public static void SetShown(IEnumerable<PageInfo> pages, bool on)
    {
        foreach (var p in pages.Where(p => IsOptional(p) && !Dropped.ContainsKey(p.Path)))
            if (on) _shown.Add(p.Path); else _shown.Remove(p.Path);
        _visible = null; _modules = null;
    }

    /// A top-menu module (not a settings area).
    public static bool IsTopModule(string module) => AllModules.Contains(module);

    /// Pages that are done but not normally put in the menu (for audit and troubleshooting): like placeholder pages they only show when ticked in developer mode, where they are marked "Done".
    static readonly HashSet<string> DevOnly = ["/gl/registers"];
    public static bool IsDevOnly(PageInfo p) => DevOnly.Contains(p.Path);
    /// Pages that are only half done, and what is still missing: first put them into developer mode, where they are marked "Half done" and show only when ticked.
    static Dictionary<string, string> HalfDone => L.Cached<Dictionary<string, string>>(() => new()
    {
        ["/gl/budget-matrix"] = L.T("Can be compared; budgets cannot be edited yet"),
    });
    public static string? HalfDoneNote(PageInfo p) => HalfDone.GetValueOrDefault(p.Path);
    static bool IsOptional(PageInfo p) => IsTodo(p) || IsDevOnly(p) || HalfDone.ContainsKey(p.Path);

    /// Pages listed on the Developer mode page: placeholders and the finished pages kept out of the menu.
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
    static List<PageInfo> Everything => L.Cached<List<PageInfo>>(() => [
        // G/L
        new(L.T("General ledger"), L.T("Ledgers"), "/gl/coa", L.T("Chart of accounts"), "Chart of Accounts", L.T("Account hierarchy, turnover and balance drill-down"), Icons.Material.Outlined.AccountTree),
        new(L.T("General ledger"), L.T("Ledgers"), "/todo/gl-account-categories", L.T("Account categories"), "G/L Account Categories", L.T("Main and sub categories of accounts; financial statements take figures by category"), Icons.Material.Outlined.Category),
        new(L.T("General ledger"), L.T("Ledgers"), "/gl/entries", L.T("G/L entries"), "General Ledger Entries", L.T("Append-only general ledger detail with multi-dimension filters"), Icons.Material.Outlined.ListAlt),
        new(L.T("General ledger"), L.T("Ledgers"), "/gl/registers", L.T("G/L register"), "G/L Registers", L.T("Entry ranges created by each posting"), Icons.Material.Outlined.Book),
        new(L.T("General ledger"), L.T("Journals"), "/gl/vouchers", L.T("Voucher document"), "Vouchers", L.T("Enter vouchers by hand: draft, edit, post"), Icons.Material.Outlined.EditNote),
        new(L.T("General ledger"), L.T("Journals"), "/todo/gl-journals", L.T("General journals"), "General Journals", L.T("Enter G/L vouchers by hand, post in batches"), Icons.Material.Outlined.EditNote),
        new(L.T("General ledger"), L.T("Journals"), "/todo/gl-recurring", L.T("Recurring journals"), "Recurring General Journals", L.T("Vouchers generated repeatedly at a fixed interval (amortization, accruals)"), Icons.Material.Outlined.EventRepeat),
        new(L.T("General ledger"), L.T("Journals"), "/todo/gl-standard-journals", L.T("Standard journals"), "Standard General Journals", L.T("Save frequently used vouchers as templates to call up next time"), Icons.Material.Outlined.ContentCopy),
        new(L.T("General ledger"), L.T("Journals"), "/todo/allocation-accounts", L.T("Allocation accounts"), "Allocation Accounts", L.T("Spread an expense over several accounts and departments by fixed shares or by balance"), Icons.Material.Outlined.CallSplit),
        new(L.T("General ledger"), L.T("Reports"), "/gl/tb", L.T("Trial balance (columns)"), "Trial Balance", L.T("Trial balance with opening, period and closing columns"), Icons.Material.Outlined.Balance),
        new(L.T("General ledger"), L.T("Reports"), "/gl/detail-ledger", L.T("Account details"), "Detail Trial Balance", L.T("Entry-by-entry turnover and balance of one or more accounts"), Icons.Material.Outlined.MenuBook),
        new(L.T("General ledger"), L.T("Reports"), "/gl/financial-reports", L.T("Financial reports"), "Financial Reports", L.T("Drillable reports such as balance sheet and income statement"), Icons.Material.Outlined.Assessment),
        new(L.T("General ledger"), L.T("Reports"), "/gl/by-dimension", L.T("Balances by dimension"), "G/L Balance by Dimension", L.T("Cross-tab by department, project or month"), Icons.Material.Outlined.TableChart),
        new(L.T("General ledger"), L.T("Reports"), "/gl/budget-matrix", L.T("Balance / budget"), "G/L Balance/Budget", L.T("Compare actual turnover with budget by month"), Icons.Material.Outlined.CompareArrows),
        new(L.T("General ledger"), L.T("Reports"), "/todo/analysis-views", L.T("Analysis views"), "Analysis Views", L.T("Pre-summarize entries by chosen dimensions for multi-dimension analysis"), Icons.Material.Outlined.ViewInAr),
        new(L.T("General ledger"), L.T("Reports"), "/todo/analysis-by-dim", L.T("Analysis by analysis view"), "Analysis by Dimensions", L.T("Cross drill-down by dimension and period on an analysis view"), Icons.Material.Outlined.PivotTableChart),
        new(L.T("General ledger"), L.T("Deferral"), "/gl/deferral-templates", L.T("Deferral template"), "Deferral Templates", L.T("Over how many periods income or expense is spread, whether it starts in the posting month or the next, and which deferral account it goes to"), Icons.Material.Outlined.EventRepeat),
        new(L.T("General ledger"), L.T("Deferral"), "/gl/deferrals", L.T("Deferral list"), "Deferral Schedules", L.T("Total deferral of each document line, recognized and unrecognized amounts, reconciled by deferral account"), Icons.Material.Outlined.ViewTimeline),
        new(L.T("General ledger"), L.T("Deferral"), "/todo/deferral-summary", L.T("Deferral summary"), "G/L Deferral Summary", L.T("Opening, amortization and balance of each deferral account"), Icons.Material.Outlined.Summarize),
        new(L.T("General ledger"), L.T("Sustainability"), "/todo/sust-accounts", L.T("Emission accounts"), "Sustainability Accounts", L.T("Emission accounts by scope 1, 2 and 3"), Icons.Material.Outlined.EnergySavingsLeaf),
        new(L.T("General ledger"), L.T("Sustainability"), "/todo/sust-journals", L.T("Emission journals"), "Sustainability Journals", L.T("Record emissions from electricity, fuel, travel and so on"), Icons.Material.Outlined.EditNote),
        new(L.T("General ledger"), L.T("Sustainability"), "/todo/sust-entries", L.T("Emission entries"), "Sustainability Ledger Entries", L.T("Posted emission details (carbon dioxide, methane, nitrous oxide)"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("General ledger"), L.T("Sustainability"), "/todo/sust-report", L.T("Emission reports"), "Emissions Report", L.T("Emissions totaled by scope, period and department"), Icons.Material.Outlined.Assessment),
        new(L.T("General ledger"), L.T("Group"), "/todo/ic-partners", L.T("Intercompany"), "Intercompany", L.T("Companies in a group invoice each other, the counterpart documents are created automatically and reconciled"), Icons.Material.Outlined.SwapCalls),
        new(L.T("General ledger"), L.T("Group"), "/todo/consolidation", L.T("Consolidation"), "Consolidation", L.T("Combine several company books and eliminate intercompany balances into a consolidated report"), Icons.Material.Outlined.Layers),
        new(L.T("General ledger"), L.T("Cost accounting"), "/todo/cost-types", L.T("Cost types"), "Cost Types", L.T("Cost categories carried from G/L accounts into cost accounting"), Icons.Material.Outlined.Category),
        new(L.T("General ledger"), L.T("Cost accounting"), "/todo/cost-centers", L.T("Cost centers and cost objects"), "Cost Centers / Cost Objects", L.T("Departments, products and projects that costs are collected to"), Icons.Material.Outlined.AccountTree),
        new(L.T("General ledger"), L.T("Cost accounting"), "/todo/cost-allocations", L.T("Cost allocation"), "Cost Allocations", L.T("Spread costs to other cost centers by share or driver"), Icons.Material.Outlined.CallSplit),
        new(L.T("General ledger"), L.T("Cost accounting"), "/todo/cost-entries", L.T("Cost entries"), "Cost Entries", L.T("Details and allocation results in cost accounting"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("General ledger"), L.T("Budget (menu)"), "/todo/gl-budgets", L.T("G/L budgets"), "G/L Budgets", L.T("Prepare budgets by account, month and dimension"), Icons.Material.Outlined.Savings),
        new(L.T("General ledger"), L.T("Period end"), "/todo/gl-periods", L.T("Accounting periods"), "Accounting Periods", L.T("Open and close fiscal years and periods"), Icons.Material.Outlined.CalendarMonth),
        new(L.T("General ledger"), L.T("Period end"), "/gl/close", L.T("Close profit and loss"), "Close Income Statement", L.T("Carry the annual profit or loss to retained earnings"), Icons.Material.Outlined.Lock),
        new(L.T("General ledger"), L.T("Foreign currency"), "/gl/currencies", L.T("Currency exchange rates"), "Currencies", L.T("Exchange rate table and exchange gain/loss accounts"), Icons.Material.Outlined.CurrencyExchange),
        new(L.T("General ledger"), L.T("Foreign currency"), "/gl/exch-adjust", L.T("Currency revaluation"), "Exch. Rate Adjustment", L.T("Revalue open foreign-currency balances and bank balances at month end; past revaluations are listed below"), Icons.Material.Outlined.Autorenew),
        new(L.T("General ledger"), L.T("Foreign currency"), "/todo/exch-rate-services", L.T("Automatic rate updates"), "Exch. Rate Update Services", L.T("Fetch rates on a schedule from central banks or rate websites"), Icons.Material.Outlined.CloudDownload),
        new(L.T("General ledger"), L.T("Foreign currency"), "/todo/fcy-balance", L.T("Foreign currency balances"), "Foreign Currency Balance", L.T("Foreign-currency balances of partners, banks and accounts with the local currency conversion"), Icons.Material.Outlined.AccountBalance),
        new(L.T("General ledger"), L.T("Tools"), "/gl/navigate", L.T("Find entries"), "Find Entries", L.T("Locate ledger entries by document no."), Icons.Material.Outlined.ManageSearch),
        new(L.T("General ledger"), L.T("Tools"), "/gl", L.T("Posted documents"), "Posted Documents", L.T("List and details of posted documents"), Icons.Material.Outlined.Description),
        new(L.T("General ledger"), L.T("Tools"), "/gl/change-log", L.T("Change log"), "Change Log Entries", L.T("Audit of changes to master data and configuration fields"), Icons.Material.Outlined.ManageHistory),
        new(L.T("General ledger"), L.T("Tools"), "/todo/audit-file-export", L.T("Audit file export"), "Audit File Export (SAF-T)", L.T("Export general ledger, partner and document data to tax audit standards"), Icons.Material.Outlined.FileDownload),
        // Sales
        new(L.T("Sales"), L.T("Customer"), "/ar/customers", L.T("Customer"), "Customers", L.T("Customer master data, balances and credit overview"), Icons.Material.Outlined.Person),
        new(L.T("Sales"), L.T("Customer"), "/todo/customer-invoice-discounts", L.T("Customer invoice discounts"), "Customer Invoice Discounts", L.T("Discount to a customer by total document amount"), Icons.Material.Outlined.Loyalty),
        new(L.T("Sales"), L.T("Document"), "/todo/sales-quotes", L.T("Sales quotes"), "Sales Quotes", L.T("Quotes to customers; can be converted into sales orders"), Icons.Material.Outlined.RequestQuote),
        new(L.T("Sales"), L.T("Document"), "/trade/orders?side=sales", L.T("Sales order"), "Sales Orders", L.T("Customer orders: ship and invoice, in several parts if needed"), Icons.Material.Outlined.ShoppingBag),
        new(L.T("Sales"), L.T("Document"), "/todo/sales-blanket", L.T("Blanket sales orders"), "Blanket Sales Orders", L.T("Long-term framework orders, converted into sales orders in parts as needed"), Icons.Material.Outlined.Inventory),
        new(L.T("Sales"), L.T("Document"), "/trade/invoices?side=sales", L.T("Sales invoice"), "Sales Invoices", L.T("Direct invoicing: draft, post"), Icons.Material.Outlined.Receipt),
        new(L.T("Sales"), L.T("Document"), "/todo/standard-sales-codes", L.T("Standard sales codes"), "Standard Sales Codes", L.T("Fixed lines that are often used for a customer, filled in with one click when making a document"), Icons.Material.Outlined.PlaylistAdd),
        new(L.T("Sales"), L.T("Posted"), "/todo/posted-sales-shipments", L.T("Posted sales shipments"), "Posted Sales Shipments", L.T("Shipment records created after an order is shipped"), Icons.Material.Outlined.LocalShipping),
        new(L.T("Sales"), L.T("Posted"), "/todo/posted-sales-invoices", L.T("Posted sales invoices"), "Posted Sales Invoices", L.T("Posted sales invoices; can be reversed or corrected"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Sales"), L.T("Posted"), "/todo/sales-archive", L.T("Sales document archive"), "Archived Sales Documents", L.T("Earlier versions left by each change or print of quotes and orders"), Icons.Material.Outlined.History),
        new(L.T("Sales"), L.T("Posted"), "/todo/posted-return-receipts", L.T("Posted return receipts"), "Posted Return Receipts", L.T("Records of goods taken back on sales returns"), Icons.Material.Outlined.AssignmentReturned),
        new(L.T("Sales"), L.T("Payment received"), "/todo/cash-receipts", L.T("Receipt journal"), "Cash Receipt Journals", L.T("Record customer receipts and apply them to invoices"), Icons.Material.Outlined.Payments),
        new(L.T("Sales"), L.T("Payment received"), "/todo/direct-debit", L.T("Direct debit"), "Direct Debit Collections", L.T("Debit the customer's account directly with the customer's authorization"), Icons.Material.Outlined.AccountBalanceWallet),
        new(L.T("Sales"), L.T("Payment received"), "/trade/applications?side=customer", L.T("Application document"), "Apply Customer Entries", L.T("Apply customer receipts, credit memos and invoices to each other: draft, post, reverse, correct"), Icons.Material.Outlined.Link),
        new(L.T("Sales"), L.T("Ledgers"), "/ar/entries", L.T("Customer ledger entry"), "Customer Ledger Entries", L.T("Customer invoices, credit memos, receipts and open balances"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Sales"), L.T("Ledgers"), "/ar/detailed", L.T("Detailed customer ledger entries"), "Detailed Cust. Ledg. Entries", L.T("Details of application, discounts, tolerance and exchange differences"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("Sales"), L.T("Returns and adjustments"), "/trade/credit-memos?side=sales", L.T("Sales credit memo"), "Credit Memos", L.T("Sales credit memos: draft, post and apply"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Sales"), L.T("Returns and adjustments"), "/trade/debit-notes?side=sales", L.T("Sales debit memo"), "Debit Notes", L.T("Sales debit memos: increase amounts and item charges"), Icons.Material.Outlined.PostAdd),
        new(L.T("Sales"), L.T("Returns and adjustments"), "/trade/return-orders?side=sales", L.T("Sales return order"), "Return Orders", L.T("Sales returns: receive and ship, credit memos and reconciliation"), Icons.Material.Outlined.AssignmentReturn),
        new(L.T("Sales"), L.T("Collections"), "/ar/reminders", L.T("Reminder"), "Reminders", L.T("Reminders by level for overdue invoices, with additional fees"), Icons.Material.Outlined.NotificationsActive),
        new(L.T("Sales"), L.T("Collections"), "/ar/finance-charges", L.T("Finance charge memo"), "Finance Charge Memos", L.T("Charge overdue interest by days overdue"), Icons.Material.Outlined.Percent),
        new(L.T("Sales"), L.T("Reports"), "/ar/aging", L.T("Receivables aging"), "Aged Accounts Receivable", L.T("Customer receivables aging by due date bands"), Icons.Material.Outlined.HourglassBottom),
        new(L.T("Sales"), L.T("Reports"), "/ar/statement", L.T("Customer statements"), "Customer Statement", L.T("Create partner statements by customer and period"), Icons.Material.Outlined.Article),
        new(L.T("Sales"), L.T("Delivery"), "/todo/order-promising", L.T("Order promising"), "Order Promising", L.T("Work out the delivery dates that can be promised from available stock and replenishment"), Icons.Material.Outlined.EventAvailable),
        new(L.T("Sales"), L.T("Delivery"), "/todo/reservations", L.T("Reservation entries"), "Reservation Entries", L.T("Which stock, in-transit and purchases are reserved for which order"), Icons.Material.Outlined.BookmarkBorder),
        new(L.T("Sales"), L.T("Delivery"), "/todo/shipping-agent-services", L.T("Shipping agent services"), "Shipping Agent Services", L.T("Shipping agent service times and handling days, used to work out delivery dates"), Icons.Material.Outlined.LocalShipping),
        new(L.T("Sales"), L.T("Budget (menu)"), "/todo/sales-budgets", L.T("Sales budgets"), "Sales Budgets", L.T("Prepare sales quantity and amount budgets by customer, item and month"), Icons.Material.Outlined.Savings),
        new(L.T("Sales"), L.T("Subscriptions"), "/todo/sub-customer-contracts", L.T("Customer subscription contracts"), "Customer Subscription Contracts", L.T("Customer contracts invoiced automatically by month or year"), Icons.Material.Outlined.Autorenew),
        new(L.T("Sales"), L.T("Subscriptions"), "/todo/sub-vendor-contracts", L.T("Vendor subscription contracts"), "Vendor Subscription Contracts", L.T("The matching vendor subscription costs"), Icons.Material.Outlined.SyncAlt),
        new(L.T("Sales"), L.T("Subscriptions"), "/todo/sub-packages", L.T("Subscription packages"), "Subscription Packages", L.T("Package contents, billing cycle and price"), Icons.Material.Outlined.Inventory2),
        new(L.T("Sales"), L.T("Subscriptions"), "/todo/sub-billing", L.T("Recurring billing"), "Recurring Billing", L.T("Create invoices in bulk for billing periods that are due"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Sales"), L.T("Customer relationships"), "/todo/crm-contacts", L.T("Contact"), "Contacts", L.T("Company and person contacts; can be converted into customers or vendors"), Icons.Material.Outlined.Person),
        new(L.T("Sales"), L.T("Customer relationships"), "/todo/crm-opportunities", L.T("Opportunities"), "Opportunities", L.T("Stage, amount and win probability of sales opportunities"), Icons.Material.Outlined.TrendingUp),
        new(L.T("Sales"), L.T("Customer relationships"), "/todo/crm-campaigns", L.T("Campaigns"), "Campaigns", L.T("Campaign targets, costs and the sales they bring"), Icons.Material.Outlined.Campaign),
        new(L.T("Sales"), L.T("Customer relationships"), "/todo/crm-interactions", L.T("Interaction log"), "Interaction Log Entries", L.T("Records of calls, emails, visits and other contacts"), Icons.Material.Outlined.History),
        new(L.T("Sales"), L.T("Reports"), "/todo/customer-detail-tb", L.T("Customer ledger"), "Customer Detail Trial Balance", L.T("Opening, entry-by-entry turnover and closing balance of each customer"), Icons.Material.Outlined.MenuBook),
        new(L.T("Sales"), L.T("Reports"), "/todo/customer-order-detail", L.T("Customer order details"), "Customer - Order Detail", L.T("Open sales orders listed by customer and ship date"), Icons.Material.Outlined.PendingActions),
        new(L.T("Sales"), L.T("Reports"), "/todo/customer-top", L.T("Customer sales ranking"), "Customer - Top 10 List", L.T("Customers with the largest sales or balances in the period"), Icons.Material.Outlined.Leaderboard),
        new(L.T("Sales"), L.T("Reports"), "/todo/customer-item-sales", L.T("Customer item sales"), "Customer/Item Sales", L.T("Which items each customer bought, with quantity and amount"), Icons.Material.Outlined.TableView),
        // Purchases
        new(L.T("Purchases"), L.T("Vendor"), "/ap/vendors", L.T("Vendor"), "Vendors", L.T("Vendor master data and payable balance overview"), Icons.Material.Outlined.Store),
        new(L.T("Purchases"), L.T("Vendor"), "/todo/vendor-invoice-discounts", L.T("Vendor invoice discounts"), "Vendor Invoice Discounts", L.T("Discount obtained from a vendor by total document amount"), Icons.Material.Outlined.Loyalty),
        new(L.T("Purchases"), L.T("Document"), "/todo/purchase-quotes", L.T("Purchase quotes"), "Purchase Quotes", L.T("Request quotes from vendors; can be converted into purchase orders"), Icons.Material.Outlined.RequestQuote),
        new(L.T("Purchases"), L.T("Document"), "/trade/orders?side=purchase", L.T("Purchase order"), "Purchase Orders", L.T("Place orders with vendors: receive and invoice, in several parts if needed"), Icons.Material.Outlined.ShoppingCart),
        new(L.T("Purchases"), L.T("Document"), "/todo/purchase-blanket", L.T("Blanket purchase orders"), "Blanket Purchase Orders", L.T("Long-term framework orders, converted into purchase orders in parts as needed"), Icons.Material.Outlined.Inventory),
        new(L.T("Purchases"), L.T("Document"), "/trade/invoices?side=purchase", L.T("Purchase invoice"), "Purchase Invoices", L.T("Record vendor invoices directly: draft, post"), Icons.Material.Outlined.Receipt),
        new(L.T("Purchases"), L.T("Document"), "/todo/standard-purchase-codes", L.T("Standard purchase codes"), "Standard Purchase Codes", L.T("Fixed lines that are often used for a vendor, filled in with one click when making a document"), Icons.Material.Outlined.PlaylistAdd),
        new(L.T("Purchases"), L.T("Document"), "/todo/requisitions", L.T("Requisition worksheet"), "Requisition Worksheet", L.T("Combine replenishment and requests, create purchase orders in bulk"), Icons.Material.Outlined.PlaylistAddCheck),
        new(L.T("Purchases"), L.T("Posted"), "/todo/posted-purchase-receipts", L.T("Posted purchase receipts"), "Posted Purchase Receipts", L.T("Receipt records created after an order is received"), Icons.Material.Outlined.MoveToInbox),
        new(L.T("Purchases"), L.T("Posted"), "/todo/posted-purchase-invoices", L.T("Posted purchase invoices"), "Posted Purchase Invoices", L.T("Posted purchase invoices; can be reversed or corrected"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Purchases"), L.T("Posted"), "/todo/purchase-archive", L.T("Purchase document archive"), "Archived Purchase Documents", L.T("Earlier versions left by each change or print of quotes and orders"), Icons.Material.Outlined.History),
        new(L.T("Purchases"), L.T("Posted"), "/todo/posted-return-shipments", L.T("Posted return shipments"), "Posted Return Shipments", L.T("Records of goods sent back on purchase returns"), Icons.Material.Outlined.AssignmentReturn),
        new(L.T("Purchases"), L.T("Payment"), "/todo/payment-journals", L.T("Payment journal"), "Payment Journals", L.T("Record vendor payments and apply them to invoices"), Icons.Material.Outlined.Payments),
        new(L.T("Purchases"), L.T("Payment"), "/todo/suggest-payments", L.T("Suggest vendor payments"), "Suggest Vendor Payments", L.T("Pick the invoices to pay by due date and discount date"), Icons.Material.Outlined.EventAvailable),
        new(L.T("Purchases"), L.T("Payment"), "/todo/payment-export", L.T("Payment file export"), "Payment Export", L.T("Create bank-importable files from payments; manage vendor bank accounts"), Icons.Material.Outlined.FileDownload),
        new(L.T("Purchases"), L.T("Payment"), "/trade/applications?side=vendor", L.T("Application document"), "Apply Vendor Entries", L.T("Apply vendor payments, credit memos and invoices to each other: draft, post, reverse, correct"), Icons.Material.Outlined.Link),
        new(L.T("Purchases"), L.T("Ledgers"), "/ap/entries", L.T("Vendor ledger entries"), "Vendor Ledger Entries", L.T("Vendor invoices, credit memos, payments and open balances"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Purchases"), L.T("Ledgers"), "/ap/detailed", L.T("Detailed vendor ledger entries"), "Detailed Vendor Ledg. Entries", L.T("Details of application, discounts, tolerance and exchange differences"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("Purchases"), L.T("Returns and adjustments"), "/trade/credit-memos?side=purchase", L.T("Purchase credit memo"), "Credit Memos", L.T("Purchase credit memos: draft, post and apply"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Purchases"), L.T("Returns and adjustments"), "/trade/debit-notes?side=purchase", L.T("Purchase debit memo"), "Debit Notes", L.T("Purchase debit memos: increase amounts and item charges"), Icons.Material.Outlined.PostAdd),
        new(L.T("Purchases"), L.T("Returns and adjustments"), "/trade/return-orders?side=purchase", L.T("Purchase return order"), "Return Orders", L.T("Purchase returns: ship and receive, credit memos and reconciliation"), Icons.Material.Outlined.AssignmentReturn),
        new(L.T("Purchases"), L.T("Reports"), "/ap/aging", L.T("Payables aging"), "Aged Accounts Payable", L.T("Vendor payables aging by due date bands"), Icons.Material.Outlined.HourglassBottom),
        new(L.T("Purchases"), L.T("Reports"), "/ap/statement", L.T("Vendor statements"), "Vendor Statement", L.T("Create partner statements by vendor and period"), Icons.Material.Outlined.Article),
        new(L.T("Purchases"), L.T("Budget (menu)"), "/todo/purchase-budgets", L.T("Purchase budgets"), "Purchase Budgets", L.T("Prepare purchase quantity and amount budgets by vendor, item and month"), Icons.Material.Outlined.Savings),
        new(L.T("Purchases"), L.T("Reports"), "/todo/vendor-detail-tb", L.T("Vendor ledger"), "Vendor Detail Trial Balance", L.T("Opening, entry-by-entry turnover and closing balance of each vendor"), Icons.Material.Outlined.MenuBook),
        new(L.T("Purchases"), L.T("Reports"), "/todo/vendor-order-detail", L.T("Vendor order details"), "Vendor - Order Detail", L.T("Open purchase orders listed by vendor and expected receipt date"), Icons.Material.Outlined.PendingActions),
        new(L.T("Purchases"), L.T("Reports"), "/todo/vendor-top", L.T("Vendor purchase ranking"), "Vendor - Top 10 List", L.T("Vendors with the largest purchases or balances in the period"), Icons.Material.Outlined.Leaderboard),
        new(L.T("Purchases"), L.T("Reports"), "/todo/vendor-item-purchases", L.T("Vendor item purchases"), "Vendor/Item Purchases", L.T("Which items were bought from each vendor, with quantity and amount"), Icons.Material.Outlined.TableView),
        // Bank
        new(L.T("Bank"), L.T("Bank account"), "/bank/accounts", L.T("Bank account"), "Bank Accounts", L.T("Bank account currency, account and live balance"), Icons.Material.Outlined.AccountBalance),
        new(L.T("Bank"), L.T("Bank account"), "/bank/entries", L.T("Bank account ledger entries"), "Bank Account Ledger Entries", L.T("Bank transaction list and reconciliation status"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Bank"), L.T("Bank account"), "/todo/check-entries", L.T("Check ledger entries"), "Check Ledger Entries", L.T("Issued checks: registration, voiding and cashing status"), Icons.Material.Outlined.Money),
        new(L.T("Bank"), L.T("Bank account"), "/todo/bank-deposits", L.T("Bank deposit documents"), "Bank Deposits", L.T("Combine several receipts into one deposit to the bank"), Icons.Material.Outlined.AccountBalanceWallet),
        new(L.T("Bank"), L.T("Bank transactions"), "/bank/receipts", L.T("Receipt document"), "Receipts", L.T("Money received from customers: draft, post, then apply after posting"), Icons.Material.Outlined.Download),
        new(L.T("Bank"), L.T("Bank transactions"), "/bank/payments", L.T("Payment document"), "Payments", L.T("Money paid to vendors: draft, post, then apply after posting"), Icons.Material.Outlined.Upload),
        new(L.T("Bank"), L.T("Bank transactions"), "/bank/transfers", L.T("Transfer voucher"), "Bank Transfers", L.T("Move money between two bank accounts"), Icons.Material.Outlined.SwapHoriz),
        new(L.T("Bank"), L.T("Reconciliation"), "/bank/reconciliations", L.T("Bank reconciliation"), "Bank Acc. Reconciliations", L.T("Match bank statements automatically or by hand and post"), Icons.Material.Outlined.FactCheck),
        new(L.T("Bank"), L.T("Reconciliation"), "/todo/payment-reconciliations", L.T("Payment reconciliation journal"), "Payment Reconciliation Journals", L.T("Import bank transactions, match customer receipts and vendor payments automatically and post"), Icons.Material.Outlined.Rule),
        new(L.T("Bank"), L.T("Reports"), "/todo/bank-detail-tb", L.T("Bank account details"), "Bank Acc. - Detail Trial Bal.", L.T("Opening, entry-by-entry receipts and payments and closing balance of each bank account"), Icons.Material.Outlined.MenuBook),
        new(L.T("Bank"), L.T("Reports"), "/todo/cash-flow-forecast", L.T("Cash flow forecast"), "Cash Flow Forecasts", L.T("Forecast future cash balances from receivables, payables, orders and budgets"), Icons.Material.Outlined.ShowChart),
        // Inventory
        new(L.T("Inventory"), L.T("Master data"), "/gl/items", L.T("Item"), "Items", L.T("Item master data, category filters and stock analysis"), Icons.Material.Outlined.Inventory2),
        new(L.T("Inventory"), L.T("Master data"), "/items/categories", L.T("Item categories"), "Item Categories", L.T("Item hierarchy and statistics tree"), Icons.Material.Outlined.FolderOpen),
        new(L.T("Inventory"), L.T("Master data"), "/items/charges", L.T("Item charges"), "Item Charges", L.T("Allocation items for freight, customs duty and other charges"), Icons.Material.Outlined.LocalShipping),
        new(L.T("Inventory"), L.T("Master data"), "/items/templates", L.T("Item template"), "Item Templates", L.T("Default parameter templates for new items"), Icons.Material.Outlined.ContentCopy),
        new(L.T("Inventory"), L.T("Master data"), "/items/prices", L.T("Price lists"), "Price Lists", L.T("Item sales and purchase prices by customer/vendor, currency, quantity and date"), Icons.Material.Outlined.Sell),
        new(L.T("Inventory"), L.T("Master data"), "/todo/price-worksheet", L.T("Price worksheet"), "Price Worksheet", L.T("Adjust sales and purchase prices in bulk"), Icons.Material.Outlined.PriceChange),
        new(L.T("Inventory"), L.T("Master data"), "/settings/locations", L.T("Warehouse"), "Locations", L.T("Warehouse master data and negative stock checks"), Icons.Material.Outlined.Store),
        new(L.T("Inventory"), L.T("Master data"), "/todo/lot-info", L.T("Lot information cards"), "Lot No. Information", L.T("Quality check, certificate, remarks and block of each lot"), Icons.Material.Outlined.QrCode2),
        new(L.T("Inventory"), L.T("Master data"), "/todo/serial-info", L.T("Serial number information cards"), "Serial No. Information", L.T("Status, remarks and block of each serial number"), Icons.Material.Outlined.QrCode2),
        new(L.T("Inventory"), L.T("Master data"), "/todo/sku", L.T("Stockkeeping units"), "Stockkeeping Units", L.T("Replenishment parameters and cost of an item in each warehouse separately"), Icons.Material.Outlined.Warehouse),
        new(L.T("Inventory"), L.T("Master data"), "/todo/item-substitutions", L.T("Item substitutions"), "Item Substitutions", L.T("Items that can replace one another when out of stock"), Icons.Material.Outlined.SwapHoriz),
        new(L.T("Inventory"), L.T("Master data"), "/todo/item-attributes", L.T("Item attributes"), "Item Attributes", L.T("Attributes such as color, size and material; filter items by attribute"), Icons.Material.Outlined.Label),
        new(L.T("Inventory"), L.T("Master data"), "/todo/nonstock-items", L.T("Catalog items"), "Catalog Items", L.T("Goods in vendor catalogs that have no item card yet"), Icons.Material.Outlined.MenuBook),
        new(L.T("Inventory"), L.T("Master data"), "/todo/item-references", L.T("Item references"), "Item References", L.T("Mapping of customer and vendor own item numbers and barcodes"), Icons.Material.Outlined.Link),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/items/receipts", L.T("Inventory receipt"), "Invt. Receipts", L.T("Non-purchase receipts: draft, post; accounts follow the header business posting group"), Icons.Material.Outlined.MoveToInbox),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/items/shipments", L.T("Inventory shipment"), "Invt. Shipments", L.T("Non-sales issues: consumption, scrapping; draft, post"), Icons.Material.Outlined.Outbox),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/items/transfers", L.T("Transfer order"), "Transfer Orders", L.T("Move stock between warehouses: posted directly in one step, or ship, in transit, receive in two steps"), Icons.Material.Outlined.CompareArrows),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/todo/item-reclass", L.T("Reclassification journal"), "Item Reclass. Journal", L.T("Change lot, expiry date or warehouse without changing quantity and cost"), Icons.Material.Outlined.DriveFileMove),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/items/counts",L.T("Physical count"), "Phys. Inventory", L.T("Work out book quantity by date, enter counted quantity, post differences"), Icons.Material.Outlined.Checklist),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/todo/counting-periods", L.T("Cycle counting periods"), "Phys. Invt. Counting Periods", L.T("Count regularly by sampling according to ABC class"), Icons.Material.Outlined.EventRepeat),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/items/assembly", L.T("Bill of materials and assembly"), "Assembly BOM", L.T("Component list of a finished item; assembly consumes components and produces the finished item"), Icons.Material.Outlined.Build),
        new(L.T("Inventory"), L.T("Warehouse operations"), "/todo/assembly-orders", L.T("Assembly orders"), "Assembly Orders", L.T("Create the assembly order first and then post; can link to sales order lines (assemble to order)"), Icons.Material.Outlined.Build),
        new(L.T("Inventory"), L.T("Planned"), "/items/planning", L.T("Replenishment plan (menu)"), "Planning Worksheet", L.T("Suggest replenishment by reorder point and create purchase orders"), Icons.Material.Outlined.ShoppingCart),
        new(L.T("Inventory"), L.T("Planned"), "/todo/demand-forecasts", L.T("Demand forecast"), "Demand Forecasts", L.T("Forecast sales by item, warehouse and month, for replenishment and manufacturing plans"), Icons.Material.Outlined.QueryStats),
        new(L.T("Inventory"), L.T("Planned"), "/todo/item-availability", L.T("Item availability"), "Item Availability", L.T("On-hand, in-transit, ordered and committed quantities by warehouse and period"), Icons.Material.Outlined.EventNote),
        new(L.T("Inventory"), L.T("Ledgers"), "/gl/ile", L.T("Item ledger"), "Item Ledger Entries", L.T("Stock quantity movement list and analysis"), Icons.Material.Outlined.SwapVert),
        new(L.T("Inventory"), L.T("Ledgers"), "/gl/values", L.T("Value entries"), "Value Entries", L.T("Item cost changes and adjustment details"), Icons.Material.Outlined.Paid),
        new(L.T("Inventory"), L.T("Ledgers"), "/gl/tracking", L.T("Lot / serial numbers"), "Item Tracking", L.T("On-hand quantity, expiry date and movements by lot / serial number"), Icons.Material.Outlined.QrCode2),
        new(L.T("Inventory"), L.T("Ledgers"), "/todo/item-applications", L.T("Item application entries"), "Item Application Entries", L.T("Which receipt each issue consumed, and how much"), Icons.Material.Outlined.Link),
        new(L.T("Inventory"), L.T("Ledgers"), "/todo/phys-ledger", L.T("Physical inventory ledger"), "Phys. Inventory Ledger Entries", L.T("Book quantity, counted quantity and difference of each count"), Icons.Material.Outlined.FactCheck),
        new(L.T("Inventory"), L.T("Ledgers"), "/todo/item-registers", L.T("Item register"), "Item Registers", L.T("Ranges of item entries and value entries created by each posting"), Icons.Material.Outlined.Book),
        new(L.T("Inventory"), L.T("Ledgers"), "/todo/item-tracing", L.T("Item tracing"), "Item Tracing", L.T("Where a lot / serial number was used and where it came from"), Icons.Material.Outlined.TravelExplore),
        new(L.T("Inventory"), L.T("Reports"), "/gl/inventory-movement", L.T("Stock summary"), "Inventory Movement", L.T("Opening, receipts, issues and closing quantity and amount of each item in the period"), Icons.Material.Outlined.SyncAlt),
        new(L.T("Inventory"), L.T("Reports"), "/gl/stock-card", L.T("Stock ledger"), "Item Stock Card", L.T("Entry-by-entry receipts, issues and balance quantity and amount of one item"), Icons.Material.Outlined.MenuBook),
        new(L.T("Inventory"), L.T("Reports"), "/gl/inventory-valuation", L.T("Inventory valuation"), "Inventory Valuation", L.T("Inventory cost as of a date: expected and actual cost in summary, direct, indirect, revaluation and variance by cost component"), Icons.Material.Outlined.Inventory),
        new(L.T("Inventory"), L.T("Reports"), "/gl/received-not-invoiced", L.T("Received not invoiced"), "Received Not Invoiced", L.T("Reconcile quantities received but not invoiced with accrued cost"), Icons.Material.Outlined.PendingActions),
        new(L.T("Inventory"), L.T("Reports"), "/todo/shipped-not-invoiced", L.T("Shipped not invoiced"), "Shipped Not Invoiced", L.T("Reconcile quantities shipped but not invoiced with accrued cost of sales"), Icons.Material.Outlined.PendingActions),
        new(L.T("Inventory"), L.T("Reports"), "/todo/inventory-gl-reconcile", L.T("Inventory to G/L reconciliation"), "Inventory to G/L Reconcile", L.T("Compare the inventory sub-ledger with the G/L balance by inventory account"), Icons.Material.Outlined.Rule),
        new(L.T("Inventory"), L.T("Reports"), "/todo/item-expiration", L.T("Lot expiry"), "Item Expiration", L.T("On-hand lots by expiry date bands; warns of near-expiry and expired lots"), Icons.Material.Outlined.EventBusy),
        new(L.T("Inventory"), L.T("Reports"), "/gl/item-charges-spec", L.T("Item charge details"), "Item Charges - Specification", L.T("Cost details of item charges allocated to items"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Inventory"), L.T("Reports"), "/gl/inventory-aging", L.T("Inventory aging"), "Inventory Aging", L.T("On-hand stock quantity and amount by receipt time bands"), Icons.Material.Outlined.HourglassBottom),
        new(L.T("Inventory"), L.T("Reports"), "/gl/sales-margin", L.T("Item sales margin"), "Sales Margin by Item", L.T("Sales revenue, cost of sales and margin of each item in the period"), Icons.Material.Outlined.TrendingUp),
        new(L.T("Inventory"), L.T("Period end"), "/gl/adjust", L.T("Adjust cost"), "Adjust Cost", L.T("Calculate and post inventory cost adjustments"), Icons.Material.Outlined.Tune),
        new(L.T("Inventory"), L.T("Period end"), "/items/revaluation", L.T("Inventory revaluation"), "Revaluation Journal", L.T("Revalue on-hand stock at a new unit cost and post the revaluation difference"), Icons.Material.Outlined.PriceChange),
        new(L.T("Inventory"), L.T("Period end"), "/todo/inventory-periods", L.T("Inventory periods"), "Inventory Periods", L.T("Once an inventory period is closed, stock cannot be posted in it"), Icons.Material.Outlined.EventAvailable),
        new(L.T("Inventory"), L.T("Period end"), "/todo/standard-cost-worksheet", L.T("Standard cost worksheet"), "Standard Cost Worksheet", L.T("Change standard costs in bulk and revalue"), Icons.Material.Outlined.Calculate),
        new(L.T("Inventory"), L.T("Period end"), "/todo/avg-cost-overview", L.T("Average cost calculation overview"), "Average Cost Calc. Overview", L.T("How the average cost is worked out step by step"), Icons.Material.Outlined.Insights),
        // Warehouse (BC: Warehouse Management)
        new(L.T("Warehouse"), L.T("Master data"), "/todo/whse-bins", L.T("Bins"), "Bins", L.T("Shelf positions in the warehouse, divided by zone"), Icons.Material.Outlined.GridView),
        new(L.T("Warehouse"), L.T("Master data"), "/todo/whse-bin-contents", L.T("Bin contents"), "Bin Contents", L.T("Which items are in each bin, and how many"), Icons.Material.Outlined.ViewModule),
        new(L.T("Warehouse"), L.T("Master data"), "/todo/whse-employees", L.T("Warehouse employees"), "Warehouse Employees", L.T("Who can receive, pick and put away in which warehouse"), Icons.Material.Outlined.Badge),
        new(L.T("Warehouse"), L.T("Inbound"), "/todo/whse-receipts", L.T("Warehouse receipts"), "Warehouse Receipts", L.T("Receive by purchase order, return and transfer arrival"), Icons.Material.Outlined.MoveToInbox),
        new(L.T("Warehouse"), L.T("Inbound"), "/todo/whse-putaways", L.T("Put-away"), "Put-aways", L.T("Put received goods into bins"), Icons.Material.Outlined.Upload),
        new(L.T("Warehouse"), L.T("Inbound"), "/todo/whse-cross-dock", L.T("Cross-docking"), "Cross-Dock Opportunities", L.T("Received goods are not put away but go straight to the order waiting to ship"), Icons.Material.Outlined.CallSplit),
        new(L.T("Warehouse"), L.T("Outbound"), "/todo/whse-shipments", L.T("Warehouse shipments"), "Warehouse Shipments", L.T("Ship by sales order, return and transfer"), Icons.Material.Outlined.Outbox),
        new(L.T("Warehouse"), L.T("Outbound"), "/todo/whse-picks", L.T("Pick"), "Picks", L.T("Pick the goods to ship from the bins"), Icons.Material.Outlined.Download),
        new(L.T("Warehouse"), L.T("In-warehouse"), "/todo/whse-movements", L.T("Bin movements"), "Movements", L.T("Move goods between bins without changing the warehouse"), Icons.Material.Outlined.SwapHoriz),
        new(L.T("Warehouse"), L.T("In-warehouse"), "/todo/whse-registered", L.T("Registered warehouse activities"), "Registered Whse. Activities", L.T("Completed put-aways, picks and movements"), Icons.Material.Outlined.TaskAlt),
        new(L.T("Warehouse"), L.T("Ledgers"), "/todo/whse-entries", L.T("Warehouse entries"), "Warehouse Entries", L.T("Quantity movements of each bin"), Icons.Material.Outlined.SwapVert),
        // Manufacturing (BC: Manufacturing)
        new(L.T("Manufacturing (menu)"), L.T("Master data"), "/todo/mfg-boms", L.T("Production BOMs"), "Production BOMs", L.T("Raw materials and quantities needed to produce a finished item"), Icons.Material.Outlined.AccountTree),
        new(L.T("Manufacturing (menu)"), L.T("Master data"), "/todo/mfg-routings", L.T("Routings"), "Routings", L.T("Operation sequence of production, work center and hours of each operation"), Icons.Material.Outlined.Route),
        new(L.T("Manufacturing (menu)"), L.T("Master data"), "/todo/mfg-work-centers", L.T("Work centers"), "Work Centers", L.T("Workshops and lines: capacity, calendar and unit cost"), Icons.Material.Outlined.Factory),
        new(L.T("Manufacturing (menu)"), L.T("Master data"), "/todo/mfg-machine-centers", L.T("Machine centers"), "Machine Centers", L.T("Individual machines under a work center"), Icons.Material.Outlined.PrecisionManufacturing),
        new(L.T("Manufacturing (menu)"), L.T("Master data"), "/todo/mfg-bom-versions", L.T("Production BOM versions"), "Production BOM Versions", L.T("Switch between BOMs of one product by effective date"), Icons.Material.Outlined.AccountTree),
        new(L.T("Manufacturing (menu)"), L.T("Master data"), "/todo/mfg-routing-versions", L.T("Routing version"), "Routing Versions", L.T("Switch between routings of one product by effective date"), Icons.Material.Outlined.Route),
        new(L.T("Manufacturing (menu)"), L.T("Production orders"), "/todo/mfg-planned", L.T("Planned production orders"), "Planned Prod. Orders", L.T("Production orders generated by planning and not yet confirmed"), Icons.Material.Outlined.EditCalendar),
        new(L.T("Manufacturing (menu)"), L.T("Production orders"), "/todo/mfg-released", L.T("Released production orders"), "Released Prod. Orders", L.T("In production: issue materials, report work, output"), Icons.Material.Outlined.PlayCircle),
        new(L.T("Manufacturing (menu)"), L.T("Production orders"), "/todo/mfg-finished", L.T("Finished production orders"), "Finished Prod. Orders", L.T("Production orders completed and closed"), Icons.Material.Outlined.CheckCircle),
        new(L.T("Manufacturing (menu)"), L.T("Journals"), "/todo/mfg-consumption", L.T("Consumption journal"), "Consumption Journal", L.T("Record raw materials issued to production"), Icons.Material.Outlined.Remove),
        new(L.T("Manufacturing (menu)"), L.T("Journals"), "/todo/mfg-output", L.T("Output journal"), "Output Journal", L.T("Record completed quantity and actual hours"), Icons.Material.Outlined.Add),
        new(L.T("Manufacturing (menu)"), L.T("Planned"), "/todo/mfg-planning", L.T("Planning worksheet"), "Planning Worksheet (MRP)", L.T("Explode the BOM by demand and suggest production and purchases"), Icons.Material.Outlined.CalendarMonth),
        new(L.T("Manufacturing (menu)"), L.T("Planned"), "/todo/mfg-order-planning", L.T("Order planning"), "Order Planning", L.T("See what material is missing for a specific sales order and whether to buy or produce"), Icons.Material.Outlined.Assignment),
        new(L.T("Manufacturing (menu)"), L.T("Subcontracted work"), "/todo/mfg-subcontracting", L.T("Subcontracting worksheet"), "Subcontracting Worksheet", L.T("Create subcontracting purchase orders for operations handed to outside manufacturers"), Icons.Material.Outlined.Engineering),
        new(L.T("Manufacturing (menu)"), L.T("Ledgers"), "/todo/mfg-capacity-entries", L.T("Capacity ledger entries"), "Capacity Ledger Entries", L.T("Actual hours and cost used by each operation"), Icons.Material.Outlined.Timer),
        new(L.T("Manufacturing (menu)"), L.T("Reports"), "/todo/mfg-wip", L.T("Work in progress valuation"), "Inventory Valuation - WIP", L.T("Work-in-progress cost on unfinished production orders"), Icons.Material.Outlined.Inventory),
        new(L.T("Manufacturing (menu)"), L.T("Reports"), "/todo/mfg-load", L.T("Work center load"), "Work Center Load", L.T("Capacity and scheduled load of each work center by period"), Icons.Material.Outlined.Speed),
        // Projects (BC: Projects / Jobs)
        new(L.T("Project"), L.T("Project"), "/todo/jobs", L.T("Project"), "Projects", L.T("Job cards: customer, tasks, budget and progress"), Icons.Material.Outlined.Work),
        new(L.T("Project"), L.T("Project"), "/todo/job-planning", L.T("Job planning lines"), "Project Planning Lines", L.T("Resources, items, expenses and billing amount planned for each task"), Icons.Material.Outlined.ViewTimeline),
        new(L.T("Project"), L.T("Project"), "/todo/job-journals", L.T("Job journal"), "Project Journals", L.T("Record actual hours, materials and expenses to the job"), Icons.Material.Outlined.EditNote),
        new(L.T("Project"), L.T("Resources"), "/todo/resources", L.T("Resources"), "Resources", L.T("People and equipment: unit cost, unit price and capacity"), Icons.Material.Outlined.Groups),
        new(L.T("Project"), L.T("Resources"), "/todo/time-sheets", L.T("Timesheets"), "Time Sheets", L.T("Record hours of each resource on each job by week"), Icons.Material.Outlined.Schedule),
        new(L.T("Project"), L.T("Ledgers"), "/todo/job-entries", L.T("Job ledger entries"), "Project Ledger Entries", L.T("Actual cost and revenue incurred on jobs"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Project"), L.T("Ledgers"), "/todo/resource-entries", L.T("Resource ledger entries"), "Resource Ledger Entries", L.T("Quantity each resource actually used and invoiced"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("Project"), L.T("Period end"), "/todo/job-wip", L.T("Calculate and post job work in progress"), "Calc. and Post Project WIP", L.T("Recognize work in progress and revenue by completion progress"), Icons.Material.Outlined.Calculate),
        new(L.T("Project"), L.T("Reports"), "/todo/job-actual-budget", L.T("Job actual vs. budget"), "Project Actual to Budget", L.T("Budget, actual and difference of each job task"), Icons.Material.Outlined.CompareArrows),
        // Service (BC: Service Management)
        new(L.T("Service"), L.T("Master data"), "/todo/service-items", L.T("Service items"), "Service Items", L.T("Equipment sold to customers that needs repair and maintenance, with warranty period"), Icons.Material.Outlined.Devices),
        new(L.T("Service"), L.T("Document"), "/todo/service-quotes", L.T("Service quotes"), "Service Quotes", L.T("Repair quotes; can be converted into service orders"), Icons.Material.Outlined.RequestQuote),
        new(L.T("Service"), L.T("Document"), "/todo/service-orders", L.T("Service orders"), "Service Orders", L.T("Repair work orders: fault, dispatch, materials and hours"), Icons.Material.Outlined.Handyman),
        new(L.T("Service"), L.T("Document"), "/todo/service-invoices", L.T("Service invoices"), "Service Invoices", L.T("Invoice service fees directly"), Icons.Material.Outlined.Receipt),
        new(L.T("Service"), L.T("Contracts"), "/todo/service-contracts", L.T("Service contracts"), "Service Contracts", L.T("Maintenance contracts: scope, interval and invoicing by period"), Icons.Material.Outlined.Description),
        new(L.T("Service"), L.T("Contracts"), "/todo/service-contract-quotes", L.T("Service contract quotes"), "Service Contract Quotes", L.T("Quotes before a contract is signed"), Icons.Material.Outlined.NoteAdd),
        new(L.T("Service"), L.T("Dispatch"), "/todo/service-dispatch", L.T("Dispatch board"), "Dispatch Board", L.T("Assign service orders to technicians and schedule times"), Icons.Material.Outlined.Assignment),
        new(L.T("Service"), L.T("Posted"), "/todo/posted-service-shipments", L.T("Posted service shipments"), "Posted Service Shipments", L.T("Records issued when a service order is completed"), Icons.Material.Outlined.LocalShipping),
        new(L.T("Service"), L.T("Posted"), "/todo/posted-service-invoices", L.T("Posted service invoices"), "Posted Service Invoices", L.T("Posted service invoice records"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Service"), L.T("Ledgers"), "/todo/service-entries", L.T("Service ledger entries"), "Service Ledger Entries", L.T("Materials, hours and invoicing of each service item and contract"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("Service"), L.T("Ledgers"), "/todo/warranty-entries", L.T("Warranty entries"), "Warranty Ledger Entries", L.T("Cost of free repairs within the warranty period"), Icons.Material.Outlined.VerifiedUser),
        // Fixed assets (BC: Fixed Assets)
        new(L.T("Fixed assets (menu)"), L.T("Master data"), "/todo/fixed-assets", L.T("Fixed assets (menu)"), "Fixed Assets", L.T("Asset cards: category, location, owner, depreciation method"), Icons.Material.Outlined.Business),
        new(L.T("Fixed assets (menu)"), L.T("Master data"), "/todo/fa-classes", L.T("Fixed asset classes"), "FA Classes / Subclasses", L.T("Asset classification: buildings, equipment, vehicles and so on"), Icons.Material.Outlined.FolderOpen),
        new(L.T("Fixed assets (menu)"), L.T("Master data"), "/todo/fa-insurance", L.T("Fixed asset insurance"), "FA Insurance", L.T("Policies, insured amounts and which assets are insured"), Icons.Material.Outlined.VerifiedUser),
        new(L.T("Fixed assets (menu)"), L.T("Master data"), "/todo/depreciation-books", L.T("Depreciation books"), "Depreciation Books", L.T("Book depreciation and tax depreciation are calculated separately"), Icons.Material.Outlined.MenuBook),
        new(L.T("Fixed assets (menu)"), L.T("Journals"), "/todo/fa-journals", L.T("Fixed asset journal"), "FA G/L Journals", L.T("Post acquisition, improvement, impairment and disposal"), Icons.Material.Outlined.EditNote),
        new(L.T("Fixed assets (menu)"), L.T("Journals"), "/todo/fa-calc-depreciation", L.T("Calculate depreciation"), "Calculate Depreciation", L.T("Calculate and post depreciation in bulk by period"), Icons.Material.Outlined.Calculate),
        new(L.T("Fixed assets (menu)"), L.T("Journals"), "/todo/fa-maintenance", L.T("Maintenance registration"), "Maintenance", L.T("Repair and maintenance cost of assets"), Icons.Material.Outlined.Build),
        new(L.T("Fixed assets (menu)"), L.T("Ledgers"), "/todo/fa-entries", L.T("Fixed asset ledger entries"), "FA Ledger Entries", L.T("Acquisition, depreciation and disposal details of each asset"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Fixed assets (menu)"), L.T("Ledgers"), "/todo/fa-maintenance-entries", L.T("Maintenance ledger entries"), "Maintenance Ledger Entries", L.T("Repair cost details of each asset"), Icons.Material.Outlined.FormatListBulleted),
        new(L.T("Fixed assets (menu)"), L.T("Reports"), "/todo/fa-book-value", L.T("Asset book values"), "FA - Book Value", L.T("Changes in cost, accumulated depreciation and net value in the period"), Icons.Material.Outlined.Assessment),
        new(L.T("Fixed assets (menu)"), L.T("Reports"), "/todo/fa-projected", L.T("Depreciation forecast"), "FA - Projected Value", L.T("Depreciation and net value of future periods"), Icons.Material.Outlined.ShowChart),
        // Documents
        new(L.T("Document pages"), L.T("Document pages"), "/todo/documents", L.T("All documents"), "Documents", L.T("Uploaded contracts, invoices and voucher attachments; find by partner, document or period"), Icons.Material.Outlined.FolderCopy),
        new(L.T("Document pages"), L.T("Document pages"), "/todo/documents-unlinked", L.T("Unlinked documents"), "Unlinked Documents", L.T("Files uploaded but not yet attached to a document or partner"), Icons.Material.Outlined.LinkOff),
        new(L.T("Document pages"), L.T("Document pages"), "/todo/notes-links", L.T("Notes and links"), "Notes & Links", L.T("Remarks and URLs on any record"), Icons.Material.Outlined.StickyNote2),
        new(L.T("Document pages"), L.T("Electronic documents"), "/todo/e-documents", L.T("Electronic documents"), "E-Documents", L.T("Creation, sending, receiving and status of e-invoices"), Icons.Material.Outlined.CloudSync),
        // Human resources (BC: Human Resources)
        new(L.T("Human resources"), L.T("Employees"), "/todo/employees", L.T("Employees"), "Employees", L.T("Employee records, departments, positions and contact details"), Icons.Material.Outlined.Person),
        new(L.T("Human resources"), L.T("Employees"), "/todo/employee-absences", L.T("Absence registration"), "Employee Absences", L.T("Leave, sick leave and other absence records"), Icons.Material.Outlined.EventBusy),
        new(L.T("Human resources"), L.T("Employees"), "/todo/employee-qualifications", L.T("Qualifications and contracts"), "Qualifications / Contracts", L.T("Employee qualifications, employment contracts and expiry reminders"), Icons.Material.Outlined.Description),
        new(L.T("Human resources"), L.T("Ledgers"), "/todo/employee-entries", L.T("Employee ledger entries"), "Employee Ledger Entries", L.T("Open balance of employee reimbursements and advances"), Icons.Material.Outlined.ReceiptLong),
        // Approvals (BC: Approvals / Workflows)
        new(L.T("Approvals"), L.T("Approvals"), "/todo/approvals-mine", L.T("Awaiting my approval"), "Requests to Approve", L.T("Documents waiting for my approval or rejection"), Icons.Material.Outlined.Inbox),
        new(L.T("Approvals"), L.T("Approvals"), "/todo/approvals-sent", L.T("My submitted approvals"), "Approval Request Entries", L.T("Approvals I started and their progress"), Icons.Material.Outlined.Send),
        new(L.T("Approvals"), L.T("Approvals"), "/todo/approvals-log", L.T("Approval log"), "Posted Approval Entries", L.T("History of completed approvals"), Icons.Material.Outlined.History),
        // Tax
        new(L.T("Tax"), L.T("Ledgers"), "/tax/entries", L.T("VAT entries list"), "VAT Entries", L.T("Output, input and settlement VAT details"), Icons.Material.Outlined.ReceiptLong),
        new(L.T("Tax"), L.T("Reports"), "/tax/statement", L.T("VAT statement"), "VAT Statement", L.T("VAT report summarized by tax code and tag"), Icons.Material.Outlined.Summarize),
        new(L.T("Tax"), L.T("Returns"), "/tax/returns", L.T("VAT returns (menu)"), "VAT Returns", L.T("Create and submit the VAT return of each period"), Icons.Material.Outlined.AssignmentTurnedIn),
        new(L.T("Tax"), L.T("Returns"), "/tax/periods", L.T("VAT return periods"), "VAT Return Periods", L.T("Open and close monthly tax return periods"), Icons.Material.Outlined.DateRange),
        new(L.T("Tax"), L.T("Period end"), "/tax/settlement", L.T("Calculate and post VAT settlement"), "Calc. and Post VAT Settlement", L.T("Carry the period's output and input VAT forward"), Icons.Material.Outlined.PlaylistAddCheck),
        new(L.T("Tax"), L.T("Withholding tax"), "/tax/wht", L.T("Withholding tax entries list"), "WHT Entries", L.T("Withholding tax on payments: details and voucher summary"), Icons.Material.Outlined.RequestQuote),
        new(L.T("Tax"), L.T("Tools"), "/tax/calculator", L.T("Tax trial calculation"), "Tax Calculator", L.T("Trial-calculate tax base and tax amount live by tax type and document"), Icons.Material.Outlined.Calculate),
        new(L.T("Tax"), L.T("Import and export statistics"), "/todo/intrastat", L.T("EU import and export statistics"), "Intrastat", L.T("Statistical reporting of goods moving within the EU"), Icons.Material.Outlined.Public),
        // Settings: the drop-down menu holds only 6 areas; one page per area, and the settings in an area have Module = the area name
        new(L.T("Settings"), L.T("Settings"), "/settings/area/system", L.T("Company and system"), L.T("Setup · Company and system"), L.T("Company information, system parameters, numbering rules, language and extensions"), Icons.Material.Outlined.Business),
        new(L.T("Settings"), L.T("Settings"), "/settings/area/users", L.T("Users and permissions"), L.T("Setup · Users and permissions"), L.T("Users, roles, approval workflows and personal settings"), Icons.Material.Outlined.ManageAccounts),
        new(L.T("Settings"), L.T("Settings"), "/settings/area/posting", L.T("Posting setup"), L.T("Setup · Posting setup"), L.T("Which account each business combination maps to"), Icons.Material.Outlined.GridOn),
        new(L.T("Settings"), L.T("Settings"), "/settings/area/rules", L.T("Business rules"), L.T("Setup · Business rules"), L.T("Payment and collection terms, code tables, parallel currencies and foreign currency rounding, tax rules"), Icons.Material.Outlined.Rule),
        new(L.T("Settings"), L.T("Settings"), "/settings/area/output", L.T("Printing, documents and integration"), L.T("Setup · Printing, documents and integration"), L.T("Print formats, document sending, document categories and external connections"), Icons.Material.Outlined.Print),
        new(L.T("Settings"), L.T("Settings"), "/settings/area/data", L.T("Data and audit"), L.T("Setup · Data and audit"), L.T("Data retention, compression, sensitive fields and privacy"), Icons.Material.Outlined.Policy),
        new(L.T("Company and system"), L.T("Company"), "/todo/company-info", L.T("Company information"), "Company Information", L.T("Company name, address, tax ID, bank details and logo, used when printing documents"), Icons.Material.Outlined.Business),
        new(L.T("Company and system"), L.T("Company"), "/settings/companies", L.T("Company management"), "Companies", L.T("Create, copy, rename and archive companies"), Icons.Material.Outlined.Apartment),
        new(L.T("Company and system"), L.T("Company"), "/settings/bc-config", L.T("System settings and dimensions"), "BC Setup & Dimensions", L.T("G/L, sales, purchase and inventory setup, user windows, dimensions and unit variants"), Icons.Material.Outlined.Tune),
        new(L.T("Company and system"), L.T("System"), "/todo/no-series", L.T("Number series"), "No. Series", L.T("Numbering rules and current number of each document type"), Icons.Material.Outlined.FormatListNumbered),
        new(L.T("Company and system"), L.T("System"), "/todo/languages", L.T("Languages"), "Languages / Translations", L.T("Languages and translations of the interface and printed documents"), Icons.Material.Outlined.Language),
        new(L.T("Company and system"), L.T("System"), "/todo/job-queue", L.T("Job queue"), "Job Queue", L.T("Scheduled tasks: automatic posting, sending, rate updates"), Icons.Material.Outlined.WorkHistory),
        new(L.T("Company and system"), L.T("System"), "/todo/extensions", L.T("Extension management"), "Extension Management", L.T("Install and uninstall plug-ins and apps"), Icons.Material.Outlined.Extension),
        new(L.T("Company and system"), L.T("System"), "/settings/developer", L.T("Developer mode"), "Developer Mode", L.T("Show placeholders for features not built yet, to see the whole picture"), Icons.Material.Outlined.Code),
        new(L.T("Users and permissions"), L.T("Users"), "/settings/users", L.T("Users"), "Users", L.T("User accounts, their roles in each company and status"), Icons.Material.Outlined.Person),
        new(L.T("Users and permissions"), L.T("Users"), "/settings/roles", L.T("Roles and permissions"), "Permission Sets", L.T("Which modules and data a role can see and change"), Icons.Material.Outlined.AdminPanelSettings),
        new(L.T("Users and permissions"), L.T("Users"), "/settings/my", L.T("My settings"), "My Settings", L.T("My account, roles in each company, default company and password"), Icons.Material.Outlined.ManageAccounts),
        new(L.T("Users and permissions"), L.T("Approvals"), "/settings/approvals", L.T("Approval workflow setup"), "Workflows", L.T("Which documents, above what amount, need whose approval"), Icons.Material.Outlined.AccountTree),
        new(L.T("Users and permissions"), L.T("Approvals"), "/settings/approval-delegates", L.T("Delegate approvers"), "Approval Substitutes", L.T("When an approver is away, who approves for them and in which dates"), Icons.Material.Outlined.ManageAccounts),
        new(L.T("Users and permissions"), L.T("Home and notifications"), "/todo/role-centers", L.T("Home role center"), "Role Centers", L.T("Pending counts and key indicator cards shown by role"), Icons.Material.Outlined.Dashboard),
        new(L.T("Users and permissions"), L.T("Home and notifications"), "/todo/notifications", L.T("Notifications and to-dos"), "Notifications / User Tasks", L.T("Documents due, approval reminders, tasks assigned to me"), Icons.Material.Outlined.NotificationsNone),
        new(L.T("Posting setup"), L.T("General ledger"), "/setup/general", L.T("General posting setup"), "General Posting Setup", L.T("Business group × product group maps income statement and accrual accounts"), Icons.Material.Outlined.GridOn),
        new(L.T("Posting setup"), L.T("General ledger"), "/setup/gen-bus-groups", L.T("Gen. business posting group"), "Gen. Business Posting Groups", L.T("By partner: domestic, export, import and so on"), Icons.Material.Outlined.Groups),
        new(L.T("Posting setup"), L.T("General ledger"), "/setup/gen-prod-groups", L.T("General product posting groups"), "Gen. Product Posting Groups", L.T("By item and service: finished goods, services and so on"), Icons.Material.Outlined.Category),
        new(L.T("Posting setup"), L.T("General ledger"), "/setup/reason-codes", L.T("Reason code"), "Reason Codes", L.T("Business reason codes used on documents and entries"), Icons.Material.Outlined.HelpOutline),
        new(L.T("Posting setup"), L.T("General ledger"), "/todo/dimension-combinations", L.T("Dimension combination restrictions"), "Dimension Combinations", L.T("Which dimension values cannot be used together"), Icons.Material.Outlined.Rule),
        new(L.T("Posting setup"), L.T("Partners and banks"), "/setup/customer-groups", L.T("Customer posting group"), "Customer Posting Groups", L.T("Customer posting groups map to receivables accounts"), Icons.Material.Outlined.PersonOutline),
        new(L.T("Posting setup"), L.T("Partners and banks"), "/setup/vendor-groups", L.T("Vendor posting group"), "Vendor Posting Groups", L.T("Vendor posting groups map to payables accounts"), Icons.Material.Outlined.LocalShipping),
        new(L.T("Posting setup"), L.T("Partners and banks"), "/setup/bank-groups", L.T("Bank account posting group"), "Bank Account Posting Groups", L.T("Bank account posting groups map to G/L accounts"), Icons.Material.Outlined.AccountBalanceWallet),
        new(L.T("Posting setup"), L.T("Inventory and assets"), "/setup/inventory", L.T("Inventory posting setup"), "Inventory Posting Setup", L.T("Warehouse × inventory group maps inventory and accrual accounts"), Icons.Material.Outlined.Warehouse),
        new(L.T("Posting setup"), L.T("Inventory and assets"), "/setup/inventory-groups", L.T("Inventory posting groups"), "Inventory Posting Groups", L.T("By inventory type: raw materials, merchandise and so on"), Icons.Material.Outlined.Inventory2),
        new(L.T("Posting setup"), L.T("Inventory and assets"), "/todo/fa-posting-groups", L.T("Fixed asset posting groups"), "FA Posting Groups", L.T("Cost, accumulated depreciation, depreciation expense and disposal gain/loss accounts"), Icons.Material.Outlined.GridOn),
        new(L.T("Posting setup"), L.T("Tax"), "/setup/vat", L.T("VAT posting setup"), "VAT Posting Setup", L.T("Rates, calculation types, allocation lines and unrealized tax setup"), Icons.Material.Outlined.Percent),
        new(L.T("Business rules"), L.T("Receipts and payments"), "/setup/payment-terms", L.T("Payment terms and collection terms"), "Payment / Reminder / Fin. Charge Terms", L.T("Payment periods, cash discounts, reminders and interest rules"), Icons.Material.Outlined.EventNote),
        new(L.T("Business rules"), L.T("Receipts and payments"), "/setup/party-lookups", L.T("Customer / vendor code tables"), "Party Lookup Codes", L.T("Codes for salespeople, payment methods, shipping and price groups"), Icons.Material.Outlined.ListAlt),
        new(L.T("Business rules"), L.T("Foreign currency"), "/gl/parallel-currencies", L.T("Parallel currency"), "Additional Reporting Currency", L.T("The book also keeps accounts in one or more other currencies at the same time, such as a group reporting currency"), Icons.Material.Outlined.Layers),
        new(L.T("Business rules"), L.T("Foreign currency"), "/todo/currency-invoice-rounding", L.T("Invoice rounding precision"), "Invoice Rounding Precision", L.T("To how many decimals each currency's invoice total is rounded (such as 0.05, 1) and the rounding direction"), Icons.Material.Outlined.Straighten),
        new(L.T("Business rules"), L.T("Foreign currency"), "/todo/currency-appln-rounding", L.T("Application rounding"), "Appln. Rounding Precision", L.T("Rounding difference allowed when documents in different currencies are applied to each other"), Icons.Material.Outlined.Tune),
        new(L.T("Business rules"), L.T("Foreign currency"), "/todo/currency-payment-tolerance", L.T("Payment tolerance by currency"), "Payment Tolerance by Currency", L.T("Percentage and maximum amount of under- or overpayment allowed for each currency"), Icons.Material.Outlined.PriceCheck),
        new(L.T("Business rules"), L.T("Tax"), "/todo/vat-rate-change", L.T("VAT rate changes"), "VAT Rate Change Tool", L.T("When rates change, switch items, posting groups and open documents to the new rate in bulk"), Icons.Material.Outlined.PriceChange),
        new(L.T("Business rules"), L.T("Tax"), "/todo/non-deductible-vat", L.T("Non-deductible VAT"), "Non-Deductible VAT", L.T("Share of input tax that cannot be deducted, charged to cost or expense"), Icons.Material.Outlined.Percent),
        new(L.T("Business rules"), L.T("Bank"), "/todo/bank-match-rules", L.T("Text-to-account mapping"), "Text-to-Account Mapping", L.T("Map bank transaction descriptions containing certain text to accounts or partners automatically"), Icons.Material.Outlined.Rule),
        new(L.T("Printing, documents and integration"), L.T("Printing and sending"), "/todo/report-selections", L.T("Report selection and layout"), "Report Selections / Layouts", L.T("Which print format each document uses, custom layouts"), Icons.Material.Outlined.Print),
        new(L.T("Printing, documents and integration"), L.T("Printing and sending"), "/todo/document-sending", L.T("Document sending"), "Document Sending Profiles", L.T("Email accounts and sending methods (email, print, e-document)"), Icons.Material.Outlined.Email),
        new(L.T("Printing, documents and integration"), L.T("Printing and sending"), "/todo/scheduled-reports", L.T("Scheduled reports and report inbox"), "Scheduled Reports / Report Inbox", L.T("Reports are generated on a schedule and the results go into the inbox"), Icons.Material.Outlined.Schedule),
        new(L.T("Printing, documents and integration"), L.T("Document pages"), "/todo/document-types", L.T("Document categories"), "Document Types", L.T("Classification and mandatory requirements for contracts, invoices, bank slips and so on"), Icons.Material.Outlined.Label),
        new(L.T("Printing, documents and integration"), L.T("Document pages"), "/todo/document-retention", L.T("Retention period"), "Retention Policies", L.T("How many years each type of document is kept and what happens on expiry"), Icons.Material.Outlined.Schedule),
        new(L.T("Printing, documents and integration"), L.T("Integration"), "/todo/bank-formats", L.T("Bank import and export formats"), "Bank Export/Import Setup", L.T("Bank statement file formats (CSV, CAMT, MT940 and so on)"), Icons.Material.Outlined.ImportExport),
        new(L.T("Printing, documents and integration"), L.T("Integration"), "/todo/webhooks", "Webhook", "Webhook Subscriptions", L.T("Push events such as document posting to external systems"), Icons.Material.Outlined.CloudSync),
        new(L.T("Printing, documents and integration"), L.T("Integration"), "/todo/ecommerce-shops", L.T("Online stores"), "Shopify Shops", L.T("Connected web shops: item, stock and price sync settings"), Icons.Material.Outlined.Storefront),
        new(L.T("Printing, documents and integration"), L.T("Integration"), "/todo/ecommerce-orders", L.T("Online order sync"), "Shop Orders", L.T("Orders pulled back from web shops, converted into sales orders or invoices"), Icons.Material.Outlined.CloudSync),
        new(L.T("Data and audit"), L.T("Data"), "/todo/retention-policies", L.T("Data retention policy"), "Retention Policies", L.T("How long logs, attachments and other data are kept"), Icons.Material.Outlined.DeleteSweep),
        new(L.T("Data and audit"), L.T("Data"), "/todo/date-compression", L.T("Date compression"), "Date Compression", L.T("Merge old years' detailed entries into summaries to reduce data"), Icons.Material.Outlined.Compress),
        new(L.T("Data and audit"), L.T("Data"), "/todo/field-monitoring", L.T("Field monitoring"), "Field Monitoring", L.T("Remind when a sensitive field (such as a bank account number) is changed"), Icons.Material.Outlined.Sensors),
        new(L.T("Data and audit"), L.T("Data"), "/todo/data-privacy", L.T("Data classification and privacy requests"), "Data Classification / Privacy", L.T("Mark sensitive data, handle personal data access and deletion requests"), Icons.Material.Outlined.PrivacyTip),
    ]);

    /// Detail pages: path prefix → (list page path, label for the record).
    static (string Prefix, string Parent, string Label)[] Details => L.Cached<(string Prefix, string Parent, string Label)[]>(() => [
        ("/gl/financial-reports/", "/gl/financial-reports", L.T("Reports")), ("/gl/fr-drill/", "/gl/financial-reports", L.T("Drill down")),
        ("/gl/doc/", "/gl", L.T("Document")), ("/gl/vouchers/", "/gl/vouchers", L.T("Voucher document")), ("/gl/currencies/", "/gl/currencies", L.T("Currency")),
        ("/trade/orders/sales/", "/trade/orders?side=sales", L.T("Sales order")), ("/trade/orders/purchase/", "/trade/orders?side=purchase", L.T("Purchase order")),
        ("/trade/invoices/sales/", "/trade/invoices?side=sales", L.T("Sales invoice")), ("/trade/invoices/purchase/", "/trade/invoices?side=purchase", L.T("Purchase invoice")), ("/gl/items/", "/gl/items", L.T("Item")), ("/items/counts/", "/items/counts", L.T("Inventory counts")), ("/items/receipts/", "/items/receipts", L.T("Receipt")), ("/items/shipments/", "/items/shipments", L.T("Shipment")), ("/items/transfers/", "/items/transfers", L.T("Transfer order")),("/items/revaluation/", "/items/revaluation", L.T("Revaluation")), ("/gl/tracking/", "/gl/tracking", L.T("Item")),
        ("/trade/credit-memos/sales/", "/trade/credit-memos?side=sales", L.T("Sales credit memo")), ("/trade/credit-memos/purchase/", "/trade/credit-memos?side=purchase", L.T("Purchase credit memo")),
        ("/trade/debit-notes/sales/", "/trade/debit-notes?side=sales", L.T("Sales debit memo")), ("/trade/debit-notes/purchase/", "/trade/debit-notes?side=purchase", L.T("Purchase debit memo")),
        ("/trade/return-orders/sales/", "/trade/return-orders?side=sales", L.T("Sales return order")), ("/trade/return-orders/purchase/", "/trade/return-orders?side=purchase", L.T("Purchase return order")),
        ("/tax/returns/", "/tax/returns", L.T("Returns")),
        ("/trade/applications/", "/trade/applications", L.T("Application document")),
        ("/ar/customers/", "/ar/customers", L.T("Customer")), ("/ar/entries/", "/ar/entries", L.T("Entries")), ("/ap/vendors/", "/ap/vendors", L.T("Vendor")),
        ("/ap/entries/", "/ap/entries", L.T("Entries")), ("/bank/accounts/", "/bank/accounts", L.T("Bank account")), ("/bank/reconciliations/", "/bank/reconciliations", L.T("Statement")),
        ("/bank/receipts/", "/bank/receipts", L.T("Receipt document")), ("/bank/payments/", "/bank/payments", L.T("Payment document")), ("/bank/transfers/", "/bank/transfers", L.T("Transfer voucher")),
    ]);

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    /// A page by its path, or by path + "?side=" (one list page that Sales and Purchases each open for their side);
    /// a bare path of such a page resolves to its first entry.
    public static PageInfo? Page(string path) =>
        Everything.FirstOrDefault(x => x.Path == path) ?? Everything.FirstOrDefault(x => x.Path.StartsWith(path + "?"))
        ?? (path == "/settings" ? AreaOf(L.T("Company and system")) : null);

    /// The 6 settings areas: one page per area (/settings/area/...), and the settings in an area have the area name as Module and are not listed separately in the top menu.
    public static IReadOnlyList<PageInfo> Areas => All.Where(x => x.Path.StartsWith("/settings/area/")).ToList();

    /// The settings area page of a Settings item's module (its area name), or null.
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
    /// Name turns an internal id into the record's business number and name ("/ar/customers/", "45" -> "C00010 East China Machinery").
    public static (PageInfo? Page, string? Detail) Resolve(string path, Func<string, int, string?>? name = null)
    {
        if (Page(path) is { } p) return (p, null);
        foreach (var (prefix, parent, label) in Details)
            if (path.StartsWith(prefix))
            {
                var rest = path[prefix.Length..];
                // "117/edit" is the record's edit page: "10001 Hot-rolled steel plate - Edit".
                var edit = rest.EndsWith("/edit");
                var key = edit ? rest[..^5] : rest;
                var known = name != null && int.TryParse(key, out var id) ? name(prefix, id) : null;
                if (edit && known != null) known += L.T(" · Edit");
                return (Page(parent), known ?? DetailLabel(label, rest));
            }
        return (null, null);
    }

    /// The record's key from the path, decoded ("BOC USD account/2026-11" -> "BOC USD account 2026-11"): a number shows as "Customer #41", a code as itself.
    static string DetailLabel(string label, string rest)
    {
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        // A print view of a record ("PHYS-001/print") reads as "PHYS-001 - Print", not as part of its key.
        if (parts.Count > 1 && parts[^1] == "print") return L.T("{0} · Print", string.Join(" ", parts.SkipLast(1)));
        if (parts is ["new"]) return L.T("New");
        var key = string.Join(" ", parts);
        return key.All(char.IsDigit) ? $"{label} #{key}" : key;
    }

    public static string ModuleHome(string module) =>
        AreaOf(module)?.Path
        ?? (Everything.FirstOrDefault(x => x.Module == module && !IsTodo(x)) ?? Everything.First(x => x.Module == module)).Path;

    /// A menu entry whose page isn't built yet: it opens the placeholder page.
    public static bool IsTodo(PageInfo p) => p.Path.StartsWith("/todo/");
}
