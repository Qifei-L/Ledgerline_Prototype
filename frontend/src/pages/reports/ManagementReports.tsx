import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link } from "@fluentui/react-components";
import { DocumentTableRegular, ListRegular, PersonRegular } from "@fluentui/react-icons";
import { arApApi } from "../../api/arAp";
import { glApi } from "../../api/gl";
import {
  reportsApi,
  type AgingQuery,
  type BankPeriodSummaryRow,
  type GlBalanceByDimensionReport,
  type PartyControlAccountCheck,
  type PartyMovementQuery,
  type PartyPeriodMovementRow,
  type PartyStatementQuery,
  type TradeStatisticsRow,
  type TrialBalanceByPeriodRow,
} from "../../api/reports";
import { dayBefore, drillPath, type DrillFilter, type DrillPage, type DrillTarget } from "../../lib/drill";
import { amountBlankZero, label } from "../../lib/format";
import { defaultAsOf, defaultPeriod, longDate, monthOf } from "../../lib/period";
import { dimsParam } from "../../lib/report";
import { isTotal, withTotal, type LineKind, type TotalRow } from "../../lib/reportView";
import { useLoad } from "../../lib/useLoad";
import { useRemembered } from "../../lib/useRemembered";
import { BarChoice, BarLookup, ReportPage, type ReportColumn } from "../../templates/ReportPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { periodMoves, useReportOptions } from "./reportOptions";

const isZeroAmount = (v: string) => !/[1-9]/.test(v);

const MAX_DRILL_IDS = 300;
const idsDrill = (page: DrillPage, ids: number[]): DrillTarget | null =>
  ids.length === 0 || ids.length > MAX_DRILL_IDS ? null : { page, filter: { ids } };

interface AgingLine {
  kind: LineKind;
  level: number;
  key: string;
  party_id: number | null;
  no: string;
  name: string;
  posting_date: string | null;
  doc_type: string;
  document_no: string;
  due_date: string | null;
  currency: string;
  buckets: (string | null)[];
  total: string;
  entries: { id: number; bucket: number }[];
}

