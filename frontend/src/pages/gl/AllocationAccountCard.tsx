import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Button, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  CalculatorRegular,
  DeleteRegular,
  FilterRegular,
  TagMultipleRegular,
} from "@fluentui/react-icons";
import { bankApi, type BankAccount } from "../../api/bank";
import { glApi, type Dimension, type GlAccount } from "../../api/gl";
import {
  glAdvancedApi,
  type AllocatedLine,
  type AllocationAccount,
  type AllocationAccountReq,
  type AllocationBreakdown,
  type AllocationDestination,
  type CalculationPeriod,
  type StatisticalAccount,
} from "../../api/glAdvanced";
import { ACCOUNT_LOOKUP_HEADERS, accountOptions, withAccountColumns } from "../../lib/accountFilter";
import { percentOf, sumDecimals, isDecimal } from "../../lib/decimal";
import { SAVE_DELAY_MS } from "../../lib/autosave";
import { amount } from "../../lib/format";
import { withTrailingBlank } from "../../lib/lineKeys";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellChoice, CellLink, CellLookup, CellText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, LookupField, TextField } from "../../templates/parts/Field";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import type { SaveState } from "../../templates/parts/PageHeader";


const useStyles = makeStyles({
  err: { whiteSpace: "normal", overflowWrap: "anywhere" },
});

export const PERIODS: { value: CalculationPeriod; text: string }[] = [
  { value: "balance_at_date", text: "Balance at Date" },
  { value: "fiscal_year", text: "Fiscal Year" },
  { value: "week", text: "Week" },
  { value: "last_week", text: "Last Week" },
  { value: "month", text: "Month" },
  { value: "last_month", text: "Last Month" },
  { value: "quarter", text: "Quarter" },
  { value: "last_quarter", text: "Last quarter" },
  { value: "year", text: "Year" },
  { value: "last_year", text: "Last Year" },
  { value: "month_of_last_year", text: "Month of Last Year" },
  { value: "period", text: "Period" },
  { value: "last_period", text: "Last Period" },
  { value: "period_of_last_year", text: "Period of Last Year" },
  { value: "last_fiscal_year", text: "Last Fiscal Year" },
];

type DestKind = "gl_account" | "bank_account" | "inherit_from_parent";
type BreakKind = "gl_account" | "bank_account" | "statistical";
type Pair = [string, string];
type Method = "fixed" | "variable";

const DEST_TYPES: { value: DestKind; text: string }[] = [
  { value: "gl_account", text: "G/L Account" },
  { value: "bank_account", text: "Bank Account" },
  { value: "inherit_from_parent", text: "Inherit from Parent" },
];

const BREAK_TYPES: { value: BreakKind; text: string }[] = [
  { value: "gl_account", text: "G/L Account" },
  { value: "bank_account", text: "Bank Account" },
  { value: "statistical", text: "Statistical Account" },
];

interface DistLine {
  key: number;
  destKind: DestKind;
  dest: number | null;
  share: string;
  breakKind: BreakKind;
  breakdown: number | string | null;
  period: CalculationPeriod;
  dimensions: Pair[];
  filters: Pair[];
}

interface Draft {
  no: string;
  name: string;
  method: Method;
  lines: DistLine[];
}

// BACKEND-GAP(field): allocation bank destinations and breakdowns come back as BANK#<id>, not the bank code.
export function bankIdOf(ref: string, banks: BankAccount[]): number | null {
  const m = /^BANK#(\d+)$/.exec(ref);
  if (m) return Number(m[1]);
  return banks.find((b) => b.code === ref)?.id ?? null;
}

export function destinationText(d: AllocationDestination, accounts: GlAccount[], banks: BankAccount[]) {
  if (d === "inherit_from_parent") return { no: "", name: "Inherit from Parent" };
  if ("gl_account" in d) {
    const a = accounts.find((x) => x.id === d.gl_account);
    return { no: a?.code ?? `#${d.gl_account}`, name: a?.name ?? "" };
  }
  const id = bankIdOf(d.bank_account, banks);
  const b = banks.find((x) => x.id === id);
  return { no: b?.code ?? d.bank_account, name: b?.name ?? "" };
}

