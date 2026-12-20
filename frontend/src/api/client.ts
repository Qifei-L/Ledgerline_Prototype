
const TOKEN_KEY = "ledgerline-fluent.token";

export class ApiError extends Error {
  readonly status: number;
  readonly kind: string;
  readonly code?: string;

  constructor(status: number, kind: string, message: string, code?: string) {
    super(message);
    this.status = status;
    this.kind = kind;
    this.code = code;
  }
}

const workDates = new Map<string, string>();

export function setBookWorkDate(bookCode: string, date: string | null) {
  if (date && date.trim()) workDates.set(bookCode, date.trim());
  else workDates.delete(bookCode);
}

export function getBookWorkDate(bookCode: string): string | null {
  return workDates.get(bookCode) ?? null;
}

function workDateForPath(path: string): string | null {
  const m = /^books\/([^/]+)\//.exec(path);
  if (!m) return null;
  try {
    return workDates.get(decodeURIComponent(m[1])) ?? null;
  } catch {
    return workDates.get(m[1]) ?? null;
  }
}

export function getToken(): string | null {
  return localStorage.getItem(TOKEN_KEY);
}

export function setToken(token: string | null) {
  if (token) localStorage.setItem(TOKEN_KEY, token);
  else localStorage.removeItem(TOKEN_KEY);
}

export type Query = Record<string, string | number | undefined | null>;

const recordTags = new Map<string, string>();
const ROW_KEYS = ["id", "system_id", "draft_no", "no", "code", "rule_no"];

function rememberRowTags(path: string, data: unknown) {
  const rows = Array.isArray(data)
    ? data
    : data && typeof data === "object"
      ? Object.values(data as Record<string, unknown>).find(Array.isArray)
      : undefined;
  if (!Array.isArray(rows)) return;
  for (const row of rows) {
    if (!row || typeof row !== "object") continue;
    const r = row as Record<string, unknown>;
    if (typeof r.version !== "number") continue;
    for (const key of ROW_KEYS) {
      const k = r[key];
      if (typeof k !== "number" && typeof k !== "string") continue;
      const rowPath = `${path}/${encodeURIComponent(String(k))}`;
      recordTags.set(rowPath, `"v${r.version}"`);
      rememberChildMapTags(rowPath, r);
    }
  }
}

function rememberChildMapTags(rowPath: string, row: Record<string, unknown>) {
  for (const [field, value] of Object.entries(row)) {
    if (!value || typeof value !== "object" || Array.isArray(value)) continue;
    for (const [childKey, child] of Object.entries(value as Record<string, unknown>)) {
      const v = child && typeof child === "object" ? (child as Record<string, unknown>).version : undefined;
      if (typeof v === "number") {
        recordTags.set(`${rowPath}/${field}/${encodeURIComponent(childKey)}`, `"v${v}"`);
      }
    }
  }
}

const SHARED_VERSION_FLOOR = 1_000_000_000;

function followSharedTag(path: string, sent: string, next: string) {
  const n = Number(sent.replace(/^"v|"$/g, ""));
  if (!Number.isFinite(n) || n < SHARED_VERSION_FLOOR) return;
  const book = path.split("/").slice(0, 2).join("/") + "/";
  for (const [other, tag] of recordTags) {
    if (tag === sent && other.startsWith(book)) recordTags.set(other, next);
  }
}

function refreshParentTags(path: string, data: unknown) {
  const rec = data && typeof data === "object" ? (data as Record<string, unknown>) : {};
  const parts = path.split("/");
  for (let n = parts.length - 1; n > 2; n--) {
    const parent = parts.slice(0, n).join("/");
    if (!recordTags.has(parent)) continue;
    const own = ROW_KEYS.some((k) => rec[k] !== undefined && encodeURIComponent(String(rec[k])) === parts[n - 1]);
    if (typeof rec.version === "number" && own) recordTags.set(parent, `"v${rec.version}"`);
    else recordTags.delete(parent);
  }
}

function carriesVersion(body: unknown, query?: Query): boolean {
  if (query && query.expected_version !== undefined && query.expected_version !== null) return true;
  return (
    !!body &&
    typeof body === "object" &&
    "expected_version" in (body as Record<string, unknown>) &&
    (body as Record<string, unknown>).expected_version !== null &&
    (body as Record<string, unknown>).expected_version !== undefined
  );
}

