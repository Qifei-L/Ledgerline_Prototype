import { useEffect, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  CheckmarkCircleRegular,
  DeleteRegular,
  DocumentBulletListRegular,
  EditRegular,
  NotebookRegular,
  TagMultipleRegular,
} from "@fluentui/react-icons";
import { glApi } from "../../api/gl";
import {
  FAR_DATE,
  glAdvancedApi,
  type StatisticalAccount,
  type StatisticalEntry,
  type StatJournalLine,
} from "../../api/glAdvanced";
import { getBookWorkDate } from "../../api/client";
import { cleanAmount } from "../../lib/budget";
import { sumDecimals, isDecimal } from "../../lib/decimal";
import { amount, date } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { CardPage } from "../../templates/CardPage";
import { DocumentPage } from "../../templates/DocumentPage";
import { ListPage } from "../../templates/ListPage";
import { CellChoice, CellLookup, CellText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { FastTab } from "../../templates/parts/FastTab";
import { ChoiceField, FieldGrid, SwitchField, TextField } from "../../templates/parts/Field";
import { LinesGrid, type LineColumn } from "../../templates/parts/LinesGrid";
import type { SaveState } from "../../templates/parts/PageHeader";
import { greyed } from "./accountActions";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

const base = (book: string) => `/b/${encodeURIComponent(book)}/gl/statistical-accounts`;
const journalPath = (book: string) => `/b/${encodeURIComponent(book)}/gl/statistical-journal`;
const entriesPath = (book: string, account?: string) =>
  `${base(book)}/entries${account ? `?account=${encodeURIComponent(account)}` : ""}`;

interface AccountRow extends StatisticalAccount {
  balance: string;
}

async function withBalances(book: string): Promise<AccountRow[]> {
  const list = await glAdvancedApi.statisticalAccounts(book);
  const balances = await Promise.all(list.map((a) => glAdvancedApi.statisticalBalance(book, a.no, FAR_DATE)));
  return list.map((a, i) => ({ ...a, balance: balances[i].balance }));
}

export function StatisticalAccountsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const loaded = useLoad(() => withBalances(book), [book]);
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const q = query.trim().toLowerCase();
  const rows = (loaded.data ?? []).filter((a) => q === "" || `${a.no} ${a.name}`.toLowerCase().includes(q));
  const current = rows.find((r) => r.no === selected) ?? rows[0] ?? null;
  const open = (a: StatisticalAccount) => navigate(`${base(book)}/${encodeURIComponent(a.no)}`);

  const columns: Column<AccountRow>[] = [
    {
      id: "no",
      header: "No.",
      width: 120,
      sortValue: (r) => r.no,
      render: (r) => (
        <Link className={s.link} onClick={() => open(r)}>
          {r.no}
        </Link>
      ),
    },
    { id: "name", header: "Name", width: 280, sortValue: (r) => r.name, render: (r) => r.name },
    {
      id: "balance",
      header: "Balance",
      width: 130,
      align: "end",
      render: (r) => (
        <Link className={s.link} onClick={() => navigate(entriesPath(book, r.no))}>
          {amount(r.balance)}
        </Link>
      ),
    },
    { id: "blocked", header: "Blocked", width: 80, render: (r) => (r.blocked ? "Yes" : "No") },
  ];

  return (
    <ListPage
      caption="Statistical Accounts"
      title="Statistical Accounts"
      search={{ value: query, onChange: setQuery }}
      quick={[
        { label: "New", icon: <AddRegular />, onClick: () => navigate(`${base(book)}/new`) },
        { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
        // BACKEND-GAP(missing): no DELETE gl/statistical-accounts/{no}.
        greyed("Delete", <DeleteRegular />),
      ]}
      groups={[
        {
          label: "Process",
          actions: [
            { label: "Statistical Accounts Journal", icon: <NotebookRegular />, onClick: () => navigate(journalPath(book)) },
          ],
        },
        {
          label: "Related",
          actions: [
            {
              label: "Ledger Entries",
              icon: <DocumentBulletListRegular />,
              disabled: !current,
              onClick: () => current && navigate(entriesPath(book, current.no)),
            },
            // BACKEND-GAP(missing): no default dimensions for a statistical account.
            greyed("Dimensions", <TagMultipleRegular />),
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      <DataTable
        label="Statistical Accounts"
        rows={rows}
        columns={columns}
        rowKey={(r) => r.no}
        selectedKey={current?.no ?? null}
        onSelect={(r) => setSelected(r.no)}
        onOpen={open}
      />
    </ListPage>
  );
}

export function StatisticalAccountCardPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", no } = useParams();
  const isNew = no === undefined;
  const loaded = useLoad(async () => {
    if (isNew) return null;
    const [list, bal] = await Promise.all([
      glAdvancedApi.statisticalAccounts(book),
      glAdvancedApi.statisticalBalance(book, no, FAR_DATE),
    ]);
    const a = list.find((x) => x.no === no);
    if (!a) throw new Error(`Statistical account ${no} does not exist.`);
    return { ...a, balance: bal.balance };
  }, [book, no]);
  const [form, setForm] = useState({ no: "", name: "", blocked: false });
  const [save, setSave] = useState<SaveState>("saved");
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (loaded.data) setForm({ no: loaded.data.no, name: loaded.data.name, blocked: loaded.data.blocked });
  }, [loaded.data]);

  const persist = async (next: typeof form) => {
    if (next.no.trim() === "") return;
    setSave("saving");
    try {
      const saved = await glAdvancedApi.upsertStatisticalAccount(book, {
        no: next.no.trim().toUpperCase(),
        name: next.name.trim(),
        blocked: next.blocked,
      });
      setSave("saved");
      setError(null);
      if (isNew) navigate(`${base(book)}/${encodeURIComponent(saved.no)}`, { replace: true });
    } catch (e) {
      setSave("error");
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const balance = loaded.data?.balance ?? "0";
  return (
    <CardPage
      caption="Statistical Account Card"
      title={isNew ? "New" : loaded.data ? `${loaded.data.no} · ${form.name}` : (no ?? "")}
      save={save}
      groups={[
        {
          label: "Process",
          actions: [{ label: "Statistical Accounts Journal", icon: <NotebookRegular />, onClick: () => navigate(journalPath(book)) }],
        },
        {
          label: "Related",
          actions: [
            {
              label: "Ledger Entries",
              icon: <DocumentBulletListRegular />,
              disabled: isNew,
              onClick: () => no && navigate(entriesPath(book, no)),
            },
            // BACKEND-GAP(missing): no default dimensions for a statistical account.
            greyed("Dimensions", <TagMultipleRegular />),
          ],
        },
      ]}
      loading={loaded.loading && !loaded.data && !isNew}
      error={loaded.error}
    >
      {error && (
        <MessageBar intent="error">
          <MessageBarBody>{error}</MessageBarBody>
        </MessageBar>
      )}
      <FastTab title="General" summary={[form.no, form.name]}>
        <FieldGrid
          left={
            <>
              <TextField
                label="No."
                required
                value={form.no}
                readOnly={!isNew}
                onChange={(v) => setForm((f) => ({ ...f, no: v }))}
                onCommit={() => form.name.trim() !== "" && void persist(form)}
              />
              <TextField
                label="Name"
                value={form.name}
                onChange={(v) => setForm((f) => ({ ...f, name: v }))}
                onCommit={() => void persist(form)}
              />
            </>
          }
          right={
            <>
              <TextField
                label="Balance"
                value={amount(balance)}
                readOnly
                number
                contentAfter={
                  isNew ? undefined : (
                    <Link className={s.link} onClick={() => no && navigate(entriesPath(book, no))}>
                      Entries
                    </Link>
                  )
                }
              />
              <SwitchField
                label="Blocked"
                checked={form.blocked}
                onChange={(v) => {
                  const next = { ...form, blocked: v };
                  setForm(next);
                  void persist(next);
                }}
              />
            </>
          }
        />
      </FastTab>
    </CardPage>
  );
}

interface JournalLine {
  key: string;
  line_no: number;
  version: number | null;
  date: string;
  document_no: string;
  account: string;
  description: string;
  amount: string;
  dims: Record<string, string>;
}

const blankLine = (lineNo: number, d: string, doc = ""): JournalLine => ({
  key: String(lineNo),
  line_no: lineNo,
  version: null,
  date: d,
  document_no: doc,
  account: "",
  description: "",
  amount: "",
  dims: {},
});

const fromServer = (l: StatJournalLine): JournalLine => ({
  key: String(l.line_no),
  line_no: l.line_no,
  version: l.version,
  date: l.posting_date ?? "",
  document_no: l.document_no,
  account: l.account,
  description: l.description,
  amount: l.amount ?? "",
  dims: Object.fromEntries(l.dimensions),
});

const isBlank = (l: JournalLine) =>
  l.account === "" && l.amount.trim() === "" && l.description.trim() === "" && l.document_no.trim() === "";

const nextLineNo = (ls: JournalLine[]) => ls.reduce((m, l) => Math.max(m, l.line_no), 0) + 10000;

function lineIssue(l: JournalLine): string | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(l.date)) return "Posting Date is missing.";
  if (l.document_no.trim() === "") return "Document No. is missing.";
  if (l.account === "") return "Statistical Account No. is missing.";
  if (!isDecimal(cleanAmount(l.amount))) return "Amount is not a number.";
  return null;
}

type OldBrowserLine = { date?: string; document_no?: string; account?: string; description?: string; amount?: string; dims?: Record<string, string> };

function takeOldBrowserLines(book: string): OldBrowserLine[] {
  const key = `ll.${book}.statisticalJournal`;
  try {
    const raw = JSON.parse(localStorage.getItem(key) ?? "null") as OldBrowserLine[] | null;
    return Array.isArray(raw) ? raw.filter((l) => (l.account ?? "") !== "" || (l.amount ?? "").trim() !== "" || (l.description ?? "").trim() !== "") : [];
  } catch {
    return [];
  }
}

export function StatisticalJournalPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const work = getBookWorkDate(book) ?? today();
  const loaded = useLoad(
    () => Promise.all([glAdvancedApi.statisticalAccounts(book), glApi.dimensions(book), glAdvancedApi.statJournalBatches(book)]),
    [book],
  );
  const [accounts = [], dimensions = [], batches = []] = loaded.data ?? [];
  const batch = params.get("batch") || batches[0]?.name || "";
  const shortcut = dimensions.filter((d) => !d.blocked).slice(0, 2);
  const [lines, setLines] = useState<JournalLine[]>([]);
  const [linesError, setLinesError] = useState<string | null>(null);
  const [linesLoading, setLinesLoading] = useState(false);
  const [save, setSave] = useState<SaveState>("saved");
  const [selected, setSelected] = useState<string | null>(null);
  const [asking, setAsking] = useState(false);
  const [done, setDone] = useState<number | null>(null);
  const runner = useRunAction();
  const latest = useRef<Map<string, JournalLine>>(new Map());
  const timers = useRef<Map<string, number>>(new Map());
  const inflight = useRef<Map<string, Promise<void>>>(new Map());

  const reloadLines = async (name: string) => {
    setLinesLoading(true);
    setLinesError(null);
    try {
      let server = await glAdvancedApi.statJournalLines(book, name);
      const old = takeOldBrowserLines(book);
      if (old.length > 0) {
        let no = server.reduce((m, l) => Math.max(m, l.line_no), 0);
        for (const o of old) {
          no += 10000;
          const amt = cleanAmount(o.amount ?? "");
          await glAdvancedApi.saveStatJournalLine(book, name, no, {
            posting_date: /^\d{4}-\d{2}-\d{2}$/.test(o.date ?? "") ? (o.date as string) : null,
            document_no: (o.document_no ?? "").trim(),
            account: o.account ?? "",
            description: (o.description ?? "").trim(),
            amount: isDecimal(amt) ? amt : null,
            dimensions: Object.entries(o.dims ?? {}).filter(([, v]) => v !== ""),
            expected_version: null,
          });
        }
        localStorage.removeItem(`ll.${book}.statisticalJournal`);
        server = await glAdvancedApi.statJournalLines(book, name);
      }
      const ls = server.map(fromServer);
      latest.current = new Map(ls.map((l) => [l.key, l]));
      setLines(ls.length > 0 ? ls : [blankLine(10000, work)]);
    } catch (e) {
      setLinesError(e instanceof Error ? e.message : String(e));
    } finally {
      setLinesLoading(false);
    }
  };

  useEffect(() => {
    if (batch) void reloadLines(batch);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [book, batch]);

  const persist = (key: string): Promise<void> => {
    const prev = inflight.current.get(key) ?? Promise.resolve();
    const next = prev.then(async () => {
      const l = latest.current.get(key);
      if (!l || (l.version === null && isBlank(l))) return;
      const amt = cleanAmount(l.amount);
      setSave("saving");
      try {
        const saved = await glAdvancedApi.saveStatJournalLine(book, batch, l.line_no, {
          posting_date: /^\d{4}-\d{2}-\d{2}$/.test(l.date) ? l.date : null,
          document_no: l.document_no.trim(),
          account: l.account,
          description: l.description.trim(),
          amount: isDecimal(amt) ? amt : null,
          dimensions: Object.entries(l.dims).filter(([, v]) => v !== ""),
          expected_version: l.version,
        });
        const cur = latest.current.get(key);
        if (cur) latest.current.set(key, { ...cur, version: saved.version });
        setLines((ls) => ls.map((x) => (x.key === key ? { ...x, version: saved.version } : x)));
        setSave("saved");
      } catch (e) {
        setSave("error");
        setLinesError(e instanceof Error ? e.message : String(e));
      }
    });
    inflight.current.set(key, next);
    return next;
  };

  const schedule = (key: string) => {
    const t = timers.current.get(key);
    if (t !== undefined) window.clearTimeout(t);
    timers.current.set(
      key,
      window.setTimeout(() => {
        timers.current.delete(key);
        void persist(key);
      }, 600),
    );
  };

  const flush = async () => {
    const keys = [...timers.current.keys()];
    keys.forEach((k) => window.clearTimeout(timers.current.get(k)));
    timers.current.clear();
    await Promise.all([...keys.map(persist), ...inflight.current.values()]);
  };

  useEffect(
    () => () => {
      const keys = [...timers.current.keys()];
      keys.forEach((k) => window.clearTimeout(timers.current.get(k)));
      timers.current.clear();
      keys.forEach((k) => void persist(k));
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [book, batch],
  );

  const patch = (key: string, p: Partial<JournalLine>) => {
    setLines((ls) =>
      ls.map((l) => {
        if (l.key !== key) return l;
        const merged = { ...l, ...p, version: latest.current.get(key)?.version ?? l.version };
        latest.current.set(key, merged);
        return merged;
      }),
    );
    schedule(key);
  };
  const filled = lines.filter((l) => !isBlank(l));
  const issue = filled.map(lineIssue).find((x) => x !== null) ?? null;
  const total = sumDecimals(filled.map((l) => cleanAmount(l.amount)).filter(isDecimal));
  const accountName = (no: string) => accounts.find((a) => a.no === no)?.name ?? "";

  const columns: LineColumn<JournalLine>[] = [
    {
      id: "date",
      header: "Posting Date",
      width: 130,
      render: (l) => (
        <CellText label="Posting Date" date required value={l.date} onChange={(v) => patch(l.key, { date: v })} onFocus={() => setSelected(l.key)} />
      ),
    },
    {
      id: "doc",
      header: "Document No.",
      width: 120,
      render: (l) => (
        <CellText
          label="Document No."
          required
          value={l.document_no}
          onChange={(v) => patch(l.key, { document_no: v })}
          onFocus={() => setSelected(l.key)}
        />
      ),
    },
    {
      id: "account",
      header: "Statistical Account No.",
      width: 140,
      render: (l) => (
        <CellLookup
          label="Statistical Account No."
          required
          options={accounts.filter((a) => !a.blocked).map((a) => ({ id: a.no, code: a.no, name: a.name }))}
          listTitle="Statistical Accounts"
          value={l.account || null}
          onPick={(v) =>
            patch(l.key, { account: String(v), description: l.description || accountName(String(v)) })
          }
          onNew={() => window.open(`${base(book)}/new`, "_blank")}
          onFocus={() => setSelected(l.key)}
        />
      ),
    },
    { id: "name", header: "Name", width: 180, render: (l) => accountName(l.account) },
    {
      id: "desc",
      header: "Description",
      width: 220,
      render: (l) => (
        <CellText label="Description" value={l.description} onChange={(v) => patch(l.key, { description: v })} onFocus={() => setSelected(l.key)} />
      ),
    },
    {
      id: "amount",
      header: "Amount",
      width: 110,
      align: "end",
      render: (l) => (
        <CellText
          label="Amount"
          amount
          required
          value={l.amount}
          invalid={l.amount.trim() !== "" && !isDecimal(cleanAmount(l.amount))}
          onChange={(v) => patch(l.key, { amount: v })}
          onFocus={() => setSelected(l.key)}
        />
      ),
    },
    ...shortcut.map((d) => ({
      id: `dim:${d.code}`,
      header: d.name || d.code,
      width: 130,
      render: (l: JournalLine) => (
        <CellChoice
          label={d.name || d.code}
          value={l.dims[d.code] ?? ""}
          choices={[
            { value: "", text: "" },
            ...Object.entries(d.values)
              .filter(([, v]) => !v.blocked)
              .map(([code, v]) => ({ value: code, text: `${code} ${v.name}` })),
          ]}
          onChange={(v) => patch(l.key, { dims: { ...l.dims, [d.code]: v } })}
          onFocus={() => setSelected(l.key)}
        />
      ),
    })),
  ];

  const addLine = () => {
    const last = lines[lines.length - 1];
    const l = blankLine(nextLineNo(lines), last?.date || work, last?.document_no ?? "");
    latest.current.set(l.key, l);
    setLines((ls) => [...ls, l]);
    setSelected(l.key);
  };
  const deleteLine = () =>
    runner.run(async () => {
      const target = lines.find((l) => l.key === selected);
      if (!target) return;
      const t = timers.current.get(target.key);
      if (t !== undefined) window.clearTimeout(t);
      timers.current.delete(target.key);
      await inflight.current.get(target.key);
      const persisted = latest.current.get(target.key)?.version ?? null;
      if (persisted !== null) await glAdvancedApi.deleteStatJournalLine(book, batch, target.line_no);
      latest.current.delete(target.key);
      setLines((ls) => {
        const next = ls.filter((l) => l.key !== target.key);
        return next.length > 0 ? next : [blankLine(10000, work)];
      });
      setSelected(null);
    }, "The line can't be deleted");

  const register = () =>
    runner.run(async () => {
      setAsking(false);
      await flush();
      const res = await glAdvancedApi.registerStatJournalBatch(book, batch);
      await reloadLines(batch);
      setDone(res.entry_nos.length);
    }, "The journal lines can't be registered");

  const batchChoices = batches.map((b) => ({ value: b.name, text: b.description ? `${b.name} ${b.description}` : b.name }));

  return (
    <>
      <DocumentPage
        caption="Statistical Accounts Journal"
        title={batch}
        save={save}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Register",
                icon: <CheckmarkCircleRegular />,
                disabled: runner.busy || filled.length === 0 || issue !== null,
                hint: issue ?? undefined,
                onClick: () => setAsking(true),
              },
            ],
          },
          {
            label: "Related",
            actions: [
              { label: "Statistical Accounts", icon: <NotebookRegular />, onClick: () => navigate(base(book)) },
              { label: "Ledger Entries", icon: <DocumentBulletListRegular />, onClick: () => navigate(entriesPath(book)) },
            ],
          },
        ]}
        loading={(loaded.loading && !loaded.data) || (linesLoading && lines.length === 0)}
        error={loaded.error}
        header={
          <>
            <FieldGrid
              left={
                <ChoiceField
                  label="Batch Name"
                  value={batch}
                  choices={batchChoices}
                  onChange={(v) => {
                    void flush().then(() => setParams({ batch: v }));
                  }}
                />
              }
            />
            {linesError && (
              <MessageBar intent="error">
                <MessageBarBody>{linesError}</MessageBarBody>
              </MessageBar>
            )}
            {issue && filled.length > 0 && (
              <MessageBar intent="warning">
                <MessageBarBody>{issue}</MessageBarBody>
              </MessageBar>
            )}
          </>
        }
        linesTitle="Lines"
        lineActions={[
          {
            label: "Line",
            actions: [
              { label: "New Line", icon: <AddRegular />, onClick: addLine },
              { label: "Delete Line", icon: <DeleteRegular />, disabled: selected === null || runner.busy, onClick: () => void deleteLine() },
            ],
          },
        ]}
        lines={
          <LinesGrid
            rows={lines}
            columns={columns}
            rowKey={(l) => l.key}
            selectedKey={selected}
            onSelect={(l) => setSelected(l.key)}
            keys={{ onAddRow: addLine }}
          />
        }
        totals={
          <FieldGrid
            left={<TextField label="Account Name" value={accountName(lines.find((l) => l.key === selected)?.account ?? "")} readOnly />}
            right={<TextField label="Total Amount" value={amount(total)} readOnly number />}
          />
        }
      />
      <ConfirmDialog open={asking} title="Register" busy={runner.busy} onYes={() => void register()} onNo={() => setAsking(false)}>
        {"Do you want to register the journal lines?"}
      </ConfirmDialog>
      <ConfirmDialog
        open={done !== null}
        title="Registered"
        onYes={() => {
          setDone(null);
          navigate(entriesPath(book));
        }}
        onNo={() => setDone(null)}
      >
        {`The journal lines were successfully registered (${done ?? 0} entries).\n\nDo you want to open the Statistical Ledger Entries?`}
      </ConfirmDialog>
      {runner.dialog}
    </>
  );
}

