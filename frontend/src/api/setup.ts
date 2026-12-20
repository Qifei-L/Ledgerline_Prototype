import { book, request } from "./client";
import type { Currencies, Dimension, GlCategory, ParallelCurrencies } from "./gl";


const once = () => crypto.randomUUID();
const enc = encodeURIComponent;


export interface CompanyInfo {
  name: string;
  name_2: string;
  local_name?: string;
  address: string;
  address_2: string;
  city: string;
  post_code: string;
  county: string;
  country: string;
  local_address?: string;
  address_parts?: Record<string, string>;
  local_address_parts?: Record<string, string>;
  phone_no: string;
  email: string;
  home_page: string;
  vat_registration_no: string;
  registration_no: string;
  bank_name: string;
  bank_branch_no: string;
  bank_account_no: string;
  iban: string;
  swift_code: string;
  default_location: number | null;
  language: string;
  time_zone: string;
  logo_base64: string | null;
  address_line1?: string;
  address_line2?: string;
  dependent_locality?: string;
  locality?: string;
  admin_area?: string;
  postal_code?: string;
}

export interface ModuleState {
  key: string;
  enabled: boolean;
  dependencies: string[];
}

export interface ModulesSetup {
  modules: ModuleState[];
  switch_blocked_accounts: unknown[];
}


export const CASH_FLOW_CLASSES = [
  "operating_activities",
  "investing_activities",
  "financing_activities",
  "cash_accounts",
  "retained_earnings",
  "distribution_to_shareholders",
] as const;

export type CategoryPlace = { root: string } | { under: number };
export type NewCategoryAt = { last_child_of: CategoryPlace } | { after: number } | { parent_of: number };

export interface UpdateCategoryReq {
  description: string;
  cash_flow: string | null;
  other_income_expense: boolean;
  place: CategoryPlace | null;
  shift: "up" | "down" | null;
}

export interface RatePair {
  units: string;
  base_units: string;
}

export interface ExchangeRate {
  currency: string;
  valid_from: string;
  rate: RatePair;
  source: string | Record<string, unknown>;
  updated_at: string;
}

export interface RatesList {
  base_currency: string;
  as_of: string;
  rates: ExchangeRate[];
}

export interface AddCurrencyReq {
  code: string;
  scale: number | null;
  valid_from: string | null;
  units: string | null;
  base_units: string | null;
  realized_gain_account_id?: number | null;
  realized_loss_account_id?: number | null;
  unrealized_gain_account_id?: number | null;
  unrealized_loss_account_id?: number | null;
  appln_rounding_precision?: string | null;
}

export interface AddParallelReq {
  currency: string;
  slot: number | null;
  decimals: number | null;
  rounding: string | null;
  source: string | null;
  date: string | null;
  rounding_gain_account_id: number | null;
  rounding_loss_account_id: number | null;
}

export const ROUNDING_MODES = ["half_even", "half_away_from_zero", "up", "down"] as const;

export const POSTING_ACCOUNTS: { key: string; text: string }[] = [
  { key: "sales", text: "Sales Account" },
  { key: "sales_line_discount", text: "Sales Line Disc. Account" },
  { key: "sales_invoice_discount", text: "Sales Inv. Disc. Account" },
  { key: "sales_prepayments", text: "Sales Prepayments Account" },
  { key: "purchases", text: "Purch. Account" },
  { key: "purchase_line_discount", text: "Purch. Line Disc. Account" },
  { key: "purchase_invoice_discount", text: "Purch. Inv. Disc. Account" },
  { key: "purchase_prepayments", text: "Purch. Prepayments Account" },
  { key: "cost_of_sales", text: "COGS Account" },
  { key: "cost_of_sales_interim", text: "COGS Account (Interim)" },
  { key: "inventory_adjustment", text: "Inventory Adjmt. Account" },
  { key: "inventory_accrual_interim", text: "Invt. Accrual Acc. (Interim)" },
  { key: "direct_cost_applied", text: "Direct Cost Applied Account" },
  { key: "overhead_applied", text: "Overhead Applied Account" },
  { key: "purchase_variance", text: "Purchase Variance Account" },
];

export interface PostingSetup {
  business_groups: { code: string; description: string }[];
  product_groups: { code: string; description: string }[];
  rows: { business_group: string | null; product_group: string; accounts: Record<string, number> }[];
}

