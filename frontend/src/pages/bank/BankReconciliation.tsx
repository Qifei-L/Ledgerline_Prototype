import { useEffect, useRef, useState } from "react";
import { Navigate, useNavigate, useParams } from "react-router-dom";
import {
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  Text,
  makeStyles,
  tokens,
} from "@fluentui/react-components";
import {
  ArrowDownloadRegular,
  ArrowRightRegular,
  BuildingBankRegular,
  CheckmarkCircleRegular,
  ClipboardTaskListLtrRegular,
  DeleteRegular,
  EyeOffRegular,
  EyeRegular,
  FilterRegular,
  ListRegular,
  TextBulletListSquareSearchRegular,
  LinkDismissRegular,
  LinkRegular,
  LightbulbRegular,
  SparkleRegular,
} from "@fluentui/react-icons";
import { bankApi, type BankEntry, type DraftLine, type ReconciliationDraft } from "../../api/bank";
import { ApiError } from "../../api/client";
import { glApi } from "../../api/gl";
import { amount, date, decimalText, parseDecimal, subtractDecimals, sumDecimals } from "../../lib/format";
import { isDecimal, normalizeNumberText } from "../../lib/decimal";
import { signedText } from "../../lib/ledger";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { DocumentPage } from "../../templates/DocumentPage";
import type { SaveState } from "../../templates/parts/PageHeader";
import { StyledText } from "../../templates/parts/Cells";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { AdjustmentDialog } from "./AdjustmentDialog";
import { ImportStatementDialog } from "./ImportStatementDialog";
import { PostReconciliationDialog } from "./PostReconciliationDialog";
import { TestReportDialog } from "./TestReportDialog";

const useStyles = makeStyles({
  parts: { display: "grid", gridTemplateColumns: "minmax(0, 1fr) minmax(0, 1fr)", columnGap: tokens.spacingHorizontalXL },
  part: { minWidth: 0, overflowX: "auto" },
  partTitle: { fontWeight: tokens.fontWeightSemibold, display: "block", marginBottom: tokens.spacingVerticalS },
  details: { maxWidth: "860px", width: "90vw" },
  detailsBody: { display: "grid", rowGap: tokens.spacingVerticalM },
});

const total = (values: string[]) => decimalText(sumDecimals(values.length ? values : ["0"]));

