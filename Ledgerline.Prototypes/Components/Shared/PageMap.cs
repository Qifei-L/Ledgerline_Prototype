using MudBlazor;

namespace Ledgerline.Prototypes.Components.Shared;

/// One page in the menu: module, section, path, name, BC English name, what it is (one line), icon.
/// The first, second, fourth and sixth values are language-neutral keys (the English source text, also the key of the Chinese text in zh.json):
/// they are the identity of a module, section or page and are compared, never displayed. The display text is Module, Group, Name and What,
/// which translate the key at the moment they are read, so a record built in one language reads correctly in the other.
public record PageInfo(string ModuleKey, string GroupKey, string Path, string NameKey, string En, string WhatKey, string Icon)
{
    public string Module => L.T(ModuleKey);
    public string Group => L.T(GroupKey);
    public string Name => L.T(NameKey);
    public string What => L.T(WhatKey);
}

/// Every page, in menu order. Titles, breadcrumbs, the side menu and the home index all read this.
public static class PageMap
{
    /// Top-menu modules by key (English source text); translate with L.T at display.
    static readonly string[] AllModules = ["General ledger", "Sales", "Purchases", "Bank", "Inventory", "Warehouse", "Manufacturing (menu)", "Project", "Service", "Fixed assets (menu)", "Human resources", "Document pages", "Approvals", "Tax", "Settings"];

    /// Developer mode (Settings > Company and system > Developer mode): tick the placeholder pages to show one by one; those not ticked are all hidden,
    /// and modules and settings areas left with only hidden pages are hidden with them. Whole-app: the prototype has one user.
    public static bool IsShown(PageInfo p) => !IsOptional(p) || (_shown.Contains(p.Path) && !Dropped.ContainsKey(p.Path));

    /// Placeholder pages decided not to be built, and the alternative: marked "Will not build" in developer mode, cannot be ticked and do not enter the menu.
    static readonly Dictionary<string, string> Dropped = new()
    {
        ["/todo/gl-journals"] = "Use the voucher",
        ["/todo/gl-recurring"] = "Later through the background job queue",
        ["/todo/gl-standard-journals"] = "Use copy document",
        ["/todo/allocation-accounts"] = "To be added to the voucher later",
        ["/todo/cash-receipts"] = "Use the receipt document",
        ["/todo/payment-journals"] = "Use the payment document",
        ["/todo/posted-sales-shipments"] = "Use posted documents filtered by type",
        ["/todo/posted-sales-invoices"] = "Use posted documents filtered by type",
        ["/todo/posted-return-receipts"] = "Use posted documents filtered by type",
        ["/todo/posted-purchase-receipts"] = "Use posted documents filtered by type",
        ["/todo/posted-purchase-invoices"] = "Use posted documents filtered by type",
        ["/todo/posted-return-shipments"] = "Use posted documents filtered by type",
        ["/todo/sales-archive"] = "Change log is recorded",
        ["/todo/purchase-archive"] = "Change log is recorded",
    };
    public static string? DroppedNote(PageInfo p) => Dropped.TryGetValue(p.Path, out var key) ? L.T(key) : null;

    public static void SetShown(IEnumerable<PageInfo> pages, bool on)
    {
        foreach (var p in pages.Where(p => IsOptional(p) && !Dropped.ContainsKey(p.Path)))
            if (on) _shown.Add(p.Path); else _shown.Remove(p.Path);
        _visible = null; _modules = null;
    }

    /// A top-menu module (not a settings area); the argument is a module key.
    public static bool IsTopModule(string module) => AllModules.Contains(module);

    /// Pages that are done but not normally put in the menu (for audit and troubleshooting): like placeholder pages they only show when ticked in developer mode, where they are marked "Done".
    static readonly HashSet<string> DevOnly = ["/gl/registers"];
    public static bool IsDevOnly(PageInfo p) => DevOnly.Contains(p.Path);
    /// Pages that are only half done, and what is still missing: first put them into developer mode, where they are marked "Half done" and show only when ticked.
    static readonly Dictionary<string, string> HalfDone = new()
    {
    };
    public static string? HalfDoneNote(PageInfo p) => HalfDone.TryGetValue(p.Path, out var key) ? L.T(key) : null;
    /// Built pages kept out of the first version (for bookkeeping accountants): orders and receiving, manufacturing and planning, warehouse work other than
    /// transfers and counts, deferrals, approvals. Like placeholders they only show when ticked in developer mode, marked "hidden in the first version".
    static readonly HashSet<string> FirstVersionHidden =
    [
        "/trade/orders?side=sales", "/trade/orders?side=purchase", "/trade/return-orders?side=sales", "/trade/return-orders?side=purchase",
        "/gl/received-not-invoiced", "/items/receipts", "/items/shipments", "/items/assembly", "/items/planning", "/items/revaluation",
        "/gl/deferral-templates", "/gl/deferrals", "/settings/approvals", "/settings/approval-delegates",
    ];
    public static bool IsFirstVersionHidden(PageInfo p) => FirstVersionHidden.Contains(p.Path);
    /// Orders are in use (sales or purchase order page shown): invoices then offer to bring in shipment / receipt lines.
    public static bool OrdersShown => All.Any(p => p.Path.StartsWith("/trade/orders"));
    /// A page is in the menu: features tied to a hidden page (deferral fields, the item's bill of materials) hide with it.
    public static bool Shown(string path) => All.Any(p => p.Path == path);
    static bool IsOptional(PageInfo p) => IsTodo(p) || IsDevOnly(p) || HalfDone.ContainsKey(p.Path) || IsFirstVersionHidden(p);

    /// Pages listed on the Developer mode page: placeholders and the finished pages kept out of the menu.
    public static IEnumerable<PageInfo> Optional => Everything.Where(IsOptional);

    static readonly HashSet<string> _shown = [];
    static List<PageInfo>? _visible;
    static string[]? _modules;

    /// Modules shown in the top menu, as keys (translate with L.T at display).
    public static string[] Modules => _modules ??= AllModules.Where(m => All.Any(p => p.ModuleKey == m)).ToArray();

    /// Pages shown in menus, search and settings areas.
    public static List<PageInfo> All => _visible ??= Visible();

    static List<PageInfo> Visible()
    {
        var shown = Everything.Where(IsShown).ToList();
        // A settings area with nothing shown in it goes too.
        return shown.Where(p => !p.Path.StartsWith("/settings/area/") || shown.Any(x => x.ModuleKey == p.NameKey)).ToList();
    }

