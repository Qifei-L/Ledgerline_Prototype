
import type {
  DocKind,
  FaLinePostingType,
  FixedAssetTarget,
  ItemChargeTarget,
  TradeDocExtra,
  TradeDocInput,
  TradeDocument,
  TradeLine,
  TradeSide,
} from "../api/trade";
import type { RatePair } from "../api/setup";
import { isDecimal, negateDecimal, subtractDecimals } from "./decimal";
export { isDecimal as isDecimalText } from "./decimal";
import { parseDecimal } from "./format";

export interface DocType {
  side: TradeSide;
  kind: DocKind;
  path: string;
  list: string;
  card: string;
  postedList: string;
  postedCard: string;
  party: string;
}

export const DOC_TYPES: DocType[] = [
  {
    side: "sales",
    kind: "invoice",
    path: "sales/invoices",
    list: "Sales Invoices",
    card: "Sales Invoice",
    postedList: "Posted Sales Invoices",
    postedCard: "Posted Sales Invoice",
    party: "Customer",
  },
  {
    side: "sales",
    kind: "credit_memo",
    path: "sales/credit-memos",
    list: "Sales Credit Memos",
    card: "Sales Credit Memo",
    postedList: "Posted Sales Credit Memos",
    postedCard: "Posted Sales Credit Memo",
    party: "Customer",
  },
  {
    side: "purchase",
    kind: "invoice",
    path: "purchases/invoices",
    list: "Purchase Invoices",
    card: "Purchase Invoice",
    postedList: "Posted Purchase Invoices",
    postedCard: "Posted Purchase Invoice",
    party: "Vendor",
  },
  {
    side: "purchase",
    kind: "credit_memo",
    path: "purchases/credit-memos",
    list: "Purchase Credit Memos",
    card: "Purchase Credit Memo",
    postedList: "Posted Purchase Credit Memos",
    postedCard: "Posted Purchase Credit Memo",
    party: "Vendor",
  },
];

export function docType(side: TradeSide, kind: DocKind): DocType | undefined {
  return DOC_TYPES.find((t) => t.side === side && t.kind === kind);
}

export function postedPath(t: DocType): string {
  const [side, rest] = t.path.split("/");
  return `${side}/posted-${rest}`;
}

export interface ChargeForm {
  code: string | null;
  method: ItemChargeTarget["allocation_method"];
  targets: ItemChargeTarget["targets"];
  run_adjust_cost: boolean;
}

export function newCharge(): ChargeForm {
  return { code: null, method: "by_amount", targets: [], run_adjust_cost: true };
}

const LINE_KEEP = [
  "description_2",
  "gross_weight",
  "net_weight",
  "unit_volume",
  "allow_invoice_disc",
  "deferral_code",
  "deferral_plan",
  "return_reason_code",
  "purchasing_code",
  "blanket_order_link",
  "special_order_link",
] as const;

export type LineExtra = Record<string, unknown>;

export type DocExtra = Partial<TradeDocExtra> & Record<string, unknown>;

export const PARTY_DEFAULTED: (keyof TradeDocExtra)[] = [
  "bill_or_pay_party",
  "posting_group_id",
  "vat_bus_group",
  "payment_terms_id",
  "payment_method_id",
];

export interface LineForm {
  line_no: number;
  type: "gl_account" | "item" | "charge_item" | "fixed_asset" | "comment";
  account: number | null;
  item: number | null;
  location: number | null;
  uom: string;
  description: string;
  quantity: string;
  unit_price: string;
  discount_pct: string;
  vat_prod_group: string | null;
  dimensions: [string, string][];
  charge?: ChargeForm;
  fa?: FixedAssetTarget;
  keep?: Partial<Extract<TradeLine["target"], { item: unknown }>["item"]>;
  extra?: LineExtra;
}

export interface DocForm {
  side: TradeSide;
  kind: DocKind;
  party: number | null;
  document_no: string;
  external_document_no: string;
  reason: string;
  posting_date: string;
  document_date: string;
  due_date: string;
  currency: string;
  prices_include_vat: boolean;
  rates: Record<string, RatePair>;
  dimensions: [string, string][];
  description: string;
  invoice_discount: string;
  extra: DocExtra;
  lines: LineForm[];
}

export const LINE_STEP = 10000;

export function newLine(lineNo: number): LineForm {
  return {
    line_no: lineNo,
    type: "gl_account",
    account: null,
    item: null,
    location: null,
    uom: "",
    description: "",
    quantity: "1",
    unit_price: "0",
    discount_pct: "0",
    vat_prod_group: null,
    dimensions: [],
  };
}

