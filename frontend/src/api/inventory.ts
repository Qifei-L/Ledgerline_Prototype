import { book, request, requestPage, type Query } from "./client";
import type { DeletePostedPreview, GlTransactionId } from "./gl";

export type CostingMethod = "fifo" | "weighted_average" | "standard";

export const COSTING_METHODS: { value: CostingMethod; text: string }[] = [
  { value: "fifo", text: "FIFO" },
  { value: "weighted_average", text: "Average" },
  { value: "standard", text: "Standard" },
];

export const costingText = (m: string) => COSTING_METHODS.find((c) => c.value === m)?.text ?? m;

export interface Item {
  id: number;
  code: string;
  name: string;
  base_uom: string;
  product_group: string | null;
  category: string | null;
  costing_method: CostingMethod;
  standard_cost: string;
  indirect_cost_pct: string;
  overhead_rate: string;
  inventory_posting_group: string;
  tracking: TrackingPolicy;
  blocked: boolean;
  unit_price?: string;
  uom_conversions: Record<string, string>;
  gross_weight?: string;
  net_weight?: string;
  unit_volume?: string;
  item_type?: ItemType;
  vat_prod_group?: string | null;
  unit_cost?: string;
  last_direct_cost?: string;
  cost_is_adjusted?: boolean;
  sales_blocked?: boolean;
  purchasing_blocked?: boolean;
  purch_uom?: string | null;
  sales_uom?: string | null;
  prevent_negative_inventory?: PreventNegativeInventory;
  price_profit_calculation?: PriceProfitCalculation;
  profit_pct?: string;
  price_includes_vat?: boolean;
  vat_bus_group_price?: string | null;
  allow_invoice_disc?: boolean;
  version: number;
}

export type ItemType = "inventory" | "non_inventory" | "service";
export type PreventNegativeInventory = "default" | "no" | "yes";
export type PriceProfitCalculation = "profit_from_price" | "price_from_profit" | "no_relationship";

export interface ItemTradeSettingsReq {
  sales_blocked: boolean;
  purchasing_blocked: boolean;
  purch_uom: string | null;
  sales_uom: string | null;
  unit_price: string;
  prevent_negative_inventory: PreventNegativeInventory;
  price_profit_calculation: PriceProfitCalculation;
  profit_pct: string;
  price_includes_vat: boolean;
  vat_bus_group_price: string | null;
}

export interface Location {
  id: number;
  code: string;
  name: string;
  in_transit: boolean;
  blocked: boolean;
  require_receive?: boolean;
  require_shipment?: boolean;
  version: number;
}

export type ItemEntryKind =
  | "purchase_receipt"
  | "sale_shipment"
  | "sale_return"
  | "purchase_return"
  | "positive_adjustment"
  | "negative_adjustment"
  | "transfer_out"
  | "transfer_in"
  | "production_consumption"
  | "production_output";

export interface ItemEntry {
  gl_tx?: GlTransactionId | null;
  entry_no: number;
  item: number;
  location: number;
  posting_date: string;
  document_no: string;
  kind: ItemEntryKind;
  quantity: string;
  remaining_qty: string;
  invoiced_qty: string;
  lot_no: string | null;
  serial_no: string | null;
  expiration_date: string | null;
  transfer_from_entry: number | null;
  reverses_entry: number | null;
  memo: string;
  estimated_unit_cost: string | null;
  cost_actual: string;
  cost_expected: string;
  not_invoiced_qty: string;
  source_type?: "customer" | "vendor" | "none" | null;
  source_no?: string | null;
  source_description?: string | null;
  order_no?: string | null;
}

export interface ItemEntriesQuery {
  item?: number;
  location?: number;
  kind?: ItemEntryKind;
  from?: string;
  to?: string;
  open?: boolean;
}

export interface ValueEntry {
  entry_no: number;
  item_entry_no: number;
  item: number;
  location: number;
  posting_date: string;
  document_no: string;
  item_kind: ItemEntryKind;
  kind: string;
  valued_qty: string;
  cost_amount: string;
  expected: boolean;
  gl_status: { posted: { kernel: number } | { parallel_only: number } } | string;
  business_group: string | null;
  memo: string;
}

export interface ItemStats {
  item: number;
  from: string;
  to: string;
  on_hand: string;
  inventory_value: string;
  unit_cost: string;
  last_direct_cost: string;
  quantity_purchased: string;
  purchase_cost: string;
  quantity_sold: string;
  revenue: string;
  cost_of_sales: string;
  margin: string;
  margin_pct: string;
  quantity_adjusted: string;
}

export interface InventoryPostingGroup {
  code: string;
  description: string;
}