    /// Every page, placeholders included: titles and breadcrumbs resolve from this.
    static readonly List<PageInfo> Everything = [
        // G/L
        new("General ledger", "Ledgers", "/gl/coa", "Chart of accounts", "Chart of Accounts", "Account hierarchy, turnover and balance drill-down", Icons.Material.Outlined.AccountTree),
        new("General ledger", "Ledgers", "/todo/gl-account-categories", "Account categories", "G/L Account Categories", "Main and sub categories of accounts; financial statements take figures by category", Icons.Material.Outlined.Category),
        new("General ledger", "Ledgers", "/gl/entries", "G/L entries", "General Ledger Entries", "Append-only general ledger detail with multi-dimension filters", Icons.Material.Outlined.ListAlt),
        new("General ledger", "Ledgers", "/gl/registers", "G/L register", "G/L Registers", "Entry ranges created by each posting", Icons.Material.Outlined.Book),
        new("General ledger", "Journals", "/gl/vouchers", "Voucher document", "Vouchers", "Enter vouchers by hand: draft, edit, post", Icons.Material.Outlined.EditNote),
        new("General ledger", "Journals", "/todo/gl-journals", "General journals", "General Journals", "Enter G/L vouchers by hand, post in batches", Icons.Material.Outlined.EditNote),
        new("General ledger", "Journals", "/todo/gl-recurring", "Recurring journals", "Recurring General Journals", "Vouchers generated repeatedly at a fixed interval (amortization, accruals)", Icons.Material.Outlined.EventRepeat),
        new("General ledger", "Journals", "/todo/gl-standard-journals", "Standard journals", "Standard General Journals", "Save frequently used vouchers as templates to call up next time", Icons.Material.Outlined.ContentCopy),
        new("General ledger", "Journals", "/todo/allocation-accounts", "Allocation accounts", "Allocation Accounts", "Spread an expense over several accounts and departments by fixed shares or by balance", Icons.Material.Outlined.CallSplit),
        new("General ledger", "Reports", "/gl/tb", "Trial balance (columns)", "Trial Balance", "Trial balance with opening, period and closing columns", Icons.Material.Outlined.Balance),
        new("General ledger", "Reports", "/gl/detail-ledger", "Account details", "Detail Trial Balance", "Entry-by-entry turnover and balance of one or more accounts", Icons.Material.Outlined.MenuBook),
        new("General ledger", "Reports", "/gl/financial-reports", "Financial reports", "Financial Reports", "Drillable reports such as balance sheet and income statement", Icons.Material.Outlined.Assessment),
        new("General ledger", "Reports", "/gl/by-dimension", "Balances by dimension", "G/L Balance by Dimension", "Cross-tab by department, project or month", Icons.Material.Outlined.TableChart),
        new("General ledger", "Reports", "/todo/analysis-views", "Analysis views", "Analysis Views", "Pre-summarize entries by chosen dimensions for multi-dimension analysis", Icons.Material.Outlined.ViewInAr),
        new("General ledger", "Reports", "/todo/analysis-by-dim", "Analysis by analysis view", "Analysis by Dimensions", "Cross drill-down by dimension and period on an analysis view", Icons.Material.Outlined.PivotTableChart),
        new("General ledger", "Deferral", "/gl/deferral-templates", "Deferral template", "Deferral Templates", "Over how many periods income or expense is spread, whether it starts in the posting month or the next, and which deferral account it goes to", Icons.Material.Outlined.EventRepeat),
        new("General ledger", "Deferral", "/gl/deferrals", "Deferral list", "Deferral Schedules", "Total deferral of each document line, recognized and unrecognized amounts, reconciled by deferral account", Icons.Material.Outlined.ViewTimeline),
        new("General ledger", "Deferral", "/todo/deferral-summary", "Deferral summary", "G/L Deferral Summary", "Opening, amortization and balance of each deferral account", Icons.Material.Outlined.Summarize),
        new("General ledger", "Sustainability", "/todo/sust-accounts", "Emission accounts", "Sustainability Accounts", "Emission accounts by scope 1, 2 and 3", Icons.Material.Outlined.EnergySavingsLeaf),
        new("General ledger", "Sustainability", "/todo/sust-journals", "Emission journals", "Sustainability Journals", "Record emissions from electricity, fuel, travel and so on", Icons.Material.Outlined.EditNote),
        new("General ledger", "Sustainability", "/todo/sust-entries", "Emission entries", "Sustainability Ledger Entries", "Posted emission details (carbon dioxide, methane, nitrous oxide)", Icons.Material.Outlined.FormatListBulleted),
        new("General ledger", "Sustainability", "/todo/sust-report", "Emission reports", "Emissions Report", "Emissions totaled by scope, period and department", Icons.Material.Outlined.Assessment),
        new("General ledger", "Group", "/todo/ic-partners", "Intercompany", "Intercompany", "Companies in a group invoice each other, the counterpart documents are created automatically and reconciled", Icons.Material.Outlined.SwapCalls),
        new("General ledger", "Group", "/todo/consolidation", "Consolidation", "Consolidation", "Combine several company books and eliminate intercompany balances into a consolidated report", Icons.Material.Outlined.Layers),
        new("General ledger", "Cost accounting", "/todo/cost-types", "Cost types", "Cost Types", "Cost categories carried from G/L accounts into cost accounting", Icons.Material.Outlined.Category),
        new("General ledger", "Cost accounting", "/todo/cost-centers", "Cost centers and cost objects", "Cost Centers / Cost Objects", "Departments, products and projects that costs are collected to", Icons.Material.Outlined.AccountTree),
        new("General ledger", "Cost accounting", "/todo/cost-allocations", "Cost allocation", "Cost Allocations", "Spread costs to other cost centers by share or driver", Icons.Material.Outlined.CallSplit),
        new("General ledger", "Cost accounting", "/todo/cost-entries", "Cost entries", "Cost Entries", "Details and allocation results in cost accounting", Icons.Material.Outlined.FormatListBulleted),
        new("General ledger", "Period end", "/todo/gl-periods", "Accounting periods", "Accounting Periods", "Open and close fiscal years and periods", Icons.Material.Outlined.CalendarMonth),
        new("General ledger", "Period end", "/gl/close", "Close profit and loss", "Close Income Statement", "Carry the annual profit or loss to retained earnings", Icons.Material.Outlined.Lock),
        new("General ledger", "Foreign currency", "/gl/currencies", "Currency exchange rates", "Currencies", "Exchange rate table and exchange gain/loss accounts", Icons.Material.Outlined.CurrencyExchange),
        new("General ledger", "Foreign currency", "/gl/exch-adjust", "Currency revaluation", "Exch. Rate Adjustment", "Revalue open foreign-currency balances and bank balances at month end; past revaluations are listed below", Icons.Material.Outlined.Autorenew),
        new("General ledger", "Foreign currency", "/todo/exch-rate-services", "Automatic rate updates", "Exch. Rate Update Services", "Fetch rates on a schedule from central banks or rate websites", Icons.Material.Outlined.CloudDownload),
        new("General ledger", "Foreign currency", "/todo/fcy-balance", "Foreign currency balances", "Foreign Currency Balance", "Foreign-currency balances of partners, banks and accounts with the local currency conversion", Icons.Material.Outlined.AccountBalance),
        new("General ledger", "Tools", "/gl/navigate", "Find entries", "Find Entries", "Locate ledger entries by document no.", Icons.Material.Outlined.ManageSearch),
        new("General ledger", "Tools", "/gl", "Posted documents", "Posted Documents", "List and details of posted documents", Icons.Material.Outlined.Description),
        new("General ledger", "Tools", "/gl/change-log", "Change log", "Change Log Entries", "Audit of changes to master data and configuration fields", Icons.Material.Outlined.ManageHistory),
        new("General ledger", "Tools", "/todo/audit-file-export", "Audit file export", "Audit File Export (SAF-T)", "Export general ledger, partner and document data to tax audit standards", Icons.Material.Outlined.FileDownload),
        // Sales
        new("Sales", "Customer", "/ar/customers", "Customer", "Customers", "Customer master data, balances and credit overview", Icons.Material.Outlined.Person),
        new("Sales", "Customer", "/todo/customer-invoice-discounts", "Customer invoice discounts", "Customer Invoice Discounts", "Discount to a customer by total document amount", Icons.Material.Outlined.Loyalty),
        new("Sales", "Document", "/todo/sales-quotes", "Sales quotes", "Sales Quotes", "Quotes to customers; can be converted into sales orders", Icons.Material.Outlined.RequestQuote),
        new("Sales", "Document", "/trade/orders?side=sales", "Sales order", "Sales Orders", "Customer orders: ship and invoice, in several parts if needed", Icons.Material.Outlined.ShoppingBag),
        new("Sales", "Document", "/todo/sales-blanket", "Blanket sales orders", "Blanket Sales Orders", "Long-term framework orders, converted into sales orders in parts as needed", Icons.Material.Outlined.Inventory),
        new("Sales", "Document", "/trade/invoices?side=sales", "Sales invoice", "Sales Invoices", "Direct invoicing: draft, post", Icons.Material.Outlined.Receipt),
        new("Sales", "Document", "/todo/standard-sales-codes", "Standard sales codes", "Standard Sales Codes", "Fixed lines that are often used for a customer, filled in with one click when making a document", Icons.Material.Outlined.PlaylistAdd),
        new("Sales", "Posted", "/todo/posted-sales-shipments", "Posted sales shipments", "Posted Sales Shipments", "Shipment records created after an order is shipped", Icons.Material.Outlined.LocalShipping),
        new("Sales", "Posted", "/todo/posted-sales-invoices", "Posted sales invoices", "Posted Sales Invoices", "Posted sales invoices; can be reversed or corrected", Icons.Material.Outlined.ReceiptLong),
        new("Sales", "Posted", "/todo/sales-archive", "Sales document archive", "Archived Sales Documents", "Earlier versions left by each change or print of quotes and orders", Icons.Material.Outlined.History),
        new("Sales", "Posted", "/todo/posted-return-receipts", "Posted return receipts", "Posted Return Receipts", "Records of goods taken back on sales returns", Icons.Material.Outlined.AssignmentReturned),
        new("Sales", "Payment received", "/todo/cash-receipts", "Receipt journal", "Cash Receipt Journals", "Record customer receipts and apply them to invoices", Icons.Material.Outlined.Payments),
        new("Sales", "Payment received", "/todo/direct-debit", "Direct debit", "Direct Debit Collections", "Debit the customer's account directly with the customer's authorization", Icons.Material.Outlined.AccountBalanceWallet),
        new("Sales", "Payment received", "/trade/applications?side=customer", "Application document", "Apply Customer Entries", "Apply customer receipts, credit memos and invoices to each other: draft, post, reverse, correct", Icons.Material.Outlined.Link),
        new("Sales", "Ledgers", "/ar/entries", "Customer ledger entry", "Customer Ledger Entries", "Customer invoices, credit memos, receipts and open balances", Icons.Material.Outlined.ReceiptLong),
        new("Sales", "Ledgers", "/ar/detailed", "Detailed customer ledger entries", "Detailed Cust. Ledg. Entries", "Details of application, discounts, tolerance and exchange differences", Icons.Material.Outlined.FormatListBulleted),
        new("Sales", "Returns and adjustments", "/trade/credit-memos?side=sales", "Sales credit memo", "Credit Memos", "Sales credit memos: draft, post and apply", Icons.Material.Outlined.ReceiptLong),
        new("Sales", "Returns and adjustments", "/trade/debit-notes?side=sales", "Sales debit memo", "Debit Notes", "Sales debit memos: increase amounts and item charges", Icons.Material.Outlined.PostAdd),
        new("Sales", "Returns and adjustments", "/trade/return-orders?side=sales", "Sales return order", "Return Orders", "Sales returns: receive and ship, credit memos and reconciliation", Icons.Material.Outlined.AssignmentReturn),
        new("Sales", "Collections", "/ar/reminders", "Reminder", "Reminders", "Reminders by level for overdue invoices, with additional fees", Icons.Material.Outlined.NotificationsActive),
        new("Sales", "Collections", "/ar/finance-charges", "Finance charge memo", "Finance Charge Memos", "Charge overdue interest by days overdue", Icons.Material.Outlined.Percent),
        new("Sales", "Reports", "/ar/aging", "Receivables aging", "Aged Accounts Receivable", "Customer receivables aging by due date bands", Icons.Material.Outlined.HourglassBottom),
        new("Sales", "Reports", "/ar/statement", "Customer statements", "Customer Statement", "Create partner statements by customer and period", Icons.Material.Outlined.Article),
        new("Sales", "Delivery", "/todo/order-promising", "Order promising", "Order Promising", "Work out the delivery dates that can be promised from available stock and replenishment", Icons.Material.Outlined.EventAvailable),
        new("Sales", "Delivery", "/todo/reservations", "Reservation entries", "Reservation Entries", "Which stock, in-transit and purchases are reserved for which order", Icons.Material.Outlined.BookmarkBorder),
        new("Sales", "Delivery", "/todo/shipping-agent-services", "Shipping agent services", "Shipping Agent Services", "Shipping agent service times and handling days, used to work out delivery dates", Icons.Material.Outlined.LocalShipping),
        new("Sales", "Subscriptions", "/todo/sub-customer-contracts", "Customer subscription contracts", "Customer Subscription Contracts", "Customer contracts invoiced automatically by month or year", Icons.Material.Outlined.Autorenew),
        new("Sales", "Subscriptions", "/todo/sub-vendor-contracts", "Vendor subscription contracts", "Vendor Subscription Contracts", "The matching vendor subscription costs", Icons.Material.Outlined.SyncAlt),
        new("Sales", "Subscriptions", "/todo/sub-packages", "Subscription packages", "Subscription Packages", "Package contents, billing cycle and price", Icons.Material.Outlined.Inventory2),
        new("Sales", "Subscriptions", "/todo/sub-billing", "Recurring billing", "Recurring Billing", "Create invoices in bulk for billing periods that are due", Icons.Material.Outlined.ReceiptLong),
        new("Sales", "Customer relationships", "/todo/crm-contacts", "Contact", "Contacts", "Company and person contacts; can be converted into customers or vendors", Icons.Material.Outlined.Person),
        new("Sales", "Customer relationships", "/todo/crm-opportunities", "Opportunities", "Opportunities", "Stage, amount and win probability of sales opportunities", Icons.Material.Outlined.TrendingUp),
        new("Sales", "Customer relationships", "/todo/crm-campaigns", "Campaigns", "Campaigns", "Campaign targets, costs and the sales they bring", Icons.Material.Outlined.Campaign),
        new("Sales", "Customer relationships", "/todo/crm-interactions", "Interaction log", "Interaction Log Entries", "Records of calls, emails, visits and other contacts", Icons.Material.Outlined.History),
        new("Sales", "Reports", "/todo/customer-detail-tb", "Customer ledger", "Customer Detail Trial Balance", "Opening, entry-by-entry turnover and closing balance of each customer", Icons.Material.Outlined.MenuBook),
        new("Sales", "Reports", "/todo/customer-order-detail", "Customer order details", "Customer - Order Detail", "Open sales orders listed by customer and ship date", Icons.Material.Outlined.PendingActions),
        new("Sales", "Reports", "/todo/customer-top", "Customer sales ranking", "Customer - Top 10 List", "Customers with the largest sales or balances in the period", Icons.Material.Outlined.Leaderboard),
        new("Sales", "Reports", "/todo/customer-item-sales", "Customer item sales", "Customer/Item Sales", "Which items each customer bought, with quantity and amount", Icons.Material.Outlined.TableView),
        // Purchases
        new("Purchases", "Vendor", "/ap/vendors", "Vendor", "Vendors", "Vendor master data and payable balance overview", Icons.Material.Outlined.Store),
        new("Purchases", "Vendor", "/todo/vendor-invoice-discounts", "Vendor invoice discounts", "Vendor Invoice Discounts", "Discount obtained from a vendor by total document amount", Icons.Material.Outlined.Loyalty),
        new("Purchases", "Document", "/todo/purchase-quotes", "Purchase quotes", "Purchase Quotes", "Request quotes from vendors; can be converted into purchase orders", Icons.Material.Outlined.RequestQuote),
        new("Purchases", "Document", "/trade/orders?side=purchase", "Purchase order", "Purchase Orders", "Place orders with vendors: receive and invoice, in several parts if needed", Icons.Material.Outlined.ShoppingCart),
        new("Purchases", "Document", "/todo/purchase-blanket", "Blanket purchase orders", "Blanket Purchase Orders", "Long-term framework orders, converted into purchase orders in parts as needed", Icons.Material.Outlined.Inventory),
        new("Purchases", "Document", "/trade/invoices?side=purchase", "Purchase invoice", "Purchase Invoices", "Record vendor invoices directly: draft, post", Icons.Material.Outlined.Receipt),
        new("Purchases", "Document", "/todo/standard-purchase-codes", "Standard purchase codes", "Standard Purchase Codes", "Fixed lines that are often used for a vendor, filled in with one click when making a document", Icons.Material.Outlined.PlaylistAdd),
        new("Purchases", "Document", "/todo/requisitions", "Requisition worksheet", "Requisition Worksheet", "Combine replenishment and requests, create purchase orders in bulk", Icons.Material.Outlined.PlaylistAddCheck),
        new("Purchases", "Posted", "/todo/posted-purchase-receipts", "Posted purchase receipts", "Posted Purchase Receipts", "Receipt records created after an order is received", Icons.Material.Outlined.MoveToInbox),
        new("Purchases", "Posted", "/todo/posted-purchase-invoices", "Posted purchase invoices", "Posted Purchase Invoices", "Posted purchase invoices; can be reversed or corrected", Icons.Material.Outlined.ReceiptLong),
        new("Purchases", "Posted", "/todo/purchase-archive", "Purchase document archive", "Archived Purchase Documents", "Earlier versions left by each change or print of quotes and orders", Icons.Material.Outlined.History),
        new("Purchases", "Posted", "/todo/posted-return-shipments", "Posted return shipments", "Posted Return Shipments", "Records of goods sent back on purchase returns", Icons.Material.Outlined.AssignmentReturn),
        new("Purchases", "Payment", "/todo/payment-journals", "Payment journal", "Payment Journals", "Record vendor payments and apply them to invoices", Icons.Material.Outlined.Payments),
        new("Purchases", "Payment", "/todo/suggest-payments", "Suggest vendor payments", "Suggest Vendor Payments", "Pick the invoices to pay by due date and discount date", Icons.Material.Outlined.EventAvailable),
        new("Purchases", "Payment", "/todo/payment-export", "Payment file export", "Payment Export", "Create bank-importable files from payments; manage vendor bank accounts", Icons.Material.Outlined.FileDownload),
        new("Purchases", "Payment", "/trade/applications?side=vendor", "Application document", "Apply Vendor Entries", "Apply vendor payments, credit memos and invoices to each other: draft, post, reverse, correct", Icons.Material.Outlined.Link),
        new("Purchases", "Ledgers", "/ap/entries", "Vendor ledger entries", "Vendor Ledger Entries", "Vendor invoices, credit memos, payments and open balances", Icons.Material.Outlined.ReceiptLong),
        new("Purchases", "Ledgers", "/ap/detailed", "Detailed vendor ledger entries", "Detailed Vendor Ledg. Entries", "Details of application, discounts, tolerance and exchange differences", Icons.Material.Outlined.FormatListBulleted),
        new("Purchases", "Returns and adjustments", "/trade/credit-memos?side=purchase", "Purchase credit memo", "Credit Memos", "Purchase credit memos: draft, post and apply", Icons.Material.Outlined.ReceiptLong),
        new("Purchases", "Returns and adjustments", "/trade/debit-notes?side=purchase", "Purchase debit memo", "Debit Notes", "Purchase debit memos: increase amounts and item charges", Icons.Material.Outlined.PostAdd),
        new("Purchases", "Returns and adjustments", "/trade/return-orders?side=purchase", "Purchase return order", "Return Orders", "Purchase returns: ship and receive, credit memos and reconciliation", Icons.Material.Outlined.AssignmentReturn),
        new("Purchases", "Reports", "/ap/aging", "Payables aging", "Aged Accounts Payable", "Vendor payables aging by due date bands", Icons.Material.Outlined.HourglassBottom),
        new("Purchases", "Reports", "/ap/statement", "Vendor statements", "Vendor Statement", "Create partner statements by vendor and period", Icons.Material.Outlined.Article),
        new("Purchases", "Reports", "/todo/vendor-detail-tb", "Vendor ledger", "Vendor Detail Trial Balance", "Opening, entry-by-entry turnover and closing balance of each vendor", Icons.Material.Outlined.MenuBook),
        new("Purchases", "Reports", "/todo/vendor-order-detail", "Vendor order details", "Vendor - Order Detail", "Open purchase orders listed by vendor and expected receipt date", Icons.Material.Outlined.PendingActions),
        new("Purchases", "Reports", "/todo/vendor-top", "Vendor purchase ranking", "Vendor - Top 10 List", "Vendors with the largest purchases or balances in the period", Icons.Material.Outlined.Leaderboard),
        new("Purchases", "Reports", "/todo/vendor-item-purchases", "Vendor item purchases", "Vendor/Item Purchases", "Which items were bought from each vendor, with quantity and amount", Icons.Material.Outlined.TableView),
        // Bank
        new("Bank", "Bank account", "/bank/accounts", "Bank account", "Bank Accounts", "Bank account currency, account and live balance", Icons.Material.Outlined.AccountBalance),
        new("Bank", "Bank account", "/bank/entries", "Bank account ledger entries", "Bank Account Ledger Entries", "Bank transaction list and reconciliation status", Icons.Material.Outlined.ReceiptLong),
        new("Bank", "Bank account", "/todo/check-entries", "Check ledger entries", "Check Ledger Entries", "Issued checks: registration, voiding and cashing status", Icons.Material.Outlined.Money),
        new("Bank", "Bank account", "/todo/bank-deposits", "Bank deposit documents", "Bank Deposits", "Combine several receipts into one deposit to the bank", Icons.Material.Outlined.AccountBalanceWallet),
        new("Bank", "Bank transactions", "/bank/receipts", "Receipt document", "Receipts", "Money received from customers: draft, post, then apply after posting", Icons.Material.Outlined.Download),
        new("Bank", "Bank transactions", "/bank/payments", "Payment document", "Payments", "Money paid to vendors: draft, post, then apply after posting", Icons.Material.Outlined.Upload),
        new("Bank", "Bank transactions", "/bank/transfers", "Transfer voucher", "Bank Transfers", "Move money between two bank accounts", Icons.Material.Outlined.SwapHoriz),
        new("Bank", "Reconciliation", "/bank/reconciliations", "Bank reconciliation", "Bank Acc. Reconciliations", "Match bank statements automatically or by hand and post", Icons.Material.Outlined.FactCheck),
        new("Bank", "Reconciliation", "/todo/payment-reconciliations", "Payment reconciliation journal", "Payment Reconciliation Journals", "Import bank transactions, match customer receipts and vendor payments automatically and post", Icons.Material.Outlined.Rule),
        new("Bank", "Reports", "/todo/bank-detail-tb", "Bank account details", "Bank Acc. - Detail Trial Bal.", "Opening, entry-by-entry receipts and payments and closing balance of each bank account", Icons.Material.Outlined.MenuBook),
        new("Bank", "Reports", "/todo/cash-flow-forecast", "Cash flow forecast", "Cash Flow Forecasts", "Forecast future cash balances from receivables, payables, orders and budgets", Icons.Material.Outlined.ShowChart),
        // Inventory
        new("Inventory", "Master data", "/gl/items", "Item", "Items", "Item master data, category filters and stock analysis", Icons.Material.Outlined.Inventory2),
        new("Inventory", "Master data", "/items/categories", "Item categories", "Item Categories", "Item hierarchy and statistics tree", Icons.Material.Outlined.FolderOpen),
        new("Inventory", "Master data", "/items/charges", "Item charges", "Item Charges", "Allocation items for freight, customs duty and other charges", Icons.Material.Outlined.LocalShipping),
        new("Inventory", "Master data", "/items/templates", "Item template", "Item Templates", "Default parameter templates for new items", Icons.Material.Outlined.ContentCopy),
        new("Inventory", "Master data", "/items/prices", "Price lists", "Price Lists", "Item sales and purchase prices by customer/vendor, currency, quantity and date", Icons.Material.Outlined.Sell),
        new("Inventory", "Master data", "/todo/price-worksheet", "Price worksheet", "Price Worksheet", "Adjust sales and purchase prices in bulk", Icons.Material.Outlined.PriceChange),
        new("Inventory", "Master data", "/settings/locations", "Warehouse", "Locations", "Warehouse master data and negative stock checks", Icons.Material.Outlined.Store),
        new("Inventory", "Master data", "/todo/lot-info", "Lot information cards", "Lot No. Information", "Quality check, certificate, remarks and block of each lot", Icons.Material.Outlined.QrCode2),
        new("Inventory", "Master data", "/todo/serial-info", "Serial number information cards", "Serial No. Information", "Status, remarks and block of each serial number", Icons.Material.Outlined.QrCode2),
        new("Inventory", "Master data", "/todo/sku", "Stockkeeping units", "Stockkeeping Units", "Replenishment parameters and cost of an item in each warehouse separately", Icons.Material.Outlined.Warehouse),
        new("Inventory", "Master data", "/todo/item-substitutions", "Item substitutions", "Item Substitutions", "Items that can replace one another when out of stock", Icons.Material.Outlined.SwapHoriz),
        new("Inventory", "Master data", "/todo/item-attributes", "Item attributes", "Item Attributes", "Attributes such as color, size and material; filter items by attribute", Icons.Material.Outlined.Label),
        new("Inventory", "Master data", "/todo/nonstock-items", "Catalog items", "Catalog Items", "Goods in vendor catalogs that have no item card yet", Icons.Material.Outlined.MenuBook),
        new("Inventory", "Master data", "/todo/item-references", "Item references", "Item References", "Mapping of customer and vendor own item numbers and barcodes", Icons.Material.Outlined.Link),
        new("Inventory", "Warehouse operations", "/items/receipts", "Inventory receipt", "Invt. Receipts", "Non-purchase receipts: draft, post; accounts follow the header business posting group", Icons.Material.Outlined.MoveToInbox),
        new("Inventory", "Warehouse operations", "/items/shipments", "Inventory shipment", "Invt. Shipments", "Non-sales issues: consumption, scrapping; draft, post", Icons.Material.Outlined.Outbox),
        new("Inventory", "Warehouse operations", "/items/transfers", "Transfer order", "Transfer Orders", "Move stock between warehouses: posted directly in one step, or ship, in transit, receive in two steps", Icons.Material.Outlined.CompareArrows),
        new("Inventory", "Warehouse operations", "/todo/item-reclass", "Reclassification journal", "Item Reclass. Journal", "Change lot, expiry date or warehouse without changing quantity and cost", Icons.Material.Outlined.DriveFileMove),
        new("Inventory", "Warehouse operations", "/items/counts","Physical count", "Phys. Inventory", "Work out book quantity by date, enter counted quantity, post differences", Icons.Material.Outlined.Checklist),
        new("Inventory", "Warehouse operations", "/todo/counting-periods", "Cycle counting periods", "Phys. Invt. Counting Periods", "Count regularly by sampling according to ABC class", Icons.Material.Outlined.EventRepeat),
        new("Inventory", "Warehouse operations", "/items/assembly", "Bill of materials and assembly", "Assembly BOM", "Component list of a finished item; assembly consumes components and produces the finished item", Icons.Material.Outlined.Build),
        new("Inventory", "Warehouse operations", "/todo/assembly-orders", "Assembly orders", "Assembly Orders", "Create the assembly order first and then post; can link to sales order lines (assemble to order)", Icons.Material.Outlined.Build),
        new("Inventory", "Planned", "/items/planning", "Replenishment plan (menu)", "Planning Worksheet", "Suggest replenishment by reorder point and create purchase orders", Icons.Material.Outlined.ShoppingCart),
        new("Inventory", "Planned", "/todo/demand-forecasts", "Demand forecast", "Demand Forecasts", "Forecast sales by item, warehouse and month, for replenishment and manufacturing plans", Icons.Material.Outlined.QueryStats),
        new("Inventory", "Planned", "/todo/item-availability", "Item availability", "Item Availability", "On-hand, in-transit, ordered and committed quantities by warehouse and period", Icons.Material.Outlined.EventNote),
        new("Inventory", "Ledgers", "/gl/ile", "Item ledger", "Item Ledger Entries", "Stock quantity movement list and analysis", Icons.Material.Outlined.SwapVert),
        new("Inventory", "Ledgers", "/gl/values", "Value entries", "Value Entries", "Item cost changes and adjustment details", Icons.Material.Outlined.Paid),
        new("Inventory", "Ledgers", "/gl/tracking", "Lot / serial numbers", "Item Tracking", "On-hand quantity, expiry date and movements by lot / serial number", Icons.Material.Outlined.QrCode2),
        new("Inventory", "Ledgers", "/todo/item-applications", "Item application entries", "Item Application Entries", "Which receipt each issue consumed, and how much", Icons.Material.Outlined.Link),
        new("Inventory", "Ledgers", "/todo/phys-ledger", "Physical inventory ledger", "Phys. Inventory Ledger Entries", "Book quantity, counted quantity and difference of each count", Icons.Material.Outlined.FactCheck),
        new("Inventory", "Ledgers", "/todo/item-registers", "Item register", "Item Registers", "Ranges of item entries and value entries created by each posting", Icons.Material.Outlined.Book),
        new("Inventory", "Ledgers", "/todo/item-tracing", "Item tracing", "Item Tracing", "Where a lot / serial number was used and where it came from", Icons.Material.Outlined.TravelExplore),
        new("Inventory", "Reports", "/gl/inventory-movement", "Stock summary", "Inventory Movement", "Opening, receipts, issues and closing quantity and amount of each item in the period", Icons.Material.Outlined.SyncAlt),
        new("Inventory", "Reports", "/gl/stock-card", "Stock ledger", "Item Stock Card", "Entry-by-entry receipts, issues and balance quantity and amount of one item", Icons.Material.Outlined.MenuBook),
        new("Inventory", "Reports", "/gl/inventory-valuation", "Inventory valuation", "Inventory Valuation", "Inventory cost as of a date: expected and actual cost in summary, direct, indirect, revaluation and variance by cost component", Icons.Material.Outlined.Inventory),
        new("Inventory", "Reports", "/gl/received-not-invoiced", "Received not invoiced", "Received Not Invoiced", "Reconcile quantities received but not invoiced with accrued cost", Icons.Material.Outlined.PendingActions),
        new("Inventory", "Reports", "/todo/shipped-not-invoiced", "Shipped not invoiced", "Shipped Not Invoiced", "Reconcile quantities shipped but not invoiced with accrued cost of sales", Icons.Material.Outlined.PendingActions),
        new("Inventory", "Reports", "/todo/inventory-gl-reconcile", "Inventory to G/L reconciliation", "Inventory to G/L Reconcile", "Compare the inventory sub-ledger with the G/L balance by inventory account", Icons.Material.Outlined.Rule),
        new("Inventory", "Reports", "/todo/item-expiration", "Lot expiry", "Item Expiration", "On-hand lots by expiry date bands; warns of near-expiry and expired lots", Icons.Material.Outlined.EventBusy),
        new("Inventory", "Reports", "/gl/item-charges-spec", "Item charge details", "Item Charges - Specification", "Cost details of item charges allocated to items", Icons.Material.Outlined.ReceiptLong),
        new("Inventory", "Reports", "/gl/inventory-aging", "Inventory aging", "Inventory Aging", "On-hand stock quantity and amount by receipt time bands", Icons.Material.Outlined.HourglassBottom),
        new("Inventory", "Reports", "/gl/sales-margin", "Item sales margin", "Sales Margin by Item", "Sales revenue, cost of sales and margin of each item in the period", Icons.Material.Outlined.TrendingUp),
        new("Inventory", "Period end", "/gl/adjust", "Adjust cost", "Adjust Cost", "Calculate and post inventory cost adjustments", Icons.Material.Outlined.Tune),
        new("Inventory", "Period end", "/items/revaluation", "Inventory revaluation", "Revaluation Journal", "Revalue on-hand stock at a new unit cost and post the revaluation difference", Icons.Material.Outlined.PriceChange),
        new("Inventory", "Period end", "/todo/inventory-periods", "Inventory periods", "Inventory Periods", "Once an inventory period is closed, stock cannot be posted in it", Icons.Material.Outlined.EventAvailable),
        new("Inventory", "Period end", "/todo/standard-cost-worksheet", "Standard cost worksheet", "Standard Cost Worksheet", "Change standard costs in bulk and revalue", Icons.Material.Outlined.Calculate),
        new("Inventory", "Period end", "/todo/avg-cost-overview", "Average cost calculation overview", "Average Cost Calc. Overview", "How the average cost is worked out step by step", Icons.Material.Outlined.Insights),
        // Warehouse (BC: Warehouse Management)
        new("Warehouse", "Master data", "/todo/whse-bins", "Bins", "Bins", "Shelf positions in the warehouse, divided by zone", Icons.Material.Outlined.GridView),
        new("Warehouse", "Master data", "/todo/whse-bin-contents", "Bin contents", "Bin Contents", "Which items are in each bin, and how many", Icons.Material.Outlined.ViewModule),
        new("Warehouse", "Master data", "/todo/whse-employees", "Warehouse employees", "Warehouse Employees", "Who can receive, pick and put away in which warehouse", Icons.Material.Outlined.Badge),
        new("Warehouse", "Inbound", "/todo/whse-receipts", "Warehouse receipts", "Warehouse Receipts", "Receive by purchase order, return and transfer arrival", Icons.Material.Outlined.MoveToInbox),
        new("Warehouse", "Inbound", "/todo/whse-putaways", "Put-away", "Put-aways", "Put received goods into bins", Icons.Material.Outlined.Upload),
        new("Warehouse", "Inbound", "/todo/whse-cross-dock", "Cross-docking", "Cross-Dock Opportunities", "Received goods are not put away but go straight to the order waiting to ship", Icons.Material.Outlined.CallSplit),
        new("Warehouse", "Outbound", "/todo/whse-shipments", "Warehouse shipments", "Warehouse Shipments", "Ship by sales order, return and transfer", Icons.Material.Outlined.Outbox),
        new("Warehouse", "Outbound", "/todo/whse-picks", "Pick", "Picks", "Pick the goods to ship from the bins", Icons.Material.Outlined.Download),
        new("Warehouse", "In-warehouse", "/todo/whse-movements", "Bin movements", "Movements", "Move goods between bins without changing the warehouse", Icons.Material.Outlined.SwapHoriz),
        new("Warehouse", "In-warehouse", "/todo/whse-registered", "Registered warehouse activities", "Registered Whse. Activities", "Completed put-aways, picks and movements", Icons.Material.Outlined.TaskAlt),
        new("Warehouse", "Ledgers", "/todo/whse-entries", "Warehouse entries", "Warehouse Entries", "Quantity movements of each bin", Icons.Material.Outlined.SwapVert),
        // Manufacturing (BC: Manufacturing)
        new("Manufacturing (menu)", "Master data", "/todo/mfg-boms", "Production BOMs", "Production BOMs", "Raw materials and quantities needed to produce a finished item", Icons.Material.Outlined.AccountTree),
        new("Manufacturing (menu)", "Master data", "/todo/mfg-routings", "Routings", "Routings", "Operation sequence of production, work center and hours of each operation", Icons.Material.Outlined.Route),
        new("Manufacturing (menu)", "Master data", "/todo/mfg-work-centers", "Work centers", "Work Centers", "Workshops and lines: capacity, calendar and unit cost", Icons.Material.Outlined.Factory),
        new("Manufacturing (menu)", "Master data", "/todo/mfg-machine-centers", "Machine centers", "Machine Centers", "Individual machines under a work center", Icons.Material.Outlined.PrecisionManufacturing),
        new("Manufacturing (menu)", "Master data", "/todo/mfg-bom-versions", "Production BOM versions", "Production BOM Versions", "Switch between BOMs of one product by effective date", Icons.Material.Outlined.AccountTree),
        new("Manufacturing (menu)", "Master data", "/todo/mfg-routing-versions", "Routing version", "Routing Versions", "Switch between routings of one product by effective date", Icons.Material.Outlined.Route),
        new("Manufacturing (menu)", "Production orders", "/todo/mfg-planned", "Planned production orders", "Planned Prod. Orders", "Production orders generated by planning and not yet confirmed", Icons.Material.Outlined.EditCalendar),
        new("Manufacturing (menu)", "Production orders", "/todo/mfg-released", "Released production orders", "Released Prod. Orders", "In production: issue materials, report work, output", Icons.Material.Outlined.PlayCircle),
        new("Manufacturing (menu)", "Production orders", "/todo/mfg-finished", "Finished production orders", "Finished Prod. Orders", "Production orders completed and closed", Icons.Material.Outlined.CheckCircle),
        new("Manufacturing (menu)", "Journals", "/todo/mfg-consumption", "Consumption journal", "Consumption Journal", "Record raw materials issued to production", Icons.Material.Outlined.Remove),
        new("Manufacturing (menu)", "Journals", "/todo/mfg-output", "Output journal", "Output Journal", "Record completed quantity and actual hours", Icons.Material.Outlined.Add),
        new("Manufacturing (menu)", "Planned", "/todo/mfg-planning", "Planning worksheet", "Planning Worksheet (MRP)", "Explode the BOM by demand and suggest production and purchases", Icons.Material.Outlined.CalendarMonth),
        new("Manufacturing (menu)", "Planned", "/todo/mfg-order-planning", "Order planning", "Order Planning", "See what material is missing for a specific sales order and whether to buy or produce", Icons.Material.Outlined.Assignment),
        new("Manufacturing (menu)", "Subcontracted work", "/todo/mfg-subcontracting", "Subcontracting worksheet", "Subcontracting Worksheet", "Create subcontracting purchase orders for operations handed to outside manufacturers", Icons.Material.Outlined.Engineering),
        new("Manufacturing (menu)", "Ledgers", "/todo/mfg-capacity-entries", "Capacity ledger entries", "Capacity Ledger Entries", "Actual hours and cost used by each operation", Icons.Material.Outlined.Timer),
        new("Manufacturing (menu)", "Reports", "/todo/mfg-wip", "Work in progress valuation", "Inventory Valuation - WIP", "Work-in-progress cost on unfinished production orders", Icons.Material.Outlined.Inventory),
        new("Manufacturing (menu)", "Reports", "/todo/mfg-load", "Work center load", "Work Center Load", "Capacity and scheduled load of each work center by period", Icons.Material.Outlined.Speed),
        // Projects (BC: Projects / Jobs)
        new("Project", "Project", "/todo/jobs", "Project", "Projects", "Job cards: customer, tasks, budget and progress", Icons.Material.Outlined.Work),
        new("Project", "Project", "/todo/job-planning", "Job planning lines", "Project Planning Lines", "Resources, items, expenses and billing amount planned for each task", Icons.Material.Outlined.ViewTimeline),
        new("Project", "Project", "/todo/job-journals", "Job journal", "Project Journals", "Record actual hours, materials and expenses to the job", Icons.Material.Outlined.EditNote),
        new("Project", "Resources", "/todo/resources", "Resources", "Resources", "People and equipment: unit cost, unit price and capacity", Icons.Material.Outlined.Groups),
        new("Project", "Resources", "/todo/time-sheets", "Timesheets", "Time Sheets", "Record hours of each resource on each job by week", Icons.Material.Outlined.Schedule),
        new("Project", "Ledgers", "/todo/job-entries", "Job ledger entries", "Project Ledger Entries", "Actual cost and revenue incurred on jobs", Icons.Material.Outlined.ReceiptLong),
        new("Project", "Ledgers", "/todo/resource-entries", "Resource ledger entries", "Resource Ledger Entries", "Quantity each resource actually used and invoiced", Icons.Material.Outlined.FormatListBulleted),
        new("Project", "Period end", "/todo/job-wip", "Calculate and post job work in progress", "Calc. and Post Project WIP", "Recognize work in progress and revenue by completion progress", Icons.Material.Outlined.Calculate),
        // Service (BC: Service Management)
        new("Service", "Master data", "/todo/service-items", "Service items", "Service Items", "Equipment sold to customers that needs repair and maintenance, with warranty period", Icons.Material.Outlined.Devices),
        new("Service", "Document", "/todo/service-quotes", "Service quotes", "Service Quotes", "Repair quotes; can be converted into service orders", Icons.Material.Outlined.RequestQuote),
        new("Service", "Document", "/todo/service-orders", "Service orders", "Service Orders", "Repair work orders: fault, dispatch, materials and hours", Icons.Material.Outlined.Handyman),
        new("Service", "Document", "/todo/service-invoices", "Service invoices", "Service Invoices", "Invoice service fees directly", Icons.Material.Outlined.Receipt),
        new("Service", "Contracts", "/todo/service-contracts", "Service contracts", "Service Contracts", "Maintenance contracts: scope, interval and invoicing by period", Icons.Material.Outlined.Description),
        new("Service", "Contracts", "/todo/service-contract-quotes", "Service contract quotes", "Service Contract Quotes", "Quotes before a contract is signed", Icons.Material.Outlined.NoteAdd),
        new("Service", "Dispatch", "/todo/service-dispatch", "Dispatch board", "Dispatch Board", "Assign service orders to technicians and schedule times", Icons.Material.Outlined.Assignment),
        new("Service", "Posted", "/todo/posted-service-shipments", "Posted service shipments", "Posted Service Shipments", "Records issued when a service order is completed", Icons.Material.Outlined.LocalShipping),
        new("Service", "Posted", "/todo/posted-service-invoices", "Posted service invoices", "Posted Service Invoices", "Posted service invoice records", Icons.Material.Outlined.ReceiptLong),
        new("Service", "Ledgers", "/todo/service-entries", "Service ledger entries", "Service Ledger Entries", "Materials, hours and invoicing of each service item and contract", Icons.Material.Outlined.FormatListBulleted),
        new("Service", "Ledgers", "/todo/warranty-entries", "Warranty entries", "Warranty Ledger Entries", "Cost of free repairs within the warranty period", Icons.Material.Outlined.VerifiedUser),
        // Fixed assets (BC: Fixed Assets)
        new("Fixed assets (menu)", "Master data", "/todo/fixed-assets", "Fixed assets (menu)", "Fixed Assets", "Asset cards: category, location, owner, depreciation method", Icons.Material.Outlined.Business),
        new("Fixed assets (menu)", "Master data", "/todo/fa-classes", "Fixed asset classes", "FA Classes / Subclasses", "Asset classification: buildings, equipment, vehicles and so on", Icons.Material.Outlined.FolderOpen),
        new("Fixed assets (menu)", "Master data", "/todo/fa-insurance", "Fixed asset insurance", "FA Insurance", "Policies, insured amounts and which assets are insured", Icons.Material.Outlined.VerifiedUser),
        new("Fixed assets (menu)", "Master data", "/todo/depreciation-books", "Depreciation books", "Depreciation Books", "Book depreciation and tax depreciation are calculated separately", Icons.Material.Outlined.MenuBook),
        new("Fixed assets (menu)", "Journals", "/todo/fa-journals", "Fixed asset journal", "FA G/L Journals", "Post acquisition, improvement, impairment and disposal", Icons.Material.Outlined.EditNote),
        new("Fixed assets (menu)", "Journals", "/todo/fa-calc-depreciation", "Calculate depreciation", "Calculate Depreciation", "Calculate and post depreciation in bulk by period", Icons.Material.Outlined.Calculate),
        new("Fixed assets (menu)", "Journals", "/todo/fa-maintenance", "Maintenance registration", "Maintenance", "Repair and maintenance cost of assets", Icons.Material.Outlined.Build),
        new("Fixed assets (menu)", "Ledgers", "/todo/fa-entries", "Fixed asset ledger entries", "FA Ledger Entries", "Acquisition, depreciation and disposal details of each asset", Icons.Material.Outlined.ReceiptLong),
        new("Fixed assets (menu)", "Ledgers", "/todo/fa-maintenance-entries", "Maintenance ledger entries", "Maintenance Ledger Entries", "Repair cost details of each asset", Icons.Material.Outlined.FormatListBulleted),
        new("Fixed assets (menu)", "Reports", "/todo/fa-book-value", "Asset book values", "FA - Book Value", "Changes in cost, accumulated depreciation and net value in the period", Icons.Material.Outlined.Assessment),
        new("Fixed assets (menu)", "Reports", "/todo/fa-projected", "Depreciation forecast", "FA - Projected Value", "Depreciation and net value of future periods", Icons.Material.Outlined.ShowChart),
        // Documents
        new("Document pages", "Document pages", "/todo/documents", "All documents", "Documents", "Uploaded contracts, invoices and voucher attachments; find by partner, document or period", Icons.Material.Outlined.FolderCopy),
        new("Document pages", "Document pages", "/todo/documents-unlinked", "Unlinked documents", "Unlinked Documents", "Files uploaded but not yet attached to a document or partner", Icons.Material.Outlined.LinkOff),
        new("Document pages", "Document pages", "/todo/notes-links", "Notes and links", "Notes & Links", "Remarks and URLs on any record", Icons.Material.Outlined.StickyNote2),
        new("Document pages", "Electronic documents", "/todo/e-documents", "Electronic documents", "E-Documents", "Creation, sending, receiving and status of e-invoices", Icons.Material.Outlined.CloudSync),
        // Human resources (BC: Human Resources)
        new("Human resources", "Employees", "/todo/employees", "Employees", "Employees", "Employee records, departments, positions and contact details", Icons.Material.Outlined.Person),
        new("Human resources", "Employees", "/todo/employee-absences", "Absence registration", "Employee Absences", "Leave, sick leave and other absence records", Icons.Material.Outlined.EventBusy),
        new("Human resources", "Employees", "/todo/employee-qualifications", "Qualifications and contracts", "Qualifications / Contracts", "Employee qualifications, employment contracts and expiry reminders", Icons.Material.Outlined.Description),
        new("Human resources", "Ledgers", "/todo/employee-entries", "Employee ledger entries", "Employee Ledger Entries", "Open balance of employee reimbursements and advances", Icons.Material.Outlined.ReceiptLong),
        // Approvals (BC: Approvals / Workflows)
        new("Approvals", "Approvals", "/todo/approvals-mine", "Awaiting my approval", "Requests to Approve", "Documents waiting for my approval or rejection", Icons.Material.Outlined.Inbox),
        new("Approvals", "Approvals", "/todo/approvals-sent", "My submitted approvals", "Approval Request Entries", "Approvals I started and their progress", Icons.Material.Outlined.Send),
        new("Approvals", "Approvals", "/todo/approvals-log", "Approval log", "Posted Approval Entries", "History of completed approvals", Icons.Material.Outlined.History),
        // Tax
        new("Tax", "Ledgers", "/tax/entries", "VAT entries list", "VAT Entries", "Output, input and settlement VAT details", Icons.Material.Outlined.ReceiptLong),
        new("Tax", "Reports", "/tax/statement", "VAT statement", "VAT Statement", "VAT report summarized by tax code and tag", Icons.Material.Outlined.Summarize),
        new("Tax", "Returns", "/tax/returns", "VAT returns (menu)", "VAT Returns", "Create and submit the VAT return of each period", Icons.Material.Outlined.AssignmentTurnedIn),
        new("Tax", "Returns", "/tax/periods", "VAT return periods", "VAT Return Periods", "Open and close monthly tax return periods", Icons.Material.Outlined.DateRange),
        new("Tax", "Period end", "/tax/settlement", "Calculate and post VAT settlement", "Calc. and Post VAT Settlement", "Carry the period's output and input VAT forward", Icons.Material.Outlined.PlaylistAddCheck),
        new("Tax", "Withholding tax", "/tax/wht", "Withholding tax entries list", "WHT Entries", "Withholding tax on payments: details and voucher summary", Icons.Material.Outlined.RequestQuote),
        new("Tax", "Tools", "/tax/calculator", "Tax trial calculation", "Tax Calculator", "Trial-calculate tax base and tax amount live by tax type and document", Icons.Material.Outlined.Calculate),
        new("Tax", "Import and export statistics", "/todo/intrastat", "EU import and export statistics", "Intrastat", "Statistical reporting of goods moving within the EU", Icons.Material.Outlined.Public),
        // Settings: the drop-down menu holds only 6 areas; one page per area, and the settings in an area have Module = the area name
        new("Settings", "Settings", "/settings/area/system", "Company and system", "Setup · Company and system", "Company information, system parameters, numbering rules, language and extensions", Icons.Material.Outlined.Business),
        new("Settings", "Settings", "/settings/area/users", "Users and permissions", "Setup · Users and permissions", "Users, roles, approval workflows and personal settings", Icons.Material.Outlined.ManageAccounts),
        new("Settings", "Settings", "/settings/area/posting", "Posting setup", "Setup · Posting setup", "Which account each business combination maps to", Icons.Material.Outlined.GridOn),
        new("Settings", "Settings", "/settings/area/rules", "Business rules", "Setup · Business rules", "Payment and collection terms, code tables, parallel currencies and foreign currency rounding, tax rules", Icons.Material.Outlined.Rule),
        new("Settings", "Settings", "/settings/area/output", "Printing, documents and integration", "Setup · Printing, documents and integration", "Print formats, document sending, document categories and external connections", Icons.Material.Outlined.Print),
        new("Settings", "Settings", "/settings/area/data", "Data and audit", "Setup · Data and audit", "Data retention, compression, sensitive fields and privacy", Icons.Material.Outlined.Policy),
        new("Company and system", "Company", "/todo/company-info", "Company information", "Company Information", "Company name, address, tax ID, bank details and logo, used when printing documents", Icons.Material.Outlined.Business),
        new("Company and system", "Company", "/settings/companies", "Company management", "Companies", "Create, copy, rename and archive companies", Icons.Material.Outlined.Apartment),
        new("Company and system", "Company", "/settings/bc-config", "System settings and dimensions", "BC Setup & Dimensions", "G/L, sales, purchase and inventory setup, user windows, dimensions and unit variants", Icons.Material.Outlined.Tune),
        new("Company and system", "System", "/todo/no-series", "Number series", "No. Series", "Numbering rules and current number of each document type", Icons.Material.Outlined.FormatListNumbered),
        new("Company and system", "System", "/todo/languages", "Languages", "Languages / Translations", "Languages and translations of the interface and printed documents", Icons.Material.Outlined.Language),
        new("Company and system", "System", "/todo/job-queue", "Job queue", "Job Queue", "Scheduled tasks: automatic posting, sending, rate updates", Icons.Material.Outlined.WorkHistory),
        new("Company and system", "System", "/todo/extensions", "Extension management", "Extension Management", "Install and uninstall plug-ins and apps", Icons.Material.Outlined.Extension),
        new("Company and system", "System", "/settings/developer", "Developer mode", "Developer Mode", "Show placeholders for features not built yet, to see the whole picture", Icons.Material.Outlined.Code),
        new("Users and permissions", "Users", "/settings/users", "Users", "Users", "User accounts, their roles in each company and status", Icons.Material.Outlined.Person),
        new("Users and permissions", "Users", "/settings/roles", "Roles and permissions", "Permission Sets", "Which modules and data a role can see and change", Icons.Material.Outlined.AdminPanelSettings),
        new("Users and permissions", "Users", "/settings/my", "My settings", "My Settings", "My account, roles in each company, default company and password", Icons.Material.Outlined.ManageAccounts),
        new("Users and permissions", "Approvals", "/settings/approvals", "Approval workflow setup", "Workflows", "Which documents, above what amount, need whose approval", Icons.Material.Outlined.AccountTree),
        new("Users and permissions", "Approvals", "/settings/approval-delegates", "Delegate approvers", "Approval Substitutes", "When an approver is away, who approves for them and in which dates", Icons.Material.Outlined.ManageAccounts),
        new("Users and permissions", "Home and notifications", "/todo/role-centers", "Home role center", "Role Centers", "Pending counts and key indicator cards shown by role", Icons.Material.Outlined.Dashboard),
        new("Users and permissions", "Home and notifications", "/todo/notifications", "Notifications and to-dos", "Notifications / User Tasks", "Documents due, approval reminders, tasks assigned to me", Icons.Material.Outlined.NotificationsNone),
        new("Posting setup", "General ledger", "/setup/general", "General posting setup", "General Posting Setup", "Business group × product group maps income statement and accrual accounts", Icons.Material.Outlined.GridOn),
        new("Posting setup", "General ledger", "/setup/gen-bus-groups", "Gen. bus. posting group", "Gen. Business Posting Groups", "By partner: domestic, export, import and so on", Icons.Material.Outlined.Groups),
        new("Posting setup", "General ledger", "/setup/gen-prod-groups", "General product posting groups", "Gen. Product Posting Groups", "By item and service: finished goods, services and so on", Icons.Material.Outlined.Category),
        new("Posting setup", "General ledger", "/setup/reason-codes", "Reason code", "Reason Codes", "Business reason codes used on documents and entries", Icons.Material.Outlined.HelpOutline),
        new("Posting setup", "General ledger", "/todo/dimension-combinations", "Dimension combination restrictions", "Dimension Combinations", "Which dimension values cannot be used together", Icons.Material.Outlined.Rule),
        new("Posting setup", "Partners and banks", "/setup/customer-groups", "Cust. posting group", "Customer Posting Groups", "Customer posting groups map to receivables accounts", Icons.Material.Outlined.PersonOutline),
        new("Posting setup", "Partners and banks", "/setup/vendor-groups", "Vend. posting group", "Vendor Posting Groups", "Vendor posting groups map to payables accounts", Icons.Material.Outlined.LocalShipping),
        new("Posting setup", "Partners and banks", "/setup/bank-groups", "Bank account posting group", "Bank Account Posting Groups", "Bank account posting groups map to G/L accounts", Icons.Material.Outlined.AccountBalanceWallet),
        new("Posting setup", "Inventory and assets", "/setup/inventory", "Inventory posting setup", "Inventory Posting Setup", "Warehouse × inventory group maps inventory and accrual accounts", Icons.Material.Outlined.Warehouse),
        new("Posting setup", "Inventory and assets", "/setup/inventory-groups", "Inventory posting groups", "Inventory Posting Groups", "By inventory type: raw materials, merchandise and so on", Icons.Material.Outlined.Inventory2),
        new("Posting setup", "Inventory and assets", "/todo/fa-posting-groups", "Fixed asset posting groups", "FA Posting Groups", "Cost, accumulated depreciation, depreciation expense and disposal gain/loss accounts", Icons.Material.Outlined.GridOn),
        new("Posting setup", "Tax", "/setup/vat", "VAT posting setup", "VAT Posting Setup", "Rates, calculation types, allocation lines and unrealized tax setup", Icons.Material.Outlined.Percent),
        new("Business rules", "Receipts and payments", "/setup/payment-terms", "Payment terms and collection terms", "Payment / Reminder / Fin. Charge Terms", "Payment periods, cash discounts, reminders and interest rules", Icons.Material.Outlined.EventNote),
        new("Business rules", "Receipts and payments", "/setup/party-lookups", "Customer / vendor code tables", "Party Lookup Codes", "Codes for salespeople, payment methods, shipping and price groups", Icons.Material.Outlined.ListAlt),
        new("Business rules", "Foreign currency", "/gl/parallel-currencies", "Parallel currency", "Additional Reporting Currency", "The book also keeps accounts in one or more other currencies at the same time, such as a group reporting currency", Icons.Material.Outlined.Layers),
        new("Business rules", "Foreign currency", "/todo/currency-invoice-rounding", "Invoice rounding precision", "Invoice Rounding Precision", "To how many decimals each currency's invoice total is rounded (such as 0.05, 1) and the rounding direction", Icons.Material.Outlined.Straighten),
        new("Business rules", "Foreign currency", "/todo/currency-appln-rounding", "Application rounding", "Appln. Rounding Precision", "Rounding difference allowed when documents in different currencies are applied to each other", Icons.Material.Outlined.Tune),
        new("Business rules", "Foreign currency", "/todo/currency-payment-tolerance", "Payment tolerance by currency", "Payment Tolerance by Currency", "Percentage and maximum amount of under- or overpayment allowed for each currency", Icons.Material.Outlined.PriceCheck),
        new("Business rules", "Tax", "/todo/vat-rate-change", "VAT rate changes", "VAT Rate Change Tool", "When rates change, switch items, posting groups and open documents to the new rate in bulk", Icons.Material.Outlined.PriceChange),
        new("Business rules", "Tax", "/todo/non-deductible-vat", "Non-deductible VAT", "Non-Deductible VAT", "Share of input tax that cannot be deducted, charged to cost or expense", Icons.Material.Outlined.Percent),
        new("Business rules", "Bank", "/todo/bank-match-rules", "Text-to-account mapping", "Text-to-Account Mapping", "Map bank transaction descriptions containing certain text to accounts or partners automatically", Icons.Material.Outlined.Rule),
        new("Printing, documents and integration", "Printing and sending", "/todo/report-selections", "Report selection and layout", "Report Selections / Layouts", "Which print format each document uses, custom layouts", Icons.Material.Outlined.Print),
        new("Printing, documents and integration", "Printing and sending", "/todo/document-sending", "Document sending", "Document Sending Profiles", "Email accounts and sending methods (email, print, e-document)", Icons.Material.Outlined.Email),
        new("Printing, documents and integration", "Printing and sending", "/todo/scheduled-reports", "Scheduled reports and report inbox", "Scheduled Reports / Report Inbox", "Reports are generated on a schedule and the results go into the inbox", Icons.Material.Outlined.Schedule),
        new("Printing, documents and integration", "Document pages", "/todo/document-types", "Document categories", "Document Types", "Classification and mandatory requirements for contracts, invoices, bank slips and so on", Icons.Material.Outlined.Label),
        new("Printing, documents and integration", "Document pages", "/todo/document-retention", "Retention period", "Retention Policies", "How many years each type of document is kept and what happens on expiry", Icons.Material.Outlined.Schedule),
        new("Printing, documents and integration", "Integration", "/todo/bank-formats", "Bank import and export formats", "Bank Export/Import Setup", "Bank statement file formats (CSV, CAMT, MT940 and so on)", Icons.Material.Outlined.ImportExport),
        new("Printing, documents and integration", "Integration", "/todo/webhooks", "Webhook", "Webhook Subscriptions", "Push events such as document posting to external systems", Icons.Material.Outlined.CloudSync),
        new("Printing, documents and integration", "Integration", "/todo/ecommerce-shops", "Online stores", "Shopify Shops", "Connected web shops: item, stock and price sync settings", Icons.Material.Outlined.Storefront),
        new("Printing, documents and integration", "Integration", "/todo/ecommerce-orders", "Online order sync", "Shop Orders", "Orders pulled back from web shops, converted into sales orders or invoices", Icons.Material.Outlined.CloudSync),
        new("Data and audit", "Data", "/todo/retention-policies", "Data retention policy", "Retention Policies", "How long logs, attachments and other data are kept", Icons.Material.Outlined.DeleteSweep),
        new("Data and audit", "Data", "/todo/date-compression", "Date compression", "Date Compression", "Merge old years' detailed entries into summaries to reduce data", Icons.Material.Outlined.Compress),
        new("Data and audit", "Data", "/todo/field-monitoring", "Field monitoring", "Field Monitoring", "Remind when a sensitive field (such as a bank account number) is changed", Icons.Material.Outlined.Sensors),
        new("Data and audit", "Data", "/todo/data-privacy", "Data classification and privacy requests", "Data Classification / Privacy", "Mark sensitive data, handle personal data access and deletion requests", Icons.Material.Outlined.PrivacyTip),
    ];

