import type { CvDocType } from "./arAp";
import { book, request, requestFile, requestPage, type Query } from "./client";
import type { GlEffects, GlTransactionId, UnappliedApplication } from "./gl";
import type { RatePair } from "./setup";

export type TradeSide = "sales" | "purchase";
export type DocKind = "quote" | "order" | "invoice" | "credit_memo";
export type DocStatus = "draft" | "released" | "converted" | "posted" | "cancelled";

export interface ItemTarget {
  item: number;
  location: number;
  uom: string;
  gl_account?: number | null;
  lot_no: string | null;
  serial_no: string | null;
  expiration_date: string | null;
  return_cost: string | null;
  appl_from_item_entry?: number | null;
  appl_to_item_entry?: number | null;
}

export interface ChargeTarget {
  inbound_entry: number;
  amount_basis: string | null;
  weight_basis: string | null;
  volume_basis: string | null;
}

export interface ItemChargeTarget {
  charge_code: string | null;
  gl_account?: number | null;
  allocation_method: "equally" | "by_amount" | "by_quantity" | "by_weight" | "by_volume";
  targets: ChargeTarget[];
  run_adjust_cost: boolean;
}

export type FaLinePostingType = "acquisition_cost" | "maintenance" | "disposal";

export interface FixedAssetTarget {
  asset_id: number;
  book_id: number | null;
  posting_type: FaLinePostingType;
  maintenance_code: string | null;
  depr_until_fa_posting_date: boolean;
  depr_acquisition_cost: boolean;
  salvage_value: string | null;
  duplicate_in_depr_book: number | null;
  no_of_fa_cards: number | null;
}

export type LineTarget =
  | { gl_account: number }
  | { item: ItemTarget }
  | { item_charge: ItemChargeTarget }
  | { fixed_asset: FixedAssetTarget }
  | "comment";

export interface TradeLine {
  line_no: number;
  target: LineTarget;
  description: string;
  quantity: string;
  unit_price: string;
  discount_pct: string;
  vat_prod_group: string | null;
  invoice_discount_amount?: string | null;
  dimensions: [string, string][];
  allow_invoice_disc?: boolean;
  deferral_code?: string | null;
  return_reason_code?: string | null;
  description_2?: string | null;
  gross_weight?: string | null;
  net_weight?: string | null;
  unit_volume?: string | null;
  [key: string]: unknown;
}

export interface TradeDocExtra {
  bill_or_pay_party: number | null;
  posting_group_id: number | null;
  vat_bus_group: string | null;
  vat_date: string | null;
  order_date: string | null;
  payment_terms_id: number | null;
  payment_method_id: number | null;
  shipping_advice: string | null;
  shipping_agent_code: string | null;
  shipping_agent_service_code: string | null;
  shipment_date: string | null;
  planned_delivery_date: string | null;
  contact: string | null;
  phone: string | null;
  email: string | null;
  your_reference: string | null;
  applies_to_doc_type: CvDocType | null;
  applies_to_doc_no: string | null;
  salesperson_code?: string | null;
}

export interface TradeDocument {
  side: TradeSide;
  kind: DocKind;
  status: DocStatus;
  party: number;
  document_no: string;
  external_document_no: string | null;
  reason: string | null;
  user: string;
  posting_date: string;
  document_date: string;
  due_date: string;
  currency: string;
  prices_include_vat: boolean;
  rates: Record<string, RatePair>;
  dimensions: [string, string][];
  description: string;
  lines: TradeLine[];
  manual_invoice_discount?: string | null;
  [key: string]: unknown;
}

export interface TradeDocInput {
  side: TradeSide;
  kind: DocKind;
  party: number;
  document_no: string;
  external_document_no: string | null;
  reason: string | null;
  posting_date: string;
  document_date: string | null;
  due_date: string;
  currency: string;
  prices_include_vat: boolean;
  rates: Record<string, RatePair>;
  dimensions: [string, string][];
  description: string;
  lines: TradeLine[];
  manual_invoice_discount?: string | null;
  expected_version?: number | null;
  [key: string]: unknown;
}

export interface DraftRow {
  draft_no: number;
  document: TradeDocument;
  version?: number;
  total_net?: string | null;
  total_gross?: string | null;
}

export interface PostedTradeDoc {
  posted_no: number;
  source_draft: number | null;
  order?: number | null;
  side: TradeSide;
  kind: DocKind;
  party: number;
  document_no: string;
  posting_date: string;
  due_date: string;
  currency: string;
  total_net: string;
  total_vat: string;
  total_gross: string;
  total_wht?: string;
  cv_entry_id: number;
  gl_tx: GlTransactionId;
  inventory_gl_tx: GlTransactionId | null;
  item_entries: number[];
  vat_entry_ids: number[];
  wht_entry_ids?: number[];
  reverses: number | null;
  reversed_by: number | null;
  item_charge_assignments?: number[];
  correction_draft: number | null;
  external_document_no?: string | null;
  applies_to_doc_type?: string | null;
  applies_to_doc_no?: string | null;
  salesperson_code?: string | null;
  applies_to_application?: number | null;
  rates?: Record<string, RatePair>;
}