export interface ValuationLine {
  item: number;
  category: string | null;
  location: number | null;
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
  average_unit_cost: string;
  cost_posted_to_gl: string;
}

export type TrackingPolicy = "none" | "serial" | { lot: { require_expiration: boolean; fefo: boolean } };

export interface CreateItemReq {
  code: string;
  name: string;
  base_uom: string;
  product_group: string | null;
  unit_price?: string | null;
  category: string | null;
  costing_method: CostingMethod | null;
  standard_cost: string;
  indirect_cost_pct: string;
  overhead_rate: string;
  inventory_posting_group: string | null;
  tracking: TrackingPolicy;
  uom_conversions: Record<string, string>;
  gross_weight?: string | null;
  net_weight?: string | null;
  unit_volume?: string | null;
  item_type?: ItemType;
}

export interface UpdateItemReq {
  code?: string;
  name: string;
  standard_cost: string;
  indirect_cost_pct: string | null;
  overhead_rate: string | null;
  inventory_posting_group: string | null;
  blocked: boolean;
  unit_price?: string | null;
  product_group?: { set: string } | "clear" | null;
  gross_weight?: string | null;
  net_weight?: string | null;
  unit_volume?: string | null;
  allow_invoice_disc?: boolean | null;
  expected_version?: number;
}

export interface UpdateLocationReq {
  code?: string;
  name: string;
  in_transit: boolean;
  blocked: boolean;
  require_receive: boolean;
  require_shipment: boolean;
  expected_version?: number;
}

export interface ItemCategory {
  code: string;
  name: string;
  parent: string | null;
}

export interface Bin {
  location: number;
  bin_code: string;
  description: string;
  bin_ranking: number;
}

export type InvDocKind = "receipt" | "shipment";
export type InvDraftStatus = "open" | "posted";

export interface InvDocLine {
  line_no: number;
  item: number | null;
  quantity: string;
  unit_cost: string | null;
  lot_no: string | null;
  serial_no: string | null;
  expiration_date: string | null;
}

export interface InvDoc {
  gl_tx?: GlTransactionId | null;
  withdrawn?: boolean;
  no: string;
  kind: InvDocKind;
  posting_date: string;
  location: number;
  reason: string | null;
  memo: string;
  status: InvDraftStatus;
  posted_on: string | null;
  lines: InvDocLine[];
  version: number;
}

export interface InvDocHeader {
  kind: InvDocKind;
  posting_date: string;
  location: number;
  reason: string | null;
  memo: string;
}

export interface PatchInvDocReq {
  header?: InvDocHeader;
  upsert: InvDocLine[];
  delete: number[];
  version: number;
}

export interface InvDocPatchResult {
  no: string;
  version: number;
  rejected: { line_no: number | null; message: string }[];
}

export interface PostDraftReq {
  version: number;
  reason: string | null;
  dimensions: [string, string][];
  description: string;
}

export interface CountLine {
  line_no: number;
  item: number;
  location: number;
  lot_no: string | null;
  serial_no: string | null;
  expiration_date: string | null;
  qty_calculated: string;
  qty_counted: string | null;
  unit_cost: string;
}

export interface CountSheet {
  gl_tx?: GlTransactionId | null;
  withdrawn?: boolean;
  line_count?: number;
  no: string;
  count_date: string;
  location: number | null;
  memo: string;
  status: InvDraftStatus;
  lines: CountLine[];
  version: number;
}

export interface CountEntry {
  line_no: number | null;
  qty_counted: string | null;
  item: number | null;
  location: number | null;
  lot_no: string | null;
  serial_no: string | null;
  expiration_date: string | null;
}

export type RevalScope = "per_item_entry" | "per_item_location";

export interface RevalLine {
  line_no: number;
  item: number;
  location: number;
  inbound_entry: number | null;
  remaining_qty: string;
  old_value: string;
  old_unit_cost: string;
  new_unit_cost: string;
  new_value: string;
  reval_delta: string;
}

export interface RevalDraft {
  gl_tx?: GlTransactionId | null;
  line_count?: number;
  no: string;
  posting_date: string;
  scope: RevalScope;
  location: number | null;
  memo: string;
  status: InvDraftStatus;
  reverses: string | null;
  lines: RevalLine[];
  version: number;
}

export interface InventoryPeriod {
  ending_date: string;
  closed: boolean;
  closed_at: string | null;
  memo: string;
}

export interface ChargeType {
  code: string;
  name: string;
  product_group: null;
  blocked: boolean;
  version: number;
}