export function nextLineNo(lines: LineForm[]): number {
  return Math.max(0, ...lines.map((l) => l.line_no)) + LINE_STEP;
}

export function newForm(side: TradeSide, kind: DocKind, date: string, currency: string): DocForm {
  return {
    side,
    kind,
    party: null,
    document_no: "",
    external_document_no: "",
    reason: "",
    posting_date: date,
    document_date: date,
    due_date: date,
    currency,
    prices_include_vat: false,
    rates: {},
    dimensions: [],
    description: "",
    invoice_discount: "",
    extra: {},
    lines: [newLine(LINE_STEP)],
  };
}

function lineForm(l: TradeLine): LineForm {
  const extra: LineExtra = {};
  for (const k of LINE_KEEP) if (l[k] !== undefined) extra[k] = l[k];
  const base = {
    extra,
    line_no: l.line_no,
    description: l.description,
    quantity: l.quantity,
    unit_price: l.unit_price,
    discount_pct: l.discount_pct,
    vat_prod_group: l.vat_prod_group ?? null,
    dimensions: l.dimensions,
  };
  if (l.target === "comment") {
    return { ...base, type: "comment", account: null, item: null, location: null, uom: "" };
  }
  if ("gl_account" in l.target) {
    return { ...base, type: "gl_account", account: l.target.gl_account, item: null, location: null, uom: "" };
  }
  if ("fixed_asset" in l.target) {
    return { ...base, type: "fixed_asset", account: null, item: null, location: null, uom: "", fa: l.target.fixed_asset };
  }
  if ("item_charge" in l.target) {
    const c = l.target.item_charge;
    return {
      ...base,
      type: "charge_item",
      account: c.gl_account ?? null,
      item: null,
      location: null,
      uom: "",
      charge: { code: c.charge_code, method: c.allocation_method, targets: c.targets, run_adjust_cost: c.run_adjust_cost },
    };
  }
  const t = l.target.item;
  return {
    ...base,
    type: "item",
    account: t.gl_account ?? null,
    item: t.item,
    location: t.location,
    uom: t.uom,
    keep: {
      lot_no: t.lot_no,
      serial_no: t.serial_no,
      expiration_date: t.expiration_date,
      return_cost: t.return_cost,
      appl_from_item_entry: t.appl_from_item_entry,
      appl_to_item_entry: t.appl_to_item_entry,
    },
  };
}

export function formOf(d: TradeDocument): DocForm {
  const {
    side: _s,
    kind: _k,
    status: _st,
    party: _p,
    document_no: _no,
    external_document_no: _x,
    reason: _r,
    user: _u,
    posting_date: _pd,
    document_date: _dd,
    due_date: _due,
    currency: _c,
    prices_include_vat: _piv,
    rates: _rt,
    dimensions: _dim,
    description: _desc,
    lines: _l,
    manual_invoice_discount: _mid,
    ...extra
  } = d;
  return {
    extra,
    side: d.side,
    kind: d.kind,
    party: d.party,
    document_no: d.document_no,
    external_document_no: d.external_document_no ?? "",
    reason: d.reason ?? "",
    posting_date: d.posting_date,
    document_date: d.document_date,
    due_date: d.due_date,
    currency: d.currency,
    prices_include_vat: d.prices_include_vat,
    rates: d.rates,
    dimensions: d.dimensions,
    description: d.description,
    invoice_discount: d.manual_invoice_discount ?? "",
    lines: d.lines.map(lineForm),
  };
}

export function lineProblem(l: LineForm): string | null {
  if (l.type === "comment") return null;
  if (l.type === "gl_account" && l.account === null) return "Choose the G/L account (No.).";
  if (l.type === "charge_item" && !l.charge?.code) return "Choose the item charge (No.).";
  if (l.type === "fixed_asset" && !l.fa?.asset_id) return "Choose the fixed asset (No.).";
  if (l.type === "item") {
    if (l.item === null) return "Choose the item (No.).";
    if (l.location === null) return "Choose the location.";
    if (l.uom.trim() === "") return "Enter the unit of measure.";
  }
  if (!isDecimal(l.quantity)) return "Quantity is not a number.";
  if (!isDecimal(l.unit_price)) return "Unit Price is not a number.";
  if (!isDecimal(l.discount_pct)) return "Line Discount % is not a number.";
  if (l.discount_pct.trim().startsWith("-") || subtractDecimals("100", l.discount_pct).startsWith("-"))
    return "Line Discount % must be between 0 and 100.";
  return null;
}

