import { useMemo, useState } from "react";
import { useParams } from "react-router-dom";
import {
  Badge,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  DismissRegular,
  EyeRegular,
  FastForwardRegular,
  PlayRegular,
} from "@fluentui/react-icons";
import { glApi } from "../../api/gl";
import { ACCT_CLASSES, accountOptions as filterAccountOptions } from "../../lib/accountFilter";
import {
  glAdvancedApi,
  type DeferralCalcMethod,
  type DeferralScheduleView,
  type DeferralStartDate,
  type DeferralTemplate,
} from "../../api/glAdvanced";
import { amount, money, date, label } from "../../lib/format";
import { today, yearStart } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import { SetupList, num, str, type Form } from "../settings/SetupList";

const useStyles = makeStyles({
  bar: { marginBottom: tokens.spacingVerticalM },
  body: { display: "flex", flexDirection: "column", rowGap: tokens.spacingVerticalM },
});

const CALC_METHODS: { value: DeferralCalcMethod; text: string }[] = [
  { value: "straight_line", text: "Straight-Line" },
  { value: "equal_per_period", text: "Equal per Period" },
  { value: "days_per_period", text: "Days per Period" },
  { value: "user_defined", text: "User-Defined" },
];

const START_DATES: { value: DeferralStartDate; text: string }[] = [
  { value: "posting_date", text: "Posting Date" },
  { value: "beginning_of_period", text: "Beginning of Period" },
  { value: "end_of_period", text: "End of Period" },
  { value: "beginning_of_next_period", text: "Beginning of Next Period" },
  { value: "beginning_of_next_calendar_year", text: "Beginning of Next Calendar Year" },
];

