import { book, request, requestFile, type ApiFile, type Query } from "./client";
import type { LineKind } from "../lib/reportView";
import type { components } from "./schema";

export type TaxRegisterReport = components["schemas"]["TaxRegisterReport"];
export type TaxRegisterRow = components["schemas"]["TaxRegisterRow"];
export type TaxRegisterSubtotal = components["schemas"]["TaxRegisterSubtotal"];
export type TrialBalanceByPeriodReport = components["schemas"]["TrialBalanceByPeriodReport"];
export type TrialBalanceByPeriodRow = components["schemas"]["TrialBalanceByPeriodRow"];
export type GlBalanceByDimensionReport = components["schemas"]["GlBalanceByDimensionReport"];
export type TradeStatisticsReport = components["schemas"]["TradeStatisticsReport"];
export type TradeStatisticsRow = components["schemas"]["TradeStatisticsRow"];
export type BankPeriodSummaryReport = components["schemas"]["BankPeriodSummaryReport"];
export type BankPeriodSummaryRow = components["schemas"]["BankPeriodSummaryRow"];
export type PartyPeriodMovementReport = components["schemas"]["PartyPeriodMovementReport"];
export type PartyPeriodMovementRow = components["schemas"]["PartyPeriodMovementRow"];
export type PartyControlAccountCheck = components["schemas"]["PartyControlAccountCheck"];
export type CogsSplitReport = components["schemas"]["CogsSplitReport"];
export type CogsSplitRow = components["schemas"]["CogsSplitRow"];
export type CogsSplitTotals = components["schemas"]["CogsSplitTotals"];
export type CogsGlReconciliation = components["schemas"]["CogsGlReconciliation"];
export type CogsGlAccountReconciliation = components["schemas"]["CogsGlAccountReconciliation"];
export type CogsSplitGroupBy = components["schemas"]["CogsSplitGroupBy"];
export type ReportInboxEntry = components["schemas"]["ReportInboxEntry"];

export interface CogsSplitQuery {
  from?: string;
  to?: string;
  group_by?: CogsSplitGroupBy;
  item_id?: number;
  customer_id?: number;
  location_id?: number;
  category?: string;
  include_expected?: boolean;
}

export interface TaxRegisterQuery {
  from?: string;
  to?: string;
  tax_kind?: string;
  tax_code?: string;
  rate_pct?: string;
  business_group?: string;
  document_type?: string;
  has_tin?: boolean;
  hide_same_day_voids?: boolean;
  local_lang?: string;
  parallel?: number;
}

export interface AgingEntryLine {
  entry_id: number;
  party_id: number;
  doc_type: string;
  document_no: string;
  posting_date: string;
  due_date: string;
  days_overdue: number;
  bucket_index: number;
  currency: string;
  original_foreign: string;
  original_base: string;
  remaining_foreign: string;
  remaining_base: string;
}

export interface DetailedAgingRow {
  party_id: number;
  party_no: string;
  party_name: string;
  currency: string;
  foreign_buckets: string[];
  foreign_total: string;
  base_buckets: string[];
  base_total: string;
  entries: AgingEntryLine[];
}

export type AgingQuery = {
  kind: "customer" | "vendor";
  as_of?: string;
  basis?: "due_date" | "posting_date";
  party_id?: number;
  currency?: string;
};

export type PartyStatementQuery = {
  kind: "customer" | "vendor";
  party_id: number;
  from?: string;
  to?: string;
  currency?: string;
  include_reversed?: boolean;
};

export type TbByPeriodQuery = { from: string; to: string; granularity?: string; exclude_closing?: boolean };
export type GlDimQuery = { dimension: string; from?: string; to?: string; account_class?: string; exclude_closing?: boolean };
export type TradeStatsQuery = { from: string; to: string; group_by?: string };
export type PeriodQuery = { from: string; to: string };

export interface DetailedAgingReport {
  kind: "customer" | "vendor";
  as_of_date: string;
  basis: "due_date" | "posting_date";
  bucket_labels: string[];
  rows: DetailedAgingRow[];
  total_base_buckets: string[];
  grand_total_base: string;
}

