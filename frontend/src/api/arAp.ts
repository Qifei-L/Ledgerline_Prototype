import { book, request, requestFile, requestPage, type Query } from "./client";
import type { components } from "./schema";
import type { GlEffects, GlTransactionId } from "./gl";

export type PaymentDirection = "receipt" | "payment";
export type VoucherStatus = "draft" | "posted" | "voided";
export type ReversalMode = "delete" | "reverse";

export interface PaymentApplicationTarget {
  target_entry_id: number;
  applied_foreign: string;
  payment_discount_foreign: string;
  payment_discount_tolerance_foreign: string;
  payment_tolerance_foreign: string;
}

export interface PaymentVoucherLine {
  line_no: number;
  party_kind: PartyKind;
  party_id: number;
  doc_type: CvDocType;
  amount: string;
  amount_base?: string | null;
  applies_to: PaymentApplicationTarget[];
  memo: string;
}

export interface PaymentVoucher {
  gl_tx?: GlTransactionId | null;
  withdrawn?: boolean;
  system_id: number;
  direction: PaymentDirection;
  status: VoucherStatus;
  document_no: string;
  external_document_no: string | null;
  posting_date: string;
  bank_account: number;
  currency: string;
  rates: Record<string, unknown>;
  description: string;
  lines: PaymentVoucherLine[];
  posted_cv_entry_ids: number[];
  posted_application_ids: number[];
  void_cv_entry_ids: number[];
  void_date: string | null;
  version: number;
  corrects?: number | null;
  correction_memo?: string;
}

export interface CreatePaymentVoucherReq {
  direction: PaymentDirection;
  document_no: string;
  external_document_no: string | null;
  posting_date: string;
  bank_account: number;
  currency: string;
  description: string;
  lines: PaymentVoucherLine[];
}

export interface ApplicationVoucherLine {
  line_no: number;
  applying_entry_id: number;
  target_entry_id: number;
  amount: string;
  memo: string;
}

export interface ApplicationVoucher {
  system_id: number;
  party_kind: PartyKind;
  party_id: number;
  status: VoucherStatus;
  document_no: string;
  posting_date: string;
  description: string;
  lines: ApplicationVoucherLine[];
  posted_application_ids: number[];
  void_date: string | null;
}

export interface CreateApplicationVoucherReq {
  party_kind: PartyKind;
  party_id: number;
  document_no: string;
  posting_date: string;
  description: string;
  lines: ApplicationVoucherLine[];
}

export type VoucherVoidPreview = components["schemas"]["VoucherVoidPreview"];

export interface SuggestedPaymentTarget {
  entry_id: number;
  document_no: string;
  due_date: string;
  discount_date: string | null;
  remaining_foreign: string;
  discount_foreign: string;
  net_pay_foreign: string;
  net_pay_base: string;
}

export interface SuggestedVendorPayment {
  vendor_id: number;
  currency: string;
  total_foreign: string;
  total_discount_foreign: string;
  total_base: string;
  targets: SuggestedPaymentTarget[];
}

export interface SuggestVendorPaymentsResult {
  suggestions: SuggestedVendorPayment[];
  skipped_later_posted: number;
  skipped_over_budget: number;
}

export type PartyKind = "customer" | "vendor";

export type ApplicationMethod = "manual" | "apply_to_oldest";

export interface Salesperson {
  code: string;
  name: string;
  email: string | null;
  phone_no: string | null;
  blocked: boolean;
}

export interface PutSalespersonReq {
  code: string;
  name?: string | null;
  email?: string | null;
  phone_no?: string | null;
  blocked?: boolean | null;
}

export interface TermsRef {
  system_id: number;
  document_no: string;
  description: string;
}

export interface PartyPeriodTotals {
  from: string;
  to: string;
  posted_invoices: number;
  posted_credit_memos: number;
  invoices_lcy: string;
  credit_memos_lcy: string;
  total_lcy: string;
  invoice_discounts_lcy: string;
  costs_lcy: string | null;
  profit_lcy: string | null;
  profit_pct: string | null;
  payments_lcy: string;
  refunds_lcy: string;
}

export interface PartyBalanceRow {
  party_id: number;
  balance_lcy: string;
  balance_due_lcy: string;
  overdue_lcy: string;
  overdue_invoices_lcy: string;
}