export function pairsText(pairs: Pair[]): string {
  return pairs.map(([d, v]) => `${d}: ${v}`).join(", ");
}

const blankLine = (key: number): DistLine => ({
  key,
  destKind: "gl_account",
  dest: null,
  share: "",
  breakKind: "gl_account",
  breakdown: null,
  period: "balance_at_date",
  dimensions: [],
  filters: [],
});

const isBlank = (l: DistLine) =>
  l.destKind === "gl_account" &&
  l.dest === null &&
  l.share.trim() === "" &&
  l.breakdown === null &&
  l.dimensions.length === 0 &&
  l.filters.length === 0;

function destOf(d: AllocationDestination, banks: BankAccount[]): Pick<DistLine, "destKind" | "dest"> {
  if (d === "inherit_from_parent") return { destKind: "inherit_from_parent", dest: null };
  if ("gl_account" in d) return { destKind: "gl_account", dest: d.gl_account };
  return { destKind: "bank_account", dest: bankIdOf(d.bank_account, banks) };
}

function breakOf(b: AllocationBreakdown, banks: BankAccount[]): Pick<DistLine, "breakKind" | "breakdown"> {
  if ("gl_account" in b) return { breakKind: "gl_account", breakdown: b.gl_account };
  if ("bank_account" in b) return { breakKind: "bank_account", breakdown: bankIdOf(b.bank_account, banks) };
  return { breakKind: "statistical", breakdown: b.statistical };
}

function toDraft(a: AllocationAccount, banks: BankAccount[]): Draft {
  if ("fixed" in a.distribution) {
    return {
      no: a.no,
      name: a.name,
      method: "fixed",
      lines: a.distribution.fixed.map((l, i) => ({
        ...blankLine(i + 1),
        ...destOf(l.destination, banks),
        share: l.share,
        dimensions: l.dimensions,
      })),
    };
  }
  return {
    no: a.no,
    name: a.name,
    method: "variable",
    lines: a.distribution.variable.map((l, i) => ({
      ...blankLine(i + 1),
      ...destOf(l.destination, banks),
      ...breakOf(l.breakdown, banks),
      period: l.period,
      dimensions: l.dimensions,
      filters: l.filters,
    })),
  };
}

function lineComplete(l: DistLine, method: Method): boolean {
  const dest = l.destKind === "inherit_from_parent" || l.dest !== null;
  if (method === "fixed") return dest && isDecimal(l.share);
  return dest && l.breakdown !== null && l.breakdown !== "";
}

function toReq(d: Draft, accounts: GlAccount[]): AllocationAccountReq {
  const code = (id: number | string | null) => accounts.find((a) => a.id === id)?.code ?? "";
  const lines = d.lines.filter((l) => lineComplete(l, d.method));
  const destination = (l: DistLine) =>
    l.destKind === "inherit_from_parent"
      ? ("inherit_from_parent" as const)
      : l.destKind === "bank_account"
        ? { bank_account: Number(l.dest) }
        : { gl_account: code(l.dest) };
  if (d.method === "fixed") {
    return {
      no: d.no.trim().toUpperCase(),
      name: d.name.trim(),
      distribution: {
        fixed: lines.map((l) => ({ destination: destination(l), dimensions: l.dimensions, share: l.share.trim() })),
      },
    };
  }
  return {
    no: d.no.trim().toUpperCase(),
    name: d.name.trim(),
    distribution: {
      variable: lines.map((l) => ({
        destination: destination(l),
        dimensions: l.dimensions,
        breakdown:
          l.breakKind === "statistical"
            ? { statistical: String(l.breakdown) }
            : l.breakKind === "bank_account"
              ? { bank_account: Number(l.breakdown) }
              : { gl_account: code(l.breakdown) },
        period: l.period,
        filters: l.filters,
      })),
    },
  };
}

