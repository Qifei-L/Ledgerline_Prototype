import { book, request, requestPage, type Query } from "./client";

export interface FaBookEntry {
  system_id: number;
  asset_id: number;
  book_id: number;
  posting_date: string;
  document_no: string;
  kind: string;
  amount: string;
  reclassification: boolean;
  gl_tx: { kernel: number } | { parallel_only: number } | null;
  memo: string;
  reversal_state: "active" | { reversed: { reversed_by: number } };
  reverses: number | null;
  maintenance_code: string | null;
  vendor_ref: string | null;
}

export interface FaEntries {
  fa_book_entries: FaBookEntry[];
}

export interface FaAsset {
  system_id: number;
  document_no: string;
  name: string;
  component_of_main_asset?: number | null;
  budgeted_asset?: boolean;
}

export interface FaAssetCards {
  asset: FaAsset;
  cards: AssetDeprBook[];
}

export interface UpdateFaAssetReq {
  document_no: string;
  name: string;
  budgeted_asset: boolean;
  fa_class_id: number | null;
  fa_subclass_id: number | null;
  fa_location_id: number | null;
  responsible_employee: string | null;
  blocked: boolean;
  inactive: boolean;
}

export interface FaTransactionReversal {
  reversal_gl_tx: { kernel: number } | { parallel_only: number };
  entries: FaBookEntry[];
}

export interface BookAdjustmentReq {
  asset_id: number;
  book_id: number;
  posting_date: string;
  amount: string;
  document_no: string;
  reason: string | null;
  dimensions: [string, string][];
  description: string;
}

export interface FaSetup {
  allow_posting_to_main_assets: boolean;
  automatic_insurance_posting: boolean;
  insurance_depr_book_id: number | null;
}

export interface DepreciationBook {
  system_id: number;
  document_no: string;
  description: string;
  gl_integrated: boolean;
  gl_integration_acq_cost: boolean;
  gl_integration_depreciation: boolean;
  gl_integration_write_down: boolean;
  gl_integration_appreciation: boolean;
  gl_integration_disposal: boolean;
  gl_integration_maintenance: boolean;
  gl_integration_custom1: boolean;
  gl_integration_custom2: boolean;
  allow_depr_below_zero: boolean;
  use_360_day_year: boolean;
  default_ending_book_value: string;
  default_book: boolean;
  subtract_disc_in_purch_inv: boolean;
  use_rounding_in_periodic_depr: boolean;
  default_final_rounding_amount: string;
  disposal_calculation_method: string;
  vat_on_net_disposal_entries: boolean;
  posting_type_setup: PostingTypeSetup;
  allow_indexation: boolean;
  part_of_duplication_list: boolean;
}

export interface PostingTypeFlags {
  part_of_book_value: boolean;
  part_of_depreciable_basis: boolean;
  include_in_depr_calculation: boolean;
  include_in_gain_loss_calc: boolean;
  reverse_before_disposal: boolean;
  depreciation_type: boolean;
}

export interface PostingTypeSetup {
  write_down: PostingTypeFlags;
  appreciation: PostingTypeFlags;
  custom1: PostingTypeFlags;
  custom2: PostingTypeFlags;
}

export interface DeprBookSummary {
  system_id: number;
  document_no: string;
  description: string;
  gl_integrated: boolean;
  default_book: boolean;
}

export interface FaClass {
  system_id: number;
  document_no: string;
  name: string;
  default_posting_group_id: number | null;
  default_method: DeprMethod;
  default_useful_life_months: number;
}

export interface FaSubclass {
  system_id: number;
  document_no: string;
  name: string;
  class_id: number;
  default_posting_group_id: number | null;
}

export interface FaLocation {
  system_id: number;
  document_no: string;
  name: string;
}

