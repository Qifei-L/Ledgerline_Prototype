import { Fragment, lazy, Suspense, useEffect, useState, type ReactElement } from "react";

import { Spinner } from "@fluentui/react-components";
import { Navigate, Route, Routes, createRoutesFromChildren, matchRoutes, useLocation, useParams } from "react-router-dom";
import { authApi } from "./api/auth";
import { NotifyProvider } from "./lib/notify";
import { SessionProvider, useSession } from "./session";
import { CardOverlay, CoveredByCard, OverlayNavigation, useOverlayBackground } from "./shell/cardOverlay";
import { AppShell } from "./shell/AppShell";
import { AiPage } from "./pages/home/AiPage";
import { ErrorBoundary } from "./templates/parts/UiStates";
import { SignInPage } from "./pages/SignIn";
import { ChangePasswordPage } from "./pages/ChangePassword";
import { ConnectPage } from "./pages/Connect";
import { BooksPage } from "./pages/Books";
import { ControlHomePage } from "./pages/admin/ControlHome";
import { AccountPage } from "./pages/admin/Account";
import { OrganizationSettingsPage } from "./pages/admin/OrganizationSettings";
import { ChartOfAccountsPage } from "./pages/gl/ChartOfAccounts";
import { BookHomePage } from "./pages/home/BookHome";
import { GlEntriesPage } from "./pages/gl/GlEntries";
import { AccountCardPage } from "./pages/gl/AccountCard";
import { VoucherEditPage } from "./pages/gl/VoucherEdit";
import { VoucherViewPage } from "./pages/gl/VoucherView";
import { PostedVouchersPage } from "./pages/gl/PostedVouchers";
import { VoucherDraftsPage } from "./pages/gl/VoucherDrafts";
import { FindEntriesPage } from "./pages/gl/FindEntriesPage";
import { RateAdjustmentPage } from "./pages/gl/RateAdjustment";
import { PeriodCloseHubPage } from "./pages/gl/PeriodCloseHub";
import { AllocationAccountsPage } from "./pages/gl/AllocationAccounts";
import { AllocationAccountCardPage } from "./pages/gl/AllocationAccountCard";
import { DeferralSchedulesPage, DeferralTemplatesPage } from "./pages/gl/Deferrals";
import { RecurringVouchersPage } from "./pages/gl/RecurringVouchers";
import { BudgetPage, GlBalanceBudgetPage, GlBudgetsPage } from "./pages/gl/Budgets";
import {
  StatisticalAccountCardPage,
  StatisticalAccountsPage,
  StatisticalJournalPage,
  StatisticalLedgerEntriesPage,
} from "./pages/gl/StatisticalAccounts";
import { StatementReportPage } from "./pages/reports/StatementReport";
import { TrialBalanceReportPage } from "./pages/reports/TrialBalanceReport";
import { DetailTrialBalanceReportPage } from "./pages/reports/DetailTrialBalanceReport";
import { TaxRegisterReportPage } from "./pages/reports/TaxRegisterReport";
import { CogsSplitReportPage } from "./pages/reports/CogsSplitReport";
import {
  ArApAgingReportPage,
  BalanceByDimensionReportPage,
  BankSummaryReportPage,
  PartyRollForwardReportPage,
  PartyStatementReportPage,
  TradeStatisticsReportPage,
  TrialBalanceByPeriodReportPage,
} from "./pages/reports/ManagementReports";
import { TaxFilingsPage, VatEntriesPage, WhtEntriesPage } from "./pages/tax/TaxPages";
import { TaxTypeCardPage, TaxTypesPage } from "./pages/tax/TaxTypes";
import { VatBusGroupsPage, VatProdGroupsPage } from "./pages/tax/VatGroups";
import { VatPostingSetupCardPage, VatPostingSetupPage } from "./pages/tax/VatPostingSetup";
import { VatSetupCardPage } from "./pages/tax/VatSetupCard";
import { FileCenterPage } from "./pages/files/FileCenter";
import { EmailSettingsPage, ReportInboxPage } from "./pages/settings/EmailAndInbox";
import { TradeDraftsPage } from "./pages/trade/TradeDrafts";
import { TradeDocumentPage } from "./pages/trade/TradeDocument";
import { PostedTradeDocsPage } from "./pages/trade/PostedTradeDocs";
import { PostedTradeDocumentPage } from "./pages/trade/PostedTradeDocument";
import { DOC_TYPES, postedPath } from "./lib/trade";
import { CustVendLedgerEntriesPage } from "./pages/ledgers/CustVendLedgerEntries";
import { ItemLedgerEntriesPage } from "./pages/ledgers/ItemLedgerEntries";
import { ValueEntriesPage } from "./pages/ledgers/ValueEntries";
import { BankLedgerEntriesPage } from "./pages/ledgers/BankLedgerEntries";
import { FaLedgerEntriesPage } from "./pages/ledgers/FaLedgerEntries";
import { BookValueReportPage } from "./pages/assets/BookValueReport";
import { FixedAssetCardPage } from "./pages/assets/FixedAssetCard";
import { FixedAssetsPage } from "./pages/assets/FixedAssets";
import { DepreciationBooksPage, FaClassesPage, FaPostingGroupsPage, FaSetupPage } from "./pages/assets/FaSetup";
import { AccountCategoriesPage } from "./pages/settings/AccountCategories";
import { CompanyInfoPage } from "./pages/settings/CompanyInfo";
import {
  CurrenciesPage,
  DefaultDimensionsPage,
  DimensionCombinationsPage,
  DimensionsPage,
  DimensionValuesPage,
  ExchangeRatesPage,
  GenPostingGroupsPage,
  GeneralPostingSetupPage,
  ParallelCurrenciesPage,
  RateServicesPage,
} from "./pages/settings/GlSetup";
import { ReasonCodesPage, ReturnReasonsPage } from "./pages/foundation/AuditCodes";
import { ShipmentMethodsPage, ShippingAgentServicesPage, ShippingAgentsPage } from "./pages/foundation/Shipping";
import { NoSeriesLinesPage, NoSeriesPage } from "./pages/settings/NoSeries";
import { GlSetupCardPage } from "./pages/settings/GlSetupCard";
import { ManualSetupPage } from "./pages/settings/ManualSetup";
import { ModulesPage } from "./pages/settings/Modules";
import { AltPostingGroupsPage, PartiesPage, PartyCardPage, PartyPostingGroupsPage } from "./pages/settings/Parties";
import { SalespeoplePage } from "./pages/settings/Salespeople";
import { CountriesRegionsPage } from "./pages/settings/CountriesRegions";
import { ApprovalUsersPage, WorkflowUserGroupsPage, WorkflowsPage } from "./pages/settings/ApprovalSetup";
import { BankPostingGroupsPage } from "./pages/bank/BankPostingGroups";
import { TemplatesPage } from "./pages/settings/Templates";
import {
  ChangeLogEntriesPage,
  ChangeLogSetupPage,
  JobLogPage,
  JobQueuePage,
  RetentionPoliciesPage,
} from "./pages/settings/SystemSetup";
import { AuditLogPage } from "./pages/admin/AuditLog";
import { BookBackupsPage } from "./pages/admin/BookBackups";
import { MemberCardPage } from "./pages/admin/MemberCard";
import { MembersPage } from "./pages/admin/Members";
import { InvoiceDiscountsPage, TradeSetupPage } from "./pages/settings/TradeSetup";
import { PriceLinesPage, PriceListCardPage, PriceListsPage } from "./pages/settings/PriceLists";
import { PaymentTermsPage } from "./pages/foundation/PaymentTerms";
import {
  ChargeTypesPage,
  InventoryPostingGroupsPage,
  InventoryPostingSetupPage,
  InventorySetupPage,
  ItemTemplatesPage,
} from "./pages/settings/InventorySetup";
import { VoucherTemplateCardPage, VoucherTemplatesPage } from "./pages/settings/VoucherTemplates";
import { BankAccountsPage } from "./pages/bank/BankAccounts";
import { BankAccountCardPage } from "./pages/bank/BankAccountCard";
import { BankTransactionsPage } from "./pages/bank/BankTransactions";
import { BankReconciliationsPage } from "./pages/bank/BankReconciliations";
import { PaymentVouchersPage } from "./pages/ledgers/PaymentVouchers";
import { PaymentVoucherPage } from "./pages/ledgers/PaymentVoucherPage";
import { ApplicationVouchersPage } from "./pages/ledgers/ApplicationVouchers";
import { ApplicationVoucherPage } from "./pages/ledgers/ApplicationVoucherPage";
import { SuggestPaymentsPage } from "./pages/purchases/SuggestPayments";
import { BankReconciliationPage } from "./pages/bank/BankReconciliation";
import { BankStatementsPage } from "./pages/bank/BankStatements";
import { BankStatementViewPage } from "./pages/bank/BankStatementView";
import { TextRulesPage } from "./pages/bank/TextRules";
import { ItemsPage } from "./pages/inventory/Items";
import { ItemCardPage } from "./pages/inventory/ItemCard";
import { LocationsPage } from "./pages/inventory/Locations";
import { LocationCardPage } from "./pages/inventory/LocationCard";
import { CategoriesPage } from "./pages/inventory/Categories";
import { CategoryCardPage } from "./pages/inventory/CategoryCard";
import { ItemAttributesPage, ItemAttributeValuesPage } from "./pages/inventory/ItemAttributes";
import { TransferRoutesPage } from "./pages/inventory/TransferRoutes";
import { BinsPage } from "./pages/inventory/Bins";
import { InventoryDocsPage } from "./pages/inventory/InventoryDocs";
import { InventoryDocumentPage } from "./pages/inventory/InventoryDocument";
import { CountSheetsPage } from "./pages/inventory/CountSheets";
import { CountSheetPage } from "./pages/inventory/CountSheet";
import { RevaluationsPage } from "./pages/inventory/Revaluations";
import { RevaluationPage } from "./pages/inventory/Revaluation";
import { TransferOrdersPage } from "./pages/inventory/TransferOrders";
import { TransferOrderPage } from "./pages/inventory/TransferOrderPage";
import { PostedTransferPage, PostedTransfersPage } from "./pages/inventory/PostedTransfers";
import { InventoryPeriodsPage } from "./pages/inventory/InventoryPeriods";
import { LandedCostsPage } from "./pages/inventory/LandedCosts";
import {
  InventoryAgingReportPage,
  InventoryGlReconciliationReportPage,
  InventoryValuationReportPage,
  ValuationByCategoryReportPage,
} from "./pages/inventory/ValuationReports";
import {
  AvailabilityReportPage,
  MovementReportPage,
  SalesMarginReportPage,
  StockByLocationReportPage,
  StockCardReportPage,
  TurnoverReportPage,
} from "./pages/inventory/MovementReports";

