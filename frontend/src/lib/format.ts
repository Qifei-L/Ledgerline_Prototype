
export interface Decimal {
  units: bigint;
  scale: number;
}

export function parseDecimal(value: string): Decimal {
  const s = value.trim();
  const m = /^([+-]?)(\d*)(?:\.(\d*))?$/.exec(s);
  if (!m || (m[2] === "" && (m[3] ?? "") === "")) throw new Error(`not a decimal: "${value}"`);
  const [, sign, whole, frac = ""] = m;
  const units = BigInt((whole || "0") + frac);
  return { units: sign === "-" ? -units : units, scale: frac.length };
}

function rescale(d: Decimal, scale: number): bigint {
  return d.units * 10n ** BigInt(scale - d.scale);
}

export function sumDecimals(values: string[]): Decimal {
  const parsed = values.filter((v) => v.trim() !== "").map(parseDecimal);
  const scale = Math.max(0, ...parsed.map((d) => d.scale));
  return { units: parsed.reduce((acc, d) => acc + rescale(d, scale), 0n), scale };
}

export function subtractDecimals(a: Decimal, b: Decimal): Decimal {
  const scale = Math.max(a.scale, b.scale);
  return { units: rescale(a, scale) - rescale(b, scale), scale };
}

export function isZero(d: Decimal): boolean {
  return d.units === 0n;
}

export function formatDecimal(d: Decimal, minDecimals = 2): string {
  const neg = d.units < 0n;
  const digits = (neg ? -d.units : d.units).toString().padStart(d.scale + 1, "0");
  const whole = digits.slice(0, digits.length - d.scale).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  let frac = digits.slice(digits.length - d.scale).replace(/0+$/, "");
  frac = frac.padEnd(minDecimals, "0");
  return `${neg ? "-" : ""}${whole}${frac ? `.${frac}` : ""}`;
}

export function decimalText(d: Decimal): string {
  const neg = d.units < 0n;
  const digits = (neg ? -d.units : d.units).toString().padStart(d.scale + 1, "0");
  const whole = digits.slice(0, digits.length - d.scale);
  const frac = digits.slice(digits.length - d.scale).replace(/0+$/, "");
  return `${neg ? "-" : ""}${whole}${frac ? `.${frac}` : ""}`;
}

const currencyScales = new Map<string, number>();

const scalesKey = (book: string) => `ll.currencyScales.${book}`;

function setScales(list: readonly { code: string; scale: number }[]) {
  currencyScales.clear();
  for (const c of list) currencyScales.set(c.code.toUpperCase(), c.scale);
}

export function applyBookCurrencyScales(book: string | null) {
  if (!book) {
    currencyScales.clear();
    return;
  }
  try {
    setScales(JSON.parse(localStorage.getItem(scalesKey(book)) ?? "[]") as { code: string; scale: number }[]);
  } catch {
    currencyScales.clear();
  }
}

export function rememberCurrencyScales(book: string, list: readonly { code: string; scale: number }[]) {
  localStorage.setItem(scalesKey(book), JSON.stringify(list.map((c) => ({ code: c.code, scale: c.scale }))));
  setScales(list);
}

export function currencyScale(currency: string | null | undefined): number | undefined {
  return currency ? currencyScales.get(currency.trim().toUpperCase()) : undefined;
}

export function amount(value: string | null | undefined, currency?: string | null): string {
  if (value === null || value === undefined || value.trim() === "") return "";
  return formatDecimal(parseDecimal(value), currencyScale(currency) ?? 2);
}

export function money(value: string | null | undefined, currency: string | null | undefined): string {
  const text = amount(value, currency);
  return text && currency ? `${text} ${currency}` : text;
}

export function amountRounded(value: string | null | undefined, decimals = 2): string {
  if (value === null || value === undefined || value.trim() === "") return "";
  const d = parseDecimal(value);
  if (d.scale <= decimals) return formatDecimal(d);
  const diff = BigInt(d.scale - decimals);
  const factor = 10n ** diff;
  const neg = d.units < 0n;
  const abs = neg ? -d.units : d.units;
  const rounded = (abs + factor / 2n) / factor;
  return formatDecimal({ units: neg ? -rounded : rounded, scale: decimals });
}

export function amountBlankZero(value: string | null | undefined, decimals = 2): string {
  if (value === null || value === undefined || value.trim() === "") return "";
  const d = parseDecimal(value);
  return isZero(d) ? "" : formatDecimal(d, decimals);
}

export function amountFixed(value: string | null | undefined, decimals = 2): string {
  if (value === null || value === undefined || value.trim() === "") return "";
  const d = parseDecimal(value);
  if (isZero(d)) return "";
  let units = d.units;
  if (d.scale > decimals) {
    const factor = 10n ** BigInt(d.scale - decimals);
    const neg = units < 0n;
    const abs = neg ? -units : units;
    const rounded = (abs + factor / 2n) / factor;
    units = neg ? -rounded : rounded;
  } else units = units * 10n ** BigInt(decimals - d.scale);
  if (units === 0n) return "";
  const neg = units < 0n;
  const digits = (neg ? -units : units).toString().padStart(decimals + 1, "0");
  const whole = digits.slice(0, digits.length - decimals).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  const frac = digits.slice(digits.length - decimals);
  return `${neg ? "-" : ""}${whole}${frac ? `.${frac}` : ""}`;
}

export function debitCredit(value: string): { debit: string; credit: string } {
  const d = parseDecimal(value);
  if (isZero(d)) return { debit: "", credit: "" };
  return d.units > 0n
    ? { debit: formatDecimal(d), credit: "" }
    : { debit: "", credit: formatDecimal({ units: -d.units, scale: d.scale }) };
}

export function date(iso: string | null | undefined): string {
  if (!iso) return "";
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!m) return iso;
  return `${m[1]}-${m[2]}-${m[3]}`;
}

export function dateTime(value: string | null | undefined): string {
  if (!value) return "";
  const m = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})/.exec(value);
  if (!m) return date(value);
  return `${m[1]}-${m[2]}-${m[3]} ${m[4]}:${m[5]}`;
}

export function label(code: string | null | undefined): string {
  if (!code) return "";
  return code
    .split("_")
    .filter(Boolean)
    .map((w) => w[0].toUpperCase() + w.slice(1))
    .join(" ");
}

const DOCUMENT_TYPES: Record<string, string> = {
  payment: "Payment",
  invoice: "Invoice",
  credit_memo: "Credit Memo",
  finance_charge_memo: "Finance Charge Memo",
  reminder: "Reminder",
  refund: "Refund",
  journal: "Journal",
  inventory_cost: "Inventory Cost",
  production: "Production",
  fixed_asset: "Fixed Asset",
  project: "Project",
  deferral: "Deferral",
  bank_transfer: "Bank Transfer",
  bank_reconciliation: "Bank Reconciliation",
  application: "Application",
  exchange_rate_adjustment: "Exchange Rate Adjustment",
  vat_settlement: "VAT Settlement",
  withholding_tax: "Withholding Tax",
  year_end_close: "Year-End Close",
};

export function documentType(code: string): string {
  return DOCUMENT_TYPES[code] ?? label(code);
}

export function cellAmount(value: string, currency?: string | null): string {
  if (!/^\s*[+-]?(\d+\.?\d*|\.\d+)\s*$/.test(value)) return value;
  return amount(value, currency);
}
