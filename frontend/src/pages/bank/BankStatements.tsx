import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import { ArrowUndoRegular, EyeRegular } from "@fluentui/react-icons";
import { bankApi, type BankStatement } from "../../api/bank";
import { amount, date } from "../../lib/format";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function BankStatementsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const accountParam = params.get("bank_account");
  const accountId = accountParam === null ? undefined : Number(accountParam);
  const [reload, setReload] = useState(0);
  const list = usePagedList(
    (q) => bankApi.statementsPage(book, { bank_account_id: accountId, ...q }),
    [book, accountId, reload],
  );
  const loaded = useLoad(() => bankApi.accounts(book), [book]);
  const posted = useSelectAfterPost();
  const [selected, setSelected] = useState<number | null>(posted === null ? null : Number(posted));
  const [undoing, setUndoing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const accounts = loaded.data ?? [];
  const accountById = new Map(accounts.map((a) => [a.id, a]));
  const rows = list.rows;
  const current = rows.find((x) => x.statement_no === selected) ?? rows[0] ?? null;
  const open = (x: BankStatement) => navigate(`${bookPath}/bank/statements/${x.statement_no}`);

  const undo = async () => {
    if (!current) return;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const openDrafts = () =>
        bankApi
          .draftsPage(book, { bank_account_id: current.bank_account, open: "true" })
          .then((p) => p.rows)
          .catch(() => null);
      const before = await openDrafts();
      const done = await bankApi.undoStatement(book, current.statement_no);
      const after = await openDrafts();
      const acc = accountById.get(done.bank_account)?.code ?? "";
      const made = before && after ? after.find((d) => !before.some((b) => b.draft_no === d.draft_no)) : undefined;
      setNotice(
        made
          ? `Statement ${done.document_no} is undone. Its lines and matches are now in bank account reconciliation ${made.document_no}${acc ? ` for ${acc}` : ""}, where you can correct them and post again.`
          : `Statement ${done.document_no} is undone. Its bank ledger entries are open again; reconcile them in a new bank account reconciliation${acc ? ` for ${acc}` : ""}.`,
      );
      setReload((n) => n + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setUndoing(false);
    }
  };

  const columns: Column<BankStatement>[] = [
    { id: "acc", header: "Bank Account No.", width: 120, render: (x) => accountById.get(x.bank_account)?.code ?? "" },
    { id: "name", header: "Bank Account Name", width: 200, render: (x) => accountById.get(x.bank_account)?.name ?? "" },
    {
      id: "no",
      header: "Statement No.",
      width: 100,
      render: (x) => (
        <Link className={s.link} onClick={() => open(x)}>
          {x.document_no}
        </Link>
      ),
    },
    { id: "date", header: "Statement Date", width: 110, render: (x) => date(x.statement_date) },
    { id: "last", header: "Balance Last Statement", width: 150, align: "end", render: (x) => amount(x.opening_balance) },
    { id: "end", header: "Statement Ending Balance", width: 160, align: "end", render: (x) => amount(x.ending_balance) },
    { id: "undone", header: "Undone", width: 70, render: (x) => <ReadOnlyCheck checked={x.undone} label="Undone" /> },
  ];

  return (
    <>
      <ListPage
        caption="Bank Account Statement List"
        title="Bank Account Statement List"
        quick={[{ label: "View", icon: <EyeRegular />, disabled: !current, onClick: () => current && open(current) }]}
        // Tabs from page 389 (Promoted). BACKEND-GAP(missing): Print: no statement print in the backend.
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Undo",
                icon: <ArrowUndoRegular />,
                disabled: !current || current.undone || busy,
                onClick: () => setUndoing(true),
              },
            ],
          },
        ]}
        list={list}
        error={list.error ?? loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {notice && (
          <MessageBar intent="success">
            <MessageBarBody>{notice}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Bank Account Statement List"
          rows={rows}
          columns={columns}
          rowKey={(x) => x.statement_no}
          selectedKey={current?.statement_no ?? null}
          onSelect={(x) => setSelected(x.statement_no)}
          paging={list}
        />
      </ListPage>
      <ConfirmDialog open={undoing} title="Undo" busy={busy} onYes={() => void undo()} onNo={() => setUndoing(false)}>
        {`Do you want to undo statement ${current?.document_no ?? ""}? Its entries become open again.`}
      </ConfirmDialog>
    </>
  );
}