export function ArApAgingReportPage(props: { kind: "customer" | "vendor" }) {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions(`${props.kind}-aging`, () => ({
    asOf: defaultAsOf(),
    basis: "due_date" as "due_date" | "posting_date",
    details: false,
  }));
  const query: AgingQuery = { kind: props.kind, as_of: opts.asOf, basis: opts.basis };
  const loaded = useLoad(() => reportsApi.aging(book, query), [book, props.kind, opts.asOf, opts.basis, run]);
  const report = loaded.data;
  const title = props.kind === "customer" ? "Accounts Receivable Aging" : "Accounts Payable Aging";
  const entriesPage: DrillPage = props.kind === "customer" ? "customer-entries" : "vendor-entries";

  const lines: AgingLine[] = [];
  if (report) {
    const n = report.bucket_labels.length;
    for (const p of report.rows) {
      lines.push({
        kind: opts.details ? "group" : "detail",
        level: 0,
        key: `p:${p.party_id}:${p.currency}`,
        party_id: p.party_id,
        no: p.party_no,
        name: p.party_name,
        posting_date: null,
        doc_type: "",
        document_no: "",
        due_date: null,
        currency: p.currency,
        buckets: p.base_buckets,
        total: p.base_total,
        entries: p.entries.map((e) => ({ id: e.entry_id, bucket: e.bucket_index })),
      });
      if (!opts.details) continue;
      for (const e of p.entries) {
        lines.push({
          kind: "detail",
          level: 1,
          key: `e:${e.entry_id}`,
          party_id: p.party_id,
          no: e.document_no,
          name: "",
          posting_date: e.posting_date,
          doc_type: label(e.doc_type),
          document_no: e.document_no,
          due_date: e.due_date,
          currency: e.currency,
          buckets: Array.from({ length: n }, (_, i) => (i === e.bucket_index ? e.remaining_base : null)),
          total: e.remaining_base,
          entries: [{ id: e.entry_id, bucket: e.bucket_index }],
        });
      }
      lines.push({
        kind: "subtotal",
        level: 0,
        key: `t:${p.party_id}:${p.currency}`,
        party_id: null,
        no: "",
        name: `Total ${p.party_name}`,
        posting_date: null,
        doc_type: "",
        document_no: "",
        due_date: null,
        currency: p.currency,
        buckets: p.base_buckets,
        total: p.base_total,
        entries: p.entries.map((e) => ({ id: e.entry_id, bucket: e.bucket_index })),
      });
    }
    lines.push({
      kind: "total",
      level: 0,
      key: "total",
      party_id: null,
      no: "",
      name: "Total",
      posting_date: null,
      doc_type: "",
      document_no: "",
      due_date: null,
      currency: "",
      buckets: report.total_base_buckets,
      total: report.grand_total_base,
      entries: report.rows.flatMap((p) => p.entries.map((e) => ({ id: e.entry_id, bucket: e.bucket_index }))),
    });
  }

  const bucketDrill = (idx: number | null) => (l: AgingLine) =>
    idsDrill(entriesPage, l.entries.filter((e) => idx === null || e.bucket === idx).map((e) => e.id));
  const columns: ReportColumn<AgingLine>[] = [
    {
      id: "no",
      header: "No.",
      value: (l) => l.no,
      drill: (l) =>
        l.level === 1
          ? { page: "find-entries", filter: { document_no: l.document_no, posting_date: l.posting_date ?? undefined } }
          : l.party_id === null
            ? null
            : { page: `${props.kind}-card`, filter: { party: l.party_id } },
    },
    { id: "name", header: "Name", indent: true, hideable: false, value: (l) => l.name },
    { id: "posting_date", header: "Posting Date", defaultHidden: !opts.details, format: "date", value: (l) => l.posting_date },
    { id: "document_type", header: "Document Type", defaultHidden: !opts.details, value: (l) => l.doc_type },
    { id: "due_date", header: "Due Date", defaultHidden: !opts.details, format: "date", value: (l) => l.due_date },
    { id: "currency", header: "Currency", value: (l) => l.currency },
    ...(report?.bucket_labels ?? []).map(
      (lbl, idx): ReportColumn<AgingLine> => ({
        id: `b${idx}`,
        header: lbl,
        format: "amount",
        value: (l) => l.buckets[idx],
        drill: bucketDrill(idx),
      }),
    ),
    { id: "total", header: "Total (LCY)", format: "amount", value: (l) => l.total, drill: bucketDrill(null) },
  ];

  return (
    <ReportPage
      caption={title}
      title={title}
      reportKey={`${props.kind}-aging`}
      onRecalculate={recalculate}
      template={props.kind === "customer" ? "ar_ap.aged-receivables" : "ar_ap.aged-payables"}
      print={() => reportsApi.agingFile(book, query, "pdf")}
      excel={(view) => reportsApi.agingFile(book, { ...query, details: opts.details, ...view }, "xlsx")}
      exportData={() => reportsApi.agingData(book, query)}
      onResetOptions={reset}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      bar={{
        dates: { from: null, to: opts.asOf, asOf: true, onChange: (_, t) => setOpts({ asOf: t }) },
        fields: (
          <BarChoice
            label="Aging by"
            value={opts.basis}
            choices={[
              { value: "due_date", text: "Due Date" },
              { value: "posting_date", text: "Posting Date" },
            ]}
            onChange={(v) => setOpts({ basis: v as "due_date" | "posting_date" })}
          />
        ),
        toggles: [{ label: "Show Entries", checked: opts.details, onChange: (v) => setOpts({ details: v }) }],
      }}
      table={
        report
          ? { label: title, rows: lines, columns, line: (l) => ({ kind: l.kind, level: l.level }), rowKey: (l) => l.key }
          : undefined
      }
    />
  );
}

interface StatementRow {
  kind: LineKind;
  key: string;
  entry_id: number | null;
  posting_date: string | null;
  due_date: string | null;
  doc_type: string;
  document_no: string;
  description: string;
  currency: string;
  amount: string | null;
  remaining: string | null;
  balance: string;
}

const statementEdge = (kind: LineKind, key: string, description: string, balance: string): StatementRow => ({
  kind,
  key,
  entry_id: null,
  posting_date: null,
  due_date: null,
  doc_type: "",
  document_no: "",
  description,
  currency: "",
  amount: null,
  remaining: null,
  balance,
});

