import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, CheckmarkCircleRegular, DeleteRegular, EditRegular } from "@fluentui/react-icons";
import { bankApi, type ReconciliationDraft } from "../../api/bank";
import { amount, date } from "../../lib/format";
import { today } from "../../lib/period";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, TextField } from "../../templates/parts/Field";
import { PostReconciliationDialog } from "./PostReconciliationDialog";
import { isDecimal } from "../../lib/decimal";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

export function BankReconciliationsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const accountParam = params.get("bank_account");
  const accountId = accountParam === null ? undefined : Number(accountParam);
  const [reload, setReload] = useState(0);
  const list = usePagedList(
    (q) => bankApi.draftsPage(book, { bank_account_id: accountId, open: "true", ...q }),
    [book, accountId, reload],
  );
  const loaded = useLoad(() => bankApi.accounts(book), [book, reload]);
  const [selected, setSelected] = useState<number | null>(null);
  const [dialog, setDialog] = useState<"new" | "post" | "delete" | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [newAccount, setNewAccount] = useState("");
  const [newDate, setNewDate] = useState(today());
  const [newBalance, setNewBalance] = useState("");
  const [newNo, setNewNo] = useState("");
  const [newError, setNewError] = useState<{ field: "no" | "date" | "balance" | null; text: string } | null>(null);

  const accounts = loaded.data ?? [];
  const accountById = new Map(accounts.map((a) => [a.id, a]));
  const rows = list.rows;
  const current = rows.find((d) => d.draft_no === selected) ?? rows[0] ?? null;
  const open = (d: ReconciliationDraft) => navigate(`${bookPath}/bank/reconciliations/${d.draft_no}`);

  const create = async () => {
    if (newNo.trim().length > 20) {
      setNewError({ field: "no", text: `The statement no. has ${newNo.trim().length} characters; it can have at most 20. Enter a shorter statement no.` });
      return;
    }
    setBusy(true);
    setError(null);
    setNewError(null);
    try {
      const d = await bankApi.createDraft(book, {
        bank_account: Number(newAccount),
        document_no: newNo.trim() || null,
        statement_date: newDate,
        statement_ending_balance: newBalance.trim() || "0",
        lines: [],
      });
      navigate(`${bookPath}/bank/reconciliations/${d.draft_no}`);
    } catch (e) {
      const text = e instanceof Error ? e.message : String(e);
      const lower = text.toLowerCase();
      const field = lower.includes("statement no") ? "no" : lower.includes("ending balance") ? "balance" : lower.includes("statement date") ? "date" : null;
      setNewError({ field, text });
    } finally {
      setBusy(false);
    }
  };
  const remove = async () => {
    if (!current) return;
    setBusy(true);
    try {
      await bankApi.cancelDraft(book, current.draft_no);
      setReload((n) => n + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setDialog(null);
    }
  };

  const columns: Column<ReconciliationDraft>[] = [
    { id: "acc", header: "Bank Account No.", width: 120, render: (d) => accountById.get(d.bank_account)?.code ?? "" },
    { id: "name", header: "Bank Account Name", width: 200, render: (d) => accountById.get(d.bank_account)?.name ?? "" },
    {
      id: "no",
      header: "Statement No.",
      width: 100,
      render: (d) => (
        <Link className={s.link} onClick={() => open(d)}>
          {d.document_no}
        </Link>
      ),
    },
    { id: "date", header: "Statement Date", width: 110, render: (d) => date(d.statement_date) },
    { id: "last", header: "Balance Last Statement", width: 150, align: "end", render: (d) => amount(d.opening_balance) },
    {
      id: "end",
      header: "Statement Ending Balance",
      width: 160,
      align: "end",
      render: (d) => amount(d.statement_ending_balance),
    },
  ];

  const accountChoices = [
    { value: "", text: "" },
    ...accounts.filter((a) => !a.blocked).map((a) => ({ value: String(a.id), text: `${a.code} ${a.name}` })),
  ];

  return (
    <>
      <ListPage
        caption="Bank Acc. Reconciliations"
        title="Bank Acc. Reconciliations"
        quick={[
          {
            label: "New",
            icon: <AddRegular />,
            onClick: () => {
              setNewAccount(accountId !== undefined ? String(accountId) : "");
              setNewBalance("");
              setNewNo("");
              setNewError(null);
              setDialog("new");
            },
          },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => setDialog("delete") },
        ]}
        list={list}
        // Tabs from page 388 (Promoted). BACKEND-GAP(missing): Post and Print (no statement print).
        groups={[
          {
            label: "Posting",
            actions: [
              { label: "Post", icon: <CheckmarkCircleRegular />, disabled: !current || busy, onClick: () => setDialog("post") },
            ],
          },
        ]}
        error={list.error ?? loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Bank Acc. Reconciliations"
          rows={rows}
          columns={columns}
          rowKey={(d) => d.draft_no}
          selectedKey={current?.draft_no ?? null}
          onSelect={(d) => setSelected(d.draft_no)}
          onOpen={open}
          paging={list}
        />
      </ListPage>
      <ConfirmDialog
        open={dialog === "new"}
        title="Bank Acc. Reconciliation"
        busy={busy}
        canConfirm={newAccount !== "" && newDate !== "" && (newBalance.trim() === "" || isDecimal(newBalance))}
        onYes={() => void create()}
        onNo={() => setDialog(null)}
        yesLabel="OK"
        noLabel="Cancel"
      >
        {"Start a reconciliation for which statement?"}
        <div className={s.body}>
          {newError && newError.field === null && (
            <MessageBar intent="error">
              <MessageBarBody>{newError.text}</MessageBarBody>
            </MessageBar>
          )}
          <ChoiceField
            label="Bank Account No."
            value={newAccount}
            choices={accountChoices}
            onChange={(v) => {
              setNewAccount(v);
              setNewError(null);
            }}
          />
          <TextField
            label="Statement No."
            value={newNo}
            onChange={(v) => {
              setNewNo(v);
              if (newError?.field === "no") setNewError(null);
            }}
            problem={newError?.field === "no" ? newError.text : null}
            placeholder={(() => {
              const last = accountById.get(Number(newAccount))?.last_statement_no;
              return last ? `Leave blank to use the next number after ${last}` : "Leave blank to use the next number";
            })()}
          />
          <TextField
            label="Statement Date"
            type="date"
            value={newDate}
            onChange={(v) => {
              setNewDate(v);
              if (newError?.field === "date") setNewError(null);
            }}
            problem={newError?.field === "date" ? newError.text : null}
          />
          <TextField
            label="Statement Ending Balance"
            value={newBalance}
            onChange={(v) => {
              setNewBalance(v);
              if (newError?.field === "balance") setNewError(null);
            }}
            number
            placeholder="0.00"
            problem={newBalance.trim() !== "" && !isDecimal(newBalance) ? "Enter a number." : newError?.field === "balance" ? newError.text : null}
          />
        </div>
      </ConfirmDialog>
      <ConfirmDialog
        open={dialog === "delete"}
        title="Delete"
        busy={busy}
        onYes={() => void remove()}
        onNo={() => setDialog(null)}
      >
        {`Do you want to delete reconciliation ${current?.document_no ?? ""}?`}
      </ConfirmDialog>
      <PostReconciliationDialog
        book={book}
        draft={dialog === "post" ? current : null}
        onDone={(statementNo) => navigate(`${bookPath}/bank/statements`, selectAfterPost(String(statementNo)))}
        onFailed={(message) => {
          setDialog(null);
          setError(message);
        }}
        onClose={() => setDialog(null)}
      />
    </>
  );
}
