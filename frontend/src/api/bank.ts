import { book, request, requestPage, type Query } from "./client";
import type { Money } from "./arAp";
import type { components } from "./schema";

export type BankAccountDraftRow = components["schemas"]["BankAccountDraftRow"];

export interface BankAccount {
  id: number;
  code: string;
  name: string;
  external_account_no: string;
  currency: string;
  posting_group: string;
  last_statement_balance: string;
  last_statement_date: string | null;
  last_statement_no?: string | null;
  blocked: boolean;
  book_balance: Money;
  version: number;
}

export interface BankEntryRow extends BankEntry {
  running_balance: string;
}

export interface BankEntry {
  entry_no: number;
  bank_account: number;
  gl_account: number;
  posting_date: string;
  document_no: string;
  side: "debit" | "credit";
  amount: Money;
  base_amount: Money;
  gl_tx: { kernel: number } | { parallel_only: number };
  reconciled_by: number | null;
  reversed_by: number | null;
  reverses: number | null;
  memo: string;
}

export interface BankEntriesQuery {
  bank_account_id?: number;
  from?: string;
  to?: string;
  unreconciled_only?: boolean;
  hide_withdrawn?: string;
}

export interface CreateBankAccountReq {
  code?: string;
  name: string;
  external_account_no: string;
  currency: string;
  posting_group: string;
}

export interface UpdateBankAccountReq {
  code?: string;
  name: string;
  external_account_no: string;
  blocked: boolean;
  posting_group?: string;
  expected_version?: number;
}

export interface BankPostingGroup {
  code: string;
  description: string;
  gl_account: number;
  version: number;
}

export interface BankPostingGroupReq {
  code: string;
  description: string;
  gl_account: number;
}

export type BaseIn = "translate" | { exact: string };

export interface TransferReq {
  from_bank: number;
  to_bank: number;
  document_no: string;
  external_document_no: string | null;
  reason: string | null;
  posting_date: string;
  document_date: string | null;
  from_amount: { amount: string; currency: string };
  from_base: BaseIn;
  to_amount: { amount: string; currency: string };
  to_base: BaseIn;
  dimensions: [string, string][];
  description: string;
  memo: string;
}

export type StatementFormat = "csv" | "mt940" | "camt053" | "ofx";
export type CsvSeparator = "comma" | "semicolon" | "tab" | "pipe";
export type CsvDateFormat =
  | "iso_ymd"
  | "dmy_slash"
  | "mdy_slash"
  | "ymd_slash"
  | "dmy_dash"
  | "mdy_dash"
  | "dmy_dot"
  | "ymd_dot"
  | "named_month"
  | "auto";

export type CsvDecimalSeparator = "point" | "comma";

export interface CsvImportConfig {
  separator: CsvSeparator;
  header_lines: number;
  date_column: number;
  date_format: CsvDateFormat;
  description_column: number;
  reference_column: number | null;
  related_party_column: number | null;
  additional_info_column: number | null;
  amount_columns:
    | { signed: { column: number; multiplier: string } }
    | { separate_debit_credit: { debit_column: number; credit_column: number; debit_is_outflow: boolean } };
  balance_column: number | null;
  currency_column: number | null;
  external_account_no: string | null;
  default_currency: string | null;
  decimal_separator?: CsvDecimalSeparator | null;
}

export interface ParsedStatementLine {
  line_no: number;
  transaction_date: string;
  value_date: string | null;
  description: string;
  reference: string;
  external_id: string | null;
  related_party_name: string;
  additional_info: string;
  signed_amount: string;
}

export interface ParsedStatement {
  format: StatementFormat;
  external_account_no: string;
  currency: string | null;
  statement_ref: string;
  statement_date: string | null;
  opening_balance: string | null;
  ending_balance: string | null;
  lines: ParsedStatementLine[];
}

export interface DraftAdjustment {
  offset_account: number;
  document_no: string | null;
  base: BaseIn;
  dimensions: [string, string][];
  memo: string;
}

export interface DraftLine {
  line_no: number;
  transaction_date: string;
  description: string;
  reference: string;
  external_id: string | null;
  related_party_name: string;
  signed_amount: string;
  matched_entries: number[];
  adjustment: DraftAdjustment | null;
}

export type DraftStatus = "open" | "cancelled" | { posted: number };

export interface ReconciliationDraft {
  draft_no: number;
  document_no: string;
  version?: number | null;
  bank_account: number;
  statement_date: string;
  opening_balance: string;
  statement_ending_balance: string;
  lines: DraftLine[];
  status: DraftStatus;
}

export interface OutstandingItem {
  entry_no: number;
  posting_date: string;
  document_no: string;
  signed_amount: string;
  memo: string;
}

