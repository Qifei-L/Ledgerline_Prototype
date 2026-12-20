import type { Statement, StatementColumn, StatementRow } from "../api/reports";
import { decimalText, parseDecimal, subtractDecimals } from "./format";

export type DimFilter = Record<string, string>;

export function dimCount(filter: DimFilter): number {
  return Object.values(filter).filter((v) => v !== "").length;
}

export function dimsParam(filter: DimFilter): string | undefined {
  const pairs = Object.entries(filter)
    .filter(([, v]) => v !== "")
    .map(([k, v]) => `${k}:${v}`);
  return pairs.length > 0 ? pairs.join(",") : undefined;
}

export function amountDifference(current: string | undefined, prior: string | undefined): string {
  if (!current && !prior) return "";
  return decimalText(subtractDecimals(parseDecimal(current || "0"), parseDecimal(prior || "0")));
}

export function percentChange(current: string | undefined, prior: string | undefined): string {
  if (!prior) return "";
  const base = parseDecimal(prior);
  if (base.units === 0n) return "";
  const diff = subtractDecimals(parseDecimal(current || "0"), base);
  const scale = Math.max(diff.scale, base.scale);
  const num = diff.units * 10n ** BigInt(scale - diff.scale) * 1000n;
  const den = (base.units < 0n ? -base.units : base.units) * 10n ** BigInt(scale - base.scale);
  const neg = num < 0n;
  const abs = neg ? -num : num;
  const tenths = (abs * 2n + den) / (den * 2n);
  if (tenths === 0n) return "0.0%";
  return `${neg ? "-" : "+"}${tenths / 10n}.${tenths % 10n}%`;
}

export function withoutRepeatedTotals(rows: StatementRow[]): StatementRow[] {
  return rows.filter((row, i) => {
    if (row.kind !== "total" || i === 0) return true;
    const sub = rows[i - 1].children?.find((c) => c.kind === "subtotal");
    return !(sub && sub.caption === row.caption && JSON.stringify(sub.amounts) === JSON.stringify(row.amounts));
  });
}

export function statementsSideBySide(statements: Statement[], columns: StatementColumn[], showZero: boolean): Statement {
  const last = statements[statements.length - 1];
  const index = statements.map((st) => {
    const m = new Map<string, string | undefined>();
    const walk = (rows: StatementRow[]) =>
      rows.forEach((r) => {
        m.set(r.id, r.amounts?.[0]);
        walk(r.children ?? []);
      });
    walk(st.rows);
    return m;
  });
  const allZero = (amounts: string[]) => amounts.every((a) => !a || parseDecimal(a).units === 0n);
  const map = (rows: StatementRow[]): StatementRow[] =>
    rows
      .map((r) => ({
        ...r,
        amounts: r.amounts === null ? null : index.map((m) => m.get(r.id) ?? "0"),
        children: r.children ? map(r.children) : undefined,
      }))
      .filter((r) => showZero || r.kind !== "account" || !r.amounts || !allZero(r.amounts));
  return { ...last, columns, rows: map(last.rows) };
}