export interface PartyStatisticsResp {
  party_id: number;
  party_kind: PartyKind;
  party_no: string;
  as_of: string;
  first_entry_date: string | null;
  last_invoice_date: string | null;
  days_since_last_invoice: number | null;
  balance_lcy: string;
  balance_due_lcy: string;
  overdue_lcy: string;
  overdue_invoices: number;
  outstanding_invoices_lcy: string;
  outstanding_invoices: number;
  outstanding_credit_memos_lcy: string;
  last_payment_date: string | null;
  last_payment_lcy: string | null;
  avg_days_past_due: number | null;
  invoices_paid_on_time: number;
  invoices_paid_late: number;
  paid_on_time_pct: string | null;
  paid_late_pct: string | null;
  aging_labels: string[];
  aging_lcy: string[];
  this_year: PartyPeriodTotals;
  last_year: PartyPeriodTotals;
}

export interface Party {
  system_id: number;
  document_no: string;
  kind: PartyKind;
  name: string;
  local_name?: string | null;
  posting_group_id: number;
  business_group: string | null;
  default_currency: string | null;
  default_payment_method?: number | null;
  over_receipt_code?: string | null;
  payment_terms_days: number;
  credit_limit: string | null;
  tax_id?: string | null;
  vat_registration_no?: string | null;
  tax_branch_code?: string | null;
  address?: string | null;
  local_address?: string | null;
  address_parts?: Record<string, string>;
  local_address_parts?: Record<string, string>;
  city?: string | null;
  country?: string | null;
  phone_no?: string | null;
  email?: string | null;
  name_2?: string | null;
  contact?: string | null;
  mobile_phone_no?: string | null;
  home_page?: string | null;
  language_code?: string | null;
  salesperson_code?: string | null;
  vat_bus_posting_group?: string | null;
  prices_including_vat?: boolean | null;
  application_method?: ApplicationMethod | null;
  reminder_terms_id?: number | null;
  fin_charge_terms_id?: number | null;
  payment_terms_id?: number | null;
  address_line1?: string | null;
  address_line2?: string | null;
  dependent_locality?: string | null;
  locality?: string | null;
  admin_area?: string | null;
  postal_code?: string | null;
  local_language?: string | null;
  blocked: boolean;
  version: number;
}

export interface CreatePartyReq {
  code: string;
  kind: PartyKind;
  name: string;
  local_name?: string | null;
  posting_group: string;
  business_group: string | null;
  default_currency: string | null;
  default_payment_method?: number | null;
  over_receipt_code?: string | null;
  payment_terms_days: number;
  credit_limit: string | null;
  tax_id?: string | null;
  vat_registration_no?: string | null;
  tax_branch_code?: string | null;
  address?: string | null;
  local_address?: string | null;
  address_parts?: Record<string, string>;
  local_address_parts?: Record<string, string>;
  city?: string | null;
  country?: string | null;
  phone_no?: string | null;
  email?: string | null;
  name_2?: string | null;
  contact?: string | null;
  mobile_phone_no?: string | null;
  home_page?: string | null;
  language_code?: string | null;
  salesperson_code?: string | null;
  vat_bus_posting_group?: string | null;
  prices_including_vat?: boolean | null;
  application_method?: ApplicationMethod | null;
  reminder_terms_id?: number | null;
  fin_charge_terms_id?: number | null;
  payment_terms_id?: number | null;
  address_line1?: string | null;
  address_line2?: string | null;
  dependent_locality?: string | null;
  locality?: string | null;
  admin_area?: string | null;
  postal_code?: string | null;
  blocked: boolean;
}

export interface UpdatePartyReq {
  document_no: string | null;
  name: string;
  local_name?: string | null;
  posting_group_id: number;
  business_group: string | null;
  default_currency: string | null;
  default_payment_method?: number | null;
  over_receipt_code?: string | null;
  payment_terms_days: number;
  credit_limit: string | null;
  tax_id?: string | null;
  vat_registration_no?: string | null;
  tax_branch_code?: string | null;
  address?: string | null;
  local_address?: string | null;
  address_parts?: Record<string, string>;
  local_address_parts?: Record<string, string>;
  city?: string | null;
  country?: string | null;
  phone_no?: string | null;
  email?: string | null;
  name_2?: string | null;
  contact?: string | null;
  mobile_phone_no?: string | null;
  home_page?: string | null;
  language_code?: string | null;
  salesperson_code?: string | null;
  vat_bus_posting_group?: string | null;
  prices_including_vat?: boolean | null;
  application_method?: ApplicationMethod | null;
  reminder_terms_id?: number | null;
  fin_charge_terms_id?: number | null;
  payment_terms_id?: number | null;
  address_line1?: string | null;
  address_line2?: string | null;
  dependent_locality?: string | null;
  locality?: string | null;
  admin_area?: string | null;
  postal_code?: string | null;
  blocked: boolean;
  expected_version: number | null;
}

