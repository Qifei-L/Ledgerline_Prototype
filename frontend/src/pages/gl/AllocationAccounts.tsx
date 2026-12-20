import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import { AddRegular, CalculatorRegular, DeleteRegular, EditRegular } from "@fluentui/react-icons";
import { bankApi } from "../../api/bank";
import { glApi } from "../../api/gl";
import { glAdvancedApi, type AllocationAccount } from "../../api/glAdvanced";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { useRunAction } from "../../templates/parts/ErrorDialog";
import { AllocationPreviewDialog } from "./AllocationAccountCard";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function AllocationAccountsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const listPath = `/b/${encodeURIComponent(book)}/gl/allocation-accounts`;
  const [tick, setTick] = useState(0);
  const loaded = useLoad(
    () => Promise.all([glAdvancedApi.allocationAccounts(book), glApi.accounts(book), bankApi.accounts(book)]),
    [book, tick],
  );
  const [accounts, glAccounts, banks] = loaded.data ?? [[], [], []];
  const runner = useRunAction();

  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const [deleting, setDeleting] = useState<AllocationAccount | null>(null);
  const [previewing, setPreviewing] = useState<AllocationAccount | null>(null);

  const q = query.trim().toLowerCase();
  const rows = accounts.filter(
    (a) => q === "" || a.no.toLowerCase().includes(q) || a.name.toLowerCase().includes(q),
  );
  const current = rows.find((r) => r.no === selected) ?? rows[0] ?? null;
  const open = (a: AllocationAccount) => navigate(`${listPath}/${encodeURIComponent(a.no)}`);

  const columns: Column<AllocationAccount>[] = [
    {
      id: "no",
      header: "No.",
      width: 140,
      render: (r) => (
        <Link className={s.link} onClick={() => open(r)}>
          {r.no}
        </Link>
      ),
    },
    { id: "name", header: "Name", width: 280, render: (r) => r.name },
    { id: "type", header: "Account Type", width: 120, render: (r) => ("fixed" in r.distribution ? "Fixed" : "Variable") },
  ];

  return (
    <>
      <ListPage
        caption="Allocation Accounts"
        title="Allocation Accounts"
        search={{ value: query, onChange: setQuery }}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${listPath}/new`) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          {
            label: "Delete",
            icon: <DeleteRegular />,
            disabled: !current || runner.busy,
            onClick: () => current && setDeleting(current),
          },
        ]}
        groups={[
          {
            label: "Actions",
            actions: [
              {
                label: "Test Allocation",
                icon: <CalculatorRegular />,
                disabled: !current,
                onClick: () => current && setPreviewing(current),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        <DataTable
          label="Allocation Accounts"
          rows={rows}
          columns={columns}
          rowKey={(r) => r.no}
          selectedKey={current?.no ?? null}
          onSelect={(r) => setSelected(r.no)}
          onOpen={open}
        />
      </ListPage>

      {previewing && (
        <AllocationPreviewDialog
          book={book}
          account={previewing}
          accounts={glAccounts}
          banks={banks}
          onClose={() => setPreviewing(null)}
        />
      )}

      <ConfirmDialog
        open={deleting !== null}
        title="Delete"
        busy={runner.busy}
        onYes={() =>
          void runner.run(async () => {
            const d = deleting;
            setDeleting(null);
            if (!d) return;
            await glAdvancedApi.deleteAllocationAccount(book, d.no);
            setTick((t) => t + 1);
          }, "The allocation account can't be deleted")
        }
        onNo={() => setDeleting(null)}
      >
        {`Delete allocation account ${deleting ? `${deleting.no} · ${deleting.name}` : ""}?`}
      </ConfirmDialog>
      {runner.dialog}
    </>
  );
}