export interface PeriodClose {
  lock_date: string | null;
  fiscal_year_start: number;
  retained_earnings_account_id: number | null;
  base_rounding: string;
  base_rounding_gain_account_id: number | null;
  base_rounding_loss_account_id: number | null;
  closed_years: number[];
  reporting_currency?: string | null;
  reporting_currency_active?: boolean;
  version: number;
}

export interface UpdatePeriodCloseReq {
  retained_earnings_account_id?: number | null;
  base_rounding?: string;
  base_rounding_gain_account_id?: number | null;
  base_rounding_loss_account_id?: number | null;
  fiscal_year_start?: number;
}

export interface CloseYearReq {
  fiscal_year_end: string;
  document_no: string;
  external_document_no: string | null;
  retained_earnings_account_id: number | null;
  retained_earnings_lines: "balance" | "details";
  description: string;
}

export interface VoucherTemplateLine {
  line_no: number;
  account_type: string;
  account_id: number | null;
  description: string;
  debit: string;
  credit: string;
}

export interface VoucherTemplate {
  id: number;
  name: string;
  description: string;
  lines: VoucherTemplateLine[];
  version: number;
}


export type PostingBoundView = { date: string } | { formula: string };

export interface PostingWindow {
  lock_date: string | null;
  posting_from_formula: string | null;
  posting_to: PostingBoundView | null;
  deferral_posting_from: string | null;
  deferral_posting_to: string | null;
  version: number;
}

export interface PostingWindowReq {
  posting_from_formula: string | null;
  posting_to: PostingBoundView | null;
  deferral_posting_from: string | null;
  deferral_posting_to: string | null;
}



export interface TradeSetup {
  allow_invoice_disc: boolean;
  calc_inv_disc_per_vat_id: boolean;
  exact_cost_reversing_mandatory: boolean;
  check_prepmt_when_posting: boolean;
  default_posting_date_policy: string;
  ext_doc_no_mandatory: boolean;
  allow_vat_difference: boolean;
  auto_post_non_invt_via_whse: string;
  discount_posting: string;
  invoice_rounding: boolean;
}

export interface SalesSetup extends TradeSetup {
  credit_warnings: string;
  credit_limit_action: string;
  stockout_warning: boolean;
  shipment_on_invoice: boolean;
  return_receipt_on_credit_memo: boolean;
}

export interface PurchaseSetup extends TradeSetup {
  receipt_on_invoice: boolean;
  return_shipment_on_credit_memo: boolean;
}

export interface CurrencyApplication {
  customers: string;
  vendors: string;
}

export type TradeSide = "sales" | "purchase";
export type AppliesTo = "all" | { party: number } | { price_group: string };

export type PriceSource = "all" | { party: number } | { price_group: string } | { disc_group: string };
export type PriceAmountType = "any" | "price" | "discount";
export type PriceListStatus = "draft" | "active" | "inactive";
export type PriceAsset = { item: number } | { item_disc_group: string };

export interface PriceListHeader {
  code: string;
  description: string;
  price_type: TradeSide;
  source: PriceSource;
  amount_type: PriceAmountType;
  currency: string | null;
  starting_date: string | null;
  ending_date: string | null;
  price_includes_vat: boolean;
  allow_line_disc: boolean;
  allow_invoice_disc: boolean;
  allow_updating_defaults: boolean;
  status: PriceListStatus;
}

export interface PriceListLine {
  list_code: string;
  line_no: number;
  price_type: TradeSide;
  source: PriceSource;
  asset: PriceAsset;
  uom: string | null;
  currency: string | null;
  starting_date: string | null;
  ending_date: string | null;
  min_quantity: string;
  amount_type: PriceAmountType;
  unit_price: string;
  line_discount_pct: string;
  allow_line_disc: boolean;
  allow_invoice_disc: boolean;
  price_includes_vat: boolean;
  status: PriceListStatus;
}

export interface PriceListCard extends PriceListHeader {
  lines: PriceListLine[];
}

export type PriceListHeaderInput = Omit<PriceListHeader, "status">;

