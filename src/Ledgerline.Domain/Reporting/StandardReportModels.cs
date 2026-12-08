namespace Ledgerline.Domain.Reporting;

/// Definition of a standard ERP report or batch preview report (ported from Rust reports/*.json).
public sealed record StandardReportDef(
    string Code,
    string Name,
    string Category,
    string Description,
    bool SupportsDateRange,
    bool SupportsAsOf,
    bool SupportsExport);

/// Column descriptor for a tabular report output and its CSV / Excel / Print HTML exporters.
public sealed record ReportColumn(
    string Key,
    string Header,
    string Align = "left",
    string Format = "");

/// Executed tabular report dataset with column metadata, rows, and summary totals.
public sealed record TabularReport(
    string Code,
    string Title,
    string Subtitle,
    string CompanyName,
    string Currency,
    DateTime GeneratedAtUtc,
    List<ReportColumn> Columns,
    List<Dictionary<string, object?>> Rows,
    Dictionary<string, object?> Totals);

/// Complete catalog of the 27 standard BC-style financial, tax, inventory, banking, and batch reports.
public static class StandardReports
{
    public static readonly IReadOnlyList<StandardReportDef> Catalog =
    [
        // General Ledger
        new(
            "trial-balance",
            "Trial Balance",
            "General Ledger",
            "Opening balance, period debit/credit turnover, net change, and ending debit/credit balance per posting account.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "detail-trial-balance",
            "Detail Trial Balance",
            "General Ledger",
            "Per posting account: opening balance before the date range, each G/L entry in range with running balance, and ending balance.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "trial-balance-by-period",
            "Trial Balance by Period",
            "General Ledger",
            "Opening balance and monthly net change per G/L account across accounting periods (up to 12 periods).",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "chart-of-accounts",
            "Chart of Accounts",
            "General Ledger",
            "Full indented chart of accounts with account type, income/balance classification, totaling formulas, net change, and balance.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "gl-register",
            "G/L Register",
            "General Ledger",
            "Audit register of every posting batch with source code, entry range, debit/credit totals, and entry counts.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),

        // Receivables & Payables
        new(
            "aged-accounts-receivable",
            "Aged Accounts Receivable",
            "Receivables",
            "Open customer balances as of the aging date split into Not Due, 1-30, 31-60, 61-90, and Over 90 Days overdue.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "aged-accounts-payable",
            "Aged Accounts Payable",
            "Payables",
            "Open vendor balances as of the aging date split into Not Due, 1-30, 31-60, 61-90, and Over 90 Days overdue.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "customer-balance-to-date",
            "Customer - Balance to Date",
            "Receivables",
            "Remaining balance per customer as of the ending date reconciled against G/L receivables control accounts.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "vendor-balance-to-date",
            "Vendor - Balance to Date",
            "Payables",
            "Remaining balance per vendor as of the ending date reconciled against G/L payables control accounts.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "customer-statement",
            "Customer Statement",
            "Receivables",
            "Per customer and currency: opening balance, period transactions with running balance, closing balance, and overdue items.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "vendor-statement",
            "Vendor Statement",
            "Payables",
            "Per vendor and currency: opening balance, period transactions with running balance, closing balance, and overdue items.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "remittance-advice-entries",
            "Remittance Advice - Entries",
            "Payables",
            "Posted vendor payments and the vendor invoices/credit memos they closed, including discounts taken and amount paid.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),

        // Tax (VAT & WHT)
        new(
            "vat-statement",
            "VAT Statement",
            "Tax",
            "Tax return rows calculated from VAT/WHT entries, tags, account totalings, row formulas, and carry-forward boxes.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "vat-sales-book",
            "VAT Sales Book",
            "Tax",
            "Monthly sales tax register per sales invoice and credit memo with customer VAT registration no., taxable base, and output VAT.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "vat-purchase-book",
            "VAT Purchase Book",
            "Tax",
            "Monthly purchase tax register per purchase invoice and credit memo with vendor VAT registration no., creditable and non-deductible VAT.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "vat-listing",
            "VAT Listing",
            "Tax",
            "Detailed listing of VAT entries grouped by posting type, tax code, tags, and settlement status for a period.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "wht-report",
            "WHT Report",
            "Tax",
            "Withholding tax withheld in a period grouped by WHT direction, return form, revenue type, and party.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),

        // Inventory
        new(
            "inventory-valuation",
            "Inventory Valuation",
            "Inventory",
            "Per inventory item: opening quantity/value, period increases and decreases, ending quantity/value, and average unit cost.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "inventory-gl-reconciliation",
            "Inventory - G/L Reconciliation",
            "Inventory",
            "Reconciles subledger inventory value entries and expected cost against inventory G/L account balances and pending cost adjustments.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),

        // Banking
        new(
            "bank-acc-recon-test",
            "Bank Acc. Recon. - Test",
            "Banking",
            "Pre-posting test report for bank and payment reconciliations showing statement totals, G/L balance, differences, and posting warnings.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),

        // Batch / Period-End / Currency / Administration
        new(
            "exch-rate-adjustment",
            "Exch. Rate Adjustment",
            "Currency & Batch",
            "Revaluation preview of open foreign-currency customer/vendor entries and bank balances at the ending date's adjustment rate.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "close-income-statement",
            "Close Income Statement",
            "Period End & Batch",
            "Year-end preview of income statement accounts to be closed into retained earnings on the fiscal year closing date.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "create-fiscal-year",
            "Create Fiscal Year",
            "Period End & Batch",
            "Accounting period calendar summary for the fiscal year showing monthly date ranges, posting activity, and VAT period status.",
            SupportsDateRange: true,
            SupportsAsOf: false,
            SupportsExport: true),
        new(
            "adjust-cost-item-entries",
            "Adjust Cost - Item Entries",
            "Inventory & Batch",
            "Preview of pending moving-average/specific inventory cost adjustments waiting to be posted to value entries and G/L.",
            SupportsDateRange: false,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "post-inventory-cost-to-gl",
            "Post Inventory Cost to G/L",
            "Inventory & Batch",
            "Summary of inventory value entries (actual and expected cost) and their posting reconciliation to G/L accounts.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "adjust-add-reporting-currency",
            "Adjust Add. Reporting Currency",
            "Currency & Batch",
            "Status and conversion preview for additional reporting currency (e.g., KHR) across G/L, VAT, and WHT entries.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true),
        new(
            "change-log-delete",
            "Change Log - Delete",
            "Administration & Batch",
            "Retention and purge preview of master-data and field-level change log entries grouped by entity/table.",
            SupportsDateRange: true,
            SupportsAsOf: true,
            SupportsExport: true)
    ];

    public static StandardReportDef? Find(string code) =>
        Catalog.FirstOrDefault(r => r.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
}
