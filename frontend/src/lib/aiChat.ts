import { defaultDirectiveFormatter, type CompleteAttachment, type ThreadMessageLike } from "@assistant-ui/react";
import type { AiAttachment, AiDisplayMessage } from "../api/ai";
import type { SseEvent } from "./sse";

export interface ChatStep {
  id: string;
  name: string;
  summary: string;
  status: string;
  result?: string;
  title?: string;
  auto?: boolean;
}

export interface ChatConfirmation {
  id: string;
  tool: string;
  summary: string;
  preview: unknown;
  restored?: boolean;
  decision?: "cancelled";
}

export interface ChatMessage {
  role: "user" | "assistant";
  text: string;
  steps: ChatStep[];
  confirmation: ChatConfirmation | null;
  error: string | null;
  streaming: boolean;
}

export function userMessage(text: string): ChatMessage {
  return { role: "user", text, steps: [], confirmation: null, error: null, streaming: false };
}

export function assistantMessage(): ChatMessage {
  return { role: "assistant", text: "", steps: [], confirmation: null, error: null, streaming: true };
}

export function fromDisplay(messages: AiDisplayMessage[], pending = false): ChatMessage[] {
  const lastAssistant = messages.map((m) => m.role).lastIndexOf("assistant");
  const lastIndex = messages.length - 1;
  const decidedLater = (i: number, id: string) => messages.slice(i + 1).some((m) => m.toolCalls.some((t) => t.id === id));
  return messages.map((m, i) => {
    let confirmation: ChatConfirmation | null = null;
    const steps = m.toolCalls.map((t): ChatStep => {
      const step: ChatStep = {
        id: t.id,
        name: t.name,
        summary: t.summary,
        status: t.status,
        result: t.resultSummary,
        title: t.title,
        auto: t.confirmedBy === "write_mode" ? true : undefined,
      };
      if (t.status !== "needs_confirmation") return step;
      if (decidedLater(i, t.id)) return { ...step, status: "confirmed", result: undefined };
      if (pending && i === lastAssistant && i === lastIndex) {
        const preview = t.preview ?? t.input;
        confirmation = { id: t.id, tool: t.name, summary: t.summary, preview, restored: t.preview === undefined };
        return { ...step, status: "waiting", result: undefined, title: t.title ?? writePreview(preview)?.title };
      }
      if (!confirmation && t.preview !== undefined && t.preview !== null) {
        confirmation = { id: t.id, tool: t.name, summary: t.summary, preview: t.preview, decision: "cancelled" };
      }
      return { ...step, status: "cancelled", result: undefined };
    });
    return { role: m.role === "user" ? "user" : "assistant", text: m.text, steps, confirmation, error: null, streaming: false };
  });
}

const str = (v: unknown) => (typeof v === "string" ? v : String(v ?? ""));

export function applyEvent(m: ChatMessage, e: SseEvent): ChatMessage {
  const d = e.data;
  switch (e.event) {
    case "text":
      return { ...m, text: m.text + str(d.delta) };
    case "tool_call": {
      const step: ChatStep = { id: str(d.id), name: str(d.name), summary: str(d.summary), status: "running" };
      if (typeof d.title === "string") step.title = d.title;
      const known = m.steps.some((s) => s.id === step.id);
      return { ...m, steps: known ? m.steps.map((s) => (s.id === step.id ? { ...s, ...step } : s)) : [...m.steps, step] };
    }
    case "tool_result":
      return {
        ...m,
        steps: m.steps.map((s) =>
          s.id === str(d.id)
            ? { ...s, status: str(d.status) || "ok", result: str(d.summary) || undefined, title: typeof d.title === "string" ? d.title : s.title }
            : s,
        ),
      };
    case "confirmation":
      return {
        ...m,
        confirmation: { id: str(d.id), tool: str(d.tool), summary: str(d.summary), preview: d.preview ?? null },
        steps: m.steps.map((s) =>
          s.id === str(d.id)
            ? { ...s, status: "waiting", title: (typeof d.title === "string" ? d.title : writePreview(d.preview)?.title) ?? s.title }
            : s,
        ),
        streaming: false,
      };
    case "done":
      return { ...m, streaming: false };
    case "error":
      return { ...m, error: str(d.message) || "The assistant could not answer.", streaming: false };
    default:
      return m;
  }
}

