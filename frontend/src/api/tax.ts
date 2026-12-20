import { book, request, requestPage, type Query } from "./client";

export type VatKind = "standard" | "zero_rated" | "exempt" | "reverse_charge" | "full_vat" | string;

export interface VatSetup {
  max_vat_difference: string;
  vat_rounding_mode: string;
  reporting_period: string;
  reporting_enabled: boolean;
  pmt_disc_excl_vat?: boolean;
  adjust_for_payment_discount?: boolean;
  use_for_item_cost?: boolean;
  unrealized_vat?: boolean;
  default_vat_date?: string;
  allow_vat_from?: string | null;
  allow_vat_to?: string | null;
}

export const DEFAULT_VAT_DATES = ["posting_date", "document_date"] as const;

export const VAT_PERIODS = ["monthly", "quarterly", "annual"] as const;

export interface VatGroup {
  code: string;
  description: string;
  blocked: boolean;
  version: number;
}

export type VatGroupKind = "bus" | "prod";

export const TAX_KINDS = ["vat", "wht", "other"] as const;
export type TaxKind = (typeof TAX_KINDS)[number];

export const TAX_CALC_TYPES = ["normal", "reverse_charge", "full_vat", "gross_up"] as const;
export type TaxCalcType = (typeof TAX_CALC_TYPES)[number];

export type AllocationDirection = "sales" | "purchase";
export type AccountSource = "fixed" | "line_account";

export interface TaxAllocation {
  line_no: number;
  direction: AllocationDirection;
  pct: string;
  account_source: AccountSource;
  account: number | null;
  unrealized_account: number | null;
}

export interface TaxType {
  code: string;
  description: string;
  kind: TaxKind;
  rate_pct: string;
  calc_type: TaxCalcType;
  unrealized: boolean;
  in_register: boolean;
  blocked: boolean;
  allocations: TaxAllocation[];
  version: number;
}

export type TaxTypeReq = Omit<TaxType, "version"> & { expected_version?: number | null };

export interface SetupTax {
  seq: number;
  tax_type: string;
  affects_subsequent_base: boolean;
}

export interface VatPostingSetupRow {
  bus: string;
  prod: string;
  description: string;
  blocked: boolean;
  vat_identifier: string;
  vat_clause_code: string | null;
  adjust_for_payment_discount: boolean;
  taxes: SetupTax[];
  version: number;
}

export interface VatPostingSetupReq {
  description: string;
  blocked: boolean;
  vat_identifier: string;
  vat_clause_code: string | null;
  adjust_for_payment_discount: boolean;
  taxes: SetupTax[];
  expected_version: number | null;
}

export interface VatPostingMatrix {
  bus_groups: VatGroup[];
  prod_groups: VatGroup[];
  cells: VatPostingSetupRow[];
}

export interface TaxMoney {
  amount: string;
  currency: string;
}

export interface VatEntry {
  system_id: number;
  posting_date: string;
  vat_date: string;
  document_date: string | null;
  document_no: string;
  vat_bus_group: string | null;
  vat_prod_group: string | null;
  tax_type: string;
  tax_kind: TaxKind;
  direction: "output" | "input";
  kind: VatKind;
  rate_pct: string;
  gl_account: number;
  base_amount: TaxMoney;
  vat_amount: TaxMoney;
  non_deductible_base: string;
  non_deductible_amount: string;
  unrealized_base: string;
  unrealized_amount: string;
  remaining_unrealized_base: string;
  remaining_unrealized_amount: string;
  unrealized_vat_entry_no: number | null;
  realized_amount: string;
  realized_base: string;
  vat_difference: string;
  base_before_pmt_disc: string;
  source_currency: string | null;
  source_base: string;
  source_amount: string;
  party_no: string | null;
  counterparty_name: string | null;
  counterparty_tin: string | null;
  document_type: string | null;
  external_document_no: string | null;
  reversed: boolean;
  reversed_by_entry_no: number | null;
  reversed_entry_no: number | null;
  settled_by: number | null;
}

export interface WhtEntry {
  system_id: number;
  posting_date: string;
  document_no: string;
  tax_type: string;
  direction: "output" | "input";
  vat_bus_group: string | null;
  vat_prod_group: string | null;
  rate_pct: string;
  gl_account: number;
  taxable_base: TaxMoney;
  wht_amount: TaxMoney;
  reversed: boolean;
  reversed_by_entry_no: number | null;
  reversed_entry_no: number | null;
}