const V2Shell = lazy(() => import("./v2/V2Shell"));
const ArInvoicesPage = lazy(() => import("./v2/sales/ArInvoices"));
const BcSalesInvoicePage = lazy(() => import("./v2/bc/BcSalesInvoice"));
const SalesInvoiceFramePage = lazy(() => import("./v2/bc/SalesInvoiceFrame"));
const SalesInvoiceListPage = lazy(() => import("./v2/bc/SalesInvoiceList"));
const TrialBalanceMockPage = lazy(() => import("./v2/bc/TrialBalanceReport"));
const V2BalanceSheetPage = lazy(() => import("./v2/reports/BalanceSheet"));
const V3Shell = lazy(() => import("./v3/V3Shell"));
const V3SalesInvoicePage = lazy(() => import("./v3/sales/SalesInvoice"));
const V4Shell = lazy(() => import("./v4/V4Shell"));
const V4EntriesListPage = lazy(() => import("./v4/pages/EntriesListPage"));
const V4AccountsListPage = lazy(() => import("./v4/pages/AccountsListPage"));
const V4ReportsPage = lazy(() => import("./v4/pages/ReportsPage"));
const V4VoucherEntryPage = lazy(() => import("./v4/pages/VoucherEntryPage"));
const V4VoucherInspectionPage = lazy(() => import("./v4/pages/VoucherInspectionPage"));

