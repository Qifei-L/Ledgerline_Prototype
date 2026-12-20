import { book, request } from "./client";
import type { DocumentHeader, GlTransactionId } from "./gl";

const gl = (code: string) => `${book(code)}/gl`;
const enc = encodeURIComponent;
const once = () => crypto.randomUUID();


export type AllocationDestination =
  | { gl_account: number }
  | { bank_account: string }
  | "inherit_from_parent";

export type AllocationDestinationReq =
  | { gl_account: string }
  | { bank_account: number }
  | "inherit_from_parent";

export type AllocationBreakdown =
  | { gl_account: number }
  | { bank_account: string }
  | { statistical: string };

export type AllocationBreakdownReq =
  | { gl_account: string }
  | { bank_account: number }
  | { statistical: string };

export type CalculationPeriod =
  | "balance_at_date"
  | "fiscal_year"
  | "week"
  | "last_week"
  | "month"
  | "last_month"
  | "quarter"
  | "last_quarter"
  | "year"
  | "last_year"
  | "month_of_last_year"
  | "period"
  | "last_period"
  | "period_of_last_year"
  | "last_fiscal_year";

export interface FixedShare {
  destination: AllocationDestination;
  dimensions: [string, string][];
  share: string;
}

export interface VariableShare {
  destination: AllocationDestination;
  dimensions: [string, string][];
  breakdown: AllocationBreakdown;
  period: CalculationPeriod;
  filters: [string, string][];
}

export interface AllocationAccount {
  no: string;
  name: string;
  distribution: { fixed: FixedShare[] } | { variable: VariableShare[] };
}

export interface AllocationAccountReq {
  no: string;
  name: string;
  distribution:
    | { fixed: { destination: AllocationDestinationReq; dimensions: [string, string][]; share: string }[] }
    | {
        variable: {
          destination: AllocationDestinationReq;
          dimensions: [string, string][];
          breakdown: AllocationBreakdownReq;
          period: CalculationPeriod;
          filters: [string, string][];
        }[];
      };
}

export interface StatisticalAccount {
  no: string;
  name: string;
  blocked: boolean;
}

export interface StatisticalAccountReq {
  no: string;
  name: string;
  blocked: boolean;
}

export interface StatisticalEntry {
  entry_no: number;
  date: string;
  account: string;
  amount: string;
  dimensions: [string, string][];
  document_no: string;
  description: string;
}

export interface StatisticalLineReq {
  date: string;
  account: string;
  amount: string;
  dimensions: [string, string][];
  document_no: string;
  description: string;
}

export interface StatJournalBatch {
  name: string;
  description: string;
  line_count: number;
}

export interface StatJournalLine {
  line_no: number;
  posting_date: string | null;
  document_no: string;
  account: string;
  description: string;
  amount: string | null;
  dimensions: [string, string][];
  version: number;
}

export interface StatJournalLineReq {
  posting_date: string | null;
  document_no: string;
  account: string;
  description: string;
  amount: string | null;
  dimensions: [string, string][];
  expected_version: number | null;
}

export interface GlBudget {
  no: string;
  description: string;
  blocked: boolean;
  dimensions: string[];
}

export interface BudgetEntry {
  entry_no: number;
  budget: string;
  account: number;
  date: string;
  amount: string;
  description: string;
  dimensions: [string, string][];
}

export interface BudgetLineReq {
  account_code: string;
  date: string;
  amount: string;
  description: string;
  dimensions: [string, string][];
}

export type BudgetImportOption = "replace" | "add";

export interface BudgetComparison {
  actual: string;
  budget: string;
  difference: string;
  percent: string;
}

export interface BudgetSheetRow {
  account: number;
  dimensions: [string, string][];
  amounts: string[];
}

export interface BudgetSheet {
  budget: string;
  dimensions: string[];
  periods: [string, string][];
  rows: BudgetSheetRow[];
}

export const FAR_DATE = "9999-12-31";

export interface AllocatedLine {
  destination: AllocationDestination;
  dimensions: [string, string][];
  percent: string;
  amount: string;
  breakdown_balance: string | null;
}


export type DeferralCalcMethod = "straight_line" | "equal_per_period" | "days_per_period" | "user_defined";

export type DeferralStartDate =
  | "posting_date"
  | "beginning_of_period"
  | "end_of_period"
  | "beginning_of_next_period"
  | "beginning_of_next_calendar_year";

export interface DeferralTemplate {
  code: string;
  description: string;
  deferral_account: number;
  deferral_pct: string;
  calc_method: DeferralCalcMethod;
  start_date: DeferralStartDate;
  no_of_periods: number;
  period_description: string;
}

export interface DeferralTemplateReq {
  code: string;
  description: string;
  deferral_account_code: string;
  deferral_pct: string;
  calc_method: DeferralCalcMethod;
  start_date: DeferralStartDate;
  no_of_periods: number;
  period_description: string;
}