export interface LandedCostLine {
  posting_date: string;
  charge_document_no: string;
  item: number;
  location: number;
  item_entry: number;
  receipt_document_no: string | null;
  receipt_date: string | null;
  receipt_quantity: string | null;
  amount: string;
  memo: string;
}

export type AllocationMethod = "equally" | "by_amount" | "by_quantity" | "by_weight" | "by_volume";

export interface LandedCostTarget {
  inbound_entry: number;
  amount_basis: string | null;
  weight_basis: string | null;
  volume_basis: string | null;
}

export interface PostItemChargeReq {
  charge_document_no: string;
  posting_date: string;
  allocation_method: AllocationMethod;
  total_charge_base: string;
  targets: LandedCostTarget[];
  run_adjust_cost: boolean;
  reason: string | null;
  dimensions: [string, string][];
  memo: string;
}

export interface PostedItemCharge {
  assignment_no: number;
  charge_document_no: string;
  posting_date: string;
  allocation_method: AllocationMethod;
  total_charge_base: string;
  allocation_result: {
    method: AllocationMethod;
    total_charge: string;
    allocations: { inbound_entry: number; basis: string; allocated_amount: string }[];
  };
  adjusted_value_entries: number[];
  gl_txs: unknown[];
}

export type TransferOrderStatus = "open" | "released" | "shipped" | "partially_received" | "received" | "cancelled";

export interface TransferOrderLine {
  line_no: number;
  item: number;
  variant_id?: number | null;
  uom: string;
  quantity: string;
  qty_shipped: string;
  qty_received: string;
  qty_to_ship: string;
  qty_to_receive: string;
  lot_no?: string | null;
  serial_no?: string | null;
  expiration_date?: string | null;
  transfer_from_bin?: string | null;
  transfer_to_bin?: string | null;
}

export interface TransferOrder {
  gl_tx?: GlTransactionId | null;
  order_no: string;
  from_location: number;
  in_transit_location: number | null;
  to_location: number;
  shipment_date: string;
  receipt_date: string;
  direct_transfer: boolean;
  status: TransferOrderStatus;
  lines: TransferOrderLine[];
  memo: string;
  posting_date: string | null;
  version: number;
}

export interface CreateTransferOrderReq {
  order_no: string;
  from_location: number;
  in_transit_location?: number | null;
  to_location: number;
  shipment_date: string;
  receipt_date?: string | null;
  direct_transfer?: boolean;
  lines: TransferOrderLine[];
  memo: string;
  posting_date: string | null;
  expected_version?: number;
}

export interface TransferOrderHandlingReq {
  expected_version: number;
  posting_date: string | null;
  lines: Record<string, { qty_to_ship: string; qty_to_receive: string }>;
}

export interface TransferOrderActionReq {
  posting_date: string;
  memo: string;
  line_quantities?: Record<string, string> | null;
}

export type ItemJournalEntryKind = "positive_adjustment" | "negative_adjustment" | "reclassification";

export interface ItemJournalLineReq {
  line_no: number;
  posting_date: string;
  document_no: string;
  kind: ItemJournalEntryKind;
  item: number;
  variant_id: number | null;
  location: number;
  new_location: number | null;
  bin: string | null;
  new_bin: string | null;
  uom: string;
  quantity: string;
  unit_cost: string | null;
  lot_no: string | null;
  new_lot_no: string | null;
  serial_no: string | null;
  new_serial_no: string | null;
  package_no: string | null;
  new_package_no: string | null;
  expiration_date: string | null;
  new_expiration_date: string | null;
  applies_to_entry: number | null;
  applies_from_entry: number | null;
  dimensions: [string, string][];
  new_dimensions: [string, string][] | null;
  memo: string;
}

export interface PostItemJournalReq {
  batch: {
    batch_name: string;
    source_code: "item_journal" | "phys_inventory_journal" | "item_reclass_journal";
    lines: ItemJournalLineReq[];
  };
}

export interface ItemJournalPostResult {
  batch_name: string;
  source_code: string;
  moves: unknown[];
  gl_transactions: unknown[];
}

export type ItemAttributeType = "option" | "text" | "integer" | "decimal" | "date";

export type AttributeValue =
  | { option: string }
  | { text: string }
  | { integer: number }
  | { decimal: string }
  | { date: string };

export interface ItemAttribute {
  system_id: number;
  name: string;
  attribute_type: ItemAttributeType;
  unit_of_measure: string;
  blocked: boolean;
}

export interface ItemAttributeValue {
  system_id: number;
  attribute_id: number;
  value: AttributeValue;
  blocked: boolean;
}

export interface AttributeBody {
  name: string;
  attribute_type: ItemAttributeType;
  unit_of_measure: string | null;
  blocked: boolean | null;
}

