import { book, request, requestPage, type Query } from "./client";
import type { components } from "./schema";

export type GlReversalPreview = components["schemas"]["GlReversalPreview"];
export type GlCorrectionOutcome = components["schemas"]["GlCorrectionOutcome"];
export type RateService = components["schemas"]["RateServiceResp"];
export type SyncRatesResp = components["schemas"]["SyncRatesResp"];
export type DefaultDimensionEntry = components["schemas"]["DefaultDimensionEntryResp"];
export type ValuePosting = components["schemas"]["ValuePostingSchema"];
export type DimensionCombinationRule = components["schemas"]["DimensionCombinationRuleResp"];

export interface FindEntriesFilter {
  doc?: string;
  external_document_no?: string;
  tx_no?: number;
  date?: string;
}

export interface FindEntriesResult {
  total_count: number;
  truncated: boolean;
  counts: Record<string, number>;
  gl_entries: GlLine[];
  ar_ap_entries: Record<string, unknown>[];
  bank_entries: Record<string, unknown>[];
  item_entries: Record<string, unknown>[];
  vat_entries: Record<string, unknown>[];
  fa_entries: Record<string, unknown>[];
  value_entries: Record<string, unknown>[];
  detailed_cv_entries: Record<string, unknown>[];
  wht_entries: Record<string, unknown>[];
  project_entries: Record<string, unknown>[];
  service_entries: Record<string, unknown>[];
  capacity_entries: Record<string, unknown>[];
  posted_trade_documents: {
    posted_no: number;
    side: string;
    kind: string;
    party_id: number;
    document_no: string;
    external_document_no: string | null;
    posting_date: string;
    due_date: string;
    currency: string;
    total_net: string;
    total_vat: string;
    total_gross: string;
    total_wht: string;
    gl_tx_no: number;
  }[];
}

export interface FxValuationTx {
  id: GlTransactionId;
  date: GlDate;
  header: DocumentHeader;
  description?: string;
  lines?: GlLine[];
}


export type AccountClass = "asset" | "liability" | "equity" | "revenue" | "expense";
export type AccountKind = "heading" | "posting" | "total";
export type Valuation = "none" | "balance" | { open_items: { adjustment: number } };

export interface GlAccount {
  id: number;
  code: string;
  name: string;
  class: AccountClass;
  kind: AccountKind;
  blocked: boolean;
  direct_posting: boolean;
  only_currency: string | null;
  valuation: Valuation;
  balance: string;
  base_currency: string;
  has_entries: boolean;
  category_id: number | null;
  category_name: string | null;
  vat_prod_group?: string | null;
  gen_posting_type?: string | null;
  vat_bus_group?: string | null;
  version: number;
}

export interface CreateAccountReq {
  code: string;
  name: string;
  class: AccountClass;
  kind: null;
  direct_posting: boolean;
  only_currency: string | null;
  valuation: null;
  category_id: number | null;
}

export interface CreateAccountResp {
  id: number;
  code: string;
  name: string;
}

export interface UpdateAccountReq {
  code: string;
  name: string;
  blocked: boolean;
  direct_posting: boolean;
  only_currency: string | null;
  valuation: Valuation;
  category_id: number | null;
  class?: string;
  kind?: string;
  vat_prod_group?: string;
  gen_posting_type?: string;
  vat_bus_group?: string;
  expected_version: number | null;
}

export interface GlCategory {
  id: number;
  root: string | null;
  under: number | null;
  sequence: number;
  description: string;
  cash_flow: string | null;
  other_income_expense: boolean;
  system_generated: boolean;
}

export interface Currencies {
  base_currency: string;
  base_scale: number;
  currencies: ForeignCurrency[];
}

export interface ForeignCurrency {
  code: string;
  scale: number;
  realized_gain_account_id?: number | null;
  realized_loss_account_id?: number | null;
  unrealized_gain_account_id?: number | null;
  unrealized_loss_account_id?: number | null;
  appln_rounding_precision?: string;
  max_vat_difference?: string;
}


export interface DimensionValue {
  name: string;
  blocked: boolean;
  used: boolean;
}

export interface Dimension {
  code: string;
  name: string;
  blocked: boolean;
  used: boolean;
  values: Record<string, DimensionValue>;
}

export interface ParallelCurrency {
  slot: number;
  currency: string;
  decimals: number;
  rounding: string;
  source: string;
  date: string;
  rounding_gain_account_id: number | null;
  rounding_loss_account_id: number | null;
  reporting: boolean;
}

export interface ReportingCurrencyStatus {
  base_currency: string;
  reporting_currency: string | null;
  active: boolean;
  problem: string | null;
  missing_rates: { currency: string; date: string }[];
}

