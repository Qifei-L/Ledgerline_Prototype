import type { AccountClass, GlAccount } from "../api/gl";

export interface AccountOption {
  id: number;
  code: string;
  name: string;
}

export interface AccountFilterRule {
  classes?: readonly AccountClass[];
  directOnly?: boolean;
  currency?: string | null;
  includeId?: number | null;
  exclude?: ReadonlySet<number>;
}

export function filterAccounts(accounts: readonly GlAccount[], rule: AccountFilterRule = {}): GlAccount[] {
  const targetCurrency = rule.currency?.trim().toUpperCase() || null;
  return accounts.filter((a) => {
    if (rule.includeId != null && a.id === rule.includeId) return true;
    if (a.kind !== "posting" || a.blocked) return false;
    if (rule.exclude?.has(a.id)) return false;
    if (rule.directOnly && !a.direct_posting) return false;
    if (rule.classes && rule.classes.length > 0 && !rule.classes.includes(a.class)) return false;
    if (targetCurrency && a.only_currency && a.only_currency.toUpperCase() !== targetCurrency) return false;
    return true;
  });
}

export function accountOptions(accounts: readonly GlAccount[], rule: AccountFilterRule = {}): AccountOption[] {
  return filterAccounts(accounts, rule).map((a) => ({ id: a.id, code: a.code, name: a.name }));
}

export const ACCT_CLASSES = {
  asset: ["asset"] as const,
  liability: ["liability"] as const,
  equity: ["equity"] as const,
  revenue: ["revenue"] as const,
  expense: ["expense"] as const,
  pnl: ["revenue", "expense"] as const,
  assetOrLiability: ["asset", "liability"] as const,
  equityOrRevenue: ["equity", "revenue"] as const,
  salesLine: ["revenue", "liability"] as const,
  purchaseLine: ["expense", "asset"] as const,
};

export const GENERAL_POSTING_SLOT_CLASSES: Record<string, readonly AccountClass[]> = {
  sales: ACCT_CLASSES.revenue,
  sales_line_discount: ACCT_CLASSES.revenue,
  sales_invoice_discount: ACCT_CLASSES.revenue,
  sales_prepayments: ACCT_CLASSES.liability,
  purchases: ACCT_CLASSES.expense,
  purchase_line_discount: ACCT_CLASSES.expense,
  purchase_invoice_discount: ACCT_CLASSES.expense,
  purchase_prepayments: ACCT_CLASSES.asset,
  cost_of_sales: ACCT_CLASSES.expense,
  cost_of_sales_interim: ACCT_CLASSES.expense,
  inventory_adjustment: ACCT_CLASSES.expense,
  direct_cost_applied: ACCT_CLASSES.expense,
  inventory_accrual_interim: ACCT_CLASSES.liability,
  purchase_variance: ACCT_CLASSES.expense,
};

export const ACCOUNT_LOOKUP_HEADERS = ["No.", "Name", "Income/Balance", "Account Category"];

export function withAccountColumns(
  options: readonly { id: number | string; code: string; name: string }[],
  accounts: readonly GlAccount[],
): { id: number | string; code: string; name: string; extra: string[] }[] {
  const byId = new Map(accounts.map((a) => [a.id, a]));
  return options.map((o) => {
    const a = byId.get(Number(o.id));
    return {
      ...o,
      extra: a
        ? [a.class === "revenue" || a.class === "expense" ? "Income Statement" : "Balance Sheet", a.category_name ?? ""]
        : [],
    };
  });
}