export function buildUrl(path: string, query?: Query): string {
  let url = `/api/v1/${path}`;
  if (query) {
    const params = new URLSearchParams();
    for (const [k, v] of Object.entries(query)) {
      if (v !== undefined && v !== null && v !== "") params.set(k, String(v));
    }
    const qs = params.toString();
    if (qs) url += `?${qs}`;
  }
  return url;
}

export async function request<T>(
  path: string,
  options: { method?: string; body?: unknown; query?: Query; auth?: boolean; idempotencyKey?: string } = {},
): Promise<T> {
  const { method = "GET", body, query, auth = true, idempotencyKey } = options;
  const headers: Record<string, string> = { Accept: "application/json" };
  if (body !== undefined) headers["Content-Type"] = "application/json";
  const token = getToken();
  if (auth && token) headers.Authorization = `Bearer ${token}`;
  if (idempotencyKey) headers["Idempotency-Key"] = idempotencyKey;
  const wd = workDateForPath(path);
  if (wd) headers["X-Work-Date"] = wd;
  const writes = method === "PUT" || method === "PATCH" || method === "DELETE";
  const plainGet = method === "GET" && !buildUrl(path, query).includes("?");
  if (writes && !carriesVersion(body, query)) {
    const tag = recordTags.get(path);
    if (tag) headers["If-Match"] = tag;
  }

  const res = await fetch(buildUrl(path, query), {
    method,
    headers,
    credentials: "same-origin",
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (res.ok) {
    const tag = res.headers.get("etag");
    if (tag && writes && headers["If-Match"]) followSharedTag(path, headers["If-Match"], tag);
    if (tag && (plainGet || writes)) recordTags.set(path, tag);
    else if (method === "DELETE") recordTags.delete(path);
  }
  if (res.status === 204) return undefined as T;
  const isJson = (res.headers.get("content-type") ?? "").includes("application/json");
  if (!res.ok) {
    let kind = "http";
    let code: string | undefined;
    let message = res.statusText || `HTTP ${res.status}`;
    if (isJson) {
      const err = (await res.json().catch(() => ({}))) as { kind?: string; code?: string; message?: string };
      kind = err.kind ?? kind;
      code = err.code;
      message = err.message ?? message;
    } else {
      const text = (await res.text().catch(() => "")).trim();
      if (text) message = text;
    }
    if (res.status === 401 && auth) {
      setToken(null);
      window.dispatchEvent(new Event("ledgerline:signed-out"));
    } else if (res.status === 403 && code === "Control.MustChangePassword") {
      window.dispatchEvent(new Event("ledgerline:must-change-password"));
    }
    throw new ApiError(res.status, kind, message, code);
  }
  const data = isJson ? await res.json() : await res.text();
  if (method === "GET" && isJson) rememberRowTags(path, data);
  if (method === "POST" && isJson && data && typeof data === "object" && !Array.isArray(data)) rememberRowTags(path, [data]);
  const readsOnly = method === "GET" || (method === "POST" && /\/preview$/.test(path));
  if (!readsOnly) refreshParentTags(path, data);
  return data as T;
}

export interface Page<T> {
  rows: T[];
  total: number;
  nextOffset: number | null;
}

export async function requestPage<T, B = T[]>(
  path: string,
  options: { query?: Query; rows?: (body: B) => T[] } = {},
): Promise<Page<T>> {
  const headers: Record<string, string> = { Accept: "application/json" };
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  const wd = workDateForPath(path);
  if (wd) headers["X-Work-Date"] = wd;
  const res = await fetch(buildUrl(path, options.query), { headers, credentials: "same-origin" });
  if (!res.ok) {
    let kind = "http";
    let code: string | undefined;
    let message = res.statusText || `HTTP ${res.status}`;
    if ((res.headers.get("content-type") ?? "").includes("application/json")) {
      const err = (await res.json().catch(() => ({}))) as { kind?: string; code?: string; message?: string };
      kind = err.kind ?? kind;
      code = err.code;
      message = err.message ?? message;
    }
    if (res.status === 401) {
      setToken(null);
      window.dispatchEvent(new Event("ledgerline:signed-out"));
    } else if (res.status === 403 && code === "Control.MustChangePassword") {
      window.dispatchEvent(new Event("ledgerline:must-change-password"));
    }
    throw new ApiError(res.status, kind, message, code);
  }
  const body = (await res.json()) as B;
  const rows = options.rows ? options.rows(body) : (body as unknown as T[]);
  rememberRowTags(path, rows);
  const totalHeader = res.headers.get("x-total-count");
  const nextHeader = res.headers.get("x-next-offset");
  const total = totalHeader === null ? rows.length : Number(totalHeader);
  const nextOffset = nextHeader === null || nextHeader === "" ? null : Number(nextHeader);
  return { rows, total: Number.isFinite(total) ? total : rows.length, nextOffset: Number.isFinite(nextOffset) ? nextOffset : null };
}

export interface ApiFile {
  blob: Blob;
  name: string;
}

export function fileName(disposition: string | null, fallback: string): string {
  if (!disposition) return fallback;
  const star = /filename\*\s*=\s*(?:UTF-8'')?([^;]+)/i.exec(disposition);
  if (star) return decodeURIComponent(star[1].trim().replace(/^"|"$/g, ""));
  const plain = /filename\s*=\s*("([^"]*)"|[^;]+)/i.exec(disposition);
  if (plain) return (plain[2] ?? plain[1]).trim();
  return fallback;
}

export async function requestFile(path: string, query?: Query): Promise<ApiFile> {
  const headers: Record<string, string> = {};
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  const wd = workDateForPath(path);
  if (wd) headers["X-Work-Date"] = wd;
  const res = await fetch(buildUrl(path, query), { headers, credentials: "same-origin" });
  if (!res.ok) {
    let kind = "http";
    let code: string | undefined;
    let message = res.statusText || `HTTP ${res.status}`;
    if ((res.headers.get("content-type") ?? "").includes("application/json")) {
      const err = (await res.json().catch(() => ({}))) as { kind?: string; code?: string; message?: string };
      kind = err.kind ?? kind;
      code = err.code;
      message = err.message ?? message;
    }
    if (res.status === 401) {
      setToken(null);
      window.dispatchEvent(new Event("ledgerline:signed-out"));
    }
    throw new ApiError(res.status, kind, message, code);
  }
  const fallback = path.split("/").pop() ?? "file";
  return { blob: await res.blob(), name: fileName(res.headers.get("content-disposition"), fallback) };
}

export const book = (code: string) => `books/${encodeURIComponent(code)}`;

export async function uploadFile<T>(path: string, file: Blob, query?: Query): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json", "Content-Type": "application/octet-stream" };
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  const res = await fetch(buildUrl(path, query), { method: "POST", headers, credentials: "same-origin", body: file });
  const isJson = (res.headers.get("content-type") ?? "").includes("application/json");
  if (!res.ok) {
    let kind = "http";
    let code: string | undefined;
    let message = res.statusText || `HTTP ${res.status}`;
    if (isJson) {
      const err = (await res.json().catch(() => ({}))) as { kind?: string; code?: string; message?: string };
      kind = err.kind ?? kind;
      code = err.code;
      message = err.message ?? message;
    }
    if (res.status === 401) {
      setToken(null);
      window.dispatchEvent(new Event("ledgerline:signed-out"));
    }
    throw new ApiError(res.status, kind, message, code);
  }
  return (await res.json()) as T;
}

export async function uploadMultipart<T>(path: string, formData: FormData, query?: Query): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json" };
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  const wd = workDateForPath(path);
  if (wd) headers["X-Work-Date"] = wd;
  const res = await fetch(buildUrl(path, query), {
    method: "POST",
    headers,
    credentials: "same-origin",
    body: formData,
  });
  const isJson = (res.headers.get("content-type") ?? "").includes("application/json");
  if (!res.ok) {
    let kind = "http";
    let code: string | undefined;
    let message = res.statusText || `HTTP ${res.status}`;
    if (isJson) {
      const err = (await res.json().catch(() => ({}))) as { kind?: string; code?: string; message?: string };
      kind = err.kind ?? kind;
      code = err.code;
      message = err.message ?? message;
    }
    if (res.status === 401) {
      setToken(null);
      window.dispatchEvent(new Event("ledgerline:signed-out"));
    }
    throw new ApiError(res.status, kind, message, code);
  }
  return (await res.json()) as T;
}
