import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Link, MessageBar, MessageBarBody, makeStyles } from "@fluentui/react-components";
import {
  AddRegular,
  BoxMultipleRegular,
  BoxRegular,
  CopyRegular,
  DeleteRegular,
  DocumentCopyRegular,
  EditRegular,
  MoneyRegular,
  TagMultipleRegular,
  TextBulletListSquareRegular,
  WrenchRegular,
} from "@fluentui/react-icons";
import { costingText, inventoryApi, type Item } from "../../api/inventory";
import { amount } from "../../lib/format";
import { useBookLocalLanguage, useEntityTranslations } from "../../lib/localLanguage";
import { useLoad } from "../../lib/useLoad";
import { usePagedList } from "../../lib/usePagedList";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { FactBox, FactBoxPane, FactRows, NothingToShow } from "../../templates/parts/FactBox";
import {
  AdjustInventoryDialog,
  ApplyTemplateDialog,
  CopyItemDialog,
  ItemAttributesDialog,
  ItemAttributesFacts,
  loadItemAttributes,
} from "./ItemDialogs";
import { ReadOnlyCheck } from "../../templates/parts/Cells";

const useStyles = makeStyles({ link: { fontWeight: "inherit" } });

export function ItemsPage() {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const [reload, setReload] = useState(0);
  const list = usePagedList((q) => inventoryApi.itemsPage(book, q), [book, reload]);
  const loaded = useLoad(() => inventoryApi.valuation(book), [book, reload]);
  const [selected, setSelected] = useState<number | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [dialog, setDialog] = useState<"adjust" | "copy" | "template" | "attributes" | null>(null);
  const { localLang } = useBookLocalLanguage(book);
  const tr = useEntityTranslations(book, "item");

  const valuation = loaded.data ?? [];
  const onHand = new Map(valuation.map((v) => [v.item, v]));
  const rows = list.rows;
  const current = rows.find((i) => i.id === selected) ?? rows[0] ?? null;
  const stats = useLoad(
    () => (current ? inventoryApi.itemStats(book, current.id) : Promise.resolve(null)),
    [book, current?.id, reload],
  );
  const attrs = useLoad(
    () => (current ? loadItemAttributes(book, current.id) : Promise.resolve(null)),
    [book, current?.id, reload],
  );
  const open = (i: Item) => navigate(`${bookPath}/inventory/items/${i.id}`);

  // BACKEND-GAP(field): Substitutes Exist, Assembly BOM, Production BOM No., Routing No., Vendor No. (page 31).
  const columns: Column<Item>[] = [
    {
      id: "no",
      header: "No.",
      width: 110,
      render: (i) => (
        <Link className={s.link} onClick={() => open(i)}>
          {i.code}
        </Link>
      ),
    },
    { id: "name", header: "Description", width: 220, render: (i) => i.name },
    {
      id: "type",
      header: "Type",
      width: 100,
      render: (i) => ({ inventory: "Inventory", non_inventory: "Non-Inventory", service: "Service" })[i.item_type ?? "inventory"],
    },
    ...(localLang
      ? [
          {
            id: "local_name",
            header: `Description (${localLang.shortCode})`,
            width: 200,
            render: (i: Item) => tr.get(i.id, "name", localLang.tag),
          },
        ]
      : []),
    {
      id: "inv",
      header: "Inventory",
      width: 90,
      align: "end",
      render: (i) => onHand.get(i.id)?.ending_qty ?? "0",
    },
    { id: "uom", header: "Base Unit of Measure", width: 90, render: (i) => i.base_uom },
    {
      id: "adjusted",
      header: "Cost is Adjusted",
      width: 80,
      render: (i) => <ReadOnlyCheck checked={i.cost_is_adjusted ?? true} label="Cost is Adjusted" />,
    },
    {
      id: "cost",
      header: "Unit Cost",
      width: 100,
      align: "end",
      render: (i) => amount(onHand.get(i.id)?.average_unit_cost ?? "0"),
    },
    { id: "price", header: "Unit Price", width: 100, align: "end", render: (i) => amount(i.unit_price ?? "0") },
    { id: "cat", header: "Item Category Code", width: 110, defaultHidden: true, render: (i) => i.category ?? "" },
    {
      id: "method",
      header: "Costing Method",
      width: 90,
      defaultHidden: true,
      render: (i) => costingText(i.costing_method),
    },
    {
      id: "std",
      header: "Standard Cost",
      width: 100,
      align: "end",
      defaultHidden: true,
      render: (i) => amount(i.standard_cost),
    },
    { id: "ipg", header: "Inventory Posting Group", width: 120, defaultHidden: true, render: (i) => i.inventory_posting_group },
    {
      id: "blocked",
      header: "Blocked",
      width: 70,
      render: (i) => <ReadOnlyCheck checked={i.blocked} label="Blocked" />,
    },
  ];

  const st = stats.data;
  return (
    <>
      <ListPage
        caption="Items"
        title="Items"
        list={list}
        quick={[
          { label: "New", icon: <AddRegular />, onClick: () => navigate(`${bookPath}/inventory/items/new`) },
          { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
          { label: "Delete", icon: <DeleteRegular />, disabled: !current || busy, onClick: () => setDeleting(true) },
        ]}
        // BACKEND-GAP(missing): Prices & Discounts per item, Request Approval (page 31).
        groups={[
          {
            label: "Item",
            actions: [
              {
                label: "Adjust Inventory",
                icon: <WrenchRegular />,
                disabled: !current || (current.item_type ?? "inventory") !== "inventory",
                onClick: () => setDialog("adjust"),
              },
              { label: "Copy Item", icon: <CopyRegular />, disabled: !current, onClick: () => setDialog("copy") },
              {
                label: "Apply Template",
                icon: <DocumentCopyRegular />,
                disabled: !current,
                onClick: () => setDialog("template"),
              },
              { label: "Attributes", icon: <TagMultipleRegular />, disabled: !current, onClick: () => setDialog("attributes") },
            ],
          },
          {
            label: "Inventory",
            actions: [
              {
                label: "Item Ledger Entries",
                icon: <TextBulletListSquareRegular />,
                disabled: !current,
                onClick: () => current && navigate(`${bookPath}/inventory/item-entries?item=${current.id}`),
              },
              {
                label: "Value Entries",
                icon: <MoneyRegular />,
                disabled: !current,
                onClick: () => current && navigate(`${bookPath}/inventory/value-entries?item=${current.id}`),
              },
              {
                label: "Items by Location",
                icon: <BoxMultipleRegular />,
                onClick: () => navigate(`${bookPath}/inventory/reports/stock-by-location`),
              },
              {
                label: "Locations",
                icon: <BoxRegular />,
                onClick: () => navigate(`${bookPath}/inventory/locations`),
              },
            ],
          },
        ]}
        error={list.error ?? loaded.error}
        factbox={
          <FactBoxPane book={book} recordKey={current ? { inventory: { item: current.id } } : undefined}>
            <FactBox title="Item Details - Invoicing">
              {current && st ? (
                <FactRows
                  rows={[
                    ["Item No.", current.code],
                    ["Description", current.name],
                    ["Costing Method", costingText(current.costing_method)],
                    ["Standard Cost", amount(current.standard_cost)],
                    ["Unit Cost", amount(current.unit_cost ?? st.unit_cost ?? "0")],
                    ["Overhead Rate", amount(current.overhead_rate)],
                    ["Indirect Cost %", current.indirect_cost_pct],
                    ["Last Direct Cost", amount(current.last_direct_cost ?? st.last_direct_cost ?? "0")],
                  ]}
                />
              ) : (
                <NothingToShow />
              )}
            </FactBox>
            <FactBox title="Item Attributes">
              <ItemAttributesFacts data={attrs.data} />
            </FactBox>
          </FactBoxPane>
        }
      >
        {error && (
          <MessageBar intent="error">
            <MessageBarBody>{error}</MessageBarBody>
          </MessageBar>
        )}
        {info && (
          <MessageBar intent="info">
            <MessageBarBody>{info}</MessageBarBody>
          </MessageBar>
        )}
        <DataTable
          label="Items"
          layoutKey="inventory.items"
          rows={rows}
          columns={columns}
          rowKey={(i) => i.id}
          selectedKey={current?.id ?? null}
          onSelect={(i) => setSelected(i.id)}
          onOpen={open}
          paging={list}
          rowActions={(i) => [
            { label: "Edit", icon: <EditRegular />, onClick: () => open(i) },
            {
              label: "Ledger Entries",
              icon: <TextBulletListSquareRegular />,
              onClick: () => navigate(`${bookPath}/inventory/item-entries?item=${i.id}`),
            },
            {
              label: "Delete",
              icon: <DeleteRegular />,
              disabled: busy,
              onClick: () => {
                setSelected(i.id);
                setDeleting(true);
              },
            },
          ]}
        />
      </ListPage>
      <ConfirmDialog
        open={deleting}
        title="Delete"
        busy={busy}
        onYes={async () => {
          if (!current) return;
          setBusy(true);
          try {
            await inventoryApi.deleteItem(book, current.id);
            setError(null);
            setSelected(null);
            setReload((n) => n + 1);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
          } finally {
            setBusy(false);
            setDeleting(false);
          }
        }}
        onNo={() => setDeleting(false)}
      >
        {`Delete item ${current?.code ?? ""} ${current?.name ?? ""}?`}
      </ConfirmDialog>
      <AdjustInventoryDialog
        book={book}
        item={current}
        open={dialog === "adjust"}
        onClose={() => setDialog(null)}
        onPosted={(summary) => {
          setDialog(null);
          setInfo(`Inventory adjusted for ${current?.code ?? ""}: ${summary}.`);
          setReload((n) => n + 1);
        }}
      />
      <CopyItemDialog
        book={book}
        item={current}
        open={dialog === "copy"}
        onClose={() => setDialog(null)}
        onCopied={(made) => {
          setDialog(null);
          open(made);
        }}
      />
      <ApplyTemplateDialog
        book={book}
        item={current}
        open={dialog === "template"}
        onClose={() => setDialog(null)}
        onApplied={(note) => {
          setDialog(null);
          setInfo(note);
          setReload((n) => n + 1);
        }}
      />
      <ItemAttributesDialog
        book={book}
        item={current}
        open={dialog === "attributes"}
        onClose={() => setDialog(null)}
        onChanged={() => setReload((n) => n + 1)}
      />
    </>
  );
}