export interface PriceListLineInput {
  asset: PriceAsset;
  uom: string | null;
  min_quantity: string;
  amount_type: PriceAmountType | null;
  unit_price: string;
  line_discount_pct: string;
  source: PriceSource | null;
  currency: string | null;
  starting_date: string | null;
  ending_date: string | null;
  allow_line_disc: boolean | null;
  allow_invoice_disc: boolean | null;
  price_includes_vat: boolean | null;
}

export interface InvoiceDiscountTier {
  side: TradeSide;
  party_or_group: AppliesTo;
  currency: string | null;
  min_amount: string;
  discount_pct: string;
  service_charge: string;
}


export interface InventoryPostingSetupRow {
  location: number | null;
  group: string;
  inventory_account: number;
  inventory_interim_account: number | null;
  wip_account: number | null;
  material_variance_account: number | null;
}

export interface InventorySetup {
  automatic_cost_posting: boolean;
  expected_cost_posting: boolean;
  average_cost_calc_type: string;
  average_cost_period: string;
  default_costing_method: string;
  prevent_negative_inventory: boolean;
  variant_mandatory_if_exists?: boolean;
  location_mandatory?: boolean;
  direct_transfer_posting?: "direct_transfer" | "receipt_and_shipment";
  posting_groups: { code: string; description: string }[];
  posting_setup: InventoryPostingSetupRow[];
}

export const AVG_CALC_TYPES = ["item", "item_location"] as const;
export const AVG_PERIODS = ["day", "week", "month", "quarter", "year", "accounting_period"] as const;

export type Tracking =
  | "none"
  | "serial"
  | { lot: { require_expiration: boolean; fefo: boolean; strict_expiration?: boolean } };

export interface ItemTemplate {
  code: string;
  name: string;
  base_uom: string;
  product_group: string | null;
  category: string | null;
  costing_method: string;
  tracking: Tracking;
  version: number;
}

export interface ChargeTypeRec {
  code: string;
  name: string;
  product_group: string | null;
  blocked: boolean;
  version: number;
}

export interface ApprovalUserSetup {
  user_id: string;
  approver_id: string | null;
  sales_approval_limit: string;
  purchase_approval_limit: string;
  request_approval_limit: string;
  unlimited_sales: boolean;
  unlimited_purchase: boolean;
  unlimited_request: boolean;
  substitute_id: string | null;
  approval_administrator: boolean;
}

export const WORKFLOW_TEMPLATES = [
  "purchase_quote_approval",
  "purchase_order_approval",
  "purchase_invoice_approval",
  "purchase_credit_memo_approval",
  "sales_quote_approval",
  "sales_order_approval",
  "sales_invoice_approval",
  "sales_credit_memo_approval",
  "journal_approval",
  "vendor_approval",
  "customer_approval",
  "customer_credit_limit_change",
] as const;
export const APPROVAL_DOC_KINDS = [
  "sales_quote",
  "sales_order",
  "sales_invoice",
  "sales_credit_memo",
  "purchase_quote",
  "purchase_order",
  "purchase_invoice",
  "purchase_credit_memo",
  "journal",
  "fixed_asset",
  "project",
  "master_record",
] as const;
export const APPROVER_TYPES = [
  "approver_chain",
  "direct_approver",
  "first_qualified_approver",
  "specific_approver",
] as const;

export interface WorkflowRule {
  system_id: number;
  document_no: string;
  description: string;
  enabled: boolean;
  template: string | null;
  condition: { doc_kind: string; min_amount: string | null; currency: string | null };
  limit_kind: "sales" | "purchase" | "request";
  approver_limit_type: string;
  specific_approver: string | null;
  user_group_id: number | null;
  due_date_days: number | null;
  delegate_after_days: number | null;
}

export interface WorkflowUserGroup {
  system_id: number;
  document_no: string;
  description: string;
}


export type FieldLogScope = "none" | "all_fields" | { some_fields: string[] };

export interface TableChangeLogRule {
  insert: FieldLogScope;
  modify: FieldLogScope;
  delete: FieldLogScope;
}

export interface ChangeLogSetup {
  activated: boolean;
  tables: Record<string, TableChangeLogRule>;
  monitoring: {
    enabled: boolean;
    notify: boolean;
    notify_user: string | null;
    monitored_fields: Record<string, string[]>;
  };
}

