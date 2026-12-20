import { useState } from "react";
import { useLocation, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody } from "@fluentui/react-components";
import { ArrowUndoRegular, DocumentSearchRegular } from "@fluentui/react-icons";
import { bankApi, type BankEntryRow } from "../../api/bank";
import { amount, date, parseDecimal } from "../../lib/format";
import { signedText } from "../../lib/ledger";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { DrillFilterBar } from "../../templates/parts/DrillFilterBar";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { ReverseEntryDialog } from "./ReverseEntryDialog";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

export function BankLedgerEntriesPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const accountParam = params.get("bank_account");
  const accountId = accountParam === null ? undefined : Number(accountParam);
  const [reload, setReload] = useState(0);
  const withdrawn = useWithdrawn("bank.entries");
  const list = usePagedList(
    (q) => bankApi.entriesPage(book, { bank_account_id: accountId, ...withdrawn.query, ...q }),
    [book, accountId, reload, withdrawn.show],
  );
  const loaded = useLoad(() => bankApi.accounts(book), [book]);
  const posted = useSelectAfterPost();
  const navNotice = (useLocation().state as { notice?: string } | null)?.notice ?? null;
  const [reverseNotice, setReverseNotice] = useState<string | null>(null);
  const notice = reverseNotice ?? navNotice;
  const [selected, setSelected] = useState<number | null>(posted === null ? null : Number(posted));
  const [reversing, setReversing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const statementIds = [...new Set(list.rows.map((e) => e.reconciled_by).filter((n): n is number => n !== null))].sort();
  const statements = useLoad(
    () =>
      Promise.all(statementIds.map((n) => bankApi.statement(book, n).catch(() => null))).then(
        (all) => new Map(all.filter((x) => x !== null).map((x) => [x.statement_no, x.document_no])),
      ),
    [book, statementIds.join(",")],
  );
  const statementNo = (n: number | null) => (n === null ? "" : (statements.data?.get(n) ?? ""));
  const accounts = loaded.data ?? [];
  const accountById = new Map(accounts.map((a) => [a.id, a]));
  const account = accountId === undefined ? undefined : accountById.get(accountId);
  const rows = list.rows;
  const del = useDeletePosted(book);
  const deleteBlock = (e: BankEntryRow) =>
    e.reversed_by !== null ? "This entry has already been reversed." : e.reverses !== null ? "This entry is itself a reversal." : null;
  const current = rows.find((e) => e.entry_no === selected) ?? rows[0] ?? null;
  const reverseBlock = (e: BankEntryRow) =>
    e.reconciled_by !== null
      ? `Entry ${e.entry_no} (${e.document_no}) is reconciled on ${statementNo(e.reconciled_by) ? `bank statement ${statementNo(e.reconciled_by)}` : "a bank statement"}. Undo the statement first.`
      : deleteBlock(e);
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
    { key: "unreconciled_only", label: "Open", kind: "choice", choices: [{ value: "true", text: "Open only" }] },
  ];
  const sideAmount = (e: BankEntryRow, side: "debit" | "credit") =>
    e.side === side && parseDecimal(e.amount.amount).units !== 0n ? amount(e.amount.amount, e.amount.currency) : "";

  // BACKEND-GAP(field): Document Type, Bal. Account Type / No., Remaining Amount (page 372): a bank
  // entry from GET bank/entries has none of them.
  const columns: Column<BankEntryRow>[] = [
    { id: "date", header: "Posting Date", width: 90, render: (e) => date(e.posting_date) },
    { id: "doc", header: "Document No.", width: 120, render: (e) => e.document_no },
    { id: "acc", header: "Bank Account No.", width: 90, render: (e) => accountById.get(e.bank_account)?.code ?? "" },
    { id: "desc", header: "Description", width: 120, render: (e) => e.memo },
    { id: "cur", header: "Currency Code", width: 80, defaultHidden: true, render: (e) => e.amount.currency },
    { id: "amount", header: "Amount", width: 95, align: "end", render: (e) => amount(signedText(e.amount.amount, e.side), e.amount.currency) },
    { id: "debit", header: "Debit Amount", width: 100, align: "end", defaultHidden: true, render: (e) => sideAmount(e, "debit") },
    { id: "credit", header: "Credit Amount", width: 100, align: "end", defaultHidden: true, render: (e) => sideAmount(e, "credit") },
    { id: "running", header: "Running Balance", width: 110, align: "end", render: (e) => amount(e.running_balance, e.amount.currency) },
    {
      id: "lcy",
      header: "Amount (LCY)",
      width: 95,
      align: "end",
      render: (e) => amount(signedText(e.base_amount.amount, e.side)),
    },
    {
      id: "open",
      header: "Open",
      width: 56,
      render: (e) => <ReadOnlyCheck checked={e.reconciled_by === null && e.reversed_by === null && e.reverses === null} label="Open" />,
    },
    {
      id: "reversed",
      header: "Reversed",
      width: 70,
      render: (e) => <ReadOnlyCheck checked={e.reversed_by !== null || e.reverses !== null} label="Reversed" />,
    },
    {
      id: "revby",
      header: "Reversed by Entry No.",
      width: 110,
      align: "end",
      defaultHidden: true,
      render: (e) => (e.reversed_by === null ? "" : String(e.reversed_by)),
    },
    {
      id: "reventry",
      header: "Reversed Entry No.",
      width: 110,
      align: "end",
      defaultHidden: true,
      render: (e) => (e.reverses === null ? "" : String(e.reverses)),
    },
    {
      id: "stmt",
      header: "Statement No.",
      width: 100,
      defaultHidden: true,
      render: (e) => statementNo(e.reconciled_by),
    },
    { id: "no", header: "Entry No.", width: 70, align: "end", render: (e) => String(e.entry_no) },
  ];

  return (
    <>
      <ListPage
        caption={account ? `${account.code} · ${account.name}` : "Bank Account Ledger Entries"}
        title="Bank Account Ledger Entries"
        list={list}
        filterDefs={filterDefs}
        quick={[withdrawn.action]}
        // Tabs from page 372 (Promoted). BACKEND-GAP(missing): Dimensions / Set Dimension Filter (a
        // bank entry has no dimensions), Check Ledger Entries (no checks): nothing in the backend.
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Find entries...",
                icon: <DocumentSearchRegular />,
                disabled: !current,
                onClick: () =>
                  current && navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.document_no)}`),
              },
              {
                label: "Reverse Transaction...",
                icon: <ArrowUndoRegular />,
                disabled: !current || reverseBlock(current) !== null,
                hint: current ? (reverseBlock(current) ?? undefined) : undefined,
                onClick: () => setReversing(true),
              },
              del.action(current ? txText(current.gl_tx) : null, current?.document_no, current ? deleteBlock(current) : null),
            ],
          },
        ]}
        factbox={
          current ? (
            <FactBoxPane>
              <RelatedGlEntriesFactBox
                book={book}
                txs={[current.gl_tx]}
                onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${tx}`)}
              />
            </FactBoxPane>
          ) : undefined
        }
        error={list.error ?? loaded.error}
      >
        <DrillFilterBar
          filters={[accountId !== undefined ? (account ? `${account.code} · ${account.name}` : `#${accountId}`) : null]}
          onClear={() => navigate(`${bookPath}/bank/entries`)}
        />
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {notice && !error && (
          <MessageBar intent="success">
            <MessageBarBody>{notice}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Bank Account Ledger Entries"
          layoutKey="bank.entries"
          rows={rows}
          columns={columns}
          rowKey={(e) => e.entry_no}
          selectedKey={current?.entry_no ?? null}
          onSelect={(e) => setSelected(e.entry_no)}
          paging={list}
          rowActions={(e) => [del.action(txText(e.gl_tx), e.document_no, deleteBlock(e))]}
        />
      </ListPage>
      {del.dialog}
      <ReverseEntryDialog
        entry={reversing ? current : null}
        reverse={async (reversalDate, memo) => {
          if (!current) return;
          const written = await bankApi.reverseEntry(book, current.entry_no, { reversal_date: reversalDate, memo });
          setReversing(false);
          setError(null);
          const accs = [...new Set(written.map((w) => accountById.get(w.bank_account)?.code).filter((c): c is string => !!c))];
          setReverseNotice(
            `Transaction ${current.document_no} is reversed on ${date(reversalDate)}. ${written.length} reversing bank ${written.length === 1 ? "entry was" : "entries were"} posted${accs.length > 0 ? ` to ${accs.join(" and ")}` : ""}.`,
          );
          setSelected(written[written.length - 1]?.entry_no ?? null);
          setReload((n) => n + 1);
        }}
        onClose={() => setReversing(false)}
      />
    </>
  );
}
