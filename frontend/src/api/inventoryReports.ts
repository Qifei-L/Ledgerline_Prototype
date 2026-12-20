import { book, request, requestFile, type Query } from "./client";
import type { ValuationLine } from "./inventory";


export interface CategoryValuationLine {
  category: string | null;
  category_name: string;
  item_count: number;
  opening_qty: string;
  opening_value: string;
  increases_qty: string;
  increases_value: string;
  decreases_qty: string;
  decreases_value: string;
  ending_qty: string;
  ending_value: string;
  expected_value: string;
  invoiced_value: string;
  cost_posted_to_gl: string;
}

export interface ValueTotals {
  opening_value: string;
  increases_value: string;
  decreases_value: string;
  ending_value: string;
  expected_value: string;
  invoiced_value: string;
  cost_posted_to_gl: string;
}

export interface ValuationReport {
  rows: ValuationLine[];
  totals: ValueTotals;
}

export interface CategoryValuationReport {
  rows: CategoryValuationLine[];
  totals: ValueTotals;
}

export interface AgingReport {
  rows: AgingLine[];
  totals: { bucket_values: string[]; total_value: string };
}

export interface AgingLine {
  item: number;
  location: number | null;
  buckets: { quantity: string; value: string }[];
  total_quantity: string;
  total_value: string;
  average_age_days: string;
}

export const AGING_BUCKETS = ["0-30 Days", "31-60 Days", "61-90 Days", "91-180 Days", "181-365 Days", "Over 365 Days"];

export interface AvailabilityLine {
  item: number;
  location: number;
  on_hand_qty: string;
  in_transit_qty: string;
  bins: {
    bin: string;
    quantity: string;
    lot_no: string | null;
    serial_no: string | null;
    expiration_date: string | null;
  }[];
  expiring_lots: {
    lot_no: string;
    expiration_date: string;
    days_until_expiry: number;
    remaining_qty: string;
    carrying_value: string;
  }[];
}

export interface StockByLocationReport {
  as_of: string;
  base_currency: string;
  locations: { location_id: number; code: string; name: string }[];
  rows: {
    item_id: number;
    item_code: string;
    item_name: string;
    category: string | null;
    uom: string;
    by_location: { location_id: number; qty: string; cost: string }[];
    total_qty: string;
    total_cost: string;
    has_negative: boolean;
  }[];
  grand_total_qty: string;
  grand_total_cost: string;
  negative_count: number;
}

export interface StockCard {
  item: number;
  location: number | null;
  from: string;
  to: string;
  opening_qty: string;
  opening_value: string;
  lines: {
    posting_date: string;
    item_entry: number;
    document_no: string;
    kind: string;
    location: number;
    qty_in: string;
    qty_out: string;
    cost: string;
    balance_qty: string;
    balance_value: string;
    cost_only: boolean;
    memo: string;
  }[];
  total_qty_in: string;
  total_qty_out: string;
  total_cost: string;
  closing_qty: string;
  closing_value: string;
}

export interface MovementFigures {
  opening_qty: string;
  opening_cost: string;
  inbound_qty: string;
  inbound_cost: string;
  outbound_qty: string;
  outbound_cost: string;
  adjustment_qty: string;
  adjustment_cost: string;
  closing_qty: string;
  closing_cost: string;
}

export interface MovementReport {
  from: string;
  to: string;
  base_currency: string;
  rows: (MovementFigures & {
    item_id: number;
    item_code: string;
    item_name: string;
    category: string | null;
    uom: string;
    location_id: number;
    location_code: string;
    location_name: string;
  })[];
  totals: MovementFigures;
}