export const LOGGABLE_TABLES = [
  "company_info",
  "module_switch",
  "gl_setup",
  "gl_account",
  "currency",
  "exchange_rate",
  "dimension",
  "posting_setup",
  "customer",
  "vendor",
  "item",
  "location",
  "bank_account",
  "tax_rule",
  "vat_posting_setup",
  "fixed_asset",
  "project",
  "bom",
  "routing",
  "service_contract",
] as const;

export interface ChangeLogEntry {
  entry_no: number;
  timestamp: string;
  user: string;
  table: string;
  primary_key: string;
  field: string;
  change: "insertion" | "modification" | "deletion";
  old_value: string;
  new_value: string;
  feature: string;
  protected: boolean;
  notification_status: string;
}

export interface ChangeLogQuery {
  table?: string;
  user?: string;
  exclude_feature?: string;
  from?: string;
  to?: string;
  cursor?: number;
  limit?: number;
}

export interface ChangeLogPage {
  items: ChangeLogEntry[];
  total: number;
  next_cursor: number | null;
}

export interface ChangeLogFilters {
  tables: string[];
  users: string[];
}

export interface JobSchedule {
  earliest_start: string | null;
  expires: string | null;
  starting_time: string | null;
  ending_time: string | null;
  weekdays?: Record<string, boolean>;
  minutes_between_runs: number;
  repeat: "daily" | { monthly: { day: number } } | null;
}

export type JobTask = string | Record<string, unknown>;

export interface JobEntry {
  id: number;
  task: JobTask;
  user: string;
  description: string;
  category: string | null;
  priority: string;
  status: "ready" | "in_process" | "error" | "on_hold";
  trigger: "after_posting" | { scheduled: JobSchedule };
  max_attempts: number;
  attempts: number;
  rerun_delay_sec: number;
  error_message: string;
  session_started: string | null;
  caption?: string;
}

export interface JobLogEntry {
  no: number;
  job: number;
  task: JobTask;
  user: string;
  start: string;
  end: string | null;
  status: string;
  description: string;
  error_message: string;
  category: string | null;
}

export interface JobSettingsReq {
  priority: string;
  category: string | null;
  max_attempts: number;
  rerun_delay_sec: number;
  schedule: {
    monday: boolean;
    tuesday: boolean;
    wednesday: boolean;
    thursday: boolean;
    friday: boolean;
    saturday: boolean;
    sunday: boolean;
    starting_time: string | null;
    ending_time: string | null;
    expires: string | null;
  } | null;
}

export interface RetentionPolicy {
  change_log_days: number | null;
  job_log_days: number | null;
  sent_email_days: number | null;
  notification_days: number | null;
  updated_at?: string | null;
}

export type JobFrequency =
  | { frequency: "after_posting" }
  | { frequency: "daily"; time: string | null }
  | { frequency: "monthly"; day: number; time: string | null };

const s = (code: string) => `${book(code)}/settings`;
const ap = (code: string) => `${book(code)}/approvals`;
const tr = (code: string, side: TradeSide) => `${book(code)}/${side === "purchase" ? "purchases" : "sales"}`;
const inv = (code: string) => `${book(code)}/inventory`;
const gl = (code: string) => `${book(code)}/gl`;