export function AllocationAccountCardPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const listPath = `/b/${encodeURIComponent(book)}/gl/allocation-accounts`;
  const loaded = useLoad(
    () =>
      Promise.all([
        glAdvancedApi.allocationAccounts(book),
        glApi.accounts(book),
        bankApi.accounts(book),
        glApi.dimensions(book),
        glAdvancedApi.statisticalAccounts(book),
      ]),
    [book],
  );
  const [allocs, accounts, banks, dims, stats] = loaded.data ?? [[], [], [], [], []];
  const runner = useRunAction();

  const [rec, setRec] = useState<Draft | null>(null);
  const [savedNo, setSavedNo] = useState<string | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const [pairsEdit, setPairsEdit] = useState<{ key: number; field: "dimensions" | "filters" } | null>(null);
  const [testing, setTesting] = useState<AllocationAccount | null>(null);
  const [deleting, setDeleting] = useState(false);
  const latest = useRef<Draft | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const timer = useRef<number | undefined>(undefined);
  const pending = useRef(false);
  const left = useRef(false);
  const flushOnLeave = useRef<() => void>(() => undefined);
  useEffect(
    () => () => {
      window.clearTimeout(timer.current);
      left.current = true;
      if (pending.current) flushOnLeave.current();
    },
    [],
  );

  const found = no ? (allocs.find((a) => a.no === no) ?? null) : null;
  const isNew = !no && savedNo === null;
  const shown: Draft | null =
    rec ?? (found ? toDraft(found, banks) : !no ? { no: "", name: "", method: "fixed", lines: [] } : null);

  const glOptions = useMemo(
    () => withAccountColumns(accountOptions(accounts), accounts),
    [accounts],
  );
  const bankOptions = useMemo(
    () => banks.filter((b) => !b.blocked).map((b) => ({ id: b.id, code: b.code, name: b.name })),
    [banks],
  );
  const statOptions = useMemo(
    () => stats.filter((x: StatisticalAccount) => !x.blocked).map((x) => ({ id: x.no, code: x.no, name: x.name })),
    [stats],
  );

  const runSave = () => {
    pending.current = false;
    queue.current = queue.current.then(async () => {
      const d = latest.current;
      if (!d) return;
      const ready = d.no.trim() !== "" && d.name.trim() !== "" && d.lines.some((l) => lineComplete(l, d.method));
      if (!ready) {
        setSave("saved");
        return;
      }
      try {
        const out = await glAdvancedApi.upsertAllocationAccount(book, toReq(d, accounts));
        setError(null);
        if (latest.current === d) setSave("saved");
        if (!no && savedNo === null && !left.current) {
          setSavedNo(out.no);
          navigate(`${listPath}/${encodeURIComponent(out.no)}`, { replace: true });
        }
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      }
    });
  };

  const schedule = () => {
    setSave("saving");
    window.clearTimeout(timer.current);
    pending.current = true;
    flushOnLeave.current = runSave;
    timer.current = window.setTimeout(runSave, SAVE_DELAY_MS);
  };

  const update = (next: Draft, autosave = true) => {
    setRec(next);
    latest.current = next;
    if (autosave) schedule();
  };

  if (!shown) {
    return (
      <DocumentPage
        caption="Allocation Account"
        title=""
        loading={loaded.loading}
        error={loaded.error ?? (loaded.data ? `Allocation account ${no} does not exist.` : null)}
        header={null}
        lines={null}
      />
    );
  }

  const rows = withTrailingBlank(shown.lines, isBlank, (ls) => blankLine(Math.max(0, ...ls.map((l) => l.key)) + 1));
  const setLine = (key: number, patch: Partial<DistLine>) => {
    const exists = shown.lines.some((l) => l.key === key);
    const lines = exists
      ? shown.lines.map((l) => (l.key === key ? { ...l, ...patch } : l))
      : [...shown.lines, { ...blankLine(key), ...patch }];
    update({ ...shown, lines });
  };
  const current = shown.lines.find((l) => l.key === selected) ?? null;
  const fixed = shown.method === "fixed";
  const totalShare = sumDecimals(
    shown.lines.filter((l) => isDecimal(l.share)).map((l) => l.share.trim()),
  );
  const incomplete = shown.lines.filter((l) => !isBlank(l) && !lineComplete(l, shown.method)).length;

  const accountNoCell = (
    label: string,
    kind: DestKind | BreakKind,
    value: number | string | null,
    onPick: (id: number | string) => void,
  ) => {
    if (kind === "inherit_from_parent") return null;
    if (kind === "bank_account")
      return (
        <CellLookup label={label} options={bankOptions} listTitle="Bank Accounts" value={value} onPick={onPick} />
      );
    if (kind === "statistical")
      return (
        <CellLookup
          label={label}
          options={statOptions}
          listTitle="Statistical Accounts"
          value={value}
          onPick={onPick}
        />
      );
    return (
      <CellLookup
        label={label}
        options={glOptions}
        headers={ACCOUNT_LOOKUP_HEADERS}
        listTitle="G/L Accounts"
        value={value}
        onPick={onPick}
      />
    );
  };

  const nameOf = (kind: DestKind | BreakKind, value: number | string | null) => {
    if (value === null) return "";
    if (kind === "gl_account") return accounts.find((a) => a.id === value)?.name ?? "";
    if (kind === "bank_account") return banks.find((b) => b.id === value)?.name ?? "";
    if (kind === "statistical") return stats.find((x) => x.no === value)?.name ?? "";
    return "";
  };

  const pairsCell = (l: DistLine, field: "dimensions" | "filters") => (
    <CellLink
      onClick={() => {
        setSelected(l.key);
        setPairsEdit({ key: l.key, field });
      }}
    >
      {l[field].length > 0 ? pairsText(l[field]) : "..."}
    </CellLink>
  );

  const columns: LineColumn<DistLine>[] = [
    {
      id: "destType",
      header: "Destination Account Type",
      width: 130,
      render: (l) => (
        <CellChoice
          label="Destination Account Type"
          value={l.destKind}
          choices={DEST_TYPES}
          onChange={(v) => setLine(l.key, { destKind: v as DestKind, dest: null })}
          onFocus={() => setSelected(l.key)}
        />
      ),
    },
    {
      id: "destNo",
      header: "Destination Account Number",
      width: 110,
      render: (l) =>
        accountNoCell("Destination Account Number", l.destKind, l.dest, (id) => setLine(l.key, { dest: Number(id) })),
    },
    {
      id: "destName",
      header: "Destination Account Name",
      width: 140,
      render: (l) => (l.destKind === "inherit_from_parent" ? "" : nameOf(l.destKind, l.dest)),
    },
    ...(fixed
      ? [
          {
            id: "share",
            header: "Share",
            width: 100,
            align: "end" as const,
            render: (l: DistLine) => (
              <CellText
                label="Share"
                number
                value={l.share}
                invalid={l.share.trim() !== "" && !isDecimal(l.share)}
                onChange={(v) => setLine(l.key, { share: v })}
                onFocus={() => setSelected(l.key)}
              />
            ),
          },
          {
            id: "pct",
            header: "Percent",
            width: 90,
            align: "end" as const,
            render: (l: DistLine) =>
              isDecimal(l.share) && shown.lines.some((x) => x.key === l.key)
                ? percentOf(l.share.trim(), totalShare)
                : "",
          },
        ]
      : [
          {
            id: "breakType",
            header: "Breakdown Account Type",
            width: 130,
            render: (l: DistLine) => (
              <CellChoice
                label="Breakdown Account Type"
                value={l.breakKind}
                choices={BREAK_TYPES}
                onChange={(v) => setLine(l.key, { breakKind: v as BreakKind, breakdown: null })}
                onFocus={() => setSelected(l.key)}
              />
            ),
          },
          {
            id: "breakNo",
            header: "Breakdown Account Number",
            width: 110,
            render: (l: DistLine) =>
              accountNoCell("Breakdown Account Number", l.breakKind, l.breakdown, (id) =>
                setLine(l.key, { breakdown: l.breakKind === "statistical" ? String(id) : Number(id) }),
              ),
          },
          {
            id: "breakName",
            header: "Breakdown Account Name",
            width: 140,
            render: (l: DistLine) => nameOf(l.breakKind, l.breakdown),
          },
          {
            id: "period",
            header: "Calculation Period",
            width: 130,
            render: (l: DistLine) => (
              <CellChoice
                label="Calculation Period"
                value={l.period}
                choices={PERIODS}
                onChange={(v) => setLine(l.key, { period: v as CalculationPeriod })}
                onFocus={() => setSelected(l.key)}
              />
            ),
          },
          {
            id: "filters",
            header: "Breakdown Account Balance Filters",
            width: 150,
            render: (l: DistLine) => pairsCell(l, "filters"),
          },
        ]),
    { id: "dims", header: "Dimensions", width: 140, render: (l) => pairsCell(l, "dimensions") },
  ];

  const testAllocation = () =>
    setTesting({ no: shown.no.trim().toUpperCase(), name: shown.name, distribution: { fixed: [] } });
  const testDisabled = isNew || save !== "saved";

  const editingLine = pairsEdit ? (shown.lines.find((l) => l.key === pairsEdit.key) ?? blankLine(pairsEdit.key)) : null;

  return (
    <>
      <DocumentPage
        caption="Allocation Account"
        title={isNew ? "New" : `${shown.no} · ${shown.name}`}
        save={isNew ? undefined : save}
        headerIcons={[
          {
            label: "New",
            icon: <AddRegular />,
            onClick: () => {
              setRec(null);
              latest.current = null;
              setSavedNo(null);
              setError(null);
              navigate(`${listPath}/new`);
            },
          },
          { label: "Delete", icon: <DeleteRegular />, disabled: isNew || runner.busy, onClick: () => setDeleting(true) },
        ]}
        groups={[
          {
            label: "Home",
            actions: [{ label: "Test Allocation", icon: <CalculatorRegular />, disabled: testDisabled, onClick: testAllocation }],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody className={s.err}>{error}</MessageBarBody>
              </MessageBar>
            )}
            {incomplete > 0 && (
              <MessageBar intent="warning">
                <MessageBarBody className={s.err}>
                  {fixed
                    ? "Lines without a destination account or share are not saved yet."
                    : "Lines without a destination account or breakdown account are not saved yet."}
                </MessageBarBody>
              </MessageBar>
            )}
            {isNew && (
              <MessageBar intent="info">
                <MessageBarBody className={s.err}>
                  The allocation account is saved once No., Name and one complete line are filled in.
                </MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General" summary={[shown.method === "fixed" ? "Fixed" : "Variable"]}>
              <FieldGrid
                left={
                  <>
                    <TextField
                      label="No."
                      required
                      value={shown.no}
                      readOnly={!isNew}
                      onChange={(v) => update({ ...shown, no: v.toUpperCase() }, false)}
                      onCommit={schedule}
                    />
                    <TextField label="Name" required value={shown.name} onChange={(v) => update({ ...shown, name: v })} />
                  </>
                }
                right={
                  <>
                    <ChoiceField
                      label="Account Type"
                      value={shown.method}
                      choices={[
                        { value: "fixed", text: "Fixed" },
                        { value: "variable", text: "Variable" },
                      ]}
                      onChange={(v) => update({ ...shown, method: v as Method })}
                    />
                    {/* BACKEND-GAP(field): Split Document Lines (Split Amount / Split Quantity) is not on the allocation account. */}
                    <TextField label="Split Document Lines" value="Split Amount" readOnly title="Not available yet" />
                  </>
                }
              />
            </FastTab>
          </>
        }
        linesTitle={fixed ? "Fixed Account Distribution" : "Variable Account Distribution"}
        lineActions={[
          {
            label: "Manage",
            actions: [
              {
                label: "Delete Line",
                icon: <DeleteRegular />,
                disabled: !current,
                onClick: () => {
                  if (!current) return;
                  update({ ...shown, lines: shown.lines.filter((l) => l.key !== current.key) });
                  setSelected(null);
                },
              },
            ],
          },
          {
            label: "Line",
            actions: [
              {
                label: "Dimensions",
                icon: <TagMultipleRegular />,
                disabled: !current,
                onClick: () => current && setPairsEdit({ key: current.key, field: "dimensions" }),
              },
              ...(fixed
                ? []
                : [
                    {
                      label: "Breakdown Account Balance Filters",
                      icon: <FilterRegular />,
                      disabled: !current,
                      onClick: () => current && setPairsEdit({ key: current.key, field: "filters" }),
                    },
                  ]),
              { label: "Test Allocation", icon: <CalculatorRegular />, disabled: testDisabled, onClick: testAllocation },
            ],
          },
        ]}
        lines={
          <LinesGrid
            label={fixed ? "Fixed Account Distribution" : "Variable Account Distribution"}
            rows={rows}
            columns={columns}
            rowKey={(l) => l.key}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.key)}
            keys={{
              onDeleteRow: (idx) => {
                const l = rows[idx];
                if (l && shown.lines.some((x) => x.key === l.key))
                  update({ ...shown, lines: shown.lines.filter((x) => x.key !== l.key) });
              },
            }}
          />
        }
      />
      {pairsEdit && editingLine && (
        <DimensionPairsDialog
          title={
            pairsEdit.field === "dimensions"
              ? "Edit Dimension Set Entries"
              : "Allocation Account Distribution Filters"
          }
          pairs={editingLine[pairsEdit.field]}
          dims={dims}
          onSave={(pairs) => {
            setLine(pairsEdit.key, { [pairsEdit.field]: pairs });
            setPairsEdit(null);
          }}
          onClose={() => setPairsEdit(null)}
        />
      )}
      {testing && (
        <AllocationPreviewDialog
          book={book}
          account={testing}
          accounts={accounts}
          banks={banks}
          onClose={() => setTesting(null)}
        />
      )}
      <ConfirmDialog
        open={deleting}
        title="Delete"
        busy={runner.busy}
        onYes={() =>
          void runner.run(async () => {
            setDeleting(false);
            await glAdvancedApi.deleteAllocationAccount(book, shown.no);
            navigate(listPath, { replace: true });
          }, "The allocation account can't be deleted")
        }
        onNo={() => setDeleting(false)}
      >
        {`Delete allocation account ${shown.no} · ${shown.name}?`}
      </ConfirmDialog>
      {runner.dialog}
    </>
  );
}