export function toThreadMessage(m: ChatMessage, i: number): ThreadMessageLike {
  const id = `m${i}`;
  if (m.role === "user") return { id, role: "user", content: m.text };
  const content: ThreadMessageLike["content"] = [
    ...m.steps.map((step) => ({
      type: "tool-call" as const,
      toolCallId: step.id,
      toolName: step.name,
      args: { summary: step.summary, status: step.status },
      result: step.status === "running" || step.status === "waiting" ? undefined : step.summary,
      isError: step.status === "error" ? true : undefined,
    })),
    ...(m.text ? [{ type: "text" as const, text: m.text }] : []),
    ...(m.confirmation ? [{ type: "data-confirmation" as const, data: m.confirmation }] : []),
  ];
  const status: ThreadMessageLike["status"] = m.streaming
    ? { type: "running" }
    : m.error
      ? { type: "incomplete", reason: "error", error: m.error }
      : m.confirmation && !m.confirmation.decision
        ? { type: "requires-action", reason: "interrupt" }
        : { type: "complete", reason: "stop" };
  return { id, role: "assistant", content, status };
}

export function toAiAttachment(a: CompleteAttachment): AiAttachment {
  const mediaType = a.contentType || "application/octet-stream";
  const text = a.content.flatMap((p) => (p.type === "text" ? [p.text] : [])).join("\n");
  const file = a.content.find((p) => p.type === "file");
  return {
    fileName: a.name,
    mediaType,
    dataBase64: file && file.type === "file" ? file.data : null,
    text: file ? null : text,
  };
}

export function reasoningText(steps: ChatStep[]): string {
  return `Reasoning completed in ${steps.length} ${steps.length === 1 ? "step" : "steps"}`;
}

export function humanTool(name: string): string {
  const words = name
    .replace(/^(mcp__|ll_|ledgerline_)/, "")
    .split(/[_\-.]+/)
    .filter(Boolean);
  if (words.length === 0) return name;
  const s = words.join(" ").toLowerCase();
  return s.charAt(0).toUpperCase() + s.slice(1);
}

export function stepsLine(steps: ChatStep[]): string {
  const n = `${steps.length} ${steps.length === 1 ? "step" : "steps"}`;
  if (steps.some((s) => s.status === "running")) return `Working… (${n})`;
  if (steps.some((s) => s.status === "waiting")) return `${n} · waiting for your Confirm`;
  if (steps.some((s) => s.status === "cancelled")) return `${reasoningText(steps)} · cancelled`;
  if (steps.some((s) => s.status === "confirmed")) return `${reasoningText(steps)} · you confirmed the change`;
  const failed = steps.filter((s) => s.status === "error").length;
  return failed ? `${reasoningText(steps)} · ${failed} failed` : reasoningText(steps);
}

export interface PreviewLine {
  account: string;
  name: string;
  debit: string;
  credit: string;
}

export function previewView(preview: unknown): { lines: PreviewLine[]; fields: [string, string][]; text: string } {
  if (preview === null || preview === undefined) return { lines: [], fields: [], text: "" };
  if (typeof preview !== "object") return { lines: [], fields: [], text: String(preview) };
  const scalar = (v: unknown) => typeof v === "string" || typeof v === "number" || typeof v === "boolean";
  let lines: PreviewLine[] = [];
  const findLines = (v: unknown, depth: number) => {
    if (lines.length || depth > 4 || v === null || typeof v !== "object") return;
    if (Array.isArray(v)) {
      const rows = v.filter((r) => r && typeof r === "object" && "debit" in r && "credit" in r) as Record<string, unknown>[];
      if (rows.length) {
        lines = rows.map((r) => ({
          account: String(r.account_code ?? r.account ?? ""),
          name: String(r.account_name ?? r.description ?? ""),
          debit: String(r.debit ?? ""),
          credit: String(r.credit ?? ""),
        }));
        return;
      }
      v.forEach((x) => findLines(x, depth + 1));
      return;
    }
    Object.values(v).forEach((x) => findLines(x, depth + 1));
  };
  findLines(preview, 0);
  const fields: [string, string][] = [];
  const take = (o: Record<string, unknown>) => {
    for (const [k, v] of Object.entries(o)) {
      if (fields.length >= 8) return;
      if (scalar(v) && v !== "" && !/(^|_)(id|token|version|kernel)$/.test(k)) fields.push([humanTool(k), String(v)]);
    }
  };
  const top = preview as Record<string, unknown>;
  take(top);
  const nested = Object.values(top).find((v) => v && typeof v === "object" && !Array.isArray(v));
  if (nested) take(nested as Record<string, unknown>);
  return { lines, fields, text: lines.length || fields.length ? "" : JSON.stringify(preview, null, 2) };
}

export function resultDocumentNo(summary: string): string | null {
  return /"(?:document_no|posted_no)"\s*:\s*"([^"]+)"/.exec(summary)?.[1] ?? null;
}

const API_TOOLS = new Set(["find_api_operation", "call_api_read", "call_api_write"]);