export interface FaPostingGroup {
  system_id: number;
  document_no: string;
  acquisition_cost_account: number;
  accum_depr_account: number;
  depr_expense_account: number;
  write_down_account: number;
  write_down_expense_account: number;
  appreciation_account: number;
  appreciation_bal_account: number;
  maintenance_expense_account: number;
  disposal_gain_account: number;
  disposal_loss_account: number;
  custom1_account?: number | null;
  custom2_account?: number | null;
  acq_cost_acc_on_disposal?: number | null;
  accum_depr_acc_on_disposal?: number | null;
  acquisition_cost_bal_account?: number | null;
  maintenance_bal_account?: number | null;
  sales_bal_account?: number | null;
  custom1_expense_account?: number | null;
  custom2_expense_account?: number | null;
  write_down_acc_on_disposal?: number | null;
  appreciation_acc_on_disposal?: number | null;
  custom1_acc_on_disposal?: number | null;
  custom2_acc_on_disposal?: number | null;
  write_down_bal_acc_on_disposal?: number | null;
  appreciation_bal_acc_on_disposal?: number | null;
  custom1_bal_acc_on_disposal?: number | null;
  custom2_bal_acc_on_disposal?: number | null;
  sales_acc_on_disp_gain?: number | null;
  sales_acc_on_disp_loss?: number | null;
  book_val_acc_on_disp_gain?: number | null;
  book_val_acc_on_disp_loss?: number | null;
  allocations?: unknown[];
}

export type DeprMethod =
  | "straight_line"
  | "manual"
  | { declining_balance1: { annual_rate_pct: string } }
  | { declining_balance2: { annual_rate_pct: string } }
  | { db1_sl: { annual_rate_pct: string } }
  | { db2_sl: { annual_rate_pct: string } }
  | { user_defined: { table_id: number } };

export const DEPR_METHODS: { value: string; text: string; rate: boolean }[] = [
  { value: "straight_line", text: "Straight-Line", rate: false },
  { value: "declining_balance1", text: "Declining-Balance 1", rate: true },
  { value: "declining_balance2", text: "Declining-Balance 2", rate: true },
  { value: "db1_sl", text: "DB1/SL", rate: true },
  { value: "db2_sl", text: "DB2/SL", rate: true },
  { value: "manual", text: "Manual", rate: false },
];

export function deprMethodText(m: DeprMethod): string {
  if (typeof m === "string") return DEPR_METHODS.find((x) => x.value === m)?.text ?? m;
  const key = Object.keys(m)[0];
  if (key === "user_defined") return "User-Defined";
  return DEPR_METHODS.find((x) => x.value === key)?.text ?? key;
}

export function deprMethod(value: string, rate: string): DeprMethod {
  if (value === "straight_line" || value === "manual") return value;
  return { [value]: { annual_rate_pct: rate.trim() } } as DeprMethod;
}

export type DisposalStatus = "active" | { disposed: { disposal_date: string } };

export interface AssetDeprBook {
  asset_id: number;
  book_id: number;
  posting_group_id: number;
  fa_class_id: number | null;
  fa_subclass_id: number | null;
  fa_location_id: number | null;
  department: string | null;
  responsible_employee: string | null;
  method: DeprMethod;
  acquisition_cost: string;
  write_downs: string;
  appreciations: string;
  accumulated_depreciation: string;
  salvage_value: string;
  useful_life_months: number;
  starting_date: string;
  ending_date: string | null;
  last_depreciation_date: string | null;
  periods_depreciated: number;
  acquired: boolean;
  disposal_status: DisposalStatus;
  blocked: boolean;
  inactive: boolean;
}

export interface SetUpCardReq {
  posting_group_id: number;
  fa_class_id: number | null;
  fa_subclass_id: number | null;
  fa_location_id: number | null;
  department: string | null;
  responsible_employee: string | null;
  method: DeprMethod;
  starting_date: string;
  useful_life_months: number;
  ending_date: string | null;
  salvage_value: string;
}

export interface AcquisitionReq {
  asset_id: number;
  book_id: number;
  posting_date: string;
  amount: string;
  salvage_value: string;
  depr_until_posting_date: boolean;
  depr_acquisition_cost: boolean;
  insurance_id: number | null;
  budgeted_asset_id: number | null;
  document_no: string;
  reason: string | null;
  dimensions: [string, string][];
  description: string;
}

export type AssetPortion = { percentage: string } | { fixed_cost: string };

export interface DisposeReq {
  asset_id: number;
  book_id: number;
  disposal_date: string;
  portion: AssetPortion;
  proceeds: string;
  depr_until_disposal_date: boolean;
  document_no: string;
  reason: string | null;
  dimensions: [string, string][];
  description: string;
}