export interface DeferralPeriodLine {
  date: string;
  description: string;
  amount: string;
  base: string;
  state: { state: "pending" | "recognised" | "cancelled"; transaction?: GlTransactionId };
}

export interface DeferralScheduleView {
  id: number;
  template: string;
  calc_method: DeferralCalcMethod;
  start_date: string;
  no_of_periods: number;
  source: GlTransactionId;
  header: DocumentHeader;
  description: string;
  target: number;
  deferral_account: number;
  side: "debit" | "credit";
  currency: string;
  amount_to_defer: string;
  base_to_defer: string;
  lines: DeferralPeriodLine[];
}


export type RecurringMethod =
  | "fixed"
  | "variable"
  | "reversing_fixed"
  | "reversing_variable"
  | "balance"
  | "reversing_balance"
  | "balance_by_dimension"
  | "reversing_balance_by_dimension";

export type RecurringAmount = string | { amount: string; currency?: string };

export function recurringLineAmount(v: RecurringAmount | null | undefined): string {
  if (v == null) return "0";
  return typeof v === "string" ? v : (v.amount ?? "0");
}

export type AllocationBasisKind = "quantity" | "percent" | "amount";

export interface RecurringAllocation {
  account: number;
  dimensions: [string, string][];
  basis: { by: AllocationBasisKind; value: string };
}

export interface RecurringLine {
  account: number;
  side: "debit" | "credit";
  amount: RecurringAmount;
  currency?: string | null;
  memo: string;
  dimensions: [string, string][];
  allocations?: RecurringAllocation[];
  dimension_filters?: [string, string][];
}

export interface RecurringVoucherView {
  id: number;
  document_no: string;
  description: string;
  method: RecurringMethod;
  frequency: string;
  posting_date: string;
  expiration_date: string | null;
  reverse_date_formula: string | null;
  lines: RecurringLine[];
}

export interface RecurringVoucherReq {
  document_no: string;
  description: string;
  method: RecurringMethod;
  frequency: string;
  posting_date: string;
  expiration_date: string | null;
  reverse_date_formula: string | null;
  lines: {
    account_code: string;
    side: "debit" | "credit";
    amount: string;
    currency: string | null;
    memo: string;
    dimensions: [string, string][];
    dimension_filters?: [string, string][] | null;
    allocations?: { account_code: string; dimensions: [string, string][]; basis: { by: AllocationBasisKind; value: string } }[] | null;
  }[];
}

export interface PostedRecurringResult {
  transaction_id: GlTransactionId;
  reversal_id: GlTransactionId | null;
  document_no: string;
  next: RecurringVoucherView;
}

