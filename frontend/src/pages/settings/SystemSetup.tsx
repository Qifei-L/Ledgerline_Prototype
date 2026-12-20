import { useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Button, Link, MessageBar, MessageBarBody, Text, makeStyles, tokens } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowClockwiseRegular,
  ChevronLeftRegular,
  ChevronRightRegular,
  CalendarEditRegular,
  DeleteDismissRegular,
  ErrorCircleRegular,
  FilterRegular,
  HistoryRegular,
  PauseRegular,
  PlayRegular,
  SettingsRegular,
  ShieldTaskRegular,
  TaskListLtrRegular,
  TextBulletListSquareEditRegular,
} from "@fluentui/react-icons";
import { adminApi } from "../../api/admin";
import {
  LOGGABLE_TABLES,
  setupApi,
  type ChangeLogEntry,
  type ChangeLogQuery,
  type ChangeLogSetup,
  type FieldLogScope,
  type JobEntry,
  type JobFrequency,
  type JobLogEntry,
  type JobSettingsReq,
  type JobTask,
  type RetentionPolicy,
} from "../../api/setup";
import { label } from "../../lib/format";
import { DATE_TIME_COLUMN, bookDateTime } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { ListPage } from "../../templates/ListPage";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ErrorDialog, type ErrorInfo } from "../../templates/parts/ErrorDialog";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { RecordDialog, SetupList, num, str, type Form, type SetupField } from "./SetupList";

const scopeText = (s: FieldLogScope) =>
  s === "none" ? "" : s === "all_fields" ? "All Fields" : `Some Fields (${s.some_fields.length})`;
const TABLE_TEXT: Record<string, string> = {
  company_info: "Company Information",
  module_switch: "Modules",
  gl_setup: "General Ledger Setup",
  gl_account: "G/L Account",
  currency: "Currency",
  exchange_rate: "Currency Exchange Rate",
  dimension: "Dimension",
  posting_setup: "General Posting Setup",
  customer: "Customer",
  vendor: "Vendor",
  item: "Item",
  location: "Location",
  bank_account: "Bank Account",
  tax_rule: "WHT Posting Setup",
  vat_posting_setup: "VAT Posting Setup",
  fixed_asset: "Fixed Asset",
  project: "Job",
  bom: "Production BOM",
  routing: "Routing",
  service_contract: "Service Contract",
};
const tableText = (t: string) => TABLE_TEXT[t] ?? label(t);
const SCOPES = [
  { value: "none", text: "" },
  { value: "all_fields", text: "All Fields" },
];

const errorText = (e: unknown) => (e instanceof Error ? e.message : String(e));

function useMembers(book: string) {
  const loaded = useLoad(() => adminApi.members(book), [book]);
  return loaded.data ?? [];
}

function useUserNames(book: string) {
  const members = useMembers(book);
  const byId = new Map(members.map((m) => [m.user_id, m.name]));
  return (id: string | null) => (id === null ? "" : (byId.get(id) ?? id));
}

function useAutoSave<T>(save: (next: T) => Promise<T>) {
  const [rec, setRec] = useState<T | null>(null);
  const [state, setState] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const update = (next: T) => {
    setRec(next);
    setState("saving");
    queue.current = queue.current.then(async () => {
      try {
        setRec(await save(next));
        setState("saved");
        setError(null);
      } catch (e) {
        setState("error");
        setError(errorText(e));
      }
    });
  };
  return { rec, state, error, update };
}

type TableRow = { table: string; insert: FieldLogScope; modify: FieldLogScope; delete: FieldLogScope };

