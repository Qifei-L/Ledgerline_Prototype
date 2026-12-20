import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import { OpenRegular } from "@fluentui/react-icons";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

interface SetupEntry {
  name: string;
  area: string;
  description: string;
  to: string;
  keywords: string;
}

export const SETUP_AREAS = ["General", "Finance", "Sales", "Purchasing", "Fixed Assets", "Inventory", "System"];

export const SETUP_ENTRIES: SetupEntry[] = [
  {
    area: "General",
    name: "Company Information",
    to: "settings/company",
    description: "Name, address, registration numbers, bank details and picture.",
    keywords: "Company",
  },
  {
    area: "General",
    name: "Countries/Regions",
    to: "settings/countries-regions",
    description: "Address layout, statutory language and formats per country or region.",
    keywords: "Country, Region, Address, Language",
  },
  {
    area: "General",
    name: "Currencies",
    to: "settings/currencies",
    description: "Foreign currencies and their exchange rates.",
    keywords: "Finance, Currency, Money",
  },
  {
    area: "General",
    name: "Modules",
    to: "settings/modules",
    description: "Switch the book's modules on or off.",
    keywords: "Features, Modules",
  },
  {
    area: "General",
    name: "No. Series",
    to: "settings/no-series",
    description: "Number series for every document and posted document, with starting, ending and last numbers used.",
    keywords: "No. Series, Number Series, Numbering",
  },
  {
    area: "General",
    name: "Reason Codes",
    to: "settings/reason-codes",
    description: "Why an entry was posted.",
    keywords: "Reason, Audit",
  },
  {
    area: "Finance",
    name: "Allocation Accounts",
    to: "gl/allocation-accounts",
    description: "Fixed and variable percentage splits for expense or revenue allocation.",
    keywords: "Allocation, Distribution, Split",
  },
  {
    area: "Finance",
    name: "Bank Account Posting Groups",
    to: "bank/posting-groups",
    description:
      "Set up posting groups, so that payments in and out of each bank account are posted to the specified general ledger account.",
    keywords: "Bank Account, Posting",
  },
  {
    area: "Finance",
    name: "Default Dimensions",
    to: "settings/default-dimensions",
    description: "Mandatory and default dimension rules per account.",
    keywords: "Dimensions, Analysis",
  },
  {
    area: "Finance",
    name: "Deferral Templates",
    to: "gl/deferral-templates",
    description: "Amortization schedules that spread revenue or expense across periods.",
    keywords: "Deferral, Prepaid, Accrual",
  },
  {
    area: "Finance",
    name: "Dimension Combinations",
    to: "settings/dimension-combinations",
    description: "Blocked dimension value combinations.",
    keywords: "Dimensions, Analysis",
  },
  {
    area: "Finance",
    name: "Dimensions",
    to: "settings/dimensions",
    description: "Dimensions and their values for analysis.",
    keywords: "Finance, Dimensions, Analysis",
  },
  {
    area: "Finance",
    name: "Exchange Rate Services",
    to: "settings/rate-services",
    description: "Automatic central-bank exchange rate synchronization.",
    keywords: "Currency, Exchange Rate, Bank",
  },
  {
    area: "Finance",
    name: "G/L Budgets",
    to: "gl/budgets",
    description: "Budget amounts per G/L account, period and dimension.",
    keywords: "Budget, Ledger, Finance",
  },
  {
    area: "Finance",
    name: "Gen. Business Posting Groups",
    to: "settings/gen-business-groups",
    description: "Groups of customers and vendors for posting.",
    keywords: "Posting Groups, Finance",
  },
  {
    area: "Finance",
    name: "Gen. Product Posting Groups",
    to: "settings/gen-product-groups",
    description: "Groups of items and services for posting.",
    keywords: "Posting Groups, Finance",
  },
  {
    area: "Finance",
    name: "General Ledger Setup",
    to: "settings/gl-setup",
    description: "Lock date, retained earnings account and year-end closing.",
    keywords: "Ledger, Finance",
  },
  {
    area: "Finance",
    name: "General Posting Setup",
    to: "settings/general-posting-setup",
    description: "Sales, purchase and cost accounts per posting group pair.",
    keywords: "Posting Setup, Accounts, Finance",
  },
  {
    area: "Finance",
    name: "Parallel Currencies",
    to: "settings/parallel-currencies",
    description: "Currencies every entry is also kept in.",
    keywords: "Currency, Reporting Currency",
  },
  {
    area: "Finance",
    name: "Standard General Journals",
    to: "settings/voucher-templates",
    description: "Saved voucher lines to start a voucher from.",
    keywords: "Journal, Voucher, Template",
  },
  {
    area: "Finance",
    name: "Payment Terms",
    to: "settings/payment-terms",
    description: "Due date and payment discount rules for customers and vendors.",
    keywords: "Payment, Terms, Due Date, Discount, Sales, Purchases",
  },
  {
    area: "Finance",
    name: "Statistical Accounts",
    to: "gl/statistical-accounts",
    description: "Non-financial quantities such as headcount or floor space.",
    keywords: "Statistics, Allocation, Analysis",
  },
  {
    area: "Finance",
    name: "VAT Setup",
    to: "tax/setup",
    description: "Unrealized VAT, VAT difference, rounding and other VAT settings.",
    keywords: "VAT, Tax, Finance",
  },
  {
    area: "Finance",
    name: "VAT Posting Setup",
    to: "tax/vat-posting-setup",
    description: "Which taxes apply to each VAT business and product posting group.",
    keywords: "VAT, Tax, Finance, Posting Groups",
  },
  {
    area: "Finance",
    name: "Tax Types",
    to: "tax/types",
    description: "VAT, withholding and other taxes: rate, calculation and the accounts they post to.",
    keywords: "VAT, Withholding Tax, WHT, Tax",
  },
  {
    area: "Sales",
    name: "Cust. Invoice Discounts",
    to: "settings/sales-invoice-discounts",
    description: "Invoice discounts and service charges by invoice amount.",
    keywords: "Sales, Discount",
  },
  {
    area: "Sales",
    name: "Customer Posting Groups",
    to: "settings/customer-posting-groups",
    description: "Receivables and other accounts per group of customers.",
    keywords: "Customer, Receivables, Posting Groups",
  },
  {
    area: "Sales",
    name: "Sales & Receivables Setup",
    to: "settings/sales-setup",
    description: "Credit warnings, posting dates and invoice discounts for sales.",
    keywords: "Sales, Receivables, Customer",
  },
  {
    area: "Sales",
    name: "Return Reasons",
    to: "settings/return-reasons",
    description: "Why goods are returned, with a default location and whether returns are valued at zero.",
    keywords: "Return, Reason, Credit Memo",
  },
  {
    area: "Sales",
    name: "Shipping Agents",
    to: "settings/shipping-agents",
    description: "Carriers that deliver your goods, with their tracking address, your account number and their services.",
    keywords: "Shipping, Carrier, Agent, Delivery",
  },
  {
    area: "Sales",
    name: "Shipment Methods",
    to: "settings/shipment-methods",
    description: "Delivery terms such as ex works or free on board.",
    keywords: "Shipment, Incoterms, Delivery Terms",
  },
  {
    area: "Sales",
    name: "Sales Price Lists",
    to: "settings/sales-price-lists",
    description: "Price lists with item prices and line discounts for all customers, one customer or a group.",
    keywords: "Sales, Price, Discount, Price List",
  },
  {
    area: "Sales",
    name: "Salespeople/Purchasers",
    to: "settings/salespeople",
    description: "Salespeople and purchasers to assign on customers, vendors and documents.",
    keywords: "Salesperson, Purchaser, Commission",
  },
  {
    area: "Purchasing",
    name: "Purchase Price Lists",
    to: "settings/purchase-price-lists",
    description: "Price lists with direct unit costs and line discounts for all vendors or one vendor.",
    keywords: "Purchase, Price, Cost, Discount, Price List",
  },
  {
    area: "Purchasing",
    name: "Purchases & Payables Setup",
    to: "settings/purchases-setup",
    description: "Vendor invoice numbers, posting dates and invoice discounts.",
    keywords: "Purchase, Payables, Vendor",
  },
  {
    area: "Purchasing",
    name: "Vend. Invoice Discounts",
    to: "settings/purchases-invoice-discounts",
    description: "Invoice discounts vendors give by invoice amount.",
    keywords: "Purchase, Discount",
  },
  {
    area: "Purchasing",
    name: "Vendor Posting Groups",
    to: "settings/vendor-posting-groups",
    description: "Payables and other accounts per group of vendors.",
    keywords: "Vendor, Payables, Posting Groups",
  },
  {
    area: "Fixed Assets",
    name: "Depreciation Books",
    to: "assets/depr-books",
    description: "Depreciation books and G/L integration settings for fixed assets.",
    keywords: "Fixed Assets, Depreciation",
  },
  {
    area: "Fixed Assets",
    name: "FA Classes",
    to: "assets/classes",
    description: "Asset classifications with default posting groups and depreciation rules.",
    keywords: "Fixed Assets, Class",
  },
  {
    area: "Fixed Assets",
    name: "FA Posting Groups",
    to: "assets/posting-groups",
    description: "G/L accounts for acquisition, depreciation, and disposal of fixed assets.",
    keywords: "Fixed Assets, Posting Groups",
  },
  {
    area: "Fixed Assets",
    name: "Fixed Asset Setup",
    to: "assets/setup",
    description: "Default depreciation book, posting to main assets and insurance posting.",
    keywords: "Fixed Assets",
  },
  {
    area: "Inventory",
    name: "Inventory Posting Groups",
    to: "settings/inventory-posting-groups",
    description: "Groups of items that post to the same inventory accounts.",
    keywords: "Inventory, Posting Groups",
  },
  {
    area: "Inventory",
    name: "Inventory Posting Setup",
    to: "settings/inventory-posting-setup",
    description: "Inventory accounts per location and posting group.",
    keywords: "Inventory, Posting Setup, Accounts",
  },
  {
    area: "Inventory",
    name: "Inventory Setup",
    to: "settings/inventory-setup",
    description: "Cost posting, average cost and the default costing method.",
    keywords: "Inventory, Number Series, Product",
  },
  {
    area: "Inventory",
    name: "Item Charges",
    to: "settings/item-charges",
    description: "Freight, insurance and other costs added to items.",
    keywords: "Inventory, Freight, Landed Cost",
  },
  {
    area: "Inventory",
    name: "Item Templates",
    to: "settings/item-templates",
    description: "Defaults a new item is made from.",
    keywords: "Inventory, Item, Template",
  },
  {
    area: "Inventory",
    name: "Locations",
    to: "inventory/locations",
    description: "Warehouses and other places where items are kept.",
    keywords: "Inventory, Location, Warehouse",
  },
  {
    area: "System",
    name: "Approval User Setup",
    to: "settings/approval-users",
    description: "Approvers and their approval limits.",
    keywords: "Approval, Workflow, User",
  },
  {
    area: "System",
    name: "Change Log Setup",
    to: "settings/change-log-setup",
    description: "Which changes to master data and setup are logged.",
    keywords: "Change Log, Audit, Field Monitoring",
  },
  {
    area: "System",
    name: "Email Accounts & SMTP",
    to: "settings/email",
    description: "SMTP server settings, test mail, and sent email history.",
    keywords: "Email, SMTP, Mail",
  },
  {
    area: "System",
    name: "Job Queue Entries",
    to: "settings/jobs",
    description: "The book's automatic tasks and when they run.",
    keywords: "Job Queue, Scheduled Tasks, Background",
  },
  {
    area: "System",
    name: "Report Inbox",
    to: "reports/inbox",
    description: "Report files generated in the background.",
    keywords: "Report, Inbox, Download",
  },
  {
    area: "System",
    name: "Report Layouts",
    to: "settings/templates",
    description: "Print and Excel layouts of documents and reports.",
    keywords: "Report, Layout, Print, Excel",
  },
  {
    area: "System",
    name: "Retention Policies",
    to: "settings/retention-policies",
    description: "How long change log, job queue log, sent email and notification entries are kept.",
    keywords: "Retention, Delete, Cleanup, Log",
  },
  {
    area: "System",
    name: "Workflow User Groups",
    to: "settings/workflow-user-groups",
    description: "Groups of approvers in sequence.",
    keywords: "Approval, Workflow, User Group",
  },
  {
    area: "System",
    name: "Workflows",
    to: "settings/workflows",
    description: "Approval workflows per document type.",
    keywords: "Approval, Workflow",
  },
];