export interface AccountStatementLine {
  kind: string;
  entry_id: number;
  posting_date: string;
  due_date: string | null;
  doc_type: string | null;
  document_no: string;
  description: string;
  currency: string;
  amount_foreign: string;
  amount_base: string;
  remaining_as_of_end_foreign: string;
  remaining_as_of_end_base: string;
  running_balance_foreign: string;
  running_balance_base: string;
}

export interface AccountStatement {
  kind: "customer" | "vendor";
  party_id: number;
  party_no: string;
  party_name: string;
  currency: string | null;
  start_date: string;
  end_date: string;
  opening_balance_foreign: string;
  opening_balance_base: string;
  lines: AccountStatementLine[];
  closing_balance_foreign: string;
  closing_balance_base: string;
}


export type StatementKind = "balance-sheet" | "profit-and-loss" | "cash-flow";
export type StatementRowKind = "section" | "account" | "subtotal" | "total";

export interface StatementColumn {
  key: string;
  caption: string;
  kind: string;
  from?: string;
  to: string;
  postingDateFilter: string;
}

export interface StatementRow {
  id: string;
  kind: StatementRowKind;
  caption: string;
  account_no?: string;
  account_id?: number;
  account_ids?: number[];
  level: number;
  amounts: string[] | null;
  children?: StatementRow[];
}

export interface Statement {
  kind: StatementKind;
  title: string;
  currency: string;
  decimals: number;
  from: string | null;
  to: string;
  columns: StatementColumn[];
  rows: StatementRow[];
  check?: { balanced?: boolean; reconciled?: boolean; difference: string[] };
}

export interface StatementQuery {
  from?: string | null;
  to: string;
  show_zero?: boolean;
  compare?: string;
  dims?: string;
  currency?: ReportCurrency;
}

export type ReportCurrency = "base" | "reporting";

export interface TrialBalanceLine {
  kind: LineKind;
  level: number;
  account_id?: number;
  account_ids?: number[];
  no: string;
  name: string;
  net_change_debit: string;
  net_change_credit: string;
  balance_debit: string;
  balance_credit: string;
}

export interface TrialBalance {
  period: string;
  unit: string;
  decimals: number;
  lines: TrialBalanceLine[];
}

export interface TrialBalanceQuery {
  from?: string | null;
  to?: string | null;
  exclude_closing?: boolean;
  show_zero?: boolean;
  account_filter?: string;
  dims?: string;
  currency?: ReportCurrency;
}

export interface ReportViewQuery {
  columns?: string;
  sort?: string;
}

export interface PartyMovementQuery {
  kind: "customer" | "vendor";
  from: string;
  to: string;
  show_zero?: boolean;
  group_by_control_account?: boolean;
}


export type BalanceSide = "debit" | "credit" | "even";

export interface DetailTrialBalanceEntry {
  date: string;
  source: string;
  document_id: string;
  description: string;
  debit: string;
  credit: string;
  balance: string;
  side: BalanceSide;
}

export interface DetailTrialBalanceAccount {
  account_id: number;
  no: string;
  name: string;
  opening: string;
  opening_side: BalanceSide;
  entries: DetailTrialBalanceEntry[];
  debit: string;
  credit: string;
  closing: string;
  closing_side: BalanceSide;
}

export interface DetailTrialBalance {
  title: string;
  period: string;
  unit: string;
  decimals: number;
  accounts: DetailTrialBalanceAccount[];
  total_debit: string;
  total_credit: string;
}

export interface DetailTrialBalanceQuery {
  from: string;
  to: string;
  include_closing?: boolean;
  include_reversed?: boolean;
  exclude_balance_only?: boolean;
  dims?: string;
  account_filter?: string;
  currency?: ReportCurrency;
}


const r = (code: string) => `${book(code)}/reports`;
const q = (v: object) => {
  const out: Query = {};
  for (const [k, x] of Object.entries(v)) out[k] = typeof x === "boolean" ? String(x) : (x as Query[string]);
  return out;
};