export function BankReconciliationPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const draftNo = Number(no);
  const [reload, setReload] = useState(0);
  const loaded = useLoad(async () => {
    const draft = await bankApi.draft(book, draftNo);
    const [entries, accounts, glAccounts, others] = await Promise.all([
      bankApi.entries(book, { bank_account_id: draft.bank_account, to: draft.statement_date }),
      bankApi.accounts(book),
      glApi.accounts(book),
      bankApi.draftsPage(book, { open: "true", limit: "100" }).then((p) => p.rows),
    ]);
    const elsewhere = new Map<number, string>();
    for (const o of others)
      if (o.draft_no !== draft.draft_no && o.bank_account === draft.bank_account && o.status === "open")
        for (const l of o.lines) for (const n of l.matched_entries) elsewhere.set(n, o.document_no);
    return { draft, entries, accounts, glAccounts, elsewhere };
  }, [book, draftNo, reload]);
  const [line, setLine] = useState<number | null>(null);
  const [ticked, setTicked] = useState<Set<number>>(new Set());
  const [dialog, setDialog] = useState<"import" | "post" | "test" | "adjust" | "delete" | "deleteLine" | "details" | null>(null);
  const [nonMatched, setNonMatched] = useState(false);
  const [busy, setBusy] = useState(false);
  const reversed = useWithdrawn("bank.reconciliation");
  const showReversed = reversed.show;
  const [error, setError] = useState<string | null>(null);
  const gone = error !== null && /reload the list|no longer exists|has been deleted/i.test(error);
  useEffect(() => {
    if (gone) setReload((n) => n + 1);
  }, [gone]);
  const [note, setNote] = useState<string | null>(null);

  const d = loaded.data?.draft ?? null;
  const openEntries = (loaded.data?.entries ?? []).filter((e) => e.reconciled_by === null);
  const account = loaded.data?.accounts.find((a) => a.id === d?.bank_account);
  const amt = (v: string | null | undefined) => amount(v, account?.currency);
  const entryByNo = new Map(openEntries.map((e) => [e.entry_no, e]));
  const signed = (e: BankEntry) => signedText(e.amount.amount, e.side);
  const matchedTo = new Map<number, number>();
  for (const l of d?.lines ?? []) for (const n of l.matched_entries) matchedTo.set(n, l.line_no);
  const elsewhere = loaded.data?.elsewhere ?? new Map<number, string>();
  const applied = (l: DraftLine) =>
    total(l.matched_entries.map((n) => entryByNo.get(n)).filter((e): e is BankEntry => !!e).map(signed));
  const difference = (l: DraftLine) =>
    l.adjustment ? "0" : decimalText(subtractDecimals(parseDecimal(l.signed_amount), parseDecimal(applied(l))));
  const isReversed = (e: BankEntry) => e.reversed_by !== null || e.reverses !== null;
  const allLines = d?.lines ?? [];
  const lines = nonMatched ? allLines.filter((l) => parseDecimal(difference(l)).units !== 0n) : allLines;
  const entries = openEntries.filter(
    (e) => (showReversed || !isReversed(e)) && (!nonMatched || (!matchedTo.has(e.entry_no) && !elsewhere.has(e.entry_no))),
  );
  const current = lines.find((l) => l.line_no === line) ?? lines[0] ?? null;

  const act = async (what: () => Promise<ReconciliationDraft | void>, message?: string) => {
    setBusy(true);
    setError(null);
    setNote(null);
    try {
      await what();
      setReload((n) => n + 1);
      if (message) setNote(message);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setReload((n) => n + 1);
    } finally {
      setBusy(false);
    }
  };

  type Head = { document_no?: string; statement_date?: string; statement_ending_balance?: string };
  const [head, setHead] = useState<Head>({});
  const [headProblem, setHeadProblem] = useState<Head>({});
  const [headSave, setHeadSave] = useState<SaveState>("saved");
  const headRef = useRef<Head>({});
  headRef.current = head;
  const latest = useRef<ReconciliationDraft | null>(null);
  if (d && (latest.current === null || latest.current.draft_no !== d.draft_no || (d.version ?? 0) >= (latest.current.version ?? 0)))
    latest.current = d;
  const shownHead = latest.current ?? { document_no: "", statement_date: "", statement_ending_balance: "0" };
  const headQueue = useRef<Promise<void>>(Promise.resolve());
  const saveHead = () => {
    headQueue.current = headQueue.current.then(() => saveHeadRef.current());
  };
  const saveHeadRef = useRef<() => Promise<void>>(async () => undefined);
  const headKey = JSON.stringify(head);
  useEffect(() => {
    if (headKey === "{}") return;
    setHeadSave("saving");
    const t = window.setTimeout(saveHead, 800);
    return () => window.clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [headKey]);
  useEffect(
    () => () => {
      if (Object.keys(headRef.current).length > 0) saveHead();
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );
  saveHeadRef.current = async () => saveHeadNow();
  const saveHeadNow = async () => {
    const d = latest.current;
    const head = headRef.current;
    if (!d || d.status !== "open") return;
    const body: { document_no?: string; statement_date?: string; statement_ending_balance?: string } = {};
    const problems: Head = {};
    if (head.document_no !== undefined && head.document_no.trim() !== d.document_no) {
      if (head.document_no.trim() === "") problems.document_no = "Statement No. must have a value.";
      else body.document_no = head.document_no.trim();
    }
    if (head.statement_date !== undefined && head.statement_date !== d.statement_date) {
      if (head.statement_date === "") problems.statement_date = "Statement Date must have a value.";
      else body.statement_date = head.statement_date;
    }
    if (head.statement_ending_balance !== undefined) {
      const t = normalizeNumberText(head.statement_ending_balance);
      if (t === "" || !isDecimal(t)) problems.statement_ending_balance = "Enter a number.";
      else if (decimalText(subtractDecimals(parseDecimal(t), parseDecimal(d.statement_ending_balance))) !== "0")
        body.statement_ending_balance = t;
    }
    setHeadProblem(problems);
    if (Object.keys(problems).length > 0) {
      setHeadSave("error");
      return;
    }
    const sent = { ...head };
    const clearSent = () =>
      setHead((h) => {
        const next = { ...h };
        for (const k of Object.keys(sent) as (keyof Head)[]) if (next[k] === sent[k]) delete next[k];
        return next;
      });
    if (Object.keys(body).length === 0) {
      clearSent();
      setHeadSave("saved");
      return;
    }
    setHeadSave("saving");
    setError(null);
    setNote(null);
    try {
      latest.current = await bankApi.updateDraftHeader(book, draftNo, { ...body, expected_version: d.version ?? null });
      clearSent();
      setHeadSave("saved");
      setReload((n) => n + 1);
    } catch (e) {
      const message = e instanceof Error ? e.message : String(e);
      const conflict = e instanceof ApiError && e.status === 409;
      setHeadSave(conflict ? "saved" : "error");
      setHead({});
      setError(
        conflict
          ? `Bank Acc. Reconciliation ${d.document_no} was changed in another window, so your change was not saved. The page now shows the latest version; make your change again if you still need it.`
          : message,
      );
      setReload((n) => n + 1);
    }
  };

  const matchManually = () =>
    act(async () => {
      if (!current) return;
      const nos = [...new Set([...current.matched_entries, ...ticked])];
      const r = await bankApi.matchLine(book, draftNo, current.line_no, nos);
      setTicked(new Set());
      return r;
    });
  const matchAutomatically = () =>
    act(async () => {
      const suggestions = await bankApi.autoMatch(book, draftNo, 3);
      const byLine = new Map<number, number[]>();
      for (const m of suggestions) byLine.set(m.line_no, [...(byLine.get(m.line_no) ?? []), m.entry_no]);
      let last: ReconciliationDraft | undefined;
      for (const [lineNo, nos] of byLine) {
        const before = d?.lines.find((l) => l.line_no === lineNo)?.matched_entries ?? [];
        last = await bankApi.matchLine(book, draftNo, lineNo, [...new Set([...before, ...nos])]);
      }
      setNote(`${byLine.size} statement line(s) matched.`);
      return last;
    });
  const suggestLines = () =>
    act(async () => {
      const made = await bankApi.suggestLines(book, draftNo, { from: null, to: null });
      setNote(`${made.length} line(s) suggested.`);
    });

  const lineLook = (l: DraftLine) => (l.matched_entries.length > 0 ? "favorable" : "standard");
  const entryLook = (e: BankEntry) => (matchedTo.has(e.entry_no) ? "favorable" : "standard");
  const lineColumns: Column<DraftLine>[] = [
    { id: "no", header: "Statement Line No.", width: 80, align: "end", render: (l) => String(l.line_no) },
    { id: "date", header: "Transaction Date", width: 100, render: (l) => <StyledText look={lineLook(l)}>{date(l.transaction_date)}</StyledText> },
    { id: "doc", header: "Document No.", width: 100, render: (l) => l.reference },
    { id: "desc", header: "Description", width: 180, render: (l) => <StyledText look={lineLook(l)}>{l.description}</StyledText> },
    {
      id: "amount",
      header: "Statement Amount",
      width: 110,
      align: "end",
      render: (l) => <StyledText look={lineLook(l)}>{amt(l.signed_amount)}</StyledText>,
    },
    { id: "applied", header: "Applied Amount", width: 110, align: "end", render: (l) => amt(applied(l)) },
    { id: "diff", header: "Difference", width: 100, align: "end", render: (l) => amt(difference(l)) },
    { id: "n", header: "Applied Entries", width: 80, align: "end", render: (l) => String(l.matched_entries.length) },
    {
      id: "adj",
      header: "G/L Account",
      width: 180,
      render: (l) => {
        const a = loaded.data?.glAccounts.find((x) => x.id === l.adjustment?.offset_account);
        return a ? `${a.code} · ${a.name}` : "";
      },
    },
  ];
  const entryColumns: Column<BankEntry>[] = [
    {
      id: "applied",
      header: "Applied",
      width: 60,
      render: (e) => {
        const on = matchedTo.has(e.entry_no);
        return (
          <Checkbox
            aria-label="Applied"
            checked={on || ticked.has(e.entry_no)}
            disabled={on || elsewhere.has(e.entry_no)}
            onChange={(_, v) => {
              const next = new Set(ticked);
              if (v.checked) next.add(e.entry_no);
              else next.delete(e.entry_no);
              setTicked(next);
            }}
          />
        );
      },
    },
    { id: "date", header: "Posting Date", width: 100, render: (e) => <StyledText look={entryLook(e)}>{date(e.posting_date)}</StyledText> },
    { id: "doc", header: "Document No.", width: 100, render: (e) => <StyledText look={entryLook(e)}>{e.document_no}</StyledText> },
    { id: "desc", header: "Description", width: 180, render: (e) => <StyledText look={entryLook(e)}>{e.memo}</StyledText> },
    { id: "amount", header: "Amount", width: 110, align: "end", render: (e) => <StyledText look={entryLook(e)}>{amt(signed(e))}</StyledText> },
    {
      id: "statement",
      header: "Statement No.",
      width: 90,
      align: "end",
      render: (e) => (matchedTo.has(e.entry_no) ? (d?.document_no ?? "") : (elsewhere.get(e.entry_no) ?? "")),
    },
    {
      id: "line",
      header: "Statement Line No.",
      width: 90,
      align: "end",
      render: (e) => (matchedTo.has(e.entry_no) ? String(matchedTo.get(e.entry_no)) : ""),
    },
  ];

  const totalBalance = decimalText(sumDecimals([d?.opening_balance ?? "0", ...allLines.map((l) => l.signed_amount)]));
  const totalDiff = total(allLines.map(difference));
  const balance = account?.book_balance.amount ?? "0";
  const outstanding = total(openEntries.filter((e) => !isReversed(e) && !matchedTo.has(e.entry_no)).map(signed));
  const toReconcile = total(entries.map(signed));
  const detailEntries = current ? current.matched_entries.map((n) => entryByNo.get(n)).filter((e): e is BankEntry => !!e) : [];
  const open = d?.status === "open";
  const postedNo = d && typeof d.status === "object" ? d.status.posted : null;
  if (postedNo !== null) return <Navigate to={`${bookPath}/bank/statements`} {...selectAfterPost(String(postedNo))} />;

  return (
    <>
      <DocumentPage
        caption="Bank Acc. Reconciliation"
        title={d && account ? `${account.code} · ${shownHead.document_no}` : ""}
        save={open ? headSave : undefined}
        // Tabs from page 379 (Promoted), in its order. BACKEND-GAP(missing): Post and Print (no
        // statement print), Transfer to General Journal (no general journal; Transfer Difference to
        // Account posts the line on Post instead).
        groups={[
          {
            label: "Process",
            actions: [
              { label: "Suggest Lines...", icon: <LightbulbRegular />, disabled: busy || !open, onClick: () => void suggestLines() },
              {
                label: "Transfer Difference to Account...",
                icon: <ArrowRightRegular />,
                disabled: busy || !open || !current || current.matched_entries.length > 0,
                onClick: () => setDialog("adjust"),
              },
            ],
          },
          {
            label: "Posting",
            actions: [
              { label: "Post", icon: <CheckmarkCircleRegular />, disabled: busy || !open, onClick: () => setDialog("post") },
              { label: "Test Report", icon: <ClipboardTaskListLtrRegular />, disabled: busy, onClick: () => setDialog("test") },
            ],
          },
          {
            label: "Bank",
            actions: [
              {
                label: "Import Bank Statement",
                icon: <ArrowDownloadRegular />,
                disabled: busy || !open,
                onClick: () => setDialog("import"),
              },
              {
                label: "Card",
                icon: <BuildingBankRegular />,
                disabled: !d,
                onClick: () => d && navigate(`${bookPath}/bank/accounts/${d.bank_account}`),
              },
            ],
          },
          {
            label: "Matching",
            actions: [
              {
                label: "Match Manually",
                icon: <LinkRegular />,
                disabled: busy || !open || !current || ticked.size === 0,
                onClick: () => void matchManually(),
              },
              {
                label: "Match Automatically",
                icon: <SparkleRegular />,
                disabled: busy || !open || allLines.length === 0,
                onClick: () => void matchAutomatically(),
              },
              {
                label: "Remove Match",
                icon: <LinkDismissRegular />,
                disabled: busy || !open || !current || (current.matched_entries.length === 0 && !current.adjustment),
                onClick: () =>
                  void act(() =>
                    current!.adjustment
                      ? bankApi.clearAdjustment(book, draftNo, current!.line_no)
                      : bankApi.unmatchLine(book, draftNo, current!.line_no),
                  ),
              },
              {
                label: "Match Details",
                icon: <TextBulletListSquareSearchRegular />,
                disabled: !current || current.matched_entries.length === 0,
                onClick: () => setDialog("details"),
              },
            ],
          },
          {
            label: "Show",
            actions: [
              {
                label: "Show All",
                icon: <ListRegular />,
                disabled: !nonMatched,
                onClick: () => setNonMatched(false),
              },
              {
                label: "Show Reversed Entries",
                icon: <EyeRegular />,
                disabled: showReversed,
                onClick: () => reversed.set(true),
              },
              {
                label: "Hide Reversed Entries",
                icon: <EyeOffRegular />,
                disabled: !showReversed,
                onClick: () => reversed.set(false),
              },
              {
                label: "Show Nonmatched",
                icon: <FilterRegular />,
                disabled: nonMatched,
                onClick: () => setNonMatched(true),
              },
            ],
          },
          {
            label: "Manage",
            actions: [
              {
                label: "Delete Line",
                icon: <DeleteRegular />,
                disabled: busy || !open || !current,
                onClick: () => setDialog("deleteLine"),
              },
              { label: "Delete", icon: <DeleteRegular />, disabled: busy || !open, onClick: () => setDialog("delete") },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error ?? (d?.status === "cancelled" ? `Bank Acc. Reconciliation ${d.document_no} has been deleted.` : null)}
        header={
          d && (
            <>
              {(error || note) && (
                <MessageBar intent={error ? "error" : "success"}>
                  <MessageBarBody>
                    {gone
                      ? `Bank Acc. Reconciliation ${shownHead.document_no} is no longer open. It was posted or deleted in another window, so your change was not saved.`
                      : (error ?? note)}
                  </MessageBarBody>
                </MessageBar>
              )}
              <FastTab title="General">
                <FieldGrid
                  left={
                    <>
                      <TextField label="Bank Account No." value={account ? `${account.code} ${account.name}` : ""} readOnly />
                      <TextField
                        label="Statement No."
                        value={head.document_no ?? shownHead.document_no}
                        onChange={open ? (v) => setHead((h) => ({ ...h, document_no: v })) : undefined}
                        onCommit={() => void saveHead()}
                        problem={headProblem.document_no ?? null}
                      />
                      <TextField
                        label="Statement Date"
                        type={open ? "date" : undefined}
                        value={open ? (head.statement_date ?? shownHead.statement_date) : date(d.statement_date)}
                        onChange={open ? (v) => setHead((h) => ({ ...h, statement_date: v })) : undefined}
                        onCommit={() => void saveHead()}
                        problem={headProblem.statement_date ?? null}
                      />
                    </>
                  }
                  right={
                    <>
                      <TextField label="Balance Last Statement" value={amt(d.opening_balance)} readOnly number />
                      <TextField
                        label="Statement Ending Balance"
                        value={head.statement_ending_balance ?? amt(shownHead.statement_ending_balance)}
                        onChange={open ? (v) => setHead((h) => ({ ...h, statement_ending_balance: v })) : undefined}
                        onCommit={() => void saveHead()}
                        problem={headProblem.statement_ending_balance ?? null}
                        number
                      />
                    </>
                  }
                />
              </FastTab>
            </>
          )
        }
        linesTitle=" "
        lines={
          <div className={s.parts}>
            <div className={s.part}>
              <Text className={s.partTitle}>Bank Statement Lines</Text>
              <DataTable
                label="Bank Statement Lines"
                rows={lines}
                columns={lineColumns}
                rowKey={(l) => l.line_no}
                selectedKey={current?.line_no ?? null}
                onSelect={(l) => setLine(l.line_no)}
              />
            </div>
            <div className={s.part}>
              <Text className={s.partTitle}>Bank Account Ledger Entries</Text>
              <DataTable label="Bank Account Ledger Entries" rows={entries} columns={entryColumns} rowKey={(e) => e.entry_no} />
            </div>
          </div>
        }
        totals={
          <FieldGrid
            left={
              <>
                <TextField label="Total Balance" value={amt(totalBalance)} readOnly number />
                <TextField label="Total Difference" value={amt(totalDiff)} readOnly number />
              </>
            }
            right={
              <>
                <TextField label="Balance" value={amt(balance)} readOnly number />
                <TextField label="Total on Outstanding Bank Transactions" value={amt(outstanding)} readOnly number />
                <TextField label="Balance To Reconcile" value={amt(toReconcile)} readOnly number />
              </>
            }
          />
        }
      />
      <ImportStatementDialog
        book={book}
        open={dialog === "import"}
        draftNo={draftNo}
        bankAccountId={d?.bank_account}
        currency={account?.currency ?? ""}
        onDone={(message) => {
          setDialog(null);
          void act(async () => undefined, message);
        }}
        onClose={() => setDialog(null)}
      />
      <Dialog open={dialog === "details"} onOpenChange={(_, v) => !v.open && setDialog(null)}>
        <DialogSurface className={s.details}>
          <DialogBody>
            <DialogTitle>Match Details</DialogTitle>
            <DialogContent className={s.detailsBody}>
              {current && (
                <FieldGrid
                  left={
                    <>
                      <TextField label="Transaction Date" value={date(current.transaction_date)} readOnly />
                      <TextField label="Description" value={current.description} readOnly />
                    </>
                  }
                  right={
                    <>
                      <TextField label="Statement Amount" value={amt(current.signed_amount)} readOnly number />
                      <TextField label="Applied Amount" value={amt(applied(current))} readOnly number />
                      <TextField label="Difference" value={amt(difference(current))} readOnly number />
                    </>
                  }
                />
              )}
              {/* BACKEND-GAP(field): Business Central shows the match message (Payment Matching
                  Details, e.g. how the line was matched); a draft line only has matched_entries. */}
              <Text className={s.partTitle}>Bank Account Ledger Entry</Text>
              <DataTable
                label="Bank Account Ledger Entry"
                rows={detailEntries}
                columns={entryColumns.filter((c) => c.id !== "applied" && c.id !== "line")}
                rowKey={(e) => e.entry_no}
              />
            </DialogContent>
            <DialogActions>
              <Button appearance="primary" onClick={() => setDialog(null)}>
                Close
              </Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
      <TestReportDialog book={book} draftNo={dialog === "test" ? draftNo : null} onClose={() => setDialog(null)} />
      <AdjustmentDialog
        book={book}
        line={dialog === "adjust" ? current : null}
        accounts={loaded.data?.glAccounts ?? []}
        onSave={(body) => {
          setDialog(null);
          void act(() => bankApi.setAdjustment(book, draftNo, current!.line_no, body));
        }}
        onClose={() => setDialog(null)}
      />
      <PostReconciliationDialog
        book={book}
        draft={dialog === "post" ? d : null}
        onDone={(statementNo) => navigate(`${bookPath}/bank/statements`, selectAfterPost(String(statementNo)))}
        onFailed={(message) => {
          setDialog(null);
          setNote(null);
          setError(message);
        }}
        onClose={() => setDialog(null)}
      />
      <ConfirmDialog
        open={dialog === "deleteLine" && current !== null}
        title="Delete Line"
        busy={busy}
        onYes={() => {
          const lineNo = current!.line_no;
          setDialog(null);
          setLine(null);
          void act(
            () =>
              bankApi.deleteDraftLine(book, draftNo, lineNo).catch((e: unknown) => {
                if (e instanceof Error && /not found/i.test(e.message))
                  throw new Error(
                    `Statement line ${lineNo} is no longer on this reconciliation. It may have been deleted in another window. The lines below are up to date.`,
                  );
                throw e;
              }),
            `Statement line ${lineNo} was deleted.`,
          );
        }}
        onNo={() => setDialog(null)}
      >
        {current
          ? `Do you want to delete the statement line ${date(current.transaction_date)} ${current.description || current.reference} ${amt(current.signed_amount)}?` +
            (current.matched_entries.length > 0 || current.adjustment
              ? `\n\nIts ${current.adjustment ? "adjustment" : `match to ${current.matched_entries.length} bank ledger entr${current.matched_entries.length === 1 ? "y" : "ies"}`} is removed as well.`
              : "")
          : ""}
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete"
        busy={busy}
        onYes={() =>
          void act(async () => {
            await bankApi.cancelDraft(book, draftNo);
            navigate(`${bookPath}/bank/reconciliations`, { replace: true });
          })
        }
        onNo={() => setDialog(null)}
      >
        {`Do you want to delete reconciliation ${d?.document_no ?? ""}?`}
      </ConfirmDialog>
    </>
  );
}