export interface PostedTradeDetail {
  posted: PostedTradeDoc;
  snapshot: TradeDocument;
}

export interface TradePreview {
  posted: PostedTradeDoc;
  total_net: string;
  total_vat: string;
  total_gross: string;
  total_wht?: string;
  gl_effects: GlEffects;
}

export interface ReverseInput {
  reversal_date: string;
  document_no: string;
  reason: string | null;
}

export interface ReversalOutcome {
  original: PostedTradeDoc;
  reversal: PostedTradeDoc;
  unapplied: number[];
  application: number;
}

export interface ReversalPreview {
  original: PostedTradeDoc;
  blockers: string[];
  default_date: string;
  suggested_document_no: string;
  applications: unknown[];
  unapplied: UnappliedApplication[];
  outcome: ReversalOutcome | null;
  gl_effects: GlEffects | null;
  error: string | null;
}

export type CopySource = { draft: number } | { posted_doc: number };

export interface CopyDocOptions {
  include_header: boolean;
  recalculate_lines: boolean;
  reverse_sign_for_credit_memo: boolean;
  new_document_no: string | null;
  target_draft: number | null;
  new_posting_date: string | null;
  new_due_date: string | null;
  target_kind: DocKind;
  target_party: number | null;
  target_user: string | null;
}

const t = (code: string, side: TradeSide) => `${book(code)}/${side === "purchase" ? "purchases" : "sales"}`;