export interface ParallelCurrencies {
  base_currency: string;
  reporting: ReportingCurrencyStatus;
  parallel: ParallelCurrency[];
}



export type GlTransactionId = { kernel: number } | { parallel_only: number };

export interface GlDate {
  date: string;
  closing: boolean;
}

export interface DocumentHeader {
  source_code: string;
  document_type: string;
  document_no: string;
  external_document_no: string | null;
  reason: string | null;
  user: string;
}

export interface GlLine {
  transaction: GlTransactionId;
  date: GlDate;
  kind: string;
  reversal: boolean;
  header: DocumentHeader;
  facts: { source: unknown; system_created: boolean; dimensions: [string, string][] };
  account: number;
  currency: string;
  transaction_amount: string;
  base: string;
  parallel?: Record<string, string>;
  correction?: boolean;
  entry_no?: number | null;
  reversed?: boolean;
  reversed_by_entry_no?: number | null;
  reversed_entry_no?: number | null;
}

export interface PostedVoucherSummary {
  id: GlTransactionId;
  date: GlDate;
  kind: string;
  header: DocumentHeader;
  description: string;
  reverses: GlTransactionId | null;
  reversed_by: GlTransactionId | null;
}

export interface PostedVoucherRow extends PostedVoucherSummary {
  amount: string;
}

export interface PostedVoucher extends PostedVoucherSummary {
  lines: GlLine[];
}

export interface ReverseVoucherResp {
  original: GlTransactionId;
  reversal: GlTransactionId;
  reversal_date: string;
}


export interface VoucherDraftLine {
  line_no: number;
  account_type: string;
  account_id: number | null;
  description: string;
  debit: string;
  credit: string;
  gen_posting_type?: string | null;
  vat_bus_group?: string | null;
  vat_prod_group?: string | null;
}

export interface VoucherDraft {
  id: number;
  document_no: string;
  posting_date: string;
  description: string;
  lines: VoucherDraftLine[];
  next_line_no: number;
  version: number;
  vat_date?: string | null;
}

export interface SaveVoucherDraftReq {
  document_no: string;
  posting_date: string;
  description: string;
  lines: VoucherDraftLine[];
  vat_date?: string | null;
  expected_version: number | null;
}

export interface VoucherDraftHeader {
  document_no: string;
  posting_date: string;
  description: string;
  vat_date?: string | null;
}

export interface DraftRejection {
  line_no: number | null;
  message: string;
}

export interface PatchVoucherDraftReq {
  header?: VoucherDraftHeader;
  upsert: VoucherDraftLine[];
  delete: number[];
  expected_version: number;
}

export interface VoucherDraftPatchResult {
  id: number;
  version: number;
  document_no: string;
  next_line_no: number;
  rejected: DraftRejection[];
}

export interface PostVoucherDraftResp {
  draft_id: number;
  document_no: string;
  transaction_id: string;
  line_count: number;
}


export interface VoucherLineReq {
  account_code: string;
  side: "debit" | "credit";
  amount: string;
  currency: string | null;
  memo: string;
  dimensions: [string, string][];
}

export interface PostVoucherReq {
  posting_date: string;
  document_date: string | null;
  document_no: string;
  external_document_no: string | null;
  source_code: string | null;
  description: string;
  lines: VoucherLineReq[];
}

export interface GlLineEffect {
  transaction: GlTransactionId;
  date: GlDate;
  document_no: string;
  account: number;
  account_code: string;
  account_name: string;
  currency: string;
  transaction_amount: string;
  debit: string;
  credit: string;
  parallel: Record<string, string>;
}

export interface GlEffects {
  transactions: GlTransactionId[];
  lines: GlLineEffect[];
  total_debit: string;
  total_credit: string;
}

export interface UnappliedApplication {
  application_id: number;
  applied_on: string;
  unapply_date: string;
  target_document_no: string;
  applying_document_no: string;
  amount: string;
  currency: string;
}

export interface DeletePostedPreview {
  original: GlTransactionId;
  document_no: string;
  original_date: string;
  effective_date: string;
  default_date: string;
  suggested_document_no: string;
  blockers: string[];
  gl_effects: GlEffects | null;
  vat_entry_count: number;
  error: string | null;
  unapplied: UnappliedApplication[];
}

export interface DeletePostedResp {
  original: GlTransactionId;
  original_document_no: string;
  reversal: GlTransactionId;
  reversal_document_no: string;
  reversal_date: string;
}


const gl = (code: string) => `${book(code)}/gl`;

export interface DimChange {
  dimension: string;
  value: string | null;
}

export interface DimCorrectionReq {
  entry_nos: number[];
  changes: DimChange[];
  description: string;
}

export interface DimCorrectionEntry {
  entry_no: number;
  account_id: number;
  posting_date: string;
  document_no: string;
  before: [string, string][];
  after: [string, string][];
  error: string | null;
}

