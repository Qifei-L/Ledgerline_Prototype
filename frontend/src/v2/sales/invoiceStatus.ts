import type { CvEntry } from "../../api/arAp";
import type { PostedTradeDoc } from "../../api/trade";

export type InvoiceStatus = "draft" | "open" | "overdue" | "closed" | "cancelled" | "unknown";

export const STATUS_TEXT: Record<InvoiceStatus, string> = {
  draft: "Draft",
  open: "Open",
  overdue: "Overdue",
  closed: "Closed",
  cancelled: "Cancelled",
  unknown: "Unknown",
};

export const STATUS_STATE: Record<InvoiceStatus, "None" | "Information" | "Negative" | "Positive"> = {
  draft: "None",
  open: "Information",
  overdue: "Negative",
  closed: "Positive",
  cancelled: "None",
  unknown: "None",
};

export const isZeroText = (v: string) => /^-?0*(\.0*)?$/.test(v.trim());

export const todayIso = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
};

export function invoiceStatus(doc: PostedTradeDoc, entry: CvEntry | undefined, today: string): InvoiceStatus {
  if (doc.reversed_by !== null || doc.reverses !== null) return "cancelled";
  if (!entry) return "unknown";
  if (isZeroText(entry.remaining_foreign)) return "closed";
  return doc.due_date < today ? "overdue" : "open";
}