export interface PostingGroup {
  system_id: number;
  document_no: string;
  kind: PartyKind;
  description: string;
  control_account: number;
  payment_disc_debit_account: number | null;
  payment_disc_credit_account: number | null;
  payment_tolerance_debit_account: number | null;
  payment_tolerance_credit_account: number | null;
  rounding_account: number | null;
  service_charge_account: number | null;
  interest_account: number | null;
  additional_fee_account: number | null;
  payment_disc_tolerance_debit_account?: number | null;
  payment_disc_tolerance_credit_account?: number | null;
  curr_appln_rounding_debit_account?: number | null;
  curr_appln_rounding_credit_account?: number | null;
}

export type PostingGroupInput = Omit<PostingGroup, "system_id"> & { system_id?: number | null };

export interface AltPostingGroup {
  kind: PartyKind;
  primary_id: number;
  alternative_id: number;
}

export type CvDocType = "payment" | "invoice" | "credit_memo" | "finance_charge_memo" | "reminder" | "refund";

export interface Money {
  amount: string;
  currency: string;
}

export interface CvEntry {
  system_id: number;
  party_kind: PartyKind;
  party_id: number;
  control_account: number;
  doc_type: CvDocType | null;
  document_no: string;
  posting_date: string;
  document_date: string;
  due_date: string | null;
  side: "debit" | "credit";
  original_foreign: Money;
  original_base: Money;
  original_parallel: Record<string, string>;
  remaining_foreign: string;
  remaining_base: string;
  remaining_parallel: Record<string, string>;
  rates: Record<string, unknown>;
  gl_tx: { kernel: number } | { parallel_only: number } | null;
  reversed_by: number | null;
  reverses: number | null;
  memo: string;
  external_document_no?: string | null;
  closed_at_date?: string | null;
}

export interface CvEntriesQuery {
  kind?: PartyKind;
  party_id?: number;
  doc_type?: CvDocType;
  currency?: string;
  to?: string;
  open?: boolean;
}

const a = (code: string, kind: PartyKind) => `${book(code)}/${kind === "vendor" ? "vendors" : "customers"}`;

