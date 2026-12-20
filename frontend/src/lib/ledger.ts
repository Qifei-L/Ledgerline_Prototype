import { isZero, parseDecimal } from "./format";

export function signedText(value: string, side: "debit" | "credit"): string {
  if (side === "debit") return value;
  const t = value.trim();
  if (isZero(parseDecimal(t))) return t;
  return t.startsWith("-") ? t.slice(1) : `-${t}`;
}

export function isOpenAmount(remaining: string): boolean {
  return !isZero(parseDecimal(remaining));
}

export type CellStyle = "standard" | "favorable" | "unfavorable" | "attention" | "strong";

export function cvEntryStyle(e: { remaining_foreign: string; due_date: string | null }, workDate: string, closedAt?: string | null): CellStyle {
  if (!e.due_date) return "standard";
  if (isOpenAmount(e.remaining_foreign)) return workDate > e.due_date ? "unfavorable" : "standard";
  return closedAt && closedAt > e.due_date ? "attention" : "standard";
}

export function docStatusText(status: string, pendingApproval = false): string {
  if (pendingApproval) return "Pending Approval";
  if (status === "draft") return "Open";
  if (status === "released") return "Released";
  return status.charAt(0).toUpperCase() + status.slice(1);
}

export function docStatusStyle(status: string, pendingApproval = false): CellStyle {
  return status === "draft" && !pendingApproval ? "favorable" : "strong";
}