export function isBlankLine(l: LineForm): boolean {
  return l.account === null && l.item === null && !l.charge?.code && !l.fa?.asset_id && l.description.trim() === "";
}

function tradeLine(l: LineForm): TradeLine {
  if (l.type === "comment")
    return {
      ...(l.extra ?? {}),
      line_no: l.line_no,
      target: "comment",
      description: l.description,
      quantity: "0",
      unit_price: "0",
      discount_pct: "0",
      allow_invoice_disc: false,
      deferral_code: null,
      deferral_plan: null,
      vat_prod_group: null,
      dimensions: l.dimensions,
    };
  const charge = l.charge ?? newCharge();
  const target: TradeLine["target"] =
    l.type === "gl_account"
      ? { gl_account: l.account! }
      : l.type === "fixed_asset"
        ? { fixed_asset: l.fa! }
      : l.type === "charge_item"
        ? {
            item_charge: {
              charge_code: charge.code,
              gl_account: null,
              allocation_method: charge.method,
              targets: charge.targets,
              run_adjust_cost: charge.run_adjust_cost,
            },
          }
        : {
          item: {
            item: l.item!,
            location: l.location!,
            uom: l.uom.trim(),
            gl_account: null,
            lot_no: l.keep?.lot_no ?? null,
            serial_no: l.keep?.serial_no ?? null,
            expiration_date: l.keep?.expiration_date ?? null,
            return_cost: l.keep?.return_cost ?? null,
            ...(l.keep?.appl_from_item_entry != null ? { appl_from_item_entry: l.keep.appl_from_item_entry } : {}),
            ...(l.keep?.appl_to_item_entry != null ? { appl_to_item_entry: l.keep.appl_to_item_entry } : {}),
          },
        };
  return {
    ...(l.extra ?? {}),
    line_no: l.line_no,
    target,
    description: l.description,
    quantity: l.quantity.trim(),
    unit_price: l.unit_price.trim(),
    discount_pct: l.discount_pct.trim(),
    vat_prod_group: l.vat_prod_group,
    dimensions: l.dimensions,
  };
}

export interface DocIssue {
  text: string;
  line?: number;
  kind: "header" | "line" | "charge";
}

export function chargeUnassigned(f: DocForm, l: LineForm): boolean {
  if (l.type !== "charge_item" || isBlankLine(l) || (l.charge?.targets.length ?? 0) > 0) return false;
  return !f.lines.some((x) => x.type === "item" && !isBlankLine(x));
}

export function formIssues(f: DocForm, partyName: string): DocIssue[] {
  const out: DocIssue[] = [];
  if (f.party === null) out.push({ kind: "header", text: `Choose the ${partyName.toLowerCase()}.` });
  if (!f.posting_date || !f.due_date) out.push({ kind: "header", text: "Enter the Posting Date and the Due Date." });
  if (f.invoice_discount.trim() !== "" && !isDecimal(f.invoice_discount))
    out.push({ kind: "header", text: "Inv. Discount Amount is not a number." });
  for (const l of f.lines) {
    if (isBlankLine(l)) continue;
    const p = lineProblem(l);
    if (p) out.push({ kind: "line", line: l.line_no, text: `Line ${l.line_no}: ${p}` });
    else if (chargeUnassigned(f, l))
      out.push({
        kind: "charge",
        line: l.line_no,
        text: `Line ${l.line_no}: You must assign item charge ${l.charge?.code ?? ""} if you want to invoice it.`,
      });
  }
  return out;
}

export function formProblem(f: DocForm, partyName: string): string | null {
  return formIssues(f, partyName).find((i) => i.kind !== "charge")?.text ?? null;
}

export function postProblem(f: DocForm, partyName: string): string | null {
  const save = formProblem(f, partyName);
  if (save) return save;
  const l = f.lines.find((x) => chargeUnassigned(f, x));
  return l ? `You must assign item charge ${l.charge?.code ?? ""} if you want to invoice it.` : null;
}

