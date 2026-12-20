import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import {
  Button,
  Dialog,
  DialogActions,
  DialogBody,
  DialogContent,
  DialogSurface,
  DialogTitle,
  MessageBar,
  MessageBarBody,
  Spinner,
  makeStyles,
} from "@fluentui/react-components";
import { ArrowSwapRegular, BoxRegular, DocumentSearchRegular, MoneyRegular } from "@fluentui/react-icons";
import { inventoryApi, type ItemApplication, type ItemEntry, type ItemEntryKind } from "../../api/inventory";
import { amount, date, label } from "../../lib/format";
import { isOpenAmount } from "../../lib/ledger";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { DrillFilterBar } from "../../templates/parts/DrillFilterBar";
import { FactBoxPane } from "../../templates/parts/FactBox";
import { RelatedGlEntriesFactBox } from "../../templates/parts/RelatedGlEntries";
import type { GlTransactionId } from "../../api/gl";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({
  surface: { maxWidth: "1040px", width: "92vw" },
});

const ENTRY_TYPE: Record<ItemEntryKind, string> = {
  purchase_receipt: "Purchase",
  purchase_return: "Purchase",
  sale_shipment: "Sale",
  sale_return: "Sale",
  positive_adjustment: "Positive Adjmt.",
  negative_adjustment: "Negative Adjmt.",
  transfer_out: "Transfer",
  transfer_in: "Transfer",
  production_consumption: "Consumption",
  production_output: "Output",
};

const entryType = (k: ItemEntryKind) => ENTRY_TYPE[k] ?? label(k);

interface AppliedRow {
  application: ItemApplication;
  entry: ItemEntry | undefined;
}

function AppliedEntriesDialog(props: {
  book: string;
  entry: ItemEntry | null;
  itemCode: (id: number) => string;
  locationCode: (id: number) => string;
  onClose: () => void;
}) {
  const s = useStyles();
  const e = props.entry;
  const inbound = e !== null && !e.quantity.trim().startsWith("-");
  const loaded = useLoad(
    () =>
      e === null
        ? Promise.resolve([] as AppliedRow[])
        : Promise.all([
            inventoryApi.itemApplications(props.book, inbound ? { inbound_entry: e.entry_no } : { outbound_entry: e.entry_no }),
            inventoryApi.entries(props.book, { item: e.item }),
          ]).then(([apps, entries]) => {
            const byNo = new Map(entries.map((x) => [x.entry_no, x]));
            const other = (a: ItemApplication) => (inbound ? a.outbound_entry : a.inbound_entry);
            const pick = new Map<number, ItemApplication>();
            for (const a of apps) {
              const had = pick.get(other(a));
              if (!had || (had.kind !== "quantity" && a.kind === "quantity")) pick.set(other(a), a);
            }
            return [...pick.values()]
              .map((a) => ({ application: a, entry: byNo.get(inbound ? a.outbound_entry : a.inbound_entry) }))
              .filter((r) => r.entry?.entry_no !== e.entry_no);
          }),
    [props.book, e?.entry_no],
  );
  const columns: Column<AppliedRow>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (r) => date(r.entry?.posting_date) },
    { id: "kind", header: "Entry Type", width: 110, render: (r) => (r.entry ? entryType(r.entry.kind) : "") },
    { id: "doc", header: "Document No.", width: 120, render: (r) => r.entry?.document_no ?? "" },
    { id: "item", header: "Item No.", width: 100, render: (r) => (r.entry ? props.itemCode(r.entry.item) : "") },
    { id: "loc", header: "Location Code", width: 90, render: (r) => (r.entry ? props.locationCode(r.entry.location) : "") },
    { id: "qty", header: "Applied Quantity", width: 100, align: "end", render: (r) => r.application.quantity },
    { id: "cost", header: "Cost Amount (Actual)", width: 120, align: "end", render: (r) => amount(r.entry?.cost_actual) },
    {
      id: "no",
      header: "Entry No.",
      width: 80,
      align: "end",
      render: (r) => String(inbound ? r.application.outbound_entry : r.application.inbound_entry),
    },
  ];
  return (
    <Dialog open={e !== null} onOpenChange={(_, d) => !d.open && props.onClose()}>
      <DialogSurface className={s.surface}>
        <DialogBody>
          <DialogTitle>{`Applied Item Entries${e ? ` - Entry No. ${e.entry_no}` : ""}`}</DialogTitle>
          <DialogContent>
            {loaded.error ? (
              <MessageBar intent="error">
                <MessageBarBody>{loaded.error}</MessageBarBody>
              </MessageBar>
            ) : !loaded.data ? (
              <Spinner size="small" />
            ) : (
              <DataTable
                label="Applied Item Entries"
                rows={loaded.data}
                columns={columns}
                rowKey={(r) => r.application.application_no}
                selectedKey={null}
                onSelect={() => undefined}
              />
            )}
          </DialogContent>
          <DialogActions>
            <Button appearance="primary" onClick={props.onClose}>
              Close
            </Button>
          </DialogActions>
        </DialogBody>
      </DialogSurface>
    </Dialog>
  );
}