export function DeferralTemplatesPage() {
  const { book = "" } = useParams();
  const [n, setN] = useState(0);
  const loaded = useLoad(
    () => Promise.all([glAdvancedApi.deferralTemplates(book), glApi.accounts(book)]),
    [book, n],
  );
  const [templates, accounts] = loaded.data ?? [[], []];
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const accountOptions = useMemo(
    () => filterAccountOptions(accounts, { classes: ACCT_CLASSES.assetOrLiability }),
    [accounts],
  );
  const acctLabel = (id: number) => {
    const a = accountById.get(id);
    return a ? `${a.code} · ${a.name}` : String(id);
  };

  const columns: Column<DeferralTemplate>[] = [
    { id: "code", header: "Deferral Code", width: 120, render: (r) => r.code },
    { id: "desc", header: "Description", width: 220, render: (r) => r.description },
    { id: "acct", header: "Deferral Account", width: 210, render: (r) => acctLabel(r.deferral_account) },
    { id: "pct", header: "Deferral %", width: 95, align: "end", render: (r) => `${r.deferral_pct}%` },
    { id: "method", header: "Calc. Method", width: 140, render: (r) => label(r.calc_method) },
    { id: "start", header: "Start Date", width: 170, render: (r) => label(r.start_date) },
    { id: "periods", header: "No. of Periods", width: 110, align: "end", render: (r) => String(r.no_of_periods) },
    { id: "pdesc", header: "Period Description", width: 180, render: (r) => r.period_description },
  ];

  const save = async (f: Form) => {
    const acctId = num(f, "deferral_account");
    const acct = acctId ? accountById.get(acctId) : undefined;
    if (!acct) throw new Error("Choose a deferral G/L account.");
    await glAdvancedApi.upsertDeferralTemplate(book, {
      code: str(f, "code").toUpperCase(),
      description: str(f, "description"),
      deferral_account_code: acct.code,
      deferral_pct: str(f, "deferral_pct") || "100",
      calc_method: (str(f, "calc_method") || "straight_line") as DeferralCalcMethod,
      start_date: (str(f, "start_date") || "posting_date") as DeferralStartDate,
      no_of_periods: num(f, "no_of_periods") ?? 12,
      period_description: str(f, "period_description") || "Deferral %4/%5",
    });
  };

  return (
    <SetupList<DeferralTemplate>
      title="Deferral Templates"
      rows={templates}
      rowKey={(r) => r.code}
      columns={columns}
      search={(r) => `${r.code} ${r.description}`}
      fields={[
        { key: "code", label: "Deferral Code", required: true, createOnly: true },
        { key: "description", label: "Description", required: true },
        { key: "deferral_account", label: "Deferral Account", kind: "lookup", options: accountOptions, required: true },
        { key: "deferral_pct", label: "Deferral %", kind: "decimal", required: true },
        { key: "calc_method", label: "Calc. Method", kind: "choice", choices: CALC_METHODS, required: true },
        { key: "start_date", label: "Start Date", kind: "choice", choices: START_DATES, required: true },
        { key: "no_of_periods", label: "No. of Periods", kind: "integer", required: true },
        { key: "period_description", label: "Period Description", required: true },
      ]}
      toForm={(r) =>
        r
          ? {
              code: r.code,
              description: r.description,
              deferral_account: r.deferral_account,
              deferral_pct: r.deferral_pct,
              calc_method: r.calc_method,
              start_date: r.start_date,
              no_of_periods: String(r.no_of_periods),
              period_description: r.period_description,
            }
          : {
              code: "",
              description: "",
              deferral_account: null,
              deferral_pct: "100",
              calc_method: "straight_line",
              start_date: "beginning_of_period",
              no_of_periods: "12",
              period_description: "Deferral %4/%5",
            }
      }
      onCreate={save}
      onUpdate={(_, f) => save(f)}
      onDelete={(r) => glAdvancedApi.deleteDeferralTemplate(book, r.code)}
      reload={() => setN((x) => x + 1)}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

export function DeferralSchedulesPage() {
  const s = useStyles();
  const { book = "" } = useParams();
  const [from, setFrom] = useState(() => yearStart(today()));
  const [to, setTo] = useState(() => `${today().slice(0, 4)}-12-31`);
  const [tick, setTick] = useState(0);
  const [selected, setSelected] = useState<number | null>(null);
  const [detail, setDetail] = useState<DeferralScheduleView | null>(null);
  const [dialog, setDialog] = useState<"recognise" | "accelerate" | "cancel" | null>(null);
  const [actionDate, setActionDate] = useState(today());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const loaded = useLoad(
    () => Promise.all([glAdvancedApi.deferralSchedules(book, from, to), glApi.accounts(book)]),
    [book, from, to, tick],
  );
  const [schedules, accounts] = loaded.data ?? [[], []];
  const accountById = useMemo(() => new Map(accounts.map((a) => [a.id, a])), [accounts]);
  const acctLabel = (id: number) => {
    const a = accountById.get(id);
    return a ? `${a.code} · ${a.name}` : String(id);
  };
  const current = schedules.find((x) => x.id === selected) ?? schedules[0] ?? null;

  const openDetail = async (row: DeferralScheduleView) => {
    setBusy(true);
    setError(null);
    try {
      setDetail(await glAdvancedApi.deferralSchedule(book, row.id));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  const runAction = async (fn: () => Promise<string>) => {
    setBusy(true);
    setError(null);
    setInfo(null);
    try {
      setInfo(await fn());
      setDialog(null);
      setTick((t) => t + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setDialog(null);
    } finally {
      setBusy(false);
    }
  };

  const columns: Column<DeferralScheduleView>[] = [
    { id: "id", header: "Schedule No.", width: 100, align: "end", render: (r) => String(r.id) },
    { id: "doc", header: "Document No.", width: 130, render: (r) => r.header?.document_no ?? "" },
    { id: "tpl", header: "Deferral Code", width: 110, render: (r) => r.template },
    { id: "start", header: "Start Date", width: 105, render: (r) => date(r.start_date) },
    { id: "periods", header: "Periods", width: 80, align: "end", render: (r) => String(r.no_of_periods) },
    { id: "target", header: "Target Account", width: 200, render: (r) => acctLabel(r.target) },
    { id: "def", header: "Deferral Account", width: 200, render: (r) => acctLabel(r.deferral_account) },
    { id: "amt", header: "Amount to Defer", width: 130, align: "end", render: (r) => amount(r.amount_to_defer) },
    {
      id: "status",
      header: "Status",
      width: 100,
      render: (r) => (
        <Badge appearance="tint" color={scheduleStatus(r) === "Active" ? "brand" : scheduleStatus(r) === "Completed" ? "success" : "subtle"}>
          {scheduleStatus(r)}
        </Badge>
      ),
    },
  ];

  return (
    <>
      <ListPage
        caption="Deferral Schedules"
        title="Deferral Schedules"
        quick={[
          { label: "View Schedule", icon: <EyeRegular />, disabled: !current || busy, onClick: () => current && void openDetail(current) },
        ]}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Recognise Due...",
                icon: <PlayRegular />,
                disabled: busy,
                onClick: () => {
                  setActionDate(today());
                  setDialog("recognise");
                },
              },
              {
                label: "Accelerate...",
                icon: <FastForwardRegular />,
                disabled: !current || scheduleStatus(current) !== "Active" || busy,
                onClick: () => {
                  setActionDate(today());
                  setDialog("accelerate");
                },
              },
              {
                label: "Cancel Schedule",
                icon: <DismissRegular />,
                disabled: !current || scheduleStatus(current) !== "Active" || busy,
                onClick: () => setDialog("cancel"),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        <div className={s.bar}>
          <FieldGrid
            left={<TextField label="Starting From" type="date" value={from} onChange={setFrom} />}
            right={<TextField label="Starting To" type="date" value={to} onChange={setTo} />}
          />
        </div>
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {info && (
          <MessageBar intent="success">
            <MessageBarBody>{info}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Deferral Schedules"
          rows={schedules}
          columns={columns}
          rowKey={(r) => r.id}
          selectedKey={current?.id ?? null}
          onSelect={(r) => setSelected(r.id)}
        />
      </ListPage>

      <ConfirmDialog
        open={dialog === "recognise"}
        title="Recognise Due Deferrals"
        busy={busy}
        yesLabel="Recognise"
        noLabel="Cancel"
        canConfirm={actionDate !== ""}
        onYes={() =>
          void runAction(async () => {
            const res = await glAdvancedApi.recogniseDeferrals(book, actionDate);
            return `Recognised ${res.transactions.length} deferral transaction(s) through ${date(actionDate)}.`;
          })
        }
        onNo={() => setDialog(null)}
      >
        <div className={s.body}>
          <Text>Post all pending deferral periods dated on or before:</Text>
          <TextField label="As of Date" type="date" value={actionDate} onChange={setActionDate} />
        </div>
      </ConfirmDialog>

      <ConfirmDialog
        open={dialog === "accelerate"}
        title="Accelerate Deferral Schedule"
        busy={busy}
        yesLabel="Accelerate"
        noLabel="Cancel"
        canConfirm={actionDate !== ""}
        onYes={() =>
          current &&
          void runAction(async () => {
            const res = await glAdvancedApi.accelerateDeferral(book, current.id, actionDate);
            return `Accelerated schedule #${current.id} (${res.transactions.length} transaction(s) posted).`;
          })
        }
        onNo={() => setDialog(null)}
      >
        <div className={s.body}>
          <Text>Recognise all remaining unposted periods of schedule #{current?.id} on:</Text>
          <TextField label="Posting Date" type="date" value={actionDate} onChange={setActionDate} />
        </div>
      </ConfirmDialog>

      <ConfirmDialog
        open={dialog === "cancel"}
        title="Cancel Deferral Schedule"
        busy={busy}
        onYes={() =>
          current &&
          void runAction(async () => {
            const res = await glAdvancedApi.cancelDeferral(book, current.id);
            return `Cancelled schedule #${current.id}. Remaining balance on deferral account: ${amount(res.remaining)}.`;
          })
        }
        onNo={() => setDialog(null)}
      >
        Cancel remaining periods of deferral schedule #{current?.id}?
      </ConfirmDialog>

      <ConfirmDialog
        open={detail !== null}
        wide
        title={detail ? `Deferral Schedule #${detail.id} — ${detail.template}` : "Deferral Schedule"}
        yesLabel="Close"
        noLabel="Cancel"
        onYes={() => setDetail(null)}
        onNo={() => setDetail(null)}
      >
        {detail && (
          <div className={s.body}>
            <FieldGrid
              left={
                <>
                  <TextField label="Document No." value={detail.header?.document_no ?? ""} readOnly />
                  <TextField label="Target Account" value={acctLabel(detail.target)} readOnly />
                </>
              }
              right={
                <>
                  <TextField label="Amount to Defer" value={money(detail.amount_to_defer, detail.currency)} readOnly number />
                  <TextField label="Deferral Account" value={acctLabel(detail.deferral_account)} readOnly />
                </>
              }
            />
            <DataTable
              label="Period Schedule"
              rows={(detail.lines ?? []).map((l, idx) => ({ ...l, _k: idx }))}
              rowKey={(l) => l._k}
              columns={[
                { id: "date", header: "Posting Date", width: 110, render: (l) => date(l.date) },
                { id: "desc", header: "Description", width: 240, render: (l) => l.description },
                { id: "amt", header: "Amount", width: 130, align: "end", render: (l) => amount(l.amount) },
                {
                  id: "state",
                  header: "Status",
                  width: 110,
                  render: (l) => (
                    <Badge appearance="tint" color={l.state.state === "recognised" ? "success" : l.state.state === "cancelled" ? "subtle" : "warning"}>
                      {l.state.state === "recognised" ? "Recognised" : l.state.state === "cancelled" ? "Cancelled" : "Pending"}
                    </Badge>
                  ),
                },
              ]}
            />
          </div>
        )}
      </ConfirmDialog>
    </>
  );
}

function scheduleStatus(r: DeferralScheduleView): "Active" | "Completed" | "Cancelled" {
  if (r.lines.some((l) => l.state.state === "pending")) return "Active";
  return r.lines.some((l) => l.state.state === "cancelled") ? "Cancelled" : "Completed";
}