export interface DisposeFromSaleReq {
  asset_id: number;
  book_id: number | null;
  disposal_date: string;
  portion: AssetPortion | null;
  quantity: string;
  unit_price: string;
  discount_pct: string;
  depr_until_disposal_date: boolean;
  sales_document_no: string;
  reason: string | null;
  dimensions: [string, string][];
  description: string;
}

export interface DisposalResult {
  entry: FaBookEntry;
  disposed_cost: string;
  disposed_accum_depr: string;
  disposed_book_value: string;
  gain_loss: string;
  fully_disposed: boolean;
}

export interface DepreciationBatchResult {
  book_id: number;
  posting_date: string;
  total_depreciation: string;
  gl_tx: unknown;
  lines: { asset_id: number; days: number; amount: string; entry_id: number }[];
  skipped: Record<string, string>;
}

export interface BookValueRow {
  asset_no: string;
  asset_name: string;
  book_id: number | null;
  fa_class_id: number | null;
  fa_location_id: number | null;
  acquisition_date: string | null;
  disposed: boolean;
  disposal_date: string | null;
  opening_cost: string;
  period_additions: string;
  period_appreciations: string;
  period_write_downs: string;
  period_disposals_cost: string;
  ending_cost: string;
  opening_accum_depr: string;
  period_depreciation: string;
  period_disposals_depr: string;
  ending_accum_depr: string;
  opening_book_value: string;
  ending_book_value: string;
}

export interface BookValueReport {
  from_date: string | null;
  as_of_date: string;
  asset_count: number;
  rows: BookValueRow[];
  totals: Omit<
    BookValueRow,
    | "asset_no"
    | "asset_name"
    | "book_id"
    | "fa_class_id"
    | "fa_location_id"
    | "acquisition_date"
    | "disposed"
    | "disposal_date"
  >;
}

const f = (code: string) => `${book(code)}/assets`;
const once = () => crypto.randomUUID();

