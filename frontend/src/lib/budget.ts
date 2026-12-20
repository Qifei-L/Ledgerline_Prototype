import { formatDecimal, parseDecimal } from "./format";

export type BudgetPeriodType = "day" | "week" | "month" | "quarter" | "year";

export const PERIOD_TYPES: { value: BudgetPeriodType; text: string }[] = [
  { value: "day", text: "Day" },
  { value: "week", text: "Week" },
  { value: "month", text: "Month" },
  { value: "quarter", text: "Quarter" },
  { value: "year", text: "Year" },
];

export const PERIOD_LENGTH: Record<BudgetPeriodType, string> = {
  day: "1D",
  week: "1W",
  month: "1M",
  quarter: "1Q",
  year: "1Y",
};

export const SET_SIZE = 12;

const MONTHS = [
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

function parts(iso: string): { y: number; m: number; d: number } {
  const [y, m, d] = iso.split("-").map(Number);
  return { y, m, d };
}

function iso(dt: Date): string {
  const y = dt.getUTCFullYear();
  const m = String(dt.getUTCMonth() + 1).padStart(2, "0");
  const d = String(dt.getUTCDate()).padStart(2, "0");
  return `${String(y).padStart(4, "0")}-${m}-${d}`;
}

export function periodStart(date: string, type: BudgetPeriodType): string {
  const { y, m, d } = parts(date);
  switch (type) {
    case "day":
      return date;
    case "week": {
      const dt = new Date(Date.UTC(y, m - 1, d));
      dt.setUTCDate(dt.getUTCDate() - ((dt.getUTCDay() + 6) % 7));
      return iso(dt);
    }
    case "month":
      return iso(new Date(Date.UTC(y, m - 1, 1)));
    case "quarter":
      return iso(new Date(Date.UTC(y, Math.floor((m - 1) / 3) * 3, 1)));
    case "year":
      return iso(new Date(Date.UTC(y, 0, 1)));
  }
}

export function shiftPeriods(start: string, type: BudgetPeriodType, n: number): string {
  const { y, m, d } = parts(start);
  const dt = new Date(Date.UTC(y, m - 1, d));
  switch (type) {
    case "day":
      dt.setUTCDate(dt.getUTCDate() + n);
      break;
    case "week":
      dt.setUTCDate(dt.getUTCDate() + 7 * n);
      break;
    case "month":
      dt.setUTCMonth(dt.getUTCMonth() + n);
      break;
    case "quarter":
      dt.setUTCMonth(dt.getUTCMonth() + 3 * n);
      break;
    case "year":
      dt.setUTCFullYear(dt.getUTCFullYear() + n);
      break;
  }
  return iso(dt);
}

export function periodName(from: string, type: BudgetPeriodType): string {
  const { y, m, d } = parts(from);
  switch (type) {
    case "day":
      return from;
    case "week": {
      const jan4 = new Date(Date.UTC(y, 0, 4));
      const week1 = new Date(jan4);
      week1.setUTCDate(jan4.getUTCDate() - ((jan4.getUTCDay() + 6) % 7));
      const days = (Date.UTC(y, m - 1, d) - week1.getTime()) / 86400000;
      return `Week ${Math.floor(days / 7) + 1}`;
    }
    case "month":
      return MONTHS[m - 1];
    case "quarter":
      return `Q${Math.floor((m - 1) / 3) + 1} ${y}`;
    case "year":
      return String(y);
  }
}

export type RoundingFactor = "none" | "1" | "1000" | "1000000";

export const ROUNDING_FACTORS: { value: RoundingFactor; text: string }[] = [
  { value: "none", text: "None" },
  { value: "1", text: "1" },
  { value: "1000", text: "1000" },
  { value: "1000000", text: "1000000" },
];

export function roundedAmount(value: string, factor: RoundingFactor): string {
  if (value.trim() === "") return "";
  const d = parseDecimal(value);
  if (factor === "none") return formatDecimal(d);
  const target = factor === "1" ? 0 : 1;
  const exp = factor === "1" ? 0 : factor === "1000" ? 3 : 6;
  const num = d.units * 10n ** BigInt(target);
  const den = 10n ** BigInt(d.scale + exp);
  const neg = num < 0n;
  const abs = neg ? -num : num;
  let q = abs / den;
  if ((abs % den) * 2n >= den) q += 1n;
  return formatDecimal({ units: neg ? -q : q, scale: target }, target);
}

export function cleanAmount(text: string): string {
  return text.replace(/,/g, "").trim();
}

export function accountFilterMatches(code: string, filter: string): boolean {
  const f = filter.trim();
  if (f === "") return true;
  return f.split("|").some((raw) => {
    const part = raw.trim();
    if (part === "") return false;
    const range = part.split("..");
    if (range.length === 2) {
      const [lo, hi] = range.map((x) => x.trim());
      return (lo === "" || code >= lo) && (hi === "" || code <= hi);
    }
    if (part.includes("*")) {
      const re = new RegExp(`^${part.split("*").map((x) => x.replace(/[.+?^${}()[\]\\]/g, "\\$&")).join(".*")}$`, "i");
      return re.test(code);
    }
    return code.toLowerCase() === part.toLowerCase();
  });
}

function csvCell(v: string): string {
  return /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
}

export function toCsv(rows: string[][]): string {
  return `﻿${rows.map((r) => r.map(csvCell).join(",")).join("\r\n")}\r\n`;
}

export function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [];
  let cell = "";
  let quoted = false;
  const src = text.replace(/^﻿/, "");
  for (let i = 0; i < src.length; i++) {
    const c = src[i];
    if (quoted) {
      if (c === '"' && src[i + 1] === '"') {
        cell += '"';
        i++;
      } else if (c === '"') quoted = false;
      else cell += c;
    } else if (c === '"') quoted = true;
    else if (c === ",") {
      row.push(cell);
      cell = "";
    } else if (c === "\n" || c === "\r") {
      if (c === "\r" && src[i + 1] === "\n") i++;
      row.push(cell);
      rows.push(row);
      row = [];
      cell = "";
    } else cell += c;
  }
  if (cell !== "" || row.length > 0) {
    row.push(cell);
    rows.push(row);
  }
  return rows.filter((r) => r.some((x) => x.trim() !== ""));
}