function BookUsersRedirect() {
  const { book = "" } = useParams();
  return <Navigate to={`/members?book=${encodeURIComponent(book)}`} replace />;
}

function StatementRoute() {
  const { kind } = useParams();
  return <StatementReportPage key={kind} />;
}

function KeyedByPath(props: { render: () => ReactElement }) {
  const { pathname, state } = useLocation();
  const fresh = (state as { fresh?: string } | null)?.fresh ?? "";
  return <Fragment key={`${pathname}#${fresh}`}>{props.render()}</Fragment>;
}

function TradeDocumentRoute(props: { type: (typeof DOC_TYPES)[number] }) {
  const { no } = useParams();
  return <TradeDocumentPage key={`${props.type.path}/${no}`} type={props.type} />;
}

function UnauthenticatedRoutes() {
  const { pathname } = useLocation();
  const [initialized, setInitialized] = useState<boolean | null>(null);

  useEffect(() => {
    let alive = true;
    authApi
      .status()
      .then((res) => {
        if (alive) setInitialized(res.initialized);
      })
      .catch(() => {
        if (alive) setInitialized(true);
      });
    return () => {
      alive = false;
    };
  }, []);

  if (initialized === null) return <Spinner style={{ marginTop: 120 }} />;
  if (initialized === false && pathname !== "/setup") return <Navigate to="/setup" replace />;
  if (initialized === true && pathname === "/setup") return <Navigate to="/" replace />;

  return (
    <Routes>
      <Route path="/setup" element={<SignInPage mode="setup" />} />
      <Route path="*" element={<SignInPage />} />
    </Routes>
  );
}

const CARD = { card: true };

