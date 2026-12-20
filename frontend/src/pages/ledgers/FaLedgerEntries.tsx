import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowUndoRegular, DismissCircleRegular, DocumentSearchRegular } from "@fluentui/react-icons";
import { assetsApi } from "../../api/assets";
import type { GlTransactionId } from "../../api/gl";
import { amount, date, label } from "../../lib/format";
import { today } from "../../lib/period";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { DrillFilterBar } from "../../templates/parts/DrillFilterBar";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import { TextField } from "../../templates/parts/Field";
import { txText } from "../../lib/voucher";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";

const useStyles = makeStyles({
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

interface Row {
  key: string;
  id: number;
  posting_date: string;
  document_no: string;
  asset: string;
  book: string;
  kind: string;
  memo: string;
  amount: string;
  canceledBy: number | null;
  cancels: number | null;
  gl_tx: GlTransactionId | null;
}

export function FaLedgerEntriesPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const assetCode = params.get("asset") ?? undefined;
  const [reload, setReload] = useState(0);
  const withdrawn = useWithdrawn("fa.entries");
  const list = usePagedList(
    (q) => assetsApi.entriesPage(book, { asset: assetCode, ...withdrawn.query, ...q }),
    [book, assetCode, reload, withdrawn.show],
  );
  const loaded = useLoad(
    () => Promise.all([assetsApi.assets(book), assetsApi.deprBooks(book)]),
    [book],
  );
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [cancelling, setCancelling] = useState(false);
  const [reversing, setReversing] = useState(false);
  const [cancelDate, setCancelDate] = useState(today());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [assets, books] = loaded.data ?? [[], []];
  const entries = { fa_book_entries: list.rows.flatMap((p) => p.fa_book_entries) };
  const assetById = new Map(assets.map((a) => [a.system_id, a]));
  const bookById = new Map(books.map((b) => [b.system_id, b]));
  const named = assets.find((a) => a.document_no === assetCode);
  const all: Row[] = [
    ...entries.fa_book_entries.map((e) => ({
      key: `b${e.system_id}`,
      id: e.system_id,
      posting_date: e.posting_date,
      document_no: e.document_no,
      asset: assetById.get(e.asset_id)?.document_no ?? "",
      book: bookById.get(e.book_id)?.document_no ?? "",
      kind: e.kind,
      memo: e.memo,
      amount: e.amount,
      canceledBy: typeof e.reversal_state === "string" ? null : e.reversal_state.reversed.reversed_by,
      cancels: e.reverses,
      gl_tx: e.gl_tx,
    })),
  ];
  const rows = all.sort((a, b) => b.posting_date.localeCompare(a.posting_date) || b.id - a.id);
  const del = useDeletePosted(book);
  const deleteBlock = (e: Row) =>
    e.canceledBy !== null ? "This entry has already been canceled." : e.cancels !== null ? "This entry is itself a cancellation." : null;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "FA Posting Date from", kind: "date" },
    { key: "to", label: "FA Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
  ];
  const current = rows.find((e) => e.key === selected) ?? rows[0] ?? null;
  const cancellable = current !== null && current.canceledBy === null && current.cancels === null;
  const reversible = cancellable && current?.gl_tx !== null;

  // BACKEND-GAP(field): Document Type, FA Posting Category, No. of Depreciation Days, G/L Entry No.
  const columns: Column<Row>[] = [
    { id: "date", header: "FA Posting Date", width: 110, render: (e) => date(e.posting_date) },
    { id: "doc", header: "Document No.", width: 120, render: (e) => e.document_no },
    { id: "fa", header: "FA No.", width: 100, render: (e) => e.asset },
    { id: "book", header: "Depreciation Book Code", width: 120, render: (e) => e.book },
    { id: "type", header: "FA Posting Type", width: 140, render: (e) => label(e.kind) },
    { id: "desc", header: "Description", width: 220, render: (e) => e.memo },
    { id: "amount", header: "Amount", width: 120, align: "end", render: (e) => amount(e.amount) },
    {
      id: "canceled",
      header: "Canceled by Entry No.",
      width: 110,
      align: "end",
      render: (e) => (e.canceledBy === null ? "" : String(e.canceledBy)),
    },
    {
      id: "cancels",
      header: "Cancels Entry No.",
      width: 100,
      align: "end",
      render: (e) => (e.cancels === null ? "" : String(e.cancels)),
    },
    { id: "no", header: "Entry No.", width: 80, align: "end", render: (e) => String(e.id) },
  ];

  return (
    <>
      <ListPage
        caption={named ? `${named.document_no} · ${named.name}` : "FA Ledger Entries"}
        title="FA Ledger Entries"
        list={list}
        filterDefs={filterDefs}
        quick={[withdrawn.action]}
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
                label: "Reverse Transaction",
                icon: <ArrowUndoRegular />,
                disabled: !reversible || busy,
                onClick: () => {
                  setCancelDate(today());
                  setReversing(true);
                },
              },
              {
                label: "Cancel Entries",
                icon: <DismissCircleRegular />,
                disabled: !cancellable || busy,
                onClick: () => {
                  setCancelDate(today());
                  setCancelling(true);
                },
              },
              del.action(current?.gl_tx ? txText(current.gl_tx) : null, current?.document_no, current ? deleteBlock(current) : null),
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
          filters={[assetCode !== undefined ? (named ? `${named.document_no} · ${named.name}` : assetCode) : null]}
          onClear={() => navigate(`${bookPath}/assets/entries`)}
        />
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="FA Ledger Entries"
          rows={rows}
          columns={columns}
          rowKey={(e) => e.key}
          selectedKey={current?.key ?? null}
          onSelect={(e) => setSelected(e.key)}
          paging={list}
          rowActions={(e) => [del.action(e.gl_tx ? txText(e.gl_tx) : null, e.document_no, deleteBlock(e))]}
        />
      </ListPage>
      {del.dialog}
      <ConfirmDialog
        open={reversing}
        title="Reverse Transaction"
        busy={busy}
        canConfirm={cancelDate !== ""}
        onYes={async () => {
          if (!current) return;
          setBusy(true);
          try {
            const made = await assetsApi.reverseTransaction(book, current.id, { posting_date: cancelDate });
            const first = made.entries[0];
            if (first) setSelected(`b${first.system_id}`);
            setError(null);
            setReload((n) => n + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setReversing(false);
          }
        }}
        onNo={() => setReversing(false)}
      >
        {`Do you want to reverse all FA ledger entries and G/L entries of document ${current?.document_no ?? ""}?`}
        <div className={s.body}>
          <TextField label="Posting Date" type="date" value={cancelDate} onChange={setCancelDate} />
        </div>
      </ConfirmDialog>
      <ConfirmDialog
        open={cancelling}
        title="Cancel FA Entries"
        busy={busy}
        canConfirm={cancelDate !== ""}
        onYes={async () => {
          if (!current) return;
          setBusy(true);
          try {
            const made = await assetsApi.cancelEntry(book, current.id, { posting_date: cancelDate, reason: null });
            setSelected(`b${made.system_id}`);
            setError(null);
            setReload((n) => n + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setCancelling(false);
          }
        }}
        onNo={() => setCancelling(false)}
      >
        {`Do you want to cancel entry ${current?.id ?? ""} (${current ? label(current.kind) : ""})?`}
        <div className={s.body}>
          <TextField label="Posting Date" type="date" value={cancelDate} onChange={setCancelDate} />
        </div>
      </ConfirmDialog>
    </>
  );
}