    /// Detail pages: path prefix → (list page path, label for the record).
    static readonly (string Prefix, string Parent, string LabelKey)[] Details = [
        ("/gl/financial-reports/", "/gl/financial-reports", "Reports"), ("/gl/fr-drill/", "/gl/financial-reports", "Drill down"),
        ("/gl/doc/", "/gl", "Document"), ("/gl/vouchers/", "/gl/vouchers", "Voucher document"), ("/gl/currencies/", "/gl/currencies", "Currency"),
        ("/trade/orders/sales/", "/trade/orders?side=sales", "Sales order"), ("/trade/orders/purchase/", "/trade/orders?side=purchase", "Purchase order"),
        ("/trade/invoices/sales/", "/trade/invoices?side=sales", "Sales invoice"), ("/trade/invoices/purchase/", "/trade/invoices?side=purchase", "Purchase invoice"), ("/gl/items/", "/gl/items", "Item"), ("/items/counts/", "/items/counts", "Inventory counts"), ("/items/receipts/", "/items/receipts", "Receipt"), ("/items/shipments/", "/items/shipments", "Shipment"), ("/items/transfers/", "/items/transfers", "Transfer order"),("/items/revaluation/", "/items/revaluation", "Revaluation"), ("/gl/tracking/", "/gl/tracking", "Item"),
        ("/trade/credit-memos/sales/", "/trade/credit-memos?side=sales", "Sales credit memo"), ("/trade/credit-memos/purchase/", "/trade/credit-memos?side=purchase", "Purchase credit memo"),
        ("/trade/debit-notes/sales/", "/trade/debit-notes?side=sales", "Sales debit memo"), ("/trade/debit-notes/purchase/", "/trade/debit-notes?side=purchase", "Purchase debit memo"),
        ("/trade/return-orders/sales/", "/trade/return-orders?side=sales", "Sales return order"), ("/trade/return-orders/purchase/", "/trade/return-orders?side=purchase", "Purchase return order"),
        ("/tax/returns/", "/tax/returns", "Returns"),
        ("/trade/applications/", "/trade/applications", "Application document"),
        ("/ar/customers/", "/ar/customers", "Customer"), ("/ar/entries/", "/ar/entries", "Entries"), ("/ap/vendors/", "/ap/vendors", "Vendor"),
        ("/ap/entries/", "/ap/entries", "Entries"), ("/bank/accounts/", "/bank/accounts", "Bank account"), ("/bank/reconciliations/", "/bank/reconciliations", "Statement"),
        ("/bank/receipts/", "/bank/receipts", "Receipt document"), ("/bank/payments/", "/bank/payments", "Payment document"), ("/bank/transfers/", "/bank/transfers", "Transfer voucher"),
    ];