function shellPages() {
  return (
    <>
      <Route path="/" element={<ControlHomePage />} />
      <Route path="/account" element={<AccountPage />} />
      <Route path="/organization" element={<OrganizationSettingsPage />} />
      <Route path="/audit" element={<AuditLogPage />} />
      <Route path="/books" element={<BooksPage />} />
      <Route path="/members" element={<MembersPage />} />
      <Route path="/members/:id" handle={CARD} element={<MemberCardPage />} />
      <Route path="/books/:book/users" element={<BookUsersRedirect />} />
      <Route path="/books/:book/backups" element={<BookBackupsPage />} />
      <Route path="/books/:book/audit" element={<AuditLogPage />} />
      <Route path="/users" element={<Navigate to="/members" replace />} />
      <Route path="/b/:book" element={<BookHomePage />} />
      <Route path="/b/:book/gl/accounts" element={<ChartOfAccountsPage />} />
      <Route path="/b/:book/gl/accounts/new" handle={CARD} element={<AccountCardPage key="new" />} />
      <Route path="/b/:book/gl/accounts/:id" handle={CARD} element={<AccountCardPage />} />
      <Route path="/b/:book/gl/entries" element={<GlEntriesPage />} />
      <Route path="/b/:book/gl/vouchers" element={<PostedVouchersPage />} />
      <Route path="/b/:book/gl/vouchers/drafts" element={<VoucherDraftsPage />} />
      <Route path="/b/:book/gl/vouchers/drafts/:id" handle={CARD} element={<VoucherEditPage />} />
      <Route path="/b/:book/gl/vouchers/:tx" handle={CARD} element={<VoucherViewPage />} />
      <Route path="/b/:book/gl/find-entries" element={<FindEntriesPage />} />
      <Route path="/b/:book/gl/rate-adjustments" element={<RateAdjustmentPage />} />
      <Route path="/b/:book/gl/period-close" element={<PeriodCloseHubPage />} />
      <Route path="/b/:book/gl/allocation-accounts" element={<AllocationAccountsPage />} />
      <Route path="/b/:book/gl/allocation-accounts/new" handle={CARD} element={<AllocationAccountCardPage />} />
      <Route path="/b/:book/gl/allocation-accounts/:no" handle={CARD} element={<AllocationAccountCardPage />} />
      <Route path="/b/:book/gl/deferral-templates" element={<DeferralTemplatesPage />} />
      <Route path="/b/:book/gl/deferral-schedules" element={<DeferralSchedulesPage />} />
      <Route path="/b/:book/gl/recurring-vouchers" element={<RecurringVouchersPage />} />
      <Route path="/b/:book/gl/budgets" element={<GlBudgetsPage />} />
      <Route path="/b/:book/gl/budgets/:no" element={<BudgetPage />} />
      <Route path="/b/:book/gl/budgets/:no/balance" element={<GlBalanceBudgetPage />} />
      <Route path="/b/:book/gl/statistical-accounts" element={<StatisticalAccountsPage />} />
      <Route path="/b/:book/gl/statistical-accounts/new" handle={CARD} element={<StatisticalAccountCardPage key="new" />} />
      <Route path="/b/:book/gl/statistical-accounts/entries" element={<StatisticalLedgerEntriesPage />} />
      <Route path="/b/:book/gl/statistical-accounts/:no" handle={CARD} element={<StatisticalAccountCardPage />} />
      <Route path="/b/:book/gl/statistical-journal" element={<StatisticalJournalPage />} />
      <Route path="/b/:book/settings/no-series" element={<NoSeriesPage />} />
      <Route path="/b/:book/settings/no-series/:code" element={<NoSeriesLinesPage />} />
      <Route path="/b/:book/settings/rate-services" element={<RateServicesPage />} />
      <Route path="/b/:book/settings/default-dimensions" element={<DefaultDimensionsPage />} />
      <Route path="/b/:book/settings/dimension-combinations" element={<DimensionCombinationsPage />} />
      <Route path="/b/:book/inventory/transfers" element={<TransferOrdersPage />} />
      <Route path="/b/:book/inventory/transfer-shipments" element={<PostedTransfersPage kind="shipment" />} />
      <Route
        path="/b/:book/inventory/transfer-shipments/:no" handle={CARD}
        element={<KeyedByPath render={() => <PostedTransferPage kind="shipment" />} />}
      />
      <Route path="/b/:book/inventory/transfer-receipts" element={<PostedTransfersPage kind="receipt" />} />
      <Route
        path="/b/:book/inventory/transfer-receipts/:no" handle={CARD}
        element={<KeyedByPath render={() => <PostedTransferPage kind="receipt" />} />}
      />
      <Route
        path="/b/:book/inventory/transfers/:no" handle={CARD}
        element={<KeyedByPath render={() => <TransferOrderPage />} />}
      />
      <Route path="/b/:book/reports/trial-balance" element={<TrialBalanceReportPage />} />
      <Route path="/b/:book/reports/detail-trial-balance" element={<DetailTrialBalanceReportPage />} />
      <Route path="/b/:book/reports/trial-balance-by-period" element={<TrialBalanceByPeriodReportPage />} />
      <Route path="/b/:book/reports/balance-by-dimension" element={<BalanceByDimensionReportPage />} />
      <Route path="/b/:book/reports/sales-tax-register" element={<TaxRegisterReportPage key="sales" kind="sales" />} />
      <Route
        path="/b/:book/reports/purchase-tax-register"
        element={<TaxRegisterReportPage key="purchase" kind="purchase" />}
      />
      <Route path="/b/:book/reports/ar-aging" element={<ArApAgingReportPage key="ar" kind="customer" />} />
      <Route path="/b/:book/reports/ap-aging" element={<ArApAgingReportPage key="ap" kind="vendor" />} />
      <Route path="/b/:book/reports/customer-statement" element={<PartyStatementReportPage key="cs" kind="customer" />} />
      <Route path="/b/:book/reports/vendor-statement" element={<PartyStatementReportPage key="vs" kind="vendor" />} />
      <Route
        path="/b/:book/reports/customer-roll-forward"
        element={<PartyRollForwardReportPage key="crf" kind="customer" />}
      />
      <Route
        path="/b/:book/reports/vendor-roll-forward"
        element={<PartyRollForwardReportPage key="vrf" kind="vendor" />}
      />
      <Route path="/b/:book/reports/sales-statistics" element={<TradeStatisticsReportPage key="ss" side="sales" />} />
      <Route path="/b/:book/reports/sales-cogs-split" element={<CogsSplitReportPage />} />
      <Route
        path="/b/:book/reports/purchase-statistics"
        element={<TradeStatisticsReportPage key="ps" side="purchases" />}
      />
      <Route path="/b/:book/reports/bank-summary" element={<BankSummaryReportPage />} />
      <Route path="/b/:book/reports/inbox" element={<ReportInboxPage />} />
      <Route path="/b/:book/tax/filings" element={<TaxFilingsPage />} />
      <Route path="/b/:book/tax/vat-entries" element={<VatEntriesPage />} />
      <Route path="/b/:book/tax/wht-entries" element={<WhtEntriesPage />} />
      <Route path="/b/:book/tax/setup" element={<VatSetupCardPage />} />
      <Route path="/b/:book/tax/vat-bus-groups" element={<VatBusGroupsPage />} />
      <Route path="/b/:book/tax/vat-prod-groups" element={<VatProdGroupsPage />} />
      <Route path="/b/:book/tax/vat-posting-setup" element={<VatPostingSetupPage />} />
      <Route path="/b/:book/tax/vat-posting-setup/new" handle={CARD} element={<VatPostingSetupCardPage key="new" />} />
      <Route path="/b/:book/tax/vat-posting-setup/:bus/:prod" handle={CARD} element={<VatPostingSetupCardPage />} />
      <Route path="/b/:book/tax/types" element={<TaxTypesPage />} />
      <Route path="/b/:book/tax/types/new" handle={CARD} element={<TaxTypeCardPage key="new" />} />
      <Route path="/b/:book/tax/types/:code" handle={CARD} element={<TaxTypeCardPage />} />
      <Route path="/b/:book/files" element={<FileCenterPage />} />
      <Route path="/b/:book/settings/email" element={<EmailSettingsPage />} />
      <Route path="/b/:book/reports/statements/:kind" element={<StatementRoute />} />
      <Route
        path="/b/:book/sales/customer-entries"
        element={<CustVendLedgerEntriesPage key="customer" kind="customer" />}
      />
      <Route
        path="/b/:book/purchases/vendor-entries"
        element={<CustVendLedgerEntriesPage key="vendor" kind="vendor" />}
      />
      <Route path="/b/:book/inventory/item-entries" element={<ItemLedgerEntriesPage />} />
      <Route path="/b/:book/inventory/value-entries" element={<ValueEntriesPage />} />
      <Route path="/b/:book/bank/entries" element={<BankLedgerEntriesPage />} />
      <Route path="/b/:book/assets/entries" element={<FaLedgerEntriesPage />} />
      <Route path="/b/:book/assets/cards" element={<FixedAssetsPage />} />
      <Route
        path="/b/:book/assets/cards/:id" handle={CARD}
        element={<KeyedByPath render={() => <FixedAssetCardPage />} />}
      />
      <Route path="/b/:book/assets/reports/book-value" element={<BookValueReportPage />} />
      <Route path="/b/:book/assets/setup" element={<FaSetupPage />} />
      <Route path="/b/:book/assets/depr-books" element={<DepreciationBooksPage />} />
      <Route path="/b/:book/assets/posting-groups" element={<FaPostingGroupsPage />} />
      <Route path="/b/:book/assets/classes" element={<FaClassesPage />} />
      <Route path="/b/:book/customers" element={<PartiesPage key="c" kind="customer" />} />
      <Route
        path="/b/:book/customers/:id" handle={CARD}
        element={<KeyedByPath render={() => <PartyCardPage kind="customer" />} />}
      />
      <Route path="/b/:book/vendors" element={<PartiesPage key="v" kind="vendor" />} />
      <Route
        path="/b/:book/vendors/:id" handle={CARD}
        element={<KeyedByPath render={() => <PartyCardPage kind="vendor" />} />}
      />
      <Route
        path="/b/:book/settings/customer-posting-groups"
        element={<PartyPostingGroupsPage key="c" kind="customer" />}
      />
      <Route
        path="/b/:book/settings/vendor-posting-groups"
        element={<PartyPostingGroupsPage key="v" kind="vendor" />}
      />
      <Route
        path="/b/:book/settings/customer-posting-groups/:id/alternatives"
        element={<AltPostingGroupsPage key="ac" kind="customer" />}
      />
      <Route
        path="/b/:book/settings/vendor-posting-groups/:id/alternatives"
        element={<AltPostingGroupsPage key="av" kind="vendor" />}
      />
      <Route path="/b/:book/settings/salespeople" element={<SalespeoplePage />} />
      <Route path="/b/:book/settings/countries-regions" element={<CountriesRegionsPage />} />
      <Route path="/b/:book/settings/sales-setup" element={<TradeSetupPage key="sales" side="sales" />} />
      <Route path="/b/:book/settings/payment-terms" element={<PaymentTermsPage />} />
      <Route path="/b/:book/settings/sales-price-lists" element={<PriceListsPage key="sales" side="sales" />} />
      <Route path="/b/:book/settings/sales-price-lists/:code" element={<PriceListCardPage key="sales" side="sales" />} />
      <Route path="/b/:book/settings/sales-prices" element={<PriceLinesPage key="sales-p" side="sales" defines="price" />} />
      <Route
        path="/b/:book/settings/sales-line-discounts"
        element={<PriceLinesPage key="sales-d" side="sales" defines="discount" />}
      />
      <Route
        path="/b/:book/settings/sales-invoice-discounts"
        element={<InvoiceDiscountsPage key="sales" side="sales" />}
      />
      <Route path="/b/:book/settings/purchases-setup" element={<TradeSetupPage key="purchase" side="purchase" />} />
      <Route path="/b/:book/settings/purchase-price-lists" element={<PriceListsPage key="purchase" side="purchase" />} />
      <Route
        path="/b/:book/settings/purchase-price-lists/:code"
        element={<PriceListCardPage key="purchase" side="purchase" />}
      />
      <Route
        path="/b/:book/settings/purchases-prices"
        element={<PriceLinesPage key="purchase-p" side="purchase" defines="price" />}
      />
      <Route
        path="/b/:book/settings/purchases-line-discounts"
        element={<PriceLinesPage key="purchase-d" side="purchase" defines="discount" />}
      />
      <Route
        path="/b/:book/settings/purchases-invoice-discounts"
        element={<InvoiceDiscountsPage key="purchase" side="purchase" />}
      />
      <Route path="/b/:book/settings/inventory-setup" element={<InventorySetupPage />} />
      <Route path="/b/:book/settings/inventory-posting-groups" element={<InventoryPostingGroupsPage />} />
      <Route path="/b/:book/settings/inventory-posting-setup" element={<InventoryPostingSetupPage />} />
      <Route path="/b/:book/settings/item-templates" element={<ItemTemplatesPage />} />
      <Route path="/b/:book/settings/item-charges" element={<ChargeTypesPage />} />
      <Route path="/b/:book/settings/approval-users" element={<ApprovalUsersPage />} />
      <Route path="/b/:book/settings/workflows" element={<WorkflowsPage />} />
      <Route path="/b/:book/settings/workflow-user-groups" element={<WorkflowUserGroupsPage />} />
      <Route path="/b/:book/bank/posting-groups" element={<BankPostingGroupsPage />} />
      <Route path="/b/:book/settings/change-log-setup" element={<ChangeLogSetupPage />} />
      <Route path="/b/:book/settings/change-log" element={<ChangeLogEntriesPage />} />
      <Route path="/b/:book/settings/jobs" element={<JobQueuePage />} />
      <Route path="/b/:book/settings/job-log" element={<JobLogPage />} />
      <Route path="/b/:book/settings/retention-policies" element={<RetentionPoliciesPage />} />
      <Route path="/b/:book/settings/templates" element={<TemplatesPage />} />
      <Route path="/b/:book/settings" element={<ManualSetupPage />} />
      <Route path="/b/:book/settings/company" element={<CompanyInfoPage />} />
      <Route path="/b/:book/settings/modules" element={<ModulesPage />} />
      <Route path="/b/:book/settings/gl-setup" element={<GlSetupCardPage />} />
      <Route path="/b/:book/gl/account-categories" element={<AccountCategoriesPage />} />
      <Route path="/b/:book/settings/account-categories" element={<AccountCategoriesPage />} />
      <Route path="/b/:book/settings/currencies" element={<CurrenciesPage />} />
      <Route path="/b/:book/settings/exchange-rates" element={<ExchangeRatesPage />} />
      <Route path="/b/:book/settings/parallel-currencies" element={<ParallelCurrenciesPage />} />
      <Route path="/b/:book/settings/dimensions" element={<DimensionsPage />} />
      <Route path="/b/:book/settings/dimension-values" element={<DimensionValuesPage />} />
      <Route path="/b/:book/settings/reason-codes" element={<ReasonCodesPage />} />
      <Route path="/b/:book/settings/return-reasons" element={<ReturnReasonsPage />} />
      <Route path="/b/:book/settings/shipping-agents" element={<ShippingAgentsPage />} />
      <Route path="/b/:book/settings/shipping-agents/:agent/services" element={<ShippingAgentServicesPage />} />
      <Route path="/b/:book/settings/shipment-methods" element={<ShipmentMethodsPage />} />
      <Route
        path="/b/:book/settings/gen-business-groups"
        element={<GenPostingGroupsPage key="b" kind="business" />}
      />
      <Route path="/b/:book/settings/gen-product-groups" element={<GenPostingGroupsPage key="p" kind="product" />} />
      <Route path="/b/:book/settings/general-posting-setup" element={<GeneralPostingSetupPage />} />
      <Route path="/b/:book/settings/voucher-templates" element={<VoucherTemplatesPage />} />
      <Route
        path="/b/:book/settings/voucher-templates/:id" handle={CARD}
        element={<KeyedByPath render={() => <VoucherTemplateCardPage />} />}
      />
      <Route path="/b/:book/bank/transactions" element={<BankTransactionsPage />} />
      <Route path="/b/:book/bank/accounts" element={<BankAccountsPage />} />
      <Route path="/b/:book/sales/receipts" element={<PaymentVouchersPage key="receipt" direction="receipt" />} />
      <Route
        path="/b/:book/sales/receipts/:id" handle={CARD}
        element={<KeyedByPath render={() => <PaymentVoucherPage direction="receipt" />} />}
      />
      <Route path="/b/:book/purchases/payments" element={<PaymentVouchersPage key="payment" direction="payment" />} />
      <Route
        path="/b/:book/purchases/payments/:id" handle={CARD}
        element={<KeyedByPath render={() => <PaymentVoucherPage direction="payment" />} />}
      />
      <Route
        path="/b/:book/sales/application-vouchers"
        element={<ApplicationVouchersPage key="cust-app" kind="customer" />}
      />
      <Route
        path="/b/:book/sales/application-vouchers/:id" handle={CARD}
        element={<KeyedByPath render={() => <ApplicationVoucherPage kind="customer" />} />}
      />
      <Route
        path="/b/:book/purchases/application-vouchers"
        element={<ApplicationVouchersPage key="vend-app" kind="vendor" />}
      />
      <Route
        path="/b/:book/purchases/application-vouchers/:id" handle={CARD}
        element={<KeyedByPath render={() => <ApplicationVoucherPage kind="vendor" />} />}
      />
      <Route path="/b/:book/purchases/suggest-payments" element={<SuggestPaymentsPage />} />
      <Route
        path="/b/:book/bank/accounts/:id" handle={CARD}
        element={<KeyedByPath render={() => <BankAccountCardPage />} />}
      />
      <Route path="/b/:book/bank/reconciliations" element={<BankReconciliationsPage />} />
      <Route
        path="/b/:book/bank/reconciliations/:no" handle={CARD}
        element={<KeyedByPath render={() => <BankReconciliationPage />} />}
      />
      <Route path="/b/:book/bank/statements" element={<BankStatementsPage />} />
      <Route path="/b/:book/bank/statements/:no" handle={CARD} element={<BankStatementViewPage />} />
      <Route path="/b/:book/bank/text-rules" element={<TextRulesPage />} />
      <Route path="/b/:book/inventory/items" element={<ItemsPage />} />
      <Route
        path="/b/:book/inventory/items/:id" handle={CARD}
        element={<KeyedByPath render={() => <ItemCardPage />} />}
      />
      <Route path="/b/:book/inventory/locations" element={<LocationsPage />} />
      <Route
        path="/b/:book/inventory/locations/:id" handle={CARD}
        element={<KeyedByPath render={() => <LocationCardPage />} />}
      />
      <Route path="/b/:book/inventory/categories" element={<CategoriesPage />} />
      <Route
        path="/b/:book/inventory/categories/:code" handle={CARD}
        element={<KeyedByPath render={() => <CategoryCardPage />} />}
      />
      <Route path="/b/:book/inventory/attributes" element={<ItemAttributesPage />} />
      <Route
        path="/b/:book/inventory/attributes/:id/values"
        element={<KeyedByPath render={() => <ItemAttributeValuesPage />} />}
      />
      <Route path="/b/:book/inventory/transfer-routes" element={<TransferRoutesPage />} />
      <Route path="/b/:book/inventory/bins" element={<BinsPage />} />
      <Route path="/b/:book/inventory/periods" element={<InventoryPeriodsPage />} />
      <Route path="/b/:book/inventory/reports/valuation" element={<InventoryValuationReportPage />} />
      <Route path="/b/:book/inventory/reports/valuation-by-category" element={<ValuationByCategoryReportPage />} />
      <Route path="/b/:book/inventory/reports/aging" element={<InventoryAgingReportPage />} />
      <Route path="/b/:book/inventory/reports/gl-reconciliation" element={<InventoryGlReconciliationReportPage />} />
      <Route path="/b/:book/inventory/reports/stock-card" element={<StockCardReportPage />} />
      <Route path="/b/:book/inventory/reports/movement" element={<MovementReportPage />} />
      <Route path="/b/:book/inventory/reports/turnover" element={<TurnoverReportPage />} />
      <Route path="/b/:book/inventory/reports/sales-margin" element={<SalesMarginReportPage />} />
      <Route path="/b/:book/inventory/reports/stock-by-location" element={<StockByLocationReportPage />} />
      <Route path="/b/:book/inventory/reports/availability" element={<AvailabilityReportPage />} />
      <Route path="/b/:book/inventory/item-charges" element={<LandedCostsPage />} />
      <Route path="/b/:book/inventory/counts" element={<CountSheetsPage key="open" posted={false} />} />
      <Route path="/b/:book/inventory/counts/posted" element={<CountSheetsPage key="posted" posted />} />
      <Route
        path="/b/:book/inventory/counts/:no" handle={CARD}
        element={<KeyedByPath render={() => <CountSheetPage />} />}
      />
      <Route
        path="/b/:book/inventory/counts/posted/:no" handle={CARD}
        element={<KeyedByPath render={() => <CountSheetPage />} />}
      />
      <Route path="/b/:book/inventory/revaluations" element={<RevaluationsPage key="open" posted={false} />} />
      <Route path="/b/:book/inventory/revaluations/posted" element={<RevaluationsPage key="posted" posted />} />
      <Route
        path="/b/:book/inventory/revaluations/:no" handle={CARD}
        element={<KeyedByPath render={() => <RevaluationPage />} />}
      />
      <Route
        path="/b/:book/inventory/revaluations/posted/:no" handle={CARD}
        element={<KeyedByPath render={() => <RevaluationPage />} />}
      />
      <Route
        path="/b/:book/inventory/receipts"
        element={<InventoryDocsPage key="receipt" kind="receipt" posted={false} />}
      />
      <Route
        path="/b/:book/inventory/receipts/posted"
        element={<InventoryDocsPage key="receipt-posted" kind="receipt" posted />}
      />
      <Route
        path="/b/:book/inventory/receipts/:no" handle={CARD}
        element={<KeyedByPath render={() => <InventoryDocumentPage kind="receipt" />} />}
      />
      <Route
        path="/b/:book/inventory/receipts/posted/:no" handle={CARD}
        element={<KeyedByPath render={() => <InventoryDocumentPage kind="receipt" />} />}
      />
      <Route
        path="/b/:book/inventory/shipments"
        element={<InventoryDocsPage key="shipment" kind="shipment" posted={false} />}
      />
      <Route
        path="/b/:book/inventory/shipments/posted"
        element={<InventoryDocsPage key="shipment-posted" kind="shipment" posted />}
      />
      <Route
        path="/b/:book/inventory/shipments/:no" handle={CARD}
        element={<KeyedByPath render={() => <InventoryDocumentPage kind="shipment" />} />}
      />
      <Route
        path="/b/:book/inventory/shipments/posted/:no" handle={CARD}
        element={<KeyedByPath render={() => <InventoryDocumentPage kind="shipment" />} />}
      />
      {DOC_TYPES.flatMap((t) => [
        <Route key={t.path} path={`/b/:book/${t.path}`} element={<TradeDraftsPage key={t.path} type={t} />} />,
        <Route key={`${t.path}/:no`} path={`/b/:book/${t.path}/:no`} handle={CARD} element={<TradeDocumentRoute type={t} />} />,
        <Route
          key={postedPath(t)}
          path={`/b/:book/${postedPath(t)}`}
          element={<PostedTradeDocsPage key={t.path} type={t} />}
        />,
        <Route
          key={`${postedPath(t)}/:no`}
          path={`/b/:book/${postedPath(t)}/:no`} handle={CARD}
          element={<PostedTradeDocumentPage type={t} />}
        />,
      ])}
    </>
  );
}

