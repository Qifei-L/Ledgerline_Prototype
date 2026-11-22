// The page description the server serves (GET /api/ui/pages/{id}; Slint/src/desc.rs) — only the parts these pages use.
import Decimal from "decimal.js";
import { text, type Row } from "./api";

export interface Option { value: string; label: string }
export interface Lookup {
  source: string;
  value: string;
  label: string;
  params?: Record<string, string>;
  labelTo?: string;
  /** One list over several kinds (a journal's 账户: customers, vendors, G/L, banks): the source read once per kind, the
   *  kind's value put in the param written `{typeTo}`; a pick sets the row's `typeTo` column; `tag` marks the option. */
  types?: { value: string; tag: string }[];
  typeTo?: string;
  /** A param that must be filled before the list means anything (else `needsText` shows, nothing is read). */
  needs?: string;
  needsText?: string;
}

export interface Column {
  key: string;
  title: string;
  kind: string;
  width?: string;
  /** Default width in px; none: the column takes the room left (the description text). */
  w?: number;
  importance?: string;
  hint?: string;
  edit?: string;
  lookup?: Lookup;
  /** A lookup cell that shows and edits "code name" (the code is what is written). Web only. */
  showLabel?: boolean;
  options?: Option[];
  required?: boolean;
  carry?: boolean;
  default?: string;
  sign?: string;
  sum?: boolean;
  blankText?: string;
  blankZero?: boolean;
  /** FactBox rows: bold; hidden when blank; opens a page. */
  strong?: boolean;
  hideIfEmpty?: boolean;
  link?: { page: string; params?: Record<string, string> };
}

/** A FactBox (Slint/src/desc.rs FactBox): label / value rows read from the page's record, or, with `source`, from its
 *  own data source with params filled from the current row (`when`: the row's fields must hold these values). */
export interface FactBox {
  key: string;
  title: string;
  kind?: string;
  hint?: string;
  rows: Column[];
  note?: string;
  links?: { title: string; link: { page: string; params?: Record<string, string> } }[];
  source?: { name: string; params?: Record<string, string> };
  when?: Record<string, string>;
  /** Shown when the row has nothing for this box. */
  empty?: string;
}

export interface Filter {
  key: string;
  kind: string;
  title: string;
  default?: string;
  width?: number;
  hint?: string;
  placeholder?: string;
  lookup?: Lookup;
  options?: Option[];
  /** A lookup filter that picks what the entry grid is for (web only): only rows whose `rowField` is the picked value
   *  (or blank) show, new rows get it (the write's params); no blank option, the default comes from the rows. */
  rowField?: string;
  /** Web: the options show their value only; the picked one's label stands beside the box in grey (a batch: 收款 · 2 行未过账). */
  labelAside?: boolean;
}

export interface Action {
  key: string;
  title: string;
  kind?: string;
  action?: string;
  params?: Record<string, string>;
  if?: string;
  placeholder?: boolean;
  row?: boolean;
  /** Actions with the same group become one drop-down, where the first of them stands. */
  group?: string;
  /** Web: also a button of its own beside the menus (BC: Promoted); 过账 is the primary one. */
  promoted?: boolean;
  bcName?: string;
  link?: { page: string; params?: Record<string, string> };
}

export interface Page {
  id: string;
  type: string;
  path: string;
  title: string;
  bcName?: string;
  description?: string;
  source: { name: string; params?: Record<string, string>; paging?: string };
  entry?: string;
  editable?: boolean;
  write?: { name: string; key: string[]; params?: Record<string, string> };
  filters?: Filter[];
  columns: Column[];
  /** A journal's footer (BC: Account Name, Balance, ...), read from the data's record. */
  footer?: Column[];
  actions?: Action[];
  rowStyle?: { muted?: string };
  empty?: string;
  factboxes?: FactBox[];
}

/** Company settings the formatting needs (set by the shell from GET data/companies). */
export const company = { decimals: 2 };

/** `{key}` templates filled from the given values. */
export function fill(tpl: Record<string, string> | undefined, ...from: Record<string, unknown>[]): Record<string, string> {
  const out: Record<string, string> = {};
  for (const [k, t] of Object.entries(tpl ?? {}))
    out[k] = t.replace(/\{([^}]*)\}/g, (_, name: string) => {
      for (const f of from) if (f[name] !== undefined && f[name] !== null) return text(f[name]);
      return "";
    });
  return out;
}

