import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import {
  ArrowDownloadRegular,
  ArrowNextRegular,
  ArrowPreviousRegular,
  ArrowSwapRegular,
  ArrowUploadRegular,
  CalculatorRegular,
  CopyRegular,
  DeleteRegular,
  DocumentTableRegular,
  EditRegular,
  PreviousRegular,
  NextRegular,
  ScalesRegular,
} from "@fluentui/react-icons";
import { getBookWorkDate } from "../../api/client";
import { glApi, type GlAccount } from "../../api/gl";
import { glAdvancedApi, type BudgetComparison, type BudgetImportOption, type GlBudget } from "../../api/glAdvanced";
import {
  PERIOD_LENGTH,
  PERIOD_TYPES,
  ROUNDING_FACTORS,
  SET_SIZE,
  accountFilterMatches,
  cleanAmount,
  parseCsv,
  periodName,
  periodStart,
  roundedAmount,
  shiftPeriods,
  toCsv,
  type BudgetPeriodType,
  type RoundingFactor,
} from "../../lib/budget";
import { chartRows } from "../../lib/coa";
import { sumDecimals, subtractDecimals, isDecimal } from "../../lib/decimal";
import { saveFile } from "../../lib/download";
import { amount, date } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { DocumentPage } from "../../templates/DocumentPage";
import { CellText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, DateFilterField, FieldGrid, LookupField, SwitchField, TextField } from "../../templates/parts/Field";
import type { SaveState } from "../../templates/parts/PageHeader";
import { SetupList, bool, str, type Form } from "../settings/SetupList";
import { greyed } from "./accountActions";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

const DIM_KEYS = ["dim1", "dim2", "dim3", "dim4"];

type IncomeBalance = "" | "income" | "balance";

const INCOME_BALANCE = [
  { value: "", text: "" },
  { value: "income", text: "Income Statement" },
  { value: "balance", text: "Balance Sheet" },
];

function incomeBalanceOf(a: GlAccount): IncomeBalance {
  return a.class === "revenue" || a.class === "expense" ? "income" : "balance";
}

function shownAccounts(accounts: GlAccount[], filter: string, ib: IncomeBalance): GlAccount[] {
  return accounts
    .filter((a) => accountFilterMatches(a.code, filter) && (ib === "" || incomeBalanceOf(a) === ib))
    .sort((x, y) => x.code.localeCompare(y.code));
}

const workDateOf = (book: string) => getBookWorkDate(book) ?? today();