export const tradeApi = {
  draftsPage: (code: string, side: TradeSide, query: Query) => requestPage<DraftRow>(`${t(code, side)}/drafts`, { query }),
  postedPage: (code: string, side: TradeSide, query: Query) => requestPage<PostedTradeDoc>(`${t(code, side)}/posted`, { query }),
  drafts: (code: string, side: TradeSide, kind: DocKind) =>
    request<DraftRow[]>(`${t(code, side)}/drafts`, { query: { side, kind, open: "true" } }),
  draft: (code: string, side: TradeSide, no: number) => request<DraftRow>(`${t(code, side)}/drafts/${no}`),
  createDraft: (code: string, side: TradeSide, body: TradeDocInput) =>
    request<DraftRow>(`${t(code, side)}/drafts`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  updateDraft: (code: string, side: TradeSide, no: number, body: TradeDocInput) =>
    request<DraftRow>(`${t(code, side)}/drafts/${no}`, { method: "PUT", body }),
  manualInvoiceDiscount: (code: string, side: TradeSide, no: number, amount: string) =>
    request<{ draft: DraftRow; discount: unknown }>(`${t(code, side)}/drafts/${no}/manual-invoice-discount`, {
      method: "POST",
      body: { amount },
      idempotencyKey: crypto.randomUUID(),
    }),
  deleteDraft: (code: string, side: TradeSide, no: number) =>
    request<{ draft_no: number; cancelled: boolean }>(`${t(code, side)}/drafts/${no}`, { method: "DELETE" }),
  preview: (code: string, side: TradeSide, document: TradeDocInput, draftNo: number | null) => {
    const { rates: _stored, ...rest } = document;
    return request<TradePreview>(`${t(code, side)}/documents/preview`, {
      method: "POST",
      body: { draft_no: draftNo, document: rest },
    });
  },
  postDraft: (code: string, side: TradeSide, no: number) =>
    request<PostedTradeDoc>(`${t(code, side)}/drafts/${no}/post`, {
      method: "POST",
      idempotencyKey: crypto.randomUUID(),
    }),
  posted: (code: string, side: TradeSide, kind: DocKind, external_document_no?: string) =>
    request<PostedTradeDoc[]>(`${t(code, side)}/posted`, { query: { side, kind, external_document_no, hide_withdrawn: "false" } }),
  postedDoc: (code: string, side: TradeSide, no: number) => request<PostedTradeDetail>(`${t(code, side)}/posted/${no}`),
  draftPdf: (
    code: string,
    no: number,
    q?: { kind?: "tax" | "commercial" | "state_charge"; state_ref?: string; version_id?: number; lang?: string },
  ) =>
    requestFile(`${book(code)}/reports/trade/drafts/${no}/pdf`, q),
  proFormaPdf: (code: string, no: number, q?: { kind?: "tax" | "commercial" | "state_charge"; version_id?: number; lang?: string }) =>
    requestFile(`${book(code)}/reports/trade/drafts/${no}/pro-forma/pdf`, q),
  postedPdf: (
    code: string,
    no: number,
    q?: { kind?: "tax" | "commercial" | "state_charge"; state_ref?: string; version_id?: number; lang?: string },
  ) => requestFile(`${book(code)}/reports/trade/posted/${no}/pdf`, q),
  draftXlsx: (code: string, no: number, q?: { kind?: "tax" | "state_charge"; version_id?: number; lang?: string }) =>
    requestFile(`${book(code)}/reports/trade/drafts/${no}/xlsx`, q),
  postedXlsx: (code: string, no: number, q?: { kind?: "tax" | "state_charge"; version_id?: number; lang?: string }) =>
    requestFile(`${book(code)}/reports/trade/posted/${no}/xlsx`, q),
  reversePreview: (code: string, side: TradeSide, no: number, date?: string, documentNo?: string, mode?: "delete" | "reverse") =>
    request<ReversalPreview>(`${t(code, side)}/posted/${no}/reverse`, {
      query: { date, document_no: documentNo, mode },
    }),
  reverse: (code: string, side: TradeSide, no: number, body: Partial<ReverseInput>) =>
    request<ReversalOutcome>(`${t(code, side)}/posted/${no}/reverse`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  copyDocument: (code: string, side: TradeSide, source: CopySource, options: CopyDocOptions) =>
    request<DraftRow>(`${t(code, side)}/documents/copy`, {
      method: "POST",
      body: { source, options },
      idempotencyKey: crypto.randomUUID(),
    }),
  correct: (code: string, side: TradeSide, no: number, documentNo?: string) =>
    request<DraftRow>(`${t(code, side)}/posted/${no}/correct`, {
      method: "POST",
      body: documentNo ? { document_no: documentNo } : {},
      idempotencyKey: crypto.randomUUID(),
    }),
  getRecurringLines: (code: string, side: TradeSide, draftNo: number, recurringCode?: string) =>
    request<{ draft: DraftRow; inserted_lines: unknown[] }>(`${t(code, side)}/drafts/${draftNo}/recurring-lines`, {
      method: "POST",
      body: { code: recurringCode ?? null },
    }),
  applyInvoiceDiscount: (code: string, side: TradeSide, no: number) =>
    request<{ draft: DraftRow; discount: InvoiceDiscountResult }>(`${t(code, side)}/drafts/${no}/apply-invoice-discount`, {
      method: "POST",
    }),
  applyPricing: (code: string, side: TradeSide, no: number, lineNo?: number) =>
    request<{ draft: DraftRow; invoice_discount: InvoiceDiscountResult | null }>(`${t(code, side)}/drafts/${no}/apply-pricing${lineNo === undefined ? "" : `?line_no=${lineNo}`}`, {
      method: "POST",
    }),
  applyPaymentTerms: (code: string, side: TradeSide, no: number) =>
    request<DraftRow>(`${t(code, side)}/drafts/${no}/apply-payment-terms`, { method: "POST" }),
  applyShippingDates: (code: string, side: TradeSide, no: number) =>
    request<DraftRow>(`${t(code, side)}/drafts/${no}/apply-shipping-dates`, { method: "POST" }),
  testPost: (code: string, side: TradeSide, no: number) => request<PrePostTestReport>(`${t(code, side)}/drafts/${no}/test-post`),
  moveNegativeLines: (code: string, side: TradeSide, no: number, targetDocNo: string) =>
    request<{ source_draft_no: number; target_draft_no: number }>(`${t(code, side)}/drafts/${no}/move-negative-lines`, {
      method: "POST",
      body: { target_doc_no: targetDocNo, target_draft_no: null },
      idempotencyKey: crypto.randomUUID(),
    }),
  shipping: (code: string, side: TradeSide) => request<ShippingCatalog>(`${t(code, side)}/shipping`),
  explodeBom: (code: string, side: TradeSide, no: number, lineNo: number) =>
    request<{ draft: DraftRow }>(`${t(code, side)}/drafts/${no}/lines/${lineNo}/explode-bom`, { method: "POST" }),
  calculate: (code: string, side: TradeSide, no: number) => request<CalculatedDocument>(`${t(code, side)}/drafts/${no}/calculate`),
};

export interface TaxTypeTotal {
  tax_type: string;
  kind: "vat" | "wht" | "other";
  calc_type: "normal" | "reverse_charge" | "full_vat" | "gross_up";
  rate_pct: string;
  positive: boolean;
  base: string;
  calculated_amount: string;
  vat_difference: string;
  amount: string;
  effect: string;
}

export interface CalculatedDocument {
  lines: { line_no: number; amounts: { net: string; vat: string; gross: string } }[];
  tax_totals: TaxTypeTotal[];
  total_net: string;
  total_vat: string;
  total_gross: string;
  total_wht: string;
  total_wht_deducted: string;
}

export interface InvoiceDiscountResult {
  eligible_base: string;
  discount_pct: string;
  discount_amount: string;
  service_charge: string;
  per_line_discount: Record<string, string>;
}

export interface PrePostIssue {
  severity: "error" | "warning";
  code: string;
  line_no: number | null;
  message: string;
}

export interface PrePostTestReport {
  document_no: string;
  side: TradeSide;
  kind: DocKind;
  issues: PrePostIssue[];
}

export interface ShippingCatalog {
  agents: Record<string, { code: string; name: string; internet_address: string }>;
  services: Record<string, Record<string, { agent_code: string; code: string; description: string; shipping_time: string }>>;
}

