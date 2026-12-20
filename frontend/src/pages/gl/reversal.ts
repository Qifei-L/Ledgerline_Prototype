import type { DocumentHeader, GlLine, GlTransactionId } from "../../api/gl";

interface VoucherLike {
  kind: unknown;
  header: DocumentHeader;
  reverses?: GlTransactionId | null;
  reversed_by?: GlTransactionId | null;
}

export const isYearEndClose = (v: VoucherLike) =>
  v.kind === "year_end_closing" || v.header.source_code === "close_income_statement";

export function reverseBlock(v: VoucherLike): string | null {
  if (v.reverses || v.header.source_code === "reversal")
    return `${v.header.document_no} is itself a reversal and cannot be reversed.`;
  if (v.reversed_by) return `${v.header.document_no} has already been reversed.`;
  return null;
}

export function lineReverseBlock(line: GlLine): string | null {
  if (line.reversal) return `${line.header.document_no} is itself a reversal and cannot be reversed.`;
  if (line.reversed) return `${line.header.document_no} has already been reversed.`;
  return null;
}

export function correctBlock(v: VoucherLike, lines?: GlLine[]): string | null {
  const blocked = reverseBlock(v);
  if (blocked) return blocked;
  if (isYearEndClose(v))
    return `${v.header.document_no} is a year-end closing transaction. Reverse it and run Close Income Statement again.`;
  if (v.kind !== "normal") return `${v.header.document_no} is not an ordinary posting. Reverse it instead.`;
  if ((lines ?? []).some((l) => l.facts.source))
    return `${v.header.document_no} has customer, vendor, bank or other ledger entries. Correct only posts the G/L lines again, so reverse it instead.`;
  return null;
}