export const setupApi = {
  company: (code: string) => request<CompanyInfo>(`${s(code)}/company`),
  updateCompany: (code: string, body: CompanyInfo) =>
    request<CompanyInfo>(`${s(code)}/company`, { method: "PUT", body }),
  modules: (code: string) => request<ModulesSetup>(`${s(code)}/modules`),
  setModules: (code: string, enabled: Record<string, boolean>) =>
    request<ModulesSetup>(`${s(code)}/modules`, { method: "PUT", body: { enabled } }),

  categories: (code: string) => request<GlCategory[]>(`${gl(code)}/categories`),
  createCategory: (code: string, at: NewCategoryAt, description: string) =>
    request<GlCategory>(`${gl(code)}/categories`, {
      method: "POST",
      body: { at, description },
      idempotencyKey: once(),
    }),
  updateCategory: (code: string, id: number, body: UpdateCategoryReq) =>
    request<GlCategory>(`${gl(code)}/categories/${id}`, { method: "PUT", body }),
  deleteCategory: (code: string, id: number) => request<unknown>(`${gl(code)}/categories/${id}`, { method: "DELETE" }),

  currencies: (code: string) => request<Currencies>(`${gl(code)}/currencies`),
  updateCurrency: (
    code: string,
    currency: string,
    body: {
      realized_gain_account_id: number;
      realized_loss_account_id: number;
      unrealized_gain_account_id: number;
      unrealized_loss_account_id: number;
      appln_rounding_precision: string | null;
      max_vat_difference?: string | null;
    },
  ) => request<unknown>(`${gl(code)}/currencies/${encodeURIComponent(currency)}`, { method: "PUT", body }),
  addCurrency: (code: string, body: AddCurrencyReq) =>
    request<unknown>(`${gl(code)}/currencies`, { method: "POST", body, idempotencyKey: once() }),
  rates: (code: string, asOf?: string) =>
    request<RatesList>(`${gl(code)}/rates`, asOf ? { query: { as_of: asOf } } : undefined),
  rateHistory: (code: string, currency: string) =>
    request<ExchangeRate[]>(`${gl(code)}/rates/${enc(currency)}/history`),
  addRate: (code: string, body: { currency: string; valid_from: string; units: string; base_units: string }) =>
    request<unknown>(`${gl(code)}/rates`, { method: "POST", body, idempotencyKey: once() }),
  putRate: (code: string, currency: string, validFrom: string, body: { units: string; base_units: string }) =>
    request<unknown>(`${gl(code)}/rates/${enc(currency)}/${validFrom}`, { method: "PUT", body }),
  deleteRate: (code: string, currency: string, validFrom: string) =>
    request<unknown>(`${gl(code)}/rates/${enc(currency)}/${validFrom}`, { method: "DELETE" }),
  parallel: (code: string) => request<ParallelCurrencies>(`${gl(code)}/parallel-currencies`),
  addParallel: (code: string, body: AddParallelReq) =>
    request<unknown>(`${gl(code)}/parallel-currencies`, { method: "POST", body, idempotencyKey: once() }),

  dimensions: (code: string) => request<Dimension[]>(`${gl(code)}/dimensions`),
  upsertDimension: (code: string, body: { code: string; name: string; blocked: boolean }) =>
    request<unknown>(`${gl(code)}/dimensions`, { method: "POST", body, idempotencyKey: once() }),
  updateDimension: (code: string, dim: string, body: { name: string | null; blocked: boolean | null }) =>
    request<unknown>(`${gl(code)}/dimensions/${enc(dim)}`, { method: "PUT", body }),
  deleteDimension: (code: string, dim: string) =>
    request<unknown>(`${gl(code)}/dimensions/${enc(dim)}`, { method: "DELETE" }),
  upsertDimensionValue: (code: string, dim: string, body: { value: string; name: string; blocked: boolean }) =>
    request<unknown>(`${gl(code)}/dimensions/${enc(dim)}/values`, { method: "POST", body, idempotencyKey: once() }),
  updateDimensionValue: (
    code: string,
    dim: string,
    value: string,
    body: { name: string | null; blocked: boolean | null },
  ) => request<unknown>(`${gl(code)}/dimensions/${enc(dim)}/values/${enc(value)}`, { method: "PUT", body }),
  deleteDimensionValue: (code: string, dim: string, value: string) =>
    request<unknown>(`${gl(code)}/dimensions/${enc(dim)}/values/${enc(value)}`, { method: "DELETE" }),


  postingSetup: (code: string) => request<PostingSetup>(`${gl(code)}/posting-setup`),
  upsertBusinessGroup: (code: string, group: string, description: string) =>
    request<unknown>(`${gl(code)}/posting-setup/business-groups/${enc(group)}`, {
      method: "PUT",
      body: { description },
    }),
  deleteBusinessGroup: (code: string, group: string) =>
    request<unknown>(`${gl(code)}/posting-setup/business-groups/${enc(group)}`, { method: "DELETE" }),
  upsertProductGroup: (code: string, group: string, description: string) =>
    request<unknown>(`${gl(code)}/posting-setup/product-groups/${enc(group)}`, {
      method: "PUT",
      body: { description },
    }),
  deleteProductGroup: (code: string, group: string) =>
    request<unknown>(`${gl(code)}/posting-setup/product-groups/${enc(group)}`, { method: "DELETE" }),
  setPostingAccount: (
    code: string,
    body: { business_group: string | null; product_group: string; which: string; account_id: number | null },
  ) => request<unknown>(`${gl(code)}/posting-setup/accounts`, { method: "PUT", body }),

  currencyApplication: (code: string) => request<CurrencyApplication>(`${book(code)}/ar-ap/currency-application`),
  setCurrencyApplication: (code: string, body: CurrencyApplication) =>
    request<CurrencyApplication>(`${book(code)}/ar-ap/currency-application`, { method: "PUT", body }),
  periodClose: (code: string) => request<PeriodClose>(`${gl(code)}/period-close`),
  postingWindow: (code: string) => request<PostingWindow>(`${gl(code)}/posting-window`),
  setPostingWindow: (code: string, body: PostingWindowReq) =>
    request<PostingWindow>(`${gl(code)}/posting-window`, { method: "PUT", body }),
  setLockDate: (code: string, lock_date: string | null, version: number) =>
    request<PostingWindow>(`${gl(code)}/lock-date`, { method: "PUT", body: { lock_date, version } }),
  updatePeriodClose: (
    code: string,
    body: UpdatePeriodCloseReq,
  ) => request<PeriodClose>(`${gl(code)}/period-close`, { method: "PUT", body }),
  closeYear: (code: string, body: CloseYearReq) =>
    request<{ document_no: string; transaction_id: string; line_count: number }>(
      `${gl(code)}/period-close/close-year`,
      { method: "POST", body, idempotencyKey: once() },
    ),

  voucherTemplates: (code: string) => request<VoucherTemplate[]>(`${gl(code)}/voucher-templates`),
  createVoucherTemplate: (code: string, body: Omit<VoucherTemplate, "id" | "version">) =>
    request<VoucherTemplate>(`${gl(code)}/voucher-templates`, {
      method: "POST",
      body: { ...body, expected_version: null },
      idempotencyKey: once(),
    }),
  saveVoucherTemplate: (code: string, id: number, body: Omit<VoucherTemplate, "id" | "version">, version: number) =>
    request<VoucherTemplate>(`${gl(code)}/voucher-templates/${id}`, {
      method: "PUT",
      body: { ...body, expected_version: version },
    }),
  deleteVoucherTemplate: (code: string, id: number) =>
    request<unknown>(`${gl(code)}/voucher-templates/${id}`, { method: "DELETE" }),

  tradeSetup: (code: string, side: TradeSide) => request<TradeSetup>(`${tr(code, side)}/setup`),
  salesSetup: (code: string) => request<SalesSetup>(`${tr(code, "sales")}/setup`),
  setSalesSetup: (code: string, body: SalesSetup) =>
    request<SalesSetup>(`${tr(code, "sales")}/setup`, { method: "PUT", body }),
  purchaseSetup: (code: string) => request<PurchaseSetup>(`${tr(code, "purchase")}/setup`),
  setPurchaseSetup: (code: string, body: PurchaseSetup) =>
    request<PurchaseSetup>(`${tr(code, "purchase")}/setup`, { method: "PUT", body }),
  priceLists: (code: string, side: TradeSide) => request<PriceListHeader[]>(`${book(code)}/price-lists`, { query: { side } }),
  priceList: (code: string, list: string) => request<PriceListCard>(`${book(code)}/price-lists/${encodeURIComponent(list)}`),
  createPriceList: (code: string, body: PriceListHeaderInput) =>
    request<PriceListCard>(`${book(code)}/price-lists`, { method: "POST", body, idempotencyKey: once() }),
  updatePriceList: (code: string, list: string, body: PriceListHeaderInput) =>
    request<PriceListCard>(`${book(code)}/price-lists/${encodeURIComponent(list)}`, { method: "PUT", body }),
  deletePriceList: (code: string, list: string) =>
    request<unknown>(`${book(code)}/price-lists/${encodeURIComponent(list)}`, { method: "DELETE" }),
  setPriceListStatus: (code: string, list: string, status: PriceListStatus) =>
    request<PriceListCard>(`${book(code)}/price-lists/${encodeURIComponent(list)}/status`, {
      method: "POST",
      body: { status },
      idempotencyKey: once(),
    }),
  addPriceListLine: (code: string, list: string, body: PriceListLineInput) =>
    request<PriceListLine>(`${book(code)}/price-lists/${encodeURIComponent(list)}/lines`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  updatePriceListLine: (code: string, list: string, lineNo: number, body: PriceListLineInput) =>
    request<PriceListLine>(`${book(code)}/price-lists/${encodeURIComponent(list)}/lines/${lineNo}`, { method: "PUT", body }),
  deletePriceListLine: (code: string, list: string, lineNo: number) =>
    request<unknown>(`${book(code)}/price-lists/${encodeURIComponent(list)}/lines/${lineNo}`, { method: "DELETE" }),
  priceListLines: (code: string, side: TradeSide) =>
    request<PriceListLine[]>(`${book(code)}/price-list-lines`, { query: { side } }),
  invoiceDiscounts: (code: string, side: TradeSide) =>
    request<InvoiceDiscountTier[]>(`${tr(code, side)}/invoice-discounts`, { query: { side } }),
  addInvoiceDiscount: (code: string, body: InvoiceDiscountTier) =>
    request<unknown>(`${tr(code, body.side)}/invoice-discounts`, { method: "POST", body, idempotencyKey: once() }),
  updateInvoiceDiscount: (code: string, index: number, body: InvoiceDiscountTier) =>
    request<InvoiceDiscountTier>(`${tr(code, body.side)}/invoice-discounts/${index}`, { method: "PUT", body }),
  deleteInvoiceDiscount: (code: string, side: TradeSide, index: number) =>
    request<InvoiceDiscountTier[]>(`${tr(code, side)}/invoice-discounts/${index}`, { method: "DELETE", query: { side } }),
  inventorySetup: (code: string) => request<InventorySetup>(`${inv(code)}/setup`),
  setInventorySetup: (code: string, body: InventorySetup) =>
    request<InventorySetup>(`${inv(code)}/setup`, { method: "PUT", body }),
  addInvPostingGroup: (code: string, body: { code: string; description: string }) =>
    request<unknown>(`${inv(code)}/posting-groups`, { method: "POST", body, idempotencyKey: once() }),
  updateInvPostingGroup: (code: string, group: string, description: string) =>
    request<unknown>(`${inv(code)}/posting-groups/${encodeURIComponent(group)}`, {
      method: "PUT",
      body: { description },
    }),
  deleteInvPostingGroup: (code: string, group: string) =>
    request<unknown>(`${inv(code)}/posting-groups/${encodeURIComponent(group)}`, { method: "DELETE" }),
  invPostingSetup: (code: string) => request<InventoryPostingSetupRow[]>(`${inv(code)}/posting-setup`),
  saveInvPostingSetup: (code: string, body: InventoryPostingSetupRow) =>
    request<unknown>(`${inv(code)}/posting-setup`, { method: "PUT", body }),
  deleteInvPostingSetup: (code: string, group: string, location: number | null) =>
    request<unknown>(`${inv(code)}/posting-setup`, {
      method: "DELETE",
      query: { group, location: location === null ? undefined : String(location) },
    }),
  itemTemplates: (code: string) => request<ItemTemplate[]>(`${inv(code)}/item-templates`),
  createItemTemplate: (code: string, body: ItemTemplate) =>
    request<ItemTemplate>(`${inv(code)}/item-templates`, { method: "POST", body, idempotencyKey: once() }),
  updateItemTemplate: (code: string, body: ItemTemplate) =>
    request<ItemTemplate>(`${inv(code)}/item-templates/${encodeURIComponent(body.code)}`, { method: "PUT", body }),
  deleteItemTemplate: (code: string, tpl: string) =>
    request<unknown>(`${inv(code)}/item-templates/${encodeURIComponent(tpl)}`, { method: "DELETE" }),
  chargeTypes: (code: string) => request<ChargeTypeRec[]>(`${inv(code)}/charge-types`),
  createChargeType: (code: string, body: ChargeTypeRec) =>
    request<ChargeTypeRec>(`${inv(code)}/charge-types`, { method: "POST", body, idempotencyKey: once() }),
  updateChargeType: (code: string, body: ChargeTypeRec) =>
    request<ChargeTypeRec>(`${inv(code)}/charge-types/${encodeURIComponent(body.code)}`, { method: "PUT", body }),
  deleteChargeType: (code: string, ct: string) =>
    request<unknown>(`${inv(code)}/charge-types/${encodeURIComponent(ct)}`, { method: "DELETE" }),
  approvalUsers: (code: string) => request<ApprovalUserSetup[]>(`${ap(code)}/users`),
  putApprovalUser: (code: string, body: ApprovalUserSetup) =>
    request<unknown>(`${ap(code)}/users`, { method: "PUT", body }),
  workflows: (code: string) => request<WorkflowRule[]>(`${ap(code)}/workflows`),
  putWorkflow: (code: string, body: Omit<WorkflowRule, "system_id"> & { system_id?: number }) =>
    request<unknown>(`${ap(code)}/workflows`, { method: "POST", body, idempotencyKey: once() }),
  enableWorkflow: (code: string, wf: string, on: boolean) =>
    request<unknown>(`${ap(code)}/workflows/${encodeURIComponent(wf)}/${on ? "enable" : "disable"}`, {
      method: "POST",
      idempotencyKey: once(),
    }),
  userGroups: (code: string) => request<WorkflowUserGroup[]>(`${ap(code)}/user-groups`),
  putUserGroup: (code: string, body: Omit<WorkflowUserGroup, "system_id"> & { system_id?: number }) =>
    request<unknown>(`${ap(code)}/user-groups`, { method: "POST", body, idempotencyKey: once() }),
  addGroupMember: (code: string, group: string, body: { user_id: string; sequence_no: number }) =>
    request<unknown>(`${ap(code)}/user-groups/${encodeURIComponent(group)}/members`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  changeLogSetup: (code: string) => request<ChangeLogSetup>(`${book(code)}/change-log/setup`),
  setChangeLogSetup: (code: string, body: ChangeLogSetup) =>
    request<ChangeLogSetup>(`${book(code)}/change-log/setup`, { method: "PUT", body }),
  changeLog: (code: string, limit = 500) => request<ChangeLogEntry[]>(`${book(code)}/change-log`, { query: { limit } }),
  changeLogPage: (code: string, q: ChangeLogQuery) =>
    request<ChangeLogPage>(`${book(code)}/change-log/page`, { query: { ...q } }),
  changeLogFilters: (code: string) => request<ChangeLogFilters>(`${book(code)}/change-log/filters`),
  jobs: (code: string) => request<JobEntry[]>(`${book(code)}/jobs`),
  createJob: (
    code: string,
    body: { task: JobTask; description?: string | null; frequency?: JobFrequency | null; ready?: boolean },
  ) => request<JobEntry>(`${book(code)}/jobs`, { method: "POST", body }),
  deleteJob: (code: string, id: number) => request<unknown>(`${book(code)}/jobs/${id}`, { method: "DELETE" }),
  jobLog: (code: string, limit = 500) => request<JobLogEntry[]>(`${book(code)}/jobs/log`, { query: { limit } }),
  setJobReady: (code: string, id: number, ready: boolean) =>
    request<unknown>(`${book(code)}/jobs/${id}/toggle`, { method: "POST", body: { ready } }),
  runJobNow: (code: string, id: number) => request<unknown>(`${book(code)}/jobs/${id}/run-now`, { method: "POST" }),
  setJobSchedule: (code: string, id: number, frequency: JobFrequency) =>
    request<unknown>(`${book(code)}/jobs/${id}/schedule`, { method: "PUT", body: { frequency } }),
  setJobSettings: (code: string, id: number, body: JobSettingsReq) =>
    request<JobEntry>(`${book(code)}/jobs/${id}/settings`, { method: "PUT", body }),
  restartJob: (code: string, id: number) => request<JobEntry>(`${book(code)}/jobs/${id}/restart`, { method: "POST" }),
  removeFailedJobs: (code: string) =>
    request<{ removed: JobEntry[] }>(`${book(code)}/jobs/remove-failed`, { method: "POST" }),
  retention: (code: string) => request<RetentionPolicy>(`${s(code)}/retention`),
  setRetention: (code: string, body: Omit<RetentionPolicy, "updated_at">) =>
    request<RetentionPolicy>(`${s(code)}/retention`, { method: "PUT", body }),
};