export const arApApi = {
  partiesPage: (code: string, kind: PartyKind, query: Query) => requestPage<Party>(`${a(code, kind)}/parties`, { query }),
  entriesPage: (code: string, kind: PartyKind, query: Query) => requestPage<CvEntry>(`${a(code, kind)}/entries`, { query }),
  paymentVouchersPage: (code: string, kind: PartyKind, query: Query) =>
    requestPage<PaymentVoucher>(`${a(code, kind)}/payment-vouchers`, { query }),
  appVouchersPage: (code: string, kind: PartyKind, query: Query) =>
    requestPage<ApplicationVoucher>(`${a(code, kind)}/application-vouchers`, { query }),
  allParties: (code: string) =>
    Promise.all([arApApi.parties(code, "customer"), arApApi.parties(code, "vendor")]).then(([c, v]) => [...c, ...v]),
  parties: (code: string, kind: PartyKind) => request<Party[]>(`${a(code, kind)}/parties`, { query: { kind } }),
  party: (code: string, kind: PartyKind, id: number) => request<Party>(`${a(code, kind)}/parties/${id}`),
  createParty: (code: string, kind: PartyKind, body: CreatePartyReq) => request<Party>(`${a(code, kind)}/parties`, { method: "POST", body }),
  updateParty: (code: string, kind: PartyKind, id: number, body: UpdatePartyReq) =>
    request<Party>(`${a(code, kind)}/parties/${id}`, { method: "PUT", body }),
  deleteParty: (code: string, kind: PartyKind, id: number) =>
    request<{ id: number; code: string; deleted: boolean }>(`${a(code, kind)}/parties/${id}`, { method: "DELETE" }),
  postingGroups: (code: string, kind: PartyKind) => request<PostingGroup[]>(`${a(code, kind)}/posting-groups`),
  salespeople: (code: string) => request<Salesperson[]>(`${a(code, "customer")}/salespeople`),
  putSalesperson: (code: string, body: PutSalespersonReq) =>
    request<Salesperson>(`${a(code, "customer")}/salespeople`, { method: "PUT", body }),
  deleteSalesperson: (code: string, sp: string) =>
    request<{ code: string; deleted: boolean }>(`${a(code, "customer")}/salespeople/${encodeURIComponent(sp)}`, { method: "DELETE" }),
  reminderTerms: (code: string) => request<TermsRef[]>(`${a(code, "customer")}/reminder-terms`),
  finChargeTerms: (code: string) => request<TermsRef[]>(`${a(code, "customer")}/finance-charge-terms`),
  partyBalances: (code: string, q: { kind: PartyKind; party_id?: number; as_of?: string }) =>
    request<PartyBalanceRow[]>(`${a(code, q.kind)}/party-balances`, { query: q }),
  partyStatistics: (code: string, kind: PartyKind, id: number, q: { as_of?: string } = {}) =>
    request<PartyStatisticsResp>(`${a(code, kind)}/parties/${id}/statistics`, { query: q }),
  paymentMethods: (code: string) => request<PaymentMethod[]>(`${book(code)}/bank/payment-methods`),
  altPostingGroups: (code: string, kind: PartyKind) =>
    request<AltPostingGroup[]>(`${a(code, kind)}/alt-posting-groups`, { query: { kind } }),
  addAltPostingGroup: (code: string, kind: PartyKind, body: AltPostingGroup) =>
    request<AltPostingGroup>(`${a(code, kind)}/alt-posting-groups`, { method: "POST", body }),
  removeAltPostingGroup: (code: string, kind: PartyKind, body: AltPostingGroup) =>
    request<unknown>(`${a(code, kind)}/alt-posting-groups`, {
      method: "DELETE",
      query: { kind: body.kind, primary_id: String(body.primary_id), alternative_id: String(body.alternative_id) },
    }),
  createPostingGroup: (code: string, kind: PartyKind, body: PostingGroupInput) =>
    request<PostingGroup>(`${a(code, kind)}/posting-groups`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  updatePostingGroup: (code: string, kind: PartyKind, id: number, body: PostingGroupInput) =>
    request<PostingGroup>(`${a(code, kind)}/posting-groups/${id}`, { method: "PUT", body }),
  deletePostingGroup: (code: string, kind: PartyKind, id: number) =>
    request<{ id: number; code: string; deleted: boolean }>(`${a(code, kind)}/posting-groups/${id}`, { method: "DELETE" }),
  entries: (code: string, kind: PartyKind, q: CvEntriesQuery = {}) =>
    request<CvEntry[]>(`${a(code, kind)}/entries`, {
      query: { ...q, open: q.open === undefined ? undefined : String(q.open) },
    }),
  applications: (code: string, kind: PartyKind, q: { kind?: PartyKind; party_id?: number; entry_id?: number; active?: boolean } = {}) =>
    request<ApplicationRecord[]>(`${a(code, kind)}/applications`, {
      query: { ...q, active: q.active === undefined ? undefined : String(q.active) },
    }),
  apply: (code: string, kind: PartyKind, body: ApplyEntriesReq) =>
    request<ApplicationRecord>(`${a(code, kind)}/apply`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  unapply: (code: string, kind: PartyKind, body: { application_id: number; unapply_date: string }) =>
    request<ApplicationRecord>(`${a(code, kind)}/unapply`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  reverseEntry: (code: string, kind: PartyKind, entryNo: number, body: { reversal_date: string; memo: string }) =>
    request<CvEntry>(`${a(code, kind)}/entries/${entryNo}/reverse`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  paymentVouchers: (code: string, kind: PartyKind, q: { direction?: PaymentDirection; status?: VoucherStatus } = {}) =>
    request<PaymentVoucher[]>(`${a(code, kind)}/payment-vouchers`, { query: { ...q, hide_withdrawn: "false" } }),
  paymentVoucher: (code: string, kind: PartyKind, id: number) =>
    request<PaymentVoucher>(`${a(code, kind)}/payment-vouchers/${id}`),
  createPaymentVoucher: (code: string, kind: PartyKind, body: CreatePaymentVoucherReq) =>
    request<PaymentVoucher>(`${a(code, kind)}/payment-vouchers`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  updatePaymentVoucher: (code: string, kind: PartyKind, id: number, body: CreatePaymentVoucherReq & { expected_version?: number | null }) =>
    request<PaymentVoucher>(`${a(code, kind)}/payment-vouchers/${id}`, { method: "PUT", body }),
  deletePaymentVoucher: (code: string, kind: PartyKind, id: number) =>
    request<{ id: number; deleted: boolean }>(`${a(code, kind)}/payment-vouchers/${id}`, { method: "DELETE" }),
  postPaymentVoucher: (code: string, kind: PartyKind, id: number, reason?: string | null) =>
    request<PaymentVoucher>(`${a(code, kind)}/payment-vouchers/${id}/post`, {
      method: "POST",
      body: reason ? { reason } : {},
      idempotencyKey: crypto.randomUUID(),
    }),
  previewPostPaymentVoucher: (code: string, kind: PartyKind, id: number) =>
    request<{ corrects: string | null; gl_effects: GlEffects }>(`${a(code, kind)}/payment-vouchers/${id}/post`),
  previewVoidPaymentVoucher: (code: string, kind: PartyKind, id: number, q: { date?: string; mode?: ReversalMode } = {}) =>
    request<VoucherVoidPreview>(`${a(code, kind)}/payment-vouchers/${id}/void`, { query: q }),
  voidPaymentVoucher: (code: string, kind: PartyKind, id: number, body: { void_date?: string | null; mode?: ReversalMode | null } = {}) =>
    request<PaymentVoucher>(`${a(code, kind)}/payment-vouchers/${id}/void`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  correctPaymentVoucher: (code: string, kind: PartyKind,
    id: number,
    body: {
      void_date?: string | null;
      new_document_no?: string | null;
      new_posting_date?: string | null;
      memo?: string | null;
    } = {},
  ) =>
    request<{ original: PaymentVoucher; draft: PaymentVoucher; notice?: string | null }>(`${a(code, kind)}/payment-vouchers/${id}/correct`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  receiptPdf: (code: string, id: number, q?: { version_id?: number; lang?: string }) =>
    requestFile(`${book(code)}/reports/ar-ap/payment-vouchers/${id}/receipt/pdf`, q),
  receiptXlsx: (code: string, id: number, q?: { version_id?: number; lang?: string }) =>
    requestFile(`${book(code)}/reports/ar-ap/payment-vouchers/${id}/receipt/xlsx`, q),
  appVoucher: (code: string, kind: PartyKind, id: number) =>
    request<ApplicationVoucher>(`${a(code, kind)}/application-vouchers/${id}`),
  createAppVoucher: (code: string, kind: PartyKind, body: CreateApplicationVoucherReq) =>
    request<ApplicationVoucher>(`${a(code, kind)}/application-vouchers`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  updateAppVoucher: (code: string, kind: PartyKind, id: number, body: CreateApplicationVoucherReq) =>
    request<ApplicationVoucher>(`${a(code, kind)}/application-vouchers/${id}`, { method: "PUT", body }),
  deleteAppVoucher: (code: string, kind: PartyKind, id: number) =>
    request<{ id: number; deleted: boolean }>(`${a(code, kind)}/application-vouchers/${id}`, { method: "DELETE" }),
  postAppVoucher: (code: string, kind: PartyKind, id: number, reason?: string | null) =>
    request<ApplicationVoucher>(`${a(code, kind)}/application-vouchers/${id}/post`, {
      method: "POST",
      body: reason ? { reason } : {},
      idempotencyKey: crypto.randomUUID(),
    }),
  previewVoidAppVoucher: (code: string, kind: PartyKind, id: number, q: { date?: string; mode?: ReversalMode } = {}) =>
    request<VoucherVoidPreview>(`${a(code, kind)}/application-vouchers/${id}/void`, { query: q }),
  voidAppVoucher: (code: string, kind: PartyKind, id: number, body: { void_date?: string | null; mode?: ReversalMode | null } = {}) =>
    request<ApplicationVoucher>(`${a(code, kind)}/application-vouchers/${id}/void`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  suggestVendorPayments: (
    code: string,
    body: {
      posting_date: string;
      last_payment_date: string;
      find_payment_discounts: boolean;
      available_amount_base?: string | null;
      currency_filter?: string | null;
      vendor_filter?: number[] | null;
      vendor_terms?: Record<string, number>;
      summarize_per_vendor: boolean;
    },
  ) =>
    request<SuggestVendorPaymentsResult>(`${a(code, "vendor")}/payment-journal/suggest`, {
      method: "POST",
      body: { vendor_terms: {}, ...body },
    }),
  postPaymentJournal: (code: string, kind: PartyKind, body: Record<string, unknown>) =>
    request<unknown>(`${a(code, kind)}/payment-journal/post`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
};

export interface ApplicationRecord {
  system_id: number;
  posting_date: string;
  party_kind: PartyKind;
  party_id: number;
  target_entry_id: number;
  applying_entry_id: number;
  currency: string;
  applied_foreign: string;
  target_base: string;
  applying_base: string;
  realized_fx_diff: string;
  fx_gl_tx: { kernel: number } | { parallel_only: number } | null;
  state: { status: "active" } | { status: "unapplied"; [k: string]: unknown };
}

export interface ApplyEntriesReq {
  posting_date: string;
  target_entry_id: number;
  applying_entry_id: number;
  applied_foreign: string;
  document_no: string;
  reason: string | null;
  description: string;
}

export interface PaymentMethod {
  system_id: number;
  document_no: string;
  description: string;
}