export function ChangeLogSetupPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const loaded = useLoad(() => setupApi.changeLogSetup(book), [book]);
  const members = useMembers(book);
  const auto = useAutoSave<ChangeLogSetup>((next) => setupApi.setChangeLogSetup(book, next));
  const setup = auto.rec ?? loaded.data;
  const [selected, setSelected] = useState<string | null>(null);
  const [editing, setEditing] = useState<TableRow | null>(null);
  const rows: TableRow[] = LOGGABLE_TABLES.map((t) => ({
    table: t,
    ...(setup?.tables[t] ?? { insert: "none", modify: "none", delete: "none" }),
  }));
  const current = rows.find((r) => r.table === selected) ?? rows[0] ?? null;
  const scope = (v: string, old: FieldLogScope): FieldLogScope =>
    v === "keep" ? old : v === "all_fields" ? "all_fields" : "none";
  const choices = (old: FieldLogScope) =>
    typeof old === "object" ? [{ value: "keep", text: scopeText(old) }, ...SCOPES] : SCOPES;
  const value = (old: FieldLogScope) => (typeof old === "object" ? "keep" : old);
  const monitoredCount = Object.values(setup?.monitoring.monitored_fields ?? {}).reduce((n, f) => n + f.length, 0);

  const columns: Column<TableRow>[] = [
    { id: "table", header: "Name", width: 240, render: (r) => tableText(r.table) },
    { id: "ins", header: "Log Insertion", width: 140, render: (r) => scopeText(r.insert) },
    { id: "mod", header: "Log Modification", width: 140, render: (r) => scopeText(r.modify) },
    { id: "del", header: "Log Deletion", width: 140, render: (r) => scopeText(r.delete) },
  ];
  return (
    <CardPage
      caption="Change Log Setup"
      title="Change Log Setup"
      save={auto.state}
      groups={[
        {
          label: "Setup",
          actions: [
            {
              label: "Edit Table",
              icon: <TextBulletListSquareEditRegular />,
              disabled: !current || !setup,
              onClick: () => setEditing(current),
            },
            {
              label: "Retention Policy",
              icon: <ShieldTaskRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/retention-policies`),
            },
            {
              label: "Change Log Entries",
              icon: <HistoryRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/change-log`),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      {auto.error && (
        <MessageBar intent="error">
          <MessageBarBody>{auto.error}</MessageBarBody>
        </MessageBar>
      )}
      {setup && (
        <>
          <FastTab title="General">
            <FieldGrid
              left={
                <SwitchField
                  label="Change Log Activated"
                  checked={setup.activated}
                  onChange={(v) => auto.update({ ...setup, activated: v })}
                />
              }
              right={
                <div>
                  <Text block weight="semibold">
                    IMPORTANT
                  </Text>
                  <Text block>
                    Logging changes slows down saving and makes the book bigger. Pick only the tables and changes you
                    need, leave ledger entries and posted documents out, and prefer a few chosen fields over All
                    Fields.
                  </Text>
                </div>
              }
            />
          </FastTab>
          <FastTab title="Field Monitoring">
            <FieldGrid
              left={
                <>
                  <SwitchField
                    label="Monitor Sensitive Fields"
                    checked={setup.monitoring.enabled}
                    onChange={(v) => auto.update({ ...setup, monitoring: { ...setup.monitoring, enabled: v } })}
                  />
                  <SwitchField
                    label="Notify"
                    checked={setup.monitoring.notify}
                    onChange={(v) => auto.update({ ...setup, monitoring: { ...setup.monitoring, notify: v } })}
                  />
                </>
              }
              right={
                <>
                  <LookupField
                    label="Notification Recipient"
                    options={members.map((m) => ({ id: m.user_id, code: m.name, name: m.email }))}
                    value={setup.monitoring.notify_user}
                    onPick={(id) =>
                      auto.update({ ...setup, monitoring: { ...setup.monitoring, notify_user: String(id) } })
                    }
                    onClear={() => auto.update({ ...setup, monitoring: { ...setup.monitoring, notify_user: null } })}
                  />
                  {/* BACKEND-GAP(missing): the list of a table's fields, so "Some Fields" and monitored fields can be chosen here. */}
                  <TextField label="Monitored Fields" value={String(monitoredCount)} number readOnly />
                </>
              }
            />
          </FastTab>
          <FastTab title="Tables">
            <DataTable
              label="Change Log Setup (Table) List"
              rows={rows}
              columns={columns}
              rowKey={(r) => r.table}
              selectedKey={current?.table ?? null}
              onSelect={(r) => setSelected(r.table)}
              onOpen={(r) => {
                setSelected(r.table);
                setEditing(r);
              }}
            />
          </FastTab>
        </>
      )}
      <RecordDialog
        open={editing !== null}
        title={`Change Log Setup - ${editing ? tableText(editing.table) : ""}`}
        editing={false}
        singleColumn
        initial={editing ? { ins: value(editing.insert), mod: value(editing.modify), del: value(editing.delete) } : {}}
        fields={
          editing
            ? [
                { key: "ins", label: "Log Insertion", kind: "choice", choices: choices(editing.insert) },
                { key: "mod", label: "Log Modification", kind: "choice", choices: choices(editing.modify) },
                { key: "del", label: "Log Deletion", kind: "choice", choices: choices(editing.delete) },
              ]
            : []
        }
        onClose={() => setEditing(null)}
        onSave={async (f) => {
          if (!setup || !editing) return;
          const rule = {
            insert: scope(str(f, "ins"), editing.insert),
            modify: scope(str(f, "mod"), editing.modify),
            delete: scope(str(f, "del"), editing.delete),
          };
          auto.update({ ...setup, tables: { ...setup.tables, [editing.table]: rule } });
          setEditing(null);
        }}
      />
    </CardPage>
  );
}


const CHANGE_LOG_PAGE = 100;

export function ChangeLogEntriesPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const user = useUserNames(book);
  const [monitoring, setMonitoring] = useState(false);
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [cursors, setCursors] = useState<(number | undefined)[]>([undefined]);
  const [selected, setSelected] = useState<number | null>(null);
  const page = cursors.length - 1;
  const query: ChangeLogQuery = {
    table: filters.table || undefined,
    user: filters.user || undefined,
    from: filters.from || undefined,
    to: filters.to || undefined,
    exclude_feature: monitoring ? "change_log" : "monitor_sensitive_fields",
    cursor: cursors[page],
    limit: CHANGE_LOG_PAGE,
  };
  const loaded = useLoad(
    () => setupApi.changeLogPage(book, query),
    [book, query.table, query.user, query.from, query.to, query.exclude_feature, query.cursor],
  );
  const options = useLoad(() => setupApi.changeLogFilters(book), [book]);
  const rows = loaded.data?.items ?? [];
  const total = loaded.data?.total ?? 0;
  const nextCursor = loaded.data?.next_cursor ?? null;
  const current = rows.find((r) => r.entry_no === selected) ?? rows[0] ?? null;
  const restart = () => setCursors([undefined]);
  const filterDefs: FilterDef[] = [
    {
      key: "table",
      label: "Table Caption",
      kind: "choice",
      choices: [{ value: "", text: "" }, ...(options.data?.tables ?? []).map((t) => ({ value: t, text: tableText(t) }))],
    },
    {
      key: "user",
      label: "User ID",
      kind: "choice",
      choices: [{ value: "", text: "" }, ...(options.data?.users ?? []).map((u) => ({ value: u, text: user(u) }))],
    },
    { key: "from", label: "From Date", kind: "date" },
    { key: "to", label: "To Date", kind: "date" },
  ];
  const columns: Column<ChangeLogEntry>[] = [
    { id: "at", header: "Date and Time", ...DATE_TIME_COLUMN, render: (e) => bookDateTime(e.timestamp, book) },
    { id: "user", header: "User ID", width: 110, render: (e) => user(e.user) },
    { id: "table", header: "Table Caption", width: 160, render: (e) => tableText(e.table) },
    { id: "pk", header: "Primary Key", width: 120, render: (e) => e.primary_key },
    { id: "field", header: "Field Caption", width: 130, render: (e) => e.field },
    { id: "type", header: "Type of Change", width: 110, render: (e) => label(e.change) },
    { id: "old", header: "Old Value", width: 150, render: (e) => e.old_value },
    { id: "new", header: "New Value", width: 150, render: (e) => e.new_value },
    ...(monitoring
      ? [
          {
            id: "notif",
            header: "Notification Status",
            width: 140,
            render: (e: ChangeLogEntry) => label(e.notification_status),
          },
        ]
      : []),
    { id: "no", header: "Entry No.", width: 80, align: "end", defaultHidden: true, render: (e) => String(e.entry_no) },
  ];
  const pages = Math.max(1, Math.ceil(total / CHANGE_LOG_PAGE));
  return (
    <ListPage
      caption={monitoring ? "Monitored Field Log Entries" : "Change Log Entries"}
      title={monitoring ? "Monitored Field Log Entries" : "Change Log Entries"}
      filterDefs={filterDefs}
      filters={filters}
      onFiltersChange={(next) => {
        setFilters(next);
        restart();
      }}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      // BACKEND-GAP(missing): Print of the change log entries.
      groups={[
        {
          label: "Process",
          actions: [
            {
              label: "Setup",
              icon: <SettingsRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/change-log-setup`),
            },
            {
              label: "Retention Policy",
              icon: <ShieldTaskRegular />,
              onClick: () => navigate(`/b/${encodeURIComponent(book)}/settings/retention-policies`),
            },
            {
              label: monitoring ? "Show Change Log Entries" : "Show Field Monitoring Entries",
              icon: <FilterRegular />,
              onClick: () => {
                setMonitoring((m) => !m);
                restart();
              },
            },
          ],
        },
      ]}
    >
      <DataTable
        label={monitoring ? "Monitored Field Log Entries" : "Change Log Entries"}
        rows={rows}
        columns={columns}
        rowKey={(e) => e.entry_no}
        selectedKey={current?.entry_no ?? null}
        onSelect={(e) => setSelected(e.entry_no)}
      />
      <Pager
        page={page}
        pages={pages}
        total={total}
        busy={loaded.loading}
        hasNext={nextCursor !== null}
        onPrevious={() => setCursors((c) => (c.length > 1 ? c.slice(0, -1) : c))}
        onNext={() => nextCursor !== null && setCursors((c) => [...c, nextCursor])}
      />
    </ListPage>
  );
}

const usePagerStyles = makeStyles({
  pager: {
    display: "flex",
    alignItems: "center",
    justifyContent: "flex-end",
    columnGap: tokens.spacingHorizontalS,
    paddingTop: tokens.spacingVerticalM,
  },
});

function Pager(props: {
  page: number;
  pages: number;
  total: number;
  busy: boolean;
  hasNext: boolean;
  onPrevious: () => void;
  onNext: () => void;
}) {
  const s = usePagerStyles();
  return (
    <div className={s.pager}>
      <Button size="small" appearance="subtle" icon={<ChevronLeftRegular />} disabled={props.page === 0 || props.busy} onClick={props.onPrevious}>
        Previous
      </Button>
      <Text size={200}>
        Page {props.page + 1} of {props.pages} ({props.total} entries)
      </Text>
      <Button
        size="small"
        appearance="subtle"
        icon={<ChevronRightRegular />}
        iconPosition="after"
        disabled={!props.hasNext || props.busy}
        onClick={props.onNext}
      >
        Next
      </Button>
    </div>
  );
}

const taskText = (t: JobTask) => label(typeof t === "string" ? t : (Object.keys(t)[0] ?? ""));
const jobCaption = (j: JobEntry) => j.caption || taskText(j.task);


const DAYS = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"] as const;
const DAY_NAMES: [string, string][] = [
  ["monday", "Mon"],
  ["tuesday", "Tue"],
  ["wednesday", "Wed"],
  ["thursday", "Thu"],
  ["friday", "Fri"],
  ["saturday", "Sat"],
  ["sunday", "Sun"],
];

const isRecurring = (j: JobEntry) =>
  j.trigger === "after_posting" ||
  j.trigger.scheduled.repeat !== null ||
  Object.values(j.trigger.scheduled.weekdays ?? {}).some(Boolean);

const recurrence = (j: JobEntry) => {
  if (j.trigger === "after_posting") return "After Posting";
  const s = j.trigger.scheduled;
  const at = s.starting_time ? ` at ${s.starting_time.slice(0, 5)}` : "";
  const days = DAY_NAMES.filter(([k]) => s.weekdays?.[k]).map(([, t]) => t);
  const every = s.minutes_between_runs > 0 ? `, every ${s.minutes_between_runs} min` : "";
  if (s.repeat === "daily") return `Daily${at}${every}`;
  if (s.repeat) return `Monthly on day ${s.repeat.monthly.day}${at}`;
  if (days.length > 0) return `${days.join(", ")}${at}${every}`;
  return `Once${at}`;
};

const NEW_JOB_TASKS = [
  "update_rates",
  "fx_valuation",
  "depreciation",
  "adjust_cost",
  "post_inventory_cost",
  "deferral_recognition",
  "backup",
  "purge_logs",
];

const PRIORITIES = ["low", "normal", "high"];
const TIME = /^([01]\d|2[0-3]):[0-5]\d$/;

const sched = (j: JobEntry | null) => (j && j.trigger !== "after_posting" ? j.trigger.scheduled : null);

const settingsOf = (j: JobEntry, patch: Partial<JobSettingsReq> = {}): JobSettingsReq => ({
  priority: j.priority,
  category: j.category,
  max_attempts: j.max_attempts,
  rerun_delay_sec: j.rerun_delay_sec,
  schedule: null,
  ...patch,
});

const jobForm = (j: JobEntry | null): Form => {
  const s = sched(j);
  const form: Form = {
    category: j?.category ?? "",
    priority: j?.priority ?? "normal",
    max_attempts: String(j?.max_attempts ?? 3),
    rerun_delay_sec: String(j?.rerun_delay_sec ?? 60),
    expires: s?.expires?.slice(0, 10) ?? "",
    starting_time: s?.starting_time?.slice(0, 5) ?? "",
    ending_time: s?.ending_time?.slice(0, 5) ?? "",
  };
  for (const d of DAYS) form[d] = s?.weekdays?.[d] === true;
  return form;
};

const time = (f: Form, k: string, caption: string) => {
  const v = str(f, k);
  if (v === "") return null;
  if (!TIME.test(v)) throw new Error(`${caption} must be a time in the form hh:mm, for example 08:00.`);
  return `${v}:00`;
};

const jobSettings = (j: JobEntry, f: Form): JobSettingsReq => {
  const s = sched(j);
  const expires = str(f, "expires");
  return settingsOf(j, {
    priority: str(f, "priority") || "normal",
    category: str(f, "category") || null,
    max_attempts: num(f, "max_attempts") ?? 0,
    rerun_delay_sec: num(f, "rerun_delay_sec") ?? 0,
    schedule: s
      ? {
          monday: f.monday === true,
          tuesday: f.tuesday === true,
          wednesday: f.wednesday === true,
          thursday: f.thursday === true,
          friday: f.friday === true,
          saturday: f.saturday === true,
          sunday: f.sunday === true,
          starting_time: time(f, "starting_time", "Starting Time"),
          ending_time: time(f, "ending_time", "Ending Time"),
          expires: expires === "" ? null : s.expires?.startsWith(expires) ? s.expires : `${expires}T23:59:00`,
        }
      : null,
  });
};

export function JobQueuePage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const only = params.get("id");
  const [n, setN] = useState(0);
  const loaded = useLoad(() => setupApi.jobs(book), [book, n]);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [scheduling, setScheduling] = useState<JobEntry | null>(null);
  const [adding, setAdding] = useState(false);
  const [removing, setRemoving] = useState(false);
  const [showError, setShowError] = useState<ErrorInfo | null>(null);
  const user = useUserNames(book);
  const all = loaded.data ?? [];
  const rows = only === null ? all : all.filter((j) => String(j.id) === only);
  const categories = [...new Set(all.map((j) => j.category).filter((c): c is string => !!c))].sort();
  const run = (f: () => Promise<unknown>, done?: string) =>
    f().then(
      () => {
        setError(null);
        setInfo(done ?? null);
        setN((x) => x + 1);
      },
      (e: unknown) => {
        setInfo(null);
        setError(errorText(e));
      },
    );
  const weekday = (j: JobEntry, d: (typeof DAYS)[number]) => (sched(j)?.weekdays?.[d] ? "Yes" : "No");
  const columns: Column<JobEntry>[] = [
    { id: "status", header: "Status", width: 90, render: (j) => label(j.status) },
    { id: "user", header: "User ID", width: 90, render: (j) => user(j.user) },
    { id: "task", header: "Object Caption to Run", width: 200, render: (j) => jobCaption(j) },
    { id: "desc", header: "Description", width: 240, render: (j) => j.description },
    { id: "cat", header: "Job Queue Category Code", width: 120, render: (j) => j.category ?? "" },
    { id: "prio", header: "Priority", width: 80, render: (j) => label(j.priority) },
    {
      id: "session",
      header: "User Session Started",
      ...DATE_TIME_COLUMN,
      defaultHidden: true,
      render: (j) => bookDateTime(j.session_started, book),
    },
    {
      id: "next",
      header: "Earliest Start Date/Time",
      ...DATE_TIME_COLUMN,
      render: (j) => bookDateTime(sched(j)?.earliest_start, book),
    },
    { id: "scheduled", header: "Scheduled", width: 80, render: (j) => (j.status === "ready" ? "Yes" : "No") },
    { id: "recurring", header: "Recurring Job", width: 90, render: (j) => (isRecurring(j) ? "Yes" : "No") },
    {
      id: "minutes",
      header: "No. of Minutes between Runs",
      width: 110,
      align: "end",
      render: (j) => {
        const m = sched(j)?.minutes_between_runs ?? 0;
        return m > 0 ? String(m) : "";
      },
    },
    ...DAYS.map(
      (d): Column<JobEntry> => ({
        id: d,
        header: `Run on ${label(d)}s`,
        width: 90,
        defaultHidden: true,
        render: (j) => (sched(j) ? weekday(j, d) : ""),
      }),
    ),
    {
      id: "start",
      header: "Starting Time",
      width: 90,
      defaultHidden: true,
      render: (j) => sched(j)?.starting_time?.slice(0, 5) ?? "",
    },
    {
      id: "end",
      header: "Ending Time",
      width: 90,
      defaultHidden: true,
      render: (j) => sched(j)?.ending_time?.slice(0, 5) ?? "",
    },
    {
      id: "expires",
      header: "Expiration Date/Time",
      ...DATE_TIME_COLUMN,
      defaultHidden: true,
      render: (j) => bookDateTime(sched(j)?.expires, book),
    },
    { id: "rec", header: "Recurrence", width: 180, render: (j) => recurrence(j) },
    {
      id: "att",
      header: "No. of Attempts to Run",
      width: 90,
      align: "end",
      render: (j) => `${j.attempts} / ${j.max_attempts}`,
    },
    { id: "rerun", header: "Rerun Delay (sec.)", width: 90, align: "end", defaultHidden: true, render: (j) => String(j.rerun_delay_sec) },
    { id: "err", header: "Error Message", width: 200, render: (j) => j.error_message },
  ];
  const editFields: SetupField[] = [
    {
      key: "category",
      label: "Job Queue Category Code",
      kind: "choice",
      choices: [{ value: "", text: "" }, ...categories.map((c) => ({ value: c, text: c }))],
    },
    { key: "priority", label: "Priority", kind: "choice", choices: PRIORITIES.map((p) => ({ value: p, text: label(p) })) },
    { key: "max_attempts", label: "Maximum No. of Attempts to Run", kind: "integer", required: true },
    {
      key: "rerun_delay_sec",
      label: "Rerun Delay (sec.)",
      kind: "integer",
      required: true,
      info: "How long to wait before trying again after a failed run. At most 3600 seconds.",
    },
    { key: "expires", label: "Expiration Date/Time", kind: "date", when: (f) => f.scheduled === true },
    { key: "starting_time", label: "Starting Time (hh:mm)", when: (f) => f.scheduled === true },
    { key: "ending_time", label: "Ending Time (hh:mm)", when: (f) => f.scheduled === true },
    ...DAYS.map(
      (d): SetupField => ({ key: d, label: `Run on ${label(d)}s`, kind: "bool", when: (f) => f.scheduled === true }),
    ),
  ];
  return (
    <SetupList<JobEntry>
      title="Job Queue Entries"
      rows={rows}
      rowKey={(j) => j.id}
      columns={columns}
      search={(j) => `${j.description} ${jobCaption(j)} ${j.category ?? ""}`}
      fields={editFields}
      toForm={(j) => ({ ...jobForm(j), scheduled: sched(j) !== null })}
      onUpdate={async (j, f) => {
        await setupApi.setJobSettings(book, j.id, jobSettings(j, f));
        setInfo(null);
      }}
      onDelete={(j) => setupApi.deleteJob(book, j.id)}
      deleteText={(j) => `Do you want to delete the job queue entry ${jobCaption(j)}?`}
      notice={
        <>
          {only !== null && (
            <MessageBar intent="info">
              <MessageBarBody>
                {`Showing job queue entry ${only} only. `}
                <Link
                  onClick={() => {
                    params.delete("id");
                    setParams(params);
                  }}
                >
                  Show all entries
                </Link>
              </MessageBarBody>
            </MessageBar>
          )}
          {info && (
            <MessageBar intent="success">
              <MessageBarBody>{info}</MessageBarBody>
            </MessageBar>
          )}
        </>
      }
      groups={(current) => [
        {
          label: "Job Queue",
          actions: [
            {
              label: "New",
              icon: <AddRegular />,
              onClick: () => setAdding(true),
            },
            {
              label: "Set Status to Ready",
              icon: <PlayRegular />,
              disabled: !current || current.status === "ready",
              onClick: () => current && run(() => setupApi.setJobReady(book, current.id, true)),
            },
            {
              label: "Set On Hold",
              icon: <PauseRegular />,
              disabled: !current || current.status === "on_hold",
              onClick: () => current && run(() => setupApi.setJobReady(book, current.id, false)),
            },
            {
              label: "Show Error",
              icon: <ErrorCircleRegular />,
              disabled: !current || current.error_message === "",
              onClick: () =>
                current &&
                setShowError({
                  title: jobCaption(current),
                  message: current.error_message,
                  details: current.error_message,
                }),
            },
            {
              label: "Restart",
              icon: <ArrowClockwiseRegular />,
              disabled: !current || current.status === "in_process",
              onClick: () =>
                current && run(() => setupApi.restartJob(book, current.id), `${jobCaption(current)} was restarted.`),
            },
            {
              label: "Set Priority",
              icon: <TaskListLtrRegular />,
              disabled: !current || current.status === "in_process",
              onClick: () => undefined,
              menu: PRIORITIES.map((p) => ({
                label: label(p),
                disabled: !current || current.priority === p,
                onClick: () =>
                  current && run(() => setupApi.setJobSettings(book, current.id, settingsOf(current, { priority: p }))),
              })),
            },
            {
              label: "Run once (foreground)",
              icon: <PlayRegular />,
              disabled: !current,
              onClick: () => current && run(() => setupApi.runJobNow(book, current.id)),
            },
            {
              label: "Recurrence...",
              icon: <CalendarEditRegular />,
              disabled: !current,
              onClick: () => setScheduling(current),
            },
          ],
        },
        {
          label: "Navigate",
          actions: [
            {
              label: "Log Entries",
              icon: <HistoryRegular />,
              onClick: () =>
                navigate(`/b/${encodeURIComponent(book)}/settings/job-log${current ? `?job=${current.id}` : ""}`),
            },
            {
              label: "Remove Failed Entries",
              icon: <DeleteDismissRegular />,
              disabled: !all.some((j) => j.status === "error" && !isRecurring(j)),
              onClick: () => setRemoving(true),
            },
          ],
        },
      ]}
      // BACKEND-GAP(missing): Job Queue Categories list (create, rename, delete), Timeout, and the task caption in the job log.
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error ?? error}
      extra={
        <>
          <ErrorDialog error={showError} onClose={() => setShowError(null)} />
          <ConfirmDialog
            open={removing}
            title="Remove Failed Entries"
            onYes={() => {
              setRemoving(false);
              setupApi.removeFailedJobs(book).then(
                (r) => {
                  setError(null);
                  setInfo(
                    r.removed.length === 0
                      ? "There were no failed one-time entries to remove."
                      : `Removed ${r.removed.length} failed ${r.removed.length === 1 ? "entry" : "entries"}: ${r.removed
                          .map(jobCaption)
                          .join(", ")}.`,
                  );
                  setN((x) => x + 1);
                },
                (e: unknown) => setError(errorText(e)),
              );
            }}
            onNo={() => setRemoving(false)}
          >
            Do you want to remove all one-time job queue entries that have failed? Recurring entries are kept.
          </ConfirmDialog>
          <RecordDialog
            open={adding}
            title="New - Job Queue Entry"
            editing={false}
            initial={{ task: "update_rates", description: "", freq: "once", day: "1", time: "", ready: false }}
            fields={[
              {
                key: "task",
                label: "Object Caption to Run",
                kind: "choice",
                required: true,
                choices: NEW_JOB_TASKS.map((t) => ({ value: t, text: label(t) })),
              },
              { key: "description", label: "Description" },
              {
                key: "freq",
                label: "Recurrence",
                kind: "choice",
                choices: [
                  { value: "once", text: "Once" },
                  { value: "after_posting", text: "After Posting" },
                  { value: "daily", text: "Daily" },
                  { value: "monthly", text: "Monthly" },
                ],
              },
              { key: "day", label: "Day of Month (1-28)", kind: "integer", when: (f) => f.freq === "monthly" },
              { key: "time", label: "Starting Time (hh:mm)", when: (f) => f.freq !== "after_posting" },
              { key: "ready", label: "Set Status to Ready", kind: "bool" },
            ]}
            onClose={() => setAdding(false)}
            onSave={async (f) => {
              const at = time(f, "time", "Starting Time");
              const freq = str(f, "freq");
              const frequency: JobFrequency | null =
                freq === "once"
                  ? null
                  : freq === "after_posting"
                    ? { frequency: "after_posting" }
                    : freq === "daily"
                      ? { frequency: "daily", time: at }
                      : { frequency: "monthly", day: num(f, "day") ?? 1, time: at };
              await setupApi.createJob(book, {
                task: str(f, "task"),
                description: str(f, "description") || null,
                frequency,
                ready: f.ready === true,
              });
              setAdding(false);
              setN((x) => x + 1);
            }}
          />
          <RecordDialog
            open={scheduling !== null}
            title={`Recurrence - ${scheduling ? jobCaption(scheduling) : ""}`}
            editing={false}
            initial={{
              freq:
                scheduling?.trigger === "after_posting"
                  ? "after_posting"
                  : sched(scheduling)?.repeat === "daily"
                    ? "daily"
                    : "monthly",
              day: (() => {
                const r = sched(scheduling)?.repeat;
                return r && r !== "daily" ? String(r.monthly.day) : "1";
              })(),
              time: sched(scheduling)?.starting_time?.slice(0, 5) ?? "",
            }}
            fields={[
              {
                key: "freq",
                label: "Recurrence",
                kind: "choice",
                choices: [
                  { value: "after_posting", text: "After Posting" },
                  { value: "daily", text: "Daily" },
                  { value: "monthly", text: "Monthly" },
                ],
              },
              { key: "day", label: "Day of Month (1-28)", kind: "integer", when: (f) => f.freq === "monthly" },
              { key: "time", label: "Starting Time (hh:mm)", when: (f) => f.freq !== "after_posting" },
            ]}
            onClose={() => setScheduling(null)}
            onSave={async (f) => {
              if (!scheduling) return;
              const at = time(f, "time", "Starting Time");
              const freq = str(f, "freq");
              const body: JobFrequency =
                freq === "after_posting"
                  ? { frequency: "after_posting" }
                  : freq === "daily"
                    ? { frequency: "daily", time: at }
                    : { frequency: "monthly", day: num(f, "day") ?? 1, time: at };
              await setupApi.setJobSchedule(book, scheduling.id, body);
              setScheduling(null);
              setN((x) => x + 1);
            }}
          />
        </>
      }
    />
  );
}

const duration = (e: JobLogEntry) => {
  if (!e.end) return "";
  const ms = new Date(e.end).getTime() - new Date(e.start).getTime();
  if (!Number.isFinite(ms) || ms < 0) return "";
  if (ms < 1000) return `${ms} milliseconds`;
  const sec = Math.round(ms / 1000);
  if (sec < 60) return `${sec} second${sec === 1 ? "" : "s"}`;
  const min = Math.floor(sec / 60);
  return `${min} minute${min === 1 ? "" : "s"} ${sec % 60} second${sec % 60 === 1 ? "" : "s"}`;
};

export function JobLogPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const job = params.get("job");
  const loaded = useLoad(() => setupApi.jobLog(book), [book]);
  const rows = (loaded.data ?? []).filter((e) => job === null || String(e.job) === job);
  const user = useUserNames(book);
  const [showError, setShowError] = useState<ErrorInfo | null>(null);
  const columns: Column<JobLogEntry>[] = [
    { id: "status", header: "Status", width: 90, render: (e) => label(e.status) },
    { id: "user", header: "User ID", width: 90, render: (e) => user(e.user) },
    { id: "desc", header: "Description", width: 260, render: (e) => e.description },
    { id: "task", header: "Object Caption to Run", width: 170, render: (e) => taskText(e.task) },
    { id: "start", header: "Start Date/Time", ...DATE_TIME_COLUMN, render: (e) => bookDateTime(e.start, book) },
    { id: "dur", header: "Duration", width: 150, render: (e) => duration(e) },
    { id: "end", header: "End Date/Time", ...DATE_TIME_COLUMN, defaultHidden: true, render: (e) => bookDateTime(e.end, book) },
    { id: "id", header: "ID", width: 60, align: "end", render: (e) => String(e.job) },
    { id: "err", header: "Error Message", width: 220, render: (e) => e.error_message },
    { id: "cat", header: "Job Queue Category Code", width: 120, defaultHidden: true, render: (e) => e.category ?? "" },
    { id: "no", header: "Entry No.", width: 80, align: "end", defaultHidden: true, render: (e) => String(e.no) },
  ];
  return (
    <SetupList<JobLogEntry>
      title="Job Queue Log Entries"
      rows={rows}
      rowKey={(e) => e.no}
      columns={columns}
      search={(e) => `${taskText(e.task)} ${e.description} ${e.error_message}`}
      fields={[]}
      toForm={() => ({})}
      notice={
        job !== null && (
          <MessageBar intent="info">
            <MessageBarBody>
              {`Showing log entries of job queue entry ${job} only. `}
              <Link
                onClick={() => {
                  params.delete("job");
                  setParams(params);
                }}
              >
                Show all entries
              </Link>
            </MessageBarBody>
          </MessageBar>
        )
      }
      groups={(current) => [
        {
          label: "Process",
          actions: [
            {
              label: "Show Error Message",
              icon: <ErrorCircleRegular />,
              disabled: !current || current.error_message === "",
              onClick: () =>
                current &&
                setShowError({
                  title: taskText(current.task),
                  message: current.error_message,
                  details: current.error_message,
                }),
            },
            {
              label: "Show Job Queue Entry",
              icon: <TaskListLtrRegular />,
              disabled: !current,
              onClick: () => current && navigate(`/b/${encodeURIComponent(book)}/settings/jobs?id=${current.job}`),
            },
          ],
        },
      ]}
      // BACKEND-GAP(missing): Delete Entries Older Than 7 Days / Delete Entries, Parameter String, Show Error Call Stack, Set Status to Error and Details.
      reload={() => undefined}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
      extra={<ErrorDialog error={showError} onClose={() => setShowError(null)} />}
    />
  );
}

const RETENTION_FIELDS: { key: keyof Omit<RetentionPolicy, "updated_at">; label: string }[] = [
  { key: "change_log_days", label: "Change Log Entries" },
  { key: "job_log_days", label: "Job Queue Log Entries" },
  { key: "sent_email_days", label: "Sent Emails" },
  { key: "notification_days", label: "Notifications" },
];

export function RetentionPoliciesPage() {
  const { book = "" } = useParams();
  const loaded = useLoad(() => setupApi.retention(book), [book]);
  const auto = useAutoSave<RetentionPolicy>((next) =>
    setupApi.setRetention(book, {
      change_log_days: next.change_log_days,
      job_log_days: next.job_log_days,
      sent_email_days: next.sent_email_days,
      notification_days: next.notification_days,
    }),
  );
  const policy = auto.rec ?? loaded.data;
  const [draft, setDraft] = useState<Record<string, string>>({});
  const [invalid, setInvalid] = useState<string | null>(null);
  const shown = (k: (typeof RETENTION_FIELDS)[number]["key"]) =>
    draft[k] ?? (policy?.[k] == null ? "" : String(policy[k]));
  const commit = (k: (typeof RETENTION_FIELDS)[number]["key"], caption: string) => {
    if (!policy || draft[k] === undefined) return;
    const raw = draft[k].trim();
    if (raw !== "" && !/^[1-9]\d*$/.test(raw)) {
      setInvalid(`${caption} must be a whole number of days above zero, or blank to keep entries forever.`);
      return;
    }
    setInvalid(null);
    const days = raw === "" ? null : Number(raw);
    setDraft(({ [k]: _, ...rest }) => rest);
    if (days !== policy[k]) auto.update({ ...policy, [k]: days });
  };
  const field = (f: (typeof RETENTION_FIELDS)[number]) => (
    <TextField
      key={f.key}
      label={`${f.label} (days)`}
      number
      value={shown(f.key)}
      placeholder="Keep forever"
      onChange={(v) => setDraft((d) => ({ ...d, [f.key]: v }))}
      onCommit={() => commit(f.key, f.label)}
    />
  );
  return (
    <CardPage
      caption="Retention Policies"
      title="Retention Policies"
      save={auto.state}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      {(auto.error ?? invalid) && (
        <MessageBar intent="error">
          <MessageBarBody>{invalid ?? auto.error}</MessageBarBody>
        </MessageBar>
      )}
      {policy && (
        <FastTab title="Retention Periods">
          <Text block>
            Entries older than the number of days are deleted by the Purge Expired Logs job queue entry. Leave a field
            blank to keep those entries forever.
          </Text>
          <FieldGrid left={<>{RETENTION_FIELDS.slice(0, 2).map(field)}</>} right={<>{RETENTION_FIELDS.slice(2).map(field)}</>} />
        </FastTab>
      )}
    </CardPage>
  );
}
