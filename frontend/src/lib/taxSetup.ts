import type { SetupTax, TaxAllocation, TaxCalcType, TaxKind, TaxType } from "../api/tax";
import { sumDecimals } from "./decimal";

export const TAX_KIND_TEXT: Record<TaxKind, string> = { vat: "VAT", wht: "WHT", other: "Other" };

export const CALC_TYPE_TEXT: Record<TaxCalcType, string> = {
  normal: "Normal VAT",
  reverse_charge: "Reverse Charge VAT",
  full_vat: "Full VAT",
  gross_up: "Gross-up",
};

const CALC_BY_KIND: Record<TaxKind, TaxCalcType[]> = {
  vat: ["normal", "reverse_charge", "full_vat"],
  wht: ["normal", "gross_up"],
  other: ["normal", "full_vat"],
};

export function calcTypesFor(kind: TaxKind, current: TaxCalcType): TaxCalcType[] {
  const list = CALC_BY_KIND[kind] ?? ["normal"];
  return list.includes(current) ? list : [...list, current];
}

export const ACCOUNT_SOURCE_TEXT = { fixed: "Fixed Account", line_account: "Line Account" } as const;

export const MISSING_ACCOUNT = "Account is missing";

export function allocationMissing(t: Pick<TaxType, "kind" | "unrealized">, a: TaxAllocation): boolean {
  if (a.account_source === "fixed" && a.account == null) return true;
  return t.kind === "vat" && t.unrealized && a.unrealized_account == null;
}

export function typeMissingAccount(t: TaxType): boolean {
  return t.allocations.some((a) => allocationMissing(t, a));
}

export function allocationTotals(lines: TaxAllocation[]): { plus: string; minus: string } {
  const pcts = lines.map((l) => l.pct.trim()).filter((p) => p !== "" && /^-?\d+(\.\d+)?$/.test(p));
  return {
    plus: sumDecimals(pcts.filter((p) => !p.startsWith("-")), 0),
    minus: sumDecimals(pcts.filter((p) => p.startsWith("-")), 0),
  };
}

export function allocationsBalanced(lines: TaxAllocation[]): boolean {
  if (lines.some((l) => l.pct.trim() !== "" && !/^-?\d+(\.\d+)?$/.test(l.pct.trim()))) return false;
  const t = allocationTotals(lines);
  return /^(0+|100)(\.0+)?$/.test(t.plus) && /^(-?0+|-100)(\.0+)?$/.test(t.minus);
}

export const UNBALANCED_LEAVE_QST =
  "The allocation lines do not add up to 100 %. If you continue, changes to the allocation lines will be lost. Do you want to close the page?";

export function allocationSummary(lines: TaxAllocation[], accountCode: (id: number | null) => string): string {
  return lines
    .map((l) => {
      const to = l.account_source === "line_account" ? "Line Account" : accountCode(l.account) || "?";
      return `${l.pct}% ${to}`;
    })
    .join(", ");
}

export function taxChain(taxes: SetupTax[]): string {
  const sorted = [...taxes].sort((a, b) => a.seq - b.seq);
  return sorted
    .map((t, i) => (i === 0 ? t.tax_type : `${sorted[i - 1].affects_subsequent_base ? " → " : " + "}${t.tax_type}`))
    .join("");
}
