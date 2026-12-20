
const DEC_RE = /^-?\d+(?:\.\d+)?$/;

export function isDecimal(v: string): boolean {
  return DEC_RE.test(v.trim());
}

export function isPositiveDecimal(v: string): boolean {
  const p = parseScaled(v);
  return isDecimal(v) && p.sign > 0n && p.digits > 0n;
}

export function amountProblem(label: string, v: string, rule: "positive" | "any" = "any"): string | null {
  if (v.trim() === "") return null;
  if (!isDecimal(v)) return `${label} must be a number.`;
  if (rule === "positive" && !isPositiveDecimal(v)) return `${label} must be greater than zero.`;
  return null;
}

function parseScaled(raw: string): { sign: bigint; digits: bigint; scale: number } {
  const s = raw.trim();
  if (!DEC_RE.test(s)) return { sign: 1n, digits: 0n, scale: 0 };
  const neg = s.startsWith("-");
  const body = neg ? s.slice(1) : s;
  const dot = body.indexOf(".");
  if (dot === -1) return { sign: neg ? -1n : 1n, digits: BigInt(body), scale: 0 };
  const intPart = body.slice(0, dot);
  const fracPart = body.slice(dot + 1);
  return { sign: neg ? -1n : 1n, digits: BigInt(intPart + fracPart), scale: fracPart.length };
}

export function sumDecimals(values: string[], minScale = 2): string {
  const parsed = values.map(parseScaled);
  const scale = parsed.reduce((m, p) => Math.max(m, p.scale), minScale);
  let total = 0n;
  for (const p of parsed) {
    const mult = 10n ** BigInt(scale - p.scale);
    total += p.sign * p.digits * mult;
  }
  const neg = total < 0n;
  const abs = neg ? -total : total;
  if (scale === 0) return `${neg ? "-" : ""}${abs.toString()}`;
  const str = abs.toString().padStart(scale + 1, "0");
  const head = str.slice(0, str.length - scale);
  const tail = str.slice(str.length - scale);
  return `${neg ? "-" : ""}${head}.${tail}`;
}

export function negateDecimal(v: string): string {
  const t = v.trim();
  if (t.startsWith("-")) return t.slice(1);
  return /^0+(?:\.0+)?$/.test(t) ? t : `-${t}`;
}

export function subtractDecimals(a: string, b: string, minScale = 2): string {
  const neg = b.trim().startsWith("-") ? b.trim().slice(1) : `-${b.trim()}`;
  return sumDecimals([a, neg], minScale);
}

export function lineAmount(qty: string, unitPrice: string, discountPct = "0", scale = 2): string {
  const q = parseScaled(qty);
  const p = parseScaled(unitPrice);
  const d = parseScaled(discountPct || "0");
  const hundredScaled = 100n * 10n ** BigInt(d.scale);
  const factorNum = hundredScaled - d.sign * d.digits;
  const rawNum = q.sign * p.sign * q.digits * p.digits * factorNum;
  const totalScale = q.scale + p.scale + d.scale + 2;
  const neg = rawNum < 0n;
  let abs = neg ? -rawNum : rawNum;

  if (totalScale > scale) {
    const diff = totalScale - scale;
    const div = 10n ** BigInt(diff);
    const half = div / 2n;
    abs = (abs + half) / div;
  } else if (totalScale < scale) {
    abs *= 10n ** BigInt(scale - totalScale);
  }

  if (scale === 0) return `${neg && abs > 0n ? "-" : ""}${abs.toString()}`;
  const str = abs.toString().padStart(scale + 1, "0");
  const head = str.slice(0, str.length - scale);
  const tail = str.slice(str.length - scale);
  return `${neg && abs > 0n ? "-" : ""}${head}.${tail}`;
}

export function percentOf(part: string, whole: string, scale = 2): string {
  const a = parseScaled(part);
  const b = parseScaled(whole);
  if (b.digits === 0n) return "0";
  const num = a.sign * b.sign * a.digits * 100n * 10n ** BigInt(scale + b.scale);
  const den = b.digits * 10n ** BigInt(a.scale);
  const neg = num < 0n;
  const absNum = neg ? -num : num;
  const q = (absNum * 2n + den) / (2n * den);
  const str = q.toString().padStart(scale + 1, "0");
  const head = str.slice(0, str.length - scale);
  const tail = str.slice(str.length - scale).replace(/0+$/, "");
  return `${neg && q > 0n ? "-" : ""}${head}${tail ? `.${tail}` : ""}`;
}