export function ItemLedgerEntriesPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const itemParam = params.get("item");
  const locationParam = params.get("location");
  const itemId = itemParam === null ? undefined : Number(itemParam);
  const locationId = locationParam === null ? undefined : Number(locationParam);
  const documentNo = params.get("document_no") ?? undefined;
  const withdrawn = useWithdrawn("inventory.item-entries");
  const list = usePagedList(
    (q) => inventoryApi.entriesPage(book, { item: itemId, location: locationId, document_no: documentNo, ...withdrawn.query, ...q }),
    [book, itemId, locationId, documentNo, withdrawn.show],
  );
  const loaded = useLoad(() => Promise.all([inventoryApi.items(book), inventoryApi.locations(book)]), [book]);
  const [selected, setSelected] = useState<number | null>(null);
  const [applied, setApplied] = useState<ItemEntry | null>(null);

  const [items, locations] = loaded.data ?? [[], []];
  const itemById = new Map(items.map((i) => [i.id, i]));
  const locationById = new Map(locations.map((l) => [l.id, l]));
  const item = itemId === undefined ? undefined : itemById.get(itemId);
  const rows = list.rows;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    { key: "document_no", label: "Document No.", kind: "text" },
    ...(locationId === undefined
      ? [
          {
            key: "location",
            label: "Location Code",
            kind: "choice" as const,
            choices: locations.map((l) => ({ value: String(l.id), text: `${l.code} · ${l.name}` })),
          },
        ]
      : []),
    { key: "open", label: "Open", kind: "choice", choices: [{ value: "true", text: "Open only" }] },
  ];
  const current = rows.find((e) => e.entry_no === selected) ?? rows[0] ?? null;
  const currentNo = current?.entry_no;
  const glTxs = useLoad(
    () =>
      currentNo === undefined
        ? Promise.resolve([] as GlTransactionId[])
        : inventoryApi.valueEntries(book, { item_entry: currentNo }).then((ves) => {
            const seen = new Map<string, GlTransactionId>();
            for (const v of ves) {
              if (typeof v.gl_status === "object" && "posted" in v.gl_status) seen.set(JSON.stringify(v.gl_status.posted), v.gl_status.posted);
            }
            return [...seen.values()];
          }),
    [book, currentNo],
  );
  const location = locationId === undefined ? undefined : locationById.get(locationId);
  const del = useDeletePosted(book);

  // BACKEND-GAP(field): Document Type and Sales Amount (Actual) (page 38): an item entry from GET
  // BACKEND-GAP(missing): Order Tracking (page 99000822 Order Tracking): there is no order tracking endpoint.
  const columns: Column<ItemEntry>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (e) => date(e.posting_date) },
    {
      id: "open",
      header: "Open",
      width: 60,
      render: (e) => <ReadOnlyCheck checked={isOpenAmount(e.remaining_qty)} label="Open" />,
    },
    { id: "kind", header: "Entry Type", width: 110, render: (e) => entryType(e.kind) },
    { id: "doc", header: "Document No.", width: 120, render: (e) => e.document_no },
    { id: "item", header: "Item No.", width: 110, render: (e) => itemById.get(e.item)?.code ?? "" },
    { id: "desc", header: "Description", width: 200, render: (e) => itemById.get(e.item)?.name ?? "" },
    { id: "loc", header: "Location Code", width: 90, render: (e) => locationById.get(e.location)?.code ?? "" },
    { id: "qty", header: "Quantity", width: 90, align: "end", render: (e) => e.quantity },
    { id: "inv", header: "Invoiced Quantity", width: 100, align: "end", render: (e) => e.invoiced_qty },
    { id: "rem", header: "Remaining Quantity", width: 110, align: "end", render: (e) => e.remaining_qty },
    {
      id: "expected",
      header: "Cost Amount (Expected)",
      width: 130,
      align: "end",
      defaultHidden: true,
      render: (e) => amount(e.cost_expected),
    },
    { id: "actual", header: "Cost Amount (Actual)", width: 130, align: "end", render: (e) => amount(e.cost_actual) },
    { id: "no", header: "Entry No.", width: 80, align: "end", render: (e) => String(e.entry_no) },
    {
      id: "srctype",
      header: "Source Type",
      width: 100,
      defaultHidden: true,
      render: (e) => (e.source_type && e.source_type !== "none" ? label(e.source_type) : ""),
    },
    { id: "srcno", header: "Source No.", width: 100, defaultHidden: true, render: (e) => e.source_no ?? "" },
    {
      id: "srcdesc",
      header: "Source Description",
      width: 180,
      defaultHidden: true,
      render: (e) => e.source_description ?? "",
    },
    { id: "order", header: "Source Order No.", width: 110, defaultHidden: true, render: (e) => e.order_no ?? "" },
    { id: "memo", header: "Posting Description", width: 200, defaultHidden: true, render: (e) => e.memo },
  ];

  return (
    <ListPage
      caption={item ? `${item.code} · ${item.name}` : "Item Ledger Entries"}
      title="Item Ledger Entries"
      list={list}
      filterDefs={filterDefs}
      // BACKEND-GAP(missing): Reservation Entries, Order Tracking, Mark For Adjustment, Dimensions / Set
      // Dimension Filter (page 38): nothing in the backend (no reservations, an entry has no dimensions).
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
            current && !current.gl_tx && (current.kind === "transfer_out" || current.kind === "transfer_in")
              ? del.transferAction(current.document_no)
              : current && !current.gl_tx && (current.kind === "positive_adjustment" || current.kind === "negative_adjustment")
                ? del.inventoryAction(current.document_no)
                : del.action(current?.gl_tx ? txText(current.gl_tx) : null, current?.document_no),
            withdrawn.action,
          ],
        },
        {
          label: "Entry",
          actions: [
            {
              label: "Value Entries",
              icon: <MoneyRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/inventory/value-entries?item_entry=${current.entry_no}`),
            },
            {
              label: "Item",
              icon: <BoxRegular />,
              disabled: !current,
              onClick: () => current && navigate(`${bookPath}/inventory/items/${current.item}`),
            },
          ],
        },
        {
          label: "Application",
          actions: [
            {
              label: "Applied Entries",
              icon: <ArrowSwapRegular />,
              disabled: !current,
              onClick: () => setApplied(current),
            },
          ],
        },
      ]}
      factbox={
        current ? (
          <FactBoxPane>
            <RelatedGlEntriesFactBox
              book={book}
              txs={glTxs.data ?? []}
              onOpenVoucher={(tx) => navigate(`${bookPath}/gl/vouchers/${tx}`)}
            />
          </FactBoxPane>
        ) : undefined
      }
      error={list.error ?? loaded.error}
    >
      <DrillFilterBar
        filters={[
          itemId !== undefined ? (item ? `${item.code} · ${item.name}` : `#${itemId}`) : null,
          locationId !== undefined ? (location ? `${location.code} · ${location.name}` : `#${locationId}`) : null,
        ]}
        onClear={() => navigate(`${bookPath}/inventory/item-entries`)}
      />
      <DataTable
        label="Item Ledger Entries"
        layoutKey="inventory.item-entries.p38"
        rows={rows}
        columns={columns}
        rowKey={(e) => e.entry_no}
        selectedKey={current?.entry_no ?? null}
        onSelect={(e) => setSelected(e.entry_no)}
        paging={list}
      />
      <AppliedEntriesDialog
        book={book}
        entry={applied}
        itemCode={(id) => itemById.get(id)?.code ?? ""}
        locationCode={(id) => locationById.get(id)?.code ?? ""}
        onClose={() => setApplied(null)}
      />
      {del.dialog}
    </ListPage>
  );
}
