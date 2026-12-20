
export type ModuleKey = "ar_ap" | "bank" | "tax" | "inventory" | "trade" | "assets";

export interface MenuLink {
  key?: string;
  label: string;
  to?: string;
  module?: ModuleKey;
}

export interface MenuSection {
  title: string;
  links: MenuLink[];
}

export interface MenuGroup {
  key: string;
  label: string;
  sections: MenuSection[];
  links: MenuLink[];
}

function group(key: string, label: string, sections: MenuSection[]): MenuGroup {
  return {
    key,
    label,
    sections,
    links: sections.flatMap((s) => s.links),
  };
}

export const MENU: MenuGroup[] = [
  group("gl", "General Ledger", [
    {
      title: "Daily",
      links: [
        { key: "gl.vouchers.drafts", label: "Journal Vouchers", to: "gl/vouchers/drafts" },
        { key: "gl.recurring", label: "Recurring General Journals", to: "gl/recurring-vouchers" },
        { key: "gl.vouchers", label: "Posted Journal Vouchers", to: "gl/vouchers" },
        { key: "gl.accounts", label: "Chart of Accounts", to: "gl/accounts" },
        { key: "gl.budgets", label: "G/L Budgets", to: "gl/budgets" },
        { key: "gl.statistical-journal", label: "Statistical Accounts Journal", to: "gl/statistical-journal" },
      ],
    },
    {
      title: "Inquiries",
      links: [
        { key: "gl.entries", label: "General Ledger Entries", to: "gl/entries" },
        { key: "gl.find-entries", label: "Find Entries", to: "gl/find-entries" },
        { key: "gl.statistical-entries", label: "Statistical Ledger Entries", to: "gl/statistical-accounts/entries" },
      ],
    },
    {
      title: "Period-End & Reports",
      links: [
        { key: "gl.period-close", label: "Period Close & Year-End", to: "gl/period-close" },
        { key: "gl.deferral-schedules", label: "Deferral Schedules", to: "gl/deferral-schedules" },
        { key: "gl.rate-adjustments", label: "Exch. Rate Adjustment", to: "gl/rate-adjustments" },
        { key: "reports.trial-balance", label: "Trial Balance", to: "reports/trial-balance" },
        { key: "reports.detail-trial-balance", label: "Detailed Trial Balance", to: "reports/detail-trial-balance" },
        { key: "reports.pnl", label: "Profit & Loss", to: "reports/statements/profit-and-loss" },
        { key: "reports.bs", label: "Balance Sheet", to: "reports/statements/balance-sheet" },
        { key: "reports.cf", label: "Cash Flow", to: "reports/statements/cash-flow" },
      ],
    },
    {
      title: "Setup",
      links: [
        { key: "gl.statistical-accounts", label: "Statistical Accounts", to: "gl/statistical-accounts" },
        { key: "gl.allocation-accounts", label: "Allocation Accounts", to: "gl/allocation-accounts" },
        { key: "gl.deferral-templates", label: "Deferral Templates", to: "gl/deferral-templates" },
        { key: "settings.currencies", label: "Currencies & Exchange Rates", to: "settings/currencies" },
        { key: "settings.parallel-currencies", label: "Parallel Currencies", to: "settings/parallel-currencies" },
        { key: "settings.dimensions", label: "Dimensions", to: "settings/dimensions" },
        { key: "settings.no-series", label: "No. Series", to: "settings/no-series" },
        { key: "settings.voucher-templates", label: "Voucher Templates", to: "settings/voucher-templates" },
      ],
    },
  ]),
  group("banking", "Banking", [
    {
      title: "Daily",
      links: [
        { key: "bank.transactions", label: "Transactions", to: "bank/transactions", module: "bank" },
        { key: "bank.accounts", label: "Bank Accounts", to: "bank/accounts", module: "bank" },
        { key: "bank.entries", label: "Bank Entries", to: "bank/entries", module: "bank" },
        { key: "bank.reconciliations", label: "Bank Acc. Reconciliations", to: "bank/reconciliations", module: "bank" },
        { key: "bank.statements", label: "Bank Account Statements", to: "bank/statements", module: "bank" },
      ],
    },
    {
      title: "Setup",
      links: [
        { key: "bank.posting-groups", label: "Bank Account Posting Groups", to: "bank/posting-groups", module: "bank" },
        { key: "bank.text-rules", label: "Text-to-Account Mapping", to: "bank/text-rules", module: "bank" },
      ],
    },
  ]),
  group("sales", "Sales", [
    {
      title: "Daily",
      links: [
        { key: "sales.invoices", label: "Sales Invoices", to: "sales/invoices", module: "trade" },
        { key: "sales.credit-memos", label: "Sales Credit Memos", to: "sales/credit-memos", module: "trade" },
        { key: "sales.posted-invoices", label: "Posted Sales Invoices", to: "sales/posted-invoices", module: "trade" },
        { key: "sales.posted-credit-memos", label: "Posted Sales Credit Memos", to: "sales/posted-credit-memos", module: "trade" },
        { key: "sales.receipts", label: "Customer Receipts", to: "sales/receipts", module: "ar_ap" },
        { key: "sales.applications", label: "Application Vouchers", to: "sales/application-vouchers", module: "ar_ap" },
      ],
    },
    {
      title: "Inquiries & Reports",
      links: [
        { key: "sales.customers", label: "Customers", to: "customers", module: "ar_ap" },
        { key: "sales.customer-entries", label: "Customer Ledger Entries", to: "sales/customer-entries", module: "ar_ap" },
        { key: "reports.ar-aging", label: "Accounts Receivable Aging", to: "reports/ar-aging", module: "ar_ap" },
        { key: "reports.sales-cogs-split", label: "COGS Split & Cost Ledger", to: "reports/sales-cogs-split", module: "inventory" },
        { key: "reports.sales-tax-register", label: "Sales Tax Register", to: "reports/sales-tax-register", module: "trade" },
      ],
    },
  ]),
  group("purchasing", "Purchasing", [
    {
      title: "Daily",
      links: [
        { key: "purchases.invoices", label: "Purchase Invoices", to: "purchases/invoices", module: "trade" },
        { key: "purchases.credit-memos", label: "Purchase Credit Memos", to: "purchases/credit-memos", module: "trade" },
        { key: "purchases.posted-invoices", label: "Posted Purchase Invoices", to: "purchases/posted-invoices", module: "trade" },
        { key: "purchases.posted-credit-memos", label: "Posted Purchase Credit Memos", to: "purchases/posted-credit-memos", module: "trade" },
        { key: "purchases.payments", label: "Vendor Payments", to: "purchases/payments", module: "ar_ap" },
        { key: "purchases.suggest-payments", label: "Suggest Vendor Payments", to: "purchases/suggest-payments", module: "ar_ap" },
        { key: "purchases.applications", label: "Application Vouchers", to: "purchases/application-vouchers", module: "ar_ap" },
      ],
    },
    {
      title: "Inquiries & Reports",
      links: [
        { key: "purchases.vendors", label: "Vendors", to: "vendors", module: "ar_ap" },
        { key: "purchases.vendor-entries", label: "Vendor Ledger Entries", to: "purchases/vendor-entries", module: "ar_ap" },
        { key: "reports.ap-aging", label: "Accounts Payable Aging", to: "reports/ap-aging", module: "ar_ap" },
        { key: "reports.purchase-tax-register", label: "Purchase Tax Register", to: "reports/purchase-tax-register", module: "trade" },
      ],
    },
    {
      title: "Setup",
      links: [
        { key: "settings.item-charges", label: "Item Charges", to: "settings/item-charges", module: "trade" },
      ],
    },
  ]),
  group("inventory", "Inventory", [
    {
      title: "Daily",
      links: [
        { key: "inventory.receipts", label: "Inventory Receipts", to: "inventory/receipts", module: "inventory" },
        { key: "inventory.shipments", label: "Inventory Shipments", to: "inventory/shipments", module: "inventory" },
        { key: "inventory.receipts.posted", label: "Posted Invt. Receipts", to: "inventory/receipts/posted", module: "inventory" },
        { key: "inventory.shipments.posted", label: "Posted Invt. Shipments", to: "inventory/shipments/posted", module: "inventory" },
        { key: "inventory.transfers", label: "Transfer Orders", to: "inventory/transfers", module: "inventory" },
        { key: "inventory.transfer-shipments", label: "Posted Transfer Shipments", to: "inventory/transfer-shipments", module: "inventory" },
        { key: "inventory.transfer-receipts", label: "Posted Transfer Receipts", to: "inventory/transfer-receipts", module: "inventory" },
        { key: "inventory.counts", label: "Phys. Inventory Journals", to: "inventory/counts", module: "inventory" },
        { key: "inventory.revaluations", label: "Revaluation Journals", to: "inventory/revaluations", module: "inventory" },
        { key: "inventory.item-charges", label: "Item Charge Assignments", to: "inventory/item-charges", module: "inventory" },
      ],
    },
    {
      title: "Master & Inquiries",
      links: [
        { key: "inventory.items", label: "Items", to: "inventory/items", module: "inventory" },
        { key: "inventory.item-entries", label: "Item Ledger Entries", to: "inventory/item-entries", module: "inventory" },
        { key: "inventory.locations", label: "Locations", to: "inventory/locations", module: "inventory" },
        { key: "inventory.categories", label: "Item Categories", to: "inventory/categories", module: "inventory" },
        { key: "inventory.attributes", label: "Item Attributes", to: "inventory/attributes", module: "inventory" },
        { key: "inventory.bins", label: "Bins", to: "inventory/bins", module: "inventory" },
        { key: "inventory.periods", label: "Inventory Periods", to: "inventory/periods", module: "inventory" },
      ],
    },
    {
      title: "Reports",
      links: [
        { key: "inventory.reports.valuation", label: "Inventory Valuation", to: "inventory/reports/valuation", module: "inventory" },
        { key: "inventory.reports.valuation-cat", label: "Inventory Valuation by Category", to: "inventory/reports/valuation-by-category", module: "inventory" },
        { key: "inventory.reports.aging", label: "Inventory Aging", to: "inventory/reports/aging", module: "inventory" },
        { key: "inventory.reports.availability", label: "Item Availability by Location", to: "inventory/reports/availability", module: "inventory" },
        { key: "inventory.reports.stock", label: "Items by Location", to: "inventory/reports/stock-by-location", module: "inventory" },
        { key: "inventory.reports.stock-card", label: "Stock Card", to: "inventory/reports/stock-card", module: "inventory" },
        { key: "inventory.reports.movement", label: "Inventory Movement", to: "inventory/reports/movement", module: "inventory" },
        { key: "inventory.reports.turnover", label: "Inventory Turnover", to: "inventory/reports/turnover", module: "inventory" },
        { key: "inventory.reports.margin", label: "Item Sales Margin", to: "inventory/reports/sales-margin", module: "inventory" },
        { key: "inventory.reports.gl-recon", label: "Inventory to G/L Reconcile", to: "inventory/reports/gl-reconciliation", module: "inventory" },
      ],
    },
  ]),
  group("tax", "Tax", [
    {
      title: "Daily",
      links: [
        { key: "tax.vat-entries", label: "VAT Entries", to: "tax/vat-entries", module: "tax" },
        { key: "tax.wht-entries", label: "WHT Entries", to: "tax/wht-entries", module: "tax" },
      ],
    },
    {
      title: "Period-End",
      links: [{ key: "tax.returns", label: "Tax Returns & Filings", to: "tax/filings", module: "tax" }],
    },
    {
      title: "Setup",
      links: [
        { key: "tax.vat-setup", label: "VAT Setup", to: "tax/setup", module: "tax" },
        { key: "tax.vat-bus-groups", label: "VAT Business Posting Groups", to: "tax/vat-bus-groups", module: "tax" },
        { key: "tax.vat-prod-groups", label: "VAT Product Posting Groups", to: "tax/vat-prod-groups", module: "tax" },
        { key: "tax.vat-posting-setup", label: "VAT Posting Setup", to: "tax/vat-posting-setup", module: "tax" },
        { key: "tax.types", label: "Tax Types", to: "tax/types", module: "tax" },
      ],
    },
  ]),
  group("assets", "Fixed Assets", [
    {
      title: "Daily & Reports",
      links: [
        { key: "assets.cards", label: "Fixed Assets", to: "assets/cards", module: "assets" },
        { key: "assets.entries", label: "FA Ledger Entries", to: "assets/entries", module: "assets" },
        { key: "assets.book-value", label: "Fixed Asset - Book Value", to: "assets/reports/book-value", module: "assets" },
      ],
    },
    {
      title: "Setup",
      links: [
        { key: "assets.setup", label: "Fixed Asset Setup", to: "assets/setup", module: "assets" },
        { key: "assets.depr-books", label: "Depreciation Books", to: "assets/depr-books", module: "assets" },
        { key: "assets.posting-groups", label: "FA Posting Groups", to: "assets/posting-groups", module: "assets" },
        { key: "assets.classes", label: "FA Classes", to: "assets/classes", module: "assets" },
      ],
    },
  ]),
];

