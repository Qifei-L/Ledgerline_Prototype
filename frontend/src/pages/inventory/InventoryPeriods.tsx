import { useEffect, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import {
  ArrowSyncRegular,
  LockClosedRegular,
  LockOpenRegular,
  SendRegular,
} from "@fluentui/react-icons";
import { inventoryApi, type InventoryPeriod } from "../../api/inventory";
import { date } from "../../lib/format";
import { today } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { TextField } from "../../templates/parts/Field";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

type Dialog = "close" | "reopen" | "adjust" | "post" | null;

export function InventoryPeriodsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [reload, setReload] = useState(0);
  const loaded = useLoad(() => inventoryApi.periods(book), [book, reload]);
  const [selected, setSelected] = useState<string | null>(null);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [form, setForm] = useState({ date: today(), memo: "", document_no: "" });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [params, setParams] = useSearchParams();
  useEffect(() => {
    if (params.get("run") !== "adjust") return;
    setForm({ date: today(), memo: "", document_no: "" });
    setDialog("adjust");
    setParams({}, { replace: true });
  }, [params, setParams]);

  const rows = [...(loaded.data ?? [])].sort((a, b) => b.ending_date.localeCompare(a.ending_date));
  const current = rows.find((p) => p.ending_date === selected) ?? rows[0] ?? null;

  const run = async (what: () => Promise<string>) => {
    setBusy(true);
    setError(null);
    setDone(null);
    try {
      setDone((await what()) || null);
      setReload((n) => n + 1);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setDialog(null);
    }
  };

  const columns: Column<InventoryPeriod>[] = [
    { id: "end", header: "Ending Date", width: 120, render: (p) => date(p.ending_date) },
    { id: "name", header: "Name", width: 260, render: (p) => p.memo },
    {
      id: "closed",
      header: "Closed",
      width: 70,
      render: (p) => <ReadOnlyCheck checked={p.closed} label="Closed" />,
    },
    { id: "at", header: "Closed On", width: 110, render: (p) => date(p.closed_at) },
  ];

  const ok =
    dialog === "close"
      ? form.date !== ""
      : dialog === "adjust"
        ? form.date !== ""
        : true;

  return (
    <>
      <ListPage
        caption="Inventory Periods"
        title="Inventory Periods"
        groups={[
          {
            label: "Process",
            actions: [
              {
                label: "Close Inventory Period",
                icon: <LockClosedRegular />,
                disabled: busy,
                onClick: () => {
                  const reuse = current && !current.closed;
                  setForm({ date: reuse ? current.ending_date : today(), memo: reuse ? current.memo : "", document_no: "" });
                  setDialog("close");
                },
              },
              {
                label: "Reopen Inventory Period",
                icon: <LockOpenRegular />,
                disabled: !current || !current.closed || busy,
                onClick: () => setDialog("reopen"),
              },
              {
                label: "Adjust Cost - Item Entries...",
                icon: <ArrowSyncRegular />,
                disabled: busy,
                onClick: () => {
                  setForm({ date: today(), memo: "", document_no: "" });
                  setDialog("adjust");
                },
              },
              {
                label: "Post Inventory Cost to G/L...",
                icon: <SendRegular />,
                disabled: busy,
                onClick: () => {
                  setForm({ date: today(), memo: "", document_no: "" });
                  setDialog("post");
                },
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {done && (
          <MessageBar intent="success">
            <MessageBarBody>{done}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Inventory Periods"
          rows={rows}
          columns={columns}
          rowKey={(p) => p.ending_date}
          selectedKey={current?.ending_date ?? null}
          onSelect={(p) => setSelected(p.ending_date)}
        />
      </ListPage>
      <ConfirmDialog
        open={dialog !== null}
        title={
          dialog === "close"
            ? "Close Inventory Period"
            : dialog === "reopen"
              ? "Reopen Inventory Period"
              : dialog === "adjust"
                ? "Adjust Cost - Item Entries"
                : "Post Inventory Cost to G/L"
        }
        busy={busy}
        canConfirm={ok}
        onYes={() => {
          if (dialog === "close")
            void run(async () => {
              const p = await inventoryApi.closePeriod(book, { ending_date: form.date, memo: form.memo.trim() });
              setSelected(p.ending_date);
              return `Inventory period ${date(p.ending_date)} closed.`;
            });
          else if (dialog === "reopen" && current)
            void run(async () => {
              const p = await inventoryApi.reopenPeriod(book, { ending_date: current.ending_date });
              return `Inventory period ${date(p.ending_date)} reopened.`;
            });
          else if (dialog === "adjust")
            void run(async () => {
              const r = await inventoryApi.adjustCost(book, { adjustment_date: form.date, document_no: form.document_no.trim() });
              return `${r.created_entries.length} value entries created (${r.document_no}).`;
            });
          else if (dialog === "post")
            void run(async () => {
              const r = await inventoryApi.postCost(book, { document_no: form.document_no.trim() });
              navigate(`/b/${encodeURIComponent(book)}/gl/entries?document_no=${encodeURIComponent(r.document_no)}`);
              return "";
            });
        }}
        onNo={() => setDialog(null)}
      >
        {dialog === "reopen" ? (
          `Reopen the inventory period ending ${date(current?.ending_date)}?`
        ) : (
          <div className={s.body}>
            {(dialog === "close" || dialog === "adjust") && (
              <TextField
                label={dialog === "close" ? "Ending Date" : "Posting Date"}
                type="date"
                value={form.date}
                onChange={(v) => setForm({ ...form, date: v })}
              />
            )}
            {dialog === "close" && (
              <TextField label="Name" value={form.memo} onChange={(v) => setForm({ ...form, memo: v })} />
            )}
            {(dialog === "adjust" || dialog === "post") && (
              <SeriesNoField
                label="Document No."
                usage={dialog === "adjust" ? "adjust_cost" : "post_inventory_cost"}
                date={form.date}
                value={form.document_no}
                onChange={(v) => setForm({ ...form, document_no: v })}
              />
            )}
          </div>
        )}
      </ConfirmDialog>
    </>
  );
}