export function scaleByRatio(value: string, num: string, den: string, scale = 5): string {
  const v = parseScaled(value);
  const n = parseScaled(num);
  const d = parseScaled(den);
  if (d.digits === 0n) return value;
  const top = v.sign * n.sign * v.digits * n.digits * 10n ** BigInt(scale + d.scale);
  const bottom = d.sign * d.digits * 10n ** BigInt(v.scale + n.scale);
  const neg = (top < 0n) !== (bottom < 0n);
  const a = top < 0n ? -top : top;
  const b = bottom < 0n ? -bottom : bottom;
  const q = (a * 2n + b) / (2n * b);
  const str = q.toString().padStart(scale + 1, "0");
  const head = str.slice(0, str.length - scale);
  const tail = str.slice(str.length - scale).replace(/0+$/, "").padEnd(2, "0");
  return `${neg && q > 0n ? "-" : ""}${head}.${tail}`;
}

export function percentAmount(whole: string, pct: string, scale = 2): string {
  return lineAmount(whole, "1", subtractDecimals("100", pct, 0), scale);
}

const GROUPED_RE = /^\s*([+-]?)(\d{1,3}(?:,\d{3})+)(\.\d*)?\s*$/;

export function normalizeNumberText(text: string): string {
  const m = GROUPED_RE.exec(text);
  if (!m) return text.trim();
  return `${m[1]}${m[2].replace(/,/g, "")}${m[3] ?? ""}`;
}

export function numberInputProblem(text: string, opts: { scale?: number; negative?: boolean } = {}): string | null {
  const t = normalizeNumberText(text);
  if (t === "") return null;
  const ok = opts.negative ? /^-?(\d+(\.\d*)?|\.\d+)$/.test(t) : /^(\d+(\.\d*)?|\.\d+)$/.test(t);
  if (!ok) return opts.negative || !t.startsWith("-") ? "Enter a number, for example 1234.50." : "The amount must not be negative.";
  const frac = t.includes(".") ? t.slice(t.indexOf(".") + 1).replace(/0+$/, "") : "";
  if (opts.scale !== undefined && frac.length > opts.scale)
    return opts.scale === 0 ? "This currency has no decimal places." : `Use at most ${opts.scale} decimal places.`;
  return null;
}

export function applyAmountProblem(text: string, scale: number | undefined, remaining: string): string | null {
  const t = normalizeNumberText(text);
  if (t === "") return null;
  const p = numberInputProblem(t, { scale });
  if (p) return p;
  if (!isPositiveDecimal(t)) return "Amount to Apply must be greater than zero.";
  const rest = remaining.trim().replace(/^-/, "");
  if (subtractDecimals(rest, t).startsWith("-")) return `Amount to Apply cannot be more than the remaining amount ${rest}.`;
  return null;
}

export function scaleOfCurrency(
  currencies: { base_currency: string; base_scale: number; currencies: { code: string; scale: number }[] } | null | undefined,
  code: string,
): number | undefined {
  if (!currencies || code === "") return undefined;
  if (code === currencies.base_currency) return currencies.base_scale;
  return currencies.currencies.find((c) => c.code === code)?.scale;
}

interface Fraction {
  num: bigint;
  den: bigint;
}

function fractionOf(text: string): Fraction | null {
  const t = normalizeNumberText(text);
  const m = /^(-?)(\d*)(?:\.(\d*))?$/.exec(t);
  if (!m || (m[2] === "" && (m[3] ?? "") === "")) return null;
  const frac = m[3] ?? "";
  const units = BigInt((m[2] || "0") + frac);
  return { num: m[1] === "-" ? -units : units, den: 10n ** BigInt(frac.length) };
}

export interface RateIn {
  units: string;
  base_units: string;
}

export function rateCheck(
  sentText: string,
  receivedText: string,
  from: RateIn,
  to: RateIn,
  scale: number,
): { expected: string; tenthsOfPercent: bigint } | null {
  const a = fractionOf(sentText);
  const r = fractionOf(receivedText);
  const fu = fractionOf(from.units);
  const fb = fractionOf(from.base_units);
  const tu = fractionOf(to.units);
  const tb = fractionOf(to.base_units);
  if (!a || !r || !fu || !fb || !tu || !tb || fu.num === 0n || tb.num === 0n) return null;
  const num = a.num * fb.num * tu.num * fu.den * tb.den;
  const den = a.den * fb.den * tu.den * fu.num * tb.num;
  if (den <= 0n || num <= 0n) return null;
  const pow = 10n ** BigInt(scale);
  const scaled = (num * pow * 2n + den) / (den * 2n);
  const digits = scaled.toString().padStart(scale + 1, "0");
  const expected = `${digits.slice(0, digits.length - scale)}${scale > 0 ? `.${digits.slice(digits.length - scale)}` : ""}`;
  const diff = r.num * den - num * r.den;
  const abs = diff < 0n ? -diff : diff;
  const base = num * r.den;
  const tenthsOfPercent = (abs * 1000n * 2n + base) / (base * 2n);
  return { expected, tenthsOfPercent };
}