export function inputOf(f: DocForm): TradeDocInput {
  return {
    ...f.extra,
    side: f.side,
    kind: f.kind,
    party: f.party!,
    document_no: f.document_no.trim(),
    external_document_no: f.external_document_no.trim() || null,
    reason: f.reason || null,
    posting_date: f.posting_date,
    document_date: f.document_date || null,
    due_date: f.due_date,
    currency: f.currency,
    prices_include_vat: f.prices_include_vat,
    rates: f.rates,
    dimensions: f.dimensions,
    description: f.description,
    lines: f.lines.filter((l) => !isBlankLine(l)).map(tradeLine),
    manual_invoice_discount: f.invoice_discount.trim() || null,
  };
}

export function addDays(iso: string, days: number): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!m) return iso;
  const t = new Date(Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]) + days));
  return t.toISOString().slice(0, 10);
}

export function owedFigure(kind: "customer" | "vendor", value: string): string {
  return kind === "vendor" ? negateDecimal(value) : value;
}

export function partyBalance(
  rows: { party_id: number; balance_lcy: string; overdue_lcy: string }[],
  partyId: number,
): {
  balance: string;
  overdue: string;
} {
  const row = rows.find((r) => r.party_id === partyId);
  return { balance: row?.balance_lcy ?? "0", overdue: row?.overdue_lcy ?? "0" };
}

export function newFixedAssetTarget(postingType: FaLinePostingType): FixedAssetTarget {
  return {
    asset_id: 0,
    book_id: null,
    posting_type: postingType,
    maintenance_code: null,
    depr_until_fa_posting_date: false,
    depr_acquisition_cost: false,
    salvage_value: null,
    duplicate_in_depr_book: null,
    no_of_fa_cards: null,
  };
}

export function changeLineType(
  line: LineForm,
  type: LineForm["type"],
  defaultLocation: number | null,
  defaultFaPostingType: FaLinePostingType = "acquisition_cost",
): LineForm {
  if (line.type === type) return line;
  return {
    ...newLine(line.line_no),
    type,
    location: type === "item" ? defaultLocation : null,
    ...(type === "charge_item" ? { charge: newCharge() } : {}),
    ...(type === "fixed_asset" ? { fa: newFixedAssetTarget(defaultFaPostingType) } : {}),
    description: type === "comment" ? line.description : "",
    quantity: type === "comment" ? "0" : line.quantity === "0" && line.type === "comment" ? "1" : line.quantity,
    unit_price: "0",
    vat_prod_group: type === "comment" ? null : line.vat_prod_group,
    dimensions: line.dimensions,
  };
}

export function itemUomOptions(item: {
  base_uom: string;
  uom_conversions: Record<string, string>;
}): { id: string; code: string; name: string }[] {
  const alternates = Object.entries(item.uom_conversions)
    .filter(([code]) => code !== item.base_uom)
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([code, qty]) => ({ id: code, code, name: qty }));
  return [{ id: item.base_uom, code: item.base_uom, name: "1" }, ...alternates];
}

export function spreadCharge(total: string, bases: string[]): string[] {
  const cents = (v: string) => {
    const { units, scale } = parseDecimal(v.trim() || "0");
    return scale >= 2 ? units / 10n ** BigInt(scale - 2) : units * 10n ** BigInt(2 - scale);
  };
  const fmt = (c: bigint) => {
    const neg = c < 0n;
    const a = neg ? -c : c;
    return `${neg ? "-" : ""}${a / 100n}.${String(a % 100n).padStart(2, "0")}`;
  };
  const totalCents = cents(total);
  const weights = bases.map((b) => {
    const w = cents(b);
    return w < 0n ? -w : w;
  });
  const sum = weights.reduce((a, b) => a + b, 0n);
  if (bases.length === 0) return [];
  if (sum === 0n) return bases.map(() => "0.00");
  const shares = weights.map((w) => {
    const n = totalCents * w * 2n;
    const d = sum * 2n;
    return (n + (n >= 0n ? sum : -sum)) / d;
  });
  let last = -1;
  weights.forEach((w, i) => {
    if (w !== 0n) last = i;
  });
  shares[last] += totalCents - shares.reduce((a, b) => a + b, 0n);
  return shares.map(fmt);
}

export function withSavedLineDiscounts(input: TradeDocInput, saved: { lines: TradeLine[] } | null): TradeDocInput {
  if (!saved || !input.manual_invoice_discount) return input;
  const byLine = new Map(saved.lines.map((l) => [l.line_no, l.invoice_discount_amount ?? null]));
  return {
    ...input,
    lines: input.lines.map((l) => {
      const d = byLine.get(l.line_no);
      return d ? { ...l, invoice_discount_amount: d } : l;
    }),
  };
}
