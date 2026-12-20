import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Badge, Link, MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import {
  AddRegular,
  ArrowRoutingRegular,
  ArrowUndoRegular,
  CheckmarkCircleRegular,
  LockClosedRegular,
  OpenRegular,
} from "@fluentui/react-icons";
import { inventoryApi, type Location, type TransferOrder } from "../../api/inventory";
import { date } from "../../lib/format";
import { POSTING_DATE_INFO, today } from "../../lib/period";
import { txText } from "../../lib/voucher";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { ChoiceField, TextField } from "../../templates/parts/Field";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM } });

type PostKind = "ship" | "receive" | "direct";

export const postKinds = (o: TransferOrder): PostKind[] => {
  if (o.direct_transfer) return o.status === "open" || o.status === "released" ? ["direct"] : [];
  return [
    ...(o.status === "released" || o.status === "partially_received" ? (["ship"] as const) : []),
    ...(o.status === "shipped" || o.status === "partially_received" ? (["receive"] as const) : []),
  ];
};

export async function postTransferWithNo(base: string, post: (documentNo: string) => Promise<unknown>) {
  for (let n = 1; n <= 50; n++) {
    const documentNo = n === 1 ? base : `${base}${n}`;
    try {
      await post(documentNo);
      return;
    } catch (e) {
      if (!(e instanceof Error && /already exists/.test(e.message))) throw e;
    }
  }
}

function statusColor(status: TransferOrder["status"]): "informative" | "warning" | "success" | "danger" | "subtle" {
  switch (status) {
    case "open":
      return "subtle";
    case "released":
      return "informative";
    case "shipped":
    case "partially_received":
      return "warning";
    case "received":
      return "success";
    case "cancelled":
      return "danger";
  }
}