export interface CategoryAttributeRow {
  attribute_id: number;
  value_id: number;
  inherited_from: string | null;
}

export type DirectTransferPosting = "direct_transfer" | "receipt_and_shipment";

export interface TransferRoute {
  from_location: number;
  to_location: number;
  in_transit_location: number | null;
  shipping_agent_code: string | null;
  shipping_agent_service_code: string | null;
  transit_time: string | null;
  direct_transfer_posting: DirectTransferPosting | null;
}

export type TransferRouteRow = TransferRoute & { version: number };

const i = (code: string) => `${book(code)}/inventory`;
const once = () => crypto.randomUUID();

export type PostedTransferKind = "shipment" | "receipt";

export interface PostedTransferHead {
  kind: PostedTransferKind;
  document_no: string;
  order_no: string;
  posting_date: string;
  from_location: number;
  to_location: number;
  in_transit_location: number;
  memo: string;
  line_count: number;
  quantity: string;
  withdrawn: boolean;
  gl_tx: GlTransactionId | null;
}

export interface PostedTransferLine {
  order_line_no: number;
  item: number;
  variant_id: number | null;
  uom: string;
  quantity: string;
  bin?: string | null;
  to_bin?: string | null;
  undone?: boolean;
  undo_in_transit_entry?: number | null;
}

export interface PostedTransferDoc {
  document_no: string;
  order_no: string;
  posting_date: string;
  from_location: number;
  to_location: number;
  in_transit_location: number;
  direct_transfer: boolean;
  lines: PostedTransferLine[];
  memo: string;
}

export interface PostedTransferMove {
  line_no: number;
  item_no: string;
  description: string;
  from_location: string;
  to_location: string;
  quantity: string;
  uom: string;
}

export interface PostedTransferDeletePreview {
  kind: PostedTransferKind;
  document_no: string;
  original_date: string;
  effective_date: string;
  suggested_document_no: string;
  blockers: string[];
  gl_tx: GlTransactionId | null;
  gl: DeletePostedPreview | null;
  moves: PostedTransferMove[];
}

export interface PostedTransferDeleted {
  original_document_no: string;
  reversal_document_no: string;
  reversal_date: string;
  reversal: GlTransactionId | null;
}

export interface InventoryDocDeletePreview {
  document_no: string;
  original_date: string;
  effective_date: string;
  suggested_document_no: string;
  blockers: string[];
  moves: PostedTransferMove[];
}

export interface InventoryDocDeleted {
  original_document_no: string;
  reversal_document_no: string;
  reversal_date: string;
}