export const isMoney = (c: Column) => c.kind === "money" || c.kind === "amount";
export const isNumeric = (c: Column) => isMoney(c) || c.kind === "int" || c.kind === "qty" || c.kind === "number";

/** "1234.5" → "1,234.50"; blank stays blank. Exact: decimal.js, never a float. */
export function fmtMoney(v: Decimal.Value | null | undefined, decimals = company.decimals): string {
  if (v === null || v === undefined || v === "") return "";
  let d: Decimal;
  try {
    d = new Decimal(v);
  } catch {
    return String(v);
  }
  const [int, frac] = d.toFixed(decimals).split(".");
  const neg = int.startsWith("-");
  const digits = neg ? int.slice(1) : int;
  return (neg ? "-" : "") + digits.replace(/\B(?=(\d{3})+(?!\d))/g, ",") + (frac ? "." + frac : "");
}

/** A typed amount ("1,234.5") as a Decimal; null when blank, undefined when unreadable. */
export function parseAmount(t: string): Decimal | null | undefined {
  const s = t.replace(/[,\s]/g, "");
  if (s === "") return null;
  try {
    return new Decimal(s);
  } catch {
    return undefined;
  }
}

/** What a read-only cell shows. */
export function cellText(c: Column, row: Row): string {
  const v = row[c.key];
  if (isMoney(c)) {
    if (v === null || v === undefined || v === "") return "";
    if (c.blankZero && new Decimal(text(v)).isZero()) return "";
    return fmtMoney(text(v));
  }
  const t = text(v);
  if (t === "" && c.blankText) return c.blankText;
  return t;
}

// ---------- dates ----------

const pad = (n: number) => String(n).padStart(2, "0");
const iso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
export const workDate = () => iso(new Date());

function ymd(y: number, m: number, d: number): string | null {
  const x = new Date(y, m - 1, d);
  return x.getFullYear() === y && x.getMonth() === m - 1 && x.getDate() === d ? iso(x) : null;
}

/** "2026-01-31", "2026/1/31", "20260131", "260131", "0131", "1-31", "31", "t" → "yyyy-mm-dd" (Slint/src/dates.rs).
 *  Empty stays empty; unreadable → null. */
export function parseDate(input: string): string | null {
  const s = input.trim().toLowerCase();
  if (!s) return "";
  const now = new Date();
  if (s === "t" || s === "today" || s === "今天") return iso(now);
  const parts = s.split(/[-/.]/);
  const n = (p: string) => (/^\d+$/.test(p) ? parseInt(p, 10) : NaN);
  if (parts.length === 3) {
    const y = n(parts[0]);
    return ymd(y < 100 ? 2000 + y : y, n(parts[1]), n(parts[2]));
  }
  if (parts.length === 2) return ymd(now.getFullYear(), n(parts[0]), n(parts[1]));
  if (!/^\d+$/.test(s)) return null;
  switch (s.length) {
    case 1:
    case 2:
      return ymd(now.getFullYear(), now.getMonth() + 1, n(s));
    case 4:
      return ymd(now.getFullYear(), n(s.slice(0, 2)), n(s.slice(2)));
    case 6:
      return ymd(2000 + n(s.slice(0, 2)), n(s.slice(2, 4)), n(s.slice(4)));
    case 8:
      return ymd(n(s.slice(0, 4)), n(s.slice(4, 6)), n(s.slice(6)));
  }
  return null;
}

export const PERIODS = ["本月", "上月", "本季", "本年", "上年", "全部"];

/** A period preset → [from, to]; 全部 is ["", ""]. */
export function periodRange(name: string): [string, string] {
  const now = new Date();
  const y = now.getFullYear(), m = now.getMonth() + 1;
  const end = (yy: number, mm: number) => iso(new Date(yy, mm, 0));
  switch (name) {
    case "本月":
      return [ymd(y, m, 1)!, end(y, m)];
    case "上月": {
      const [py, pm] = m === 1 ? [y - 1, 12] : [y, m - 1];
      return [ymd(py, pm, 1)!, end(py, pm)];
    }
    case "本季": {
      const q = Math.floor((m - 1) / 3) * 3 + 1;
      return [ymd(y, q, 1)!, end(y, q + 2)];
    }
    case "本年":
      return [ymd(y, 1, 1)!, end(y, 12)];
    case "上年":
      return [ymd(y - 1, 1, 1)!, end(y - 1, 12)];
  }
  return ["", ""];
}
