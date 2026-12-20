interface Ymd {
  y: number;
  m: number;
  d: number;
}

function parse(iso: string): Ymd {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!m) throw new Error(`not a date: "${iso}"`);
  return { y: Number(m[1]), m: Number(m[2]), d: Number(m[3]) };
}

function text(v: Ymd): string {
  return `${String(v.y).padStart(4, "0")}-${String(v.m).padStart(2, "0")}-${String(v.d).padStart(2, "0")}`;
}

function daysIn(y: number, m: number): number {
  return new Date(Date.UTC(y, m, 0)).getUTCDate();
}

function addMonths(y: number, m: number, n: number): { y: number; m: number } {
  const i = y * 12 + (m - 1) + n;
  return { y: Math.floor(i / 12), m: (i % 12) + 1 };
}

function isMonthEnd(v: Ymd): boolean {
  return v.d === daysIn(v.y, v.m);
}

function addDays(v: Ymd, n: number): Ymd {
  const t = new Date(Date.UTC(v.y, v.m - 1, v.d + n));
  return { y: t.getUTCFullYear(), m: t.getUTCMonth() + 1, d: t.getUTCDate() };
}

function shiftMonths(v: Ymd, n: number): Ymd {
  const { y, m } = addMonths(v.y, v.m, n);
  const last = daysIn(y, m);
  return { y, m, d: isMonthEnd(v) ? last : Math.min(v.d, last) };
}

export function shiftPeriod(from: string | null, to: string, step: 1 | -1): { from: string | null; to: string } {
  const end = parse(to);
  if (from === null) return { from: null, to: text(shiftMonths(end, step)) };
  const start = parse(from);
  if (start.d === 1 && isMonthEnd(end)) {
    const months = (end.y - start.y) * 12 + (end.m - start.m) + 1;
    return { from: text(shiftMonths(start, step * months)), to: text(shiftMonths(end, step * months)) };
  }
  const days = Math.round((Date.UTC(end.y, end.m - 1, end.d) - Date.UTC(start.y, start.m - 1, start.d)) / 86_400_000) + 1;
  return { from: text(addDays(start, step * days)), to: text(addDays(end, step * days)) };
}

let bookOffsetMinutes: number | null = null;
let activeBook: string | null = null;

function offsetMinutes(tz: string | null | undefined): number | null {
  const v = (tz ?? "").trim().toUpperCase().replace(/^(UTC|GMT)\s*/, "");
  if (v === "" && (tz ?? "").trim() !== "") return 0;
  if (v === "Z") return 0;
  const m = /^([+-])(\d{1,2}):?(\d{2})$/.exec(v);
  if (!m) return null;
  const n = Number(m[2]) * 60 + Number(m[3]);
  return m[1] === "-" ? -n : n;
}

const tzKey = (book: string) => `ll.tz.${book}`;

export function applyBookTimeZone(book: string | null) {
  activeBook = book;
  if (!book) {
    bookOffsetMinutes = null;
    return;
  }
  bookOffsetMinutes = offsetMinutes(localStorage.getItem(tzKey(book)));
}

export function rememberBookTimeZone(book: string, tz: string | null | undefined) {
  const n = offsetMinutes(tz);
  if (n === null) localStorage.removeItem(tzKey(book));
  else localStorage.setItem(tzKey(book), tz as string);
  bookOffsetMinutes = n;
}

export function today(): string {
  if (bookOffsetMinutes !== null) {
    const t = new Date(Date.now() + bookOffsetMinutes * 60000);
    return text({ y: t.getUTCFullYear(), m: t.getUTCMonth() + 1, d: t.getUTCDate() });
  }
  const t = new Date();
  return text({ y: t.getFullYear(), m: t.getMonth() + 1, d: t.getDate() });
}

export function yearStart(iso: string): string {
  return `${iso.slice(0, 4)}-01-01`;
}

export function yearEnd(iso: string): string {
  return `${iso.slice(0, 4)}-12-31`;
}

export function monthOf(iso: string): { from: string; to: string } {
  const v = parse(iso);
  return {
    from: text({ y: v.y, m: v.m, d: 1 }),
    to: text({ y: v.y, m: v.m, d: daysIn(v.y, v.m) }),
  };
}

export function shiftMonth(range: { from: string; to: string }, step: 1 | -1): { from: string; to: string } {
  const next = shiftPeriod(range.from, range.to, step);
  return { from: next.from ?? range.from, to: next.to };
}

const SHORT_MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

export function monthEndsUpTo(to: string, count: number): string[] {
  const out = [to];
  let month = monthOf(to);
  for (let i = 1; i < count; i++) {
    month = shiftMonth(month, -1);
    out.unshift(month.to);
  }
  return out;
}

export function monthLabel(iso: string): string {
  const v = parse(iso);
  const name = `${SHORT_MONTHS[v.m - 1]} ${v.y}`;
  return v.d === daysIn(v.y, v.m) ? name : `${v.d} ${name}`;
}