export function ManualSetupPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const q = query.trim().toLowerCase();
  const rows = SETUP_ENTRIES.filter(
    (e) => q === "" || `${e.name} ${e.area} ${e.description} ${e.keywords}`.toLowerCase().includes(q),
  ).sort((a, b) => SETUP_AREAS.indexOf(a.area) - SETUP_AREAS.indexOf(b.area) || a.name.localeCompare(b.name));
  const current = rows.find((e) => e.to === selected) ?? rows[0] ?? null;
  const open = (e: SetupEntry) => navigate(`/b/${encodeURIComponent(book)}/${e.to}`);
  const columns: Column<SetupEntry>[] = [
    {
      id: "name",
      header: "Name",
      width: 240,
      render: (e) => (
        <Link className={s.link} onClick={() => open(e)}>
          {e.name}
        </Link>
      ),
    },
    { id: "area", header: "Area", width: 140, render: (e) => e.area },
    { id: "desc", header: "Description", width: 460, render: (e) => e.description },
  ];
  return (
    <ListPage
      caption="Manual Setup"
      title="Manual Setup"
      search={{ value: query, onChange: setQuery }}
      groups={[
        {
          label: "Process",
          actions: [{ label: "Open", icon: <OpenRegular />, disabled: !current, onClick: () => current && open(current) }],
        },
      ]}
      loading={false}
      error={null}
    >
      <DataTable
        label="Manual Setup"
        rows={rows}
        columns={columns}
        rowKey={(e) => e.to}
        selectedKey={current?.to ?? null}
        onSelect={(e) => setSelected(e.to)}
        onOpen={open}
      />
    </ListPage>
  );
}