interface PairRow {
  key: number;
  dim: string;
  value: string;
}

function DimensionPairsDialog(props: {
  title: string;
  pairs: Pair[];
  dims: Dimension[];
  onSave: (pairs: Pair[]) => void;
  onClose: () => void;
}) {
  const [rows, setRows] = useState<PairRow[]>(() => props.pairs.map(([dim, value], i) => ({ key: i + 1, dim, value })));
  const [selected, setSelected] = useState<number | null>(null);
  const dimByCode = new Map(props.dims.map((d) => [d.code, d]));
  const blank = (k: number): PairRow => ({ key: k, dim: "", value: "" });
  const shownRows = withTrailingBlank(
    rows,
    (r) => r.dim === "" && r.value === "",
    (rs) => blank(Math.max(0, ...rs.map((r) => r.key)) + 1),
  );
  const setRow = (key: number, patch: Partial<PairRow>) =>
    setRows((rs) =>
      rs.some((r) => r.key === key) ? rs.map((r) => (r.key === key ? { ...r, ...patch } : r)) : [...rs, { ...blank(key), ...patch }],
    );
  const used = new Set(rows.map((r) => r.dim));
  const complete = rows.filter((r) => r.dim !== "" && r.value !== "");
  const incomplete = rows.some((r) => (r.dim === "") !== (r.value === ""));

  const columns: LineColumn<PairRow>[] = [
    {
      id: "dim",
      header: "Dimension Code",
      width: 150,
      render: (r) => (
        <CellLookup
          label="Dimension Code"
          listTitle="Dimensions"
          headers={["Code", "Name"]}
          options={props.dims
            .filter((d) => (!d.blocked && !used.has(d.code)) || d.code === r.dim)
            .map((d) => ({ id: d.code, code: d.code, name: d.name }))}
          value={r.dim || null}
          onPick={(id) => setRow(r.key, { dim: String(id), value: "" })}
          onFocus={() => setSelected(r.key)}
        />
      ),
    },
    { id: "dimName", header: "Dimension Name", width: 170, render: (r) => dimByCode.get(r.dim)?.name ?? "" },
    {
      id: "val",
      header: "Dimension Value Code",
      width: 160,
      render: (r) => (
        <CellLookup
          label="Dimension Value Code"
          listTitle="Dimension Values"
          headers={["Code", "Name"]}
          disabled={r.dim === ""}
          options={Object.entries(dimByCode.get(r.dim)?.values ?? {})
            .filter(([code, v]) => !v.blocked || code === r.value)
            .map(([code, v]) => ({ id: code, code, name: v.name }))}
          value={r.value || null}
          onPick={(id) => setRow(r.key, { value: String(id) })}
          onFocus={() => setSelected(r.key)}
        />
      ),
    },
    {
      id: "valName",
      header: "Dimension Value Name",
      width: 180,
      render: (r) => dimByCode.get(r.dim)?.values[r.value]?.name ?? "",
    },
    {
      id: "del",
      header: "",
      width: 44,
      render: (r) =>
        rows.some((x) => x.key === r.key) ? (
          <Button
            size="small"
            appearance="subtle"
            aria-label="Delete line"
            icon={<DeleteRegular />}
            onClick={() => setRows((rs) => rs.filter((x) => x.key !== r.key))}
          />
        ) : null,
    },
  ];

  return (
    <ConfirmDialog
      open
      wide
      title={props.title}
      yesLabel="OK"
      noLabel="Cancel"
      canConfirm={!incomplete}
      onYes={() => props.onSave(complete.map((r) => [r.dim, r.value] as Pair))}
      onNo={props.onClose}
    >
      <LinesGrid
        label={props.title}
        rows={shownRows}
        columns={columns}
        rowKey={(r) => r.key}
        selectedKey={selected}
        onSelect={(r) => setSelected(r.key)}
        minRows={4}
      />
    </ConfirmDialog>
  );
}