export const glAdvancedApi = {
  allocationAccounts: (code: string) => request<AllocationAccount[]>(`${gl(code)}/allocation-accounts`),
  upsertAllocationAccount: (code: string, body: AllocationAccountReq) =>
    request<AllocationAccount>(`${gl(code)}/allocation-accounts`, { method: "POST", body }),
  deleteAllocationAccount: (code: string, no: string) =>
    request<void>(`${gl(code)}/allocation-accounts/${enc(no)}`, { method: "DELETE" }),
  previewAllocation: (
    code: string,
    no: string,
    body: { amount: string; currency?: string | null; posting_date: string; parent_account_code?: string | null },
  ) => request<AllocatedLine[]>(`${gl(code)}/allocation-accounts/${enc(no)}/preview`, { method: "POST", body }),
  statisticalAccounts: (code: string) => request<StatisticalAccount[]>(`${gl(code)}/statistical-accounts`),
  upsertStatisticalAccount: (code: string, body: StatisticalAccountReq) =>
    request<StatisticalAccount>(`${gl(code)}/statistical-accounts`, { method: "POST", body }),
  statisticalBalance: (code: string, no: string, to: string, from?: string | null) =>
    request<{ balance: string }>(`${gl(code)}/statistical-accounts/${enc(no)}/balance`, { query: { from, to } }),
  statisticalEntries: (code: string, no: string, to: string, from?: string | null) =>
    request<StatisticalEntry[]>(`${gl(code)}/statistical-accounts/${enc(no)}/entries`, { query: { from, to } }),
  statJournalBatches: (code: string) => request<StatJournalBatch[]>(`${gl(code)}/statistical-journal/batches`),
  createStatJournalBatch: (code: string, name: string, description: string) =>
    request<StatJournalBatch>(`${gl(code)}/statistical-journal/batches`, { method: "POST", body: { name, description } }),
  deleteStatJournalBatch: (code: string, name: string) =>
    request<void>(`${gl(code)}/statistical-journal/batches/${enc(name)}`, { method: "DELETE" }),
  statJournalLines: (code: string, batch: string) =>
    request<StatJournalLine[]>(`${gl(code)}/statistical-journal/batches/${enc(batch)}/lines`),
  saveStatJournalLine: (code: string, batch: string, lineNo: number, body: StatJournalLineReq) =>
    request<StatJournalLine>(`${gl(code)}/statistical-journal/batches/${enc(batch)}/lines/${lineNo}`, { method: "PUT", body }),
  deleteStatJournalLine: (code: string, batch: string, lineNo: number) =>
    request<void>(`${gl(code)}/statistical-journal/batches/${enc(batch)}/lines/${lineNo}`, { method: "DELETE" }),
  registerStatJournalBatch: (code: string, batch: string) =>
    request<{ entry_nos: number[] }>(`${gl(code)}/statistical-journal/batches/${enc(batch)}/register`, { method: "POST" }),
  postStatistical: (code: string, lines: StatisticalLineReq[]) =>
    request<{ entry_nos: number[] }>(`${gl(code)}/statistical-journal`, {
      method: "POST",
      body: { lines },
      idempotencyKey: once(),
    }),

  budgets: (code: string) => request<GlBudget[]>(`${gl(code)}/budgets`),
  upsertBudget: (code: string, body: GlBudget) => request<GlBudget>(`${gl(code)}/budgets`, { method: "POST", body }),
  deleteBudget: (code: string, no: string) => request<void>(`${gl(code)}/budgets/${enc(no)}`, { method: "DELETE" }),
  budgetEntries: (code: string, no: string, from?: string | null, to?: string | null) =>
    request<BudgetEntry[]>(`${gl(code)}/budgets/${enc(no)}/entries`, { query: { from, to } }),
  addBudgetEntries: (code: string, no: string, lines: BudgetLineReq[]) =>
    request<{ entry_nos: number[] }>(`${gl(code)}/budgets/${enc(no)}/entries`, {
      method: "POST",
      body: { lines },
      idempotencyKey: once(),
    }),
  importBudget: (code: string, no: string, body: { option: BudgetImportOption; dimensions: string[]; lines: BudgetLineReq[] }) =>
    request<{ entries_made: number }>(`${gl(code)}/budgets/${enc(no)}/import`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  compareBudget: (
    code: string,
    no: string,
    body: { account_code: string | null; from: string; to: string; dimension_filters: [string, string][] },
  ) => request<BudgetComparison>(`${gl(code)}/budgets/${enc(no)}/compare`, { method: "POST", body }),
  exportBudget: (
    code: string,
    no: string,
    body: { start: string; periods: number; period_length: string; dimensions: string[]; dimension_filters: [string, string][] },
  ) => request<BudgetSheet>(`${gl(code)}/budgets/${enc(no)}/export`, { method: "POST", body }),

  deferralTemplates: (code: string) => request<DeferralTemplate[]>(`${gl(code)}/deferral-templates`),
  upsertDeferralTemplate: (code: string, body: DeferralTemplateReq) =>
    request<DeferralTemplate>(`${gl(code)}/deferral-templates`, { method: "POST", body }),
  deleteDeferralTemplate: (code: string, tplCode: string) =>
    request<void>(`${gl(code)}/deferral-templates/${enc(tplCode)}`, { method: "DELETE" }),
  deferralSchedules: (code: string, from: string, to: string) =>
    request<DeferralScheduleView[]>(`${gl(code)}/deferral-schedules`, { query: { from, to } }),
  deferralSchedule: (code: string, id: number) =>
    request<DeferralScheduleView>(`${gl(code)}/deferral-schedules/${id}`),
  recogniseDeferrals: (code: string, as_of: string) =>
    request<{ transactions: GlTransactionId[] }>(`${gl(code)}/deferral-schedules/recognise`, {
      method: "POST",
      body: { as_of },
      idempotencyKey: once(),
    }),
  accelerateDeferral: (code: string, id: number, date: string) =>
    request<{ transactions: GlTransactionId[] }>(`${gl(code)}/deferral-schedules/${id}/accelerate`, {
      method: "POST",
      body: { date },
      idempotencyKey: once(),
    }),
  cancelDeferral: (code: string, id: number) =>
    request<{ remaining: string }>(`${gl(code)}/deferral-schedules/${id}/cancel`, { method: "POST" }),

  recurringVouchers: (code: string) => request<RecurringVoucherView[]>(`${gl(code)}/recurring-vouchers`),
  createRecurringVoucher: (code: string, body: RecurringVoucherReq) =>
    request<RecurringVoucherView>(`${gl(code)}/recurring-vouchers`, { method: "POST", body }),
  updateRecurringVoucher: (code: string, id: number, body: RecurringVoucherReq) =>
    request<RecurringVoucherView>(`${gl(code)}/recurring-vouchers/${id}`, { method: "PUT", body }),
  deleteRecurringVoucher: (code: string, id: number) =>
    request<void>(`${gl(code)}/recurring-vouchers/${id}`, { method: "DELETE" }),
  postRecurringVoucher: (code: string, id: number) =>
    request<PostedRecurringResult>(`${gl(code)}/recurring-vouchers/${id}/post`, {
      method: "POST",
      idempotencyKey: once(),
    }),
};
