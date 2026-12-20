import { ApiError, buildUrl, getToken, request } from "./client";
import { splitSse, type SseEvent } from "../lib/sse";

export interface AiStatus {
  configured: boolean;
  mode: string;
  model: string;
  provider: string;
  supportsVision: boolean;
}

export interface AiSettings {
  provider: string;
  model: string;
  baseUrl: string;
  hasApiKey: boolean;
  envApiKey: boolean;
  configured: boolean;
}

export interface SaveAiSettingsReq {
  provider: string;
  model: string;
  baseUrl: string;
  apiKey: string | null;
  effort: string | null;
}

export interface TestAiSettingsResp {
  ok: boolean;
  latencyMs: number;
  supportsVision: boolean;
  model: string;
  message: string;
}

export interface AiConversationSummary {
  id: string;
  book: string;
  title: string;
  pinned: boolean;
  createdAt: string;
  updatedAt: string;
  hasPendingConfirmation: boolean;
  writeModeSince: string | null;
  running: boolean;
}

export type AiConfirmedBy = "user" | "write_mode";

export interface AiToolCallLog {
  id: string;
  name: string;
  summary: string;
  status: string;
  input: unknown;
  resultSummary?: string;
  confirmedBy?: AiConfirmedBy;
  writeModeSince?: string;
  title?: string;
  preview?: unknown;
}

export interface AiDisplayMessage {
  seq: number;
  role: string;
  text: string;
  createdAt: string;
  toolCalls: AiToolCallLog[];
}

export interface AiAttachment {
  fileName: string;
  mediaType: string;
  dataBase64: string | null;
  text: string | null;
}

export interface AiScreenContext {
  page: string | null;
  table: string | null;
  key: string | null;
  summary: string | null;
}

export interface AiSendReq {
  text: string;
  language: string | null;
  workDate: string | null;
  mode: null;
  context: AiScreenContext | null;
  attachments: AiAttachment[];
}

async function stream(path: string, body: unknown, onEvent: (e: SseEvent) => void, signal?: AbortSignal) {
  const headers: Record<string, string> = { "Content-Type": "application/json", Accept: "text/event-stream" };
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  const res = await fetch(buildUrl(path), { method: "POST", headers, body: JSON.stringify(body), signal });
  if (!res.ok) {
    const err = (await res.json().catch(() => ({}))) as { kind?: string; code?: string; message?: string };
    throw new ApiError(res.status, err.kind ?? "http", err.message ?? (res.statusText || `HTTP ${res.status}`), err.code);
  }
  const reader = res.body?.getReader();
  if (!reader) return;
  const decoder = new TextDecoder();
  let rest = "";
  for (;;) {
    const { done, value } = await reader.read();
    rest += done ? decoder.decode() : decoder.decode(value, { stream: true });
    const split = splitSse(rest, done);
    split.events.forEach(onEvent);
    rest = split.rest;
    if (done) return;
  }
}

const conv = (id: string) => `ai/conversations/${encodeURIComponent(id)}`;

export const aiApi = {
  status: () => request<AiStatus>("ai/status"),
  getSettings: () => request<AiSettings>("ai/settings"),
  saveSettings: (body: SaveAiSettingsReq) => request<AiSettings>("ai/settings", { method: "PUT", body }),
  testSettings: (body: SaveAiSettingsReq) => request<TestAiSettingsResp>("ai/settings/test", { method: "POST", body }),
  conversations: (book: string) => request<AiConversationSummary[]>("ai/conversations", { query: { book } }),
  createConversation: (book: string) =>
    request<AiConversationSummary>("ai/conversations", { method: "POST", body: { book, title: "" } }),
  conversation: (id: string) => request<AiConversationSummary>(conv(id)),
  deleteConversation: (id: string) => request<void>(conv(id), { method: "DELETE" }),
  updateConversation: (id: string, body: { title?: string; pinned?: boolean }) =>
    request<AiConversationSummary>(conv(id), { method: "PATCH", body }),
  messages: (id: string) => request<AiDisplayMessage[]>(`${conv(id)}/messages`),
  cancel: (id: string) => request<void>(`${conv(id)}/cancel`, { method: "POST" }),
  send: (id: string, body: AiSendReq, onEvent: (e: SseEvent) => void, signal?: AbortSignal) =>
    stream(`${conv(id)}/messages`, body, onEvent, signal),
  setWriteMode: (id: string, enabled: boolean) =>
    request<AiConversationSummary>(`${conv(id)}/write-mode`, { method: "PUT", body: { enabled } }),
  confirm: (
    id: string,
    approve: boolean,
    confirmedBy: AiConfirmedBy,
    workDate: string | null,
    onEvent: (e: SseEvent) => void,
    signal?: AbortSignal,
  ) => stream(`${conv(id)}/confirm`, { approve, confirmedBy, language: "en", workDate }, onEvent, signal),
};
