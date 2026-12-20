/**
 * V4 Native API Client: connects directly to FastAPI `/api/v1/*` with zero compat_v1 dependency.
 */

export interface NativePageInfo {
  page: number;
  page_size: number;
  total: number;
  has_more: boolean;
  next_cursor?: string | null;
}

export interface NativeGlAccount {
  id: number;
  code: string;
  name: string;
  account_type: string;
  income_balance: "balance_sheet" | "income_statement";
  account_category: string | null;
  direct_posting: boolean;
  reconciliation_account?: boolean;
  blocked: boolean;
}

export interface NativeBankAccount {
  id: number;
  code: string;
  name: string;
  bank_name: string;
  currency_code: string | null;
  gl_account_id: number | null;
  blocked: boolean;
  balance: string;
  balance_lcy: string;
}

export interface NativeCustomer {
  code: string;
  name: string;
  currency_code: string | null;
  blocked: boolean;
  balance_lcy: string;
}

export interface NativeVendor {
  code: string;
  name: string;
  currency_code: string | null;
  blocked: boolean;
  balance_lcy: string;
}

export interface NativeFixedAsset {
  code: string;
  name: string;
  fa_class_code: string | null;
  status: string;
}

export interface NativeVatPostingSetup {
  id: number;
  bus_group_code: string;
  prod_group_code: string;
  description: string;
  vat_identifier: string;
  blocked: boolean;
  taxes: { seq: number; tax_type_code: string }[];
}

export interface NativeTaxCalcPreview {
  total_net: string;
  total_tax: string;
  total_non_deductible: string;
  total_gross: string;
}

export interface NativeDimension {
  id: number;
  code: string;
  name: string;
  blocked: boolean;
}

export interface NativeDimensionValue {
  id: number;
  dimension_id: number;
  code: string;
  name: string;
  blocked: boolean;
}

export interface NativeDimensionSet {
  dimension_set_id: number;
  signature: string;
  dimensions: Record<string, string>;
}

export interface NativeCurrency {
  code: string;
  name: string;
  rounding_precision: string;
}

export interface NativeConvertAmount {
  from_currency: string;
  to_currency: string;
  as_of_date: string;
  source_amount: string;
  converted_amount: string;
}

export type L5AccountType = "gl_account" | "bank_account" | "customer" | "vendor" | "fixed_asset";

export interface NativeJournalLineInput {
  account_type: L5AccountType;
  gl_account_id?: number | null;
  subledger_code?: string | null;
  subledger_doc_type?: string | null;
  applies_to_doc_no?: string | null;
  depreciation_book_code?: string | null;
  description: string;
  amount: string;
  source_currency_code?: string | null;
  source_amount?: string | null;
  vat_bus_group_code?: string | null;
  vat_prod_group_code?: string | null;
  vat_direction?: "purchase" | "sales" | null;
  prices_include_vat?: boolean;
  dimensions?: Record<string, string>;
}

export interface NativeJournalCreateInput {
  voucher_no?: string | null;
  posting_date: string;
  document_date?: string | null;
  external_document_no?: string;
  description: string;
  lines: NativeJournalLineInput[];
}

export interface NativeJournalLineOut {
  id: number;
  line_no: number;
  account_type: L5AccountType;
  gl_account_id: number | null;
  subledger_code: string | null;
  subledger_doc_type: string | null;
  applies_to_doc_no: string | null;
  depreciation_book_code?: string | null;
  due_date?: string | null;
  description: string;
  amount: string;
  source_currency_code?: string | null;
  source_amount?: string | null;
  vat_bus_group_code?: string | null;
  vat_prod_group_code?: string | null;
  vat_direction?: "purchase" | "sales" | string | null;
  prices_include_vat?: boolean;
  dimension_set_id?: number | null;
}

export interface NativeJournalVoucherOut {
  id: number;
  voucher_no: string;
  batch_code: string;
  posting_date: string;
  document_date: string;
  external_document_no: string;
  description: string;
  reversed_from_voucher_no: string | null;
  reversal_voucher_no: string | null;
  status: "draft" | "posted" | "reversed" | "voided" | string;
  gl_transaction_no: number | null;
  created_by: string;
  created_at: string;
  lines: NativeJournalLineOut[];
}