export function PartyStatementReportPage(props: { kind: "customer" | "vendor" }) {
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions(`${props.kind}-statement`, () => ({
    ...defaultPeriod(),
    party: null as number | null,
    includeReversed: false,
  }));
  useEffect(() => {
    const raw = Number(params.get("party"));
    const from = params.get("from")?.trim();
    const to = params.get("to")?.trim();
    const patch: { party?: number; from?: string; to?: string } = {};
    if (Number.isFinite(raw) && raw > 0) patch.party = raw;
    if (from) patch.from = from;
    if (to) patch.to = to;
    if (Object.keys(patch).length > 0) setOpts(patch);
  }, [params]);
  const parties = useLoad(() => arApApi.parties(book, props.kind), [book, props.kind]);
  const selectedId = opts.party ?? parties.data?.[0]?.system_id ?? null;
  const query: PartyStatementQuery | null = selectedId
    ? { kind: props.kind, party_id: selectedId, from: opts.from, to: opts.to, include_reversed: opts.includeReversed }
    : null;
  const loaded = useLoad(
    () => (query ? reportsApi.statementArAp(book, query) : Promise.resolve(null)),
    [book, props.kind, selectedId, opts.from, opts.to, opts.includeReversed, run],
  );
  const stmt = loaded.data;
  const who = props.kind === "customer" ? "Customer" : "Vendor";
  const title = `${who} Statement`;
  const entriesPage: DrillPage = props.kind === "customer" ? "customer-entries" : "vendor-entries";

  const rows: StatementRow[] = stmt
    ? [
        statementEdge("detail", "opening", "Opening Balance", stmt.opening_balance_base),
        ...stmt.lines.map(
          (l): StatementRow => ({
            kind: "detail",
            key: `e:${l.entry_id}:${l.kind}`,
            entry_id: l.entry_id,
            posting_date: l.posting_date,
            due_date: l.due_date,
            doc_type: l.doc_type ? label(l.doc_type) : "",
            document_no: l.document_no,
            description: l.description,
            currency: l.currency,
            amount: l.amount_base,
            remaining: l.remaining_as_of_end_base,
            balance: l.running_balance_base,
          }),
        ),
        statementEdge("total", "closing", "Closing Balance", stmt.closing_balance_base),
      ]
    : [];
  const entryDrill = (r: StatementRow) => (r.entry_id === null ? null : idsDrill(entriesPage, [r.entry_id]));
  const columns: ReportColumn<StatementRow>[] = [
    { id: "party_no", header: `${who} No.`, defaultHidden: true, value: () => stmt?.party_no ?? "" },
    { id: "party_name", header: `${who} Name`, defaultHidden: true, value: () => stmt?.party_name ?? "" },
    { id: "date", header: "Posting Date", format: "date", value: (r) => r.posting_date },
    { id: "due", header: "Due Date", format: "date", value: (r) => r.due_date },
    { id: "type", header: "Document Type", value: (r) => r.doc_type },
    {
      id: "doc",
      header: "Document No.",
      value: (r) => r.document_no,
      drill: (r) =>
        r.document_no && r.posting_date
          ? { page: "find-entries", filter: { document_no: r.document_no, posting_date: r.posting_date } }
          : null,
    },
    { id: "desc", header: "Description", hideable: false, value: (r) => r.description },
    { id: "cur", header: "Currency", value: (r) => r.currency },
    { id: "amt", header: "Amount", format: "amount", value: (r) => r.amount, drill: entryDrill },
    { id: "rem", header: "Remaining", format: "amount", value: (r) => r.remaining, drill: entryDrill },
    { id: "bal", header: "Running Balance", format: "amount", value: (r) => r.balance },
  ];

  return (
    <ReportPage
      caption={title}
      title={title}
      reportKey={`${props.kind}-statement`}
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="ar_ap.customer-statement"
      print={query ? () => reportsApi.statementArApFile(book, query, "pdf") : undefined}
      excel={query ? (view) => reportsApi.statementArApFile(book, { ...query, ...view }, "xlsx") : undefined}
      exportData={query ? () => reportsApi.statementArApData(book, query) : undefined}
      onResetOptions={reset}
      loading={(loaded.loading && !loaded.data) || (parties.loading && !parties.data)}
      error={loaded.error ?? parties.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
        fields: (
          <BarLookup
            label={who}
            options={(parties.data ?? []).map((p) => ({ id: p.system_id, code: p.document_no, name: p.name }))}
            value={selectedId}
            onPick={(v) => setOpts({ party: Number(v) })}
          />
        ),
        toggles: [
          { label: "Include Reversed Entries", checked: opts.includeReversed, onChange: (v) => setOpts({ includeReversed: v }) },
        ],
      }}
      heading={{ period: stmt ? `${stmt.party_no} ${stmt.party_name} · For the period ${longDate(opts.from)} to ${longDate(opts.to)}` : undefined }}
      table={stmt ? { label: title, rows, columns, line: (r) => ({ kind: r.kind, level: 0 }), rowKey: (r) => r.key } : undefined}
    />
  );
}

