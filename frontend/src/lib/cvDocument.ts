import { arApApi, type ApplicationRecord, type CvEntry, type PartyKind } from "../api/arAp";
import { tradeApi } from "../api/trade";
import { docType, postedPath } from "./trade";
import { txText } from "./voucher";

export function paymentPath(kind: PartyKind): string {
  return kind === "customer" ? "sales/receipts" : "purchases/payments";
}

export async function cvEntryDocumentPath(book: string, bookPath: string, e: CvEntry): Promise<string | null> {
  const side = e.party_kind === "customer" ? "sales" : "purchase";
  if (e.doc_type === "invoice" || e.doc_type === "credit_memo") {
    const t = docType(side, e.doc_type);
    const list = await tradeApi.posted(book, side, e.doc_type).catch(() => []);
    const d = list.find((x) => x.cv_entry_id === e.system_id);
    if (t && d) return `${bookPath}/${postedPath(t)}/${d.posted_no}`;
  }
  if (e.doc_type === "payment" || e.doc_type === "refund") {
    const vouchers = await arApApi
      .paymentVouchers(book, e.party_kind, { direction: e.party_kind === "customer" ? "receipt" : "payment", status: "posted" })
      .catch(() => []);
    const v = vouchers.find((x) => x.posted_cv_entry_ids.includes(e.system_id));
    if (v) return `${bookPath}/${paymentPath(e.party_kind)}/${v.system_id}`;
  }
  if (e.gl_tx) return `${bookPath}/gl/vouchers/${txText(e.gl_tx)}`;
  return null;
}

export function appliedEntryIds(entryId: number, apps: ApplicationRecord[]): number[] {
  const out = new Set<number>();
  for (const a of apps) {
    if (a.state.status !== "active") continue;
    if (a.target_entry_id === entryId) out.add(a.applying_entry_id);
    else if (a.applying_entry_id === entryId) out.add(a.target_entry_id);
  }
  return [...out];
}