export const GEAR_MENU: MenuLink[] = [
  { key: "settings.manual", label: "Manual Setup", to: "settings" },
  { key: "settings.company", label: "Company Information", to: "settings/company" },
  { key: "settings.modules", label: "Modules", to: "settings/modules" },
  { key: "settings.gl-setup", label: "General Ledger Setup", to: "settings/gl-setup" },
  { key: "settings.templates", label: "Report Layouts", to: "settings/templates" },
  { key: "settings.email", label: "Email Accounts & SMTP", to: "settings/email" },
  { key: "reports.inbox", label: "Report Inbox", to: "reports/inbox" },
  { key: "settings.jobs", label: "Job Queue Entries", to: "settings/jobs" },
  { key: "settings.workflows", label: "Workflows", to: "settings/workflows" },
  { key: "settings.change-log", label: "Change Log Entries", to: "settings/change-log" },
];

export const REPORTS_CATALOG: MenuGroup[] = [
  group("reports.finance", "Finance & General Ledger", [
    {
      title: "Financial Statements",
      links: [
        { key: "reports/statements/profit-and-loss", label: "Profit & Loss", to: "reports/statements/profit-and-loss" },
        { key: "reports/statements/balance-sheet", label: "Balance Sheet", to: "reports/statements/balance-sheet" },
        { key: "reports/statements/cash-flow", label: "Cash Flow", to: "reports/statements/cash-flow" },
      ],
    },
    {
      title: "Trial Balances & Analysis",
      links: [
        { key: "reports/trial-balance", label: "Trial Balance", to: "reports/trial-balance" },
        { key: "reports/detail-trial-balance", label: "Detailed Trial Balance", to: "reports/detail-trial-balance" },
        { key: "reports/trial-balance-by-period", label: "Trial Balance by Period", to: "reports/trial-balance-by-period" },
        { key: "reports/balance-by-dimension", label: "G/L Balance by Dimension", to: "reports/balance-by-dimension" },
      ],
    },
  ]),
  group("reports.tax", "Tax Registers", [
    {
      title: "Atomic Tax Registers",
      links: [
        { key: "reports/sales-tax-register", label: "Sales Tax Register", to: "reports/sales-tax-register", module: "tax" },
        { key: "reports/purchase-tax-register", label: "Purchase Tax Register", to: "reports/purchase-tax-register", module: "tax" },
      ],
    },
  ]),
  group("reports.arap", "Sales, Purchasing & Banking", [
    {
      title: "Receivables & Payables",
      links: [
        { key: "reports/ar-aging", label: "Accounts Receivable Aging", to: "reports/ar-aging", module: "ar_ap" },
        { key: "reports/ap-aging", label: "Accounts Payable Aging", to: "reports/ap-aging", module: "ar_ap" },
        { key: "reports/customer-statement", label: "Customer Statement", to: "reports/customer-statement", module: "ar_ap" },
        { key: "reports/vendor-statement", label: "Vendor Statement", to: "reports/vendor-statement", module: "ar_ap" },
        { key: "reports/customer-roll-forward", label: "Customer Roll-Forward", to: "reports/customer-roll-forward", module: "ar_ap" },
        { key: "reports/vendor-roll-forward", label: "Vendor Roll-Forward", to: "reports/vendor-roll-forward", module: "ar_ap" },
        { key: "reports/sales-statistics", label: "Sales Statistics", to: "reports/sales-statistics", module: "trade" },
        { key: "reports/sales-cogs-split", label: "COGS Split & Cost Ledger", to: "reports/sales-cogs-split", module: "inventory" },
        { key: "reports/purchase-statistics", label: "Purchase Statistics", to: "reports/purchase-statistics", module: "trade" },
        { key: "reports/bank-summary", label: "Bank Period Summary", to: "reports/bank-summary", module: "bank" },
      ],
    },
  ]),
  group("reports.inventory", "Inventory & Fixed Assets", [
    {
      title: "Inventory",
      links: [
        { key: "inventory/reports/valuation", label: "Inventory Valuation", to: "inventory/reports/valuation", module: "inventory" },
        { key: "inventory/reports/valuation-by-category", label: "Inventory Valuation by Category", to: "inventory/reports/valuation-by-category", module: "inventory" },
        { key: "inventory/reports/aging", label: "Inventory Aging", to: "inventory/reports/aging", module: "inventory" },
        { key: "inventory/reports/availability", label: "Item Availability by Location", to: "inventory/reports/availability", module: "inventory" },
        { key: "inventory/reports/stock-by-location", label: "Items by Location", to: "inventory/reports/stock-by-location", module: "inventory" },
        { key: "inventory/reports/stock-card", label: "Stock Card", to: "inventory/reports/stock-card", module: "inventory" },
        { key: "inventory/reports/movement", label: "Inventory Movement", to: "inventory/reports/movement", module: "inventory" },
        { key: "inventory/reports/turnover", label: "Inventory Turnover", to: "inventory/reports/turnover", module: "inventory" },
        { key: "inventory/reports/sales-margin", label: "Item Sales Margin", to: "inventory/reports/sales-margin", module: "inventory" },
        { key: "inventory/reports/gl-reconciliation", label: "Inventory to G/L Reconcile", to: "inventory/reports/gl-reconciliation", module: "inventory" },
      ],
    },
    {
      title: "Fixed Assets",
      links: [
        { key: "assets/reports/book-value", label: "Fixed Asset - Book Value", to: "assets/reports/book-value", module: "assets" },
      ],
    },
  ]),
];

