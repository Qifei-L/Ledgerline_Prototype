// The prototype API under /api/ui (Ledgerline.Prototypes/GeneralLedger/UiPages.cs, UiData.cs, UiWrite.cs).
// Numbers with a fraction are kept as the text the server sent ("150.25"), so amounts never pass through a float;
// whole numbers stay numbers (line numbers, entry numbers).

export type Row = Record<string, unknown>;

/** A refused write or run: the server's message and, for a field-level error, the field it is about. */
export class Refusal extends Error {
  constructor(message: string, public field: string) {
    super(message);
  }
}

type Reviver = (key: string, value: unknown, ctx?: { source?: string }) => unknown;
const exact: Reviver = (_k, v, ctx) => {
  if (typeof v !== "number") return v;
  const src = ctx?.source ?? String(v);
  return /^-?\d+$/.test(src) && Number.isSafeInteger(v) ? v : src;
};

async function send(method: string, path: string, body?: unknown): Promise<any> {
  let res: Response;
  try {
    res = await fetch(path, {
      method,
      headers: { Accept: "application/json", "Accept-Language": "zh-CN", ...(body ? { "Content-Type": "application/json" } : {}) },
      body: body ? JSON.stringify(body) : undefined,
    });
  } catch (e) {
    throw new Refusal(`连不上服务器：${(e as Error).message}`, "");
  }
  const text = await res.text();
  let json: any = null;
  try {
    json = text ? JSON.parse(text, exact as any) : null;
  } catch {
    throw new Refusal(`服务器返回的内容读不懂（HTTP ${res.status}）`, "");
  }
  if (!res.ok) throw new Refusal(json?.error ?? `HTTP ${res.status}`, json?.field ?? "");
  return json;
}

export const enc = encodeURIComponent;

export function query(params: Record<string, string>): string {
  const q = Object.entries(params).filter(([, v]) => v !== "").map(([k, v]) => `${enc(k)}=${enc(v)}`);
  return q.length ? "?" + q.join("&") : "";
}

export const getJson = (path: string) => send("GET", path);
export const getData = (source: string, params: Record<string, string> = {}) => send("GET", `/api/ui/data/${enc(source)}${query(params)}`);
export const write = (name: string, body: { op: string; key: unknown; values: Record<string, unknown>; params: Record<string, string> }) =>
  send("POST", `/api/ui/write/${enc(name)}`, body);
export const run = (action: string, params: Record<string, string>, preview: boolean) =>
  send("POST", `/api/ui/run/${enc(action)}`, { params, preview });

/** A lookup's options (value, label), fetched once per path. */
const lookups = new Map<string, Promise<[string, string][]>>();
export function lookupOptions(source: string, params: Record<string, string>, value: string, label: string): Promise<[string, string][]> {
  const path = `/api/ui/data/${enc(source)}${query(params)}`;
  let p = lookups.get(path);
  if (!p) {
    p = getJson(path).then((j) =>
      ((j?.rows ?? []) as Row[]).map((r) => [text(r[value]), text(r[label])] as [string, string]).filter(([v]) => v !== ""),
    );
    p.catch(() => lookups.delete(path));
    lookups.set(path, p);
  }
  return p;
}
/** After a write the lookups may have changed (a new batch, a document now applied). */
export const forgetLookups = () => lookups.clear();
/** One source's lists (a journal's batches: their line counts changed). */
export function forgetLookup(source: string) {
  const at = `/api/ui/data/${enc(source)}`;
  for (const k of [...lookups.keys()]) if (k === at || k.startsWith(at + "?")) lookups.delete(k);
}

export const text = (v: unknown): string => (v === null || v === undefined ? "" : String(v));