export interface ReconciliationTestReport {
  draft_no: number;
  bank_account: number;
  statement_date: string;
  expected_opening_balance: string;
  draft_opening_balance: string;
  statement_ending_balance: string;
  total_statement_lines: string;
  computed_ending_balance: string;
  statement_balance_difference: string;
  total_matched_amount: string;
  total_adjustment_amount: string;
  total_unmatched_difference: string;
  book_balance_as_of_date: string;
  gl_base_balance_as_of_date: string;
  projected_book_balance: string;
  reconciled_balance: string;
  outstanding_deposits_in_transit: string;
  outstanding_checks_and_withdrawals: string;
  net_outstanding: string;
  outstanding_entries: OutstandingItem[];
  warnings: string[];
  errors: string[];
}

export interface StatementLine {
  line_no: number;
  transaction_date: string;
  description: string;
  reference: string;
  signed_amount: string;
  matched_entries: number[];
}

export interface BankStatement {
  statement_no: number;
  document_no: string;
  bank_account: number;
  statement_date: string;
  opening_balance: string;
  ending_balance: string;
  lines: StatementLine[];
  undone: boolean;
}

export interface MatchSuggestion {
  line_no: number;
  entry_no: number;
  day_delta: number;
  reference_matched: boolean;
}

export type RuleSide = "any" | "debit" | "credit";
export type RuleTarget =
  | { gl_account: { inflow_account: number | null; outflow_account: number | null; dimensions: [string, string][] } }
  | { party_hint: { party_kind: "customer" | "vendor" | "bank_account"; party_code: string } };

export interface NewTextRule {
  match_pattern: string;
  whole_word: boolean;
  side: RuleSide;
  min_amount: string | null;
  max_amount: string | null;
  target: RuleTarget;
  priority: number;
  enabled: boolean;
}

export interface TextRule extends NewTextRule {
  rule_no: number;
}

