
import type {
  GlAccount,
  GlLine,
  GlLineEffect,
  GlTransactionId,
  VoucherDraftLine,
} from "../api/gl";
import {
  amountBlankZero,
  debitCredit,
  formatDecimal,
  isZero,
  label,
  subtractDecimals,
  sumDecimals,
} from "./format";
import { normalizeNumberText, numberInputProblem } from "./decimal";

export interface VoucherTotals {
  lines: number;
  debit: string;
  credit: string;
  balance: string;
  balanced: boolean;
}

export function draftTotals(lines: VoucherDraftLine[]): VoucherTotals {
  const debit = sumDecimals(lines.map((l) => amountText(l.debit)));
  const credit = sumDecimals(lines.map((l) => amountText(l.credit)));
  const balance = subtractDecimals(debit, credit);
  return {
    lines: lines.length,
    debit: formatDecimal(debit),
    credit: formatDecimal(credit),
    balance: formatDecimal(balance),
    balanced: isZero(balance),
  };
}

export function postedTotals(lines: GlLine[]): VoucherTotals {
  const debit = sumDecimals(lines.map((l) => l.base).filter((b) => !b.trim().startsWith("-")));
  const credit = sumDecimals(
    lines
      .map((l) => l.base)
      .filter((b) => b.trim().startsWith("-"))
      .map((b) => b.trim().slice(1)),
  );
  const balance = subtractDecimals(debit, credit);
  return {
    lines: lines.length,
    debit: formatDecimal(debit),
    credit: formatDecimal(credit),
    balance: formatDecimal(balance),
    balanced: isZero(balance),
  };
}

export interface PostedLineRow {
  key: number;
  accountId: number;
  accountNo: string;
  accountName: string;
  currency: string;
  amount: string;
  debit: string;
  credit: string;
  dimensions: [string, string][];
}

export function postedLineRows(lines: GlLine[], accounts: Map<number, GlAccount>): PostedLineRow[] {
  return lines.map((l, i) => {
    const a = accounts.get(l.account);
    const { debit, credit } = debitCredit(l.base);
    return {
      key: i,
      accountId: l.account,
      accountNo: a?.code ?? "",
      accountName: a?.name ?? "",
      currency: l.currency,
      amount: l.transaction_amount,
      debit,
      credit,
      dimensions: l.facts.dimensions,
    };
  });
}

export function newDraftLine(lineNo: number): VoucherDraftLine {
  return { line_no: lineNo, account_type: "gl_account", account_id: null, description: "", debit: "", credit: "" };
}

export function isAmountInput(text: string): boolean {
  return numberInputProblem(text) === null;
}

export function amountText(text: string): string {
  return numberInputProblem(text) === null ? normalizeNumberText(text) : "";
}

export function amountProblemOf(text: string, scale?: number): string | null {
  return numberInputProblem(text, { scale });
}

export function normalizedDraftLine(l: VoucherDraftLine): VoucherDraftLine {
  const debit = amountText(l.debit);
  const credit = amountText(l.credit);
  return debit === l.debit && credit === l.credit ? l : { ...l, debit, credit };
}

export function heldLineProblem(l: VoucherDraftLine, scale?: number): string | null {
  const p = amountProblemOf(l.debit, scale) ?? amountProblemOf(l.credit, scale);
  if (p) return p;
  const hasDebit = amountText(l.debit) !== "" && !isZero(sumDecimals([amountText(l.debit)]));
  const hasCredit = amountText(l.credit) !== "" && !isZero(sumDecimals([amountText(l.credit)]));
  if (hasDebit && hasCredit) return "A line has either a debit or a credit, not both.";
  return null;
}

export function lineProblem(l: VoucherDraftLine): string | null {
  if (!isAmountInput(l.debit) || !isAmountInput(l.credit)) return "Debit and credit must be numbers.";
  const hasDebit = amountText(l.debit) !== "" && !isZero(sumDecimals([amountText(l.debit)]));
  const hasCredit = amountText(l.credit) !== "" && !isZero(sumDecimals([amountText(l.credit)]));
  if (hasDebit && hasCredit) return "A line has either a debit or a credit, not both.";
  if (!hasDebit && !hasCredit) return "Enter a debit or a credit.";
  if (!VOUCHER_ACCOUNT_TYPES.some((t) => t.value === l.account_type)) return "Choose an Account Type.";
  if (l.account_id === null) return `Choose a ${ACCOUNT_NOUN[l.account_type] ?? "account"}.`;
  const vat = [l.gen_posting_type, l.vat_bus_group, l.vat_prod_group].filter((v) => v);
  if (vat.length > 0 && vat.length < 3)
    return "Gen. Posting Type, VAT Bus. Posting Group and VAT Prod. Posting Group must all have a value, or none.";
  return null;
}

export function canPost(lines: VoucherDraftLine[]): boolean {
  return lines.length >= 2 && lines.every((l) => lineProblem(l) === null) && draftTotals(lines).balanced;
}

export const VOUCHER_ACCOUNT_TYPES = [
  { value: "gl_account", text: "G/L Account" },
  { value: "bank_account", text: "Bank Account" },
  { value: "customer", text: "Customer" },
  { value: "vendor", text: "Vendor" },
] as const;

const ACCOUNT_NOUN: Record<string, string> = {
  gl_account: "G/L account",
  bank_account: "bank account",
  customer: "customer",
  vendor: "vendor",
};

export function accountTypeText(t: string): string {
  return VOUCHER_ACCOUNT_TYPES.find((x) => x.value === t)?.text ?? label(t);
}

export function txText(id: GlTransactionId): string {
  return "kernel" in id ? `TX-${id.kernel}` : `P-${id.parallel_only}`;
}

export interface PreviewRow {
  key: string;
  group: boolean;
  accountNo: string;
  accountName: string;
  date: string;
  documentNo: string;
  currency: string;
  sourceAmount: string;
  debit: string;
  credit: string;
}

export function previewRows(lines: GlLineEffect[], hierarchical: boolean): PreviewRow[] {
  const entry = (l: GlLineEffect, i: number): PreviewRow => ({
    key: `e${i}`,
    group: false,
    accountNo: l.account_code,
    accountName: l.account_name,
    date: l.date.date,
    documentNo: l.document_no,
    currency: l.currency,
    sourceAmount: l.transaction_amount,
    debit: amountBlankZero(l.debit),
    credit: amountBlankZero(l.credit),
  });
  if (!hierarchical) return lines.map(entry);
  const byAccount = new Map<string, number[]>();
  lines.forEach((l, i) => byAccount.set(l.account_code, [...(byAccount.get(l.account_code) ?? []), i]));
  const codes = [...byAccount.keys()].sort((a, b) => a.localeCompare(b));
  return codes.flatMap((code) => {
    const at = byAccount.get(code) ?? [];
    const first = lines[at[0]];
    const debit = sumDecimals(at.map((i) => lines[i].debit));
    const credit = sumDecimals(at.map((i) => lines[i].credit));
    const heading: PreviewRow = {
      key: `a${code}`,
      group: true,
      accountNo: code,
      accountName: first.account_name,
      date: "",
      documentNo: "",
      currency: "",
      sourceAmount: "",
      debit: isZero(debit) ? "" : formatDecimal(debit),
      credit: isZero(credit) ? "" : formatDecimal(credit),
    };
    return [heading, ...at.map((i) => entry(lines[i], i))];
  });
}