export const inventoryApi = {
  noGlDocDeletePreview: (code: string, documentNo: string) =>
    request<InventoryDocDeletePreview>(`${i(code)}/posted-docs/${encodeURIComponent(documentNo)}/delete-preview`),
  deleteNoGlDoc: (code: string, documentNo: string) =>
    request<InventoryDocDeleted>(`${i(code)}/posted-docs/${encodeURIComponent(documentNo)}`, {
      method: "DELETE",
      idempotencyKey: crypto.randomUUID(),
    }),
  postedTransfers: (code: string, kind: PostedTransferKind, query: Query) =>
    request<PostedTransferHead[]>(`${i(code)}/posted-transfer-${kind}s`, { query }),
  postedTransfer: (code: string, kind: PostedTransferKind, documentNo: string) =>
    request<PostedTransferDoc>(`${i(code)}/posted-transfer-${kind}s/${encodeURIComponent(documentNo)}`),
  postedTransferDeletePreview: (code: string, documentNo: string) =>
    request<PostedTransferDeletePreview>(`${i(code)}/posted-transfers/${encodeURIComponent(documentNo)}/delete-preview`),
  deletePostedTransfer: (code: string, documentNo: string) =>
    request<PostedTransferDeleted>(`${i(code)}/posted-transfers/${encodeURIComponent(documentNo)}`, {
      method: "DELETE",
      idempotencyKey: crypto.randomUUID(),
    }),
  itemsPage: (code: string, query: Query) => requestPage<Item>(`${i(code)}/items`, { query }),
  locationsPage: (code: string, query: Query) => requestPage<Location>(`${i(code)}/locations`, { query }),
  entriesPage: (code: string, query: Query) => requestPage<ItemEntry>(`${i(code)}/entries`, { query }),
  valueEntriesPage: (code: string, query: Query) => requestPage<ValueEntry>(`${i(code)}/value-entries`, { query }),
  documentsPage: (code: string, query: Query) => requestPage<InvDoc>(`${i(code)}/documents`, { query }),
  transferOrdersPage: (code: string, query: Query) =>
    requestPage<TransferOrder>(`${i(code)}/transfer-orders`, { query }),
  items: (code: string) => request<Item[]>(`${i(code)}/items`),
  item: (code: string, id: number) => request<Item>(`${i(code)}/items/${id}`),
  valuation: (
    code: string,
    q: {
      from_date?: string;
      as_of_date?: string;
      by_location?: "true" | "false";
      item_filter?: number;
      location_filter?: number;
    } = {},
  ) => request<ValuationLine[]>(`${i(code)}/valuation`, { query: q }),
  postingGroups: (code: string) => request<InventoryPostingGroup[]>(`${i(code)}/posting-groups`),
  setup: (code: string) => request<{ default_costing_method: CostingMethod }>(`${i(code)}/setup`),
  createItem: (code: string, body: CreateItemReq, key: string) =>
    request<Item>(`${i(code)}/items`, { method: "POST", body, idempotencyKey: key }),
  updateItem: (code: string, id: number, body: UpdateItemReq) =>
    request<Item>(`${i(code)}/items/${id}`, { method: "PUT", body }),
  deleteItem: (code: string, id: number) => request<void>(`${i(code)}/items/${id}`, { method: "DELETE" }),
  setItemType: (code: string, id: number, item_type: ItemType) =>
    request<Item>(`${i(code)}/items/${id}/item-type`, { method: "PUT", body: { item_type }, idempotencyKey: crypto.randomUUID() }),
  setItemVatProdGroup: (code: string, id: number, group: string | null) =>
    request<Item>(`${i(code)}/items/${id}/vat-prod-group`, { method: "PUT", body: { group }, idempotencyKey: crypto.randomUUID() }),
  setItemTradeSettings: (code: string, id: number, body: ItemTradeSettingsReq) =>
    request<Item>(`${i(code)}/items/${id}/trade-settings`, { method: "PUT", body, idempotencyKey: crypto.randomUUID() }),
  assignCategory: (code: string, id: number, category: string | null) =>
    request<unknown>(`${i(code)}/items/${id}/category`, { method: "PUT", body: { category } }),
  location: (code: string, id: number) => request<Location>(`${i(code)}/locations/${id}`),
  createLocation: (code: string, body: { code: string; name: string; in_transit: boolean }, key: string) =>
    request<Location>(`${i(code)}/locations`, { method: "POST", body, idempotencyKey: key }),
  updateLocation: (code: string, id: number, body: UpdateLocationReq) =>
    request<Location>(`${i(code)}/locations/${id}`, { method: "PUT", body }),
  deleteLocation: (code: string, id: number) =>
    request<{ id: number; deleted: boolean }>(`${i(code)}/locations/${id}`, { method: "DELETE" }),
  transferOrders: (code: string) => request<TransferOrder[]>(`${i(code)}/transfer-orders`),
  transferOrder: (code: string, orderNo: string) =>
    request<TransferOrder>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}`),
  createTransferOrder: (code: string, body: CreateTransferOrderReq) =>
    request<TransferOrder>(`${i(code)}/transfer-orders`, { method: "POST", body, idempotencyKey: once() }),
  updateTransferOrder: (code: string, orderNo: string, body: CreateTransferOrderReq) =>
    request<TransferOrder>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}`, { method: "PUT", body }),
  setTransferOrderHandling: (code: string, orderNo: string, body: TransferOrderHandlingReq) =>
    request<TransferOrder>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/handling`, { method: "PUT", body }),
  deleteTransferOrder: (code: string, orderNo: string) =>
    request<void>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}`, { method: "DELETE" }),
  releaseTransferOrder: (code: string, orderNo: string) =>
    request<TransferOrder>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/release`, {
      method: "POST",
      idempotencyKey: once(),
    }),
  reopenTransferOrder: (code: string, orderNo: string) =>
    request<TransferOrder>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/reopen`, {
      method: "POST",
      idempotencyKey: once(),
    }),
  cancelTransferOrder: (code: string, orderNo: string) =>
    request<TransferOrder>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/cancel`, {
      method: "POST",
      idempotencyKey: once(),
    }),
  shipTransferOrder: (code: string, orderNo: string, body: TransferOrderActionReq) =>
    request<unknown[]>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/ship`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  receiveTransferOrder: (code: string, orderNo: string, body: TransferOrderActionReq) =>
    request<unknown[]>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/receive`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  postDirectTransferOrder: (code: string, orderNo: string, body: TransferOrderActionReq) =>
    request<unknown>(`${i(code)}/transfer-orders/${encodeURIComponent(orderNo)}/post-direct`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  categories: (code: string) => request<ItemCategory[]>(`${i(code)}/categories`),
  createCategory: (code: string, body: ItemCategory) =>
    request<ItemCategory>(`${i(code)}/categories`, { method: "POST", body, idempotencyKey: once() }),
  updateCategory: (code: string, cat: string, body: { name: string; parent: string | null }) =>
    request<ItemCategory>(`${i(code)}/categories/${encodeURIComponent(cat)}`, { method: "PUT", body }),
  deleteCategory: (code: string, cat: string) =>
    request<void>(`${i(code)}/categories/${encodeURIComponent(cat)}`, { method: "DELETE" }),
  bins: (code: string) => request<Bin[]>(`${i(code)}/bins`),
  upsertBin: (code: string, body: Bin) =>
    request<Bin>(`${i(code)}/bins`, { method: "POST", body, idempotencyKey: once() }),
  documents: (code: string, q: { kind?: InvDocKind; status?: InvDraftStatus } = {}) =>
    request<InvDoc[]>(`${i(code)}/documents`, { query: q }),
  document: (code: string, no: string) => request<InvDoc>(`${i(code)}/documents/${encodeURIComponent(no)}`),
  createDocument: (code: string, body: InvDoc) => request<InvDoc>(`${i(code)}/documents`, { method: "POST", body }),
  updateDocument: (code: string, body: InvDoc) =>
    request<InvDoc>(`${i(code)}/documents/${encodeURIComponent(body.no)}`, { method: "PUT", body }),
  patchDocument: (code: string, no: string, body: PatchInvDocReq) =>
    request<InvDocPatchResult>(`${i(code)}/documents/${encodeURIComponent(no)}`, { method: "PATCH", body }),
  deleteDocument: (code: string, no: string) =>
    request<void>(`${i(code)}/documents/${encodeURIComponent(no)}`, { method: "DELETE" }),
  postDocument: (code: string, no: string, body: PostDraftReq) =>
    request<{ no: string; moves: unknown[]; gl_transactions: number }>(
      `${i(code)}/documents/${encodeURIComponent(no)}/post`,
      { method: "POST", body, idempotencyKey: once() },
    ),
  countSheets: (code: string, query: Query = {}) => request<CountSheet[]>(`${i(code)}/count-sheets`, { query }),
  countSheet: (code: string, no: string) => request<CountSheet>(`${i(code)}/count-sheets/${encodeURIComponent(no)}`),
  createCountSheet: (
    code: string,
    body: { no: string; count_date: string; location: number | null; items: number[] | null; memo: string },
  ) => request<CountSheet>(`${i(code)}/count-sheets`, { method: "POST", body, idempotencyKey: once() }),
  deleteCountSheet: (code: string, no: string) =>
    request<void>(`${i(code)}/count-sheets/${encodeURIComponent(no)}`, { method: "DELETE" }),
  saveCounts: (code: string, no: string, body: { version: number; entries: CountEntry[] }) =>
    request<CountSheet>(`${i(code)}/count-sheets/${encodeURIComponent(no)}/counts`, { method: "PUT", body }),
  postCountSheet: (code: string, no: string, body: PostDraftReq) =>
    request<{ document_no: string; adjusted_lines: number; unchanged_lines: number }>(
      `${i(code)}/count-sheets/${encodeURIComponent(no)}/post`,
      { method: "POST", body, idempotencyKey: once() },
    ),
  revaluations: (code: string, query: Query = {}) => request<RevalDraft[]>(`${i(code)}/revaluations`, { query }),
  revaluation: (code: string, no: string) => request<RevalDraft>(`${i(code)}/revaluations/${encodeURIComponent(no)}`),
  createRevaluation: (
    code: string,
    body: {
      no: string;
      posting_date: string;
      scope: RevalScope;
      items: number[] | null;
      location: number | null;
      memo: string;
    },
  ) => request<RevalDraft>(`${i(code)}/revaluations`, { method: "POST", body, idempotencyKey: once() }),
  deleteRevaluation: (code: string, no: string) =>
    request<void>(`${i(code)}/revaluations/${encodeURIComponent(no)}`, { method: "DELETE" }),
  saveRevaluationLines: (
    code: string,
    no: string,
    body: { version: number; entries: { line_no: number; new_unit_cost: string | null; new_value: string | null }[] },
  ) => request<RevalDraft>(`${i(code)}/revaluations/${encodeURIComponent(no)}/lines`, { method: "PUT", body }),
  postRevaluation: (code: string, no: string, body: PostDraftReq) =>
    request<{ no: string; gl_transactions: number }>(`${i(code)}/revaluations/${encodeURIComponent(no)}/post`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  reverseRevaluation: (
    code: string,
    no: string,
    body: { no: string; posting_date: string; memo: string; dimensions: []; description: string },
  ) =>
    request<{ no: string; gl_transactions: number }>(`${i(code)}/revaluations/${encodeURIComponent(no)}/reverse`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  periods: (code: string) => request<InventoryPeriod[]>(`${i(code)}/periods`),
  closePeriod: (code: string, body: { ending_date: string; memo: string }) =>
    request<InventoryPeriod>(`${i(code)}/periods/close`, { method: "POST", body, idempotencyKey: once() }),
  reopenPeriod: (code: string, body: { ending_date: string }) =>
    request<InventoryPeriod>(`${i(code)}/periods/reopen`, { method: "POST", body, idempotencyKey: once() }),
  adjustCost: (code: string, body: { adjustment_date: string; document_no: string }) =>
    request<{ adjustment_date: string; document_no: string; created_entries: ValueEntry[] }>(`${i(code)}/adjust-cost`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  postCost: (code: string, body: { document_no: string }) =>
    request<{ document_no: string; entries: number; transactions: number }>(`${i(code)}/post-cost`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  chargeTypes: (code: string) => request<ChargeType[]>(`${i(code)}/charge-types`),
  landedCost: (code: string, q: { from?: string; to?: string; item?: number } = {}) =>
    request<LandedCostLine[]>(`${i(code)}/landed-cost`, { query: q }),
  itemCharges: (code: string) => request<PostedItemCharge[]>(`${book(code)}/purchases/item-charges`),
  postItemCharge: (code: string, body: PostItemChargeReq) =>
    request<PostedItemCharge>(`${book(code)}/purchases/item-charges`, { method: "POST", body, idempotencyKey: once() }),
  locations: (code: string) => request<Location[]>(`${i(code)}/locations`),
  entries: (code: string, q: ItemEntriesQuery = {}) =>
    request<ItemEntry[]>(`${i(code)}/entries`, {
      query: { ...q, open: q.open === undefined ? undefined : String(q.open) },
    }),
  valueEntries: (
    code: string,
    q: { item?: number; location?: number; item_entry?: number; document_no?: string; from?: string; to?: string } = {},
  ) => request<ValueEntry[]>(`${i(code)}/value-entries`, { query: q }),
  itemStats: (code: string, id: number, q: { from?: string; to?: string } = {}) =>
    request<ItemStats>(`${i(code)}/items/${id}/stats`, { query: q }),
  postItemJournal: (code: string, body: PostItemJournalReq) =>
    request<ItemJournalPostResult>(`${i(code)}/item-journal/post`, { method: "POST", body, idempotencyKey: once() }),
  changeItemCosting: (code: string, id: number, body: { base_uom: string; costing_method: string }) =>
    request<Item>(`${i(code)}/items/${id}/costing`, { method: "POST", body, idempotencyKey: once() }),
  attributes: (code: string) => request<ItemAttribute[]>(`${i(code)}/attributes`),
  attributeValues: (code: string, attributeId: number) =>
    request<ItemAttributeValue[]>(`${i(code)}/attributes/${attributeId}/values`),
  itemAttributes: (code: string, id: number) => request<Record<string, number>>(`${i(code)}/items/${id}/attributes`),
  setItemUomConversion: (code: string, id: number, uom: string, qtyPerUnit: string) =>
    request<Item>(`${i(code)}/items/${id}/uom-conversions/${encodeURIComponent(uom)}`, {
      method: "PUT",
      body: { qty_per_unit_of_measure: qtyPerUnit },
      idempotencyKey: once(),
    }),
  removeItemUomConversion: (code: string, id: number, uom: string) =>
    request<Item>(`${i(code)}/items/${id}/uom-conversions/${encodeURIComponent(uom)}`, {
      method: "DELETE",
      idempotencyKey: once(),
    }),
  setItemAttribute: (code: string, id: number, attributeId: number, value: AttributeValue) =>
    request<{ value_id: number }>(`${i(code)}/items/${id}/attributes/${attributeId}`, {
      method: "PUT",
      body: { value },
      idempotencyKey: once(),
    }),
  removeItemAttribute: (code: string, id: number, attributeId: number) =>
    request<void>(`${i(code)}/items/${id}/attributes/${attributeId}`, { method: "DELETE", idempotencyKey: once() }),
  addAttribute: (code: string, body: AttributeBody) =>
    request<ItemAttribute>(`${i(code)}/attributes`, { method: "POST", body, idempotencyKey: once() }),
  updateAttribute: (code: string, attributeId: number, body: AttributeBody) =>
    request<ItemAttribute>(`${i(code)}/attributes/${attributeId}`, { method: "PUT", body, idempotencyKey: once() }),
  deleteAttribute: (code: string, attributeId: number) =>
    request<void>(`${i(code)}/attributes/${attributeId}`, { method: "DELETE", idempotencyKey: once() }),
  addAttributeValue: (code: string, attributeId: number, body: { value: AttributeValue; blocked?: boolean | null }) =>
    request<ItemAttributeValue>(`${i(code)}/attributes/${attributeId}/values`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  updateAttributeValue: (
    code: string,
    valueId: number,
    body: { attribute_id: number; value: AttributeValue; blocked?: boolean | null },
  ) =>
    request<ItemAttributeValue>(`${i(code)}/attribute-values/${valueId}`, { method: "PUT", body, idempotencyKey: once() }),
  deleteAttributeValue: (code: string, valueId: number) =>
    request<void>(`${i(code)}/attribute-values/${valueId}`, { method: "DELETE", idempotencyKey: once() }),
  category: (code: string, cat: string) => request<ItemCategory>(`${i(code)}/categories/${encodeURIComponent(cat)}`),
  categoryAttributes: (code: string, cat: string) =>
    request<CategoryAttributeRow[]>(`${i(code)}/categories/${encodeURIComponent(cat)}/attributes`),
  setCategoryAttribute: (code: string, cat: string, attributeId: number, value: AttributeValue) =>
    request<{ value_id: number }>(`${i(code)}/categories/${encodeURIComponent(cat)}/attributes/${attributeId}`, {
      method: "PUT",
      body: { value },
      idempotencyKey: once(),
    }),
  removeCategoryAttribute: (code: string, cat: string, attributeId: number, removeFromItems: boolean) =>
    request<void>(`${i(code)}/categories/${encodeURIComponent(cat)}/attributes/${attributeId}`, {
      method: "DELETE",
      query: { remove_from_items: String(removeFromItems) },
      idempotencyKey: once(),
    }),
  updateCategoryWithAttributes: (
    code: string,
    cat: string,
    body: { name: string; parent: string | null; remove_old_attributes: boolean },
  ) =>
    request<ItemCategory>(`${i(code)}/categories/${encodeURIComponent(cat)}/update-with-attributes`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  deleteCategoryWithAttributes: (code: string, cat: string, deleteInherited: boolean) =>
    request<void>(`${i(code)}/categories/${encodeURIComponent(cat)}/delete-with-attributes`, {
      method: "POST",
      body: { delete_inherited_attributes: deleteInherited },
      idempotencyKey: once(),
    }),
  transferRoutes: (code: string) => request<TransferRouteRow[]>(`${i(code)}/transfer-routes`),
  putTransferRoute: (code: string, body: TransferRoute) =>
    request<TransferRoute>(`${i(code)}/transfer-routes`, { method: "PUT", body, idempotencyKey: once() }),
  deleteTransferRoute: (code: string, from: number, to: number, version: number) =>
    request<TransferRoute>(`${i(code)}/transfer-routes/${from}/${to}`, {
      method: "DELETE",
      query: { expected_version: version },
      idempotencyKey: once(),
    }),
  itemsDueForCounting: (code: string, work_date: string) =>
    request<CountingDueItem[]>(`${i(code)}/counting-periods/items-due`, { query: { work_date } }),
  calculateInventoryValue: (code: string, body: CalculateInventoryValueReq) =>
    request<RevalDraft>(`${i(code)}/revaluations`, { method: "POST", body, idempotencyKey: once() }),
  itemApplications: (code: string, q: { item?: number; inbound_entry?: number; outbound_entry?: number }) =>
    request<ItemApplication[]>(`${i(code)}/applications`, { query: q }),
};

export interface CountingDueItem {
  item: number;
  counting_period: string;
  count_frequency_per_year: number;
  last_counting_date: string | null;
  next_counting_start: string;
  next_counting_end: string;
}

export type RevalCalcScope = "per_item_entry" | "per_item" | "per_item_location" | "per_item_variant" | "per_item_location_variant";

export interface CalculateInventoryValueReq {
  no: string;
  posting_date: string;
  scope: RevalCalcScope;
  calc_base: "calculated" | "last_direct_cost";
  items: number[] | null;
  location: number | null;
  variant: number | null;
  memo: string;
}

export interface ItemApplication {
  application_no: number;
  kind: "quantity" | "cost";
  inbound_entry: number;
  outbound_entry: number;
  quantity: string;
  cost_allocated: string;
  fills_negative: boolean;
  cost_application: boolean;
}
