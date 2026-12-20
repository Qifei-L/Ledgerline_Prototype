
import type {
  AccountClass,
  CreateAccountReq,
  GlAccount,
  GlCategory,
  UpdateAccountReq,
  Valuation,
} from "../api/gl";
import { chartRows } from "./coa";
import { label } from "./format";

export function toUpdateReq(a: GlAccount): UpdateAccountReq {
  return {
    code: a.code,
    name: a.name,
    blocked: a.blocked,
    direct_posting: a.direct_posting,
    only_currency: a.only_currency,
    valuation: a.valuation,
    category_id: a.category_id,
    expected_version: a.version,
  };
}

export function valuationText(v: Valuation, accounts: Map<number, GlAccount>): string {
  if (typeof v === "string") return label(v);
  const adj = accounts.get(v.open_items.adjustment);
  return adj ? `Open Items (adjustment ${adj.code})` : "Open Items";
}

export function categoriesFor(categories: GlCategory[], root: string): GlCategory[] {
  return chartRows([], categories)
    .filter((r) => r.kind === "category" && r.root === root)
    .map((r) => categories.find((c) => `c${c.id}` === r.key))
    .filter((c): c is GlCategory => c !== undefined);
}

export const CLASSES: AccountClass[] = ["asset", "liability", "equity", "revenue", "expense"];

export interface NewAccount {
  code: string;
  name: string;
  class: AccountClass | null;
  category_id: number | null;
  direct_posting: boolean;
  only_currency: string | null;
}

export const EMPTY_ACCOUNT: NewAccount = {
  code: "",
  name: "",
  class: null,
  category_id: null,
  direct_posting: true,
  only_currency: null,
};

export function toCreateReq(d: NewAccount): CreateAccountReq | null {
  const code = d.code.trim();
  const name = d.name.trim();
  if (code === "" || name === "" || d.class === null) return null;
  return {
    code,
    name,
    class: d.class,
    kind: null,
    direct_posting: d.direct_posting,
    only_currency: d.only_currency,
    valuation: null,
    category_id: d.category_id,
  };
}