export function yearOf(iso: string): { from: string; to: string } {
  return { from: yearStart(iso), to: yearEnd(iso) };
}

export function quarterOf(iso: string): { from: string; to: string } {
  const v = parse(iso);
  const first = Math.floor((v.m - 1) / 3) * 3 + 1;
  return { from: text({ y: v.y, m: first, d: 1 }), to: text({ y: v.y, m: first + 2, d: daysIn(v.y, first + 2) }) };
}

const LONG_MONTHS = [
  "January",
  "February",
  "March",
  "April",
  "May",
  "June",
  "July",
  "August",
  "September",
  "October",
  "November",
  "December",
];

export function longDate(iso: string): string {
  const v = parse(iso);
  return `${v.d} ${LONG_MONTHS[v.m - 1]} ${v.y}`;
}

export function defaultPeriod(now: string = today()): { from: string; to: string } {
  return { from: yearStart(now), to: now };
}

export function defaultAsOf(now: string = today()): string {
  return now;
}

export function isIsoDate(v: string): boolean {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v.trim());
  if (!m) return false;
  const y = Number(m[1]);
  const mo = Number(m[2]);
  const d = Number(m[3]);
  return mo >= 1 && mo <= 12 && d >= 1 && d <= daysIn(y, mo);
}

export function isoToDate(iso: string): Date | null {
  if (!isIsoDate(iso)) return null;
  const v = parse(iso.trim());
  return new Date(v.y, v.m - 1, v.d);
}

export function dateToIso(d: Date): string {
  return text({ y: d.getFullYear(), m: d.getMonth() + 1, d: d.getDate() });
}

export interface DatePreset {
  id: string;
  label: string;
  from: string;
  to: string;
}

export function datePresets(asOf: boolean, now: string = today()): DatePreset[] {
  const month = monthOf(now);
  const lastMonth = shiftMonth(month, -1);
  const lastYear = yearOf(`${Number(now.slice(0, 4)) - 1}-01-01`);
  const quarter = quarterOf(now);
  if (asOf)
    return [
      { id: "today", label: "Today", from: now, to: now },
      { id: "month", label: "End of this month", ...month },
      { id: "quarter", label: "End of this quarter", ...quarter },
      { id: "last-month", label: "End of last month", ...lastMonth },
      { id: "last-year", label: "End of last year", ...lastYear },
    ];
  return [
    { id: "month", label: "This month", ...month },
    { id: "quarter", label: "This quarter", ...quarter },
    { id: "ytd", label: "Year to date", from: yearStart(now), to: now },
    { id: "last-month", label: "Last month", ...lastMonth },
    { id: "last-year", label: "Last year", ...lastYear },
  ];
}

export function presetOf(presets: DatePreset[], from: string | null, to: string, asOf: boolean): DatePreset | null {
  return presets.find((p) => p.to === to && (asOf || p.from === from)) ?? null;
}

export const POSTING_DATE_INFO = "The date the entries are posted on. It decides the accounting period, and the period must be open.";

function pad2(n: number): string {
  return String(n).padStart(2, "0");
}

function offsetText(minutes: number): string {
  const sign = minutes < 0 ? "-" : "+";
  const a = Math.abs(minutes);
  return `UTC${sign}${pad2(Math.floor(a / 60))}:${pad2(a % 60)}`;
}

export const DATE_TIME_COLUMN = { width: 210, minWidth: 210 };

export function bookDateTime(value: string | null | undefined, book?: string | null): string {
  if (!value) return "";
  const naive = /^\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}(:\d{2}(\.\d+)?)?$/.test(value.trim());
  const at = new Date(naive ? `${value.trim().replace(" ", "T")}Z` : value);
  if (Number.isNaN(at.getTime())) return value;
  const code = book === undefined ? activeBook : book;
  const tz = code ? localStorage.getItem(tzKey(code)) : null;
  const offset = offsetMinutes(tz);
  if (offset !== null) {
    const t = new Date(at.getTime() + offset * 60000);
    return `${t.getUTCFullYear()}-${pad2(t.getUTCMonth() + 1)}-${pad2(t.getUTCDate())} ${pad2(t.getUTCHours())}:${pad2(t.getUTCMinutes())} ${offsetText(offset)}`;
  }
  if (tz) {
    try {
      const parts = new Intl.DateTimeFormat("en-CA", {
        timeZone: tz,
        year: "numeric",
        month: "2-digit",
        day: "2-digit",
        hour: "2-digit",
        minute: "2-digit",
        hourCycle: "h23",
      }).formatToParts(at);
      const get = (k: string) => parts.find((p) => p.type === k)?.value ?? "";
      return `${get("year")}-${get("month")}-${get("day")} ${get("hour")}:${get("minute")} ${tz}`;
    } catch {
      return value;
    }
  }
  const local = -at.getTimezoneOffset();
  return `${at.getFullYear()}-${pad2(at.getMonth() + 1)}-${pad2(at.getDate())} ${pad2(at.getHours())}:${pad2(at.getMinutes())} ${offsetText(local)}`;
}