export function GlBudgetsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const base = `/b/${encodeURIComponent(book)}/gl/budgets`;
  const [n, setN] = useState(0);
  const loaded = useLoad(() => Promise.all([glAdvancedApi.budgets(book), glApi.dimensions(book)]), [book, n]);
  const [rows, dimensions] = loaded.data ?? [[], []];
  const dimOptions = dimensions.filter((d) => !d.blocked).map((d) => ({ id: d.code, code: d.code, name: d.name }));
  const open = (b: GlBudget) => navigate(`${base}/${encodeURIComponent(b.no)}`);
  const columns: Column<GlBudget>[] = [
    {
      id: "no",
      header: "Name",
      width: 120,
      sortValue: (r) => r.no,
      render: (r) => (
        <Link className={s.link} onClick={() => open(r)}>
          {r.no}
        </Link>
      ),
    },
    { id: "description", header: "Description", width: 260, render: (r) => r.description },
    ...DIM_KEYS.map((_, i) => ({
      id: `dim${i + 1}`,
      header: `Budget Dimension ${i + 1} Code`,
      width: 130,
      render: (r: GlBudget) => r.dimensions[i] ?? "",
    })),
    { id: "blocked", header: "Blocked", width: 80, render: (r) => (r.blocked ? "Yes" : "No") },
  ];
  const body = (f: Form, no: string): GlBudget => ({
    no,
    description: str(f, "description"),
    blocked: bool(f, "blocked"),
    dimensions: DIM_KEYS.map((k) => str(f, k)).filter((d) => d !== ""),
  });
  return (
    <SetupList<GlBudget>
      caption="G/L Budgets"
      title="G/L Budgets"
      rows={rows}
      rowKey={(r) => r.no}
      columns={columns}
      search={(r) => `${r.no} ${r.description}`}
      fields={[
        { key: "no", label: "Name", required: true, createOnly: true },
        { key: "description", label: "Description" },
        ...DIM_KEYS.map((k, i) => ({
          key: k,
          label: `Budget Dimension ${i + 1} Code`,
          kind: "lookup" as const,
          options: dimOptions,
        })),
        { key: "blocked", label: "Blocked", kind: "bool" },
      ]}
      toForm={(r) => ({
        no: r?.no ?? "",
        description: r?.description ?? "",
        dim1: r?.dimensions[0] ?? null,
        dim2: r?.dimensions[1] ?? null,
        dim3: r?.dimensions[2] ?? null,
        dim4: r?.dimensions[3] ?? null,
        blocked: r?.blocked ?? false,
      })}
      onCreate={(f) => glAdvancedApi.upsertBudget(book, body(f, str(f, "no").toUpperCase()))}
      onUpdate={(r, f) => glAdvancedApi.upsertBudget(book, body(f, r.no))}
      onDelete={(r) => glAdvancedApi.deleteBudget(book, r.no)}
      deleteText={(r) => `Delete budget ${r.no} and all its budget entries?`}
      reload={() => setN((x) => x + 1)}
      groups={(current) => [
        {
          label: "Process",
          actions: [
            {
              label: "Edit Budget",
              icon: <EditRegular />,
              disabled: !current,
              onClick: () => current && open(current),
            },
            {
              label: "G/L Balance/Budget",
              icon: <ScalesRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${base}/${encodeURIComponent(current.no)}/balance`),
            },
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    />
  );
}

interface MatrixRow {
  key: string;
  level: number;
  account: GlAccount | null;
  code: string;
  name: string;
  amounts: string[];
  total: string;
}

interface PeriodRow {
  col: number;
  from: string;
  amounts: string[];
  total: string;
}

const SHORT_MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

function columnCaption(from: string, type: BudgetPeriodType, showNames: boolean): string {
  if (showNames) return periodName(from, type);
  if (type === "month") return `${SHORT_MONTHS[Number(from.slice(5, 7)) - 1]} ${from.slice(0, 4)}`;
  if (type === "year") return from.slice(0, 4);
  return date(from);
}

const isZeroText = (v: string) => /^-?0*(\.0*)?$/.test(v);

export function BudgetPage() {
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const base = `/b/${encodeURIComponent(book)}/gl/budgets`;
  const [type, setType] = useState<BudgetPeriodType>("month");
  const [start, setStart] = useState(() => periodStart(workDateOf(book), "month"));
  const [seeded, setSeeded] = useState<string | null>(null);
  const [rounding, setRounding] = useState<RoundingFactor>("none");
  const [showNames, setShowNames] = useState(false);
  const [reversed, setReversed] = useState(false);
  const [accFilter, setAccFilter] = useState("");
  const [accFilterText, setAccFilterText] = useState("");
  const [ib, setIb] = useState<IncomeBalance>("");
  const [dimFilters, setDimFilters] = useState<Record<string, string>>({});
  const [tick, setTick] = useState(0);
  const [edits, setEdits] = useState<Map<string, string>>(new Map());
  const [selected, setSelected] = useState<string | null>(null);
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);
  const [importing, setImporting] = useState(false);
  const [importFile, setImportFile] = useState<File | null>(null);
  const [importOption, setImportOption] = useState<BudgetImportOption>("replace");
  const picker = useRef<HTMLInputElement>(null);
  const pending = useRef<Map<string, string>>(new Map());
  const queue = useRef<Promise<void>>(Promise.resolve());
  const runner = useRunAction();

  const meta = useLoad(
    () => Promise.all([glAdvancedApi.budgets(book), glApi.accounts(book), glApi.dimensions(book), glApi.categories(book)]),
    [book],
  );
  const firstEntry = useLoad(
    () =>
      glAdvancedApi
        .budgetEntries(book, no)
        .then((es) => ({ no, first: es.reduce<string | null>((m, e) => (m === null || e.date < m ? e.date : m), null) })),
    [book, no],
  );

  useEffect(() => {
    const f = firstEntry.data;
    if (!f || f.no !== no || seeded === no) return;
    setSeeded(no);
    if (f.first) setStart(periodStart(f.first, type));
  }, [firstEntry.data, no, seeded, type]);

  const filters = Object.entries(dimFilters).filter(([, v]) => v !== "") as [string, string][];
  const filterKey = JSON.stringify(filters);
  const sheet = useLoad(
    () =>
      glAdvancedApi.exportBudget(book, no, {
        start,
        periods: SET_SIZE,
        period_length: PERIOD_LENGTH[type],
        dimensions: [],
        dimension_filters: filters,
      }),
    [book, no, start, type, filterKey, tick],
  );

  useEffect(() => {
    pending.current = new Map();
    setEdits(new Map());
  }, [no, start, type, filterKey]);

  useEffect(() => {
    setEdits((m) => new Map([...m].filter(([k]) => pending.current.has(k))));
  }, [sheet.data]);

  const [budgets = [], accounts = [], dimensions = [], categories = []] = meta.data ?? [];
  const budget = budgets.find((b) => b.no === no) ?? null;
  const periods = sheet.data?.periods ?? [];
  const byAccount = new Map((sheet.data?.rows ?? []).map((r) => [r.account, r.amounts]));
  const amountsOf = (a: GlAccount) => byAccount.get(a.id) ?? periods.map(() => "0");
  const listed = shownAccounts(accounts, accFilter, ib);
  const posting = listed.filter((a) => a.kind === "posting");

  const flat: MatrixRow[] = chartRows(listed, categories).map((r) => {
    if (r.kind === "account") {
      const amounts = amountsOf(r.account);
      return {
        key: r.key,
        level: r.level,
        account: r.account,
        code: r.account.code,
        name: r.account.name,
        amounts,
        total: sumDecimals(amounts),
      };
    }
    return { key: r.key, level: r.level, account: null, code: "", name: r.name, amounts: [], total: "0" };
  });
  const rows: MatrixRow[] = flat.flatMap((r, i) => {
    if (r.account) return [r];
    const body: MatrixRow[] = [];
    for (let j = i + 1; j < flat.length && flat[j].level > r.level; j++) {
      const a = flat[j].account;
      if (a && a.kind === "posting") body.push(flat[j]);
    }
    if (body.length === 0) return [];
    const amounts = periods.map((_, col) => sumDecimals(body.map((b) => b.amounts[col] ?? "0")));
    return [{ ...r, amounts, total: sumDecimals(amounts) }];
  });
  const periodRows: PeriodRow[] = periods.map(([from], col) => {
    const amounts = posting.map((a) => amountsOf(a)[col] ?? "0");
    return { col, from, amounts, total: sumDecimals(amounts) };
  });
  const cellKey = (accountId: number, col: number) => `${accountId}:${col}`;

  const commit = (account: GlAccount, current: string, col: number) => {
    const key = cellKey(account.id, col);
    const text = pending.current.get(key);
    if (text === undefined) return;
    pending.current.delete(key);
    const clean = cleanAmount(text) === "" ? "0" : cleanAmount(text);
    if (!isDecimal(clean)) {
      setSave("error");
      setError("The budgeted amount must be a number.");
      return;
    }
    const delta = subtractDecimals(clean, current);
    if (isZeroText(delta)) {
      setEdits((m) => {
        const next = new Map(m);
        next.delete(key);
        return next;
      });
      return;
    }
    const from = periods[col]?.[0];
    if (!from) return;
    setSave("saving");
    queue.current = queue.current.then(async () => {
      try {
        await glAdvancedApi.addBudgetEntries(book, no, [
          { account_code: account.code, date: from, amount: delta, description: "", dimensions: filters },
        ]);
        setSave("saved");
        setError(null);
      } catch (e) {
        setSave("error");
        setError(e instanceof Error ? e.message : String(e));
      } finally {
        setTick((t) => t + 1);
      }
    });
  };

  const exportCsv = () =>
    runner.run(async () => {
      const head = ["No.", "Name", ...periods.map(([f]) => f)];
      const lines = posting
        .map((a) => ({ a, amounts: amountsOf(a) }))
        .filter((r) => r.amounts.some((v) => !isZeroText(v)))
        .map((r) => [r.a.code, r.a.name, ...r.amounts]);
      saveFile({ blob: new Blob([toCsv([head, ...lines])], { type: "text/csv;charset=utf-8" }), name: `Budget ${no}.csv` });
    }, "The budget can't be exported");

  const importCsv = () =>
    runner.run(async () => {
      const file = importFile;
      setImporting(false);
      setImportFile(null);
      if (!file) return;
      const table = parseCsv(await file.text());
      const head = table[0] ?? [];
      const dateCols = head
        .map((h, i) => ({ i, d: h.trim() }))
        .filter((c) => /^\d{4}-\d{2}-\d{2}$/.test(c.d));
      if (dateCols.length === 0) throw new Error("The file has no period columns. The first row must hold the period start dates (YYYY-MM-DD).");
      const lines = table.slice(1).flatMap((r) =>
        dateCols
          .map((c) => ({ code: (r[0] ?? "").trim(), d: c.d, v: cleanAmount(r[c.i] ?? "") }))
          .filter((x) => x.code !== "" && x.v !== "" && isDecimal(x.v))
          .map((x) => ({ account_code: x.code, date: x.d, amount: x.v, description: "", dimensions: filters })),
      );
      await glAdvancedApi.importBudget(book, no, {
        option: importOption,
        dimensions: filters.map(([d]) => d),
        lines,
      });
      setTick((t) => t + 1);
    }, "The budget can't be imported");

  const caption = (from: string) => columnCaption(from, type, showNames);
  const show = (v: string) => (isZeroText(v) ? "" : roundedAmount(v, rounding));
  const editable = !budget?.blocked && rounding === "none";

  const cell = (account: GlAccount, col: number, current: string) => {
    const key = cellKey(account.id, col);
    const text = edits.get(key);
    const value = text ?? (isZeroText(current) ? "" : current);
    return editable ? (
      <CellText
        label={`${account.code} ${periods[col]?.[0] ?? ""}`}
        value={value}
        amount
        invalid={text !== undefined && cleanAmount(text) !== "" && !isDecimal(cleanAmount(text))}
        onChange={(v) => {
          pending.current.set(key, v);
          setEdits((m) => new Map(m).set(key, v));
        }}
        onCommit={() => commit(account, current, col)}
      />
    ) : (
      show(current)
    );
  };

  const accountColumns: Column<MatrixRow>[] = [
    { id: "code", header: "Code", width: 90, render: (r) => r.code },
    { id: "name", header: "Name", width: 240, indented: true, render: (r) => r.name },
    {
      id: "total",
      header: "Budgeted Amount",
      width: 120,
      align: "end",
      render: (r) => (r.account && r.account.kind !== "posting" ? "" : show(r.total)),
    },
    ...periods.map(([from], col) => ({
      id: `p${col}`,
      header: caption(from),
      width: 104,
      align: "end" as const,
      render: (r: MatrixRow) => {
        if (!r.account) return show(r.amounts[col] ?? "0");
        if (r.account.kind !== "posting") return "";
        return cell(r.account, col, r.amounts[col] ?? "0");
      },
    })),
  ];

  const periodColumns: Column<PeriodRow>[] = [
    { id: "code", header: "Code", width: 100, render: (r) => date(r.from) },
    { id: "name", header: "Name", width: 120, render: (r) => periodName(r.from, type) },
    { id: "total", header: "Budgeted Amount", width: 120, align: "end", render: (r) => show(r.total) },
    ...posting.map((a, i) => ({
      id: `a${a.id}`,
      header: showNames ? a.name : a.code,
      width: 104,
      align: "end" as const,
      render: (r: PeriodRow) => cell(a, r.col, r.amounts[i] ?? "0"),
    })),
  ];

  const selectedAccount = reversed ? null : (rows.find((r) => r.key === selected)?.account ?? null);
  const shift = (n: number) => setStart((x) => shiftPeriods(x, type, n));
  const lastTo = periods[periods.length - 1]?.[1] ?? start;
  const dimFilterFields = (budget?.dimensions ?? []).map((d, i) => {
    const dim = dimensions.find((x) => x.code === d);
    const options = Object.entries(dim?.values ?? {}).map(([code, v]) => ({ id: code, code, name: v.name }));
    return (
      <LookupField
        key={d}
        label={`Budget Dimension ${i + 1} Filter`}
        options={options}
        value={dimFilters[d] ?? null}
        onPick={(v) => setDimFilters((f) => ({ ...f, [d]: String(v) }))}
        onClear={() => setDimFilters((f) => ({ ...f, [d]: "" }))}
      />
    );
  });

  return (
    <>
      <DocumentPage
        caption="Budget"
        title={budget ? `${budget.no} · ${budget.description}` : no}
        save={save}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Import from Excel",
                icon: <ArrowUploadRegular />,
                disabled: runner.busy || Boolean(budget?.blocked),
                onClick: () => setImporting(true),
              },
              { label: "Export to Excel", icon: <ArrowDownloadRegular />, disabled: runner.busy, onClick: () => void exportCsv() },
              // BACKEND-GAP(missing): Copy Budget (BC report 96) and Delete Budget (BC report 97, deletes the entries
              // only) have no endpoint; DELETE gl/budgets/{no} removes the whole budget.
              greyed("Copy Budget", <CopyRegular />),
              greyed("Delete Budget", <DeleteRegular />),
              { label: "Reverse Lines and Columns", icon: <ArrowSwapRegular />, onClick: () => setReversed((v) => !v) },
            ],
          },
          {
            label: "Period",
            actions: [
              { label: "Previous Period", icon: <ArrowPreviousRegular />, onClick: () => shift(-1) },
              { label: "Next Period", icon: <ArrowNextRegular />, onClick: () => shift(1) },
            ],
          },
          {
            label: "Column",
            actions: [
              { label: "Previous Column", icon: <ArrowPreviousRegular />, onClick: () => shift(-1) },
              { label: "Next Column", icon: <ArrowNextRegular />, onClick: () => shift(1) },
              { label: "Previous Set", icon: <PreviousRegular />, onClick: () => shift(-SET_SIZE) },
              { label: "Next Set", icon: <NextRegular />, onClick: () => shift(SET_SIZE) },
            ],
          },
          {
            label: "Report",
            actions: [
              // BACKEND-GAP(missing): Budget report (BC report 8, budget by account and period for printing) has no report endpoint.
              greyed("Budget", <DocumentTableRegular />),
              {
                label: "G/L Balance/Budget",
                icon: <ScalesRegular />,
                onClick: () => navigate(`${base}/${encodeURIComponent(no)}/balance`),
              },
            ],
          },
        ]}
        loading={meta.loading && !meta.data}
        error={meta.error ?? (budget || !meta.data ? null : `Budget ${no} does not exist.`)}
        header={
          <>
            {error && (
              <MessageBar intent="error">
                <MessageBarBody>{error}</MessageBarBody>
              </MessageBar>
            )}
            {sheet.error && (
              <MessageBar intent="error">
                <MessageBarBody>{sheet.error}</MessageBarBody>
              </MessageBar>
            )}
            <FastTab title="General" summary={[no, PERIOD_TYPES.find((p) => p.value === type)?.text ?? ""]}>
              <FieldGrid
                left={
                  <>
                    <LookupField
                      label="Budget Name"
                      options={budgets.map((b) => ({ id: b.no, code: b.no, name: b.description }))}
                      value={no}
                      onPick={(v) => navigate(`${base}/${encodeURIComponent(String(v))}`)}
                    />
                    {/* BACKEND-GAP(missing): Show as Lines / Show as Columns other than G/L Account by Period. */}
                    <TextField label="Show as Lines" value={reversed ? "Period" : "G/L Account"} readOnly />
                    <TextField label="Show as Columns" value={reversed ? "G/L Account" : "Period"} readOnly />
                  </>
                }
                right={
                  <>
                    <ChoiceField
                      label="View by"
                      value={type}
                      choices={PERIOD_TYPES}
                      onChange={(v) => {
                        const t = v as BudgetPeriodType;
                        setType(t);
                        setStart((x) => periodStart(x, t));
                      }}
                    />
                    <ChoiceField
                      label="Rounding Factor"
                      value={rounding}
                      choices={ROUNDING_FACTORS}
                      onChange={(v) => setRounding(v as RoundingFactor)}
                    />
                    <SwitchField label="Show Column Name" checked={showNames} onChange={setShowNames} />
                  </>
                }
              />
            </FastTab>
          </>
        }
        linesTitle="Budget Matrix"
        lineActions={[
          {
            label: "Balance",
            actions: [
              {
                label: "G/L Account Balance/Budget",
                icon: <ScalesRegular />,
                onClick: () =>
                  navigate(
                    `${base}/${encodeURIComponent(no)}/balance${
                      selectedAccount?.kind === "posting" ? `?account=${encodeURIComponent(selectedAccount.code)}` : ""
                    }`,
                  ),
              },
            ],
          },
        ]}
        lines={
          reversed ? (
            <DataTable
              label="Budget Matrix"
              rows={periodRows}
              columns={periodColumns}
              rowKey={(r) => `p${r.col}`}
              selectedKey={selected}
              onSelect={(r) => setSelected(`p${r.col}`)}
              grid={{ minRows: 0 }}
              hideEmpty
            />
          ) : (
            <DataTable
              label="Budget Matrix"
              rows={rows}
              columns={accountColumns}
              rowKey={(r) => r.key}
              selectedKey={selected}
              onSelect={(r) => setSelected(r.key)}
              rowStrong={(r) => r.account === null || r.account.kind !== "posting"}
              level={(r) => r.level}
              grid={{ minRows: 0 }}
              hideEmpty
            />
          )
        }
        after={
          <FastTab title="Filters" summary={[`${date(start)}..${date(lastTo)}`, accFilter, INCOME_BALANCE.find((x) => x.value === ib)?.text ?? ""]}>
            <FieldGrid
              left={
                <>
                  <DateFilterField
                    from={start}
                    to={lastTo}
                    onChange={(f, t) => {
                      if (f && f !== start) setStart(periodStart(f, type));
                      else if (t !== lastTo) setStart(shiftPeriods(periodStart(t, type), type, -(SET_SIZE - 1)));
                    }}
                  />
                  <TextField
                    label="G/L Account Filter"
                    value={accFilterText}
                    onChange={setAccFilterText}
                    onCommit={() => setAccFilter(accFilterText)}
                    placeholder="6602..6603|7*"
                  />
                  <ChoiceField
                    label="Income/Balance G/L Account Filter"
                    value={ib}
                    choices={INCOME_BALANCE}
                    onChange={(v) => setIb(v as IncomeBalance)}
                  />
                </>
              }
              right={<>{dimFilterFields}</>}
            />
          </FastTab>
        }
      />
      <input
        ref={picker}
        type="file"
        accept=".csv,text/csv"
        hidden
        onChange={(e) => {
          setImportFile(e.target.files?.[0] ?? null);
          e.target.value = "";
        }}
      />
      <ConfirmDialog
        open={importing}
        title="Import Budget from Excel"
        yesLabel="OK"
        noLabel="Cancel"
        busy={runner.busy}
        canConfirm={importFile !== null}
        onYes={() => void importCsv()}
        onNo={() => {
          setImporting(false);
          setImportFile(null);
        }}
      >
        <FieldGrid
          left={
            <>
              <TextField label="Budget Name" value={no} readOnly />
              <ChoiceField
                label="Option"
                value={importOption}
                choices={[
                  { value: "replace", text: "Replace entries" },
                  { value: "add", text: "Add entries" },
                ]}
                onChange={(v) => setImportOption(v as BudgetImportOption)}
              />
              <TextField
                label="File"
                value={importFile?.name ?? ""}
                readOnly
                placeholder="Choose a .csv file"
                contentAfter={<Link onClick={() => picker.current?.click()}>Choose…</Link>}
              />
            </>
          }
        />
      </ConfirmDialog>
      {runner.dialog}
    </>
  );
}

interface BalanceRow {
  account: GlAccount;
  result: BudgetComparison;
}

export function GlBalanceBudgetPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const [params] = useSearchParams();
  const accountCode = params.get("account");
  const base = `/b/${encodeURIComponent(book)}/gl/budgets`;
  const work = workDateOf(book);
  const [from, setFrom] = useState(() => `${work.slice(0, 4)}-01-01`);
  const [to, setTo] = useState(() => `${work.slice(0, 4)}-12-31`);
  const [tick, setTick] = useState(0);
  const [selected, setSelected] = useState<number | null>(null);
  const [seeded, setSeeded] = useState<string | null>(null);
  const meta = useLoad(() => glAdvancedApi.budgets(book), [book]);
  const budgets = meta.data ?? [];
  const budget = budgets.find((b) => b.no === no) ?? null;
  const firstEntry = useLoad(
    () =>
      glAdvancedApi
        .budgetEntries(book, no)
        .then((es) => ({ no, first: es.reduce<string | null>((m, e) => (m === null || e.date < m ? e.date : m), null) })),
    [book, no],
  );

  useEffect(() => {
    const f = firstEntry.data;
    if (!f || f.no !== no || seeded === no) return;
    setSeeded(no);
    if (f.first) {
      setFrom(`${f.first.slice(0, 4)}-01-01`);
      setTo(`${f.first.slice(0, 4)}-12-31`);
    }
  }, [firstEntry.data, no, seeded]);

  const ready = seeded === no || firstEntry.error !== null;
  const loaded = useLoad(async () => {
    if (!ready) return [];
    const [entries, chart] = await Promise.all([glAdvancedApi.budgetEntries(book, no, from, to), glApi.accounts(book)]);
    const ids = new Set(entries.map((e) => e.account));
    const list = chart
      .filter((a) => (accountCode ? a.code === accountCode : ids.has(a.id)))
      .sort((x, y) => x.code.localeCompare(y.code));
    const results = await Promise.all(
      list.map((a) => glAdvancedApi.compareBudget(book, no, { account_code: a.code, from, to, dimension_filters: [] })),
    );
    return list.map((account, i) => ({ account, result: results[i] }));
  }, [book, no, from, to, tick, accountCode, ready]);
  const rows: BalanceRow[] = loaded.data ?? [];
  const total = (k: keyof BudgetComparison) => sumDecimals(rows.map((r) => r.result[k]));

  const columns: Column<BalanceRow>[] = [
    {
      id: "code",
      header: "No.",
      width: 100,
      render: (r) => (
        <Link className={s.link} onClick={() => navigate(`/b/${encodeURIComponent(book)}/gl/accounts/${r.account.id}`)}>
          {r.account.code}
        </Link>
      ),
    },
    { id: "name", header: "Name", width: 260, render: (r) => r.account.name },
    { id: "actual", header: "Net Change", width: 130, align: "end", render: (r) => amount(r.result.actual) },
    { id: "budget", header: "Budgeted Amount", width: 130, align: "end", render: (r) => amount(r.result.budget) },
    { id: "diff", header: "Difference", width: 130, align: "end", render: (r) => amount(r.result.difference) },
    { id: "pct", header: "Budget %", width: 90, align: "end", render: (r) => amount(r.result.percent) },
  ];

  return (
    <CardPage
      caption="G/L Balance/Budget"
      title={budget ? `${budget.no} · ${budget.description}` : no}
      groups={[
        {
          label: "Process",
          actions: [
            { label: "Refresh", icon: <CalculatorRegular />, onClick: () => setTick((t) => t + 1) },
            { label: "Edit Budget", icon: <EditRegular />, onClick: () => navigate(`${base}/${encodeURIComponent(no)}`) },
          ],
        },
      ]}
      loading={meta.loading && !meta.data}
      error={meta.error}
    >
      <FastTab title="Options" summary={[no, `${date(from)}..${date(to)}`]}>
        <FieldGrid
          left={
            <>
              <LookupField
                label="Budget Filter"
                options={budgets.map((b) => ({ id: b.no, code: b.no, name: b.description }))}
                value={no}
                onPick={(v) => navigate(`${base}/${encodeURIComponent(String(v))}/balance`)}
              />
              {accountCode && <TextField label="G/L Account Filter" value={accountCode} readOnly />}
            </>
          }
          right={
            <DateFilterField
              from={from}
              to={to}
              onChange={(f, t) => {
                if (f) setFrom(f);
                setTo(t);
              }}
            />
          }
        />
      </FastTab>
      <FastTab title="Lines">
        {loaded.error && (
          <MessageBar intent="error">
            <MessageBarBody>{loaded.error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="G/L Balance/Budget"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.account.id}
          selectedKey={selected}
          onSelect={(r) => setSelected(r.account.id)}
          emptyTitle={loaded.loading || !ready ? "Loading…" : "No budget entries in this period"}
        />
        {rows.length > 0 && (
          <FieldGrid
            left={
              <>
                <TextField label="Total Net Change" value={amount(total("actual"))} readOnly number />
                <TextField label="Total Budgeted Amount" value={amount(total("budget"))} readOnly number />
              </>
            }
            right={<TextField label="Total Difference" value={amount(total("difference"))} readOnly number />}
          />
        )}
      </FastTab>
    </CardPage>
  );
}
