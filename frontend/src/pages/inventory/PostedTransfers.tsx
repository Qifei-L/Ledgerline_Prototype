import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, makeStyles } from "@fluentui/react-components";
import { DocumentTableRegular, EditRegular, TextBulletListSquareRegular } from "@fluentui/react-icons";
import {
  inventoryApi,
  type Location,
  type PostedTransferDoc,
  type PostedTransferHead,
  type PostedTransferKind,
} from "../../api/inventory";
import { date, formatDecimal, parseDecimal } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { txText } from "../../lib/voucher";
import { DocumentPage } from "../../templates/DocumentPage";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FastTab } from "../../templates/parts/FastTab";
import { FieldGrid, TextField } from "../../templates/parts/Field";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

const TEXT: Record<PostedTransferKind, { list: string; card: string; path: string }> = {
  shipment: { list: "Posted Transfer Shipments", card: "Posted Transfer Shipment", path: "inventory/transfer-shipments" },
  receipt: { list: "Posted Transfer Receipts", card: "Posted Transfer Receipt", path: "inventory/transfer-receipts" },
};

function locationCode(locations: Location[], id: number): string {
  return locations.find((l) => l.id === id)?.code ?? String(id);
}

function qty(value: string): string {
  return formatDecimal(parseDecimal(value), 0);
}

export function PostedTransfersPage(props: { kind: PostedTransferKind }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const t = TEXT[props.kind];
  const withdrawn = useWithdrawn(`posted-transfer-${props.kind}s`);
  const loaded = useLoad(
    () => Promise.all([inventoryApi.postedTransfers(book, props.kind, withdrawn.query), inventoryApi.locations(book)]),
    [book, props.kind, withdrawn.show],
  );
  const del = useDeletePosted(book);
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [rows, locations] = loaded.data ?? [[], []];
  const current = rows.find((r) => r.document_no === selected) ?? rows[0] ?? null;
  const open = (r: PostedTransferHead) => navigate(`${bookPath}/${t.path}/${encodeURIComponent(r.document_no)}`);

  const columns: Column<PostedTransferHead>[] = [
    {
      id: "no",
      header: "No.",
      width: 130,
      render: (r) => (
        <Link className={s.link} onClick={() => open(r)}>
          {r.document_no}
        </Link>
      ),
    },
    { id: "order", header: "Transfer Order No.", width: 130, render: (r) => r.order_no },
    { id: "from", header: "Transfer-from Code", width: 120, render: (r) => locationCode(locations, r.from_location) },
    { id: "to", header: "Transfer-to Code", width: 120, render: (r) => locationCode(locations, r.to_location) },
    { id: "date", header: "Posting Date", width: 110, render: (r) => date(r.posting_date) },
    { id: "lines", header: "Lines", width: 70, align: "end", render: (r) => String(r.line_count) },
    { id: "qty", header: "Quantity", width: 100, align: "end", render: (r) => qty(r.quantity) },
    { id: "memo", header: "Description", width: 240, render: (r) => r.memo },
  ];

  return (
    <>
      <ListPage
        caption={t.list}
        title={t.list}
        quick={[
          { label: "View", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          current?.gl_tx
            ? del.action(txText(current.gl_tx), current.document_no, current.withdrawn ? "This document has already been reversed." : null)
            : del.transferAction(current?.document_no, current?.withdrawn ? "This document has already been reversed." : null),
          withdrawn.action,
        ]}
        groups={[
          {
            label: "Related",
            actions: [
              {
                label: "Item Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(`${bookPath}/inventory/item-entries?document_no=${encodeURIComponent(current.document_no)}`),
              },
              {
                label: "Transfer Orders",
                icon: <DocumentTableRegular />,
                onClick: () => navigate(`${bookPath}/inventory/transfers`),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        <DataTable
          label={t.list}
          rows={rows}
          columns={columns}
          rowKey={(r) => r.document_no}
          selectedKey={current?.document_no ?? null}
          onSelect={(r) => setSelected(r.document_no)}
          onOpen={open}
          rowMuted={(r) => r.withdrawn}
        />
      </ListPage>
      {del.dialog}
    </>
  );
}

export function PostedTransferPage(props: { kind: PostedTransferKind }) {
  const navigate = useNavigate();
  const { book = "", no = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const t = TEXT[props.kind];
  const loaded = useLoad(
    () =>
      Promise.all([
        inventoryApi.postedTransfer(book, props.kind, no),
        inventoryApi.locations(book),
        inventoryApi.items(book),
        inventoryApi.postedTransfers(book, props.kind, { hide_withdrawn: "false" }),
      ]),
    [book, props.kind, no],
  );
  const del = useDeletePosted(book, () => navigate(`${bookPath}/${t.path}`, { replace: true }));
  const [doc, locations, items, heads] = loaded.data ?? [null, [], [], []];
  const head = heads.find((h) => h.document_no === no) ?? null;
  const itemOf = (id: number) => items.find((i) => i.id === id);
  type Line = PostedTransferDoc["lines"][number];

  const columns: Column<Line>[] = [
    { id: "item", header: "Item No.", width: 120, render: (l) => itemOf(l.item)?.code ?? String(l.item) },
    { id: "desc", header: "Description", width: 260, render: (l) => itemOf(l.item)?.name ?? "" },
    { id: "qty", header: "Quantity", width: 100, align: "end", render: (l) => qty(l.quantity) },
    { id: "uom", header: "Unit of Measure Code", width: 120, render: (l) => l.uom },
    {
      id: "bin",
      header: props.kind === "shipment" ? "Transfer-from Bin Code" : "Transfer-To Bin Code",
      width: 140,
      render: (l) => (props.kind === "shipment" ? l.bin : l.to_bin) ?? "",
    },
  ];

  const hint = head?.withdrawn ? "This document has already been reversed." : null;

  return (
    <>
      <DocumentPage
        caption={t.card}
        title={doc ? `${doc.document_no} · ${locationCode(locations, doc.from_location)} → ${locationCode(locations, doc.to_location)}` : t.card}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
        groups={[
          {
            label: "Process",
            actions: [
              head?.gl_tx ? del.action(txText(head.gl_tx), doc?.document_no, hint) : del.transferAction(doc?.document_no, hint),
            ],
          },
          {
            label: "Related",
            actions: [
              {
                label: "Item Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !doc,
                onClick: () =>
                  doc && navigate(`${bookPath}/inventory/item-entries?document_no=${encodeURIComponent(doc.document_no)}`),
              },
            ],
          },
        ]}
        header={
          doc && (
            <FastTab title="General" summary={[doc.order_no, date(doc.posting_date)]}>
              <FieldGrid
                left={
                  <>
                    <TextField label="No." value={doc.document_no} readOnly />
                    <TextField label="Transfer Order No." value={doc.order_no} readOnly />
                    <TextField label="Posting Date" value={date(doc.posting_date)} readOnly />
                    <TextField label="Posting Description" value={doc.memo} readOnly />
                  </>
                }
                right={
                  <>
                    <TextField label="Transfer-from Code" value={locationCode(locations, doc.from_location)} readOnly />
                    <TextField label="Transfer-to Code" value={locationCode(locations, doc.to_location)} readOnly />
                    <TextField label="In-Transit Code" value={locationCode(locations, doc.in_transit_location)} readOnly />
                  </>
                }
              />
            </FastTab>
          )
        }
        lines={doc && <DataTable label="Lines" rows={doc.lines} columns={columns} rowKey={(l) => l.order_line_no} />}
      />
      {del.dialog}
    </>
  );
}