interface RollForwardOptions {
  from: string;
  to: string;
  showZero: boolean;
  grouped: boolean;
}

const rollForwardLine = (r: PartyPeriodMovementRow) => ({ kind: r.kind as LineKind, level: r.level });
const rollForwardKey = (r: PartyPeriodMovementRow) => `${r.kind}:${r.party_id ?? ""}:${r.control_account_code}`;

export function PartyRollForwardReportPage(props: { kind: "customer" | "vendor" }) {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const defaults = useMemo<RollForwardOptions>(() => ({ ...defaultPeriod(), showZero: false, grouped: true }), []);
  const [opts, setOpts, resetOpts] = useRemembered(`${props.kind}-roll-forward`, defaults);
  const [tick, setTick] = useState(0);
  const query: PartyMovementQuery = {
    kind: props.kind,
    from: opts.from,
    to: opts.to,
    show_zero: opts.showZero,
    group_by_control_account: opts.grouped,
  };
  const loaded = useLoad(
    () => reportsApi.partyPeriodMovement(book, query),
    [book, props.kind, opts.from, opts.to, opts.showZero, opts.grouped, tick],
  );
  const report = loaded.data;
  const title = props.kind === "customer" ? "Customer Roll-Forward" : "Vendor Roll-Forward";
  const who = props.kind === "customer" ? "Customer" : "Vendor";
  const entries = props.kind === "customer" ? "customer-entries" : "vendor-entries";
  const decimals = report?.decimals ?? 2;

  const party = (r: PartyPeriodMovementRow) => (r.kind === "detail" && r.party_id !== null ? r.party_id : undefined);
  const entryDrill =
    (range: (r: PartyPeriodMovementRow) => { from?: string; to: string; side?: "debit" | "credit" }) =>
    (r: PartyPeriodMovementRow): DrillTarget | null => {
      // BACKEND-GAP(missing): ar-ap/entries filters one party_id only, so a control-account subtotal cannot open its parties' entries.
      if (r.kind === "subtotal" || r.kind === "group") return null;
      return { page: entries, filter: { party: party(r), ...range(r) } };
    };
  const money = (
    id: "opening" | "debit" | "credit" | "net_change" | "closing",
    header: string,
    range: (r: PartyPeriodMovementRow) => { from?: string; to: string; side?: "debit" | "credit" },
  ): ReportColumn<PartyPeriodMovementRow> => ({
    id,
    header,
    format: "amount",
    decimals,
    value: (r) => r[id],
    drill: entryDrill(range),
  });
  const columns: ReportColumn<PartyPeriodMovementRow>[] = [
    {
      id: "no",
      header: "No.",
      value: (r) => r.party_no,
      drill: (r) => (party(r) === undefined ? null : { page: `${props.kind}-card`, filter: { party: party(r) } }),
    },
    {
      id: "name",
      header: "Name",
      indent: true,
      hideable: false,
      value: (r) => r.party_name,
      drill: (r) =>
        party(r) === undefined
          ? null
          : { page: `${props.kind}-statement`, filter: { party: party(r), from: opts.from, to: opts.to } },
    },
    {
      id: "control_account",
      header: "Control Account",
      value: (r) => (r.kind === "detail" ? r.control_account_code : ""),
    },
    money("opening", "Opening", () => ({ to: dayBefore(opts.from) })),
    money("debit", "Debit", () => ({ from: opts.from, to: opts.to, side: "debit" })),
    money("credit", "Credit", () => ({ from: opts.from, to: opts.to, side: "credit" })),
    money("net_change", "Net Change", () => ({ from: opts.from, to: opts.to })),
    money("closing", "Closing", () => ({ to: opts.to })),
  ];
  const controlColumns: Column<PartyControlAccountCheck>[] = [
    { id: "no", header: "G/L Account No.", width: 130, render: (x) => x.account_code },
    { id: "name", header: "Name", width: 240, render: (x) => x.account_name },
    {
      id: "sub",
      header: `${who} Ledger Balance`,
      width: 170,
      align: "end",
      render: (x) => amountBlankZero(x.subledger_balance, decimals) || "-",
    },
    {
      id: "gl",
      header: "G/L Balance",
      width: 150,
      align: "end",
      render: (x) => (
        <Link onClick={() => navigate(drillPath(book, "gl-entries", { account_ids: [x.account_id], to: opts.to }))}>
          {amountBlankZero(x.gl_balance, decimals) || "-"}
        </Link>
      ),
    },
    {
      id: "diff",
      header: "Difference",
      width: 150,
      align: "end",
      render: (x) => amountBlankZero(x.difference, decimals) || "-",
    },
  ];
  const go = (page: DrillPage, r: PartyPeriodMovementRow, extra: DrillFilter = {}) =>
    void navigate(drillPath(book, page, { party: party(r), ...extra }));

  return (
    <ReportPage
      caption={title}
      title={title}
      reportKey={`${props.kind}-roll-forward`}
      onRecalculate={() => setTick((t) => t + 1)}
      period={periodMoves(opts, setOpts)}
      template="common.report"
      print={() => reportsApi.partyPeriodMovementFile(book, query, "pdf")}
      excel={(view) => reportsApi.partyPeriodMovementFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.partyPeriodMovementData(book, query)}
      onResetOptions={resetOpts}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
        toggles: [
          { label: "Group by Control Account", checked: opts.grouped, onChange: (v) => setOpts({ grouped: v }) },
          { label: "Show Zero Lines", checked: opts.showZero, onChange: (v) => setOpts({ showZero: v }) },
        ],
      }}
      heading={{
        facts:
          report && report.gl_accounts
            ? [
                { label: `${who} Ledger Balance`, value: amountBlankZero(report.subledger_balance, decimals) || "0.00" },
                { label: "G/L Balance", value: amountBlankZero(report.gl_balance, decimals) || "0.00" },
                { label: "Difference", value: amountBlankZero(report.gl_difference, decimals) || "0.00" },
              ]
            : undefined,
      }}
      footer={
        report?.gl_accounts && (
          <FastTab title="G/L Control Accounts" badge={isZeroAmount(report.gl_difference) ? "Reconciled" : "Difference"}>
            <DataTable
              label="G/L Control Accounts"
              rows={report.gl_accounts}
              columns={controlColumns}
              rowKey={(x) => String(x.account_id)}
            />
          </FastTab>
        )
      }
      table={
        report
          ? {
              label: title,
              rows: report.rows,
              columns,
              line: rollForwardLine,
              rowKey: rollForwardKey,
              rowActions: (r) =>
                party(r) === undefined
                  ? []
                  : [
                      {
                        label: "Ledger Entries",
                        icon: <ListRegular />,
                        onClick: () => go(entries, r, { from: opts.from, to: opts.to }),
                      },
                      {
                        label: `${who} Statement`,
                        icon: <DocumentTableRegular />,
                        onClick: () => go(`${props.kind}-statement`, r, { from: opts.from, to: opts.to }),
                      },
                      { label: `${who} Card`, icon: <PersonRegular />, onClick: () => go(`${props.kind}-card`, r) },
                    ],
            }
          : undefined
      }
    />
  );
}

