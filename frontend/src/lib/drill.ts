export type DrillPage =
  | "gl-entries"
  | "customer-entries"
  | "vendor-entries"
  | "customer-statement"
  | "vendor-statement"
  | "customer-card"
  | "vendor-card"
  | "item-entries"
  | "value-entries"
  | "fa-entries"
  | "bank-entries"
  | "find-entries";

export interface DrillFilter {
  account_ids?: number[];
  party?: number;
  item?: number;
  location?: number;
  asset?: string;
  from?: string | null;
  to?: string | null;
  dims?: string;
  document_no?: string;
  posting_date?: string;
  side?: "debit" | "credit";
  ids?: number[];
  open?: boolean;
  bank_account?: number;
}

export interface DrillTarget {
  page: DrillPage;
  filter: DrillFilter;
}

const PATHS: Record<DrillPage, string> = {
  "gl-entries": "gl/entries",
  "customer-entries": "sales/customer-entries",
  "vendor-entries": "purchases/vendor-entries",
  "customer-statement": "reports/customer-statement",
  "vendor-statement": "reports/vendor-statement",
  "customer-card": "customers",
  "vendor-card": "vendors",
  "item-entries": "inventory/item-entries",
  "value-entries": "inventory/value-entries",
  "fa-entries": "assets/entries",
  "bank-entries": "bank/entries",
  "find-entries": "gl/find-entries",
};

export function drillPath(book: string, page: DrillPage, filter: DrillFilter = {}): string {
  const base = `/b/${encodeURIComponent(book)}/${PATHS[page]}`;
  if (page === "customer-card" || page === "vendor-card") {
    return filter.party === undefined ? base : `${base}/${filter.party}`;
  }
  const p = new URLSearchParams();
  if (filter.account_ids && filter.account_ids.length > 0) p.set("account_ids", filter.account_ids.join(","));
  if (filter.party !== undefined) p.set("party", String(filter.party));
  if (filter.item !== undefined) p.set("item", String(filter.item));
  if (filter.location !== undefined) p.set("location", String(filter.location));
  if (filter.asset) p.set("asset", filter.asset);
  if (filter.from) p.set("from", filter.from);
  if (filter.to) p.set("to", filter.to);
  if (filter.dims) p.set("dims", filter.dims);
  if (filter.document_no) p.set("document_no", filter.document_no);
  if (filter.posting_date) p.set("posting_date", filter.posting_date);
  if (filter.side) p.set("side", filter.side);
  if (filter.ids && filter.ids.length > 0) p.set("ids", filter.ids.join(","));
  if (filter.open) p.set("open", "true");
  if (filter.bank_account !== undefined) p.set("bank_account", String(filter.bank_account));
  const qs = p.toString();
  return qs ? `${base}?${qs}` : base;
}

export function dayBefore(iso: string): string {
  const [y, m, d] = iso.split("-").map(Number);
  if (!y || !m || !d) return iso;
  return new Date(Date.UTC(y, m - 1, d - 1)).toISOString().slice(0, 10);
}