    public static string PathOf(string uri)
    {
        var p = new Uri(uri).AbsolutePath.TrimEnd('/');
        return p == "" ? "/" : p;
    }

    /// A page by its path, or by path + "?side=" (one list page that Sales and Purchases each open for their side);
    /// a bare path of such a page resolves to its first entry.
    public static PageInfo? Page(string path) =>
        Everything.FirstOrDefault(x => x.Path == path) ?? Everything.FirstOrDefault(x => x.Path.StartsWith(path + "?"))
        ?? (path == "/settings" ? AreaOf("Company and system") : null);

    /// The 6 settings areas: one page per area (/settings/area/...), and the settings in an area have the area name as Module and are not listed separately in the top menu.
    public static IReadOnlyList<PageInfo> Areas => All.Where(x => x.Path.StartsWith("/settings/area/")).ToList();

    /// The settings area page of a Settings item's module (its area name key), or null.
    public static PageInfo? AreaOf(string moduleKey) => Everything.FirstOrDefault(a => a.Path.StartsWith("/settings/area/") && a.NameKey == moduleKey);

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
        foreach (var (prefix, parent, labelKey) in Details)
            if (path.StartsWith(prefix))
            {
                var rest = path[prefix.Length..];
                // "117/edit" is the record's edit page: "10001 Hot-rolled steel plate - Edit".
                var edit = rest.EndsWith("/edit");
                var key = edit ? rest[..^5] : rest;
                var known = name != null && int.TryParse(key, out var id) ? name(prefix, id) : null;
                if (edit && known != null) known += L.T(" · Edit");
                return (Page(parent), known ?? DetailLabel(L.T(labelKey), rest));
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

    /// The home page of a module or settings area, from its key.
    public static string ModuleHome(string moduleKey) =>
        AreaOf(moduleKey)?.Path
        ?? (Everything.FirstOrDefault(x => x.ModuleKey == moduleKey && !IsTodo(x)) ?? Everything.First(x => x.ModuleKey == moduleKey)).Path;

    /// A menu entry whose page isn't built yet: it opens the placeholder page.
    public static bool IsTodo(PageInfo p) => p.Path.StartsWith("/todo/");
}