type TbPeriodLine = TotalRow<TrialBalanceByPeriodRow>;

const totalLine = <R,>(r: TotalRow<R>) => ({ kind: isTotal(r) ? ("total" as const) : ("detail" as const), level: 0 });

export function TrialBalanceByPeriodReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("trial-balance-by-period", () => ({
    ...defaultPeriod(),
    granularity: "month",
    excludeClosing: false,
  }));
  const query = { from: opts.from, to: opts.to, granularity: opts.granularity, exclude_closing: opts.excludeClosing };
  const loaded = useLoad(
    () => reportsApi.trialBalanceByPeriod(book, query),
    [book, opts.from, opts.to, opts.granularity, opts.excludeClosing, run],
  );
  const report = loaded.data;
  const decimals = report?.decimals ?? 2;
  const rows: TbPeriodLine[] = report ? withTotal(report.rows, { name: "Total", ...report.totals }) : [];
  const drill =
    (from: string | null, to: string) =>
    (r: TbPeriodLine): DrillTarget | null =>
      isTotal(r) || r.account_id === undefined
        ? null
        : { page: "gl-entries", filter: { account_ids: [r.account_id], from, to } };
  const columns: ReportColumn<TbPeriodLine>[] = [
    { id: "code", header: "No.", code: true, value: (r) => r.code },
    { id: "name", header: "Account", hideable: false, value: (r) => r.name },
    {
      id: "open",
      header: "Opening",
      format: "amount",
      decimals,
      value: (r) => r.opening,
      drill: drill(null, dayBefore(opts.from)),
    },
    ...(report?.periods ?? []).map(
      (p, idx): ReportColumn<TbPeriodLine> => ({
        id: `p${idx}`,
        header: p.label,
        format: "amount",
        decimals,
        value: (r) => r.periods?.[idx],
        drill: drill(p.from, p.to),
      }),
    ),
    { id: "close", header: "Closing", format: "amount", decimals, value: (r) => r.closing, drill: drill(null, opts.to) },
  ];

  return (
    <ReportPage
      caption="Trial Balance by Period"
      title="Trial Balance by Period"
      reportKey="trial-balance-by-period"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="gl.trial-balance-by-period"
      print={() => reportsApi.trialBalanceByPeriodFile(book, query, "pdf")}
      excel={(view) => reportsApi.trialBalanceByPeriodFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.trialBalanceByPeriodData(book, query)}
      onResetOptions={reset}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
        fields: (
          <BarChoice
            label="Granularity"
            value={opts.granularity}
            choices={[
              { value: "month", text: "Month" },
              { value: "quarter", text: "Quarter" },
            ]}
            onChange={(v) => setOpts({ granularity: v })}
          />
        ),
        toggles: [
          { label: "Exclude Closing Entries", checked: opts.excludeClosing, onChange: (v) => setOpts({ excludeClosing: v }) },
        ],
      }}
      table={
        report
          ? {
              label: "Trial Balance by Period",
              rows,
              columns,
              line: totalLine,
              rowKey: (r) => (isTotal(r) ? "total" : String(r.account_id)),
            }
          : undefined
      }
    />
  );
}