export const isApiTool = (name: string) => API_TOOLS.has(name);

const VERBS: Record<string, string> = { POST: "Create", PUT: "Set", PATCH: "Update", DELETE: "Delete", GET: "Read" };

const ACTIONS = new Set([
  "post",
  "reverse",
  "apply",
  "unapply",
  "cancel",
  "close",
  "reopen",
  "run",
  "send",
  "copy",
  "correct",
  "void",
  "release",
  "calculate",
  "suggest",
  "archive",
  "restore",
  "import",
  "export",
  "match",
  "unmatch",
  "transfer",
  "approve",
  "reject",
]);

export function callTitle(method: string, path: string): string {
  const segs = path.split("?")[0].split("/").filter(Boolean);
  const last = segs[segs.length - 1] ?? "";
  if (method === "POST" && ACTIONS.has(last)) return `${last[0].toUpperCase()}${last.slice(1)} ${pathWords(segs.slice(0, -1).join("/"))}`;
  return `${VERBS[method] ?? "Change"} ${pathWords(path)}`;
}

const MODULES = new Set(["gl", "ar-ap", "trade", "bank", "inventory", "assets", "tax", "settings", "reports", "foundation"]);

export function pathWords(path: string): string {
  const segs = path.split("?")[0].split("/").filter(Boolean);
  const rest = segs.length > 1 && MODULES.has(segs[0]) ? segs.slice(1) : segs;
  return rest
    .filter((seg) => !/^\{.*\}$/.test(seg))
    .map((seg) => (/[a-z]/.test(seg) && seg === seg.toLowerCase() ? seg.replace(/[_-]+/g, " ") : seg))
    .join(" ");
}

function callOf(summary: string): { method: string; path: string } {
  const inner = /^[\w-]+ \((.*)\)$/.exec(summary)?.[1] ?? "";
  const m = /^(GET|POST|PUT|PATCH|DELETE) (\S+)$/.exec(inner);
  return { method: m?.[1] ?? "", path: m?.[2] ?? "" };
}

export function stepLabel(step: Pick<ChatStep, "name" | "summary" | "title">): string {
  if (step.title) return step.title;
  const { method, path } = callOf(step.summary);
  if (step.name === "find_api_operation") return "Checked what the book can do";
  if ((step.name === "call_api_read" || step.name === "call_api_write") && path) {
    return step.name === "call_api_read" ? `Read ${pathWords(path)}` : callTitle(method, path);
  }
  return humanTool(step.name);
}

const REASONS: Record<string, string> = {
  notFound: "not found",
  forbidden: "you do not have permission for this",
  unauthorized: "you do not have permission for this",
  unavailable: "the service was not available",
};

export function failureReason(result: string | undefined): string {
  const kind = /"kind"\s*:\s*"(\w+)"/.exec(result ?? "")?.[1] ?? "";
  if (REASONS[kind]) return REASONS[kind];
  const first = /"message"\s*:\s*"((?:[^"\\]|\\.)*?[.!?])(?:\s|")/.exec(result ?? "")?.[1];
  if (first && (kind === "conflict" || kind === "rule")) return first.charAt(0).toLowerCase() + first.slice(1, -1);
  return "the book did not accept this request";
}

export function errorText(result: string | undefined): string {
  if (!result) return "";
  try {
    const v = JSON.parse(result) as Record<string, unknown>;
    if (typeof v.message === "string") return v.message;
  } catch {
    const m = /"message"\s*:\s*"((?:[^"\\]|\\.)*)/.exec(result);
    if (m) return m[1];
  }
  return result;
}

export function stepErrorText(result: string | undefined): string {
  const code = /"code"\s*:\s*"([\w.]+)"/.exec(result ?? "")?.[1] ?? "";
  if (code.startsWith("Mcp.")) return "The assistant asked the book for something in a way the book does not offer. Nothing was changed.";
  return errorText(result);
}

export interface PreviewField {
  label: string;
  value?: string;
  from?: string;
  to?: string;
}

export interface PreviewTable {
  columns: { label: string; numeric: boolean }[];
  rows: string[][];
  more?: number;
}

export interface WritePreview {
  title: string;
  posts: boolean;
  note: string;
  fields: PreviewField[];
  table: PreviewTable | null;
  entries: PreviewLine[];
  technical: string;
  legacy: boolean;
}

const isObj = (v: unknown): v is Record<string, unknown> => !!v && typeof v === "object" && !Array.isArray(v);

function technicalText(method: unknown, path: unknown, body: unknown): string {
  const head = typeof method === "string" && typeof path === "string" ? `${method} ${path}` : "";
  const json = body === undefined || body === null ? "" : JSON.stringify(body, null, 2);
  return [head, json].filter(Boolean).join("\n");
}

