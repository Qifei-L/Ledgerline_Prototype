
import type { RatePair } from "../api/setup";
import { parseDecimal } from "./format";

const DEC = /^\s*\d+(\.\d+)?\s*$/;

function frac(value: string): { n: bigint; d: bigint } {
  const p = parseDecimal(value);
  return { n: p.units, d: 10n ** BigInt(p.scale) };
}

function divText(n: bigint, d: bigint, maxScale: number): string {
  const neg = n < 0n !== d < 0n && n !== 0n;
  const an = n < 0n ? -n : n;
  const ad = d < 0n ? -d : d;
  const f = 10n ** BigInt(maxScale);
  const q = (an * f * 2n + ad) / (2n * ad);
  const s = q.toString().padStart(maxScale + 1, "0");
  const whole = s.slice(0, s.length - maxScale);
  const dec = s.slice(s.length - maxScale).replace(/0+$/, "");
  return `${neg ? "-" : ""}${whole}${dec ? `.${dec}` : ""}`;
}

export function foreignPerBase(rate: RatePair): string {
  const u = frac(rate.units);
  const b = frac(rate.base_units);
  return divText(u.n * b.d, u.d * b.n, 8);
}

export function basePerForeign(rate: RatePair): string {
  const u = frac(rate.units);
  const b = frac(rate.base_units);
  return divText(b.n * u.d, b.d * u.n, 8);
}

export function rateFromForeignPerBase(text: string): RatePair | null {
  if (!DEC.test(text) || frac(text).n === 0n) return null;
  return { units: text.trim(), base_units: "1" };
}

export function rateFromBasePerForeign(text: string): RatePair | null {
  if (!DEC.test(text) || frac(text).n === 0n) return null;
  return { units: "1", base_units: text.trim() };
}

export function translate(amount: string, docRate: RatePair | null, targetRate: RatePair, decimals: number): string {
  const a = frac(amount);
  let n = a.n;
  let d = a.d;
  if (docRate) {
    const u = frac(docRate.units);
    const b = frac(docRate.base_units);
    n *= b.n * u.d;
    d *= b.d * u.n;
  }
  const u = frac(targetRate.units);
  const b = frac(targetRate.base_units);
  n *= u.n * b.d;
  d *= u.d * b.n;
  return divText(n, d, decimals);
}

export function formatScaled(value: string, decimals: number): string {
  const p = parseDecimal(value);
  const neg = p.units < 0n;
  let units = neg ? -p.units : p.units;
  if (p.scale < decimals) units *= 10n ** BigInt(decimals - p.scale);
  else if (p.scale > decimals) {
    const f = 10n ** BigInt(p.scale - decimals);
    units = (units * 2n + f) / (2n * f);
  }
  const s = units.toString().padStart(decimals + 1, "0");
  const whole = s.slice(0, s.length - decimals).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  const dec = decimals > 0 ? `.${s.slice(s.length - decimals)}` : "";
  return `${neg && units !== 0n ? "-" : ""}${whole}${dec}`;
}