export const assetsApi = {
  assetsPage: (code: string, query: Query) => requestPage<FaAsset>(`${f(code)}/assets`, { query }),
  entriesPage: (code: string, query: Query) =>
    requestPage<FaEntries, FaEntries>(`${f(code)}/entries`, { query, rows: (body) => [body] }),
  asset: (code: string, id: number) => request<FaAssetCards>(`${f(code)}/assets/${id}`),
  updateAsset: (code: string, id: number, body: UpdateFaAssetReq) =>
    request<FaAssetCards>(`${f(code)}/assets/${id}`, { method: "PUT", body }),
  deleteAsset: (code: string, id: number) => request<FaAsset>(`${f(code)}/assets/${id}`, { method: "DELETE" }),
  reverseTransaction: (code: string, entryNo: number, body: { posting_date: string | null }) =>
    request<FaTransactionReversal>(`${f(code)}/entries/${entryNo}/reverse-transaction`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  assets: (code: string) => request<FaAsset[]>(`${f(code)}/assets`),
  createAsset: (code: string, body: { document_no?: string; name: string; budgeted_asset?: boolean }) =>
    request<FaAsset>(`${f(code)}/assets`, {
      method: "POST",
      body: { budgeted_asset: false, ...body },
      idempotencyKey: once(),
    }),
  copyAsset: (code: string, id: number, document_no: string) =>
    request<FaAsset>(`${f(code)}/assets/${id}/copy`, {
      method: "POST",
      body: { document_no },
      idempotencyKey: once(),
    }),
  appreciation: (code: string, body: BookAdjustmentReq) =>
    request<FaBookEntry>(`${f(code)}/appreciation`, { method: "POST", body, idempotencyKey: once() }),
  writeDown: (code: string, body: BookAdjustmentReq) =>
    request<FaBookEntry>(`${f(code)}/write-down`, { method: "POST", body, idempotencyKey: once() }),
  setup: (code: string) => request<FaSetup>(`${f(code)}/setup`),
  setSetup: (code: string, body: FaSetup) =>
    request<FaSetup>(`${f(code)}/setup`, { method: "PUT", body, idempotencyKey: once() }),
  deprBook: (code: string, id: number) => request<DepreciationBook>(`${f(code)}/depr-books/${id}`),
  updateDeprBook: (code: string, id: number, body: DepreciationBook) =>
    request<DepreciationBook>(`${f(code)}/depr-books/${id}`, { method: "PUT", body }),
  deprBooks: (code: string) => request<DeprBookSummary[]>(`${f(code)}/depr-books`),
  copyDeprBook: (
    code: string,
    body: {
      from_book: number;
      to_book: number;
      asset_filter: number | null;
      starting_date: string;
      ending_date: string;
      copy_acquisition_cost: boolean;
      copy_depreciation: boolean;
      document_no: string;
      reason: string | null;
      description: string;
    },
  ) => request<unknown[]>(`${f(code)}/depr-book-copies`, { method: "POST", body, idempotencyKey: once() }),
  createDeprBook: (code: string, body: Record<string, unknown>) =>
    request<DeprBookSummary>(`${f(code)}/depr-books`, { method: "POST", body, idempotencyKey: once() }),
  classes: (code: string) => request<FaClass[]>(`${f(code)}/classes`),
  createClass: (code: string, body: FaClass) =>
    request<FaClass>(`${f(code)}/classes`, { method: "POST", body, idempotencyKey: once() }),
  subclasses: (code: string) => request<FaSubclass[]>(`${f(code)}/subclasses`),
  locations: (code: string) => request<FaLocation[]>(`${f(code)}/locations`),
  updatePostingGroup: (code: string, id: number, body: FaPostingGroup) =>
    request<FaPostingGroup>(`${f(code)}/posting-groups/${id}`, { method: "PUT", body }),
  renameClass: (code: string, id: number, document_no: string) =>
    request<FaClass>(`${f(code)}/classes/${id}`, { method: "PUT", body: { document_no } }),
  deleteClass: (code: string, id: number) => request<FaClass>(`${f(code)}/classes/${id}`, { method: "DELETE" }),
  deletePostingGroup: (code: string, id: number) =>
    request<FaPostingGroup>(`${f(code)}/posting-groups/${id}`, { method: "DELETE" }),
  postingGroups: (code: string) => request<FaPostingGroup[]>(`${f(code)}/posting-groups`),
  createPostingGroup: (code: string, body: Record<string, unknown>) =>
    request<FaPostingGroup>(`${f(code)}/posting-groups`, { method: "POST", body, idempotencyKey: once() }),
  bookCards: (code: string, q: { asset?: string; book?: string } = {}) =>
    request<AssetDeprBook[]>(`${f(code)}/book-cards`, { query: q }),
  setUpCard: (code: string, assetId: number, bookId: number, body: SetUpCardReq) =>
    request<AssetDeprBook>(`${f(code)}/book-cards/${assetId}/books/${bookId}`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  acquire: (code: string, body: AcquisitionReq) =>
    request<{ acquisition_entry: FaBookEntry }>(`${f(code)}/acquisitions`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  runDepreciation: (
    code: string,
    body: {
      book_id: number;
      posting_date: string;
      asset_filter: number | null;
      document_no: string;
      reason: string | null;
      dimensions: [string, string][];
      description: string;
    },
  ) =>
    request<DepreciationBatchResult>(`${f(code)}/depreciation/run`, { method: "POST", body, idempotencyKey: once() }),
  dispose: (code: string, body: DisposeReq) =>
    request<DisposalResult>(`${f(code)}/dispose`, { method: "POST", body, idempotencyKey: once() }),
  disposeFromSale: (code: string, body: DisposeFromSaleReq) =>
    request<DisposalResult>(`${f(code)}/dispose-from-sale`, { method: "POST", body, idempotencyKey: once() }),
  cancelEntry: (code: string, entryNo: number, body: { posting_date: string; reason: string | null }) =>
    request<FaBookEntry>(`${f(code)}/entries/${entryNo}/cancel`, { method: "POST", body, idempotencyKey: once() }),
  bookValue: (
    code: string,
    q: {
      from?: string;
      as_of?: string;
      book?: string;
      class?: string;
      location?: string;
      include_disposed?: "true" | "false";
    } = {},
  ) => request<BookValueReport>(`${f(code)}/reports/book-value`, { query: q }),
};