export function StatisticalLedgerEntriesPage() {
  const { book = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const account = params.get("account") ?? "";
  const loaded = useLoad(async () => {
    const list = await glAdvancedApi.statisticalAccounts(book);
    const chosen = account ? list.filter((a) => a.no === account) : list;
    const all = await Promise.all(chosen.map((a) => glAdvancedApi.statisticalEntries(book, a.no, FAR_DATE)));
    return { list, entries: all.flat().sort((x, y) => y.entry_no - x.entry_no) };
  }, [book, account]);
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<number | null>(null);
  const names = new Map((loaded.data?.list ?? []).map((a) => [a.no, a.name]));
  const q = query.trim().toLowerCase();
  const rows = (loaded.data?.entries ?? []).filter(
    (e) => q === "" || `${e.document_no} ${e.account} ${e.description}`.toLowerCase().includes(q),
  );
  const columns: Column<StatisticalEntry>[] = [
    { id: "date", header: "Posting Date", width: 110, sortValue: (r) => r.date, render: (r) => date(r.date) },
    { id: "doc", header: "Document No.", width: 120, sortValue: (r) => r.document_no, render: (r) => r.document_no },
    { id: "account", header: "Statistical Account No.", width: 140, sortValue: (r) => r.account, render: (r) => r.account },
    { id: "name", header: "Statistical Account Name", width: 200, render: (r) => names.get(r.account) ?? "" },
    { id: "desc", header: "Description", width: 240, render: (r) => r.description },
    { id: "amount", header: "Amount", width: 120, align: "end", render: (r) => amount(r.amount) },
    {
      id: "dims",
      header: "Dimensions",
      width: 200,
      render: (r) => r.dimensions.map(([d, v]) => `${d}: ${v}`).join(", "),
    },
    { id: "entry", header: "Entry No.", width: 90, align: "end", sortValue: (r) => r.entry_no, render: (r) => String(r.entry_no) },
  ];
  return (
    <ListPage
      caption="Statistical Ledger Entries"
      title={account ? `Statistical Ledger Entries · ${account}` : "Statistical Ledger Entries"}
      search={{ value: query, onChange: setQuery }}
      filterDefs={[
        {
          key: "account",
          label: "Statistical Account No.",
          kind: "choice",
          choices: (loaded.data?.list ?? []).map((a) => ({ value: a.no, text: `${a.no} ${a.name}` })),
        },
      ]}
      filters={{ account }}
      onFiltersChange={(f) => setParams(f.account ? { account: f.account } : {})}
      loading={loaded.loading && !loaded.data}
      error={loaded.error}
    >
      <DataTable
        label="Statistical Ledger Entries"
        rows={rows}
        columns={columns}
        rowKey={(r) => r.entry_no}
        selectedKey={selected}
        onSelect={(r) => setSelected(r.entry_no)}
      />
    </ListPage>
  );
}
