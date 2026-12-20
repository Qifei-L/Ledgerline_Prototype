import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { Checkbox, Link, MessageBar, MessageBarBody, Text, makeStyles, tokens } from "@fluentui/react-components";
import {
  ArchiveRegular,
  CalculatorRegular,
  CalendarClockRegular,
  EditRegular,
  TextBulletListSquareRegular,
} from "@fluentui/react-icons";
import { useWithdrawn } from "../../templates/parts/Withdrawn";
import { useDeletePosted } from "../gl/DeletePostedDialog";
import { inventoryApi, type CountingDueItem, type CountSheet, type Item } from "../../api/inventory";
import { date } from "../../lib/format";
import { today } from "../../lib/period";
import { useSelectAfterPost } from "../../lib/selectAfterPost";
import { useLoad } from "../../lib/useLoad";
import { ListPage } from "../../templates/ListPage";
import { ConfirmDialog } from "../../templates/parts/ConfirmDialog";
import { DataTable, type Column } from "../../templates/parts/DataTable";
import { SeriesNoField } from "../../templates/parts/SeriesNoField";
import { LookupField, TextField } from "../../templates/parts/Field";

const useStyles = makeStyles({
  link: { fontWeight: "inherit" },
  body: { display: "grid", rowGap: tokens.spacingVerticalS, marginTop: tokens.spacingVerticalM },
});

export function itemFilterIds(filter: string, items: Item[]): number[] | null {
  const parts = filter
    .split("|")
    .map((p) => p.trim().toUpperCase())
    .filter((p) => p !== "");
  if (parts.length === 0) return null;
  const match = (code: string) =>
    parts.some((p) => {
      if (p.includes("..")) {
        const [lo, hi] = p.split("..").map((x) => x.trim());
        return (lo === "" || code >= lo) && (hi === "" || code <= hi);
      }
      if (p.includes("*")) {
        const re = new RegExp(`^${p.split("*").map((x) => x.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")).join(".*")}$`);
        return re.test(code);
      }
      return code === p;
    });
  return items.filter((i) => match(i.code.toUpperCase())).map((i) => i.id);
}