export interface NativeJournalPreviewOut {
  voucher_no: string;
  gl_lines: {
    account_id: number;
    amount: string;
    description: string;
    source_code: string;
    system_created: boolean;
  }[];
  total_debit_lcy: string;
  total_credit_lcy: string;
  balanced: boolean;
  vendor_entry_count: number;
  customer_entry_count: number;
  bank_entry_count: number;
  fa_entry_count: number;
  vat_entry_count: number;
  subledger_lines: {
    subledger: "bank" | "customer" | "vendor" | "fa" | string;
    code: string;
    name: string;
    doc_type: string;
    applies_to_doc_no: string | null;
    amount_lcy: string;
    currency_code: string | null;
    source_amount: string | null;
    mapped_gl_account_id: number;
    description: string;
  }[];
  vat_lines: {
    tax_type_code: string;
    direction: "input" | "output" | string;
    rate_pct: string;
    bus_group_code: string | null;
    prod_group_code: string | null;
    base_amount: string;
    vat_amount: string;
    non_deductible_amount: string;
    mapped_gl_account_id: number | null;
    description: string;
  }[];
}

export interface NativeOpenLedgerEntry {
  entry_no: number;
  posting_date: string;
  due_date: string | null;
  document_type: string;
  document_no: string;
  description: string;
  original_amount_lcy: string;
  remaining_amount_lcy: string;
  open: boolean;
}

export interface NativeGlEntryRow {
  entry_no: number;
  transaction_no: number;
  posting_date: string;
  document_type: string;
  document_no: string;
  account_code: string;
  account_name: string;
  description: string;
  debit_amount: string;
  credit_amount: string;
  amount: string;
  source_currency_code?: string | null;
  reversed: boolean;
}

export interface NativeGlRegister {
  register_no: number;
  from_entry_no: number;
  to_entry_no: number;
  creation_date: string;
  source_code: string | null;
  user_id: string;
  reversed: boolean;
}

export interface NativeFindEntriesOut {
  document_no: string;
  posting_date: string | null;
  entry_count: number;
  entries: {
    entry_no: number;
    transaction_no: number;
    account_id: number;
    posting_date: string;
    document_no: string;
    description: string;
    amount: string;
    debit_amount: string;
    credit_amount: string;
    system_created_entry: boolean;
    source_code: string | null;
    user_id: string;
    reversed: boolean;
  }[];
  registers: NativeGlRegister[];
}

export interface NativeVatDatasetRow {
  entry_no: number;
  posting_date: string;
  vat_reporting_date: string;
  direction: string;
  tax_type_code: string;
  jurisdiction_code: string | null;
  document_no: string;
  counterparty_name: string;
  rate_pct: string;
  base_amount: string;
  vat_amount: string;
  closed: boolean;
}

export interface NativeBankDatasetRow {
  entry_no: number;
  posting_date: string;
  bank_code: string;
  bank_name: string;
  document_type: string;
  document_no: string;
  currency_code: string | null;
  amount: string;
  amount_lcy: string;
  open: boolean;
  statement_status: string;
  description: string;
}

export interface NativeArDatasetRow {
  entry_no: number;
  posting_date: string;
  due_date: string | null;
  customer_code: string;
  customer_name: string;
  document_type: string;
  document_no: string;
  currency_code: string;
  open: boolean;
  original_amount_lcy: string;
  remaining_amount_lcy: string;
  description: string;
}

export interface NativeApDatasetRow {
  entry_no: number;
  posting_date: string;
  due_date: string | null;
  vendor_code: string;
  vendor_name: string;
  document_type: string;
  document_no: string;
  currency_code: string;
  open: boolean;
  original_amount_lcy: string;
  remaining_amount_lcy: string;
  description: string;
}

export interface NativeFaDatasetRow {
  entry_no: number;
  posting_date: string;
  fa_code: string;
  fa_name: string;
  fa_class_code: string | null;
  depreciation_book_code: string;
  fa_posting_type: string;
  document_no: string;
  amount: string;
  description: string;
}

