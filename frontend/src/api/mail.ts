import { book, request } from "./client";
import type { components } from "./schema";

export type MailSettings = components["schemas"]["MailSettingsView"];
export type SentEmailRow = components["schemas"]["SentEmailRow"];
export type MailSendResp = components["schemas"]["MailSendResp"];

export const mailApi = {
  settings: () => request<MailSettings>("mail/settings"),
  updateSettings: (body: {
    host: string;
    port: number;
    security: string;
    user: string;
    password?: string | null;
    from: string;
    fromName: string;
  }) => request<MailSettings>("mail/settings", { method: "PUT", body }),
  testMail: (to?: string) => request<MailSendResp>("mail/test", { method: "POST", body: { to: to || null } }),
  sentEmails: (code: string, query: { status?: string; record_kind?: string; record_id?: string; limit?: number } = {}) =>
    request<SentEmailRow[]>(`${book(code)}/mail/sent`, { query }),
  send: (code: string, body: SendMailReq) =>
    request<unknown>(`${book(code)}/mail/send`, { method: "POST", body, idempotencyKey: crypto.randomUUID() }),
};

export interface MailAttachment {
  fileName: string;
  contentType: string;
  dataBase64: string;
}

export interface SendMailReq {
  to: string[];
  cc: string[];
  subject: string;
  body: string;
  attachments: MailAttachment[];
  recordKind?: string | null;
  recordId?: string | null;
}