type DimLine = TotalRow<GlBalanceByDimensionReport["rows"][number]>;

export function BalanceByDimensionReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("balance-by-dimension", () => ({
    ...defaultPeriod(),
    dimension: "",
    excludeClosing: false,
  }));
  const dims = useLoad(() => glApi.dimensions(book), [book]);
  const selectedDim = opts.dimension || dims.data?.[0]?.code || "";
  const query = selectedDim
    ? { dimension: selectedDim, from: opts.from, to: opts.to, exclude_closing: opts.excludeClosing }
    : null;
  const loaded = useLoad(
    () => (query ? reportsApi.balanceByDimension(book, query) : Promise.resolve(null)),
    [book, selectedDim, opts.from, opts.to, opts.excludeClosing, run],
  );
  const report = loaded.data;
  const decimals = report?.decimals ?? 2;
  const rows: DimLine[] = report
    ? withTotal(report.rows, { name: "Total", amounts: report.column_totals, total: report.grand_total })
    : [];
  const drill =
    (value: string | null) =>
    (r: DimLine): DrillTarget | null => {
      if (isTotal(r) || r.account_id === undefined || value === "") return null;
      return {
        page: "gl-entries",
        filter: {
          account_ids: [r.account_id],
          from: opts.from,
          to: opts.to,
          dims: value === null ? undefined : dimsParam({ [selectedDim]: value }),
        },
      };
    };
  const columns: ReportColumn<DimLine>[] = [
    { id: "code", header: "No.", code: true, value: (r) => r.code },
    { id: "name", header: "Account", hideable: false, value: (r) => r.name },
    ...(report?.dimension_values ?? []).map(
      (v, idx): ReportColumn<DimLine> => ({
        id: `d${idx}`,
        header: v || "(Blank)",
        format: "amount",
        decimals,
        value: (r) => r.amounts?.[idx],
        drill: drill(v),
      }),
    ),
    { id: "tot", header: "Total", format: "amount", decimals, value: (r) => r.total, drill: drill(null) },
  ];

  return (
    <ReportPage
      caption="G/L Balance by Dimension"
      title="G/L Balance by Dimension"
      reportKey="balance-by-dimension"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="common.report"
      print={query ? () => reportsApi.balanceByDimensionFile(book, query, "pdf") : undefined}
      excel={query ? (view) => reportsApi.balanceByDimensionFile(book, { ...query, ...view }, "xlsx") : undefined}
      exportData={query ? () => reportsApi.balanceByDimensionData(book, query) : undefined}
      onResetOptions={reset}
      loading={(loaded.loading && !loaded.data) || (dims.loading && !dims.data)}
      error={loaded.error ?? dims.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
        fields: (
          <BarChoice
            label="Dimension"
            value={selectedDim}
            choices={(dims.data ?? []).map((d) => ({ value: d.code, text: d.name || d.code }))}
            onChange={(v) => setOpts({ dimension: v })}
          />
        ),
        toggles: [
          { label: "Exclude Closing Entries", checked: opts.excludeClosing, onChange: (v) => setOpts({ excludeClosing: v }) },
        ],
      }}
      table={
        report
          ? {
              label: "G/L Balance by Dimension",
              rows,
              columns,
              line: totalLine,
              rowKey: (r) => (isTotal(r) ? "total" : String(r.account_id)),
            }
          : undefined
      }
    />
  );
}