export interface TurnoverReport {
  from: string;
  to: string;
  period_days: number;
  slow_days: number;
  base_currency: string;
  total_closing_value: string;
  slow_moving_value: string;
  slow_moving_count: number;
  rows: {
    item_id: number;
    item_code: string;
    item_name: string;
    category: string | null;
    uom: string;
    opening_value: string;
    closing_qty: string;
    closing_value: string;
    average_value: string;
    cogs_out: string;
    turnover_ratio: string | null;
    days_inventory_outstanding: string | null;
    last_outbound_date: string | null;
    days_since_last_outbound: number | null;
    is_slow_moving: boolean;
  }[];
  totals: { opening_value: string; closing_value: string; average_value: string; cogs_out: string };
}

export interface SalesMarginLine {
  item: number | null;
  quantity_sold: string;
  revenue: string;
  cost_of_sales: string;
  margin: string;
  margin_pct: string | null;
}

export interface GlReconciliation {
  as_of: string;
  accounts: { account: number; balance: string }[];
  gl_balance: string;
  items: { item: number | null; actual: string; expected: string; pending_gl: string }[];
  inventory_value: string;
  difference: string;
}

type Q = Query;

export type InventoryReportKind =
  | "valuation"
  | "valuation-by-category"
  | "aging"
  | "turnover"
  | "movement"
  | "sales-margin"
  | "stock-by-location"
  | "gl-reconciliation"
  | "landed-cost"
  | "stock-card"
  | "availability";
const i = (code: string) => `${book(code)}/inventory`;

export const inventoryReportsApi = {
  valuation: (code: string, q: Q = {}) => request<ValuationReport>(`${book(code)}/reports/inventory/valuation`, { query: q }),
  byCategory: (code: string, q: Q = {}) =>
    request<CategoryValuationReport>(`${book(code)}/reports/inventory/valuation-by-category`, { query: q }),
  aging: (code: string, q: Q = {}) => request<AgingReport>(`${book(code)}/reports/inventory/aging`, { query: q }),
  availability: (code: string, q: { as_of?: string; within_days?: number; location?: number } = {}) =>
    request<AvailabilityLine[]>(`${i(code)}/availability`, { query: q as Q }),
  stockByLocation: (code: string, q: { as_of?: string; category?: string; only_negative?: "true" | "false" } = {}) =>
    request<StockByLocationReport>(`${i(code)}/stock-by-location`, { query: q as Q }),
  stockCard: (code: string, q: { item: number; location?: number; from?: string; to?: string }) =>
    request<StockCard>(`${i(code)}/stock-card`, { query: q as Q }),
  movement: (
    code: string,
    q: { from?: string; to?: string; location_id?: number; category?: string; include_zero?: "true" | "false" } = {},
  ) => request<MovementReport>(`${i(code)}/movement`, { query: q as Q }),
  turnover: (code: string, q: { from?: string; to?: string; location_id?: number; slow_days?: number } = {}) =>
    request<TurnoverReport>(`${i(code)}/turnover`, { query: q as Q }),
  salesMargin: (code: string, q: { from?: string; to?: string; item?: number } = {}) =>
    request<SalesMarginLine[]>(`${i(code)}/sales-margin`, { query: q as Q }),
  glReconciliation: (code: string, q: { as_of?: string } = {}) =>
    request<GlReconciliation>(`${i(code)}/gl-reconciliation`, { query: q as Q }),
  documentPdf: (code: string, no: string) =>
    requestFile(`${book(code)}/reports/inventory/documents/${encodeURIComponent(no)}/pdf`),
  reportPdf: (code: string, kind: InventoryReportKind, q: Q = {}) =>
    requestFile(`${book(code)}/reports/inventory/${kind}/pdf`, q),
  reportXlsx: (code: string, kind: InventoryReportKind, q: Q = {}) =>
    requestFile(`${book(code)}/reports/inventory/${kind}/xlsx`, q),
  reportData: (code: string, kind: InventoryReportKind, q: Q = {}) =>
    requestFile(`${book(code)}/reports/inventory/${kind}/data`, q),
  countSheetPdf: (code: string, no: string) =>
    requestFile(`${book(code)}/reports/inventory/count-sheets/${encodeURIComponent(no)}/pdf`),
};