export function AllocationPreviewDialog(props: {
  book: string;
  account: AllocationAccount;
  accounts: GlAccount[];
  banks: BankAccount[];
  onClose: () => void;
}) {
  const s = useStyles();
  const [amt, setAmt] = useState("1000.00");
  const [postingDate, setPostingDate] = useState(today());
  const [parentId, setParentId] = useState<number | null>(null);
  const [lines, setLines] = useState<AllocatedLine[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const options = useMemo(
    () => withAccountColumns(accountOptions(props.accounts), props.accounts),
    [props.accounts],
  );

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      const parentCode = parentId ? (props.accounts.find((a) => a.id === parentId)?.code ?? null) : null;
      setLines(
        await glAdvancedApi.previewAllocation(props.book, props.account.no, {
          amount: amt.trim(),
          posting_date: postingDate,
          parent_account_code: parentCode,
        }),
      );
    } catch (e) {
      setLines(null);
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <ConfirmDialog
      open
      wide
      title={`Allocation Account Preview — ${props.account.no} · ${props.account.name}`}
      busy={busy}
      yesLabel="Calculate Preview"
      noLabel="Close"
      canConfirm={isDecimal(amt) && postingDate !== ""}
      onYes={() => void run()}
      onNo={props.onClose}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody className={s.err}>{error}</MessageBarBody>
        </MessageBar>
      )}
      <FieldGrid
        left={
          <>
            <TextField label="Amount to Allocate" number value={amt} onChange={setAmt} />
            <TextField label="Posting Date" type="date" value={postingDate} onChange={setPostingDate} />
          </>
        }
        right={
          <LookupField
            label="Parent Account (optional)"
            options={options}
            headers={ACCOUNT_LOOKUP_HEADERS}
            value={parentId}
            onPick={(id) => setParentId(Number(id))}
            onClear={() => setParentId(null)}
          />
        }
      />
      {lines && (
        <DataTable
          label="Allocation Account Preview"
          rows={lines.map((l, idx) => ({ ...l, _k: idx }))}
          rowKey={(l) => l._k}
          columns={[
            {
              id: "destNo",
              header: "Destination Account No.",
              width: 140,
              render: (l) => destinationText(l.destination, props.accounts, props.banks).no,
            },
            {
              id: "destName",
              header: "Destination Account Name",
              width: 200,
              render: (l) => destinationText(l.destination, props.accounts, props.banks).name,
            },
            { id: "dims", header: "Dimensions", width: 160, render: (l) => pairsText(l.dimensions) },
            { id: "amt", header: "Allocated Amount", width: 130, align: "end", render: (l) => amount(l.amount) },
            {
              id: "bal",
              header: "Breakdown Balance",
              width: 130,
              align: "end",
              render: (l) => (l.breakdown_balance ? amount(l.breakdown_balance) : ""),
            },
            { id: "pct", header: "Percentage", width: 100, align: "end", render: (l) => l.percent },
          ]}
        />
      )}
    </ConfirmDialog>
  );
}