export type FileFormat = "pdf" | "xlsx";

export const reportsApi = {
  statement: (code: string, kind: StatementKind, query: StatementQuery) =>
    request<Statement>(`${r(code)}/statements/${kind}`, { query: q(query) }),
  statementFile: (
    code: string,
    kind: StatementKind,
    query: StatementQuery & Partial<ReportViewQuery>,
    format: FileFormat,
  ): Promise<ApiFile> => requestFile(`${r(code)}/statements/${kind}/${format}`, q(query)),
  statementData: (code: string, kind: StatementKind, query: StatementQuery) =>
    requestFile(`${r(code)}/statements/${kind}/data`, q(query)),
  trialBalance: (code: string, query: TrialBalanceQuery) =>
    request<TrialBalance>(`${r(code)}/trial-balance`, { query: q(query) }),
  trialBalanceFile: (code: string, query: TrialBalanceQuery & ReportViewQuery, format: FileFormat) =>
    requestFile(`${r(code)}/trial-balance/${format}`, q(query)),
  trialBalanceData: (code: string, query: TrialBalanceQuery) => requestFile(`${r(code)}/trial-balance/data`, q(query)),
  detailTrialBalance: (code: string, query: DetailTrialBalanceQuery) =>
    request<DetailTrialBalance>(`${r(code)}/detail-trial-balance`, { query: q(query) }),
  detailTrialBalanceFile: (code: string, query: DetailTrialBalanceQuery & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/detail-trial-balance/${format}`, q(query)),
  detailTrialBalanceData: (code: string, query: DetailTrialBalanceQuery) =>
    requestFile(`${r(code)}/detail-trial-balance/data`, q(query)),

  salesTaxRegister: (code: string, query: TaxRegisterQuery) =>
    request<TaxRegisterReport>(`${r(code)}/tax/sales-book`, { query: q(query) }),
  salesTaxRegisterFile: (code: string, query: TaxRegisterQuery, format: FileFormat) =>
    requestFile(`${r(code)}/tax/sales-book/${format}`, q(query)),
  purchaseTaxRegister: (code: string, query: TaxRegisterQuery) =>
    request<TaxRegisterReport>(`${r(code)}/tax/purchase-book`, { query: q(query) }),
  purchaseTaxRegisterFile: (code: string, query: TaxRegisterQuery, format: FileFormat) =>
    requestFile(`${r(code)}/tax/purchase-book/${format}`, q(query)),
  salesTaxRegisterData: (code: string, query: TaxRegisterQuery) => requestFile(`${r(code)}/tax/sales-book/data`, q(query)),
  purchaseTaxRegisterData: (code: string, query: TaxRegisterQuery) =>
    requestFile(`${r(code)}/tax/purchase-book/data`, q(query)),

  aging: (code: string, query: AgingQuery) => request<DetailedAgingReport>(`${book(code)}/${query.kind === "vendor" ? "vendors" : "customers"}/aging`, { query: q(query) }),
  agingFile: (code: string, query: AgingQuery & { details?: boolean } & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/ar-ap/aging/${format}`, q(query)),
  agingData: (code: string, query: AgingQuery) => requestFile(`${r(code)}/ar-ap/aging/data`, q(query)),

  statementArAp: (code: string, query: PartyStatementQuery) =>
    request<AccountStatement>(`${book(code)}/${query.kind === "vendor" ? "vendors" : "customers"}/statement`, { query: q(query) }),
  statementArApFile: (code: string, query: PartyStatementQuery & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/ar-ap/statement/${format}`, q(query)),
  statementArApData: (code: string, query: PartyStatementQuery) =>
    requestFile(`${r(code)}/ar-ap/statement/data`, q(query)),

  partyPeriodMovement: (code: string, query: PartyMovementQuery) =>
    request<PartyPeriodMovementReport>(`${r(code)}/ar-ap/period-movement`, { query: q(query) }),
  partyPeriodMovementFile: (code: string, query: PartyMovementQuery & ReportViewQuery, format: FileFormat) =>
    requestFile(`${r(code)}/ar-ap/period-movement/${format}`, q(query)),
  partyPeriodMovementData: (code: string, query: PartyMovementQuery) =>
    requestFile(`${r(code)}/ar-ap/period-movement/data`, q(query)),

  trialBalanceByPeriod: (code: string, query: TbByPeriodQuery) =>
    request<TrialBalanceByPeriodReport>(`${r(code)}/trial-balance-by-period`, { query: q(query) }),
  trialBalanceByPeriodFile: (code: string, query: TbByPeriodQuery & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/trial-balance-by-period/${format}`, q(query)),
  trialBalanceByPeriodData: (code: string, query: TbByPeriodQuery) =>
    requestFile(`${r(code)}/trial-balance-by-period/data`, q(query)),

  balanceByDimension: (code: string, query: GlDimQuery) =>
    request<GlBalanceByDimensionReport>(`${r(code)}/gl/balance-by-dimension`, { query: q(query) }),
  balanceByDimensionFile: (code: string, query: GlDimQuery & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/gl/balance-by-dimension/${format}`, q(query)),
  balanceByDimensionData: (code: string, query: GlDimQuery) =>
    requestFile(`${r(code)}/gl/balance-by-dimension/data`, q(query)),

  tradeStatistics: (code: string, side: "sales" | "purchases", query: TradeStatsQuery) =>
    request<TradeStatisticsReport>(`${r(code)}/${side}/statistics`, { query: q(query) }),
  tradeStatisticsFile: (
    code: string,
    side: "sales" | "purchases",
    query: TradeStatsQuery & Partial<ReportViewQuery>,
    format: FileFormat,
  ) => requestFile(`${r(code)}/${side}/statistics/${format}`, q(query)),
  tradeStatisticsData: (code: string, side: "sales" | "purchases", query: TradeStatsQuery) =>
    requestFile(`${r(code)}/${side}/statistics/data`, q(query)),

  cogsSplit: (code: string, query: CogsSplitQuery) =>
    request<CogsSplitReport>(`${r(code)}/sales/cogs-split`, { query: q(query) }),
  cogsSplitFile: (code: string, query: CogsSplitQuery & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/sales/cogs-split/${format}`, q(query)),
  cogsSplitData: (code: string, query: CogsSplitQuery) => requestFile(`${r(code)}/sales/cogs-split/data`, q(query)),

  bankPeriodSummary: (code: string, query: { from: string; to: string }) =>
    request<BankPeriodSummaryReport>(`${r(code)}/bank/period-summary`, { query: q(query) }),
  bankPeriodSummaryFile: (code: string, query: PeriodQuery & Partial<ReportViewQuery>, format: FileFormat) =>
    requestFile(`${r(code)}/bank/period-summary/${format}`, q(query)),
  bankPeriodSummaryData: (code: string, query: PeriodQuery) => requestFile(`${r(code)}/bank/period-summary/data`, q(query)),

  chartOfAccountsFile: (code: string, format: FileFormat) =>
    requestFile(`${r(code)}/chart-of-accounts/${format}`),
  assetsBookValueFile: (code: string, query: object, format: FileFormat) =>
    requestFile(`${r(code)}/assets/book-value/${format}`, q(query)),
  assetsBookValueData: (code: string, query: object) => requestFile(`${r(code)}/assets/book-value/data`, q(query)),
  inventoryReportFile: (code: string, kind: string, query: Record<string, unknown>, format: FileFormat) =>
    requestFile(`${r(code)}/inventory/${encodeURIComponent(kind)}/${format}`, q(query)),

  inbox: (code: string) => request<ReportInboxEntry[]>(`${r(code)}/inbox`),
  runInbox: (code: string, body: { template_id: string; format: string; title?: string; params_json?: unknown }) =>
    request<ReportInboxEntry>(`${r(code)}/inbox/run`, { method: "POST", body }),
  downloadInbox: (code: string, id: number) => requestFile(`${r(code)}/inbox/${id}/download`),
  deleteInbox: (code: string, id: number) => request<void>(`${r(code)}/inbox/${id}`, { method: "DELETE" }),
};
