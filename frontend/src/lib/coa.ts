
import type { AccountClass, GlAccount, GlCategory } from "../api/gl";
import { sumDecimals } from "./decimal";
import { label } from "./format";

export const ROOT_ORDER = ["assets", "liabilities", "equity", "income", "cost_of_goods_sold", "expense"];

const ROOT_CLASS: Record<string, AccountClass> = {
  assets: "asset",
  liabilities: "liability",
  equity: "equity",
  income: "revenue",
  cost_of_goods_sold: "expense",
  expense: "expense",
};

const CLASS_ROOT: Record<AccountClass, string> = {
  asset: "assets",
  liability: "liabilities",
  equity: "equity",
  revenue: "income",
  expense: "expense",
};

export const rootOf = (cls: AccountClass): string => CLASS_ROOT[cls];

const ROOT_NAME: Record<string, string> = {
  assets: "Assets",
  liabilities: "Liabilities",
  equity: "Equity",
  income: "Income",
  cost_of_goods_sold: "Cost of Goods Sold",
  expense: "Expense",
};

export const categoryName = (root: string): string => ROOT_NAME[root] ?? label(root);

export const classOfRoot = (root: string): AccountClass | null => ROOT_CLASS[root] ?? null;

export function accountRoot(categories: GlCategory[], cls: AccountClass, categoryId: number | null): string {
  const byId = new Map(categories.map((c) => [c.id, c]));
  let c = categoryId === null ? undefined : byId.get(categoryId);
  const seen = new Set<number>();
  while (c && c.under !== null && !seen.has(c.id)) {
    seen.add(c.id);
    c = byId.get(c.under);
  }
  return c?.root ?? rootOf(cls);
}

export function firstCategoryOf(categories: GlCategory[], root: string): GlCategory | null {
  return [...categories].filter((c) => c.under === null && c.root === root).sort((a, b) => a.sequence - b.sequence)[0] ?? null;
}

export type ChartRow =
  | { kind: "root"; key: string; level: number; name: string; accountClass: AccountClass | null; root: string; total: string }
  | {
      kind: "category";
      key: string;
      level: number;
      name: string;
      accountClass: AccountClass | null;
      root: string;
      id: number;
      total: string;
    }
  | { kind: "account"; key: string; level: number; root: string; account: GlAccount };

export function chartRows(accounts: GlAccount[], categories: GlCategory[], query = ""): ChartRow[] {
  const q = query.trim().toLowerCase();
  const filtering = q !== "";
  const matches = (a: GlAccount) => !filtering || a.code.toLowerCase().includes(q) || a.name.toLowerCase().includes(q);

  const known = new Set(categories.map((c) => c.id));
  const accountsOf = new Map<number, GlAccount[]>();
  const loose = new Map<string, GlAccount[]>();
  for (const a of accounts) {
    if (!matches(a)) continue;
    if (a.category_id !== null && known.has(a.category_id)) {
      const list = accountsOf.get(a.category_id) ?? [];
      list.push(a);
      accountsOf.set(a.category_id, list);
    } else {
      // BACKEND-GAP(missing): the backend's order (core/accounting/src/gl/category.rs
      // CategoryTree::outline, used by the trial balance and the statements) puts accounts with no
      // subcategory last, under no root. Here they sit under their class's root (e.g. 1221 under
      // Assets); outline should place them the same way.
      const list = loose.get(rootOf(a.class)) ?? [];
      list.push(a);
      loose.set(rootOf(a.class), list);
    }
  }
  const subsOf = new Map<number | null, GlCategory[]>();
  for (const c of categories) {
    const list = subsOf.get(c.under) ?? [];
    list.push(c);
    subsOf.set(c.under, list);
  }
  const byCode = (x: GlAccount, y: GlAccount) => x.code.localeCompare(y.code);
  const bySequence = (x: GlCategory, y: GlCategory) => x.sequence - y.sequence;

  const totalOf = (body: ChartRow[]) =>
    sumDecimals(body.flatMap((r) => (r.kind === "account" ? [r.account.balance] : [])));
  const category = (c: GlCategory, level: number, cls: AccountClass | null, root: string): ChartRow[] => {
    const body: ChartRow[] = [
      ...[...(subsOf.get(c.id) ?? [])].sort(bySequence).flatMap((s) => category(s, level + 1, cls, root)),
      ...(accountsOf.get(c.id) ?? [])
        .sort(byCode)
        .map((a): ChartRow => ({ kind: "account", key: `a${a.id}`, level: level + 1, root, account: a })),
    ];
    if (filtering && body.length === 0) return [];
    return [
      { kind: "category", key: `c${c.id}`, level, name: c.description, accountClass: cls, root, id: c.id, total: totalOf(body) },
      ...body,
    ];
  };

  const tops = subsOf.get(null) ?? [];
  const rows: ChartRow[] = [];
  const roots = [...ROOT_ORDER, ...new Set(tops.map((c) => c.root ?? "").filter((r) => !ROOT_ORDER.includes(r)))];
  for (const root of roots) {
    const cls = ROOT_CLASS[root] ?? null;
    const body = [
      ...tops
        .filter((c) => (c.root ?? "") === root)
        .sort(bySequence)
        .flatMap((c) => category(c, 1, cls, root)),
      ...(loose.get(root) ?? [])
        .sort(byCode)
        .map((a): ChartRow => ({ kind: "account", key: `a${a.id}`, level: 1, root, account: a })),
    ];
    if (body.length === 0 && (filtering || !ROOT_CLASS[root])) continue;
    rows.push({ kind: "root", key: `r${root}`, level: 0, name: categoryName(root), accountClass: cls, root, total: totalOf(body) }, ...body);
  }
  return rows;
}