export interface TaxFiling {
  filing_no: string;
  period_from: string;
  period_to: string;
  tax_type: string;
  status: string;
  submitted_at?: string | null;
  total_tax_due?: string;
  memo?: string;
}

export interface SettleTaxReq {
  from_date: string;
  to_date: string;
  settlement_date: string;
  settlement_account: number;
  document_no: string;
  reason?: string | null;
  dimensions?: [string, string][] | null;
  description: string;
}

const t = (code: string) => `${book(code)}/tax`;

export const taxApi = {
  vatEntriesPage: (code: string, query: Query) => requestPage<VatEntry>(`${t(code)}/vat-entries`, { query }),
  whtEntriesPage: (code: string, query: Query) => requestPage<WhtEntry>(`${t(code)}/wht-entries`, { query }),
  vatSetup: (code: string) => request<VatSetup>(`${t(code)}/vat-setup`),
  setVatDate: (code: string, entryNo: number, vatDate: string) =>
    request<VatEntry[]>(`${t(code)}/vat-entries/${entryNo}/vat-date`, { method: "PUT", body: { vat_date: vatDate } }),
  setVatSetup: (code: string, body: VatSetup) => request<VatSetup>(`${t(code)}/vat-setup`, { method: "PUT", body }),
  vatGroups: (code: string, kind: VatGroupKind) => request<VatGroup[]>(`${t(code)}/vat-${kind}-groups`),
  createVatGroup: (code: string, kind: VatGroupKind, body: { code: string; description: string; blocked: boolean }) =>
    request<VatGroup>(`${t(code)}/vat-${kind}-groups`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  updateVatGroup: (
    code: string,
    kind: VatGroupKind,
    group: string,
    body: { description: string; blocked: boolean; expected_version: number },
  ) => request<VatGroup>(`${t(code)}/vat-${kind}-groups/${encodeURIComponent(group)}`, { method: "PUT", body }),
  deleteVatGroup: (code: string, kind: VatGroupKind, group: string) =>
    request<unknown>(`${t(code)}/vat-${kind}-groups/${encodeURIComponent(group)}`, { method: "DELETE" }),
  taxTypes: (code: string) => request<TaxType[]>(`${t(code)}/types`),
  taxType: (code: string, type: string) => request<TaxType>(`${t(code)}/types/${encodeURIComponent(type)}`),
  createTaxType: (code: string, body: TaxTypeReq) =>
    request<TaxType>(`${t(code)}/types`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  updateTaxType: (code: string, type: string, body: TaxTypeReq) =>
    request<TaxType>(`${t(code)}/types/${encodeURIComponent(type)}`, { method: "PUT", body }),
  deleteTaxType: (code: string, type: string) =>
    request<unknown>(`${t(code)}/types/${encodeURIComponent(type)}`, { method: "DELETE" }),
  vatPostingMatrix: (code: string) => request<VatPostingMatrix>(`${t(code)}/vat-posting-setup`),
  vatPostingSetup: (code: string, bus: string, prod: string) =>
    request<VatPostingSetupRow>(`${t(code)}/vat-posting-setup/${encodeURIComponent(bus)}/${encodeURIComponent(prod)}`),
  putVatPostingSetup: (code: string, bus: string, prod: string, body: VatPostingSetupReq) =>
    request<VatPostingSetupRow>(`${t(code)}/vat-posting-setup/${encodeURIComponent(bus)}/${encodeURIComponent(prod)}`, {
      method: "PUT",
      body,
    }),
  deleteVatPostingSetup: (code: string, bus: string, prod: string) =>
    request<unknown>(`${t(code)}/vat-posting-setup/${encodeURIComponent(bus)}/${encodeURIComponent(prod)}`, {
      method: "DELETE",
    }),
  filings: (code: string) => request<TaxFiling[]>(`${t(code)}/filings`),
  settleVat: (code: string, body: SettleTaxReq) =>
    request<{ settlement: Record<string, unknown> | null }>(`${t(code)}/vat/settle`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
  settleWht: (code: string, body: SettleTaxReq) =>
    request<{ settlement: Record<string, unknown> | null }>(`${t(code)}/wht/settle`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
};
