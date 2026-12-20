import { book, request } from "./client";

const terms = (code: string) => `${book(code)}/ar-ap/payment-terms`;
const reasons = (code: string) => `${book(code)}/gl/reason-codes`;
const returns = (code: string) => `${book(code)}/trade/return-reasons`;
const agents = (code: string) => `${book(code)}/trade/shipping/agents`;
const services = (code: string, agent: string) => `${agents(code)}/${enc(agent)}/services`;
const methods = (code: string) => `${book(code)}/trade/shipment-methods`;
const enc = encodeURIComponent;

export interface ShippingAgent {
  code: string;
  name: string;
  internet_address: string;
  account_no: string;
  version: number;
}

export type ShippingAgentInput = Omit<ShippingAgent, "version">;

export interface ShippingAgentService {
  agent_code: string;
  code: string;
  description: string;
  shipping_time: string;
  version: number;
}

export type ShippingAgentServiceInput = Omit<ShippingAgentService, "version" | "agent_code">;

export interface ShipmentMethod {
  code: string;
  description: string;
  last_modified_at: string | null;
  version: number;
}

export interface ReasonCode {
  code: string;
  description: string;
  version: number;
}

export interface ReturnReason {
  code: string;
  description: string;
  default_location: number | null;
  inventory_value_zero: boolean;
  version: number;
}

export type ReturnReasonInput = Omit<ReturnReason, "version">;

export interface DeletedCode {
  code: string;
  deleted: boolean;
}

export interface PaymentTerms {
  system_id: number;
  document_no: string;
  description: string;
  due_date_formula: string | null;
  due_days: number;
  discount_date_formula: string | null;
  discount_days: number | null;
  discount_pct: string;
  calc_pmt_disc_on_cr_memos: boolean;
  last_modified_at: string | null;
  version: number;
}

export interface PaymentTermsInput {
  document_no: string;
  description: string;
  due_date_formula: string | null;
  discount_date_formula: string | null;
  discount_pct: string;
  calc_pmt_disc_on_cr_memos: boolean;
}

export const dueDateCalculation = (t: PaymentTerms) => t.due_date_formula ?? `${t.due_days}D`;

export const discountDateCalculation = (t: PaymentTerms) =>
  t.discount_date_formula ?? (t.discount_days == null ? "" : `${t.discount_days}D`);

export const foundationApi = {
  paymentTerms: (code: string) => request<PaymentTerms[]>(terms(code)),
  createPaymentTerms: (code: string, body: PaymentTermsInput) =>
    request<PaymentTerms>(terms(code), { method: "POST", body }),
  updatePaymentTerms: (code: string, row: PaymentTerms, body: PaymentTermsInput) =>
    request<PaymentTerms>(`${terms(code)}/${row.system_id}`, {
      method: "PUT",
      body: { ...body, expected_version: row.version },
    }),
  deletePaymentTerms: (code: string, row: PaymentTerms) =>
    request<{ id: number; code: string; deleted: boolean }>(`${terms(code)}/${row.system_id}`, {
      method: "DELETE",
      query: { expected_version: row.version },
    }),
  reasonCodes: (code: string) => request<ReasonCode[]>(reasons(code)),
  createReasonCode: (code: string, body: { code: string; description: string }) =>
    request<ReasonCode>(reasons(code), { method: "POST", body }),
  updateReasonCode: (code: string, row: ReasonCode, description: string) =>
    request<ReasonCode>(`${reasons(code)}/${enc(row.code)}`, {
      method: "PUT",
      body: { description, expected_version: row.version },
    }),
  deleteReasonCode: (code: string, row: ReasonCode) =>
    request<DeletedCode>(`${reasons(code)}/${enc(row.code)}`, {
      method: "DELETE",
      query: { expected_version: row.version },
    }),
  returnReasons: (code: string) => request<ReturnReason[]>(returns(code)),
  createReturnReason: (code: string, body: ReturnReasonInput) =>
    request<ReturnReason>(returns(code), { method: "POST", body }),
  updateReturnReason: (code: string, row: ReturnReason, body: ReturnReasonInput) =>
    request<ReturnReason>(`${returns(code)}/${enc(row.code)}`, {
      method: "PUT",
      body: { ...body, code: row.code, expected_version: row.version },
    }),
  deleteReturnReason: (code: string, row: ReturnReason) =>
    request<DeletedCode>(`${returns(code)}/${enc(row.code)}`, {
      method: "DELETE",
      query: { expected_version: row.version },
    }),
  shippingAgents: (code: string) => request<ShippingAgent[]>(agents(code)),
  createShippingAgent: (code: string, body: ShippingAgentInput) =>
    request<ShippingAgent>(agents(code), { method: "POST", body }),
  updateShippingAgent: (code: string, row: ShippingAgent, body: ShippingAgentInput) =>
    request<ShippingAgent>(`${agents(code)}/${enc(row.code)}`, {
      method: "PUT",
      body: { ...body, code: row.code, expected_version: row.version },
    }),
  deleteShippingAgent: (code: string, row: ShippingAgent) =>
    request<DeletedCode>(`${agents(code)}/${enc(row.code)}`, {
      method: "DELETE",
      query: { expected_version: row.version },
    }),
  shippingAgentServices: (code: string, agent: string) => request<ShippingAgentService[]>(services(code, agent)),
  createShippingAgentService: (code: string, agent: string, body: ShippingAgentServiceInput) =>
    request<ShippingAgentService>(services(code, agent), { method: "POST", body }),
  updateShippingAgentService: (code: string, row: ShippingAgentService, body: ShippingAgentServiceInput) =>
    request<ShippingAgentService>(`${services(code, row.agent_code)}/${enc(row.code)}`, {
      method: "PUT",
      body: { ...body, code: row.code, expected_version: row.version },
    }),
  deleteShippingAgentService: (code: string, row: ShippingAgentService) =>
    request<DeletedCode>(`${services(code, row.agent_code)}/${enc(row.code)}`, {
      method: "DELETE",
      query: { expected_version: row.version },
    }),
  shipmentMethods: (code: string) => request<ShipmentMethod[]>(methods(code)),
  createShipmentMethod: (code: string, body: { code: string; description: string }) =>
    request<ShipmentMethod>(methods(code), { method: "POST", body }),
  updateShipmentMethod: (code: string, row: ShipmentMethod, description: string) =>
    request<ShipmentMethod>(`${methods(code)}/${enc(row.code)}`, {
      method: "PUT",
      body: { description, expected_version: row.version },
    }),
  deleteShipmentMethod: (code: string, row: ShipmentMethod) =>
    request<DeletedCode>(`${methods(code)}/${enc(row.code)}`, {
      method: "DELETE",
      query: { expected_version: row.version },
    }),
};