const shellRoutes = createRoutesFromChildren(shellPages());

function isCardPath(pathname: string): boolean {
  const matches = matchRoutes(shellRoutes, pathname);
  const leaf = matches?.[matches.length - 1]?.route.handle as { card?: boolean } | undefined;
  return Boolean(leaf?.card);
}

function Routed() {
  const { user, loading } = useSession();
  if (loading) return <Spinner style={{ marginTop: 120 }} />;
  if (!user) return <UnauthenticatedRoutes />;
  if (user.must_change_password) {
    return (
      <Routes>
        <Route path="/change-password" element={<ChangePasswordPage />} />
        <Route path="*" element={<Navigate to="/change-password" replace />} />
      </Routes>
    );
  }
  return <SignedIn />;
}

function SignedIn() {
  const location = useLocation();
  const bg = useOverlayBackground(location);
  const pages = shellPages();
  return (
    <Routes location={bg ?? location}>
      <Route
        path="/v2/b/:book"
        element={
          <Suspense fallback={<Spinner />}>
            <V2Shell />
          </Suspense>
        }
      >
        <Route path="sales/invoices" element={<ArInvoicesPage />} />
        <Route path="bc/sales/invoices/:no" element={<BcSalesInvoicePage key="bc-draft" />} />
        <Route path="bc/sales/invoices/:state/:no" element={<BcSalesInvoicePage key="bc-posted" />} />
        <Route path="mock/sales-invoice" element={<SalesInvoiceFramePage />} />
        <Route path="mock/sales-invoices" element={<SalesInvoiceListPage />} />
        <Route path="mock/trial-balance" element={<TrialBalanceMockPage />} />
        <Route path="reports/balance-sheet" element={<V2BalanceSheetPage />} />
      </Route>
      <Route
        path="/v3/b/:book"
        element={
          <Suspense fallback={<Spinner />}>
            <V3Shell />
          </Suspense>
        }
      >
        <Route path="sales/invoices/new" element={<V3SalesInvoicePage key="new" />} />
        <Route path="sales/invoices/:no" element={<V3SalesInvoicePage key="draft" />} />
      </Route>
      <Route path="/b/:book/assistant" element={<AiPage />} />
      <Route
        element={
          <AppShell
            overlay={
              bg ? (
                <CardOverlay location={location}>
                  <Routes location={location}>{pages}</Routes>
                </CardOverlay>
              ) : undefined
            }
          />
        }
      >
        <Route element={<CoveredByCard covered={bg !== null} />}>{pages}</Route>
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

export function App() {
  const { pathname } = useLocation();
  if (pathname.startsWith("/v4")) {
    return (
      <ErrorBoundary resetKey={pathname}>
        <Suspense fallback={<Spinner style={{ marginTop: 120 }} />}>
          <Routes>
            <Route path="/v4/b/:book" element={<V4Shell />}>
              <Route index element={<Navigate to="entries" replace />} />
              <Route path="vouchers/new" element={<V4VoucherEntryPage />} />
              <Route path="vouchers/:voucherNo/edit" element={<V4VoucherEntryPage />} />
              <Route path="vouchers/:voucherNo" element={<V4VoucherInspectionPage />} />
              <Route path="entries" element={<V4EntriesListPage />} />
              <Route path="accounts" element={<V4AccountsListPage />} />
              <Route path="reports/income-statement" element={<V4ReportsPage kind="income-statement" />} />
              <Route path="reports/balance-sheet" element={<V4ReportsPage kind="balance-sheet" />} />
              <Route path="reports/trial-balance" element={<V4ReportsPage kind="trial-balance" />} />
            </Route>
            <Route path="/v4/*" element={<Navigate to="/v4/b/DEFAULT/entries" replace />} />
          </Routes>
        </Suspense>
      </ErrorBoundary>
    );
  }
  return (
    <ErrorBoundary resetKey={pathname}>
      <OverlayNavigation isCard={isCardPath}>
        <NotifyProvider>
          <SessionProvider>
            {pathname === "/connect" ? <ConnectPage /> : <Routed />}
          </SessionProvider>
        </NotifyProvider>
      </OverlayNavigation>
    </ErrorBoundary>
  );
}