const b = (code: string) => `${book(code)}/bank`;
const once = () => crypto.randomUUID();
export const bankApi = {
  accountsPage: (code: string, query: Query) => requestPage<BankAccount>(`${b(code)}/accounts`, { query }),
  entriesPage: (code: string, query: Query) => requestPage<BankEntryRow>(`${b(code)}/entries`, { query }),
  statementsPage: (code: string, query: Query) => requestPage<BankStatement>(`${b(code)}/statements`, { query }),
  draftsPage: (code: string, query: Query) =>
    requestPage<ReconciliationDraft>(`${b(code)}/reconciliations/drafts`, { query }),
  block: (code: string, id: number, body: { blocked: boolean; expected_version?: number }) =>
    request<BankAccount>(`${b(code)}/accounts/${id}/block`, { method: "POST", body }),
  accounts: (code: string) => request<BankAccount[]>(`${b(code)}/accounts`),
  postingGroups: (code: string) => request<BankPostingGroup[]>(`${b(code)}/posting-groups`),
  createPostingGroup: (code: string, body: BankPostingGroupReq) =>
    request<BankPostingGroup>(`${b(code)}/posting-groups`, { method: "POST", body }),
  updatePostingGroup: (code: string, body: BankPostingGroupReq) =>
    request<BankPostingGroup>(`${b(code)}/posting-groups/${encodeURIComponent(body.code)}`, {
      method: "PUT",
      body: { description: body.description, gl_account: body.gl_account },
    }),
  deletePostingGroup: (code: string, group: string) =>
    request<void>(`${b(code)}/posting-groups/${encodeURIComponent(group)}`, { method: "DELETE" }),
  account: (code: string, id: number) => request<BankAccount>(`${b(code)}/accounts/${id}`),
  createAccount: (code: string, body: CreateBankAccountReq, key: string) =>
    request<BankAccount>(`${b(code)}/accounts`, { method: "POST", body, idempotencyKey: key }),
  updateAccount: (code: string, id: number, body: UpdateBankAccountReq) =>
    request<BankAccount>(`${b(code)}/accounts/${id}`, { method: "PUT", body }),
  deleteAccount: (code: string, id: number) =>
    request<{ id: number; code: string; deleted: boolean }>(`${b(code)}/accounts/${id}`, { method: "DELETE" }),
  accountDrafts: (code: string, id: number) =>
    request<BankAccountDraftRow[]>(`${b(code)}/accounts/${id}/drafts`),
  transfer: (code: string, body: TransferReq) =>
    request<{ out_entry: BankEntry; in_entry: BankEntry }>(`${b(code)}/transfers`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  parseStatement: (
    code: string,
    body: { format: StatementFormat; content: string; csv_config: CsvImportConfig | null; bank_account_id?: number | null },
  ) => request<ParsedStatement>(`${b(code)}/statements/parse`, { method: "POST", body }),
  statement: (code: string, no: number) => request<BankStatement>(`${b(code)}/statements/${no}`),
  undoStatement: (code: string, no: number) =>
    request<BankStatement>(`${b(code)}/statements/${no}/undo`, { method: "POST", idempotencyKey: once() }),
  draft: (code: string, no: number) => request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}`),
  createDraft: (
    code: string,
    body: {
      bank_account: number;
      document_no?: string | null;
      statement_date: string;
      statement_ending_balance: string;
      lines: ParsedStatementLine[];
    },
  ) =>
    request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts`, { method: "POST", body, idempotencyKey: once() }),
  updateDraftHeader: (
    code: string,
    no: number,
    body: {
      document_no?: string | null;
      statement_date?: string | null;
      statement_ending_balance?: string | null;
      expected_version?: number | null;
    },
  ) => request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}`, { method: "PATCH", body }),
  cancelDraft: (code: string, no: number) =>
    request<{ draft_no: number; cancelled: boolean }>(`${b(code)}/reconciliations/drafts/${no}`, { method: "DELETE" }),
  importLines: (code: string, no: number, body: { statement: ParsedStatement; deduplicate: boolean }) =>
    request<{ imported_count: number; skipped_duplicates: number; assigned_line_nos: number[] }>(
      `${b(code)}/reconciliations/drafts/${no}/import`,
      { method: "POST", body, idempotencyKey: once() },
    ),
  suggestLines: (code: string, no: number, body: { from: string | null; to: string | null }) =>
    request<DraftLine[]>(`${b(code)}/reconciliations/drafts/${no}/suggest-lines`, {
      method: "POST",
      body,
      idempotencyKey: once(),
    }),
  autoMatch: (code: string, no: number, dateToleranceDays: number) =>
    request<MatchSuggestion[]>(`${b(code)}/reconciliations/drafts/${no}/auto-match`, {
      method: "POST",
      body: { date_tolerance_days: dateToleranceDays },
    }),
  matchLine: (code: string, no: number, lineNo: number, entryNos: number[]) =>
    request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}/lines/${lineNo}/match`, {
      method: "PUT",
      body: { entry_nos: entryNos },
    }),
  deleteDraftLine: (code: string, no: number, lineNo: number) =>
    request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}/lines/${lineNo}`, { method: "DELETE" }),
  unmatchLine: (code: string, no: number, lineNo: number) =>
    request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}/lines/${lineNo}/match`, { method: "DELETE" }),
  setAdjustment: (code: string, no: number, lineNo: number, body: DraftAdjustment) =>
    request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}/lines/${lineNo}/adjustment`, {
      method: "PUT",
      body,
    }),
  clearAdjustment: (code: string, no: number, lineNo: number) =>
    request<ReconciliationDraft>(`${b(code)}/reconciliations/drafts/${no}/lines/${lineNo}/adjustment`, {
      method: "DELETE",
    }),
  testDraft: (code: string, no: number) =>
    request<ReconciliationTestReport>(`${b(code)}/reconciliations/drafts/${no}/test`),
  postDraft: (code: string, no: number, body: { document_no_prefix: string; reason: string | null }) =>
    request<{ statement: BankStatement; posted_adjustments: BankEntry[] }>(
      `${b(code)}/reconciliations/drafts/${no}/post`,
      { method: "POST", body, idempotencyKey: once() },
    ),
  textRules: (code: string) => request<TextRule[]>(`${b(code)}/text-rules`),
  createTextRule: (code: string, body: NewTextRule) =>
    request<TextRule>(`${b(code)}/text-rules`, { method: "POST", body, idempotencyKey: once() }),
  toggleTextRule: (code: string, no: number, enabled: boolean) =>
    request<TextRule>(`${b(code)}/text-rules/${no}`, { method: "PUT", body: { enabled }, idempotencyKey: once() }),
  deleteTextRule: (code: string, no: number) =>
    request<TextRule>(`${b(code)}/text-rules/${no}`, { method: "DELETE", idempotencyKey: once() }),
  entries: (code: string, q: BankEntriesQuery = {}) =>
    request<BankEntry[]>(`${b(code)}/entries`, {
      query: { ...q, unreconciled_only: q.unreconciled_only === undefined ? undefined : String(q.unreconciled_only) },
    }),
  reverseEntry: (code: string, entryNo: number, body: { reversal_date: string; memo: string }) =>
    request<BankEntry[]>(`${b(code)}/entries/${entryNo}/reverse`, {
      method: "POST",
      body,
      idempotencyKey: crypto.randomUUID(),
    }),
};