export function TransferOrdersPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [view, setView] = useState("all");
  const [selected, setSelected] = useState<string | null>(null);
  const [tick, setTick] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [posting, setPosting] = useState<{ kind: PostKind; date: string } | null>(null);

  const withdrawn = useWithdrawn("inventory.transfers");
  const del = useDeletePosted(book);
  const list = usePagedList(
    (q) =>
      inventoryApi.transferOrdersPage(book, {
        ...withdrawn.query,
        active_only: view === "active" ? "true" : undefined,
        in_transit: view === "transit" ? "true" : undefined,
        status: view === "received" ? "received" : undefined,
        ...q,
      }),
    [book, tick, view, withdrawn.show],
  );
  const loaded = useLoad(() => inventoryApi.locations(book), [book]);
  const locations = loaded.data ?? [];
  const locById = useMemo(() => new Map<number, Location>(locations.map((l) => [l.id, l])), [locations]);

  const rows = list.rows;

  const openOrder = (orderNo: string) => navigate(`${bookPath}/inventory/transfers/${encodeURIComponent(orderNo)}`);
  const active = rows.find((r) => r.order_no === selected) ?? null;
  const kinds = active ? postKinds(active) : [];

  const run = async (what: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await what();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
      setTick((n) => n + 1);
    }
  };

  const post = (o: TransferOrder, kind: PostKind, postingDate: string) =>
    run(async () => {
      setPosting(null);
      const body = (document_no: string) => ({ document_no, posting_date: postingDate, memo: o.memo });
      if (kind === "ship")
        await postTransferWithNo(`${o.order_no}-SHP`, (no) => inventoryApi.shipTransferOrder(book, o.order_no, body(no)));
      else if (kind === "receive")
        await postTransferWithNo(`${o.order_no}-RCV`, (no) => inventoryApi.receiveTransferOrder(book, o.order_no, body(no)));
      else {
        if (o.status === "open") await inventoryApi.releaseTransferOrder(book, o.order_no);
        await postTransferWithNo(o.order_no, (no) => inventoryApi.postDirectTransferOrder(book, o.order_no, body(no)));
      }
    });

  const columns: Column<TransferOrder>[] = [
    {
      id: "no",
      header: "No.",
      width: 140,
      sortValue: (r) => r.order_no,
      render: (r) => <Link onClick={() => openOrder(r.order_no)}>{r.order_no}</Link>,
    },
    {
      id: "from",
      header: "Transfer-from Code",
      width: 120,
      render: (r) => locById.get(r.from_location)?.code ?? String(r.from_location),
    },
    {
      id: "to",
      header: "Transfer-to Code",
      width: 120,
      render: (r) => locById.get(r.to_location)?.code ?? String(r.to_location),
    },
    {
      id: "transit",
      header: "In-Transit Code",
      width: 120,
      render: (r) => (r.in_transit_location ? (locById.get(r.in_transit_location)?.code ?? String(r.in_transit_location)) : ""),
    },
    {
      id: "status",
      header: "Status",
      width: 130,
      render: (r) => (
        <Badge appearance="tint" color={statusColor(r.status)}>
          {r.status.replace(/_/g, " ").replace(/\b\w/g, (c) => c.toUpperCase())}
        </Badge>
      ),
    },
    {
      id: "direct",
      header: "Direct Transfer",
      width: 90,
      render: (r) => <ReadOnlyCheck checked={r.direct_transfer} label="Direct Transfer" />,
    },
    {
      id: "ship",
      header: "Shipment Date",
      width: 120,
      sortValue: (r) => r.shipment_date,
      render: (r) => date(r.shipment_date),
    },
    {
      id: "recv",
      header: "Receipt Date",
      width: 120,
      render: (r) => date(r.receipt_date),
    },
    { id: "lines", header: "Lines", width: 80, align: "end", render: (r) => String(r.lines.length) },
    { id: "memo", header: "Memo", width: 220, render: (r) => r.memo },
  ];

  return (
    <ListPage
      caption="Transfer Orders"
      title="Transfer Orders"
      pageKey="inventory.transfer-orders"
      views={[
        { id: "active", label: "Active" },
        { id: "transit", label: "In Transit" },
        { id: "received", label: "Received" },
        { id: "all", label: "All" },
      ]}
      activeView={view}
      onSelectView={setView}
      list={list}
      quick={[
        { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/inventory/transfers/new`) },
        {
          label: "Open",
          icon: <OpenRegular />,
          disabled: !active,
          onClick: () => active && openOrder(active.order_no),
        },
      ]}
      groups={[
        {
          label: "Process",
          actions: [
            {
              label: "Post...",
              icon: <CheckmarkCircleRegular />,
              disabled: busy || kinds.length === 0,
              onClick: () => setPosting({ kind: kinds[0], date: today() }),
            },
            {
              label: "Release",
              icon: <LockClosedRegular />,
              disabled: busy || active?.status !== "open",
              onClick: () => active && void run(() => inventoryApi.releaseTransferOrder(book, active.order_no)),
            },
            {
              label: "Reopen",
              icon: <ArrowUndoRegular />,
              disabled: busy || active?.status !== "released",
              onClick: () => active && void run(() => inventoryApi.reopenTransferOrder(book, active.order_no)),
            },
            {
              ...del.action(
                active?.gl_tx ? txText(active.gl_tx) : null,
                active?.order_no,
                active && !active.gl_tx ? "Nothing has been posted from this transfer order." : null,
              ),
              label: "Delete Posted",
            },
            withdrawn.action,
          ],
        },
        {
          label: "Warehouse",
          actions: [
            {
              label: "Transfer Routes",
              icon: <ArrowRoutingRegular />,
              onClick: () => navigate(`${bookPath}/inventory/transfer-routes`),
            },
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
        columns={columns}
        rows={rows}
        rowKey={(r) => r.order_no}
        selectedKey={selected}
        onSelect={(r) => setSelected(r.order_no)}
        label="Transfer orders"
        paging={list}
      />
      <ConfirmDialog
        open={posting !== null}
        title={`Post ${active?.order_no ?? ""}`}
        busy={busy}
        yesLabel="OK"
        noLabel="Cancel"
        canConfirm={!!posting?.date}
        onNo={() => setPosting(null)}
        onYes={() => active && posting && void post(active, posting.kind, posting.date)}
      >
        <div className={s.body}>
          {posting && (
            <>
              <ChoiceField
                label="Post"
                value={posting.kind}
                choices={kinds.map((k) => ({
                  value: k,
                  text: k === "ship" ? "Ship" : k === "receive" ? "Receive" : "Direct Transfer",
                }))}
                onChange={(v) => setPosting({ ...posting, kind: v as PostKind })}
              />
              <TextField
                label="Posting Date"
                type="date"
                required
                value={posting.date}
                onChange={(v) => setPosting({ ...posting, date: v })}
                info={POSTING_DATE_INFO}
              />
            </>
          )}
        </div>
      </ConfirmDialog>
      {del.dialog}
    </ListPage>
  );
}
