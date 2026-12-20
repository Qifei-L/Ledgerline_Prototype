import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowSwapRegular,
  DocumentBulletListRegular,
  EditRegular,
  LockClosedRegular,
  LockOpenRegular,
  ReceiptRegular,
  ScalesRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { bankApi, type BankAccount } from "../../api/bank";
import { amount } from "../../lib/format";
import { selectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { FactBox, FactBoxPane, FactRows } from "../../templates/parts/FactBox";
import { StatusBadge } from "../../templates/parts/UiStates";
import { TransferDialog } from "./TransferDialog";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function BankAccountsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const list = usePagedList((q) => bankApi.accountsPage(book, q), [book, reload]);
  const [selected, setSelected] = useState<number | null>(null);
  const [transferring, setTransferring] = useState(false);
  const allAccounts = useLoad(() => (transferring ? bankApi.accounts(book) : Promise.resolve([])), [book, transferring]);
  const runner = useRunAction();
  const setBlocked = (a: BankAccount, blocked: boolean) =>
    runner.run(async () => {
      await bankApi.block(book, a.id, { blocked, expected_version: a.version });
      setReload((n) => n + 1);
    }, blocked ? "The bank account can't be blocked" : "The bank account can't be unblocked");

  const rows = list.rows;
  const current = rows.find((a) => a.id === selected) ?? rows[0] ?? null;
  const open = (a: BankAccount) => navigate(`${bookPath}/bank/accounts/${a.id}`);

  // BACKEND-GAP(field): Post Code, Country/Region, Phone No., Contact, Balance (LCY), SWIFT Code,
  // IBAN (page 371): GET bank/accounts has none of them.
  const columns: Column<BankAccount>[] = [
    {
      id: "no",
      header: "No.",
      width: 120,
      render: (a) => (
        <Link className={s.link} onClick={() => open(a)}>
          {a.code}
        </Link>
      ),
    },
    { id: "name", header: "Name", width: 220, render: (a) => a.name },
    { id: "accno", header: "Bank Account No.", width: 150, render: (a) => a.external_account_no },
    {
      id: "posting_group",
      header: "Bank Acc. Posting Group",
      width: 120,
      defaultHidden: true,
      render: (a) => a.posting_group,
    },
    { id: "cur", header: "Currency Code", width: 80, render: (a) => a.currency },
    { id: "balance", header: "Balance", width: 130, align: "end", render: (a) => amount(a.book_balance.amount, a.book_balance.currency) },
    {
      id: "last",
      header: "Balance Last Statement",
      width: 140,
      align: "end",
      render: (a) => amount(a.last_statement_balance, a.currency),
    },
    {
      id: "blocked",
      header: "Blocked",
      width: 70,
      render: (a) => <ReadOnlyCheck checked={a.blocked} label="Blocked" />,
    },
  ];

  const factbox = current ? (
    <FactBoxPane>
      <FactBox title="Bank Account Details">
        <FactRows
          rows={[
            ["No.", current.code],
            ["Name", current.name],
            ["Status", <StatusBadge status={current.blocked ? "blocked" : "active"} />],
            ["Currency", current.currency],
            ["Account No.", current.external_account_no || "—"],
            ["Book Balance", amount(current.book_balance.amount, current.book_balance.currency)],
            ["Last Statement Balance", amount(current.last_statement_balance, current.currency)],
          ]}
        />
      </FactBox>
    </FactBoxPane>
  ) : undefined;

  return (
    <>
      <ListPage
        caption="Bank Accounts"
        title="Bank Accounts"
        list={list}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/bank/accounts/new`) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
        ]}
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Transfer...",
                icon: <ArrowSwapRegular />,
                disabled: list.total < 2,
                onClick: () => setTransferring(true),
              },
              current?.blocked
                ? {
                    label: "Unblock",
                    icon: <LockOpenRegular />,
                    disabled: runner.busy,
                    onClick: () => void setBlocked(current, false),
                  }
                : {
                    label: "Block",
                    icon: <LockClosedRegular />,
                    disabled: !current || runner.busy,
                    onClick: () => current && void setBlocked(current, true),
                  },
            ],
          },
          {
            label: "Bank Account",
            actions: [
              {
                label: "Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !current,
                onClick: () => current && navigate(`${bookPath}/bank/entries?bank_account=${current.id}`),
              },
              {
                label: "Bank Acc. Reconciliations",
                icon: <ScalesRegular />,
                onClick: () => navigate(`${bookPath}/bank/reconciliations`),
              },
              {
                label: "Statements",
                icon: <ReceiptRegular />,
                onClick: () => navigate(`${bookPath}/bank/statements`),
              },
              {
                label: "Text-to-Account Mapping",
                icon: <DocumentBulletListRegular />,
                onClick: () => navigate(`${bookPath}/bank/text-rules`),
              },
            ],
          },
        ]}
        factbox={factbox}
        onRetry={() => setReload((n) => n + 1)}
      >
        <DataTable
          label="Bank Accounts"
          layoutKey="bank.accounts"
          rows={rows}
          columns={columns}
          rowKey={(a) => a.id}
          selectedKey={current?.id ?? null}
          onSelect={(a) => setSelected(a.id)}
          onOpen={open}
          paging={list}
          rowActions={(a) => [
            { label: "Edit", icon: <EditRegular />, onClick: () => open(a) },
            {
              label: "Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              onClick: () => navigate(`${bookPath}/bank/entries?bank_account=${a.id}`),
            },
            {
              label: "Transfer...",
              icon: <ArrowSwapRegular />,
              disabled: list.total < 2,
              onClick: () => {
                setSelected(a.id);
                setTransferring(true);
              },
            },
          ]}
        />
      </ListPage>
      {runner.dialog}
      <TransferDialog
        book={book}
        open={transferring}
        accounts={allAccounts.data ?? []}
        from={current}
        onDone={(entryNo, notice) => {
          const after = selectAfterPost(String(entryNo));
          navigate(`${bookPath}/bank/entries`, { ...after, state: { ...after.state, notice } });
        }}
        onClose={() => {
          setTransferring(false);
          setReload((n) => n + 1);
        }}
      />
    </>
  );
}