export interface DimCorrectionPreview {
  entries: DimCorrectionEntry[];
  errors: number;
}

export interface DimCorrection {
  correction_id: number;
  description: string;
  user_id: string;
  corrected_at: string;
  entry_count: number;
  changes: DimChange[];
}

export interface DimCorrectionDetail extends DimCorrection {
  entries: { entry_no: number; dimension: string; old_value: string | null; new_value: string | null }[];
}

export const glApi = {
  vouchersPage: (code: string, query: Query) => requestPage<PostedVoucherRow>(`${gl(code)}/vouchers`, { query }),
  entriesPage: (code: string, query: Query) => requestPage<GlLine>(`${gl(code)}/entries`, { query }),
  draftsPage: (code: string, query: Query) => requestPage<VoucherDraft>(`${gl(code)}/vouchers/drafts`, { query }),
  previewDimCorrection: (code: string, body: DimCorrectionReq) =>
    request<DimCorrectionPreview>(`${gl(code)}/dimension-corrections/preview`, { method: "POST", body }),
  correctDimensions: (code: string, body: DimCorrectionReq) =>
    request<DimCorrectionDetail>(`${gl(code)}/dimension-corrections`, { method: "POST", body }),
  dimCorrections: (code: string) => request<DimCorrection[]>(`${gl(code)}/dimension-corrections`),
  dimCorrection: (code: string, id: number) => request<DimCorrectionDetail>(`${gl(code)}/dimension-corrections/${id}`),
  accounts: (code: string) => request<GlAccount[]>(`${gl(code)}/accounts`),
  account: (code: string, id: number) => request<GlAccount>(`${gl(code)}/accounts/${id}`),
  createAccount: (code: string, body: CreateAccountReq, idempotencyKey: string) =>
    request<CreateAccountResp>(`${gl(code)}/accounts`, { method: "POST", body, idempotencyKey }),
  deleteAccount: (code: string, id: number) =>
    request<{ id: number; deleted: boolean }>(`${gl(code)}/accounts/${id}`, { method: "DELETE" }),
  updateAccount: (code: string, id: number, body: UpdateAccountReq) =>
    request<GlAccount>(`${gl(code)}/accounts/${id}`, { method: "PUT", body }),
  categories: (code: string) => request<GlCategory[]>(`${gl(code)}/categories`),
  currencies: (code: string) => request<Currencies>(`${gl(code)}/currencies`),
  deleteCurrency: (code: string, currency: string) =>
    request<{ code: string; deleted: boolean; rates_deleted: number }>(
      `${gl(code)}/currencies/${encodeURIComponent(currency)}`,
      { method: "DELETE" },
    ),
  deletePostingSetupRow: (code: string, businessGroup: string | null, productGroup: string) =>
    request<unknown>(`${gl(code)}/posting-setup/rows`, {
      method: "DELETE",
      query: { business_group: businessGroup ?? undefined, product_group: productGroup },
    }),
  dimensions: (code: string) => request<Dimension[]>(`${gl(code)}/dimensions`),
  parallelCurrencies: (code: string) => request<ParallelCurrencies>(`${gl(code)}/parallel-currencies`),
  reportingCurrency: (code: string) => request<ReportingCurrencyStatus>(`${gl(code)}/reporting-currency`),
  setReportingCurrency: (code: string, currency: string) =>
    request<ReportingCurrencyStatus>(`${gl(code)}/reporting-currency`, { method: "PUT", body: { currency } }),
  activateReportingCurrency: (code: string) =>
    request<ReportingCurrencyStatus>(`${gl(code)}/reporting-currency/activate`, { method: "POST" }),

  voucher: (code: string, tx: string) => request<PostedVoucher>(`${gl(code)}/vouchers/${encodeURIComponent(tx)}`),
  deletePostedPreview: (code: string, tx: string) =>
    request<DeletePostedPreview>(`${gl(code)}/transactions/${encodeURIComponent(tx)}/delete-preview`),
  deletePosted: (code: string, tx: string) =>
    request<DeletePostedResp>(`${gl(code)}/transactions/${encodeURIComponent(tx)}`, {
      method: "DELETE",
      idempotencyKey: crypto.randomUUID(),
    }),
  previewReverseVoucher: (code: string, tx: string, q?: { date?: string; mode?: "delete" | "reverse" }) =>
    request<GlReversalPreview>(`${gl(code)}/vouchers/${encodeURIComponent(tx)}/reverse`, { query: q }),
  reverseVoucher: (code: string, tx: string, reversalDate?: string, mode?: "delete" | "reverse") =>
    request<ReverseVoucherResp>(`${gl(code)}/vouchers/${encodeURIComponent(tx)}/reverse`, {
      method: "POST",
      body: {
        ...(reversalDate ? { reversal_date: reversalDate } : {}),
        ...(mode ? { mode } : {}),
      },
      idempotencyKey: crypto.randomUUID(),
    }),
  correctVoucher: (code: string, tx: string, body?: { document_no?: string; posting_date?: string }) =>
    request<VoucherDraft>(`${gl(code)}/vouchers/${encodeURIComponent(tx)}/correct`, {
      method: "POST",
      body: body ?? {},
    }),
  postCorrectionDraft: (code: string, draftId: number, body?: { reversal_date?: string; reason?: string }) =>
    request<GlCorrectionOutcome>(`${gl(code)}/vouchers/drafts/${draftId}/correct`, {
      method: "POST",
      body: body ?? {},
      idempotencyKey: crypto.randomUUID(),
    }),

  findEntries: (code: string, q: FindEntriesFilter) =>
    request<FindEntriesResult>(`${gl(code)}/find-entries`, {
      query: {
        doc: q.doc || undefined,
        external_document_no: q.external_document_no || undefined,
        tx_no: q.tx_no,
        date: q.date || undefined,
      },
    }),

  rateAdjustments: (code: string) => request<FxValuationTx[]>(`${gl(code)}/rate-adjustments`),
  runRateAdjustment: (code: string, key_date: string) =>
    request<{ posted: unknown[] }>(`${gl(code)}/rate-adjustments`, {
      method: "POST",
      body: { key_date },
      idempotencyKey: crypto.randomUUID(),
    }),

  rateServices: (code: string) => request<RateService[]>(`${gl(code)}/rate-services`),
  updateRateService: (code: string, publisher: string, body: { enabled?: boolean; priority?: number; url?: string }) =>
    request<RateService>(`${gl(code)}/rate-services/${encodeURIComponent(publisher)}`, { method: "PUT", body }),
  resetRateServices: (code: string) =>
    request<RateService[]>(`${gl(code)}/rate-services/reset`, { method: "POST" }),
  syncRateServices: (code: string, body?: { from?: string; to?: string }) =>
    request<SyncRatesResp>(`${gl(code)}/rate-services/sync`, {
      method: "POST",
      body: body ?? {},
      idempotencyKey: crypto.randomUUID(),
    }),

  defaultDimensions: (code: string) => request<DefaultDimensionEntry[]>(`${gl(code)}/default-dimensions`),
  setDefaultDimensions: (
    code: string,
    owner: Record<string, unknown>,
    rules: { dimension: string; value: string | null; value_posting: ValuePosting }[],
  ) =>
    request<DefaultDimensionEntry[]>(`${gl(code)}/default-dimensions`, {
      method: "PUT",
      body: { owner, rules },
    }),

  dimensionCombinations: (code: string) => request<DimensionCombinationRule[]>(`${gl(code)}/dimension-combinations`),
  setDimensionCombinations: (code: string, rules: DimensionCombinationRule[]) =>
    request<DimensionCombinationRule[]>(`${gl(code)}/dimension-combinations`, {
      method: "PUT",
      body: { rules },
    }),

  createDraft: (code: string, postingDate?: string) =>
    request<VoucherDraft>(`${gl(code)}/vouchers/drafts`, {
      method: "POST",
      body: postingDate ? { posting_date: postingDate } : {},
    }),
  drafts: (code: string) => request<VoucherDraft[]>(`${gl(code)}/vouchers/drafts`),
  draft: (code: string, id: number) => request<VoucherDraft>(`${gl(code)}/vouchers/drafts/${id}`),
  saveDraft: (code: string, id: number, body: SaveVoucherDraftReq) =>
    request<VoucherDraft>(`${gl(code)}/vouchers/drafts/${id}`, { method: "PUT", body }),
  patchDraft: (code: string, id: number, body: PatchVoucherDraftReq) =>
    request<VoucherDraftPatchResult>(`${gl(code)}/vouchers/drafts/${id}`, { method: "PATCH", body }),
  deleteDraft: (code: string, id: number) =>
    request<{ id: number; deleted: boolean }>(`${gl(code)}/vouchers/drafts/${id}`, { method: "DELETE" }),
  previewVoucher: (code: string, body: PostVoucherReq) =>
    request<GlEffects>(`${gl(code)}/vouchers/preview`, { method: "POST", body }),
  previewDraft: (code: string, id: number) =>
    request<GlEffects>(`${gl(code)}/vouchers/drafts/${id}/preview`, { method: "POST" }),
  postDraft: (code: string, id: number) =>
    request<PostVoucherDraftResp>(`${gl(code)}/vouchers/drafts/${id}/post`, {
      method: "POST",
      idempotencyKey: crypto.randomUUID(),
    }),
};