type StatsLine = TotalRow<TradeStatisticsRow>;

export function TradeStatisticsReportPage(props: { side: "sales" | "purchases" }) {
  const { book = "" } = useParams();
  const key = `${props.side}-statistics`;
  const { opts, setOpts, reset, run, recalculate } = useReportOptions(key, () => ({
    ...defaultPeriod(),
    groupBy: "party",
  }));
  const query = { from: opts.from, to: opts.to, group_by: opts.groupBy };
  const loaded = useLoad(
    () => reportsApi.tradeStatistics(book, props.side, query),
    [book, props.side, opts.from, opts.to, opts.groupBy, run],
  );
  const report = loaded.data;
  const decimals = report?.decimals ?? 2;
  const title = props.side === "sales" ? "Sales Statistics" : "Purchase Statistics";
  const who = props.side === "sales" ? "Customer" : "Vendor";
  const partyPage: DrillPage = props.side === "sales" ? "customer-entries" : "vendor-entries";
  const rows: StatsLine[] = report
    ? withTotal(report.rows, {
        party_name: "Total",
        invoice_count: report.total_invoice_count,
        credit_memo_count: report.total_credit_memo_count,
        gross_amount: report.total_gross_amount,
        credit_memo_amount: report.total_credit_memo_amount,
        net_amount: report.total_net_amount,
        tax_amount: report.total_tax_amount,
      })
    : [];
  const range = (r: StatsLine) => {
    if (!r.month) return { from: opts.from, to: opts.to };
    const m = monthOf(`${r.month}-01`);
    return { from: m.from < opts.from ? opts.from : m.from, to: m.to > opts.to ? opts.to : m.to };
  };
  const drill = (r: StatsLine): DrillTarget | null => {
    if (isTotal(r)) return null;
    if (typeof r.party_id === "number") return { page: partyPage, filter: { party: r.party_id, ...range(r) } };
    if (typeof r.item_id === "number") return { page: "value-entries", filter: { item: r.item_id, ...range(r) } };
    return null;
  };
  const money = (
    id: "gross_amount" | "credit_memo_amount" | "net_amount" | "tax_amount",
    header: string,
    hidden = false,
  ): ReportColumn<StatsLine> => ({
    id,
    header,
    format: "amount",
    decimals,
    defaultHidden: hidden,
    value: (r) => r[id],
    drill,
  });
  const groupHeader = opts.groupBy.startsWith("item") ? "Item" : opts.groupBy === "month" ? "Month" : who;
  const columns: ReportColumn<StatsLine>[] = [
    ...(opts.groupBy === "month"
      ? []
      : [{ id: "no", header: "No.", value: (r: StatsLine) => r.party_no ?? r.item_code ?? "" }]),
    {
      id: "key",
      header: groupHeader,
      hideable: false,
      value: (r) => r.party_name ?? r.item_name ?? r.month ?? "",
    },
    ...(opts.groupBy === "party_month" || opts.groupBy === "item_month"
      ? [{ id: "month", header: "Month", hideable: false, value: (r: StatsLine) => r.month ?? "" }]
      : []),
    { id: "inv", header: "Invoices", format: "quantity", value: (r) => r.invoice_count },
    { id: "cm", header: "Credit Memos", format: "quantity", value: (r) => r.credit_memo_count },
    money("credit_memo_amount", "Credit Memo Amount", true),
    money("net_amount", "Net Amount"),
    money("tax_amount", "Tax Amount"),
    money("gross_amount", "Gross Amount"),
  ];

  return (
    <ReportPage
      caption={title}
      title={title}
      reportKey={key}
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="common.report"
      print={() => reportsApi.tradeStatisticsFile(book, props.side, query, "pdf")}
      excel={(view) => reportsApi.tradeStatisticsFile(book, props.side, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.tradeStatisticsData(book, props.side, query)}
      onResetOptions={reset}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
        fields: (
          <BarChoice
            label="Group By"
            value={opts.groupBy}
            choices={[
              { value: "party", text: who },
              { value: "item", text: "Item" },
              { value: "month", text: "Month" },
              { value: "party_month", text: `${who} by Month` },
              { value: "item_month", text: "Item by Month" },
            ]}
            onChange={(v) => setOpts({ groupBy: v })}
          />
        ),
      }}
      table={
        report
          ? {
              label: title,
              rows,
              columns,
              line: totalLine,
              rowKey: (r) => (isTotal(r) ? "total" : String(r.group_key)),
            }
          : undefined
      }
    />
  );
}