export const QUICK_LINKS: MenuLink[] = [
  { key: "quick.customers", label: "Customers", to: "customers", module: "ar_ap" },
  { key: "quick.vendors", label: "Vendors", to: "vendors", module: "ar_ap" },
  { key: "quick.items", label: "Items", to: "inventory/items", module: "inventory" },
  { key: "quick.banks", label: "Bank Accounts", to: "bank/accounts", module: "bank" },
  { key: "quick.coa", label: "Chart of Accounts", to: "gl/accounts" },
];

export function visibleLinks(links: MenuLink[], enabled: Set<string>, hiddenKeys?: Set<string>): MenuLink[] {
  return links.filter(
    (l) =>
      (l.module === undefined || enabled.has(l.module)) &&
      (!hiddenKeys || !l.key || !hiddenKeys.has(l.key)),
  );
}

export function visibleMenus(menus: MenuGroup[], enabled: Set<string>, hiddenKeys?: Set<string>): MenuGroup[] {
  return menus
    .filter((m) => !hiddenKeys || !hiddenKeys.has(m.key))
    .map((m) => {
      const sections = m.sections
        .map((sec) => ({ ...sec, links: visibleLinks(sec.links, enabled, hiddenKeys) }))
        .filter((sec) => sec.links.length > 0);
      return { ...m, sections, links: sections.flatMap((sec) => sec.links) };
    })
    .filter((m) => m.links.length > 0);
}

export interface PageHit {
  label: string;
  menu: string;
  to: string;
}

export function pageHits(menus: MenuGroup[], query: string, gearLinks: MenuLink[] = GEAR_MENU): PageHit[] {
  const q = query.trim().toLowerCase();
  if (!q) return [];
  const hits: PageHit[] = [];
  const seen = new Set<string>();
  for (const menu of menus) {
    for (const link of menu.links) {
      if (!link.to || seen.has(link.to)) continue;
      if (!link.label.toLowerCase().includes(q) && !menu.label.toLowerCase().includes(q)) continue;
      seen.add(link.to);
      hits.push({ label: link.label, menu: menu.label, to: link.to });
    }
  }
  for (const link of gearLinks) {
    if (!link.to || seen.has(link.to)) continue;
    if (!link.label.toLowerCase().includes(q) && !"settings".includes(q)) continue;
    seen.add(link.to);
    hits.push({ label: link.label, menu: "Settings", to: link.to });
  }
  return hits;
}
