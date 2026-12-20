import { useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { makeStyles, tokens } from "@fluentui/react-components";
import { AddRegular, MoneyRegular, TextBulletListSquareRegular } from "@fluentui/react-icons";
import { inventoryApi, type LandedCostLine } from "../../api/inventory";
import { amount, date } from "../../lib/format";
import { today, yearStart } from "../../lib/period";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { DateFilterField } from "../../templates/parts/Field";
import { ItemChargeDialog } from "./ItemChargeDialog";

const useStyles = makeStyles({ filter: { maxWidth: "520px", marginBottom: tokens.spacingVerticalM } });

const keyOf = (l: LandedCostLine) => `${l.charge_document_no}/${l.item_entry}`;

export function LandedCostsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [searchParams] = useSearchParams();
  const docFilter = searchParams.get("doc");
  const [range, setRange] = useState<{ from: string | null; to: string }>(() =>
    docFilter ? { from: null, to: "9999-12-31" } : { from: yearStart(today()), to: today() },
  );
  const [reload, setReload] = useState(0);
  const loaded = useLoad(
    () =>
      Promise.all([
        inventoryApi.landedCost(book, { from: range.from ?? undefined, to: range.to }),
        inventoryApi.items(book),
        inventoryApi.locations(book),
      ]),
    [book, range.from, range.to, reload],
  );
  const [selected, setSelected] = useState<string | null>(null);
  const [assigning, setAssigning] = useState(false);

  const [lines, items, locations] = loaded.data ?? [[], [], []];
  const itemById = new Map(items.map((i) => [i.id, i]));
  const locLabel = new Map(locations.map((l) => [l.id, `${l.code} · ${l.name}`]));
  const rows = [...lines].filter((l) => !docFilter || l.charge_document_no === docFilter).sort((a, b) => b.posting_date.localeCompare(a.posting_date) || b.item_entry - a.item_entry);
  const current = rows.find((l) => keyOf(l) === selected) ?? rows[0] ?? null;

  const columns: Column<LandedCostLine>[] = [
    { id: "date", header: "Posting Date", width: 100, render: (l) => date(l.posting_date) },
    { id: "doc", header: "Document No.", width: 120, render: (l) => l.charge_document_no },
    { id: "item", header: "Item No.", width: 100, render: (l) => itemById.get(l.item)?.code ?? "" },
    { id: "desc", header: "Description", width: 180, render: (l) => itemById.get(l.item)?.name ?? "" },
    { id: "loc", header: "Location", width: 150, render: (l) => locLabel.get(l.location) ?? "" },
    { id: "entry", header: "Item Ledger Entry No.", width: 110, align: "end", render: (l) => String(l.item_entry) },
    { id: "rdoc", header: "Applies-to Doc. No.", width: 120, render: (l) => l.receipt_document_no ?? "" },
    { id: "rdate", header: "Receipt Date", width: 100, render: (l) => date(l.receipt_date) },
    { id: "rqty", header: "Quantity", width: 80, align: "end", render: (l) => l.receipt_quantity ?? "" },
    { id: "amount", header: "Amount (LCY)", width: 110, align: "end", render: (l) => amount(l.amount) },
    { id: "memo", header: "Memo", width: 200, render: (l) => l.memo },
  ];

  return (
    <>
      <ListPage
        caption="Item Charge Assignments"
        title="Item Charge Assignments"
        quick={[{ label: "Assign Item Charge...", icon: <AddRegular />, onClick: () => setAssigning(true) }]}
        groups={[
          {
            label: "Related",
            actions: [
              {
                label: "Find entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !current,
                onClick: () =>
                  current &&
                  navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.charge_document_no)}`),
              },
              {
                label: "Value Entries",
                icon: <MoneyRegular />,
                disabled: !current,
                onClick: () => current && navigate(`${bookPath}/inventory/value-entries?item_entry=${current.item_entry}`),
              },
            ],
          },
        ]}
        loading={loaded.loading && !loaded.data}
        error={loaded.error}
      >
        <div className={s.filter}>
          <DateFilterField from={range.from} to={range.to} onChange={(from, to) => setRange({ from, to })} />
        </div>
        <DataTable
          label="Item Charge Assignments"
          rows={rows}
          columns={columns}
          rowKey={keyOf}
          selectedKey={current ? keyOf(current) : null}
          onSelect={(l) => setSelected(keyOf(l))}
        />
      </ListPage>
      <ItemChargeDialog
        book={book}
        open={assigning}
        items={items}
        locations={locations}
        onPosted={(posted) => {
          const first = posted.allocation_result.allocations[0];
          setAssigning(false);
          if (first) setSelected(`${posted.charge_document_no}/${first.inbound_entry}`);
          if (range.to < posted.posting_date || (range.from !== null && range.from > posted.posting_date))
            setRange({ from: posted.posting_date, to: posted.posting_date });
          setReload((n) => n + 1);
        }}
        onClose={() => setAssigning(false)}
      />
    </>
  );
}