export function CountSheetsPage(props: { posted: boolean }) {
  const s = useStyles();
  const navigate = useNavigate();
  const { book = "" } = useParams();
  const bookPath = `/b/${encodeURIComponent(book)}`;
  const withdrawn = useWithdrawn("inventory.count-sheets.posted");
  const del = useDeletePosted(book);
  const loaded = useLoad(
    () =>
      Promise.all([
        inventoryApi.countSheets(book, props.posted ? withdrawn.query : {}),
        inventoryApi.locations(book),
        inventoryApi.items(book),
      ]),
    [book, props.posted, withdrawn.show],
  );
  const [selected, setSelected] = useState<string | null>(useSelectAfterPost());
  const [creating, setCreating] = useState<"inventory" | "period" | null>(null);
  const [form, setForm] = useState({ no: "", count_date: today(), location: null as number | null, memo: "", filter: "" });
  const [due, setDue] = useState<CountingDueItem[] | null>(null);
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [sheets, locations, items] = loaded.data ?? [[], [], []];
  const itemById = new Map(items.map((i) => [i.id, i]));
  const filtered = itemFilterIds(form.filter, items);
  const startCounting = async () => {
    setForm({ no: "", count_date: today(), location: null, memo: "", filter: "" });
    setDue(null);
    setCreating("period");
    try {
      const list = await inventoryApi.itemsDueForCounting(book, today());
      setDue(list);
      setPicked(new Set(list.map((d) => d.item)));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setCreating(null);
    }
  };
  const locCode = new Map(locations.map((l) => [l.id, l.code]));
  const rows = sheets
    .filter((c) => (props.posted ? c.status === "posted" : c.status === "open"))
    .sort((a, b) => b.no.localeCompare(a.no));
  const current = rows.find((c) => c.no === selected) ?? rows[0] ?? null;
  const base = props.posted ? "inventory/counts/posted" : "inventory/counts";
  const open = (c: CountSheet) => navigate(`${bookPath}/${base}/${encodeURIComponent(c.no)}`);
  const title = props.posted ? "Posted Phys. Inventory" : "Phys. Inventory Journals";

  const columns: Column<CountSheet>[] = [
    {
      id: "no",
      header: "Document No.",
      width: 120,
      render: (c) => (
        <Link className={s.link} onClick={() => open(c)}>
          {c.no}
        </Link>
      ),
    },
    { id: "date", header: "Posting Date", width: 110, render: (c) => date(c.count_date) },
    { id: "loc", header: "Location Code", width: 110, render: (c) => (c.location === null ? "" : (locCode.get(c.location) ?? "")) },
    { id: "lines", header: "Lines", width: 70, align: "end", render: (c) => String(c.line_count ?? c.lines.length) },
    { id: "memo", header: "Description", width: 280, render: (c) => c.memo },
  ];

  return (
    <>
      <ListPage
        caption={title}
        title={title}
        quick={
          props.posted
            ? [
                { label: "View", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
                del.documentAction(current),
                withdrawn.action,
              ]
            : [
                {
                  label: "Calculate Inventory...",
                  icon: <CalculatorRegular />,
                  onClick: () => {
                    setForm({ no: "", count_date: today(), location: null, memo: "", filter: "" });
                    setCreating("inventory");
                  },
                },
                {
                  label: "Calculate Counting Period...",
                  icon: <CalendarClockRegular />,
                  onClick: () => void startCounting(),
                },
                { label: "Edit", icon: <EditRegular />, disabled: !current, onClick: () => current && open(current) },
              ]
        }
        groups={[
          {
            label: "Related",
            actions: props.posted
              ? [
                  {
                    label: "Find entries",
                    icon: <TextBulletListSquareRegular />,
                    disabled: !current,
                    onClick: () =>
                      current && navigate(`${bookPath}/gl/entries?document_no=${encodeURIComponent(current.no)}`),
                  },
                ]
              : [
                  {
                    label: "Posted Phys. Inventory",
                    icon: <ArchiveRegular />,
                    onClick: () => navigate(`${bookPath}/inventory/counts/posted`),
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
        <DataTable
          label={title}
          rows={rows}
          columns={columns}
          rowKey={(c) => c.no}
          selectedKey={current?.no ?? null}
          onSelect={(c) => setSelected(c.no)}
        />
      </ListPage>
      {del.dialog}
      <ConfirmDialog
        open={creating !== null}
        title={creating === "period" ? "Calculate Counting Period" : "Calculate Inventory"}
        busy={busy}
        yesLabel="OK"
        noLabel="Cancel"
        canConfirm={
          form.count_date !== "" &&
          (creating === "period" ? picked.size > 0 : filtered === null || filtered.length > 0)
        }
        onYes={async () => {
          setBusy(true);
          try {
            const made = await inventoryApi.createCountSheet(book, {
              no: form.no.trim(),
              count_date: form.count_date,
              location: form.location,
              items: creating === "period" ? [...picked] : filtered,
              memo: form.memo.trim(),
            });
            navigate(`${bookPath}/inventory/counts/${encodeURIComponent(made.no)}`);
          } catch (e) {
            setError(e instanceof Error ? e.message : String(e));
            setCreating(null);
          } finally {
            setBusy(false);
          }
        }}
        onNo={() => setCreating(null)}
      >
        {/* BACKEND-GAP(field): Items Not on Inventory, Include Item without Transactions, By Dimensions on the
            request page (report 790): the backend does not take these options. */}
        <div className={s.body}>
          <SeriesNoField label="Document No." usage="phys_inventory_count" date={form.count_date} value={form.no} onChange={(v) => setForm({ ...form, no: v })} />
          <TextField
            label="Posting Date"
            type="date"
            value={form.count_date}
            onChange={(v) => setForm({ ...form, count_date: v })}
          />
          <LookupField
            label="Location Filter"
            options={locations.map((l) => ({ id: l.id, code: l.code, name: l.name }))}
            value={form.location}
            onPick={(v) => setForm({ ...form, location: Number(v) })}
            onClear={() => setForm({ ...form, location: null })}
          />
          <TextField label="Description" value={form.memo} onChange={(v) => setForm({ ...form, memo: v })} />
          {creating === "inventory" && (
            <>
              <Text weight="semibold">Filter: Item</Text>
              <TextField
                label="No."
                value={form.filter}
                placeholder="e.g. BEER-01|GEN-*"
                onChange={(v) => setForm({ ...form, filter: v })}
              />
              {filtered !== null && (
                <Text size={200}>
                  {filtered.length === 0 ? "No items match the filter." : `${filtered.length} items match the filter.`}
                </Text>
              )}
            </>
          )}
          {creating === "period" && (
            <>
              <Text weight="semibold">Items due for counting</Text>
              {due === null ? (
                <Text size={200}>Loading...</Text>
              ) : due.length === 0 ? (
                <Text size={200}>No items are due for counting. Set a Phys. Invt. Counting Period on the item card.</Text>
              ) : (
                <DataTable
                  label="Items due for counting"
                  rows={due}
                  rowKey={(d) => d.item}
                  selectedKey={null}
                  onSelect={() => undefined}
                  columns={[
                    {
                      id: "pick",
                      header: "Select",
                      width: 60,
                      render: (d) => (
                        <Checkbox
                          aria-label={`Select ${itemById.get(d.item)?.code ?? d.item}`}
                          checked={picked.has(d.item)}
                          onChange={(_, c) => {
                            const next = new Set(picked);
                            if (c.checked) next.add(d.item);
                            else next.delete(d.item);
                            setPicked(next);
                          }}
                        />
                      ),
                    },
                    { id: "item", header: "Item No.", width: 100, render: (d) => itemById.get(d.item)?.code ?? "" },
                    { id: "desc", header: "Description", width: 180, render: (d) => itemById.get(d.item)?.name ?? "" },
                    { id: "period", header: "Phys Invt Counting Period Code", width: 110, render: (d) => d.counting_period },
                    { id: "last", header: "Last Counting Date", width: 110, render: (d) => date(d.last_counting_date) },
                    { id: "start", header: "Next Counting Start Date", width: 110, render: (d) => date(d.next_counting_start) },
                    { id: "end", header: "Next Counting End Date", width: 110, render: (d) => date(d.next_counting_end) },
                  ]}
                />
              )}
            </>
          )}
        </div>
      </ConfirmDialog>
    </>
  );
}