type BankLine = TotalRow<BankPeriodSummaryRow>;
type BankFx = "opening_foreign" | "inflow_foreign" | "outflow_foreign" | "closing_foreign";
type BankBase = "opening_base" | "inflow_base" | "outflow_base" | "closing_base";

export function BankSummaryReportPage() {
  const { book = "" } = useParams();
  const { opts, setOpts, reset, run, recalculate } = useReportOptions("bank-summary", () => defaultPeriod());
  const query = { from: opts.from, to: opts.to };
  const loaded = useLoad(() => reportsApi.bankPeriodSummary(book, query), [book, opts.from, opts.to, run]);
  const report = loaded.data;
  const decimals = report?.base_decimals ?? 2;
  const bc = report?.base_currency ?? "";
  const rows: BankLine[] = report
    ? withTotal(report.rows, {
        name: "Total",
        inflow_count: report.total_inflow_count,
        outflow_count: report.total_outflow_count,
        opening_base: report.total_opening_base,
        inflow_base: report.total_inflow_base,
        outflow_base: report.total_outflow_base,
        closing_base: report.total_closing_base,
      })
    : [];
  const drill = (r: BankLine): DrillTarget | null =>
    isTotal(r) || r.bank_account_id === undefined ? null : { page: "bank-entries", filter: { bank_account: r.bank_account_id } };
  const fx = (field: BankFx, id: string, header: string): ReportColumn<BankLine> => ({
    id,
    header,
    format: "amount",
    decimals: 2,
    defaultHidden: true,
    value: (r) => (isTotal(r) ? null : r[field]),
  });
  const base = (field: BankBase, id: string, header: string): ReportColumn<BankLine> => ({
    id,
    header: `${header} (${bc})`,
    format: "amount",
    decimals,
    value: (r) => r[field],
    drill,
  });
  const columns: ReportColumn<BankLine>[] = [
    { id: "code", header: "Bank Code", value: (r) => r.code, drill },
    { id: "name", header: "Name", hideable: false, value: (r) => r.name },
    { id: "cur", header: "Currency", value: (r) => r.currency },
    fx("opening_foreign", "open_fx", "Opening"),
    { id: "in_count", header: "Inflow Count", format: "quantity", defaultHidden: true, value: (r) => r.inflow_count },
    fx("inflow_foreign", "in_fx", "Inflows"),
    { id: "out_count", header: "Outflow Count", format: "quantity", defaultHidden: true, value: (r) => r.outflow_count },
    fx("outflow_foreign", "out_fx", "Outflows"),
    fx("closing_foreign", "close_fx", "Closing"),
    base("opening_base", "open", "Opening"),
    base("inflow_base", "in", "Inflows"),
    base("outflow_base", "out", "Outflows"),
    base("closing_base", "close", "Closing"),
  ];

  return (
    <ReportPage
      caption="Bank Period Summary"
      title="Bank Period Summary"
      reportKey="bank-summary"
      onRecalculate={recalculate}
      period={periodMoves(opts, setOpts)}
      template="common.report"
      print={() => reportsApi.bankPeriodSummaryFile(book, query, "pdf")}
      excel={(view) => reportsApi.bankPeriodSummaryFile(book, { ...query, ...view }, "xlsx")}
      exportData={() => reportsApi.bankPeriodSummaryData(book, query)}
      onResetOptions={reset}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      bar={{
        dates: { from: opts.from, to: opts.to, onChange: (from, to) => setOpts({ from: from ?? opts.from, to }) },
      }}
      table={
        report
          ? {
              label: "Bank Period Summary",
              rows,
              columns,
              line: totalLine,
              rowKey: (r) => (isTotal(r) ? "total" : String(r.bank_account_id)),
            }
          : undefined
      }
    />
  );
}