export function writePreview(preview: unknown): WritePreview | null {
  if (!isObj(preview)) return null;
  const p = preview;
  if (typeof p.title === "string") {
    const tech = isObj(p.technical) ? p.technical : {};
    const table = isObj(p.lines) && Array.isArray(p.lines.columns) && Array.isArray(p.lines.rows) ? (p.lines as unknown as PreviewTable) : null;
    const entries = Array.isArray(p.entries)
      ? p.entries.filter(isObj).map((e) => ({
          account: String(e.account_no ?? ""),
          name: String(e.account_name ?? ""),
          debit: String(e.debit ?? ""),
          credit: String(e.credit ?? ""),
        }))
      : [];
    return {
      title: p.title,
      posts: p.posts_to_ledger === true,
      note: typeof p.note === "string" ? p.note : "",
      fields: Array.isArray(p.fields) ? (p.fields.filter(isObj) as unknown as PreviewField[]) : [],
      table,
      entries,
      technical: technicalText(tech.method, tech.path, tech.body),
      legacy: false,
    };
  }
  if (typeof p.method !== "string" || typeof p.path !== "string") return null;
  const operation = typeof p.operation === "string" && p.operation.trim() ? p.operation.trim() : "";
  return {
    title: operation || callTitle(p.method, p.path),
    posts: p.posts_to_ledger === true,
    note: "",
    fields: [],
    table: null,
    entries: p.ledger_preview ? previewView(p.ledger_preview).lines : [],
    technical: technicalText(p.method, p.path, p.body),
    legacy: true,
  };
}

export function linkify(text: string, refs: Map<string, string>): string {
  if (refs.size === 0) return text;
  return text
    .split(/(```[\s\S]*?```|`[^`]*`|\[[^\]]*\]\([^)]*\))/)
    .map((part, i) => {
      if (i % 2 === 1) return part;
      return part.replace(/(^|[^\w.,/-])([A-Z0-9][A-Z0-9]*(?:-[A-Z0-9]+)*)(?=$|[^\w,/-]|[.,](?!\d))/g, (m, pre: string, tok: string) => {
        const path = refs.get(tok);
        return path ? `${pre}[${tok}](${path})` : m;
      });
    })
    .join("");
}

export function suggestionsFor(page: string | null, record: string | null): string[] {
  const p = (page ?? "").toLowerCase();
  const r = record ? ` ${record}` : "";
  if (record && /invoice|credit memo/.test(p))
    return [
      `Explain the G/L entries of${r}`,
      `How much is still open on${r}?`,
      `Is anything unusual about${r}?`,
      "Which documents are still drafts?",
    ];
  if (record && /customer|vendor/.test(p))
    return [
      `What is the balance of${r}?`,
      `Which invoices of${r} are overdue?`,
      `Summarize the last 3 months of${r}`,
      "Who owes us the most?",
    ];
  if (record && /account/.test(p))
    return [
      `Explain the movements on${r} this month`,
      `What is the balance of${r}?`,
      "Show the trial balance for this month",
      "Which entries were posted today?",
    ];
  if (/item|inventory/.test(p))
    return [
      "Which items are below zero or running low?",
      "What is the inventory value by location?",
      "Which receipts are not invoiced yet?",
      "Explain the cost of the last sale",
    ];
  if (/bank/.test(p))
    return [
      "What is the balance of each bank account?",
      "Which bank entries are not reconciled?",
      "Summarize this month's receipts and payments",
      "Any payments due this week?",
    ];
  return [
    "What is overdue for customers and vendors?",
    "Which documents are still drafts?",
    "Summarize this month's sales and purchases",
    "Show the trial balance for this month",
  ];
}

export function autoTitle(text: string): string {
  const line = text.replace(/\s+/g, " ").trim();
  return line.length > 40 ? `${line.slice(0, 39).trimEnd()}…` : line;
}

const MENTION_WORDS: Record<string, string> = { customer: "customer", vendor: "vendor", account: "G/L account", document: "document" };

export function plainMentions(text: string): string {
  return defaultDirectiveFormatter
    .parse(text)
    .map((seg) => (seg.kind === "mention" ? `${MENTION_WORDS[seg.type] ?? seg.type} ${seg.label}` : seg.text))
    .join("");
}

export function withQuote(text: string, quote: string | null | undefined): string {
  const q = quote?.trim();
  if (!q) return text;
  return `${q
    .split(/\r?\n/)
    .map((line) => `> ${line}`)
    .join("\n")}\n\n${text}`;
}
