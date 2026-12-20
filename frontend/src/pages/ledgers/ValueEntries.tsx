import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { DocumentSearchRegular, BookRegular } from "@fluentui/react-icons";
import { inventoryApi, type ValueEntry } from "../../api/inventory";
import { amount, date, label } from "../../lib/format";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import type { FilterDef } from "../../templates/parts/FilterPane";
import { txText } from "../../lib/voucher";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { useWithdrawn } from "../../templates/parts/Withdrawn";

function postedToGl(e: ValueEntry): string {
  return typeof e.gl_status === "object" && "posted" in e.gl_status ? amount(e.cost_amount) : "";
}

const glTxOf = (e: ValueEntry): string | null =>
  typeof e.gl_status === "object" && "posted" in e.gl_status ? txText(e.gl_status.posted) : null;

export function ValueEntriesPage() {
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const [params] = useSearchParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const num = (k: string) => (params.get(k) === null ? undefined : Number(params.get(k)));
  const itemEntry = num("item_entry");
  const itemId = num("item");
  const documentNo = params.get("document_no") ?? undefined;
  const loaded = useLoad(
    () =>
      Promise.all([inventoryApi.items(book), inventoryApi.locations(book)]),
    [book],
  );
  const withdrawn = useWithdrawn("inventory.value-entries");
  const list = usePagedList(
    (q) =>
      inventoryApi.valueEntriesPage(book, {
        item_entry: itemEntry,
        item: itemId,
        document_no: documentNo,
        ...withdrawn.query,
        ...q,
      }),
    [book, itemEntry, itemId, documentNo, withdrawn.show],
  );
  const [selected, setSelected] = useState<number | null>(null);

  const [items, locations] = loaded.data ?? [[], []];
  const itemById = new Map(items.map((i) => [i.id, i]));
  const locationById = new Map(locations.map((l) => [l.id, l]));
  const rows = list.rows;
  const filterDefs: FilterDef[] = [
    { key: "from", label: "Posting Date from", kind: "date" },
    { key: "to", label: "Posting Date to", kind: "date" },
    ...(documentNo === undefined ? [{ key: "document_no", label: "Document No.", kind: "text" as const }] : []),
    {
      key: "location",
      label: "Location Code",
      kind: "choice",
      choices: locations.map((l) => ({ value: String(l.id), text: `${l.code} · ${l.name}` })),
    },
  ];
  const current = rows.find((e) => e.entry_no === selected) ?? rows[0] ?? null;
  const del = useDeletePosted(book);

  // BACKEND-GAP(field): Document Type, Adjustment, Item Charge No., Sales Amount (Actual), Cost Amount (Non-Invtbl.), Item Ledger Entry Quantity, Invoiced Quantity, Gen. Prod. Posting Group (BC page 5802)
  const columns: Column<ValueEntry>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (e) => date(e.posting_date) },
    { id: "ikind", header: "Item Ledger Entry Type", width: 140, render: (e) => label(e.item_kind) },
    { id: "kind", header: "Entry Type", width: 120, render: (e) => label(e.kind) },
    { id: "doc", header: "Document No.", width: 120, render: (e) => e.document_no },
    { id: "desc", header: "Description", width: 180, render: (e) => e.memo },
    {
      id: "expected",
      header: "Cost Amount (Expected)",
      width: 130,
      align: "end",
      render: (e) => (e.expected ? amount(e.cost_amount) : amount("0")),
    },
    {
      id: "actual",
      header: "Cost Amount (Actual)",
      width: 130,
      align: "end",
      render: (e) => (e.expected ? amount("0") : amount(e.cost_amount)),
    },
    { id: "gl", header: "Cost Posted to G/L", width: 120, align: "end", render: postedToGl },
    { id: "qty", header: "Valued Quantity", width: 100, align: "end", render: (e) => e.valued_qty },
    { id: "item", header: "Item No.", width: 110, render: (e) => itemById.get(e.item)?.code ?? "" },
    {
      id: "itemdesc",
      header: "Item Description",
      width: 180,
      defaultHidden: true,
      render: (e) => itemById.get(e.item)?.name ?? "",
    },
    {
      id: "loc",
      header: "Location Code",
      width: 100,
      defaultHidden: true,
      render: (e) => locationById.get(e.location)?.code ?? "",
    },
    { id: "bus", header: "Gen. Bus. Posting Group", width: 120, render: (e) => e.business_group ?? "" },
    { id: "no", header: "Entry No.", width: 80, align: "end", render: (e) => String(e.entry_no) },
    { id: "ile", header: "Item Ledger Entry No.", width: 110, align: "end", render: (e) => String(e.item_entry_no) },
  ];

  return (
    <ListPage
      caption="Value Entries"
      title="Value Entries"
      list={list}
      filterDefs={filterDefs}
      // Tabs from page 5802 (Promoted). BACKEND-GAP(missing): Dimensions / Set Dimension Filter: a
      // value entry has no dimensions.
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
            del.action(current ? glTxOf(current) : null, current?.document_no),
            withdrawn.action,
          ],
        },
        {
          label: "Entry",
          actions: [
            {
              label: "General Ledger",
              icon: <BookRegular />,
              disabled: !current || postedToGl(current) === "",
              onClick: () =>
                current && navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.document_no)}`),
            },
          ],
        },
      ]}
      error={list.error ?? loaded.error}
    >
      <DataTable
        label="Value Entries"
        rows={rows}
        columns={columns}
        rowKey={(e) => e.entry_no}
        selectedKey={current?.entry_no ?? null}
        onSelect={(e) => setSelected(e.entry_no)}
        paging={list}
        rowActions={(e) => [del.action(glTxOf(e), e.document_no)]}
      />
      {del.dialog}
    </ListPage>
  );
}