export interface NativeDatasetResult<T = Record<string, unknown>> {
  dataset_code: string;
  name: string;
  module: string;
  items: T[];
  summary: Record<string, string>;
  page_info: NativePageInfo;
}

export interface NativeEvaluatedRow {
  row_no: string;
  label: string;
  row_type: "heading" | "account" | "formula" | "subtotal" | "total";
  account_code: string;
  indent: number;
  bold: boolean;
  values: Record<string, string>;
  primary_amount: string;
}

export interface NativeEvaluatedReport {
  code: string;
  name: string;
  category: string;
  from_date: string;
  to_date: string;
  currency_code: string;
  columns: { col_no: string; label: string; period_type: string }[];
  items: NativeEvaluatedRow[];
  page_info: NativePageInfo;
}

export interface NativeTrialBalanceRow {
  account_id: number;
  account_code: string;
  account_name: string;
  account_category: string | null;
  opening_balance: string;
  period_debit: string;
  period_credit: string;
  closing_balance: string;
}

export interface NativeTrialBalanceReport {
  from_date: string;
  to_date: string;
  currency_code: string;
  items: NativeTrialBalanceRow[];
  summary: {
    total_opening: string;
    total_period_debit: string;
    total_period_credit: string;
    total_closing: string;
    is_balanced: boolean;
  };
  page_info: NativePageInfo;
}

function authHeaders(bookCode: string, jsonBody = false): Record<string, string> {
  const headers: Record<string, string> = {
    Accept: "application/json",
    "X-Book-Code": bookCode || "DEFAULT",
  };
  if (jsonBody) headers["Content-Type"] = "application/json";
  try {
    const tok = window.localStorage.getItem("ledgerline.token");
    if (tok) headers.Authorization = `Bearer ${tok}`;
  } catch {
    // ignore storage restriction
  }
  return headers;
}

async function sendJson<T>(url: string, bookCode: string, init?: RequestInit): Promise<T> {
  const hasBody = init?.body !== undefined;
  const res = await fetch(url, {
    ...init,
    headers: {
      ...authHeaders(bookCode, hasBody),
      ...(init?.headers ?? {}),
    },
    credentials: "same-origin",
  });
  if (!res.ok) {
    let msg = res.statusText || `HTTP ${res.status}`;
    const raw = await res.text().catch(() => "");
    if (raw) {
      try {
        const parsed = JSON.parse(raw) as { detail?: unknown; message?: string };
        if (typeof parsed.detail === "string") msg = parsed.detail;
        else if (typeof parsed.message === "string") msg = parsed.message;
        else msg = raw;
      } catch {
        msg = raw;
      }
    }
    throw new Error(msg);
  }
  return (await res.json()) as T;
}

