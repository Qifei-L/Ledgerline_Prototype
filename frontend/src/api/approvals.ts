import { book, request } from "./client";

export type ApprovalDocKind =
  | "sales_quote"
  | "sales_order"
  | "sales_invoice"
  | "sales_credit_memo"
  | "purchase_quote"
  | "purchase_order"
  | "purchase_invoice"
  | "purchase_credit_memo";

export interface ApprovalEntry {
  system_id: number;
  instance_id: number;
  doc_type: ApprovalDocKind;
  doc_no: string;
  sequence_no: number;
  sender_id: string;
  approver_id: string;
  status: "created" | "open" | "approved" | "rejected" | "canceled";
  amount: string;
  date_sent: string;
  due_date: string | null;
  comment: string | null;
}

const a = (code: string) => `${book(code)}/approvals`;

export const approvalsApi = {
  entries: (code: string, q: { doc_type?: ApprovalDocKind; doc_no?: string; status?: string }) =>
    request<ApprovalEntry[]>(`${a(code)}/entries`, { query: q }),
  submit: (
    code: string,
    body: { doc_type: ApprovalDocKind; doc_no: string; amount: string; currency: string | null; due_date: string | null },
  ) => request<unknown>(`${a(code)}/submit`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
  cancel: (code: string, body: { doc_type: ApprovalDocKind; doc_no: string }) =>
    request<unknown>(`${a(code)}/cancel`, { method: "POST", body }),
};