export const v4Api = {
  listAccounts: (book: string, q?: string) => {
    const qs = q?.trim() ? `?q=${encodeURIComponent(q.trim())}` : "";
    return sendJson<NativeGlAccount[]>(`/api/v1/gl/accounts${qs}`, book);
  },

  listBankAccounts: (book: string) =>
    sendJson<NativeBankAccount[]>(`/api/v1/bank/accounts?include_blocked=false`, book),

  listCustomers: (book: string) =>
    sendJson<NativeCustomer[]>(`/api/v1/receivables/customers`, book),

  listVendors: (book: string) =>
    sendJson<NativeVendor[]>(`/api/v1/payables/vendors`, book),

  listFixedAssets: (book: string) =>
    sendJson<NativeFixedAsset[]>(`/api/v1/assets/items`, book),

  listOpenCustomerEntries: (book: string, customerCode: string) =>
    sendJson<NativeOpenLedgerEntry[]>(
      `/api/v1/receivables/ledger-entries?customer_code=${encodeURIComponent(customerCode)}&open_only=true`,
      book,
    ),

  listOpenVendorEntries: (book: string, vendorCode: string) =>
    sendJson<NativeOpenLedgerEntry[]>(
      `/api/v1/payables/ledger-entries?vendor_code=${encodeURIComponent(vendorCode)}&open_only=true`,
      book,
    ),

  listTaxPostingSetups: (book: string) =>
    sendJson<NativeVatPostingSetup[]>(`/api/v1/tax/posting-setups`, book),

  calculateTaxPreview: (
    book: string,
    payload: {
      direction: "purchase" | "sales";
      bus_group_code: string;
      prod_group_code: string;
      posting_date: string;
      prices_include_vat: boolean;
      amount: string;
    },
  ) =>
    sendJson<NativeTaxCalcPreview>(`/api/v1/tax/calculate`, book, {
      method: "POST",
      body: JSON.stringify({
        direction: payload.direction,
        bus_group_code: payload.bus_group_code,
        posting_date: payload.posting_date,
        prices_include_vat: payload.prices_include_vat,
        lines: [
          {
            line_key: 1,
            amount: payload.amount,
            quantity: "1",
            prod_group_code: payload.prod_group_code,
          },
        ],
      }),
    }),

  listDimensions: (book: string) =>
    sendJson<NativeDimension[]>(`/api/v1/gl/dimensions`, book),

  listDimensionValues: (book: string, dimensionId: number) =>
    sendJson<NativeDimensionValue[]>(`/api/v1/gl/dimensions/${dimensionId}/values`, book),

  getDimensionSet: (book: string, setId: number) =>
    sendJson<NativeDimensionSet>(`/api/v1/gl/dimensions/sets/${setId}`, book),

  listCurrencies: (book: string) =>
    sendJson<NativeCurrency[]>(`/api/v1/gl/currencies`, book),

  convertCurrency: (
    book: string,
    params: { amount: string; fromCurrency: string; toCurrency: string; asOfDate: string },
  ) => {
    const sp = new URLSearchParams({
      amount: params.amount,
      from_currency: params.fromCurrency,
      to_currency: params.toCurrency,
      as_of_date: params.asOfDate,
    });
    return sendJson<NativeConvertAmount>(`/api/v1/gl/exchange-rates/convert?${sp.toString()}`, book);
  },

  listJournalVouchers: (book: string) =>
    sendJson<NativeJournalVoucherOut[]>(`/api/v1/journals/vouchers`, book),

  getJournalVoucher: (book: string, voucherNo: string) =>
    sendJson<NativeJournalVoucherOut>(`/api/v1/journals/vouchers/${encodeURIComponent(voucherNo)}`, book),

  createJournalVoucher: (book: string, payload: NativeJournalCreateInput) =>
    sendJson<NativeJournalVoucherOut>(`/api/v1/journals/vouchers`, book, {
      method: "POST",
      body: JSON.stringify(payload),
    }),

  updateJournalVoucher: (book: string, voucherNo: string, payload: Partial<NativeJournalCreateInput>) =>
    sendJson<NativeJournalVoucherOut>(`/api/v1/journals/vouchers/${encodeURIComponent(voucherNo)}`, book, {
      method: "PATCH",
      body: JSON.stringify(payload),
    }),

  copyJournalVoucher: (book: string, voucherNo: string, postingDate?: string) =>
    sendJson<NativeJournalVoucherOut>(
      `/api/v1/journals/vouchers/${encodeURIComponent(voucherNo)}/copy`,
      book,
      {
        method: "POST",
        body: JSON.stringify(postingDate ? { posting_date: postingDate } : {}),
      },
    ),

  previewJournalVoucher: (book: string, voucherNo: string, postingDate?: string) =>
    sendJson<NativeJournalPreviewOut>(
      `/api/v1/journals/vouchers/${encodeURIComponent(voucherNo)}/preview-posting`,
      book,
      {
        method: "POST",
        body: JSON.stringify(postingDate ? { posting_date: postingDate } : {}),
      },
    ),

  postJournalVoucher: (book: string, voucherNo: string, postingDate?: string) =>
    sendJson<{ voucher: NativeJournalVoucherOut }>(
      `/api/v1/journals/vouchers/${encodeURIComponent(voucherNo)}/post`,
      book,
      {
        method: "POST",
        body: JSON.stringify(postingDate ? { posting_date: postingDate } : {}),
      },
    ),

  reverseJournalVoucher: (book: string, voucherNo: string, reversalDate: string) =>
    sendJson<{ voucher: NativeJournalVoucherOut }>(
      `/api/v1/journals/vouchers/${encodeURIComponent(voucherNo)}/reverse`,
      book,
      {
        method: "POST",
        body: JSON.stringify({ posting_date: reversalDate, reason: `Reversal of ${voucherNo}` }),
      },
    ),

  findGlEntries: (book: string, documentNo: string) =>
    sendJson<NativeFindEntriesOut>(
      `/api/v1/gl/reports/find-entries?document_no=${encodeURIComponent(documentNo)}`,
      book,
    ),

  queryDatasetByDocNo: <T>(book: string, datasetCode: string, documentNo: string) => {
    const sp = new URLSearchParams({
      page: "1",
      page_size: "100",
      sort_by: "entry_no",
      sort_dir: "asc",
      filters: JSON.stringify([{ field: "document_no", op: "eq", value: documentNo }]),
    });
    return sendJson<NativeDatasetResult<T>>(`/api/v1/reports/datasets/${datasetCode}?${sp.toString()}`, book);
  },

  queryGlEntries: (
    book: string,
    params: {
      page: number;
      pageSize: number;
      fromDate?: string;
      toDate?: string;
      accountCode?: string;
      search?: string;
    },
  ) => {
    const sp = new URLSearchParams({
      page: String(params.page),
      page_size: String(params.pageSize),
      sort_by: "entry_no",
      sort_dir: "desc",
    });
    if (params.fromDate) sp.set("from_date", params.fromDate);
    if (params.toDate) sp.set("to_date", params.toDate);

    const filters: { field: string; op: string; value: unknown }[] = [];
    if (params.accountCode) {
      filters.push({ field: "account_code", op: "eq", value: params.accountCode });
    }
    if (params.search?.trim()) {
      filters.push({ field: "description", op: "contains", value: params.search.trim() });
    }
    if (filters.length > 0) {
      sp.set("filters", JSON.stringify(filters));
    }
    return sendJson<NativeDatasetResult<NativeGlEntryRow>>(
      `/api/v1/reports/datasets/gl_entries?${sp.toString()}`,
      book,
    );
  },

  runFinancialReport: (
    book: string,
    code: "STD-IS" | "STD-BS" | "STD-CF",
    params: { fromDate: string; toDate: string; includeZero: boolean },
  ) => {
    const sp = new URLSearchParams({
      from_date: params.fromDate,
      to_date: params.toDate,
      include_zero: String(params.includeZero),
      page: "1",
      page_size: "200",
    });
    return sendJson<NativeEvaluatedReport>(`/api/v1/reports/run/${code}?${sp.toString()}`, book);
  },

  runTrialBalance: (book: string, params: { fromDate: string; toDate: string; includeZero: boolean }) => {
    const sp = new URLSearchParams({
      from_date: params.fromDate,
      to_date: params.toDate,
      include_zero: String(params.includeZero),
      page: "1",
      page_size: "200",
    });
    return sendJson<NativeTrialBalanceReport>(`/api/v1/reports/trial-balance?${sp.toString()}`, book);
  },

  downloadExportUrl: (
    kind: "STD-IS" | "STD-BS" | "TRIAL-BALANCE",
    format: "xlsx" | "pdf" | "csv",
    params: { fromDate: string; toDate: string; includeZero: boolean },
  ) => {
    const sp = new URLSearchParams({
      from_date: params.fromDate,
      to_date: params.toDate,
      include_zero: String(params.includeZero),
      format,
    });
    if (kind === "TRIAL-BALANCE") {
      return `/api/v1/reports/trial-balance/export?${sp.toString()}`;
    }
    return `/api/v1/reports/run/${kind}/export?${sp.toString()}`;
  },
};

export function fmtMoney(val: string | number | null | undefined, showDashForZero = false): string {
  const n = Number(val ?? 0);
  if (!Number.isFinite(n)) return "0.00";
  if (showDashForZero && Math.abs(n) < 0.005) return "—";
  return n.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}
